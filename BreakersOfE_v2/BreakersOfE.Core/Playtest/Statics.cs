using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace BreakersOfE.Playtest
{
    /// <summary>
    /// What permanents on the table give other cards while they're there, read from their rules text:
    /// lords and anthems ("Other Goblins you control get +1/+1", "Creatures your opponents control get -1/-1",
    /// "Legendary creatures you control get +X/+X, where X is …"), a card's own "gets +1/+1 for each Equipment you control"
    /// or "As long as you have 30 or more life, ~ gets +5/+5", and the groups those lines name ("Other artifact creatures you
    /// control", "Creature tokens you control", "Creatures you control that are enchanted"), which <see cref="Keywords"/> uses
    /// for "… have flying" too. A line it can't read is left for the players.
    /// </summary>
    public static class Statics
    {
        private const RegexOptions I = RegexOptions.IgnoreCase;

        /// <summary>A group of permanents a line names: "Other Elves you control" → other, mine, "elf".</summary>
        public sealed record Who(bool Other, int Control, string[][] Alternatives, string Extra);   // Control: 0 any, 1 the source's controller, 2 their opponents

        private static readonly Dictionary<string, string> Plurals = new(StringComparer.OrdinalIgnoreCase)
        {
            ["elves"] = "elf", ["dwarves"] = "dwarf", ["wolves"] = "wolf", ["werewolves"] = "werewolf", ["allies"] = "ally",
            ["fungi"] = "fungus", ["mice"] = "mouse", ["sphinxes"] = "sphinx", ["foxes"] = "fox", ["djinn"] = "djinn",
            ["octopuses"] = "octopus", ["fishes"] = "fish", ["phoenixes"] = "phoenix", ["harpies"] = "harpy", ["faeries"] = "faerie",
            ["zombies"] = "zombie", ["pegasi"] = "pegasus", ["mercenaries"] = "mercenary", ["sorceries"] = "sorcery",
            ["creatures"] = "creature", ["permanents"] = "permanent", ["artifacts"] = "artifact", ["enchantments"] = "enchantment",
            ["lands"] = "land", ["planeswalkers"] = "planeswalker", ["tokens"] = "token",
        };

        private static readonly string[] ColorWords = { "white", "blue", "black", "red", "green" };

        /// <summary>Words a group can be made of (besides card types and subtypes, which the type line has).</summary>
        private static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase)
        {
            "white", "blue", "black", "red", "green", "colorless", "multicolored", "nontoken", "token", "attacking", "blocking",
            "tapped", "untapped", "legendary", "nonlegendary", "historic", "creature", "permanent", "artifact", "enchantment", "land",
            "planeswalker", "nonland", "noncreature", "nonartifact", "snow", "basic", "instant", "sorcery", "spell", "source",
        };

        /// <summary>
        /// Read a group: "Other Goblins you control", "Creatures your opponents control", "Red creatures", "Creature tokens you control",
        /// "Creatures you control that are enchanted", "Other tapped legendary creatures you control", "Artifacts and creatures you control".
        /// Null when it isn't a group the table can tell (a target, "enchanted creature", one card).
        /// </summary>
        public static Who? ReadWho(string phrase)
        {
            string p = phrase.Trim().Trim(',').Trim();
            if (p.Length == 0) return null;
            if (Regex.IsMatch(p, @"^(?:enchanted|equipped|target|this|~|each|all other|that|it|they|you|spells?|your|its|another|up to)\b", I)) return null;
            bool other = false;
            var o = Regex.Match(p, @"^other\s+", I);
            if (o.Success) { other = true; p = p[o.Length..]; }
            if (Regex.IsMatch(p, @"^all\s+", I)) p = Regex.Replace(p, @"^all\s+", "", I);
            int control = 0;
            string extra = "";
            var ctl = Regex.Match(p, @"\s+(you control|your opponents control|you don't control|an opponent controls)(?:\s+(that are \w+|with (?:power|toughness|mana value) \d+ or (?:less|greater)|with (?:flying|infect|defender|trample|deathtouch|lifelink|haste|vigilance)))?$", I);
            if (ctl.Success)
            {
                control = ctl.Groups[1].Value.StartsWith("you control", StringComparison.OrdinalIgnoreCase) ? 1 : 2;
                extra = ctl.Groups[2].Value;
                p = p[..ctl.Index];
            }
            else
            {
                var with = Regex.Match(p, @"\s+(with (?:power|toughness) \d+ or (?:less|greater))$", I);
                if (with.Success) { extra = with.Groups[1].Value; p = p[..with.Index]; }
            }
            var alts = new List<string[]>();
            foreach (var alt in Regex.Split(p, @"\s*,\s*(?:and\s+|or\s+)?|\s+and\s+|\s+or\s+|\s+and/or\s+", I).Where(a => a.Trim().Length > 0))
            {
                var words = alt.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Singular).ToArray();
                if (words.Length == 0) return null;
                foreach (var w in words)
                    if (!Known.Contains(w) && !(char.IsUpper(w[0]) || Regex.IsMatch(w, @"^[a-z]+$") || Regex.IsMatch(w, @"^non-[A-Z][a-z]+$"))) return null;
                // Any word must be a known one or a capitalized type ("Goblin", "Knight", "Equipment", "non-Human"); "creatures" alone must say what it is.
                if (words.Any(w => !Known.Contains(w) && !char.IsUpper(w[0]) && !Regex.IsMatch(w, @"^non-[A-Z][a-z]+$"))) return null;
                alts.Add(words);
            }
            // "Artifacts and creatures": two groups; "artifact creatures": one with both words. "Creatures and planeswalkers" too.
            return alts.Count == 0 ? null : new Who(other, control, alts.ToArray(), extra);
        }

        private static string Singular(string w)
        {
            if (Plurals.TryGetValue(w, out var s)) return char.IsUpper(w[0]) ? char.ToUpperInvariant(s[0]) + s[1..] : s;
            if (char.IsUpper(w[0]) && w.Length > 3 && w.EndsWith("s") && !w.EndsWith("ss")) return w[..^1];
            return w;
        }

        /// <summary>
        /// Is <paramref name="c"/> in the group a line names? Also "~ and other Vampire creatures you control" (the card itself and a group).
        /// <paramref name="known"/> is false when the table can't read the group.
        /// </summary>
        public static bool InGroup(string whoText, GameCard c, int cSeat, GameCard source, int sourceSeat, IReadOnlyList<Seat> seats, out bool known)
        {
            known = true;
            var both = Regex.Match(whoText.Trim(), @"^~ and (other .+)$", I);
            if (both.Success)
            {
                if (ReadWho(both.Groups[1].Value) is not { } w) { known = false; return false; }
                return c.Id == source.Id ? c.IsCreatureNow || !Regex.IsMatch(both.Groups[1].Value, @"creatures?", I) : Fits(w, c, cSeat, source, sourceSeat, seats);
            }
            if (ReadWho(whoText) is { } who) return Fits(who, c, cSeat, source, sourceSeat, seats);
            known = false;
            return false;
        }

        /// <summary>Can the table read this group ("~ and other X" too)?</summary>
        public static bool ReadsGroup(string whoText) =>
            ReadWho(whoText) != null || Regex.Match(whoText.Trim(), @"^~ and (other .+)$", I) is { Success: true } m && ReadWho(m.Groups[1].Value) != null;

        /// <summary>Is <paramref name="c"/> (controlled by seat <paramref name="cSeat"/>) in the group a line on <paramref name="source"/> names?</summary>
        public static bool Fits(Who who, GameCard c, int cSeat, GameCard source, int sourceSeat, IReadOnlyList<Seat> seats)
        {
            if (who.Other && c.Id == source.Id) return false;
            if (who.Control == 1 && cSeat != sourceSeat) return false;
            if (who.Control == 2 && cSeat == sourceSeat) return false;
            if (!who.Alternatives.Any(words => words.All(w => Word(w, c, seats)))) return false;
            if (who.Extra.Length > 0)
            {
                var m = Regex.Match(who.Extra, @"^with (power|toughness|mana value) (\d+) or (less|greater)$", I);
                if (m.Success)
                {
                    string what = m.Groups[1].Value.ToLowerInvariant();
                    int? v = what == "power" ? c.PowerNow : what == "toughness" ? c.ToughnessNow : (int)Math.Round(c.Card.ManaValue);
                    int k = int.Parse(m.Groups[2].Value);
                    return v is int n && (m.Groups[3].Value.Equals("less", StringComparison.OrdinalIgnoreCase) ? n <= k : n >= k);
                }
                m = Regex.Match(who.Extra, @"^with (\w+)$", I);
                if (m.Success) return Keywords.Printed(c.ShownText).Any(k => k.Equals(m.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) ||
                                      c.TempKeywords.Any(k => k.Equals(m.Groups[1].Value, StringComparison.OrdinalIgnoreCase));
                m = Regex.Match(who.Extra, @"^that are (enchanted|equipped|tapped|untapped|attacking)$", I);
                if (m.Success) return Word(m.Groups[1].Value, c, seats);
                return false;
            }
            return true;
        }

        private static bool Word(string w, GameCard c, IReadOnlyList<Seat> seats)
        {
            string type = c.TypeNow;
            switch (w.ToLowerInvariant())
            {
                case "permanent": return true;
                case "creature": return c.IsCreatureNow;
                case "token": return c.IsToken;
                case "nontoken": return !c.IsToken;
                case "attacking": return c.Attacking;
                case "blocking": return c.Blocking != 0;
                case "tapped": return c.Tapped;
                case "untapped": return !c.Tapped;
                case "legendary": return type.Contains("Legendary", StringComparison.OrdinalIgnoreCase) && !c.NotLegendary;
                case "nonlegendary": return !(type.Contains("Legendary", StringComparison.OrdinalIgnoreCase) && !c.NotLegendary);
                case "historic": return type.Contains("Artifact", StringComparison.OrdinalIgnoreCase) || type.Contains("Saga", StringComparison.OrdinalIgnoreCase) ||
                                        (type.Contains("Legendary", StringComparison.OrdinalIgnoreCase) && !c.NotLegendary);
                case "enchanted": return seats.Any(s => s.Battlefield.Any(o => o.AttachedTo == c.Id && o.TypeNow.Contains("Aura", StringComparison.OrdinalIgnoreCase)));
                case "equipped": return seats.Any(s => s.Battlefield.Any(o => o.AttachedTo == c.Id && o.TypeNow.Contains("Equipment", StringComparison.OrdinalIgnoreCase)));
                case "colorless": return Colors(c).Count == 0;
                case "multicolored": return Colors(c).Count > 1;
            }
            int ci = Array.IndexOf(ColorWords, w.ToLowerInvariant());
            if (ci >= 0) return Colors(c).Contains("WUBRG"[ci]);
            if (w.StartsWith("non", StringComparison.OrdinalIgnoreCase) && w.Length > 3)
                return !Regex.IsMatch(type, $@"\b{Regex.Escape(w[3..].TrimStart('-'))}\b", I);
            if (Regex.IsMatch(type, $@"\b{Regex.Escape(w)}\b", I)) return true;
            // Changeling: every creature type.
            return c.IsCreatureNow && char.IsUpper(w[0]) && Keywords.Printed(c.ShownText).Contains("Changeling");
        }

        /// <summary>A permanent's colors now ("becomes blue" wins), from its mana cost or a token's colors.</summary>
        public static HashSet<char> Colors(GameCard c)
        {
            if (c.ColorNow.Length > 0)
                return new HashSet<char>(ColorWords.Select((w, i) => (w, i)).Where(x => c.ColorNow.Contains(x.w, StringComparison.OrdinalIgnoreCase)).Select(x => "WUBRG"[x.i]));
            if (Regex.IsMatch(c.ShownText ?? "", @"(?:^|\n)Devoid\b", RegexOptions.IgnoreCase)) return new HashSet<char>();   // colorless
            return ManaPayment.ColorsOf(c);
        }

        // ── Power and toughness from the table ──────────────────────────
        private static readonly Regex Gets = new(
            @"^(?:(?<cond>As long as [^,]+|During your turn|During each of your turns|As long as it's your turn),\s*)?(?<who>.+?) gets? (?<p>[+-](?:\d+|X))/(?<t>[+-](?:\d+|X))(?<rest>.*)$", I);

        /// <summary>
        /// What the table's lords and anthems add to <paramref name="c"/>'s power and toughness now (not its own counters or what's
        /// attached to it: those are counted apart), and the cards that do it (for the tip).
        /// </summary>
        public static (int Power, int Toughness, List<string> From) Boost(GameCard c, IReadOnlyList<Seat> seats, int activeSeat)
        {
            int bp = 0, bt = 0;
            var from = new List<string>();
            if (!c.IsCreatureNow) return (0, 0, from);
            foreach (var s in seats)
                foreach (var o in s.Battlefield.Where(o => !o.FaceDown && o.MergedInto == 0 && !o.LostAbilities))
                    foreach (var said in Sentences(o))
                    {
                        string line = Abilities.Tilde(said, o.FaceName(o.BackUp ? 1 : 0));
                        var m = Gets.Match(line);
                        if (!m.Success) continue;
                        string rest = m.Groups["rest"].Value;
                        if (Regex.IsMatch(line, @"\buntil (?:end of turn|your next turn)\b|\bthis turn\b", I)) continue;   // an effect, not a static ability
                        string whoText = m.Groups["who"].Value.Trim();
                        bool self = whoText == "~";
                        if (self) { if (o.Id != c.Id) continue; }
                        else if (!InGroup(whoText, c, c.Seat, o, s.Index, seats, out _)) continue;
                        if (m.Groups["cond"].Success && Holds(m.Groups["cond"].Value, o, s, seats, activeSeat) != true) continue;
                        int k = 1, x = 0;
                        var each = Regex.Match(rest, @"^ for each (.+?)(?: and (?:has|have) .+)?$", I);
                        var where = Regex.Match(rest, @", where X is (.+)$", I);
                        if (each.Success)
                        {
                            if (Regex.IsMatch(each.Groups[1].Value, @"\band [+-]\d+/[+-]\d+ for each\b", I)) continue;   // two counts in one line: yours to judge
                            if (CountOf(each.Groups[1].Value, o, s, seats) is not int n) continue;
                            k = n;
                        }
                        else if (rest.Length > 0 && !Regex.IsMatch(rest, @"^(?: and (?:has|have) [^.]+|, and (?:has|have) [^.]+)?$", I) && !where.Success) continue;
                        if (where.Success)
                        {
                            if (Stars.Count(where.Groups[1].Value, s, seats) is not int n) continue;
                            x = n;
                        }
                        int P(string v) => v.EndsWith("X") ? (v.StartsWith("-") ? -x : x) : int.Parse(v);
                        int dp = P(m.Groups["p"].Value) * k, dt = P(m.Groups["t"].Value) * k;
                        if (dp == 0 && dt == 0) continue;
                        bp += dp; bt += dt;
                        from.Add($"{o.ShownName} {(dp >= 0 ? "+" : "")}{dp}/{(dt >= 0 ? "+" : "")}{dt}");
                    }
            return (bp, bt, from);
        }

        /// <summary>
        /// "For each attacking creature you control", "for each Equipment you control", "for each other legendary creature you control":
        /// counted with the group reader first (it knows attacking, tapped, colors), then as <see cref="Stars.Phrase"/> counts.
        /// </summary>
        public static int? CountOf(string phrase, GameCard source, Seat seat, IReadOnlyList<Seat> seats)
        {
            string q = phrase.Trim().TrimEnd('.');
            if (Regex.IsMatch(q, @"^opponents? you have$", I)) return seats.Count(s => s.Index != seat.Index && !s.Lost);   // Avatar of Growth's kind
            var on = Regex.Match(q, @"^(?:other )?(.+?) (you control|your opponents control|on the battlefield)$", I);
            if (on.Success && ReadWho(Regex.Replace(q, @" on the battlefield$", "", I)) is { } who)
                return seats.Sum(s => s.Battlefield.Count(o => o.MergedInto == 0 && Fits(who, o, s.Index, source, seat.Index, seats)));
            return Stars.Phrase(q, seat, seats);
        }

        /// <summary>A card's rules text as sentences (reminder text out): "Flying" and "Other creatures you control get +1/+1" apart.</summary>
        public static IEnumerable<string> Sentences(GameCard o)
        {
            foreach (var raw in (o.ShownText ?? "").Replace("\r", "").Split('\n'))
            {
                string line = Regex.Replace(raw.Trim(), @"\s*\([^)]*\)", "").Trim();
                if (line.Length == 0) continue;
                foreach (var s in Regex.Split(line, @"(?<=\.)\s+(?=[A-Z])"))
                    yield return s.Trim().TrimEnd('.');
            }
        }

        /// <summary>
        /// Does a static ability's condition hold now? "During your turn", "As long as you have 30 or more life", "As long as you control
        /// another artifact", "As long as you control three or more Equipment", "As long as an opponent has 10 or less life". Null: can't tell.
        /// </summary>
        public static bool? Holds(string cond, GameCard source, Seat seat, IReadOnlyList<Seat> seats, int activeSeat)
        {
            string x = cond.Replace('’', '\'').Trim().TrimEnd(',', '.').Trim();
            if (x.Length == 0) return true;
            // "As long as you have 30 or more life and an opponent has 10 or less life" (Blood Baron): both.
            var both = Regex.Match(x, @"^(as long as .+?) and (an opponent has .+|you (?:have|control) .+)$", I);
            if (both.Success)
            {
                var a = Holds(both.Groups[1].Value, source, seat, seats, activeSeat);
                var b = Holds("as long as " + both.Groups[2].Value, source, seat, seats, activeSeat);
                return a == null || b == null ? null : a.Value && b.Value;
            }
            if (Regex.IsMatch(x, @"^(during your turn|during each of your turns|as long as it's your turn)$", I)) return activeSeat < 0 || activeSeat == seat.Index;
            if (Regex.IsMatch(x, @"^(during (each |an )?opponent's turns?|during your opponents' turns|as long as it's not your turn|during turns other than yours)$", I))
                return activeSeat >= 0 && activeSeat != seat.Index;
            Match m;
            if ((m = Regex.Match(x, @"^as long as you have (\w+) or (more|less|fewer) life$", I)).Success && Abilities.Number(m.Groups[1].Value) is int life)
                return m.Groups[2].Value.Equals("more", StringComparison.OrdinalIgnoreCase) ? seat.Life >= life : seat.Life <= life;
            if ((m = Regex.Match(x, @"^as long as an opponent has (\w+) or (less|fewer|more) life$", I)).Success && Abilities.Number(m.Groups[1].Value) is int ol)
                return seats.Any(s => s.Index != seat.Index && (m.Groups[2].Value.Equals("more", StringComparison.OrdinalIgnoreCase) ? s.Life >= ol : s.Life <= ol));
            if (Regex.IsMatch(x, @"^as long as you have the city's blessing$", I)) return seat.CityBlessing;
            // "As long as the top card of your library is black" (a red card, a creature card).
            if ((m = Regex.Match(x, @"^as long as the top card of your library is (?:an? )?(\w+)(?: card)?$", I)).Success)
                return seat.Library.Count > 0 && Abilities.Fits(seat.Library[0], m.Groups[1].Value);
            if ((m = Regex.Match(x, @"^as long as you have (\w+) or more cards in hand$", I)).Success && Abilities.Number(m.Groups[1].Value) is int h) return seat.Hand.Count >= h;
            if ((m = Regex.Match(x, @"^as long as you have (?:one or fewer|no) cards in hand$", I)).Success) return seat.Hand.Count <= (x.Contains("no cards", StringComparison.OrdinalIgnoreCase) ? 0 : 1);
            if ((m = Regex.Match(x, @"^as long as you control (a|an|another|(\w+) or more) (.+)$", I)).Success)
            {
                int need = m.Groups[2].Success ? Abilities.Number(m.Groups[2].Value) ?? -1 : 1;
                if (need < 0) return null;
                bool another = m.Groups[1].Value.Equals("another", StringComparison.OrdinalIgnoreCase);
                if (ReadWho(m.Groups[3].Value + " you control") is not { } who) return null;
                int n = seat.Battlefield.Count(o => o.MergedInto == 0 && (!another || o.Id != source.Id) && Fits(who, o, seat.Index, source, seat.Index, seats));
                return n >= need;
            }
            if ((m = Regex.Match(x, @"^as long as (?:~|it|this creature) is (attacking|tapped|untapped|equipped|enchanted)$", I)).Success) return Word(m.Groups[1].Value, source, seats);
            return null;
        }

        /// <summary>Lines this class reads (for the coverage report and the deck check): a lord, an anthem, a conditional boost of its own.</summary>
        public static bool Reads(string line, string name)
        {
            string l = Abilities.Tilde(Regex.Replace(line, @"\s*\([^)]*\)", "").Trim().TrimEnd('.'), name);
            var m = Gets.Match(l);
            if (m.Success && !Regex.IsMatch(l, @"\buntil (?:end of turn|your next turn)\b|\bthis turn\b", I))
            {
                string who = m.Groups["who"].Value.Trim();
                bool okWho = Regex.IsMatch(who, @"^(?:~|this creature)$", I) || ReadsGroup(who);
                bool okCond = !m.Groups["cond"].Success || Regex.IsMatch(m.Groups["cond"].Value,
                    @"^(during your turn|during each of your turns|as long as it's your turn|as long as you have \w+ or (more|less|fewer) life|as long as an opponent has \w+ or (less|fewer|more) life|as long as you control (a|an|another|\w+ or more) .+|as long as (~|it|this creature) is \w+|as long as the top card of your library is (an? )?\w+( card)?)$", I);
                string rest = m.Groups["rest"].Value;
                bool okRest = rest.Length == 0 || Regex.IsMatch(rest, @"^(?: for each [^.]+| and (?:has|have) [^.]+|, where X is [^.]+)$", I);
                if (okWho && okCond && okRest) return true;
            }
            var have = Regex.Match(l, @"^(?:(?:As long as [^,]+|During your turn),\s*)?(.+?) (?:get [+-]\S+/[+-]\S+ and )?(?:have|lose) ([^.""]+)$", I);
            return have.Success && ReadsGroup(have.Groups[1].Value) && Keywords.ListOf(Regex.Replace(have.Groups[2].Value, @"\s+and can't have or gain .+$", "", I)).Any();
        }
    }
}
