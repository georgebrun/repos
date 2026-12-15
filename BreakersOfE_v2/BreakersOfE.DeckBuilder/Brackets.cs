using System;
using System.Collections.Generic;
using System.Linq;

namespace BreakersOfE.DeckBuilder
{
    /// <summary>
    /// Commander Brackets, as of the Commander Format Panel's update of December 14, 2026. Everything bracket-related
    /// that BoE checks lives here, so the next update only changes this file. Which cards are Game Changers (and which
    /// are banned) comes from Scryfall through Update Database; only the Permanent Fast Mana group is listed here,
    /// because Scryfall's game_changer flag doesn't say which group a card is in.
    /// </summary>
    public static class Brackets
    {
        /// <summary>When these rules were published.</summary>
        public const string RulesDate = "December 14, 2026";

        /// <summary>1 Exhibition, 2 Battlecruiser, 3 Clash, 4 High-Power, 5 Unlimited.</summary>
        public static string Name(int bracket) => bracket switch
        {
            1 => "Exhibition", 2 => "Battlecruiser", 3 => "Clash", 4 => "High-Power", 5 => "Unlimited",
            _ => "",
        };

        /// <summary>"3 — Clash".</summary>
        public static string Label(int bracket) => Name(bracket).Length == 0 ? bracket.ToString() : $"{bracket} — {Name(bracket)}";

        /// <summary>"Bracket 3 (Clash)".</summary>
        public static string Long(int bracket) => Name(bracket).Length == 0 ? $"Bracket {bracket}" : $"Bracket {bracket} ({Name(bracket)})";

        /// <summary>The Game Changers labelled Permanent Fast Mana (not allowed in Bracket 3; at most 3 in Bracket 4).</summary>
        public static readonly IReadOnlySet<string> PermanentFastMana = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Ancient Tomb", "Chrome Mox", "Gaea's Cradle", "Gemstone Caverns", "Grim Monolith", "Lion's Eye Diamond",
            "Mana Vault", "Mishra's Workshop", "Mox Amber", "Mox Diamond", "Mox Opal", "Serra's Sanctum",
        };

        /// <summary>A Game Changer in the Permanent Fast Mana group.</summary>
        public static bool IsFastMana(string name) => PermanentFastMana.Contains(name);

        /// <summary>Game Changers allowed: 1–2 none, 3 up to 3, 4 up to 6, 5 any.</summary>
        public static int GameChangerLimit(int bracket) => bracket <= 2 ? 0 : bracket == 3 ? 3 : bracket == 4 ? 6 : int.MaxValue;

        /// <summary>Permanent Fast Mana Game Changers allowed: 1–3 none, 4 up to 3, 5 any.</summary>
        public static int FastManaLimit(int bracket) => bracket <= 3 ? 0 : bracket == 4 ? 3 : int.MaxValue;

        /// <summary>Two-card combos: Bracket 4 and up (Bracket 3 no longer allows them at all).</summary>
        public static bool AllowsTwoCardCombos(int bracket) => bracket >= 4;

        /// <summary>Extra-turn cards: 1–3 no chaining (about one per deck); 4 and up any.</summary>
        public static int ExtraTurnLimit(int bracket) => bracket >= 4 ? int.MaxValue : 1;

        /// <summary>Mass land denial: only Bracket 5.</summary>
        public static bool AllowsLandDenial(int bracket) => bracket >= 5;

        /// <summary>
        /// The lowest bracket a deck's cards allow, and why. Mass land denial isn't counted here (cards can only
        /// suggest it); callers mention it as "Bracket 5 if they really are".
        /// </summary>
        public static (int Min, List<string> Because) Lowest(IEnumerable<string> gameChangers, int extraTurns, int twoCardCombos)
        {
            var gcs = gameChangers.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            int gc = gcs.Count, fast = gcs.Count(IsFastMana);
            int min = 1;
            var because = new List<string>();
            void Up(int to, string why) { if (to > min) min = to; because.Add(why); }

            if (gc > 6 || fast > 3) Up(5, fast > 3 ? $"{fast} fast-mana Game Changers" : $"{gc} Game Changers");
            else if (gc > 3 || fast > 0) Up(4, fast > 0 ? $"{fast} fast-mana Game Changer{(fast == 1 ? "" : "s")}" + (gc > 3 ? $", {gc} in all" : "")
                                                       : $"{gc} Game Changers");
            else if (gc > 0) Up(3, $"{gc} Game Changer{(gc == 1 ? "" : "s")}");
            if (twoCardCombos > 0) Up(4, $"{twoCardCombos} two-card combo{(twoCardCombos == 1 ? "" : "s")}");
            if (extraTurns > 2) Up(4, $"{extraTurns} extra-turn cards");
            return (min, because);
        }

        /// <summary>"Bracket 1–2 (Exhibition / Battlecruiser)", "At least Bracket 4 (High-Power)", "Bracket 5 (Unlimited)".</summary>
        public static string Headline(int min) => min switch
        {
            <= 2 => "Bracket 1–2 (Exhibition / Battlecruiser)",
            3 => "At least Bracket 3 (Clash)",
            4 => "At least Bracket 4 (High-Power)",
            _ => "Bracket 5 (Unlimited)",
        };

        /// <summary>"Bracket 1–2", "at least Bracket 3", … (Rule 0 sheet).</summary>
        public static string Short(int min) => min switch
        {
            <= 2 => "Bracket 1–2",
            5 => "Bracket 5",
            _ => $"at least Bracket {min}",
        };
    }
}
