using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace BreakersOfE.Services
{
    /// <summary>
    /// Card pictures: kept on disk (CardImages) so they show OFFLINE, or
    /// fetched from the internet just for showing.
    ///
    /// What's kept (Settings → Card pictures): pictures of YOUR cards
    /// (collection, Trade Binder, Want List, decks — downloaded in the
    /// background by <see cref="PictureSync"/>), and optionally every
    /// picture you look at. Pool pictures are otherwise shown from the
    /// internet and not saved. No picture and no internet: the app shows
    /// its "Card not found" picture.
    ///
    /// On-demand card image cache.
    ///
    /// • One file per PRINTING, keyed by ScryfallId: CardImages\{ScryfallId}.jpg
    ///   (v1 keyed by card name, so every printing of Forest shared one image —
    ///   do not repeat that.)
    /// • Downloads only when a card is actually viewed, never twice.
    /// • Throttled to a few concurrent downloads; exposes a pending counter
    ///   for the "N downloads in progress" indicator.
    /// • Writes to a .tmp file then moves, so a cancelled/failed download never
    ///   leaves a half-written image in the cache.
    /// </summary>
    public static class ImageCacheService
    {
        private static readonly HttpClient _http = CreateClient();
        private static readonly SemaphoreSlim _gate = new(6);
        // One download per card / link at a time: Lazy makes sure only one starts
        // (GetOrAdd alone can start two), and whoever awaits it removes it after.
        private static readonly ConcurrentDictionary<string, Lazy<Task<string?>>> _inFlight = new();
        private static int _pending;

        /// <summary>Raised (on a background thread) when the pending count changes.</summary>
        public static event Action<int>? PendingChanged;

        public static int Pending => _pending;

        private static HttpClient CreateClient()
        {
            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.Add("User-Agent", AppInfo.UserAgent);
            http.DefaultRequestHeaders.Add("Accept", "image/*");
            return http;
        }

        /// <summary>
        /// Should this printing's picture be kept on disk? Yours (when keeping
        /// your cards' pictures is on), or any (when keeping everything you
        /// look at is on).
        /// </summary>
        public static bool ShouldKeep(string? scryfallId)
        {
            if (string.IsNullOrWhiteSpace(scryfallId)) return false;
            var s = AppSettingsService.Current;
            return s.SaveViewedPictures || (s.SaveMyPictures && MyCardsService.Contains(scryfallId));
        }

        /// <summary>
        /// A picture to SHOW: from disk when kept, else (kept or not, per
        /// <see cref="ShouldKeep"/>) from the internet. Null when there's no
        /// picture and no connection. Decoded at the given width.
        /// </summary>
        public static async Task<BitmapImage?> GetPictureAsync(string? scryfallId, string? url, int decodePixelWidth = 0)
        {
            string? path = GetCachedPath(scryfallId);
            if (path == null && ShouldKeep(scryfallId))
            {
                path = await EnsureCachedAsync(scryfallId, url).ConfigureAwait(false);
                if (path == null) return null;                // couldn't download it (offline): don't try twice
            }
            if (path != null)
                return await Task.Run(() => LoadBitmap(path, decodePixelWidth)).ConfigureAwait(false);

            byte[]? bytes = await FetchAsync(url).ConfigureAwait(false);
            return bytes == null ? null : await Task.Run(() => LoadBitmap(bytes, decodePixelWidth)).ConfigureAwait(false);
        }

        private static readonly ConcurrentDictionary<string, Lazy<Task<byte[]?>>> _fetching = new();

        /// <summary>Download a picture into memory only (not saved). Null when offline / failed.</summary>
        private static async Task<byte[]?> FetchAsync(string? url)
        {
            if (string.IsNullOrWhiteSpace(url)) return null;
            var shared = _fetching.GetOrAdd(url, u => new Lazy<Task<byte[]?>>(() => FetchCoreAsync(u)));
            try { return await shared.Value.ConfigureAwait(false); }
            finally { _fetching.TryRemove(new KeyValuePair<string, Lazy<Task<byte[]?>>>(url, shared)); }
        }

        private static async Task<byte[]?> FetchCoreAsync(string url)
        {
            PendingChanged?.Invoke(Interlocked.Increment(ref _pending));
            try
            {
                await _gate.WaitAsync().ConfigureAwait(false);
                try { return await _http.GetByteArrayAsync(url).ConfigureAwait(false); }
                finally { _gate.Release(); }
            }
            catch { return null; }
            finally
            {
                PendingChanged?.Invoke(Interlocked.Decrement(ref _pending));
            }
        }

        /// <summary>Space the kept pictures take, and how many there are.</summary>
        public static (long Bytes, int Files) CacheSize() => DataFolderMover.Measure(AppFolderService.CardImagesFolder);

        /// <summary>Delete every kept picture (they come back as needed / by the background download).</summary>
        public static int ClearCache()
        {
            int n = 0;
            foreach (var f in Directory.EnumerateFiles(AppFolderService.CardImagesFolder))
            {
                try { File.Delete(f); n++; } catch { /* in use: next time */ }
            }
            return n;
        }

        // ── Pictures in another language ─────────────────────────────────
        // A Japanese (or German, Korean …) copy shows that language's printing: Scryfall has most of them
        // (api.scryfall.com/cards/{set}/{number}/{lang}). Always kept on disk (they're your cards), as
        // CardImages\{ScryfallId}_{lang}.jpg (and _back for a second face); "none" remembered as a small
        // .none file so Scryfall isn't asked again. Offline or not there: the English picture.
        private static readonly HttpClient _api = CreateApiClient();
        private static readonly SemaphoreSlim _apiGate = new(1);              // Scryfall asks for 10 requests a second at most
        private static readonly ConcurrentDictionary<string, Lazy<Task<bool>>> _langLookups = new();

        private static HttpClient CreateApiClient()
        {
            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.Add("User-Agent", AppInfo.UserAgent);
            http.DefaultRequestHeaders.Add("Accept", "application/json");
            return http;
        }

        private static string LangPath(string sid, string code, bool back) =>
            Path.Combine(AppFolderService.CardImagesFolder, $"{sid}_{code}{(back ? "_back" : "")}.jpg");

        /// <summary>
        /// The picture of this printing in <paramref name="language"/> (front, or <paramref name="back"/> face), or null:
        /// English, unknown, not on Scryfall, or offline (then the caller shows the English one).
        /// </summary>
        public static async Task<BitmapImage?> GetLanguagePictureAsync(string? scryfallId, string? setCode, string? number, string? language,
                                                                       bool back = false, int decodePixelWidth = 0)
        {
            string code = BreakersOfE.Models.CardLanguage.ScryfallCode(language);
            if (code.Length == 0 || string.IsNullOrWhiteSpace(scryfallId) || scryfallId.Contains('+') ||
                string.IsNullOrWhiteSpace(setCode) || string.IsNullOrWhiteSpace(number)) return null;
            try
            {
                string path = LangPath(scryfallId, code, back);
                if (!File.Exists(path))
                {
                    string none = Path.Combine(AppFolderService.CardImagesFolder, $"{scryfallId}_{code}.none");
                    // "Not printed in that language" is asked again after 30 days (Scryfall adds pictures over time).
                    if (File.Exists(none) && DateTime.UtcNow - File.GetLastWriteTimeUtc(none) < TimeSpan.FromDays(30)) return null;
                    string key = scryfallId + "_" + code;
                    var shared = _langLookups.GetOrAdd(key, _ => new Lazy<Task<bool>>(() => LookUpLanguageAsync(scryfallId, setCode, number, code)));
                    try { await shared.Value.ConfigureAwait(false); }
                    finally { _langLookups.TryRemove(new KeyValuePair<string, Lazy<Task<bool>>>(key, shared)); }
                    if (!File.Exists(path)) return null;
                }
                return await Task.Run(() => LoadBitmap(path, decodePixelWidth)).ConfigureAwait(false);
            }
            catch { return null; }
        }

        /// <summary>Ask Scryfall for the printing in that language and keep its picture(s). False when it couldn't (offline: try again later).</summary>
        private static async Task<bool> LookUpLanguageAsync(string sid, string setCode, string number, string code)
        {
            string url = $"https://api.scryfall.com/cards/{Uri.EscapeDataString(setCode.ToLowerInvariant())}/{Uri.EscapeDataString(number)}/{code}";
            string json;
            await _apiGate.WaitAsync().ConfigureAwait(false);
            try
            {
                using var resp = await _api.GetAsync(url).ConfigureAwait(false);
                if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    // Not printed in that language: remember, so it isn't asked again.
                    await File.WriteAllTextAsync(Path.Combine(AppFolderService.CardImagesFolder, $"{sid}_{code}.none"), url).ConfigureAwait(false);
                    return true;
                }
                if (!resp.IsSuccessStatusCode) return false;
                json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
            catch { return false; }
            finally
            {
                await Task.Delay(100).ConfigureAwait(false);                  // Scryfall's pace
                _apiGate.Release();
            }
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                var root = doc.RootElement;
                // The medium JPEG: "jpeg" since Scryfall's WebP move, "normal" before (GitHub issue #7).
                static string? Normal(System.Text.Json.JsonElement e) =>
                    e.TryGetProperty("image_uris", out var iu) &&
                    (iu.TryGetProperty("jpeg", out var n) || iu.TryGetProperty("normal", out n)) ? n.GetString() : null;
                string? front = Normal(root), backUrl = null;
                if (root.TryGetProperty("card_faces", out var faces) && faces.ValueKind == System.Text.Json.JsonValueKind.Array && faces.GetArrayLength() > 1)
                {
                    front ??= Normal(faces[0]);
                    backUrl = Normal(faces[1]);
                }
                if (front != null) await DownloadAsync(front, LangPath(sid, code, false)).ConfigureAwait(false);
                if (backUrl != null) await DownloadAsync(backUrl, LangPath(sid, code, true)).ConfigureAwait(false);
                return front != null;
            }
            catch { return false; }
        }

        public static string CachePathFor(string scryfallId) =>
            Path.Combine(AppFolderService.CardImagesFolder, $"{scryfallId}.jpg");

        /// <summary>Cached file path if this printing's image is on disk, else null.</summary>
        public static string? GetCachedPath(string? scryfallId)
        {
            if (string.IsNullOrWhiteSpace(scryfallId)) return null;
            string path = CachePathFor(scryfallId);
            return File.Exists(path) ? path : null;
        }

        /// <summary>
        /// Returns the cached path, downloading first if needed.
        /// Concurrent requests for the same card share one download.
        /// Returns null if there's no URL or the download fails (e.g. offline).
        /// </summary>
        public static async Task<string?> EnsureCachedAsync(string? scryfallId, string? url)
        {
            if (string.IsNullOrWhiteSpace(scryfallId)) return null;

            string path = CachePathFor(scryfallId);
            if (File.Exists(path)) return path;
            if (string.IsNullOrWhiteSpace(url)) return null;
            string link = url;

            var shared = _inFlight.GetOrAdd(scryfallId, _ => new Lazy<Task<string?>>(() => DownloadAsync(link, path)));
            try { return await shared.Value.ConfigureAwait(false); }
            finally { _inFlight.TryRemove(new KeyValuePair<string, Lazy<Task<string?>>>(scryfallId, shared)); }
        }

        private static async Task<string?> DownloadAsync(string url, string path)
        {
            PendingChanged?.Invoke(Interlocked.Increment(ref _pending));
            try
            {
                await _gate.WaitAsync().ConfigureAwait(false);
                try
                {
                    byte[] bytes = await _http.GetByteArrayAsync(url).ConfigureAwait(false);
                    string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";   // its own name: never clashes
                    try
                    {
                        await File.WriteAllBytesAsync(tmp, bytes).ConfigureAwait(false);
                        File.Move(tmp, path, overwrite: true);
                    }
                    finally
                    {
                        try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                    }
                    return path;
                }
                finally
                {
                    _gate.Release();
                }
            }
            catch
            {
                return null;   // offline or failed — caller shows placeholder, retries next view
            }
            finally
            {
                PendingChanged?.Invoke(Interlocked.Decrement(ref _pending));
            }
        }

        /// <summary>
        /// Loads a frozen bitmap from disk, decoded at the given width to keep
        /// memory low for gallery thumbnails. Safe to call off the UI thread.
        /// </summary>
        public static BitmapImage? LoadBitmap(byte[] bytes, int decodePixelWidth = 0)
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.StreamSource = new MemoryStream(bytes);
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                if (decodePixelWidth > 0) bmp.DecodePixelWidth = decodePixelWidth;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        public static BitmapImage? LoadBitmap(string path, int decodePixelWidth = 0)
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(path, UriKind.Absolute);
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                if (decodePixelWidth > 0) bmp.DecodePixelWidth = decodePixelWidth;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }
    }
}