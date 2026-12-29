using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using BreakersOfE.Services;

namespace BreakersOfE.Playtest
{
    /// <summary>What an ability button does.</summary>
    public enum AbilityUse
    {
        /// <summary>Pays its costs and does what the table can read (the rest is logged for you).</summary>
        Do,
        /// <summary>Only logs what it says: you do it all.</summary>
        Remind,
        /// <summary>No ability buttons.</summary>
        Off,
    }

    /// <summary>
    /// The playtest table's own settings (the ⚙ button on the table), kept
    /// apart from BoE's: Tabletop\PlaytestSettings.json in the data folder.
    /// </summary>
    /// <summary>A spell whose cost can't be paid (the pay window short): the rules, or a table's house rule.</summary>
    public enum CantPayCast
    {
        /// <summary>The rules (an illegal action is reversed): it isn't cast; it stays in the hand and nothing is tapped.</summary>
        NotCast,
        /// <summary>House rule: what was tapped is spent and the spell goes to the graveyard (as if countered).</summary>
        ToGraveyard,
    }

    /// <summary>Two players: who takes the first turn.</summary>
    public enum FirstPlayer
    {
        CoinFlip,
        You,
        PlayerTwo,
        /// <summary>The player who lost the last game (Play Again); a coin flip when there wasn't one.</summary>
        LastLoser,
    }

    public sealed class PlaytestSettings
    {
        /// <summary>Player 1's card back (library and face-down cards), whatever deck: a picture in Tabletop\Sleeves ("" = the Magic card back).</summary>
        public string Sleeve { get; set; } = "";

        /// <summary>Player 1's playmat under their battlefield: a picture in Tabletop\Playmats ("" = none, just the table color).</summary>
        public string Playmat { get; set; } = "";

        /// <summary>Player 2's card back, the same kind of choice as Player 1's.</summary>
        public string OpponentSleeve { get; set; } = "";

        /// <summary>Player 2's playmat, the same kind of choice as Player 1's.</summary>
        public string OpponentPlaymat { get; set; } = "";

        /// <summary>How much the playmat is darkened (0 = not at all, 0.8 = nearly black), so busy art doesn't fight the cards.</summary>
        public double PlaymatDim { get; set; } = 0.25;

        /// <summary>The table's color (behind the playmat, the zones and the hand): "#RRGGBB".</summary>
        public string TableColor { get; set; } = DefaultTableColor;

        public const string DefaultTableColor = "#26302B";

        /// <summary>
        /// Your badge beside your life: a picture of you, the player (whichever deck
        /// you play), from Tabletop\Badges. "" = none (a plain person icon).
        /// </summary>
        public string Badge { get; set; } = "";

        /// <summary>
        /// Player 1 (you, at the near side) in a two-player game: the name the table and the log use,
        /// so the log reads the same from either side. "" = "Player 1". On your own you're "You".
        /// </summary>
        public string PlayerName { get; set; } = "";

        /// <summary>Player 2 (the deck across the table): the name the table and the log use.</summary>
        public string OpponentName { get; set; } = "Opponent";

        /// <summary>Player 2's badge picture, from Tabletop\Badges. "" = none (a plain person icon).</summary>
        public string OpponentBadge { get; set; } = "";

        /// <summary>Two players: the table turns round to whoever's turn it is (their hand in front of you).</summary>
        public bool FollowTurn { get; set; } = true;

        /// <summary>Two players on one screen: cover the table as it turns round, until the next player clicks Ready.</summary>
        public bool PassScreen { get; set; }

        /// <summary>Player 1's name in a two-player game: never "You" (the log names both players), "Player 1" when blank.</summary>
        public string PlayerNameOrDefault() =>
            string.IsNullOrWhiteSpace(PlayerName) || PlayerName.Trim().Equals("You", System.StringComparison.OrdinalIgnoreCase)
                ? "Player 1" : PlayerName.Trim();

        /// <summary>Player 2's name, never "You" (that's the player at the near side).</summary>
        public string OpponentNameOrDefault() =>
            string.IsNullOrWhiteSpace(OpponentName) || OpponentName.Trim().Equals("You", System.StringComparison.OrdinalIgnoreCase)
                ? "Opponent" : OpponentName.Trim();

        /// <summary>How each picture is fitted (Fit…), by "Sleeves/name" or "Playmats/name". Not there = centered, no zoom.</summary>
        public Dictionary<string, Framing> Framings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public static string SleeveKey(string file) => "Sleeves/" + file;
        public static string PlaymatKey(string file) => "Playmats/" + file;
        public static string BadgeKey(string file) => "Badges/" + file;

        public Framing FramingOf(string key) =>
            Framings.TryGetValue(key, out var f) ? f : new Framing();

        /// <summary>How big cards are on the table (1 = normal).</summary>
        public double CardScale { get; set; } = 1.0;

        /// <summary>Pass Turn draws a card for the next turn.</summary>
        public bool DrawOnNewTurn { get; set; } = true;

        /// <summary>The first mulligan is free (only in Commander-style decks; each player by their own deck).</summary>
        public bool FreeFirstMulligan { get; set; } = true;

