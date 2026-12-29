using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace BreakersOfE.Playtest
{
    /// <summary>A card asking to be remembered at a step: "Phyrexian Arena: At the beginning of your upkeep, …".</summary>
    public sealed record Reminder(GameCard Card, Phase Phase, string Text, int X = -1);   // X: "that spell's mana value" (a cast trigger)

    /// <summary>
    /// "At the beginning of …" reminders, read from the cards' own rules
    /// text, so new sets work by themselves. Only reminders: what to do (and
    /// whether to) stays the player's call.
    /// </summary>
    public static class Reminders
    {
        private static readonly Dictionary<Phase, string[]> Phrases = new()
        {
            [Phase.Upkeep] = new[]
            {
                "at the beginning of your upkeep", "at the beginning of each upkeep", "at the beginning of each player's upkeep",
                "at the beginning of the upkeep", "cumulative upkeep", "echo", "vanishing", "fading",
            },
            [Phase.Draw] = new[]
            {
                "at the beginning of your draw step", "at the beginning of each player's draw step", "at the beginning of each draw step",
            },
            [Phase.Main1] = new[]
            {
                "at the beginning of your precombat main phase", "at the beginning of your first main phase",
                "at the beginning of each player's precombat main phase", "at the beginning of each precombat main phase",
            },
            [Phase.Combat] = new[]
            {
                "at the beginning of combat on your turn", "at the beginning of each combat", "at the beginning of combat",
            },
            [Phase.Main2] = new[]
            {
                "at the beginning of your postcombat main phase", "at the beginning of your second main phase",
            },
            [Phase.End] = new[]
            {
                "at the beginning of your end step", "at the beginning of each end step", "at the beginning of the end step",
                "at the beginning of each player's end step", "at the beginning of the next end step", "at end of turn",
            },
        };

        /// <summary>
        /// The reminders for these steps: from the battlefield (face up), and
        /// from the graveyard when the line talks about the graveyard (Ichorid, Bloodghast …).
        /// "Your upkeep" (and echo, fading …) only on the turn of the card's controller;
        /// "each upkeep", "each end step" … on everyone's turn.
        /// </summary>
        public static List<Reminder> For(IReadOnlyList<Seat> seats, int activeSeat, IEnumerable<Phase> phases)
        {
            var list = new List<Reminder>();
            var steps = phases.Distinct().ToList();
            foreach (var seat in seats)
            {
                bool theirTurn = seat.Index == activeSeat;
                foreach (var p in steps)
                {
                    foreach (var c in seat.Battlefield.Where(c => !c.FaceDown))
                        foreach (var line in Lines(c.ShownText, p, theirTurn))
                            list.Add(new Reminder(c, p, line));
                    foreach (var c in seat.Graveyard)
                        foreach (var line in Lines(c.ShownText, p, theirTurn).Where(l => l.Contains("graveyard", StringComparison.OrdinalIgnoreCase)))
                            list.Add(new Reminder(c, p, line));
                }
            }
            return list;
        }

        /// <summary>Phrases that only count on the controller's own turn (keywords like echo are "your upkeep" too).</summary>
        private static bool OwnTurnOnly(string phrase) =>
            phrase.Contains("your") || phrase is "cumulative upkeep" or "echo" or "vanishing" or "fading";

        /// <summary>
        /// The lines of a card's text that start something at this step (whole lines, as printed).
        /// Not the controller's turn: only the lines for every player's step ("each upkeep").
        /// </summary>
        public static IEnumerable<string> Lines(string text, Phase p, bool controllersTurn = true)
        {
            if (string.IsNullOrWhiteSpace(text)) yield break;
            foreach (var raw in text.Replace("\r", "").Split('\n'))
            {
                string line = raw.Trim();
                string lower = line.ToLowerInvariant();
                // Not inside an activated ability's effect ("{B}, {T}, Sacrifice ~: … At the beginning of the next end step, sacrifice it":
                // that's what the ability does when used, not a trigger of the card's own).
                int colon = lower.IndexOf(':');
                if (Phrases[p].Any(ph => (controllersTurn || !OwnTurnOnly(ph)) && StartsWord(lower, ph) &&
                                         (colon < 0 || lower.IndexOf(ph, StringComparison.Ordinal) < colon)))
                    yield return line;
            }
        }

        // ── "When ~ enters, …" ───────────────────────────────────────────
        /// <summary>The card's own "When ~ enters …" lines, for when it comes onto the battlefield.</summary>
        public static List<Reminder> Enters(GameCard c, Phase now) =>
            TextLines(c).Where(l => Regex.IsMatch(Abilities.Tilde(l, c.Card.Name), @"^When(?:ever)? ~ (?:enters|enters the battlefield|is turned face up)\b", RegexOptions.IgnoreCase))
                        .Select(l => new Reminder(c, now, l)).ToList();

        /// <summary>
        /// A creature just dealt combat damage to a player: its controller's "Whenever a creature (you control) deals combat damage
        /// to a player / one of your opponents / an opponent" lines, and the creature's own "Whenever ~ deals combat damage to a player".
        /// </summary>
        public static List<Reminder> CombatHit(Seat controller, GameCard attacker, Phase now)
        {
            var list = new List<Reminder>();
            foreach (var c in controller.Battlefield.Where(o => !o.FaceDown && o.MergedInto == 0))
                foreach (var line in TextLines(c))
                {
                    string l = Abilities.Tilde(line, c.Card.Name);
                    bool any = Regex.IsMatch(l, @"^Whenever (?:a|another) (?:nontoken )?creature(?: you control)? deals combat damage to (?:a player|one of your opponents|an opponent)\b", RegexOptions.IgnoreCase);
                    bool self = c.Id == attacker.Id && Regex.IsMatch(l, @"^Whenever ~ deals combat damage to (?:a player|an opponent)\b", RegexOptions.IgnoreCase);
                    if (any || self) list.Add(new Reminder(c, now, line + (any ? $" ({attacker.ShownName})" : "")));
                }
            return list;
        }

        /// <summary>
        /// A spell was just cast: its caster's permanents' "Whenever you cast a(n) … spell, …" lines that fit it
        /// (instant or sorcery, creature, noncreature, any spell), with X = that spell's mana value.
        /// </summary>
        public static List<Reminder> Casts(Seat seat, GameCard spell, Phase now)
        {
            var list = new List<Reminder>();
            string type = spell.FaceType(spell.BackUp ? 1 : 0);
            bool Has(string w) => type.Contains(w, StringComparison.OrdinalIgnoreCase);
            foreach (var c in seat.Battlefield.Where(o => !o.FaceDown && o.MergedInto == 0 && o.Id != spell.Id))
                foreach (var line in TextLines(c))
                {
                    var m = Regex.Match(Abilities.Tilde(line, c.Card.Name), @"^(?:Magecraft — )?Whenever you cast (?:or copy )?(?:an? |your first )?(.*?)\s*spells?\b", RegexOptions.IgnoreCase);
                    if (!m.Success) continue;
                    string what = m.Groups[1].Value.Trim().ToLowerInvariant();
                    bool fits = what switch
                    {
                        "" => true,
                        "instant or sorcery" => Has("Instant") || Has("Sorcery"),
                        "noncreature" => !Has("Creature"),
                        "creature" => Has("Creature"),
                        "artifact" => Has("Artifact"),
                        "enchantment" => Has("Enchantment"),
                        "instant" => Has("Instant"),
                        "sorcery" => Has("Sorcery"),
                        "multicolored" => System.Text.RegularExpressions.Regex.Matches(spell.Card.ManaCost ?? "", "[WUBRG]").Select(x => x.Value).Distinct().Count() > 1,
                        _ => Abilities.Fits(spell, Abilities.FilterFor(what)),
                    };
                    if (fits) list.Add(new Reminder(c, now, line, (int)Math.Round(spell.Card.ManaValue)));
                }
            return list;
        }

        /// <summary>
        /// A land just entered under this player's control: their permanents' "Whenever a land you control enters" and
        /// "Landfall —" lines, raised only when an "if you control N or more lands" condition is met now.
        /// </summary>
        public static List<Reminder> LandEnters(Seat seat, Phase now)
        {
            var list = new List<Reminder>();
            int lands = seat.Battlefield.Count(o => o.MergedInto == 0 && o.FaceType(o.BackUp ? 1 : 0).Contains("Land", StringComparison.OrdinalIgnoreCase));
            foreach (var c in seat.Battlefield.Where(o => !o.FaceDown && o.MergedInto == 0))
                foreach (var line in TextLines(c))
                {
                    string l = Abilities.Tilde(line, c.Card.Name);
                    if (!Regex.IsMatch(l, @"^(?:Landfall — )?Whenever a land (?:you control )?enters\b", RegexOptions.IgnoreCase)) continue;
                    var need = Regex.Match(l, @"\bif you control (\w+) or more lands\b", RegexOptions.IgnoreCase);
                    if (need.Success && Abilities.Number(need.Groups[1].Value) is int n && lands < n) continue;   // not yet
                    list.Add(new Reminder(c, now, line));
                }
            return list;
        }

        /// <summary>
        /// A reminder the table can carry out ("…, you may create Boo, a legendary 1/1 red Hamster creature token"): its
        /// effect as an ability with no cost, for a Do it button; null when the table can't read it.
        /// </summary>
        public static Ability? Doable(Reminder r)
        {
            var m = Regex.Match(Abilities.Tilde(r.Text, r.Card.Card.Name), @"^(?:When|Whenever|At)\b[^,]*?, (.+?)\.?$", RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            string effect = Regex.Replace(Regex.Replace(m.Groups[1].Value, @"\s+\([^)]*\)$", ""), @"^you may ", "", RegexOptions.IgnoreCase);
            // "its controller may pay 1 life. If they do, they draw a card" (Gix): pay the life, draw.
            effect = Regex.Replace(effect, @"^(?:its controller|that player|they) may pay (\w+) life\. If they do, they draw (a card|\w+ cards)\.?$", "you lose $1 life. Draw $2", RegexOptions.IgnoreCase);
            // A cast trigger's X: "create an X/X colorless Construct …, where X is that spell's mana value".
            if (r.X >= 0 && Regex.IsMatch(effect, @", where X is that spell's mana value$", RegexOptions.IgnoreCase))
            {
                effect = Regex.Replace(effect, @", where X is that spell's mana value$", "", RegexOptions.IgnoreCase);
                effect = Regex.Replace(effect, @"\ban X/X\b", $"a {r.X}/{r.X}", RegexOptions.IgnoreCase);
                effect = Regex.Replace(effect, @"\bX\b", r.X.ToString());
            }
            // "if you control seven or more lands, exile Nissa, …": only raised when it's met (LandEnters), so carry on with the rest.
            effect = Regex.Replace(effect, @"^if you control \w+ or more lands, ", "", RegexOptions.IgnoreCase);
            // "if an opponent controls more lands than you, search …" (Loyal Warhound): only raised when it holds.
            effect = Regex.Replace(effect, @"^if an opponent controls more lands than you, ", "", RegexOptions.IgnoreCase);
            if (Regex.IsMatch(effect, @"^(if|unless)\b", RegexOptions.IgnoreCase)) return null;      // an intervening "if": yours to judge
            effect = char.ToUpperInvariant(effect[0]) + effect[1..];
            var read = Abilities.ReadSpell(effect, "~").FirstOrDefault();
            if (read == null || !read.Understood) return null;
            var a = new Ability { Kind = AbilityKind.Activated, Text = r.Text, CostText = "", EffectText = effect, Triggered = true };
            a.Effects.AddRange(read.Effects);
            a.Choices.AddRange(read.Choices);
            return a;
        }

        // ── Combat: "whenever … attacks / blocks / dies" ─────────────────
        /// <summary>The card's own lines: a trigger ("When…", "Whenever…") or a keyword line ("Annihilator 2", "Flying, exalted").</summary>
        private static IEnumerable<string> TextLines(GameCard c) =>
            string.IsNullOrWhiteSpace(c.ShownText) ? Enumerable.Empty<string>()
                : c.ShownText.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0);

        private static bool IsTrigger(string line) => line.StartsWith("When", StringComparison.OrdinalIgnoreCase);

        /// <summary>The line speaks of the card itself: its name, "this creature", or "~".</summary>
        private static bool AboutItself(string line, GameCard c)
        {
            string name = c.FaceName(c.BackUp ? 1 : 0);
            string front = name.Split(',')[0];                                   // "Krenko, Mob Boss" is "Krenko" in its text
            return line.Contains("this creature", StringComparison.OrdinalIgnoreCase) || line.Contains("this vehicle", StringComparison.OrdinalIgnoreCase) ||
                   line.Contains('~') || (name.Length > 0 && line.Contains(name, StringComparison.OrdinalIgnoreCase)) ||
                   (front.Length > 2 && line.Contains(front, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>A keyword line (no reminder text needed) holding one of these keywords: "Flying, exalted" has exalted.</summary>
        private static bool HasKeywordLine(string line, params string[] keywords) =>
            !IsTrigger(line) && keywords.Any(k => Regex.IsMatch(Regex.Replace(line, @"\([^)]*\)", ""), $@"(^|[,;]\s*){Regex.Escape(k)}\b", RegexOptions.IgnoreCase));

        private static void AddOnce(List<Reminder> list, GameCard c, string line)
        {
            if (!list.Any(r => r.Card.Id == c.Id && r.Text == line)) list.Add(new Reminder(c, Phase.Combat, line));
        }

        /// <summary>
        /// Attackers declared: each attacker's "Whenever ~ attacks" (and annihilator, battle cry, melee, myriad, mentor, training,
        /// dethrone …); the attacking player's "whenever a creature you control attacks" and exalted (one attacker alone);
        /// the defending player's "whenever a creature attacks you".
        /// </summary>
        public static List<Reminder> Attacks(Seat attacker, IEnumerable<Seat> seats, IReadOnlyList<GameCard> attackers)
        {
            var list = new List<Reminder>();
            foreach (var a in attackers)
                foreach (var line in TextLines(a))
                {
                    if (IsTrigger(line) && Regex.IsMatch(line, @"\battacks?\b", RegexOptions.IgnoreCase) && AboutItself(line, a) &&
                        !Regex.IsMatch(line, @"\battacks? you\b", RegexOptions.IgnoreCase)) AddOnce(list, a, line);
                    else if (HasKeywordLine(line, "Annihilator", "Battle cry", "Melee", "Myriad", "Mentor", "Training", "Dethrone")) AddOnce(list, a, line);
                }
            var ids = attackers.Select(a => a.Id).ToHashSet();
            foreach (var s in seats)
                foreach (var c in s.Battlefield.Where(c => !c.FaceDown && c.MergedInto == 0))
                    foreach (var line in TextLines(c))
                    {
                        string l = line.ToLowerInvariant();
                        if (s.Index == attacker.Index)
                        {
                            if (IsTrigger(line) && (l.Contains("you control attack") || l.Contains("whenever you attack") ||
                                                    l.Contains("whenever a creature attacks") || l.Contains("creatures attack")) &&
                                !(ids.Contains(c.Id) && list.Any(r => r.Card.Id == c.Id && r.Text == line))) AddOnce(list, c, line);
                            else if (attackers.Count == 1 && HasKeywordLine(line, "Exalted")) AddOnce(list, c, line + " (attacking alone)");
                        }
                        else if (IsTrigger(line) && (l.Contains("attacks you") || l.Contains("attack you") || l.Contains("an opponent attacks") ||
                                                     l.Contains("whenever a creature attacks") || l.Contains("an opponent controls attack")))
                            AddOnce(list, c, line);
                    }
            return list;
        }

        /// <summary>A block: the blocker's "Whenever ~ blocks", the attacker's "Whenever ~ becomes blocked" (and bushido, flanking, rampage, afflict).</summary>
        public static List<Reminder> Blocks(GameCard blocker, GameCard attacker, bool firstBlock)
        {
            var list = new List<Reminder>();
            foreach (var line in TextLines(blocker))
            {
                if (IsTrigger(line) && Regex.IsMatch(line, @"\bblocks\b", RegexOptions.IgnoreCase) && AboutItself(line, blocker)) AddOnce(list, blocker, line);
                else if (HasKeywordLine(line, "Bushido")) AddOnce(list, blocker, line);
            }
            if (firstBlock)                                                          // "becomes blocked" triggers once, however many block it
                foreach (var line in TextLines(attacker))
                {
                    if (IsTrigger(line) && line.Contains("becomes blocked", StringComparison.OrdinalIgnoreCase) && AboutItself(line, attacker)) AddOnce(list, attacker, line);
                    else if (HasKeywordLine(line, "Bushido", "Rampage", "Afflict")) AddOnce(list, attacker, line);
                    else if (HasKeywordLine(line, "Flanking") && !Keywords.Printed(blocker.ShownText).Contains("Flanking")) AddOnce(list, attacker, line);
                }
            return list;
        }

        /// <summary>Creatures died: their own "When ~ dies", and every "whenever a creature / another creature dies" on the table (Blood Artist).</summary>
        public static List<Reminder> Deaths(IEnumerable<Seat> seats, IReadOnlyList<GameCard> died)
        {
            var list = new List<Reminder>();
            if (died.Count == 0) return list;
            bool AnyCreature(string l) => Regex.IsMatch(l, @"\b(a|another|one or more|each)\b[^.,]*\bcreatures?\b[^.]*\bdies?\b", RegexOptions.IgnoreCase) ||
                                          Regex.IsMatch(l, @"\bcreatures?\b[^.]*\b(you control|an opponent controls|your opponents control)\b[^.]*\bdies?\b", RegexOptions.IgnoreCase);
            foreach (var d in died)
                foreach (var line in TextLines(d))
                    if (IsTrigger(line) && Regex.IsMatch(line, @"\bdies?\b", RegexOptions.IgnoreCase) && (AboutItself(line, d) || AnyCreature(line)))
                        AddOnce(list, d, line);
            var gone = died.Select(d => d.Id).ToHashSet();
            foreach (var s in seats)
                foreach (var c in s.Battlefield.Where(c => !c.FaceDown && c.MergedInto == 0 && !gone.Contains(c.Id)))
                    foreach (var line in TextLines(c))
                        if (IsTrigger(line) && AnyCreature(line)) AddOnce(list, c, line + (died.Count > 1 ? $" ({died.Count} died)" : ""));
            return list;
        }

        /// <summary>The phrase is in the line, as words (so "echo" doesn't match "echoing" in flavor-like text, and reminder text in parentheses still counts).</summary>
        private static bool StartsWord(string line, string phrase)
        {
            int i = line.IndexOf(phrase, StringComparison.Ordinal);
            while (i >= 0)
            {
                bool before = i == 0 || !char.IsLetter(line[i - 1]);
                int end = i + phrase.Length;
                bool after = end >= line.Length || !char.IsLetter(line[end]);
                if (before && after) return true;
                i = line.IndexOf(phrase, i + 1, StringComparison.Ordinal);
            }
            return false;
        }
    }
}
