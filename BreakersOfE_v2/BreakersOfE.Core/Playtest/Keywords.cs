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
            "Can attack", "No combat damage", "Horsemanship", "Myriad", "Changeling", "Wither", "Skulk",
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
        public static List<string> For(GameCard c, Seat owner, IEnumerable<Seat> seats, int activeSeat = -1) => For(c, owner, seats, activeSeat, null);

        /// <summary>
        /// The keyword phrases as written, lowercased ("protection from red", "protection from white and from blue", "hexproof from
        /// black", "hexproof", "shroud", "ward {2}"): what <see cref="Qualities"/> reads protection and hexproof from.
        /// </summary>
        public static List<string> Raw(GameCard c, Seat owner, IEnumerable<Seat> seats, int activeSeat = -1)
        {
            var raw = new List<string>();
            For(c, owner, seats, activeSeat, raw);
            return raw;
        }

        private static List<string> For(GameCard c, Seat owner, IEnumerable<Seat> seats, int activeSeat, List<string>? raw)
        {
            // "Loses all abilities": no keywords of its own or from others; only what it gains after (kept simple: none).
            if (c.LostAbilities)
            {
                // "… has indestructible, and it loses all other abilities": what that Aura gives it stays.
                var kept = new List<string> { GameCard.LostAll };
                foreach (var a in seats.SelectMany(s => s.Battlefield).Where(o => o.AttachedTo == c.Id && !o.FaceDown && !o.TempKeywords.Contains(GameCard.LostAll)))
                    foreach (Match m in Regex.Matches(Sentences(a.ShownText), @"\bEnchanted creature\b[^.]*?\bhas ([^.,""]+)[^.]*\bloses all other abilities", RegexOptions.IgnoreCase))
                        foreach (var k in ListOf(m.Groups[1].Value)) if (!kept.Contains(k)) kept.Add(k);
                return kept;
            }
            var has = new HashSet<string>(Printed(c.ShownText), StringComparer.OrdinalIgnoreCase);
            raw?.AddRange(PrintedRaw(c.ShownText));
            foreach (var k in c.TempKeywords) { has.Add(k); raw?.Add(k.ToLowerInvariant()); }   // "gains flying until end of turn"
            foreach (var (kind, n) in c.Counters)
                if (n > 0 && KeywordOf(kind) is { } k) { has.Add(k); raw?.Add(kind.ToLowerInvariant()); }
            // Its own "During your turn, ~ has first strike" / "~ has deathtouch as long as it's your turn".
            string own = Sentences(c.ShownText);
            string name = Regex.Escape(c.FaceName(c.BackUp ? 1 : 0));
            var everyone = seats as IReadOnlyList<Seat> ?? seats.ToList();
            foreach (Match m in Regex.Matches(own, $@"(?:^|\.\s*)([^.]*?)\b(?:{name}|this creature|~) (?:gets [+-]\S+/[+-]\S+ and )?has ([^.""]+)", RegexOptions.IgnoreCase))
                if (m.Groups[1].Value.Trim().Length > 0 || Regex.IsMatch(m.Groups[2].Value, @"\b(as long as|during)\b", RegexOptions.IgnoreCase))
                    Grant(has, m.Groups[1].Value, m.Groups[2].Value, owner.Index, activeSeat, cond => Statics.Holds(cond, c, owner, everyone, activeSeat), raw);
            foreach (var a in everyone.SelectMany(s => s.Battlefield).Where(o => o.AttachedTo == c.Id && !o.LostAbilities))   // another player's Aura on it too
            {
                string text = Sentences(a.ShownText);
                foreach (Match m in Regex.Matches(text, @"\b(?:Enchanted|Equipped) creature (?:gets [+-]\d+/[+-]\d+ and |can't be blocked and )?has ([^.""]+)", RegexOptions.IgnoreCase))
                    Grant(has, Before(text, m.Index), m.Groups[1].Value, owner.Index, activeSeat, cond => Statics.Holds(cond, c, owner, everyone, activeSeat), raw);
                // "As long as equipped creature is legendary, it has hexproof"; "… is white, it gets +1/+1 and has lifelink".
                foreach (Match m in Regex.Matches(text, @"\bAs long as (?:equipped|enchanted) creature is (\w+), it (?:gets [+-]\d+/[+-]\d+ and )?has ([^.""]+)", RegexOptions.IgnoreCase))
                    if (Abilities.Fits(c, m.Groups[1].Value)) { foreach (var k in ListOf(m.Groups[2].Value)) has.Add(k); raw?.AddRange(RawPieces(m.Groups[2].Value)); }
            }
            var all = seats as IReadOnlyList<Seat> ?? seats.ToList();
            var lose = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in all)
                foreach (var o in s.Battlefield.Where(o => !o.FaceDown && o.MergedInto == 0 && !o.LostAbilities))
                {
                    foreach (var said in Statics.Sentences(o))
                    {
                        // "Other Goblins you control have haste", "Artifacts you control have indestructible", "Creature tokens you control get
                        // +1/+1 and have vigilance", "Creatures your opponents control lose flying and can't have or gain flying".
                        string line = Abilities.Tilde(said, o.FaceName(o.BackUp ? 1 : 0));
                        var m = Regex.Match(line, @"^(?:(?<cond>As long as [^,]+|During your turn|During each of your turns|As long as it's your turn),\s*)?(?<who>.+?) (?:gets? [+-]\S+/[+-]\S+ and )?(?<verb>have|lose) (?<what>[^.""]+)$", RegexOptions.IgnoreCase);
                        if (!m.Success) continue;
                        if (Regex.IsMatch(line, @"\buntil (?:end of turn|your next turn)\b", RegexOptions.IgnoreCase)) continue;
                        string whoText = m.Groups["who"].Value.Trim();
                        bool allCreatures = Regex.IsMatch(whoText, @"^All creatures$", RegexOptions.IgnoreCase);
                        if (!allCreatures && !Statics.InGroup(whoText, c, owner.Index, o, s.Index, all, out _)) continue;
                        if (allCreatures && !c.IsCreatureNow) continue;
                        if (m.Groups["cond"].Success && Statics.Holds(m.Groups["cond"].Value, o, s, all, activeSeat) != true) continue;
                        string what = Regex.Replace(m.Groups["what"].Value, @"\s+and can't have or gain .+$", "", RegexOptions.IgnoreCase);
                        if (m.Groups["verb"].Value.Equals("lose", StringComparison.OrdinalIgnoreCase)) { foreach (var k in ListOf(what)) lose.Add(k); }
                        else Grant(has, "", what, s.Index, activeSeat, null, raw);
                    }
                }
            foreach (var k in lose) has.Remove(k);
            if (raw != null && lose.Count > 0) raw.RemoveAll(r => lose.Any(k => r.StartsWith(k, StringComparison.OrdinalIgnoreCase)));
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
        private static void Grant(HashSet<string> has, string before, string what, int sourceSeat, int activeSeat, Func<string, bool?>? holds = null, List<string>? raw = null)
        {
            string cond = System.Text.RegularExpressions.Regex.Replace(before.Trim(), @"^[\w' ]+ —\s*", "");   // "Hellbent — ", "Metalcraft — "
            var after = Regex.Match(what, @"\s+((?:as long as|during|if)\b.*)$", RegexOptions.IgnoreCase);
            if (after.Success) { cond = (cond + " " + after.Groups[1].Value).Trim(); what = what[..after.Index]; }
            if ((Holds(cond, sourceSeat, activeSeat) ?? holds?.Invoke(cond)) != true) return;
            foreach (var k in ListOf(what)) has.Add(k);
            raw?.AddRange(RawPieces(what));
        }

        /// <summary>The keyword pieces of a list as written, lowercased: "flying and protection from white and from blue" → "flying", "protection from white and from blue".</summary>
        private static IEnumerable<string> RawPieces(string what)
        {
            // "protection from X and from Y" stays one piece; otherwise split like ListOf.
            foreach (var piece in Regex.Split(what, @",\s*(?:and\s+)?|\s+and\s+(?!from\b)"))
                if (KeywordOf(piece) != null) yield return piece.Trim().TrimEnd('.').ToLowerInvariant();
        }

        /// <summary>Every comma-separated piece of every line (reminder text out), as written: "Nonbasic landwalk", "Flying".</summary>
        public static List<string> PrintedRawAll(string rulesText)
        {
            var result = new List<string>();
            foreach (var rawLine in (rulesText ?? "").Replace("\r", "").Split('\n'))
            {
                string line = Regex.Replace(rawLine, @"\([^)]*\)", "").Trim();
                foreach (var piece in Regex.Split(line, @"[,;]\s*"))
                    if (piece.Trim().Length > 0) result.Add(piece.Trim().TrimEnd('.'));
            }
            return result;
        }

        /// <summary>The keyword pieces of the keyword lines of rules text, as written (lowercased).</summary>
        public static List<string> PrintedRaw(string rulesText)
        {
            var result = new List<string>();
            foreach (var rawLine in (rulesText ?? "").Replace("\r", "").Split('\n'))
            {
                string line = Regex.Replace(rawLine, @"\([^)]*\)", "").Trim();
                if (line.Length == 0) continue;
                var pieces = Regex.Split(line, @"[,;]\s*");
                if (KeywordOf(pieces[0]) == null) continue;
                foreach (var piece in pieces)
                    if (KeywordOf(piece) != null) result.Add(piece.Trim().TrimEnd('.').ToLowerInvariant());
            }
            return result;
        }

        /// <summary>
        /// What a creature has <paramref name="keyword"/> ("protection", "hexproof") from: "red", "creatures", "everything", "white" and
        /// "blue" for "protection from white and from blue". Plain "hexproof" (from nothing named) gives "".
        /// </summary>
        public static List<string> Qualities(IEnumerable<string> raw, string keyword)
        {
            var list = new List<string>();
            foreach (var r in raw)
            {
                // Plain "hexproof": from every opponent's spells and abilities. (Plain "protection", a keyword gained with its
                // quality unknown, protects from nothing the table can tell.)
                if (r.Equals(keyword, StringComparison.OrdinalIgnoreCase)) { if (keyword.Equals("hexproof", StringComparison.OrdinalIgnoreCase)) list.Add(""); continue; }
                var m = Regex.Match(r, $@"^{Regex.Escape(keyword)} from (.+)$", RegexOptions.IgnoreCase);
                if (!m.Success) continue;
                foreach (var q in Regex.Split(m.Groups[1].Value, @"\s*,\s*(?:and\s+)?(?:from\s+)?|\s+and\s+from\s+|\s+and\s+"))
                    if (q.Trim().Length > 0) list.Add(q.Trim().ToLowerInvariant());
            }
            return list;
        }

        /// <summary>
        /// Can't <paramref name="source"/> (a spell, an ability's source, an Aura being cast), controlled by seat <paramref name="bySeat"/>,
        /// target <paramref name="t"/>? Shroud; hexproof (its controller's opponents); hexproof from a quality; protection from a
        /// quality. Why not, or null when it can.
        /// </summary>
        public static string? UntargetableWhy(GameCard t, GameCard? source, int bySeat, IReadOnlyList<Seat> seats, int activeSeat)
        {
            if (t.Seat < 0 || t.Seat >= seats.Count) return null;
            var raw = Raw(t, seats[t.Seat], seats, activeSeat);
            if (raw.Count == 0) return null;
            if (raw.Contains("shroud")) return $"{t.ShownName} has shroud: it can't be the target of spells or abilities";
            if (bySeat != t.Seat)
                foreach (var q in Qualities(raw, "hexproof"))
                {
                    if (q.Length == 0) return $"{t.ShownName} has hexproof: it can't be the target of spells or abilities its controller's opponents control";
                    if (source != null && QualityFits(q, source)) return $"{t.ShownName} has hexproof from {q}: {source.ShownName} can't target it";
                }
            if (source != null)
                foreach (var q in Qualities(raw, "protection"))
                    if (QualityFits(q, source)) return $"{t.ShownName} has protection from {q}: {source.ShownName} can't target it";
            return null;
        }

        /// <summary>Is <paramref name="c"/> protected from <paramref name="source"/> (its damage, blocks, Auras and Equipment)? The quality it's protected from, or null.</summary>
        public static string? ProtectedFrom(GameCard c, GameCard source, IReadOnlyList<Seat> seats, int activeSeat)
        {
            if (c.Seat < 0 || c.Seat >= seats.Count) return null;
            foreach (var q in Qualities(Raw(c, seats[c.Seat], seats, activeSeat), "protection"))
                if (QualityFits(q, source)) return q;
            return null;
        }

        private static readonly string[] ColorNames = { "white", "blue", "black", "red", "green" };

        /// <summary>
        /// Does <paramref name="source"/> (a spell, an ability's source, a creature, an Aura) have the quality ("red", "creatures",
        /// "multicolored", "Goblins", "everything", "all colors", "instants")? Unknown qualities ("the chosen player") don't fit.
        /// </summary>
        public static bool QualityFits(string quality, GameCard source)
        {
            string q = quality.Trim().ToLowerInvariant();
            if (q.Length == 0) return true;
            if (q == "everything") return true;
            var colors = Statics.Colors(source);
            int ci = Array.IndexOf(ColorNames, q);
            if (ci >= 0) return colors.Contains("WUBRG"[ci]);
            if (q == "all colors") return colors.Count > 0;
            if (q == "multicolored") return colors.Count > 1;
            if (q == "monocolored") return colors.Count == 1;
            if (q == "colorless") return colors.Count == 0;
            string type = source.FaceType(source.BackUp ? 1 : 0);
            string one = Regex.Replace(q, @"(ies)$", "y");
            one = one == "sorcery" ? "sorcery" : Regex.Replace(one, @"(?<!s)s$", "");
            if (one is "creature" or "artifact" or "enchantment" or "instant" or "sorcery" or "planeswalker" or "land" or "battle")
                return Regex.IsMatch(type, $@"\b{one}\b", RegexOptions.IgnoreCase);
            // A creature type ("Goblins", "Demons", "Dragons", "Elves"): by its type line.
            string sub = one switch { "elve" => "Elf", "dwarve" => "Dwarf", "wolve" => "Wolf", _ => one };
            if (Regex.IsMatch(quality.Trim(), @"^[A-Z]") || sub.Length > 2)
                return Regex.IsMatch(type, $@"\b{Regex.Escape(sub)}\b", RegexOptions.IgnoreCase);
            return false;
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
