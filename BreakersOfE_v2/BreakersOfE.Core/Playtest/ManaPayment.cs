using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace BreakersOfE.Playtest
{
    /// <summary>
    /// Paying for a spell as it's played: its mana cost (its face's, plus commander
    /// tax), what the pool already covers, and a suggestion of which untapped
    /// sources to tap for the rest. The player can change the suggestion, or skip
    /// paying altogether (every assist is a "you may").
    /// </summary>
    public static class ManaPayment
    {
        /// <summary>The cost to pay for this face: "{2}{B}{B}" (+ commander tax as generic; {X} as <paramref name="x"/>).</summary>
        public static string CostOf(GameCard c, bool back, int tax = 0, int x = 0)
        {
            string cost = BreakersOfE.Models.CardFaces.Side(BreakersOfE.Models.CardFaces.Sides(c.Card.ManaCost), back ? 1 : 0).Trim();
            // Discarded with madness: its madness cost instead.
            if (c.Madness && Regex.Match(c.ShownText ?? "", @"(?:^|\n)Madness ((?:\{[^}]+\})+)", RegexOptions.IgnoreCase) is { Success: true } mad) cost = mad.Groups[1].Value;
            int xs = Regex.Matches(cost, @"\{X\}", RegexOptions.IgnoreCase).Count;
            cost = Regex.Replace(cost, @"\{X\}", "", RegexOptions.IgnoreCase);
            int extra = tax + xs * Math.Max(0, x);
            if (extra != 0)
            {
                // More (commander tax, X, Thalia) adds generic mana; less (The Earth Crystal) takes generic away, never below none.
                var g = Regex.Match(cost, @"\{(\d+)\}");
                int generic = (g.Success ? int.Parse(g.Groups[1].Value) : 0) + extra;
                string sym = generic > 0 ? "{" + generic + "}" : "";
                cost = g.Success ? cost.Remove(g.Index, g.Length).Insert(g.Index, sym) : sym + cost;
                if (cost.Length == 0 && generic <= 0) cost = "{0}";
            }
            return cost;
        }

        // ── Spells that cost more or less ────────────────────────────────
        // "Green creature spells you cast cost {1} less to cast" (The Earth Crystal), "Noncreature spells cost {1} more
        // to cast" (Thalia), "Spells your opponents cast cost {1} more to cast" — read from the battlefield as the spell is paid for.
        private static readonly Regex CostChange = new(
            @"^(?<what>[A-Za-z ,]*?)\s*spells (?<who>you cast|your opponents cast|each opponent casts)?\s*cost \{(?<n>\d+)\} (?<dir>less|more) to cast\.?$",
            RegexOptions.IgnoreCase);

        /// <summary>
        /// Generic mana added to (more) or taken from (less, as a negative number) this spell's cost by the permanents on the
        /// table, and which cards did it ("The Earth Crystal: {1} less").
        /// </summary>
        public static (int Change, List<string> Why) CostChanges(GameCard spell, bool back, Seat caster, IEnumerable<Seat> seats)
        {
            int change = 0;
            var why = new List<string>();
            var all = seats as IReadOnlyList<Seat> ?? seats.ToList();
            string spellType = spell.FaceType(back ? 1 : 0);
            // Its own: "Affinity for artifacts", "This spell costs {1} less to cast for each attacking creature you control" (attacking creatures),
            // and affinity given to it ("Artifact creature spells you cast have affinity for artifacts").
            var ownLines = (spell.ShownText ?? "").Replace("\r", "").Split('\n').Select(l => Regex.Replace(l.Trim(), @"\s*\([^)]*\)", "")).ToList();
            foreach (var p in caster.Battlefield.Where(o => !o.FaceDown && o.MergedInto == 0))
                foreach (var gm in Regex.Matches(p.ShownText ?? "", @"(?:^|\.\s*|\n)(?<what>[A-Za-z ]*?)\s*spells you cast have (?<kw>affinity for \w+)", RegexOptions.IgnoreCase).Cast<Match>())
                    if (SpellFits(spell, back, gm.Groups["what"].Value)) ownLines.Add(gm.Groups["kw"].Value);
            foreach (var line in ownLines)
            {
                var aff = Regex.Match(line, @"^Affinity for (\w+?)s?$", RegexOptions.IgnoreCase);
                if (aff.Success)
                {
                    int k = caster.Battlefield.Count(o => o.MergedInto == 0 && o.TypeNow.Contains(aff.Groups[1].Value, StringComparison.OrdinalIgnoreCase));
                    if (k > 0) { change -= k; why.Add($"affinity for {aff.Groups[1].Value.ToLowerInvariant()}s: {{{k}}} less"); }
                    continue;
                }
                var each = Regex.Match(line, @"^This spell costs \{(\d+)\} (less|more) to cast for each (.+?)\.?$", RegexOptions.IgnoreCase);
                if (each.Success && Statics.CountOf(each.Groups[3].Value, spell, caster, all) is int cnt && cnt > 0)
                {
                    int d = int.Parse(each.Groups[1].Value) * cnt;
                    bool lessOwn = each.Groups[2].Value.Equals("less", StringComparison.OrdinalIgnoreCase);
                    change += lessOwn ? -d : d;
                    why.Add($"{{{d}}} {(lessOwn ? "less" : "more")} ({cnt} × {each.Groups[3].Value})");
                }
            }
            // "Creature spells you cast cost {1} less to cast for each 1 life your opponents have lost this turn."
            foreach (var p in caster.Battlefield.Where(o => !o.FaceDown && o.MergedInto == 0 && !o.LostAbilities))
                foreach (Match lm in Regex.Matches(p.ShownText ?? "", @"(?<what>[A-Za-z ]*?)\s*spells you cast cost \{(?<n>\d+)\} less to cast for each 1 life your opponents have lost this turn", RegexOptions.IgnoreCase))
                {
                    if (!SpellFits(spell, back, lm.Groups["what"].Value.Trim())) continue;
                    int lost = all.Where(s => s.Index != caster.Index).Sum(s => s.LifeLostThisTurn);
                    if (lost <= 0) continue;
                    int d = int.Parse(lm.Groups["n"].Value) * lost;
                    change -= d;
                    why.Add($"{p.ShownName}: {{{d}}} less ({lost} life your opponents lost this turn)");
                }
            // "The first legendary creature spell you cast each turn costs {2} less to cast": none of that kind cast yet this turn.
            foreach (var p in caster.Battlefield.Where(o => !o.FaceDown && o.MergedInto == 0))
                foreach (Match fm in Regex.Matches(p.ShownText ?? "", @"The first (?<what>[A-Za-z ]+?) spell you cast each turn costs \{(?<n>\d+)\} less to cast", RegexOptions.IgnoreCase))
                {
                    string what = fm.Groups["what"].Value;
                    if (!SpellFits(spell, back, what)) continue;
                    if (caster.CastTypes.Any(t => TypeFits(t, what))) continue;
                    int n1 = int.Parse(fm.Groups["n"].Value);
                    change -= n1;
                    why.Add($"{p.ShownName}: {{{n1}}} less (first {what} spell this turn)");
                }
            foreach (var seat in seats)
                foreach (var p in seat.Battlefield.Where(o => !o.FaceDown && o.MergedInto == 0))
                    foreach (var raw in (p.ShownText ?? "").Replace("\r", "").Split('\n'))
                    {
                        string line = Regex.Replace(raw.Trim(), @"\s*\([^)]*\)", "");
                        var m = CostChange.Match(line);
                        if (!m.Success) continue;
                        string who = m.Groups["who"].Value.ToLowerInvariant();
                        bool mine = seat.Index == caster.Index;
                        if (who == "you cast" && !mine) continue;
                        if (who.Length > 0 && who != "you cast" && mine) continue;
                        if (!SpellFits(spell, back, m.Groups["what"].Value)) continue;
                        int n = int.Parse(m.Groups["n"].Value);
                        bool less = m.Groups["dir"].Value.Equals("less", StringComparison.OrdinalIgnoreCase);
                        change += less ? -n : n;
                        why.Add($"{p.ShownName}: {{{n}}} {(less ? "less" : "more")}");
                    }
            return (change, why);
        }

        private static readonly string[] ColorWords = { "white", "blue", "black", "red", "green" };

        /// <summary>A cast this turn (its type line and name, as <see cref="Seat.CastTypes"/> keeps it) is of this kind ("legendary creature", "historic").</summary>
        private static bool TypeFits(string castType, string what)
        {
            foreach (var w in what.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                string x = w.ToLowerInvariant();
                bool ok = x == "historic" ? Regex.IsMatch(castType, @"\b(Artifact|Legendary|Saga)\b", RegexOptions.IgnoreCase)
                        : castType.Contains(x, StringComparison.OrdinalIgnoreCase);
                if (!ok) return false;
            }
            return true;
        }

        /// <summary>"The first historic spell you cast each turn has convoke": none of that kind cast yet this turn, and the spell is one.</summary>
        private static bool FirstEachTurn(GameCard spell, Seat caster, string kw) =>
            caster.Battlefield.Any(o => !o.FaceDown && o.MergedInto == 0 &&
                Regex.Matches(o.ShownText ?? "", $@"The first (?<what>[A-Za-z ]+?) spell you cast each turn has {kw}\b", RegexOptions.IgnoreCase).Any(m =>
                    SpellFits(spell, false, m.Groups["what"].Value) && !caster.CastTypes.Any(t => TypeFits(t, m.Groups["what"].Value))));

        /// <summary>"Green creature", "Noncreature", "Instant and sorcery", "" (any spell): does the spell fit?</summary>
        private static bool SpellFits(GameCard spell, bool back, string what)
        {
            what = what.Trim();
            if (what.Length == 0) return true;
            if (Regex.IsMatch(what, @"\b(that|with|named|first|each)\b", RegexOptions.IgnoreCase)) return false;   // too particular: yours to judge
            string type = spell.FaceType(back ? 1 : 0);
            string cost = BreakersOfE.Models.CardFaces.Side(BreakersOfE.Models.CardFaces.Sides(spell.Card.ManaCost), back ? 1 : 0);
            string colors = string.Concat("WUBRG".Where(ch => cost.Contains(ch, StringComparison.OrdinalIgnoreCase)));
            foreach (var alt in Regex.Split(what, @"\s*(?:,\s*(?:and|or)?|\band\b|\bor\b)\s*", RegexOptions.IgnoreCase).Where(a => a.Trim().Length > 0))
            {
                bool all = true;
                foreach (var word in alt.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    string w = word.ToLowerInvariant();
                    bool neg = w.StartsWith("non") && w.Length > 3;
                    string core = neg ? w[3..].TrimStart('-') : w;
                    int ci = Array.IndexOf(ColorWords, core);
                    bool has = core == "historic" ? Regex.IsMatch(type, @"\b(Artifact|Legendary|Saga)\b", RegexOptions.IgnoreCase)
                             : ci >= 0 ? colors.Contains("WUBRG"[ci])
                             : core == "colorless" ? colors.Length == 0
                             : core is "multicolored" ? colors.Length > 1
                             : core is "monocolored" ? colors.Length == 1
                             : type.Contains(core, StringComparison.OrdinalIgnoreCase);
                    if (has == neg) all = false;
                }
                if (all) return true;
            }
            return false;
        }

        /// <summary>The cost has an {X} in it (asked for when paying).</summary>
        /// <summary>
        /// Convoke and improvise for this spell: its own keyword, or a permanent of the caster's that gives it ("Creature spells you
        /// cast have convoke", "Spells you cast have improvise").
        /// </summary>
        public static (bool Convoke, bool Improvise) Helpers(GameCard spell, Seat caster)
        {
            bool Own(string kw) => Regex.IsMatch(spell.ShownText ?? "", $@"(?im)^(?:[\w ]+, )*{kw}\b");
            bool Given(string kw) => caster.Battlefield.Any(o => !o.FaceDown && o.MergedInto == 0 &&
                Regex.Matches(o.ShownText ?? "", $@"\b(?:(\w+(?: \w+)?) )?spells you cast have {kw}\b", RegexOptions.IgnoreCase).Any(m =>
                    !m.Groups[1].Success || m.Groups[1].Value.Length == 0 || Abilities.Fits(spell, m.Groups[1].Value) ||
                    Regex.IsMatch(m.Groups[1].Value, @"^(white|blue|black|red|green)$", RegexOptions.IgnoreCase) && ColorsOf(spell).Contains(ColorLetter(m.Groups[1].Value))));
            return (Own("Convoke") || Given("convoke") || FirstEachTurn(spell, caster, "convoke"), Own("Improvise") || Given("improvise") || FirstEachTurn(spell, caster, "improvise"));
        }

        private static char ColorLetter(string word) => word.ToLowerInvariant() switch { "white" => 'W', "blue" => 'U', "black" => 'B', "red" => 'R', _ => 'G' };

        /// <summary>A card's colors, from its mana cost (a token's from its color identity).</summary>
        public static HashSet<char> ColorsOf(GameCard c)
        {
            var set = new HashSet<char>(Regex.Matches(c.Card.ManaCost ?? "", @"\{([^}]+)\}").SelectMany(m => m.Groups[1].Value.ToUpperInvariant()).Where(ch => "WUBRG".Contains(ch)));
            if (set.Count == 0 && c.IsToken) foreach (var ch in (c.Card.ColorIdentity ?? "").ToUpperInvariant().Where(ch => "WUBRG".Contains(ch))) set.Add(ch);
            return set;
        }

        /// <summary>
        /// The creatures (convoke: summoning-sick ones too) and artifacts (improvise) that can help pay: each pays {1}, and a
        /// convoking creature one mana of its color. As options for the pay window (Help says which).
        /// </summary>
        public static List<(GameCard Card, List<ManaOption> Options)> HelperSources(GameCard spell, Seat caster, IEnumerable<int> already)
        {
            var (convoke, improvise) = Helpers(spell, caster);
            var list = new List<(GameCard, List<ManaOption>)>();
            var skip = already.ToHashSet();
            foreach (var o in caster.Battlefield.Where(o => !o.Tapped && o.MergedInto == 0 && o.Id != spell.Id))
            {
                var opts = new List<ManaOption>();
                if (convoke && o.IsCreatureNow)
                {
                    foreach (var ch in ColorsOf(o).OrderBy(ch => "WUBRG".IndexOf(ch))) opts.Add(new ManaOption(ch.ToString()) { Help = "convoke" });
                    opts.Add(new ManaOption("C") { Help = "convoke" });
                }
                else if (improvise && o.TypeNow.Contains("Artifact", StringComparison.OrdinalIgnoreCase)) opts.Add(new ManaOption("C") { Help = "improvise" });
                if (opts.Count > 0 && !skip.Contains(o.Id)) list.Add((o, opts));
            }
            return list;
        }

        public static bool HasX(GameCard c, bool back) =>
            BreakersOfE.Models.CardFaces.Side(BreakersOfE.Models.CardFaces.Sides(c.Card.ManaCost), back ? 1 : 0).Contains("{X}", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// How much of the cost this mana leaves unpaid (0: it's covered). Colored symbols first, hybrids by either half
        /// (or 2 generic for {2/W}), then generic from colorless and the biggest piles. Phyrexian {B/P} counts as unpaid
        /// unless there's {B} (the life is yours to pay).
        /// </summary>
        public static int Short(IReadOnlyDictionary<string, int> mana, string cost)
        {
            var have = mana.Where(kv => kv.Value > 0).ToDictionary(kv => kv.Key, kv => kv.Value);
            bool Take(string m)
            {
                if (have.GetValueOrDefault(m) <= 0) return false;
                if (--have[m] == 0) have.Remove(m);
                return true;
            }
            int unpaid = 0, generic = 0;
            var hybrids = new List<string[]>();
            foreach (Match m in Regex.Matches(cost, @"\{([^}]+)\}"))
            {
                string s = m.Groups[1].Value.ToUpperInvariant();
                if (int.TryParse(s, out int n)) generic += n;
                else if (s.Contains('/')) hybrids.Add(s.Split('/'));
                else if (s.Length == 1 && "WUBRGC".Contains(s)) { if (!Take(s)) unpaid++; }
            }
            foreach (var h in hybrids)
            {
                if (h.Any(Take)) continue;
                if (h.FirstOrDefault(p => int.TryParse(p, out _)) is { } two) generic += int.Parse(two);
                else unpaid++;
            }
            int left = have.Values.Sum();
            return unpaid + Math.Max(0, generic - left);
        }

        /// <summary>The mana an option adds when tapped now (Mana Reflection and the like counted).</summary>
        public static string Makes(GameCard c, ManaOption o, Seat seat, IEnumerable<Seat> seats) =>
            ManaSources.Total(o, ManaSources.ExtraFor(c, seat, seats));

        private static void Add(Dictionary<string, int> pool, string mana)
        {
            foreach (char ch in mana) pool[ch.ToString()] = pool.GetValueOrDefault(ch.ToString()) + 1;
        }

        /// <summary>The pool after tapping these.</summary>
        public static Dictionary<string, int> After(IReadOnlyDictionary<string, int> pool, IEnumerable<string> made)
        {
            var have = pool.ToDictionary(kv => kv.Key, kv => kv.Value);
            foreach (var m in made) Add(have, m);
            return have;
        }

        /// <summary>
        /// A suggestion: which sources to tap (and for what) so the pool covers the cost. Greedy: each step taps the
        /// source that pays the most, preferring the one that can make the fewest colors (so a dual land is kept for
        /// what only it can pay), lands before creatures, and options that cost nothing else (no pay, no damage, no sacrifice).
        /// </summary>
        public static List<(GameCard Card, ManaOption Option)> Suggest(string cost, IReadOnlyDictionary<string, int> pool,
                                                                         IReadOnlyList<(GameCard Card, List<ManaOption> Options, string[] Makes)> sources)
        {
            var plan = new List<(GameCard, ManaOption)>();
            var have = pool.ToDictionary(kv => kv.Key, kv => kv.Value);
            var used = new HashSet<int>();
            while (Short(have, cost) > 0)
            {
                int now = Short(have, cost);
                (GameCard Card, ManaOption Option, string Makes, int Short, int Rank)? best = null;
                foreach (var (card, options, makes) in sources)
                {
                    if (used.Contains(card.Id)) continue;
                    int colors = options.SelectMany(o => o.Mana).Distinct().Count();
                    for (int i = 0; i < options.Count; i++)
                    {
                        var o = options[i];
                        if (o.Cost.Length > 0 || o.Sacrifice) continue;                         // a Signet's {1}, a Treasure: yours to choose
                        var trial = have.ToDictionary(kv => kv.Key, kv => kv.Value);
                        Add(trial, makes[i]);
                        int after = Short(trial, cost);
                        if (after >= now) continue;
                        int rank = colors * 10 + (card.IsLandNow ? 0 : 5) + (o.Damage > 0 ? 3 : 0);
                        if (best == null || after < best.Value.Short || (after == best.Value.Short && rank < best.Value.Rank))
                            best = (card, o, makes[i], after, rank);
                    }
                }
                if (best == null) break;                                                         // nothing helps: the rest is short
                used.Add(best.Value.Card.Id);
                plan.Add((best.Value.Card, best.Value.Option));
                Add(have, best.Value.Makes);
            }
            return plan;
        }
    }
}
