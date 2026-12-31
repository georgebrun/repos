using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace BreakersOfE.Services
{
    /// <summary>The user's settings (Settings.json). The Settings window edits these.</summary>
    public sealed class AppSettings
    {
        /// <summary>
        /// Trade %: the share of market price a card shop pays in trade
        /// credit. Trade Value = market × Trade %. Approved default: 70%.
        /// </summary>
        public int TradePercent { get; set; } = AppSettingsService.DefaultTradePercent;

        /// <summary>Language new cards go in as (Edit pages, imports that don't say).</summary>
        public string DefaultLanguage { get; set; } = Models.CardLanguage.Default;

        /// <summary>Condition new cards go in as.</summary>
        public string DefaultCondition { get; set; } = Models.CardCondition.Default;

        /// <summary>
        /// Keep pictures of YOUR cards (collection, Trade Binder, Want List,
        /// decks) on disk, so they show offline. Downloaded in the background
        /// as cards are added.
        /// </summary>
        public bool SaveMyPictures { get; set; } = true;

        /// <summary>
        /// Also keep every other picture you look at (the Pool's). Off: those
        /// are shown from the internet and not saved.
        /// </summary>
        public bool SaveViewedPictures { get; set; }

        /// <summary>
        /// The Program Tour starts when BoE opens. Off after the tour's Do Not
        /// Show Again or its last stop; Settings → Restart Tour turns it back on.
        /// </summary>
        public bool ShowTour { get; set; } = true;

        /// <summary>The printer last used for slips (picked first next time; "" = Windows' default).</summary>
        public string SlipPrinter { get; set; } = "";

        /// <summary>
        /// At startup, look for a newer release of BoE on GitHub (quietly: a
        /// message only when there is one). Settings → About can turn it off.
        /// </summary>
        public bool CheckForNewVersions { get; set; } = true;

        /// <summary>When this data folder was converted from v1 (null: it never held v1 data).</summary>
        public DateTime? ConvertedFromV1 { get; set; }

        /// <summary>
        /// Converted from v1, and the foil rows still to sort out once the card
        /// data is in (etched-only printings, and the foil-or-etched review).
        /// </summary>
        public bool FinishReviewPending { get; set; }

        /// <summary>The page the app opens on: pool, collection, decks, sets or keywords.</summary>
        public string StartPage { get; set; } = "pool";

        /// <summary>Settings → Phone Lists: keep "BoE Lists.json" (Trade Binder and Want List) up to date for the phone.</summary>
        public bool PhoneListsOn { get; set; }

        /// <summary>Where "BoE Lists.json" goes ("" = OneDrive\Breakers of E when there's a OneDrive).</summary>
        public string PhoneListsFolder { get; set; } = "";

        /// <summary>The Phone Lists window was shown on the Trade Binder / Want List and "Don't show this again" ticked.</summary>
        public bool PhoneListsOffered { get; set; }

        /// <summary>Phone lists by Dropbox: the sign-in that lasts (encrypted for this Windows user; "" = not connected).</summary>
        public string DropboxToken { get; set; } = "";

        /// <summary>Phone lists by Dropbox: whose Dropbox ("George Brun"), for Settings.</summary>
        public string DropboxAccount { get; set; } = "";

        /// <summary>Suggested Tokens: offer your two-sided tokens before your single-sided ones (the window's Prefer choice).</summary>
        public bool PreferTwoSidedTokens { get; set; }

        /// <summary>
        /// Settings → Hidden sets: set codes (any table: cards, tokens, art
        /// series …) left out of the Card Pool's tables and searches and the
        /// Edit pages' card lists. Still in the database; your collection
        /// and decks show every card you have. See <see cref="HiddenSets"/>.
        /// </summary>
        public System.Collections.Generic.List<string> HiddenSets { get; set; } = new();

        /// <summary>The Sets page shows hidden sets (greyed). Off: they're left off the page.</summary>
        public bool SetsShowHidden { get; set; } = true;

        /// <summary>Remind to Update Database after this many days (0 = never).</summary>
        public int UpdateReminderDays { get; set; } = 14;

        /// <summary>App theme: "Dark" (default), "Light", "System" (follow Windows) or "Custom". The card tables keep their light rows in all of them.</summary>
        public string Theme { get; set; } = "Dark";

        /// <summary>Custom colour presets (at least one, "Custom").</summary>
        public System.Collections.Generic.List<ColorPreset> Presets { get; set; } = new() { new ColorPreset() };

        /// <summary>The preset Custom uses.</summary>
        public string CustomPreset { get; set; } = "Custom";

        /// <summary>The preset Custom uses (the first one if the name isn't found).</summary>
        public ColorPreset ActivePreset() =>
            Presets.FirstOrDefault(p => string.Equals(p.Name, CustomPreset, StringComparison.OrdinalIgnoreCase)) ?? Presets[0];
    }

    /// <summary>
    /// App-wide user settings, stored in Documents\Breakers of E\Settings.json.
    /// Read anywhere through <see cref="Current"/>; a missing or damaged file
    /// gives the defaults (it never stops the app). The Settings window
    /// (to be built) changes them through <see cref="Save"/>.
    /// </summary>
    public static class AppSettingsService
    {
        public const int DefaultTradePercent = 70;

        /// <summary>The start pages Settings offers (value, label).</summary>
        public static readonly (string Value, string Label)[] StartPages =
        {
            ("pool", "Card Pool — Cards"),
            ("collection", "Collection — Cards"),
            ("decks", "Decks"),
            ("sets", "Sets"),
            ("keywords", "Keyword Dictionary"),
        };

        private static string FilePath => Path.Combine(AppFolderService.RootFolder, "Settings.json");
        private static readonly JsonSerializerOptions _json = new() { WriteIndented = true };
        private static AppSettings? _current;

        /// <summary>Raised after the settings are saved.</summary>
        public static event Action? Changed;

        public static AppSettings Current => _current ??= Load();

        /// <summary>Trade % as a fraction (0.70), kept within 1–100%.</summary>
        public static decimal TradeFraction => Math.Clamp(Current.TradePercent, 1, 100) / 100m;

        private static AppSettings Load()
        {
            try
            {
                if (File.Exists(FilePath) &&
                    JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), _json) is { } s)
                {
                    if (s.TradePercent < 1 || s.TradePercent > 100) s.TradePercent = DefaultTradePercent;
                    // Anything unknown (hand-edited, older file) falls back to the default.
                    if (!Models.CardLanguage.All.Contains(s.DefaultLanguage)) s.DefaultLanguage = Models.CardLanguage.Default;
                    if (!Models.CardCondition.All.Contains(s.DefaultCondition)) s.DefaultCondition = Models.CardCondition.Default;
                    if (!StartPages.Any(p => p.Value == s.StartPage)) s.StartPage = "pool";
                    s.UpdateReminderDays = Math.Clamp(s.UpdateReminderDays, 0, 365);
                    s.Theme = ThemeService.Parse(s.Theme).ToString();
                    s.Presets = ColorPreset.Clean(s.Presets);
                    s.HiddenSets = (s.HiddenSets ?? new()).Where(c => !string.IsNullOrWhiteSpace(c))
                                   .Select(c => c.Trim().ToLowerInvariant()).Distinct().ToList();
                    s.CustomPreset = s.ActivePreset().Name;
                    return s;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Settings load failed: {ex.Message}");
            }
            return new AppSettings();
        }

        public static void Save(AppSettings settings)
        {
            _current = settings;
            try { SafeFile.WriteAllText(FilePath, JsonSerializer.Serialize(settings, _json)); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Settings save failed: {ex.Message}");
            }
            Changed?.Invoke();
        }
    }
}
