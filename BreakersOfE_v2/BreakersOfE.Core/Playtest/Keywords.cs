using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace BreakersOfE.Playtest
{
    /// <summary>
    /// A creature's keywords as it sits on the battlefield: its own (the
    /// keyword lines of its rules text), what its Auras and Equipment give it,
    /// what the battlefield gives ("Creatures you control have haste"), and
    /// keyword counters (a flying counter). Reminders only: the player plays it.
    /// </summary>
    public static class Keywords
    {
        /// <summary>The keywords shown, in this order.</summary>
        public static readonly string[] Known =
        {
            "Flying", "Reach", "Trample", "Haste", "Vigilance", "Deathtouch", "Lifelink", "First strike", "Double strike",
            "Menace", "Indestructible", "Hexproof", "Shroud", "Ward", "Defender", "Infect", "Protection",
            // Until end of turn, from abilities (not read from rules text as keywords):
            "Undying", "Persist", "Fear", "Intimidate", "Shadow", "Forestwalk", "Islandwalk", "Swampwalk", "Mountainwalk", "Plainswalk",
            "Can't be blocked", "Can't block", "Can't attack", "Regenerate", "Must attack", "Must block", "Must be blocked", "Lure",
            "Can attack", "No combat damage",
        };

        /// <summary>The keyword a piece of text starts with ("ward {2}" → "Ward"; "protection from red" → "Protection"), or null.</summary>
        private static string? KeywordOf(string piece)
        {
            string p = piece.Trim().TrimEnd('.').Trim();
            foreach (var k in Known)
            {
                if (!p.StartsWith(k, StringComparison.OrdinalIgnoreCase)) continue;
                string rest = p[k.Length..].Trim();
                if (rest.Length == 0 || rest.StartsWith("{") || rest.StartsWith("—") || rest.StartsWith("-") ||
                    (k is "Protection" or "Hexproof" && rest.StartsWith("from", StringComparison.OrdinalIgnoreCase)) ||
                    (k is "Ward" && Regex.IsMatch(rest, @"^[—-]|^\{|^\d")))
                    return k;
            }
            return null;
        }

        /// <summary>A list of keywords in text: "flying and trample", "flying, vigilance, and lifelink".</summary>
        public static IEnumerable<string> ListOf(string text)
        {
            foreach (var piece in Regex.Split(text, @",\s*(?:and\s+)?|\s+and\s+"))
                if (KeywordOf(piece) is { } k) yield return k;
        }

        /// <summary>The keyword lines of rules text: lines made of keywords ("Flying, vigilance", "Ward {2}").</summary>
        public static List<string> Printed(string rulesText)
        {
            var result = new List<string>();
            foreach (var raw in rulesText.Replace("\r", "").Split('\n'))
            {
                string line = Regex.Replace(raw, @"\([^)]*\)", "").Trim();
                if (line.Length == 0) continue;
                var pieces = Regex.Split(line, @"[,;]\s*");
                if (KeywordOf(pieces[0]) == null) continue;
                foreach (var piece in pieces)
                    if (KeywordOf(piece) is { } k && !result.Contains(k)) result.Add(k);
            }
            return result;
        }

        /// <summary>
        /// Everything the creature has now, in <see cref="Known"/> order. <paramref name="activeSeat"/> (whose turn it is)
        /// settles "during your turn" / "as long as it's your turn" grants (Sorin, Vengeful Bloodlord); -1: granted.
        /// A grant on any other condition ("as long as you control a Forest") isn't counted: the table can't tell.
        /// </summary>
        public static List<string> For(GameCard c, Seat owner, IEnumerable<Seat> seats, int activeSeat = -1)
        {
            // "Loses all abilities" (Humble): no keywords of its own or from others; only what it gains after (kept simple: none).
            if (c.LostAbilities) return new List<string> { GameCard.LostAll };
            var has = new HashSet<string>(Printed(c.ShownText), StringComparer.OrdinalIgnoreCase);
            foreach (var k in c.TempKeywords) has.Add(k);                                   // "gains flying until end of turn"
            foreach (var (kind, n) in c.Counters)
                if (n > 0 && KeywordOf(kind) is { } k) has.Add(k);
            // Its own "During your turn, ~ has first strike" / "~ has deathtouch as long as it's your turn".
            string own = Sentences(c.ShownText);
            string name = Regex.Escape(c.FaceName(c.BackUp ? 1 : 0));
            foreach (Match m in Regex.Matches(own, $@"(?:^|\.\s*)([^.]*?)\b(?:{name}|this creature|~) has ([^.""]+)", RegexOptions.IgnoreCase))
                if (m.Groups[1].Value.Trim().Length > 0 || Regex.IsMatch(m.Groups[2].Value, @"\b(as long as|during)\b", RegexOptions.IgnoreCase))
                    Grant(has, m.Groups[1].Value, m.Groups[2].Value, owner.Index, activeSeat);
            foreach (var a in owner.Battlefield.Where(o => o.AttachedTo == c.Id))
            {
                string text = Sentences(a.ShownText);
                foreach (Match m in Regex.Matches(text, @"\b(?:Enchanted|Equipped) creature (?:gets [+-]\d+/[+-]\d+ and )?has ([^.""]+)", RegexOptions.IgnoreCase))
                    Grant(has, Before(text, m.Index), m.Groups[1].Value, owner.Index, activeSeat);
            }
            foreach (var s in seats)
                foreach (var o in s.Battlefield.Where(o => !o.FaceDown && o.MergedInto == 0))
                {
                    bool mine = s == owner;
                    string text = Sentences(o.ShownText);
                    foreach (Match m in Regex.Matches(text,
                                 @"\b(Other )?(?:(?:nontoken )?creatures(?: and planeswalkers)?|creature tokens)( you control)? (?:get [+-]\d+/[+-]\d+ and )?have ([^.""]+)", RegexOptions.IgnoreCase))
                    {
                        if (m.Groups[1].Success && o.Id == c.Id) continue;                  // "Other creatures": not itself
                        if (m.Groups[2].Success && !mine) continue;                          // "you control": its owner's only
                        if (m.Value.Contains("tokens", StringComparison.OrdinalIgnoreCase) && !c.IsToken) continue;
                        Grant(has, Before(text, m.Index), m.Groups[3].Value, s.Index, activeSeat);
                    }
                    foreach (Match m in Regex.Matches(text, @"\bAll creatures have ([^.""]+)", RegexOptions.IgnoreCase))
                        Grant(has, Before(text, m.Index), m.Groups[1].Value, s.Index, activeSeat);
                }
            // "Target creature loses flying until end of turn": "-Flying" until end of turn.
            foreach (var lost in c.TempKeywords.Where(t => t.StartsWith('-'))) has.Remove(lost[1..]);
            return Known.Where(has.Contains).ToList();
        }

        /// <summary>Rules text as sentences: each line ends one ("Flying" then "Creatures you control have haste").</summary>
        private static string Sentences(string text) =>
            Regex.Replace(text.Replace("\r", ""), @"\s*\n\s*", ". ").Replace("..", ".");

        /// <summary>What comes before the match in its sentence: "As long as it's your turn, ".</summary>
        private static string Before(string text, int at)
        {
            int dot = at > 0 ? text.LastIndexOf('.', at - 1) : -1;
            return text[(dot + 1)..at];
        }

        /// <summary>The keywords granted (<paramref name="what"/>: "lifelink", "haste as long as it's your turn"), if their condition holds.</summary>
        private static void Grant(HashSet<string> has, string before, string what, int sourceSeat, int activeSeat)
        {
            string cond = before.Trim();
            var after = Regex.Match(what, @"\s+((?:as long as|during|if)\b.*)$", RegexOptions.IgnoreCase);
            if (after.Success) { cond = (cond + " " + after.Groups[1].Value).Trim(); what = what[..after.Index]; }
            if (Holds(cond, sourceSeat, activeSeat) != true) return;
            foreach (var k in ListOf(what)) has.Add(k);
        }

        /// <summary>Does the condition hold? "" yes; your turn / not your turn by <paramref name="activeSeat"/>; anything else: null (can't tell).</summary>
        private static bool? Holds(string cond, int sourceSeat, int activeSeat)
        {
            string x = cond.Replace('’', '\'').Trim().TrimEnd(',', '.').Trim();
            if (x.Length == 0) return true;
            if (Regex.IsMatch(x, @"^(during your turn|as long as it's your turn)$", RegexOptions.IgnoreCase))
                return activeSeat < 0 || activeSeat == sourceSeat;
            if (Regex.IsMatch(x, @"^(during (each |an )?opponent's turns?|during your opponents' turns|as long as it's not your turn|during turns other than yours)$", RegexOptions.IgnoreCase))
                return activeSeat >= 0 && activeSeat != sourceSeat;
            return null;
        }


        /// <summary>
        /// Summoning sick: a creature that came under your control this turn
        /// (it can't attack or use its {T} abilities until your next turn) and
        /// doesn't have haste.
        /// </summary>
        public static bool IsSick(GameCard c, int turn, IReadOnlyCollection<string> keywords) =>
            c.IsCreatureNow && c.EnteredTurn == turn && turn > 0 && !c.NoSickness && !keywords.Contains("Haste");
    }
}
