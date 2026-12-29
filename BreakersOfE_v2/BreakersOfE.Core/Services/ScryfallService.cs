using BreakersOfE.Data;
using BreakersOfE.Models;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BreakersOfE.Services
{
    // ── Progress reporting ───────────────────────────────────────────────────
    public class ImportProgress
    {
        public string Step { get; set; } = string.Empty;
        public int Percentage { get; set; }
        public string Detail { get; set; } = string.Empty;
    }

    // ── Full import result ───────────────────────────────────────────────────
    public class ImportResult
    {
        public bool Success { get; set; }
        /// <summary>Stopped by Cancel (the real database was left unchanged).</summary>
        public bool Cancelled { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;

        // Card table counts
        public int PoolCardsImported { get; set; }
        public int TokenCardsImported { get; set; }
        public int PlanarCardsImported { get; set; }
        public int SchemeCardsImported { get; set; }
        public int VanguardCardsImported { get; set; }
        public int ArtSeriesCardsImported { get; set; }
        public int ConspiracyCardsImported { get; set; }
        public int OversizedCardsImported { get; set; }
        public int FrontCardsImported { get; set; }
        /// <summary>Printings stored in the online pool (on MTGO and/or Arena).</summary>
        public int OnlineCardsImported { get; set; }
        public int SkippedCount { get; set; }

        // Symbol counts
        public int ManaSymbolsDownloaded { get; set; }
        public int SetSymbolsDownloaded { get; set; }

        // Keyword catalog
        public int KeywordAbilitiesCount { get; set; }
        public int KeywordActionsCount { get; set; }
        public int AbilityWordsCount { get; set; }
        public int NewKeywordsDiscovered { get; set; }

        // Basic verification
        public int ScryfallReportedTotal { get; set; }
        public int DatabaseTotal { get; set; }

        // Color breakdown (pool cards)
        public int WhiteCount { get; set; }
        public int BlueCount { get; set; }
        public int BlackCount { get; set; }
        public int RedCount { get; set; }
        public int GreenCount { get; set; }
        public int MulticolorCount { get; set; }
        public int ColorlessCount { get; set; }
        public int LandCount { get; set; }

        // Rarity breakdown (pool cards)
        public int CommonCount { get; set; }
        public int UncommonCount { get; set; }
        public int RareCount { get; set; }
        public int MythicCount { get; set; }
        public int OtherRarityCount { get; set; }

        // Deep verification
        public int DuplicateScryfallIds { get; set; }
        public int CardsWithNoImageUrl { get; set; }
        public int CardsWithEmptyName { get; set; }
        public int CardsWithEmptySetCode { get; set; }
        public bool ColorCountMatchesTotal { get; set; }
        public bool RarityCountMatchesTotal { get; set; }

    }

    // ════════════════════════════════════════════════════════════════════════
    public class ScryfallService
    {
        // ── Safe updates ─────────────────────────────────────────────────
        // An update writes to a temporary copy of the card database
        // (DatabaseStaging); only a finished update swaps it in. While an
        // update runs, every pool read/write in this service goes to the copy.
        private static string? _workingDb;

        private static AppDbContext PoolDb() =>
            _workingDb != null ? new AppDbContext(_workingDb) : new AppDbContext();

        /// <summary>The online pool (MTGO / Arena) — same file, own table.</summary>
        private static OnlineDbContext OnlineDb() =>
            _workingDb != null ? new OnlineDbContext(_workingDb) : new OnlineDbContext();

        /// <summary>Copy the real card database to a temp file and point this service at it.</summary>
        private static DatabaseStaging BeginStaging(IProgress<ImportProgress> progress, int pct)
        {
            Report(progress, "Preparing a working copy of the card database…", pct);
            var stage = DatabaseStaging.Begin(AppFolderService.DatabasePath);
            using (var db = new AppDbContext(stage.WorkingPath))
                db.EnsureSchema();                         // empty/first run: create tables
            using (var odb = new OnlineDbContext(stage.WorkingPath))
                odb.EnsureSchema();                        // online pool table (MTGO / Arena)
            _workingDb = stage.WorkingPath;
            return stage;
        }

        /// <summary>Swap the finished copy in for the real database.</summary>
        private static void CommitStaging(DatabaseStaging stage, IProgress<ImportProgress> progress, int pct)
        {
            Report(progress, "Saving the updated card database…", pct);
            _workingDb = null;
            stage.Commit();
        }

        private readonly HttpClient _http;
        private readonly string _setSymbolsFolder;
        private readonly string _manaSymbolsFolder;

        public ScryfallService()
        {
            _http = new HttpClient();
            _http.DefaultRequestHeaders.Clear();
            _http.DefaultRequestHeaders.Add("User-Agent", AppInfo.UserAgent);   // the real version (GitHub issue #1)
            _http.DefaultRequestHeaders.Add("Accept",
                "application/json;q=0.9,*/*;q=0.8");
            _http.Timeout = TimeSpan.FromMinutes(30);

            // Downloads go under Documents\Breakers of E (the program folder may be read-only).
            _setSymbolsFolder = AppFolderService.SetSymbolsFolder;
            _manaSymbolsFolder = AppFolderService.ManaSymbolsFolder;
        }

        // ════════════════════════════════════════════════════════════════════
        // MAIN ENTRY POINT — Full update
        // ════════════════════════════════════════════════════════════════════
        public async Task<ImportResult> RunFullUpdateAsync(
            IProgress<ImportProgress> progress,
            CancellationToken ct,
            bool skipKeywords = false)
        {
            var result = new ImportResult();
            DatabaseStaging? stage = null;

            try
            {
                // Step 1 — Get bulk data URL
                Report(progress, "Connecting to Scryfall…", 2);
                ct.ThrowIfCancellationRequested();
                string bulkUrl = await GetBulkDataUrlAsync(ct);

                // Step 2 — Download bulk data (JSONL gzipped)
                Report(progress, "Downloading card database…", 5);
                ct.ThrowIfCancellationRequested();
                string ext = bulkUrl.Contains(".jsonl") ? ".jsonl.gz" : ".json";
                string tempFile = Path.Combine(
                    Path.GetTempPath(), $"scryfall_bulk{ext}");
                await DownloadWithProgressAsync(
                    bulkUrl, tempFile, progress, 5, 40, ct);

                // Step 3 — Download mana symbols
                Report(progress, "Downloading mana symbols…", 41);
                ct.ThrowIfCancellationRequested();
                result.ManaSymbolsDownloaded =
                    await DownloadManaSymbolsAsync(progress, 41, 50, ct);

                // Step 4 — Parse and import cards (into a temporary copy)
                ct.ThrowIfCancellationRequested();
                stage = BeginStaging(progress, 50);
                Report(progress, "Importing cards into breakersofe.db…", 51);
                ct.ThrowIfCancellationRequested();
                await ImportCardsAsync(tempFile, result, progress, 51, 80, ct);

                // A failed import (e.g. Scryfall changed its format) or an empty
                // one must never replace a working database.
                if (!string.IsNullOrEmpty(result.ErrorMessage))
                    throw new InvalidOperationException(result.ErrorMessage + " Your card database was not changed.");
                if (result.PoolCardsImported == 0)
                    throw new InvalidOperationException("No cards were imported. Your card database was not changed.");

                // Step 5 — Download set symbols
                Report(progress, "Downloading set symbols…", 81);
                ct.ThrowIfCancellationRequested();
                result.SetSymbolsDownloaded =
                    await DownloadSetSymbolsAsync(progress, 81, 88, ct);
                AppFolderService.ClearSetSymbolCache();   // new symbols show without a restart

                // Step 6 — Basic verification
                Report(progress, "Verifying import…", 89);
                ct.ThrowIfCancellationRequested();
                BasicVerify(result);

                // Step 7 — Deep verification
                Report(progress, "Running deep verification…", 90);
                ct.ThrowIfCancellationRequested();
                await DeepVerifyAsync(result, progress, 90, 95, ct);

                // Step 8 — Fetch keyword catalogs from Scryfall
                // When skipKeywords is true, this runs in the background
                // after the main update completes (called by the ViewModel)
                if (!skipKeywords)
                {
                    Report(progress, "Updating keyword dictionary…", 96);
                    ct.ThrowIfCancellationRequested();
                    await FetchAndMergeKeywordCatalogsAsync(result, progress, ct);
                }

                try { File.Delete(tempFile); } catch { }

                // Finished: the updated copy replaces the real database.
                ct.ThrowIfCancellationRequested();
                CommitStaging(stage!, progress, 98);

                // Price history: snapshot of the whole pool (never fails the update).
                Report(progress, "Saving price history…", 99);
                PriceHistoryService.TakeSnapshot();

                Report(progress, "Complete!", 100);
                result.Success = true;
            }
            catch (OperationCanceledException)
            {
                result.Success = false;
                result.Cancelled = true;
                result.ErrorMessage = "Cancelled. Your card database was not changed.";
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.ErrorMessage = ex.Message;
            }
            finally
            {
                // Anything but a finished update: throw the copy away.
                _workingDb = null;
                stage?.Abort();
            }

            return result;
        }

        // ════════════════════════════════════════════════════════════════════
        // PRICE-ONLY UPDATE — updates prices in PoolCards only
        // ════════════════════════════════════════════════════════════════════
        public async Task<ImportResult> RunPriceUpdateAsync(
            IProgress<ImportProgress> progress,
            CancellationToken ct)
        {
            var result = new ImportResult();
            DatabaseStaging? stage = null;

            try
            {
                // Get bulk data URL
                Report(progress, "Connecting to Scryfall…", 2);
                ct.ThrowIfCancellationRequested();
                string bulkUrl = await GetBulkDataUrlAsync(ct);

                // Download bulk data (JSONL gzipped)
                Report(progress, "Downloading price data…", 5);
                ct.ThrowIfCancellationRequested();
                string ext = bulkUrl.Contains(".jsonl") ? ".jsonl.gz" : ".json";
                string tempFile = Path.Combine(
                    Path.GetTempPath(), $"scryfall_prices{ext}");
                await DownloadWithProgressAsync(
                    bulkUrl, tempFile, progress, 5, 60, ct);

                // Update prices only (in a temporary copy)
                ct.ThrowIfCancellationRequested();
                stage = BeginStaging(progress, 60);
                Report(progress, "Updating prices…", 61);
                ct.ThrowIfCancellationRequested();
                await UpdatePricesOnlyAsync(tempFile, progress, 61, 97, ct);

                try { File.Delete(tempFile); } catch { }

                // Finished: the updated copy replaces the real database.
                ct.ThrowIfCancellationRequested();
                CommitStaging(stage!, progress, 98);

                // Price history: snapshot of the whole pool (never fails the update).
                Report(progress, "Saving price history…", 99);
                PriceHistoryService.TakeSnapshot();

                Report(progress, "Prices updated!", 100);
                result.Success = true;
            }
            catch (OperationCanceledException)
            {
                result.Success = false;
                result.Cancelled = true;
                result.ErrorMessage = "Cancelled. Your card database was not changed.";
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.ErrorMessage = ex.Message;
            }
            finally
            {
                _workingDb = null;
                stage?.Abort();
            }

            return result;
        }

        // ── Price-only update logic ──────────────────────────────────────────
        private async Task UpdatePricesOnlyAsync(
            string jsonFile,
            IProgress<ImportProgress> progress,
            int startPct, int endPct,
            CancellationToken ct)
        {
            bool isGzip = jsonFile.EndsWith(".gz", StringComparison.OrdinalIgnoreCase);
            int updated = 0;

            // Build price lookup from JSONL/JSON: ScryfallId -> prices
            var priceLookup = new Dictionary<string, (
                decimal? usd, decimal? usdFoil, decimal? usdEtched,
                decimal? eur, decimal? eurFoil, decimal? tix)>();

            await foreach (var card in EnumerateCardsAsync(jsonFile, isGzip, ct))
            {
                ct.ThrowIfCancellationRequested();
                string id = GetString(card, "id");
                if (string.IsNullOrEmpty(id)) continue;

                var prices = ParsePrices(card);
                priceLookup[id] = prices;
            }

            Report(progress, "Applying price updates to database…",
                startPct + 20, $"{priceLookup.Count:N0} prices loaded");

            // Update in batches of 1000
            const int batchSize = 1000;
            using var db = PoolDb();

            // Only the key and Scryfall ID of each card (not every column of
            // 100k cards); each changed card is written as "these six prices",
            // and the tracker is emptied after every batch so it stays small.
            var poolCards = db.PoolCards.AsNoTracking()
                .Select(c => new { c.PoolId, c.ScryfallId }).ToList();
            string[] priceColumns =
            {
                nameof(PoolCard.PriceUsd), nameof(PoolCard.PriceUsdFoil), nameof(PoolCard.PriceUsdEtched),
                nameof(PoolCard.PriceEur), nameof(PoolCard.PriceEurFoil), nameof(PoolCard.PriceTix),
            };
            int i = 0;

            foreach (var poolCard in poolCards)
            {
                ct.ThrowIfCancellationRequested();

                if (priceLookup.TryGetValue(poolCard.ScryfallId,
                    out var prices))
                {
                    var stub = new PoolCard { PoolId = poolCard.PoolId, ScryfallId = poolCard.ScryfallId };
                    db.PoolCards.Attach(stub);
                    stub.PriceUsd = prices.usd;
                    stub.PriceUsdFoil = prices.usdFoil;
                    stub.PriceUsdEtched = prices.usdEtched;
                    stub.PriceEur = prices.eur;
                    stub.PriceEurFoil = prices.eurFoil;
                    stub.PriceTix = prices.tix;
                    var entry = db.Entry(stub);
                    foreach (string column in priceColumns)
                        entry.Property(column).IsModified = true;     // written even when a price went away
                    updated++;
                }

                i++;
                if (i % batchSize == 0)
                {
                    await db.SaveChangesAsync(ct);
                    db.ChangeTracker.Clear();
                    int pct = startPct + 20 +
                        (int)((double)i / poolCards.Count *
                              (endPct - startPct - 20));
                    Report(progress, "Updating prices…", pct,
                        $"{i:N0} of {poolCards.Count:N0} cards");
                }
            }

            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();

            // Online pool: the same prices (MTGO tickets included).
            using (var odb = OnlineDb())
            {
                foreach (var card in odb.OnlineCards.ToList())
                {
                    ct.ThrowIfCancellationRequested();
                    if (!priceLookup.TryGetValue(card.ScryfallId, out var p)) continue;
                    card.PriceUsd = p.usd;
                    card.PriceUsdFoil = p.usdFoil;
                    card.PriceUsdEtched = p.usdEtched;
                    card.PriceEur = p.eur;
                    card.PriceEurFoil = p.eurFoil;
                    card.PriceTix = p.tix;
                }
                await odb.SaveChangesAsync(ct);
            }

            // Oversized cards: the same prices (a small table).
            using (var xdb = PoolDb())
            {
                foreach (var card in xdb.OversizedCards.ToList())
                {
                    ct.ThrowIfCancellationRequested();
                    if (!priceLookup.TryGetValue(card.ScryfallId, out var p)) continue;
                    card.PriceUsd = p.usd;
                    card.PriceUsdFoil = p.usdFoil;
                    card.PriceUsdEtched = p.usdEtched;
                    card.PriceEur = p.eur;
                    card.PriceEurFoil = p.eurFoil;
                    card.PriceTix = p.tix;
                }
                await xdb.SaveChangesAsync(ct);
            }

            Report(progress, "Prices updated.", endPct,
                $"{updated:N0} cards updated");
        }

        // ════════════════════════════════════════════════════════════════════
        // STEP 1 — GET BULK DATA URL
        // ════════════════════════════════════════════════════════════════════
        private async Task<string> GetBulkDataUrlAsync(CancellationToken ct)
        {
            // ── Try the direct type endpoint first ───────────────────────
            // Scryfall exposes each bulk type at /bulk-data/{type}, returning
            // a single object — no list iteration needed. This is more robust
            // against changes to the list response shape.
            try
            {
                string direct = await _http.GetStringAsync(
                    "https://api.scryfall.com/bulk-data/default_cards", ct);

                using var ddoc = JsonDocument.Parse(direct);
                var root = ddoc.RootElement;

                // Post July 20 2026: only jsonl_download_uri exists
                if (root.TryGetProperty("jsonl_download_uri", out var djdl))
                {
                    string? url = djdl.GetString();
                    if (!string.IsNullOrEmpty(url)) return url;
                }

                // Pre July 20 2026 fallback
                if (root.TryGetProperty("download_uri", out var ddl))
                {
                    string? url = ddl.GetString();
                    if (!string.IsNullOrEmpty(url)) return url;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"Direct bulk-data endpoint failed, falling back to list: {ex.Message}");
            }

            // ── Fallback: iterate the full bulk-data list ────────────────
            string json = await _http.GetStringAsync(
                "https://api.scryfall.com/bulk-data", ct);

            using var doc = JsonDocument.Parse(json);

            JsonElement dataElement = doc.RootElement.TryGetProperty(
                "data", out var arr) ? arr : doc.RootElement;

            foreach (var item in dataElement.EnumerateArray())
            {
                string? type = item.TryGetProperty("type", out var t)
                    ? t.GetString() : null;

                System.Diagnostics.Debug.WriteLine(
                    $"Scryfall bulk type found: '{type}'");

                if (type != "default_cards") continue;

                // Prefer JSONL format (Scryfall is retiring JSON on July 20 2026)
                if (item.TryGetProperty("jsonl_download_uri", out var jdl))
                {
                    string? url = jdl.GetString();
                    if (!string.IsNullOrEmpty(url)) return url;
                }

                // Fall back to legacy JSON if JSONL not yet available
                if (item.TryGetProperty("download_uri", out var dl))
                    return dl.GetString()
                        ?? throw new Exception("download_uri was null.");

                if (item.TryGetProperty("uri", out var uri))
                {
                    string meta = await _http.GetStringAsync(
                        uri.GetString()!, ct);
                    using var md = JsonDocument.Parse(meta);
                    if (md.RootElement.TryGetProperty(
                            "jsonl_download_uri", out var jdl2))
                    {
                        string? url = jdl2.GetString();
                        if (!string.IsNullOrEmpty(url)) return url;
                    }
                    if (md.RootElement.TryGetProperty(
                            "download_uri", out var dl2))
                        return dl2.GetString()
                            ?? throw new Exception("download_uri was null.");
                }
            }

            throw new Exception(
                "Could not find 'default_cards' bulk data from Scryfall.");
        }

        // ════════════════════════════════════════════════════════════════════
        // STEP 2 — DOWNLOAD WITH PROGRESS
        // ════════════════════════════════════════════════════════════════════
        private async Task DownloadWithProgressAsync(
            string url, string destFile,
            IProgress<ImportProgress> progress,
            int startPct, int endPct,
            CancellationToken ct)
        {
            using var response = await _http.GetAsync(
                url, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();

            long? total = response.Content.Headers.ContentLength;

            await using var stream = await response.Content
                .ReadAsStreamAsync(ct);
            await using var file = File.Create(destFile);

            var buffer = new byte[81920];
            long downloaded = 0;
            int read;

            while ((read = await stream.ReadAsync(buffer, ct)) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, read), ct);
                downloaded += read;

                if (total.HasValue && total > 0)
                {
                    double frac = (double)downloaded / total.Value;
                    int pct = startPct + (int)(frac * (endPct - startPct));
                    string detail = $"{downloaded / 1_048_576:N0} MB / " +
                                    $"{total.Value / 1_048_576:N0} MB";
                    Report(progress, "Downloading card database…", pct, detail);
                }

                ct.ThrowIfCancellationRequested();
            }
        }

        // ════════════════════════════════════════════════════════════════════
        // STEP 3 — DOWNLOAD MANA SYMBOLS
        // ════════════════════════════════════════════════════════════════════
        private async Task<int> DownloadManaSymbolsAsync(
            IProgress<ImportProgress> progress,
            int startPct, int endPct,
            CancellationToken ct)
        {
            int downloaded = 0;

            try
            {
                string json = await _http.GetStringAsync(
                    "https://api.scryfall.com/symbology", ct);

                using var doc = JsonDocument.Parse(json);
                var list = doc.RootElement
                    .GetProperty("data").EnumerateArray().ToList();
                int total = list.Count;
                int i = 0;

                foreach (var sym in list)
                {
                    ct.ThrowIfCancellationRequested();

                    string? svgUrl = sym.TryGetProperty("svg_uri", out var u)
                        ? u.GetString() : null;
                    string? symStr = sym.TryGetProperty("symbol", out var s)
                        ? s.GetString() : null;

                    if (svgUrl == null || symStr == null) { i++; continue; }

                    string key = symStr
                        .Replace("{", "").Replace("}", "").Replace("/", "-");
                    string path = Path.Combine(_manaSymbolsFolder, $"{key}.png");

                    if (!File.Exists(path))
                    {
                        try
                        {
                            byte[] bytes = await _http.GetByteArrayAsync(
                                svgUrl, ct);
                            await WriteWholeAsync(path, bytes, ct);
                            downloaded++;
                        }
                        catch (OperationCanceledException) { throw; }
                        catch { /* this symbol only: the next update tries again */ }
                    }
                    else { downloaded++; }

                    i++;
                    int pct = startPct +
                        (int)((double)i / total * (endPct - startPct));
                    Report(progress, "Downloading mana symbols…",
                        pct, $"{i} of {total}");
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { }

            return downloaded;
        }

        // ════════════════════════════════════════════════════════════════════
        // STEP 4 — PARSE AND IMPORT CARDS
        // ════════════════════════════════════════════════════════════════════
        private async Task ImportCardsAsync(
            string jsonFile,
            ImportResult result,
            IProgress<ImportProgress> progress,
            int startPct, int endPct,
            CancellationToken ct)
        {
            // Safe to delete and re-insert all card pool tables — collection
            // data is in a completely separate database and is never affected.
            using (var db = PoolDb())
            {
                await db.Database.ExecuteSqlRawAsync("DELETE FROM PoolCards", ct);
                await db.Database.ExecuteSqlRawAsync("DELETE FROM TokenCards", ct);
                await db.Database.ExecuteSqlRawAsync("DELETE FROM PlanarCards", ct);
                await db.Database.ExecuteSqlRawAsync("DELETE FROM SchemeCards", ct);
                await db.Database.ExecuteSqlRawAsync("DELETE FROM VanguardCards", ct);
                await db.Database.ExecuteSqlRawAsync("DELETE FROM ArtSeriesCards", ct);
                await db.Database.ExecuteSqlRawAsync("DELETE FROM ConspiracyCards", ct);
                await db.Database.ExecuteSqlRawAsync("DELETE FROM OversizedCards", ct);
                await db.Database.ExecuteSqlRawAsync("DELETE FROM FrontCards", ct);
            }
            // Online pool: rebuilt from scratch (drop + create), so a column
            // added in a later version is always there.
            using (var odb = OnlineDb())
            {
                await odb.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS OnlineCards", ct);
                odb.EnsureSchema();
            }

            const int batchSize = 500;
            var pool = new List<PoolCard>(batchSize);
            var tokens = new List<TokenCard>(batchSize);
            var planar = new List<PlanarCard>(batchSize);
            var schemes = new List<SchemeCard>(batchSize);
            var vanguard = new List<VanguardCard>(batchSize);
            var artSeries = new List<ArtSeriesCard>(batchSize);
            var conspiracy = new List<ConspiracyCard>(batchSize);
            var oversized = new List<OversizedCard>(batchSize);
            var front = new List<FrontCard>(batchSize);
            var online = new List<PoolCard>(batchSize);      // MTGO / Arena pool

            // Track seen ScryfallIds to skip duplicates in the bulk file
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            bool isGzip = jsonFile.EndsWith(".gz", StringComparison.OrdinalIgnoreCase);
            int i = 0;
            bool schemaValidated = false;

            // Use an async helper that yields JsonElements one at a time
            // from either JSONL (.jsonl.gz) or legacy JSON array format
            await foreach (var cardEl in EnumerateCardsAsync(jsonFile, isGzip, ct))
            {
                ct.ThrowIfCancellationRequested();
                i++;

                // Validate schema on the first card
                if (!schemaValidated)
                {
                    var (isValid, missingFields) = Validation.SchemaValidator.CheckCard(cardEl);
                    if (!isValid)
                    {
                        result.Success = false;
                        result.ErrorMessage =
                            $"Scryfall schema validation failed. Missing fields: {string.Join(", ", missingFields)}. " +
                            "Scryfall may have changed their data format. Check scryfall.com/blog for announcements.";
                        return;
                    }
                    schemaValidated = true;
                }

                // Where this printing exists: paper, MTGO, Arena (Scryfall
                // "games"). No list = paper, as before.
                bool hasPaper = true, onMtgo = false, onArena = false;
                if (cardEl.TryGetProperty("games", out var gamesEl) &&
                    gamesEl.ValueKind == JsonValueKind.Array)
                {
                    hasPaper = false;
                    foreach (var g in gamesEl.EnumerateArray())
                    {
                        switch (g.ValueKind == JsonValueKind.String ? g.GetString() : null)
                        {
                            case "paper": hasPaper = true; break;
                            case "mtgo": onMtgo = true; break;
                            case "arena": onArena = true; break;
                        }
                    }
                }
                if (!hasPaper && !onMtgo && !onArena) continue;

                // Skip duplicate ScryfallIds (bulk files can contain dupes)
                string scryfallId = GetString(cardEl, "id");
                if (!string.IsNullOrEmpty(scryfallId) && !seenIds.Add(scryfallId))
                {
                    result.SkippedCount++;
                    continue;
                }

                // Paper pool: paper printings only (digital-only cards never go here).
                if (hasPaper)
                    RouteCard(cardEl,
                        pool, tokens, planar, schemes,
                        vanguard, artSeries, conspiracy, oversized, front, result);

                // Online pool: every regular card on MTGO or Arena, including
                // digital-only ones. Its own table — paper never sees it.
                if ((onMtgo || onArena) && IsRegularCard(cardEl))
                {
                    online.Add(ParseOnlineCard(cardEl, onMtgo, onArena));
                    result.OnlineCardsImported++;
                    if (online.Count >= batchSize)
                    { await FlushOnlineAsync(online, ct); online.Clear(); }
                }

                if (pool.Count >= batchSize)
                { await FlushBatchAsync(pool, ct); pool.Clear(); }
                if (tokens.Count >= batchSize)
                { await FlushBatchAsync(tokens, ct); tokens.Clear(); }
                if (planar.Count >= batchSize)
                { await FlushBatchAsync(planar, ct); planar.Clear(); }
                if (schemes.Count >= batchSize)
                { await FlushBatchAsync(schemes, ct); schemes.Clear(); }
                if (vanguard.Count >= batchSize)
                { await FlushBatchAsync(vanguard, ct); vanguard.Clear(); }
                if (artSeries.Count >= batchSize)
                { await FlushBatchAsync(artSeries, ct); artSeries.Clear(); }
                if (conspiracy.Count >= batchSize)
                { await FlushBatchAsync(conspiracy, ct); conspiracy.Clear(); }
                if (oversized.Count >= batchSize)
                { await FlushBatchAsync(oversized, ct); oversized.Clear(); }
                if (front.Count >= batchSize)
                { await FlushBatchAsync(front, ct); front.Clear(); }

                if (i % 1000 == 0)
                {
                    // For JSONL we don't know total up front, so show count
                    int pct = Math.Min(endPct,
                        startPct + (int)((double)i / 120000 * (endPct - startPct)));
                    string detail = $"{i:N0} processed — " +
                        $"Pool: {result.PoolCardsImported:N0}  " +
                        $"Tokens: {result.TokenCardsImported:N0}  " +
                        $"Planar: {result.PlanarCardsImported:N0}  " +
                        $"Schemes: {result.SchemeCardsImported:N0}  " +
                        $"Conspiracy: {result.ConspiracyCardsImported:N0}  " +
                        $"Oversized: {result.OversizedCardsImported:N0}  " +
                        $"Front: {result.FrontCardsImported:N0}  " +
                        $"Online: {result.OnlineCardsImported:N0}";
                    Report(progress, "Importing to card pool database (breakersofe.db)…", pct, detail);
                }
            }

            result.ScryfallReportedTotal = i;

            // Flush remaining
            if (pool.Count > 0) await FlushBatchAsync(pool, ct);
            if (tokens.Count > 0) await FlushBatchAsync(tokens, ct);
            if (planar.Count > 0) await FlushBatchAsync(planar, ct);
            if (schemes.Count > 0) await FlushBatchAsync(schemes, ct);
            if (vanguard.Count > 0) await FlushBatchAsync(vanguard, ct);
            if (artSeries.Count > 0) await FlushBatchAsync(artSeries, ct);
            if (conspiracy.Count > 0) await FlushBatchAsync(conspiracy, ct);
            if (oversized.Count > 0) await FlushBatchAsync(oversized, ct);
            if (front.Count > 0) await FlushBatchAsync(front, ct);
            if (online.Count > 0) await FlushOnlineAsync(online, ct);
        }

        /// <summary>
        /// A card that goes to the main Cards pool (not a token, plane, scheme,
        /// vanguard, art series, conspiracy, oversized or front card) — the same
        /// rule as RouteCard.
        /// </summary>
        private static bool IsRegularCard(JsonElement card) => Classify(card) == PoolKind.Cards;

        /// <summary>Which pool table a printing goes to.</summary>
        private enum PoolKind { Cards, Tokens, Planes, Schemes, Vanguards, ArtSeries, Conspiracies, Oversized, FrontCards }

        /// <summary>
        /// Game pieces for Theros's solo challenges (Hero's Path, Face the Hydra,
        /// Battle the Horde, Defeat a God): kept with the tokens, like Scryfall's
        /// other minigame cards.
        /// </summary>
        private static readonly HashSet<string> ChallengeSets =
            new(StringComparer.OrdinalIgnoreCase) { "thp1", "thp2", "thp3", "tfth", "tbth", "tdag" };

        /// <summary>
        /// Where a printing belongs. In order: conspiracies; planes, schemes,
        /// vanguards and art series (by layout); anything Scryfall marks
        /// oversized; tokens — token layouts, emblems, everything from a token
        /// set (dungeons, helper and substitute cards) or a minigame set, the
        /// Theros challenge cards and sticker sheets; front cards (their own
        /// layout); any other card whose type is just "Card"; then Cards.
        /// </summary>
        private static PoolKind Classify(JsonElement card)
        {
            string layout = GetString(card, "layout");
            string typeLine = GetString(card, "type_line").Trim();

            // Scryfall uses layout "normal" for Conspiracy cards: the type decides.
            if (typeLine.Contains("Conspiracy", StringComparison.OrdinalIgnoreCase)) return PoolKind.Conspiracies;
            switch (layout)
            {
                case "planar": return PoolKind.Planes;
                case "scheme": return PoolKind.Schemes;
                case "vanguard": return PoolKind.Vanguards;
                case "art_series": return PoolKind.ArtSeries;
            }
            if (GetBool(card, "oversized")) return PoolKind.Oversized;
            if (layout is "token" or "double_faced_token" or "emblem") return PoolKind.Tokens;
            if (GetString(card, "set_type") is "token" or "minigame") return PoolKind.Tokens;
            if (layout == "front_card") return PoolKind.FrontCards;
            if (ChallengeSets.Contains(GetString(card, "set"))) return PoolKind.Tokens;
            if (typeLine.StartsWith("Stickers", StringComparison.OrdinalIgnoreCase)) return PoolKind.Tokens;
            if (typeLine == "Card") return PoolKind.Tokens;          // helper cards with no real type
            return PoolKind.Cards;
        }

        /// <summary>A pool card plus where it can be played online and its MTGO / Arena ids.</summary>
        private static PoolCard ParseOnlineCard(JsonElement c, bool onMtgo, bool onArena)
        {
            var pc = ParsePoolCard(c);
            pc.IsMeld = GetString(c, "layout") == "meld";
            pc.IsOnMtgo = onMtgo;
            pc.IsOnArena = onArena;
            pc.IsDigital = GetBool(c, "digital");
            pc.MtgoId = GetIntOrNull(c, "mtgo_id");
            pc.MtgoFoilId = GetIntOrNull(c, "mtgo_foil_id");
            pc.ArenaId = GetIntOrNull(c, "arena_id");
            return pc;
        }

        private static int? GetIntOrNull(JsonElement el, string prop) =>
            el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number &&
            v.TryGetInt32(out int i) ? i : null;

        /// <summary>Write a batch of online cards to OnlineCards.</summary>
        private static async Task FlushOnlineAsync(List<PoolCard> batch, CancellationToken ct)
        {
            using var db = OnlineDb();
            await db.OnlineCards.AddRangeAsync(batch, ct);
            await db.SaveChangesAsync(ct);
        }

        // ── Route card to correct table ───────────────────────────────────────
        private static void RouteCard(
            JsonElement card,
            List<PoolCard> pool, List<TokenCard> tokens,
            List<PlanarCard> planar, List<SchemeCard> schemes,
            List<VanguardCard> vanguard,
            List<ArtSeriesCard> artSeries,
            List<ConspiracyCard> conspiracy,
            List<OversizedCard> oversized,
            List<FrontCard> front,
            ImportResult result)
        {
            string layout = GetString(card, "layout");
            switch (Classify(card))
            {
                case PoolKind.Conspiracies:
                    conspiracy.Add(ParseConspiracyCard(card));
                    result.ConspiracyCardsImported++;
                    break;

                case PoolKind.Tokens:
                    tokens.Add(ParseTokenCard(card));
                    result.TokenCardsImported++;
                    break;

                case PoolKind.Planes:
                    planar.Add(ParsePlanarCard(card));
                    result.PlanarCardsImported++;
                    break;

                case PoolKind.Schemes:
                    schemes.Add(ParseSchemeCard(card));
                    result.SchemeCardsImported++;
                    break;

                case PoolKind.Vanguards:
                    vanguard.Add(ParseVanguardCard(card));
                    result.VanguardCardsImported++;
                    break;

                case PoolKind.ArtSeries:
                    artSeries.Add(ParseArtSeriesCard(card));
                    result.ArtSeriesCardsImported++;
                    break;

                case PoolKind.Oversized:
                    var oc = ParsePoolCard<OversizedCard>(card);
                    oc.IsMeld = layout == "meld";
                    oversized.Add(oc);
                    result.OversizedCardsImported++;
                    break;

                case PoolKind.FrontCards:
                    front.Add(ParseFrontCard(card));
                    result.FrontCardsImported++;
                    break;

                default:
                    var pc = ParsePaperCard(card);
                    pc.IsMeld = layout == "meld";
                    pool.Add(pc);
                    result.PoolCardsImported++;
                    CountPoolCard(pc, result);
                    break;
            }
        }

        // ── Color and rarity counting ────────────────────────────────────────
        private static void CountPoolCard(PoolCard card, ImportResult result)
        {
            switch (card.Rarity)
            {
                case "common": result.CommonCount++; break;
                case "uncommon": result.UncommonCount++; break;
                case "rare": result.RareCount++; break;
                case "mythic": result.MythicCount++; break;
                default: result.OtherRarityCount++; break;
            }

            if (!string.IsNullOrWhiteSpace(card.TypeLine) &&
                card.TypeLine.Contains("Land"))
            { result.LandCount++; return; }

            string ci = card.ColorIdentity;
            if (string.IsNullOrWhiteSpace(ci)) result.ColorlessCount++;
            else if (ci.Length > 1) result.MulticolorCount++;
            else switch (ci)
                {
                    case "W": result.WhiteCount++; break;
                    case "U": result.BlueCount++; break;
                    case "B": result.BlackCount++; break;
                    case "R": result.RedCount++; break;
                    case "G": result.GreenCount++; break;
                    default: result.ColorlessCount++; break;
                }
        }

        // ════════════════════════════════════════════════════════════════════
        // STEP 5 — DOWNLOAD SET SYMBOLS
        // ════════════════════════════════════════════════════════════════════
        private async Task<int> DownloadSetSymbolsAsync(
            IProgress<ImportProgress> progress,
            int startPct, int endPct,
            CancellationToken ct)
        {
            int downloaded = 0;
            using var db = PoolDb();

            var setCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in db.PoolCards.Select(x => x.SetCode).Distinct())
                setCodes.Add(c);
            foreach (var c in db.TokenCards.Select(x => x.SetCode).Distinct())
                setCodes.Add(c);
            foreach (var c in db.PlanarCards.Select(x => x.SetCode).Distinct())
                setCodes.Add(c);
            foreach (var c in db.SchemeCards.Select(x => x.SetCode).Distinct())
                setCodes.Add(c);
            foreach (var c in db.VanguardCards.Select(x => x.SetCode).Distinct())
                setCodes.Add(c);
            foreach (var c in db.ArtSeriesCards.Select(x => x.SetCode).Distinct())
                setCodes.Add(c);
            foreach (var c in db.OversizedCards.Select(x => x.SetCode).Distinct())
                setCodes.Add(c);
            foreach (var c in db.FrontCards.Select(x => x.SetCode).Distinct())
                setCodes.Add(c);
            // Online-only sets (Alchemy, MTGO-only) need their symbols too.
            using (var odb = OnlineDb())
                foreach (var c in odb.OnlineCards.Select(x => x.SetCode).Distinct())
                    setCodes.Add(c);

            var list = setCodes.ToList();
            int total = list.Count;
            int i = 0;

            // Each set's real symbol, from Scryfall's list of sets. "Child" sets
            // (tokens TAFR, oversized OC19, promos PM20, front cards FJMP …) have
            // no symbol file under their own code: they use the parent set's.
            // Unreachable list: the code's own file, as before.
            var iconOf = await SetIconUrlsAsync(ct);
            var fetched = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);   // shared parent symbols: once

            foreach (string code in list)
            {
                ct.ThrowIfCancellationRequested();

                string path = Path.Combine(_setSymbolsFolder,
                    $"{code.ToLower()}.png");

                if (!File.Exists(path))
                {
                    try
                    {
                        string url = iconOf.TryGetValue(code, out var icon) && icon.Length > 0
                            ? icon
                            : $"https://svgs.scryfall.io/sets/{code.ToLower()}.svg";
                        if (!fetched.TryGetValue(url, out var bytes))
                            fetched[url] = bytes = await _http.GetByteArrayAsync(url, ct);
                        await WriteWholeAsync(path, bytes, ct);
                        downloaded++;
                    }
                    catch (OperationCanceledException) { throw; }
                    catch { /* this set only: the next update tries again */ }
                }
                else { downloaded++; }

                i++;
                int pct = startPct +
                    (int)((double)i / total * (endPct - startPct));
                Report(progress, "Downloading set symbols…",
                    pct, $"{i} of {total} sets");
            }

            return downloaded;
        }

        /// <summary>
        /// Set code → its symbol's address (Scryfall "icon_svg_uri"), for every
        /// set. Empty when the list can't be read (symbols then go by code).
        /// </summary>
        private async Task<Dictionary<string, string>> SetIconUrlsAsync(CancellationToken ct)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string json = await _http.GetStringAsync("https://api.scryfall.com/sets", ct);
                SetFamilies.Save(json);          // which set belongs to which release (the Sets page)
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
                    foreach (var set in data.EnumerateArray())
                    {
                        string code = GetString(set, "code");
                        string icon = GetString(set, "icon_svg_uri");
                        if (code.Length > 0 && icon.Length > 0) map[code] = icon;
                    }
            }
            catch (OperationCanceledException) { throw; }
            catch { /* no list: each symbol by its own code, as before */ }
            return map;
        }

        // ════════════════════════════════════════════════════════════════════
        // STEP 6 — BASIC VERIFICATION
        // ════════════════════════════════════════════════════════════════════
        private static void BasicVerify(ImportResult result)
        {
            using var db = PoolDb();

            result.DatabaseTotal =
                db.PoolCards.Count() +
                db.TokenCards.Count() +
                db.PlanarCards.Count() +
                db.SchemeCards.Count() +
                db.VanguardCards.Count() +
                db.ArtSeriesCards.Count() +
                db.OversizedCards.Count() +
                db.FrontCards.Count();

            int colorTotal =
                result.WhiteCount + result.BlueCount +
                result.BlackCount + result.RedCount +
                result.GreenCount + result.MulticolorCount +
                result.ColorlessCount + result.LandCount;

            result.ColorCountMatchesTotal =
                colorTotal == result.PoolCardsImported;

            int rarityTotal =
                result.CommonCount + result.UncommonCount +
                result.RareCount + result.MythicCount +
                result.OtherRarityCount;

            result.RarityCountMatchesTotal =
                rarityTotal == result.PoolCardsImported;
        }

        // ════════════════════════════════════════════════════════════════════
        // STEP 7 — DEEP VERIFICATION
        // ════════════════════════════════════════════════════════════════════
        private async Task DeepVerifyAsync(
            ImportResult result,
            IProgress<ImportProgress> progress,
            int startPct, int endPct,
            CancellationToken ct)
        {
            using var db = PoolDb();

            Report(progress,
                "Deep verification: checking database integrity…",
                startPct, string.Empty);

            result.DuplicateScryfallIds = db.PoolCards
                .GroupBy(c => c.ScryfallId)
                .Count(g => g.Count() > 1);

            result.CardsWithNoImageUrl = db.PoolCards
                .Count(c => c.ImageNormalUrl == string.Empty ||
                            c.ImageNormalUrl == null);

            result.CardsWithEmptyName = db.PoolCards
                .Count(c => c.Name == string.Empty || c.Name == null);

            result.CardsWithEmptySetCode = db.PoolCards
                .Count(c => c.SetCode == string.Empty || c.SetCode == null);

            Report(progress, "Deep verification complete.",
                endPct, string.Empty);

            await Task.CompletedTask;
        }

        // ════════════════════════════════════════════════════════════════════
        // CARD PARSERS — all include SetType and pricing
        // ════════════════════════════════════════════════════════════════════
        private static PoolCard ParsePoolCard(JsonElement c) => ParsePoolCard<PoolCard>(c);

        /// <summary>A paper or online pool card: also the mana it makes (Scryfall produced_mana).</summary>
        private static PoolCard ParsePaperCard(JsonElement c)
        {
            var made = ParsePoolCard<PoolCard>(c);
            made.ProducedMana = GetStringArray(c, "produced_mana");
            made.FlavorName = FlavorNameOf(c);
            return made;
        }

        /// <summary>
        /// The name printed on a printing that isn't the card's own (Scryfall "flavor_name"; a two-faced card's per face,
        /// "A // B"); "" when it's printed with its own name.
        /// </summary>
        private static string FlavorNameOf(JsonElement c)
        {
            string top = GetString(c, "flavor_name");
            if (top.Length > 0) return top;
            var sides = Sides(c).Select(f => GetString(f, "flavor_name")).ToList();
            return sides.Any(s => s.Length > 0) ? string.Join(" // ", sides.Where(s => s.Length > 0)) : string.Empty;
        }

        /// <summary>A full card (Cards, the online pool, Oversized).</summary>
        private static T ParsePoolCard<T>(JsonElement c) where T : PoolCardBase, new()
        {
            var prices = ParsePrices(c);
            return new T
            {
                ScryfallId = GetString(c, "id"),
                OracleId = GetString(c, "oracle_id"),
                Name = GetString(c, "name"),
                ManaCost = SidesCost(c),
                ManaValue = GetDouble(c, "cmc"),
                TypeLine = GetString(c, "type_line"),
                OracleText = SidesText(c, "oracle_text"),
                FlavorText = SidesText(c, "flavor_text"),
                Power = SidesValue(c, "power"),
                Toughness = SidesValue(c, "toughness"),
                LoyaltyOrDefense = LoyaltyOrDefense(c),
                Colors = GetStringArray(c, "colors"),
                ColorIdentity = GetStringArray(c, "color_identity"),
                SetCode = GetString(c, "set").ToUpper(),
                SetName = GetString(c, "set_name"),
                SetType = GetString(c, "set_type"),
                CollectorNumber = GetString(c, "collector_number"),
                Rarity = GetString(c, "rarity"),
                Artist = GetString(c, "artist"),
                ImageSmallUrl = GetImageUri(c, "normal"),
                ImageNormalUrl = GetImageUri(c, "normal"),
                ImageBackUrl = GetBackFaceImageUri(c, "normal"),
                Layout = GetString(c, "layout"),
                IsFoil = HasFinish(c, "foil"),
                IsNonFoil = HasFinish(c, "nonfoil"),
                IsEtched = HasFinish(c, "etched"),
                IsToken = false,
                ReleasedAt = GetString(c, "released_at"),
                PricesJson = GetRawJson(c, "prices"),
                LegalitiesJson = GetRawJson(c, "legalities"),
                Keywords = GetStringArray(c, "keywords", "|"),
                IsGameChanger = GetBool(c, "game_changer"),
                TokenIds = GetTokenIds(c),
                LocalImagePath = string.Empty,
                PriceUsd = prices.usd,
                PriceUsdFoil = prices.usdFoil,
                PriceUsdEtched = prices.usdEtched,
                PriceEur = prices.eur,
                PriceEurFoil = prices.eurFoil,
                PriceTix = prices.tix
            };
        }

        private static TokenCard ParseTokenCard(JsonElement c) => new()
        {
            ScryfallId = GetString(c, "id"),
            ProducedMana = GetStringArray(c, "produced_mana"),
            OracleId = GetString(c, "oracle_id"),
            Name = GetString(c, "name"),
            TypeLine = GetString(c, "type_line"),
            OracleText = SidesText(c, "oracle_text"),
            FlavorText = SidesText(c, "flavor_text"),
            Power = SidesValue(c, "power"),
            Toughness = SidesValue(c, "toughness"),
            Colors = GetStringArray(c, "colors"),
            ColorIdentity = GetStringArray(c, "color_identity"),
            SetCode = GetString(c, "set").ToUpper(),
            SetName = GetString(c, "set_name"),
            SetType = GetString(c, "set_type"),
            CollectorNumber = GetString(c, "collector_number"),
            Rarity = GetString(c, "rarity"),
            Artist = GetString(c, "artist"),
            ImageSmallUrl = GetImageUri(c, "normal"),
            ImageNormalUrl = GetImageUri(c, "normal"),
            Layout = GetString(c, "layout"),
            ImageStatus = GetString(c, "image_status"),
            IsFoil = HasFinish(c, "foil"),
            IsNonFoil = HasFinish(c, "nonfoil"),
                IsEtched = HasFinish(c, "etched"),
            ReleasedAt = GetString(c, "released_at"),
            LocalImagePath = string.Empty
        };

        private static PlanarCard ParsePlanarCard(JsonElement c) => new()
        {
            ScryfallId = GetString(c, "id"),
            OracleId = GetString(c, "oracle_id"),
            Name = GetString(c, "name"),
            TypeLine = GetString(c, "type_line"),
            OracleText = SidesText(c, "oracle_text"),
            FlavorText = SidesText(c, "flavor_text"),
            SetCode = GetString(c, "set").ToUpper(),
            SetName = GetString(c, "set_name"),
            SetType = GetString(c, "set_type"),
            CollectorNumber = GetString(c, "collector_number"),
            Rarity = GetString(c, "rarity"),
            Artist = GetString(c, "artist"),
            ImageSmallUrl = GetImageUri(c, "normal"),
            ImageNormalUrl = GetImageUri(c, "normal"),
            Layout = GetString(c, "layout"),
            IsFoil = HasFinish(c, "foil"),
            IsNonFoil = HasFinish(c, "nonfoil"),
                IsEtched = HasFinish(c, "etched"),
            ReleasedAt = GetString(c, "released_at"),
            LocalImagePath = string.Empty
        };

        private static SchemeCard ParseSchemeCard(JsonElement c) => new()
        {
            ScryfallId = GetString(c, "id"),
            OracleId = GetString(c, "oracle_id"),
            Name = GetString(c, "name"),
            TypeLine = GetString(c, "type_line"),
            OracleText = SidesText(c, "oracle_text"),
            FlavorText = SidesText(c, "flavor_text"),
            SetCode = GetString(c, "set").ToUpper(),
            SetName = GetString(c, "set_name"),
            SetType = GetString(c, "set_type"),
            CollectorNumber = GetString(c, "collector_number"),
            Rarity = GetString(c, "rarity"),
            Artist = GetString(c, "artist"),
            ImageSmallUrl = GetImageUri(c, "normal"),
            ImageNormalUrl = GetImageUri(c, "normal"),
            Layout = GetString(c, "layout"),
            IsFoil = HasFinish(c, "foil"),
            IsNonFoil = HasFinish(c, "nonfoil"),
                IsEtched = HasFinish(c, "etched"),
            ReleasedAt = GetString(c, "released_at"),
            LocalImagePath = string.Empty
        };

        private static VanguardCard ParseVanguardCard(JsonElement c) => new()
        {
            ScryfallId = GetString(c, "id"),
            OracleId = GetString(c, "oracle_id"),
            Name = GetString(c, "name"),
            TypeLine = GetString(c, "type_line"),
            OracleText = SidesText(c, "oracle_text"),
            FlavorText = SidesText(c, "flavor_text"),
            SetCode = GetString(c, "set").ToUpper(),
            SetName = GetString(c, "set_name"),
            SetType = GetString(c, "set_type"),
            CollectorNumber = GetString(c, "collector_number"),
            Rarity = GetString(c, "rarity"),
            Artist = GetString(c, "artist"),
            ImageSmallUrl = GetImageUri(c, "normal"),
            ImageNormalUrl = GetImageUri(c, "normal"),
            Layout = GetString(c, "layout"),
            IsFoil = HasFinish(c, "foil"),
            IsNonFoil = HasFinish(c, "nonfoil"),
                IsEtched = HasFinish(c, "etched"),
            ReleasedAt = GetString(c, "released_at"),
            HandModifier = GetString(c, "hand_modifier"),
            LifeModifier = GetString(c, "life_modifier"),
            LocalImagePath = string.Empty
        };

        private static FrontCard ParseFrontCard(JsonElement c) => new()
        {
            ScryfallId = GetString(c, "id"),
            OracleId = GetString(c, "oracle_id"),
            Name = GetString(c, "name"),
            TypeLine = GetString(c, "type_line"),
            OracleText = SidesText(c, "oracle_text"),
            FlavorText = SidesText(c, "flavor_text"),
            SetCode = GetString(c, "set").ToUpper(),
            SetName = GetString(c, "set_name"),
            SetType = GetString(c, "set_type"),
            CollectorNumber = GetString(c, "collector_number"),
            Rarity = GetString(c, "rarity"),
            Artist = GetString(c, "artist"),
            ImageSmallUrl = GetImageUri(c, "normal"),
            ImageNormalUrl = GetImageUri(c, "normal"),
            Layout = GetString(c, "layout"),
            IsFoil = HasFinish(c, "foil"),
            IsNonFoil = HasFinish(c, "nonfoil"),
            IsEtched = HasFinish(c, "etched"),
            ReleasedAt = GetString(c, "released_at"),
            LocalImagePath = string.Empty
        };

        private static ArtSeriesCard ParseArtSeriesCard(JsonElement c) => new()
        {
            ScryfallId = GetString(c, "id"),
            OracleId = GetString(c, "oracle_id"),
            Name = GetString(c, "name"),
            TypeLine = GetString(c, "type_line"),
            FlavorText = SidesText(c, "flavor_text"),
            SetCode = GetString(c, "set").ToUpper(),
            SetName = GetString(c, "set_name"),
            SetType = GetString(c, "set_type"),
            CollectorNumber = GetString(c, "collector_number"),
            Rarity = GetString(c, "rarity"),
            Artist = GetString(c, "artist"),
            ImageSmallUrl = GetImageUri(c, "normal"),
            ImageNormalUrl = GetImageUri(c, "normal"),
            Layout = GetString(c, "layout"),
            IsFoil = HasFinish(c, "foil"),
            IsNonFoil = HasFinish(c, "nonfoil"),
                IsEtched = HasFinish(c, "etched"),
            ReleasedAt = GetString(c, "released_at"),
            LocalImagePath = string.Empty
        };

        private static ConspiracyCard ParseConspiracyCard(JsonElement c) => new()
        {
            ScryfallId = GetString(c, "id"),
            OracleId = GetString(c, "oracle_id"),
            Name = GetString(c, "name"),
            TypeLine = GetString(c, "type_line"),
            OracleText = SidesText(c, "oracle_text"),
            FlavorText = SidesText(c, "flavor_text"),
            SetCode = GetString(c, "set").ToUpper(),
            SetName = GetString(c, "set_name"),
            SetType = GetString(c, "set_type"),
            CollectorNumber = GetString(c, "collector_number"),
            Rarity = GetString(c, "rarity"),
            Artist = GetString(c, "artist"),
            ManaCost = GetString(c, "mana_cost"),
            ManaValue = GetDouble(c, "cmc"),
            ColorIdentity = GetStringArray(c, "color_identity"),
            Colors = GetStringArray(c, "colors"),
            ImageSmallUrl = GetImageUri(c, "normal"),
            ImageNormalUrl = GetImageUri(c, "normal"),
            Layout = GetString(c, "layout"),
            IsFoil = HasFinish(c, "foil"),
            IsNonFoil = HasFinish(c, "nonfoil"),
                IsEtched = HasFinish(c, "etched"),
            ReleasedAt = GetString(c, "released_at"),
            LocalImagePath = string.Empty
        };

        // ════════════════════════════════════════════════════════════════════
        // PRICE PARSER
        // ════════════════════════════════════════════════════════════════════
        private static (decimal? usd, decimal? usdFoil, decimal? usdEtched,
            decimal? eur, decimal? eurFoil, decimal? tix)
            ParsePrices(JsonElement card)
        {
            if (!card.TryGetProperty("prices", out var prices))
                return (null, null, null, null, null, null);

            return (
                GetDecimal(prices, "usd"),
                GetDecimal(prices, "usd_foil"),
                GetDecimal(prices, "usd_etched"),
                GetDecimal(prices, "eur"),
                GetDecimal(prices, "eur_foil"),
                GetDecimal(prices, "tix")
            );
        }

        private static decimal? GetDecimal(JsonElement el, string prop)
        {
            if (!el.TryGetProperty(prop, out var v)) return null;
            if (v.ValueKind == JsonValueKind.Null) return null;
            if (v.ValueKind == JsonValueKind.String)
            {
                string? s = v.GetString();
                if (string.IsNullOrEmpty(s)) return null;
                if (decimal.TryParse(s,
                    System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out decimal d))
                    return d;
            }
            if (v.ValueKind == JsonValueKind.Number)
                return v.GetDecimal();
            return null;
        }

        // ════════════════════════════════════════════════════════════════════
        // CARD ENUMERATOR — streams from JSONL.gz or legacy JSON array
        // ════════════════════════════════════════════════════════════════════
        private static async IAsyncEnumerable<JsonElement> EnumerateCardsAsync(
            string filePath, bool isGzip,
            [System.Runtime.CompilerServices.EnumeratorCancellation]
            CancellationToken ct)
        {
            if (isGzip)
            {
                // JSONL format: one JSON object per line, gzipped
                await using var fs = File.OpenRead(filePath);
                await using var gz = new GZipStream(fs, CompressionMode.Decompress);
                using var reader = new StreamReader(gz);

                string? line;
                while ((line = await reader.ReadLineAsync(ct)) != null)
                {
                    ct.ThrowIfCancellationRequested();
                    if (string.IsNullOrWhiteSpace(line)) continue;

                    using var doc = JsonDocument.Parse(line);
                    // Clone so the element outlives the disposed doc
                    yield return doc.RootElement.Clone();
                }
            }
            else
            {
                // Legacy JSON array format
                await using var fs = File.OpenRead(filePath);
                using var doc = await JsonDocument.ParseAsync(fs,
                    new JsonDocumentOptions { AllowTrailingCommas = true }, ct);

                foreach (var card in doc.RootElement.EnumerateArray())
                {
                    ct.ThrowIfCancellationRequested();
                    yield return card;
                }
            }
        }

        // ════════════════════════════════════════════════════════════════════
        // BATCH FLUSH
        // ════════════════════════════════════════════════════════════════════
        private static async Task FlushBatchAsync<T>(
            List<T> batch, CancellationToken ct) where T : class
        {
            using var db = PoolDb();
            await db.Set<T>().AddRangeAsync(batch, ct);
            await db.SaveChangesAsync(ct);
        }

        // ════════════════════════════════════════════════════════════════════
        // JSON HELPERS
        // ════════════════════════════════════════════════════════════════════
        private static string GetString(JsonElement el, string prop)
        {
            if (el.TryGetProperty(prop, out var v) &&
                v.ValueKind == JsonValueKind.String)
                return v.GetString() ?? string.Empty;
            return string.Empty;
        }

        // ── Two-sided cards (double-faced, adventure, split, flip) ──────────
        // Scryfall keeps their text, cost and power per side ("card_faces")
        // and leaves the card-level field out. These read the card-level value
        // when there is one, else join the sides with " // " like the type
        // line ("Creature // Land"). Power, toughness and loyalty keep a "—"
        // for a side without one (a creature // land card: "6 // —").

        /// <summary>The card's sides, or nothing for a one-sided card.</summary>
        private static IEnumerable<JsonElement> Sides(JsonElement c)
        {
            if (c.TryGetProperty("card_faces", out var faces) && faces.ValueKind == JsonValueKind.Array)
                foreach (var face in faces.EnumerateArray()) yield return face;
        }

        /// <summary>
        /// Rules or flavor text: front side, a "//" line, back side. A side
        /// without text keeps its place (empty), so the detail views can show
        /// each side's own text when the card is flipped.
        /// </summary>
        private static string SidesText(JsonElement c, string prop)
        {
            if (c.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String)
                return v.GetString() ?? string.Empty;
            var sides = Sides(c).Select(f => GetString(f, prop)).ToList();
            return sides.All(s => s.Length == 0) ? string.Empty : string.Join(CardFaces.TextSeparator, sides);
        }

        /// <summary>Mana cost: "{1}{W} // {3}{W}"; a side with no cost (a land back, a transformed side) is left out.</summary>
        private static string SidesCost(JsonElement c)
        {
            string top = GetString(c, "mana_cost");
            if (top.Length > 0) return top;
            return string.Join(CardFaces.Separator, Sides(c).Select(f => GetString(f, "mana_cost")).Where(s => s.Length > 0));
        }

        /// <summary>Power or toughness: "1 // 5", "6 // —"; empty when no side has one.</summary>
        private static string SidesValue(JsonElement c, string prop)
        {
            string top = GetString(c, prop);
            if (top.Length > 0) return top;
            return JoinSides(Sides(c).Select(f => GetString(f, prop)));
        }

        /// <summary>A planeswalker's loyalty or a Battle's defense, per side the same way.</summary>
        private static string LoyaltyOrDefense(JsonElement c)
        {
            static string Of(JsonElement e)
            {
                string l = GetString(e, "loyalty");
                return l.Length > 0 ? l : GetString(e, "defense");
            }
            string top = Of(c);
            if (top.Length > 0) return top;
            return JoinSides(Sides(c).Select(Of));
        }

        /// <summary>Per-side values joined ("—" for a side without one); empty when no side has one.</summary>
        private static string JoinSides(IEnumerable<string> values)
        {
            var list = values.ToList();
            if (list.All(s => s.Length == 0)) return string.Empty;
            if (list.Count < 2) return list[0];
            return string.Join(CardFaces.Separator, list.Select(s => s.Length > 0 ? s : CardFaces.None));
        }

        private static double GetDouble(JsonElement el, string prop)
        {
            if (el.TryGetProperty(prop, out var v) &&
                v.ValueKind == JsonValueKind.Number)
                return v.GetDouble();
            return 0;
        }

        /// <summary>
        /// Does this printing exist in this finish? Reads Scryfall's "finishes"
        /// array ("nonfoil", "foil", "etched", "glossy"). The old top-level
        /// foil/nonfoil booleans are deprecated and say nothing about etched
        /// (an etched-only card reports foil=false AND nonfoil=false), so they
        /// are only a fallback for data without a finishes array.
        /// </summary>
        private static bool HasFinish(JsonElement c, string finish)
        {
            if (c.TryGetProperty("finishes", out var f) && f.ValueKind == JsonValueKind.Array)
            {
                foreach (var x in f.EnumerateArray())
                    if (x.ValueKind == JsonValueKind.String &&
                        string.Equals(x.GetString(), finish, StringComparison.OrdinalIgnoreCase))
                        return true;
                return false;
            }
            return finish is "foil" or "nonfoil" && GetBool(c, finish);
        }

        /// <summary>
        /// Scryfall IDs of the tokens a card makes: its "all_parts" entries with
        /// component "token" (the card itself left out), space-separated.
        /// </summary>
        private static string GetTokenIds(JsonElement c)
        {
            if (!c.TryGetProperty("all_parts", out var parts) || parts.ValueKind != JsonValueKind.Array)
                return string.Empty;
            string self = GetString(c, "id");
            var ids = new List<string>();
            foreach (var p in parts.EnumerateArray())
            {
                if (GetString(p, "component") != "token") continue;
                string id = GetString(p, "id");
                if (id.Length > 0 && id != self && !ids.Contains(id)) ids.Add(id);
            }
            return string.Join(" ", ids);
        }

        private static bool GetBool(JsonElement el, string prop)
        {
            if (el.TryGetProperty(prop, out var v))
                return v.ValueKind == JsonValueKind.True;
            return false;
        }

        private static string GetStringArray(JsonElement el, string prop,
            string separator = "")
        {
            if (!el.TryGetProperty(prop, out var arr) ||
                arr.ValueKind != JsonValueKind.Array)
                return string.Empty;

            var parts = new List<string>();
            foreach (var item in arr.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String)
                    parts.Add(item.GetString() ?? string.Empty);

            return string.Join(separator, parts);
        }

        private static string GetRawJson(JsonElement el, string prop)
        {
            if (el.TryGetProperty(prop, out var v))
                return v.ToString();
            return string.Empty;
        }

        /// <summary>
        /// The image_uris keys to try for a size, newest first. Scryfall moved to WebP on 2026-10-14 and ends most JPEGs on 2027-01-01:
        /// the medium JPEG stays, under the new key "jpeg" (the same picture "normal" was). BoE shows JPEGs (Windows may not read WebP),
        /// so "normal" means "jpeg", then the old "normal" (GitHub issue #7).
        /// </summary>
        public static string[] ImageKeys(string size) => size == "normal" ? new[] { "jpeg", "normal" } : new[] { size };

        private static string? FirstKey(JsonElement uris, string size)
        {
            foreach (var key in ImageKeys(size))
                if (uris.TryGetProperty(key, out var uri) && uri.GetString() is { Length: > 0 } u) return u;
            return null;
        }

        private static string GetImageUri(JsonElement el, string size)
        {
            if (el.TryGetProperty("image_uris", out var uris) && FirstKey(uris, size) is { } own)
                return own;

            if (el.TryGetProperty("card_faces", out var faces))
            {
                foreach (var face in faces.EnumerateArray())
                {
                    if (face.TryGetProperty("image_uris", out var fu) && FirstKey(fu, size) is { } front)
                        return front;
                    break;
                }
            }

            return string.Empty;
        }

        private static string GetBackFaceImageUri(JsonElement el, string size)
        {
            // Returns the second card face image (back face for DFCs)
            if (el.TryGetProperty("card_faces", out var faces))
            {
                int idx = 0;
                foreach (var face in faces.EnumerateArray())
                {
                    if (idx == 1 && face.TryGetProperty("image_uris", out var fu) && FirstKey(fu, size) is { } back)
                        return back;
                    idx++;
                }
            }
            return string.Empty;
        }

        // ════════════════════════════════════════════════════════════════════
        // UTILITY
        // ════════════════════════════════════════════════════════════════════
        // ════════════════════════════════════════════════════════════════════
        // KEYWORD CATALOGS — fetches Scryfall keyword/ability-word catalogs
        // ════════════════════════════════════════════════════════════════════

        public async Task FetchAndMergeKeywordCatalogsAsync(
            ImportResult result,
            IProgress<ImportProgress> progress,
            CancellationToken ct)
        {
            List<string>? abilities = null;
            List<string>? actions = null;
            List<string>? abilityWords = null;

            try
            {
                Report(progress, "Updating keyword dictionary…", 96,
                    "Fetching keyword abilities…");
                abilities = await FetchCatalogAsync(
                    "https://api.scryfall.com/catalog/keyword-abilities", ct);
                result.KeywordAbilitiesCount = abilities?.Count ?? 0;

                Report(progress, "Updating keyword dictionary…", 97,
                    "Fetching keyword actions…");
                await Task.Delay(100, ct);           // Scryfall rate-limit courtesy
                actions = await FetchCatalogAsync(
                    "https://api.scryfall.com/catalog/keyword-actions", ct);
                result.KeywordActionsCount = actions?.Count ?? 0;

                Report(progress, "Updating keyword dictionary…", 98,
                    "Fetching ability words…");
                await Task.Delay(100, ct);
                abilityWords = await FetchCatalogAsync(
                    "https://api.scryfall.com/catalog/ability-words", ct);
                result.AbilityWordsCount = abilityWords?.Count ?? 0;
            }
            catch (OperationCanceledException) { throw; }
            catch
            {
                // Non-fatal — the keyword catalog is a nice-to-have
            }

            // The official rules text for every keyword (Wizards' Comprehensive
            // Rules). Non-fatal: the dictionary keeps the last good copy.
            try
            {
                Report(progress, "Updating keyword dictionary…", 99,
                    "Downloading the Comprehensive Rules…");
                await ComprehensiveRulesService.DownloadAsync(ct);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Comprehensive Rules download: {ex.Message}");
            }

            // Merge catalogs + pool-discovered keywords into the dictionary
            Report(progress, "Updating keyword dictionary…", 99,
                "Merging keywords…");
            KeywordIndex.Reset();                    // new cards: rebuilt on next use
            MtgKeywordService.RulesChanged();
            MtgKeywordService.Reset();
            MtgKeywordService.RefreshFromPool();
            result.NewKeywordsDiscovered =
                MtgKeywordService.MergeScryfallCatalogs(
                    abilities, actions, abilityWords);
            MtgKeywordService.ExtractReminderTextsFromPool();
            MtgKeywordService.SaveToCache();
        }

        /// <summary>
        /// Fetches a single Scryfall catalog endpoint and returns its data array.
        /// </summary>
        private async Task<List<string>?> FetchCatalogAsync(
            string url, CancellationToken ct)
        {
            var response = await _http.GetAsync(url, ct);
            response.EnsureSuccessStatusCode();
            using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var root = doc.RootElement;
            if (root.TryGetProperty("data", out var dataArray)
                && dataArray.ValueKind == JsonValueKind.Array)
            {
                return dataArray.EnumerateArray()
                    .Where(e => e.ValueKind == JsonValueKind.String)
                    .Select(e => e.GetString()!)
                    .ToList();
            }
            return null;
        }

        /// <summary>
        /// Save a downloaded file whole: write a temporary copy, then swap it in.
        /// A cancel or failure mid-write leaves no half file behind (a half
        /// symbol would count as "already downloaded" and never be fixed).
        /// </summary>
        private static async Task WriteWholeAsync(string path, byte[] bytes, CancellationToken ct)
        {
            string tmp = path + ".part";
            try
            {
                await File.WriteAllBytesAsync(tmp, bytes, ct);
                File.Move(tmp, path, overwrite: true);
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        private static void Report(IProgress<ImportProgress> p,
            string step, int pct, string detail = "")
        {
            p.Report(new ImportProgress
            {
                Step = step,
                Percentage = pct,
                Detail = detail
            });
        }

        private static string EnsureFolder(string path)
        {
            if (!Directory.Exists(path)) Directory.CreateDirectory(path);
            return path;
        }

        // ══════════════════════════════════════════════════════════════════
        // RULINGS BULK DOWNLOAD
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Downloads all rulings from Scryfall's bulk-data endpoint and stores
        /// them in rulings.db. Each ruling is a (ScryfallId, date, comment) row.
        /// </summary>
        public async Task<int> DownloadRulingsAsync(
            IProgress<ImportProgress> progress, CancellationToken ct)
        {
            progress.Report(new ImportProgress
            { Percentage = 5, Step = "Fetching rulings download URL…", Detail = "" });

            // Get the bulk data URL for rulings — try direct endpoint first,
            // fall back to listing all bulk data types and finding "rulings".
            string bulkUrl;
            try
            {
                // Try direct: /bulk-data/rulings
                var resp = await _http.GetAsync(
                    "https://api.scryfall.com/bulk-data/rulings", ct);

                if (resp.IsSuccessStatusCode)
                {
                    var json = await resp.Content.ReadAsStringAsync(ct);
                    using var doc = System.Text.Json.JsonDocument.Parse(json);
                    // Prefer JSONL (Scryfall retired plain JSON July 2026)
                    if (doc.RootElement.TryGetProperty("jsonl_download_uri", out var juri))
                        bulkUrl = juri.GetString() ?? "";
                    else if (doc.RootElement.TryGetProperty("download_uri", out var uri))
                        bulkUrl = uri.GetString() ?? "";
                    else
                        bulkUrl = "";
                }
                else
                    bulkUrl = "";

                // Fallback: list all bulk data and find rulings
                if (string.IsNullOrEmpty(bulkUrl))
                {
                    resp = await _http.GetAsync(
                        "https://api.scryfall.com/bulk-data", ct);
                    resp.EnsureSuccessStatusCode();
                    var json = await resp.Content.ReadAsStringAsync(ct);
                    using var doc = System.Text.Json.JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("data", out var data))
                    {
                        foreach (var item in data.EnumerateArray())
                        {
                            var typeProp = item.TryGetProperty("type", out var t)
                                ? t.GetString() : "";
                            if (typeProp == "rulings")
                            {
                                // Prefer JSONL
                                bulkUrl = item.TryGetProperty("jsonl_download_uri", out var jdu)
                                    ? jdu.GetString() ?? "" : "";
                                if (string.IsNullOrEmpty(bulkUrl))
                                    bulkUrl = item.TryGetProperty("download_uri", out var du)
                                        ? du.GetString() ?? "" : "";
                                break;
                            }
                        }
                    }
                }

                if (string.IsNullOrEmpty(bulkUrl))
                    throw new Exception("Could not find rulings download URL from Scryfall.");
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex.Message.Contains("Could not find"))
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new Exception($"Failed to get rulings URL: {ex.Message}");
            }

            // Download the rulings file (may be JSONL gzipped or plain JSON)
            progress.Report(new ImportProgress { Percentage = 15, Step = "Downloading rulings…", Detail = "" });
            string ext = bulkUrl.Contains(".jsonl") ? ".jsonl.gz" : ".json";
            string tempFile = Path.Combine(Path.GetTempPath(), $"scryfall_rulings{ext}");
            bool isGzip = ext.EndsWith(".gz");
            try
            {
                using var stream = await _http.GetStreamAsync(bulkUrl, ct);
                using var fs = new FileStream(tempFile, FileMode.Create);
                await stream.CopyToAsync(fs, ct);
            }
            catch (OperationCanceledException) { throw; }   // Cancel, not a failure
            catch (Exception ex)
            {
                throw new Exception($"Failed to download rulings: {ex.Message}");
            }

            // Parse and import into rulings.db using the same JSONL/JSON
            // enumerator that handles card bulk data.
            progress.Report(new ImportProgress { Percentage = 50, Step = "Importing rulings…", Detail = "" });
            int count = 0;
            // Work on a temporary copy of rulings.db; swapped in only when finished.
            var stage = DatabaseStaging.Begin(Data.RulingsDbContext.DefaultPath);
            try
            {
                using (var db = new Data.RulingsDbContext(stage.WorkingPath))
                {
                db.EnsureCreated();

                // Clear existing rulings (full refresh)
                db.Database.ExecuteSqlRaw("DELETE FROM CardRulings");

                var batch = new List<Data.CardRuling>(1000);
                await foreach (var item in EnumerateCardsAsync(tempFile, isGzip, ct))
                {
                    ct.ThrowIfCancellationRequested();

                    // Scryfall rulings bulk has: object, oracle_id, source, published_at, comment
                    string oracleId = item.TryGetProperty("oracle_id", out var oid)
                        ? oid.GetString() ?? "" : "";
                    string publishedAt = item.TryGetProperty("published_at", out var pa)
                        ? pa.GetString() ?? "" : "";
                    string comment = item.TryGetProperty("comment", out var cm)
                        ? cm.GetString() ?? "" : "";

                    if (string.IsNullOrEmpty(oracleId) || string.IsNullOrEmpty(comment))
                        continue;

                    batch.Add(new Data.CardRuling
                    {
                        ScryfallId = oracleId, // store oracle_id — we'll look up by it
                        PublishedAt = publishedAt,
                        Comment = comment
                    });

                    if (batch.Count >= 1000)
                    {
                        db.CardRulings.AddRange(batch);
                        await db.SaveChangesAsync(ct);
                        db.ChangeTracker.Clear();          // don't keep 78K rulings tracked
                        count += batch.Count;
                        batch.Clear();
                        progress.Report(new ImportProgress
                        {
                            Percentage = 50 + Math.Min(45, count / 500),
                            Step = "Importing rulings…",
                            Detail = $"{count:N0} rulings imported"
                        });
                    }
                }

                if (batch.Count > 0)
                {
                    db.CardRulings.AddRange(batch);
                    await db.SaveChangesAsync(ct);
                    count += batch.Count;
                }
                }

                if (count == 0)
                    throw new InvalidOperationException("No rulings were imported. Your rulings were not changed.");

                ct.ThrowIfCancellationRequested();
                progress.Report(new ImportProgress { Percentage = 98, Step = "Saving rulings…", Detail = $"{count:N0} rulings imported" });
                stage.Commit();
            }
            finally
            {
                stage.Abort();                             // no-op after a Commit
                try { File.Delete(tempFile); } catch { }
            }

            progress.Report(new ImportProgress
            {
                Percentage = 100,
                Step = "Rulings download complete!",
                Detail = $"{count:N0} rulings imported"
            });
            return count;
        }
    }
}