        /// <summary>Two players: who goes first (a coin flip by default, as at a real table).</summary>
        public FirstPlayer GoesFirst { get; set; } = FirstPlayer.CoinFlip;

        /// <summary>Spells (anything but a land) go on the stack first (Resolve, or R, finishes them); off: permanents straight onto the battlefield, instants and sorceries to the graveyard.</summary>
        public bool StackFirst { get; set; } = true;

        /// <summary>Tapping a land or a mana stone adds its mana to your pool (a card with a choice asks which).</summary>
        public bool TapForMana { get; set; } = true;

        /// <summary>Playing a card with a mana cost asks what to tap for it (a suggestion ticked; Skip plays it unpaid).</summary>
        public bool AskToPay { get; set; } = true;

        /// <summary>When the pay window is short: the rules (Pay greyed out; Cancel leaves it in the hand) or the house rule (Pay spends it and the spell goes to the graveyard).</summary>
        public CantPayCast CantPay { get; set; } = CantPayCast.NotCast;

        /// <summary>
        /// Test log (while abilities are being tested): the log also says how each ability was read, and each game's
        /// log is saved to "Playtest Logs" in the data folder when the table closes, to send for checking.
        /// </summary>
        public bool TestLog { get; set; } = true;

        /// <summary>When unspent mana empties from your pool: at the end of the turn (default), every step (the rules), or never. Omnath and the like keep theirs either way.</summary>
        public ManaEmptying ManaEmpties { get; set; } = ManaEmptying.EndOfTurn;

        /// <summary>"At the beginning of …" reminders as the steps of the turn come.</summary>
        public bool ShowReminders { get; set; } = true;

        /// <summary>A banner when every piece of one of the deck's combos is out.</summary>
        public bool ComboAlerts { get; set; } = true;

        /// <summary>Keep an unfinished game when the table closes, and offer it back next time.</summary>
        public bool KeepGames { get; set; } = true;

        /// <summary>Maximum hand size at the end of your turn (Next Turn asks you to discard down): 0 = no maximum.</summary>
        public int MaxHandSize { get; set; } = 7;

        /// <summary>Starting life: 0 = by the deck's format (40 Commander, 20 others…).</summary>
        public int StartingLife { get; set; }

        /// <summary>Cards' activated abilities on the action bar and menu: done for you (what the table can read), just logged, or off.</summary>
        public AbilityUse UseAbilities { get; set; } = AbilityUse.Do;

        /// <summary>Keyword badges on creatures (flying, trample …) and the summoning-sickness mark.</summary>
        public bool ShowKeywords { get; set; } = true;

        /// <summary>The card under the mouse grows to 200% where it sits (it was the card panel beside the table).</summary>
        public bool ShowCardPanel { get; set; } = true;

        /// <summary>The message bar along the bottom (the game log).</summary>
        public bool ShowLog { get; set; } = true;

        // ── Load / save ──────────────────────────────────────────────────
        private static PlaytestSettings? _current;

        public static string FilePath =>
            Path.Combine(Path.GetDirectoryName(AppFolderService.SleeveImagesFolder)!, "PlaytestSettings.json");

        public static PlaytestSettings Current => _current ??= Load();

        private static PlaytestSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    return JsonSerializer.Deserialize<PlaytestSettings>(File.ReadAllText(FilePath)) ?? new();
            }
            catch
            {
                // Damaged: start from the defaults.
            }
            return new PlaytestSettings();
        }

        public static void Save()
        {
            try
            {
                SafeFile.WriteAllText(FilePath, JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch
            {
                // Not saved this time: the table keeps working.
            }
        }

        /// <summary>Your badge picture's full path, or "" (none, or the file is gone).</summary>
        public string BadgePath() => BadgeFilePath(Badge);

        /// <summary>Player 2's badge picture's full path, or "".</summary>
        public string OpponentBadgePath() => BadgeFilePath(OpponentBadge);

        /// <summary>A badge picture's full path by its file name, or "".</summary>
        public string BadgeFilePath(string file) => PicturePath(AppFolderService.BadgeImagesFolder, file);

        /// <summary>A sleeve picture's full path by its file name, or "" (the Magic card back, or the file is gone).</summary>
        public string SleeveFilePath(string file) => PicturePath(AppFolderService.SleeveImagesFolder, file);

        /// <summary>A playmat picture's full path by its file name, or "" (none, or the file is gone).</summary>
        public string PlaymatFilePath(string file) => PicturePath(AppFolderService.PlaymatImagesFolder, file);

        private static string PicturePath(string folder, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";
            string p = Path.Combine(folder, name);
            return File.Exists(p) ? p : "";
        }

        private static readonly string[] PictureTypes = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tif", ".tiff" };

        /// <summary>The pictures in a folder (Sleeves or Playmats), by name: v1's are already there.</summary>
        public static List<string> Pictures(string folder)
        {
            try
            {
                return Directory.EnumerateFiles(folder)
                    .Where(f => PictureTypes.Contains(Path.GetExtension(f).ToLowerInvariant()))
                    .Select(f => Path.GetFileName(f)!)
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch
            {
                return new List<string>();
            }
        }
    }
}
