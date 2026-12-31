using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace BreakersOfE.Playtest
{
    /// <summary>A card asking to be remembered at a step: "Phyrexian Arena: At the beginning of your upkeep, …".</summary>
    public sealed record Reminder(GameCard Card, Phase Phase, string Text, int X = -1, int Who = -1, int About = -1);   // About: the card it's about ("that creature"), -1 none   // Who: the player it's about ("that player": who drew, who cast), -1 none   // X: "that spell's mana value" (a cast trigger)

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
                "at the beginning of the upkeep", "cumulative upkeep", "echo", "vanishing", "fading", "at the beginning of each opponent's upkeep",
            },
            [Phase.Draw] = new[]
            {
                "at the beginning of your draw step", "at the beginning of each player's draw step", "at the beginning of each draw step",
                "at the beginning of each opponent's draw step",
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
                "at the beginning of each opponent's end step",
            },
        };

        /// <summary>
        /// The reminders for these steps: from the battlefield (face up), and
        /// from the graveyard when the line talks about the graveyard (Ichorid, Bloodghast …).
        /// "Your upkeep" (and echo, fading …) only on the turn of the card's controller;
        /// "each upkeep", "each end step" … on everyone's turn.
        /// </summary>
        /// <summary>Step reminders for steps passed in different turns: each step with whose turn it was.</summary>
        public static List<Reminder> For(IReadOnlyList<Seat> seats, IEnumerable<(Phase Phase, int Seat)> passed)
        {
            var list = new List<Reminder>();
            foreach (var grp in passed.GroupBy(x => x.Seat))
                list.AddRange(For(seats, grp.Key, grp.Select(x => x.Phase)));
            return list;
        }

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
                            if (StepIfHolds(line, seat, seats, activeSeat)) list.Add(new Reminder(c, p, line));
                    foreach (var c in seat.Graveyard)
                        foreach (var line in Lines(c.ShownText, p, theirTurn).Where(l => l.Contains("graveyard", StringComparison.OrdinalIgnoreCase)))
                            list.Add(new Reminder(c, p, line));
                }
            }
            return list;
        }

        /// <summary>
        /// A step trigger's "if" that the table can count: "if that player controls more creatures than you" (that player: whose turn it
        /// is), "if an opponent controls more lands than you", "if you have no cards in hand". Anything else: true (the reminder shows).
        /// </summary>
        public static bool StepIfHolds(string line, Seat seat, IReadOnlyList<Seat> seats, int activeSeat)
        {
            int Count(Seat s, string kind) => s.Battlefield.Count(o => o.MergedInto == 0 && Abilities.Fits(o, kind));
            var m = Regex.Match(line, @",\s*if that player controls more (creatures|lands|artifacts|enchantments) than you\b", RegexOptions.IgnoreCase);
            if (m.Success && activeSeat >= 0 && activeSeat < seats.Count)
            {
                string kind = m.Groups[1].Value.TrimEnd('s');
                return Count(seats[activeSeat], kind) > Count(seat, kind);
            }
            m = Regex.Match(line, @",\s*if an opponent controls more (creatures|lands) than you\b", RegexOptions.IgnoreCase);
            if (m.Success) { string kind = m.Groups[1].Value.TrimEnd('s'); return seats.Any(o => o.Index != seat.Index && Count(o, kind) > Count(seat, kind)); }
            if (Regex.IsMatch(line, @",\s*if you have no cards in hand\b", RegexOptions.IgnoreCase)) return seat.Hand.Count == 0;
            // "if an opponent lost 2 or more life this turn" (damage counts: it's life lost).
            m = Regex.Match(line, @",\s*if an opponent lost (\w+) or more life this turn\b", RegexOptions.IgnoreCase);
            if (m.Success && Abilities.Number(m.Groups[1].Value) is int lost) return seats.Any(o => o.Index != seat.Index && o.LifeLostThisTurn >= lost);
            return true;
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
                if (Phrases[p].Any(ph => (controllersTurn || !OwnTurnOnly(ph)) && (!controllersTurn || !ph.Contains("opponent's")) && StartsWord(lower, ph) &&
                                         (colon < 0 || lower.IndexOf(ph, StringComparison.Ordinal) < colon)))
                    yield return line;
            }
        }

        // ── "When ~ enters, …" ───────────────────────────────────────────
        /// <summary>The card's own "When ~ enters …" lines, for when it comes onto the battlefield.</summary>
        public static List<Reminder> Enters(GameCard c, Phase now) =>
            TextLines(c).Where(l => Regex.IsMatch(Abilities.Tilde(l, c.Card.Name), @"^(?:[\w' ]+ — )?When(?:ever)? (?:~|this creature|this artifact|this enchantment|this land) (?:enters|enters the battlefield|is turned face up)\b", RegexOptions.IgnoreCase) ||
                                    Regex.IsMatch(l, @"^(?:Hideaway \d+|Champion an? [\w-]+)", RegexOptions.IgnoreCase))     // keyword triggers as it enters: a reminder
                        .Select(l => new Reminder(c, now, l)).ToList();

        /// <summary>
        /// Something just entered the battlefield: the table's "Whenever another creature you control enters", "Whenever a creature you
        /// control enters", "Whenever one or more other creatures you control with power 2 or less enter", constellation ("Whenever ~ or
        /// another enchantment you control enters"), "Whenever an artifact or creature an opponent controls enters" lines that fit it.
        /// Its own "When ~ enters" is <see cref="Enters"/>; lands entering are <see cref="LandEnters"/>.
        /// </summary>
        public static List<Reminder> OthersEnter(IReadOnlyList<Seat> seats, GameCard entered, Phase now)
        {
            var list = new List<Reminder>();
            foreach (var s in seats)
                foreach (var c in s.Battlefield.Where(o => !o.FaceDown && o.MergedInto == 0 && !o.LostAbilities))
                    foreach (var line in TextLines(c))
                    {
                        string l = Abilities.Tilde(Regex.Replace(line, @"\s*\([^)]*\)", ""), c.FaceName(c.BackUp ? 1 : 0));
                        var m = Regex.Match(l, @"^(?:[\w' ]+ — )?Whenever (?<self>~ or )?(?<who>(?:another|an?|one or more(?: other)?) .+?) enters?(?: the battlefield)?(?<under> under your control| under an opponent's control)?(?:,| and)", RegexOptions.IgnoreCase);
                        if (!m.Success) continue;
                        string who = m.Groups["who"].Value.Trim();
                        bool another = Regex.IsMatch(who, @"^(?:another|one or more other)\b", RegexOptions.IgnoreCase);
                        who = Regex.Replace(who, @"^(?:another|an?|one or more(?: other)?)\s+", "", RegexOptions.IgnoreCase);
                        if (Regex.IsMatch(who, @"\blands?\b", RegexOptions.IgnoreCase) && !Regex.IsMatch(who, @"\bnonland\b", RegexOptions.IgnoreCase)) continue;   // landfall: LandEnters
                        if (m.Groups["under"].Success) who += m.Groups["under"].Value.Contains("your", StringComparison.OrdinalIgnoreCase) ? " you control" : " an opponent controls";
                        bool self = c.Id == entered.Id;
                        if (self && another && !m.Groups["self"].Success) continue;
                        if (self && m.Groups["self"].Success) { list.Add(new Reminder(c, now, line)); continue; }
                        if (Statics.ReadWho(who) is not { } group) continue;
                        if (!Statics.Fits(group, entered, entered.Seat, c, s.Index, seats)) continue;
                        list.Add(new Reminder(c, now, line + (self ? "" : $" ({entered.ShownName})")));
                    }
            // In a graveyard: "Whenever a 1/1 creature you control enters, you may return this card from your graveyard to the battlefield".
            foreach (var s in seats.Where(s => s.Index == entered.Seat))
                foreach (var c in s.Graveyard)
                    foreach (var line in TextLines(c))
                    {
                        var m = Regex.Match(line, @"^Whenever an? (?:(\d+)/(\d+) )?(.+?) enters, you may return this card from your graveyard\b", RegexOptions.IgnoreCase);
                        if (!m.Success) continue;
                        if (m.Groups[1].Success && (entered.PowerNow != int.Parse(m.Groups[1].Value) || entered.ToughnessNow != int.Parse(m.Groups[2].Value))) continue;
                        if (Statics.ReadWho(m.Groups[3].Value) is not { } w || !Statics.Fits(w, entered, entered.Seat, c, s.Index, seats)) continue;
                        list.Add(new Reminder(c, now, line + $" ({entered.ShownName})", About: entered.Id));
                    }
            return list;
        }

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
                    string l = Regex.Replace(Abilities.Tilde(line, c.Card.Name), @"^[\w' ]+ — (?=Whenever)", "");     // "Hellbent — Whenever …"
                    bool any = Regex.IsMatch(l, @"^Whenever (?:a|another) (?:nontoken )?creature(?: you control)? deals combat damage to (?:a player|one of your opponents|an opponent)\b", RegexOptions.IgnoreCase);
                    bool self = c.Id == attacker.Id && Regex.IsMatch(l, @"^Whenever (?:~|this creature) deals (?:combat )?damage(?: to (?:a player|an opponent))?,", RegexOptions.IgnoreCase);
                    if (self && Regex.Match(l, @", if you have no cards in hand,", RegexOptions.IgnoreCase).Success && controller.Hand.Count > 0) continue;
                    if (any || self) list.Add(new Reminder(c, now, line + (any ? $" ({attacker.ShownName})" : "")));
                }
            // "Whenever equipped creature deals combat damage to a player, …" (the Equipment or Aura on the attacker).
            foreach (var s in new[] { controller })
                foreach (var o in s.Battlefield.Where(o => o.AttachedTo == attacker.Id && !o.FaceDown && !o.LostAbilities))
                    foreach (var line in TextLines(o))
                        if (Regex.IsMatch(line, @"^Whenever (?:equipped|enchanted) creature deals (?:combat )?damage(?: to (?:a player|an opponent))?,", RegexOptions.IgnoreCase))
                            list.Add(new Reminder(o, now, line + $" ({attacker.ShownName})"));
            return list;
        }

        /// <summary>
        /// Combat damage to players is done for this step: each player's "Whenever one or more creatures you control deal combat damage
        /// to a player" (with "with flying", "non-Human", "with power 7 or greater" read), once however many hit.
        /// </summary>
        public static List<Reminder> CombatHitBatch(Seat controller, IReadOnlyList<GameCard> hitters, IReadOnlyList<Seat> seats, Phase now)
        {
            var list = new List<Reminder>();
            if (hitters.Count == 0) return list;
            foreach (var c in controller.Battlefield.Where(o => !o.FaceDown && o.MergedInto == 0 && !o.LostAbilities))
                foreach (var line in TextLines(c))
                {
                    var m = Regex.Match(line, @"^Whenever one or more (.+?) deal combat damage to (?:a player|an opponent|one or more players)\b", RegexOptions.IgnoreCase);
                    if (!m.Success || Statics.ReadWho(m.Groups[1].Value) is not { } who) continue;
                    var fit = hitters.Where(h => Statics.Fits(who, h, h.Seat, c, controller.Index, seats)).ToList();
                    if (fit.Count > 0) list.Add(new Reminder(c, now, line + $" ({string.Join(", ", fit.Select(h => h.ShownName))})"));
                }
            return list;
        }

        /// <summary>
        /// A creature was dealt damage (<paramref name="from"/> the source, or null): its own "Whenever ~ is dealt damage", an Aura's
        /// "Whenever enchanted creature is dealt damage", the table's "Whenever a creature is dealt damage"; and the source's "Whenever ~
        /// deals combat damage to a creature", an Equipment's "Whenever equipped creature deals combat damage", "enchanted creature deals damage".
        /// </summary>
        public static List<Reminder> Damaged(IReadOnlyList<Seat> seats, GameCard to, GameCard? from, int amount, bool combat, Phase now)
        {
            var list = new List<Reminder>();
            string tag = $" ({to.ShownName}, {amount})";
            foreach (var line in TextLines(to))
                if (Regex.IsMatch(Abilities.Tilde(line, to.Card.Name), @"^Whenever (?:~|this creature) is dealt damage\b", RegexOptions.IgnoreCase)) list.Add(new Reminder(to, now, line + $" ({amount})", X: amount, Who: to.Seat));
            foreach (var s in seats)
                foreach (var o in s.Battlefield.Where(o => !o.FaceDown && o.MergedInto == 0 && !o.LostAbilities))
                    foreach (var line in TextLines(o))
                    {
                        if (o.AttachedTo == to.Id && Regex.IsMatch(line, @"^Whenever enchanted creature is dealt damage\b", RegexOptions.IgnoreCase)) list.Add(new Reminder(o, now, line + tag, X: amount, Who: to.Seat));
                        else if (Regex.IsMatch(line, @"^Whenever a creature is dealt damage\b", RegexOptions.IgnoreCase)) list.Add(new Reminder(o, now, line + tag, X: amount, Who: to.Seat));
                        if (from == null) continue;
                        if (o.Id == from.Id && combat && Regex.IsMatch(Abilities.Tilde(line, o.Card.Name), @"^Whenever (?:~|this creature) deals combat damage to a creature\b", RegexOptions.IgnoreCase))
                            list.Add(new Reminder(o, now, line + tag));
                        if (o.AttachedTo == from.Id && (combat && Regex.IsMatch(line, @"^Whenever equipped creature deals combat damage,", RegexOptions.IgnoreCase) ||
                                                        Regex.IsMatch(line, @"^Whenever enchanted creature deals damage\b", RegexOptions.IgnoreCase)))
                            list.Add(new Reminder(o, now, line + $" ({from.ShownName}, {amount})", X: amount));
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
            // On the battlefield; and a commander's eminence works from the command zone too (Edgar Markov).
            var sources = seat.Battlefield.Where(o => !o.FaceDown && o.MergedInto == 0 && o.Id != spell.Id)
                              .Select(o => (Card: o, Command: false))
                              .Concat(seat.Command.Where(o => o.Id != spell.Id).Select(o => (Card: o, Command: true)));
            foreach (var (c, inCommand) in sources)
                foreach (var line in TextLines(c))
                {
                    if (inCommand && !line.StartsWith("Eminence", StringComparison.OrdinalIgnoreCase)) continue;
                    var m = Regex.Match(Abilities.Tilde(line, c.Card.Name), @"^(?:Magecraft — |Eminence — )?Whenever you cast (?:or copy )?(?:an? |another |your first )?(.*?)\s*spells?\b", RegexOptions.IgnoreCase);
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
                        "historic" => Has("Artifact") || Has("Legendary") || Has("Saga"),
                        "legendary" => Has("Legendary"),
                        "multicolored" => System.Text.RegularExpressions.Regex.Matches(spell.Card.ManaCost ?? "", "[WUBRG]").Select(x => x.Value).Distinct().Count() > 1,
                        _ => Abilities.Fits(spell, Abilities.FilterFor(what)),
                    };
                    if (fits) list.Add(new Reminder(c, now, line, (int)Math.Round(spell.Card.ManaValue)));
                }
            // Extort: each permanent of theirs with it ("you may pay {W/B}. If you do, each opponent loses 1 life and you gain that much life").
            foreach (var c in seat.Battlefield.Where(o => !o.FaceDown && o.MergedInto == 0 && !o.LostAbilities && o.Id != spell.Id))
                if (TextLines(c).Any(l => Regex.IsMatch(l, @"^Extort\b", RegexOptions.IgnoreCase)))
                    list.Add(new Reminder(c, now, "Extort — you may pay {W/B}. If you do, each opponent loses 1 life and you gain that much life."));
            return list;
        }

        /// <summary>
        /// A player just drew <paramref name="count"/> cards: the table's "Whenever an opponent draws a card" (each opponent's permanents),
        /// "Whenever a player draws a card" and "Whenever you draw a card" lines, one reminder per card (at most ten).
        /// </summary>
        public static List<Reminder> Draws(IReadOnlyList<Seat> seats, Seat drawer, int count, Phase now)
        {
            var list = new List<Reminder>();
            foreach (var s in seats)
                foreach (var c in s.Battlefield.Where(o => !o.FaceDown && o.MergedInto == 0 && !o.LostAbilities))
                    foreach (var line in TextLines(c))
                    {
                        var m = Regex.Match(line, @"^Whenever (an opponent|a player|you) draws? a card\b(?! except)", RegexOptions.IgnoreCase);
                        if (!m.Success) continue;
                        string who = m.Groups[1].Value.ToLowerInvariant();
                        if (who == "an opponent" && s.Index == drawer.Index) continue;
                        if (who == "you" && s.Index != drawer.Index) continue;
                        for (int i = 0; i < Math.Min(count, 10); i++) list.Add(new Reminder(c, now, line + (who == "you" ? "" : $" ({drawer.Name})"), Who: drawer.Index));
                    }
            return list;
        }

        /// <summary>
        /// A spell was just cast: the other players' "Whenever an opponent casts a(n) … spell" and everyone's "Whenever a player casts …" lines
        /// (the caster's own "Whenever you cast" lines are <see cref="Casts"/>).
        /// </summary>
        public static List<Reminder> OthersCast(IReadOnlyList<Seat> seats, Seat caster, GameCard spell, Phase now)
        {
            var list = new List<Reminder>();
            foreach (var s in seats)
                foreach (var c in s.Battlefield.Where(o => !o.FaceDown && o.MergedInto == 0 && !o.LostAbilities && o.Id != spell.Id))
                    foreach (var line in TextLines(c))
                    {
                        var m = Regex.Match(line, @"^Whenever (an opponent|a player) casts (?:an? )?(.*?)\s*spells?\b", RegexOptions.IgnoreCase);
                        if (!m.Success) continue;
                        if (m.Groups[1].Value.Equals("an opponent", StringComparison.OrdinalIgnoreCase) && s.Index == caster.Index) continue;
                        string what = m.Groups[2].Value.Trim();
                        if (Regex.IsMatch(what, @"^their (?:first|second)\b", RegexOptions.IgnoreCase)) continue;
                        if (what.Length > 0 && !Regex.IsMatch(what, @"^(?:a|an)$", RegexOptions.IgnoreCase) && !Abilities.Fits(spell, Abilities.FilterFor(what))) continue;
                        list.Add(new Reminder(c, now, line + $" ({caster.Name}: {spell.ShownName})", (int)Math.Round(spell.Card.ManaValue), caster.Index));
                    }
            return list;
        }

        /// <summary>Its own "When ~ leaves the battlefield, …" lines ("you lose 20 life"), but not the "return the exiled card" ones (the table does those).</summary>
        public static List<Reminder> Leaves(GameCard c, Phase now) =>
            TextLines(c).Where(l => Regex.IsMatch(Abilities.Tilde(l, c.Card.Name), @"^When(?:ever)? ~ leaves the battlefield\b", RegexOptions.IgnoreCase) &&
                                    !Regex.IsMatch(l, @"\breturn the exiled cards?\b", RegexOptions.IgnoreCase))
                        .Select(l => new Reminder(c, now, l)).ToList();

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
            // In the graveyard: "Landfall — Whenever a land you control enters, you may return this card from your graveyard to the battlefield".
            foreach (var c in seat.Graveyard)
                foreach (var line in TextLines(c))
                    if (Regex.IsMatch(Abilities.Tilde(line, c.Card.Name), @"^(?:Landfall — )?Whenever a land (?:you control )?enters, you may return ~ from your graveyard\b", RegexOptions.IgnoreCase))
                        list.Add(new Reminder(c, now, line));
            return list;
        }

        /// <summary>
        /// A reminder the table can carry out ("…, you may create Boo, a legendary 1/1 red Hamster creature token"): its
        /// effect as an ability with no cost, for a Do it button; null when the table can't read it.
        /// </summary>
        public static Ability? Doable(Reminder r)
        {
            var m = Regex.Match(Abilities.Tilde(r.Text, r.Card.Card.Name), @"^(?:[\w' ]+ — )?(?:When|Whenever|At)\b[^,]*?, (.+?)\.?$", RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            string effect = Regex.Replace(Regex.Replace(m.Groups[1].Value, @"\s+\([^)]*\)$", ""), @"^you may ", "", RegexOptions.IgnoreCase);
            // "… deals that much damage to that creature's controller", "you gain that much life" (a creature was dealt damage): the amount
            // and the player it's about.
            if (r.X >= 0 && Regex.IsMatch(effect, @"\bthat much (?:damage|life)\b", RegexOptions.IgnoreCase))
            {
                effect = Regex.Replace(effect, @"\bthat much (damage|life)\b", $"{r.X} $1", RegexOptions.IgnoreCase).TrimEnd('.');
                if (Regex.IsMatch(effect, @"\bthat creature's controller\b", RegexOptions.IgnoreCase))
                {
                    if (r.Who < 0) return null;
                    effect = Regex.Replace(effect, @"\bthat creature's controller\b", r.Who == r.Card.Seat ? "you" : "target opponent", RegexOptions.IgnoreCase);
                }
            }
            // "… draw a card. This ability triggers only once each turn": the table keeps it to once (Game.Remind).
            effect = Regex.Replace(effect, @"\.?\s*This ability triggers only once each turn\.?$", "", RegexOptions.IgnoreCase);
            // "return ~ from your graveyard to the battlefield, then attach it to that creature" (an Equipment coming back).
            int attachTo = -1;
            var att = Regex.Match(effect, @", then attach it to that creature\.?$", RegexOptions.IgnoreCase);
            if (att.Success && r.About >= 0) { attachTo = r.About; effect = effect[..att.Index]; }
            else if (att.Success) return null;
            // "… deals 1 damage to that player", "that player loses 1 life" (an opponent drew or cast): the player it's about is the target.
            if (r.Who >= 0)
            {
                effect = Regex.Replace(effect, @"\bthat player\b", "target opponent", RegexOptions.IgnoreCase);
                effect = Regex.Replace(effect, @"^they (lose|loses) ", "target opponent loses ", RegexOptions.IgnoreCase);
            }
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
            // "if an opponent lost 2 or more life this turn, …": only raised when it holds (StepIfHolds).
            effect = Regex.Replace(effect, @"^if an opponent lost \w+ or more life this turn, ", "", RegexOptions.IgnoreCase);
            // "if this enchantment has three or more quest counters on it, …": checked here on the card.
            var has = Regex.Match(effect, @"^if (?:~|this \w+) has (\w+) or more (\w+) counters on it, ", RegexOptions.IgnoreCase);
            if (has.Success)
            {
                if (Abilities.Number(has.Groups[1].Value) is not int need || r.Card.Counters.GetValueOrDefault(CardRules.Kind(has.Groups[2].Value)) < need) return null;
                effect = effect[has.Length..];
            }
            effect = Regex.Replace(effect, @"^you may ", "", RegexOptions.IgnoreCase);
            // "have that player lose 2 life. If you do, you gain 2 life" (the player it's about).
            if (r.Who >= 0)
                effect = Regex.Replace(effect, @"^have (?:that player|target opponent) lose (\w+) life\. If you do, you gain (\w+) life\.?$",
                                       r.Who == r.Card.Seat ? "you lose $1 life. You gain $2 life" : "target opponent loses $1 life. You gain $2 life", RegexOptions.IgnoreCase);
            // Eminence: "if Edgar is in the command zone or on the battlefield, …": raised only from there.
            effect = Regex.Replace(effect, @"^if (?:~|\w+) is in the command zone or on the battlefield, ", "", RegexOptions.IgnoreCase);
            if (Regex.IsMatch(effect, @"^(if|unless)\b", RegexOptions.IgnoreCase)) return null;      // an intervening "if": yours to judge
            // "you may gain 3 life" (the "you may" taken off): "You gain 3 life".
            effect = Regex.Replace(effect, @"^(gain|lose) (\w+) life$", "you $1 $2 life", RegexOptions.IgnoreCase);
            effect = char.ToUpperInvariant(effect[0]) + effect[1..];
            var read = Abilities.ReadSpell(effect, "~").FirstOrDefault();
            if (read == null || !read.Understood) return null;
            var a = new Ability { Kind = AbilityKind.Activated, Text = r.Text, CostText = "", EffectText = effect, Triggered = true };
            if (attachTo >= 0)
            {
                if (read.Effects.Count != 1 || read.Effects[0].Kind != EffectKind.ReturnSelf || !read.Effects[0].What.StartsWith("Battlefield")) return null;
                a.Effects.Add(read.Effects[0] with { What = read.Effects[0].What + "@" + attachTo });
                return a;
            }
            a.Effects.AddRange(read.Effects);
            a.Choices.AddRange(read.Choices);
            return a;
        }

        // ── Combat: "whenever … attacks / blocks / dies" ─────────────────
        /// <summary>The card's own lines: a trigger ("When…", "Whenever…") or a keyword line ("Annihilator 2", "Flying, exalted").</summary>
        private static readonly string[] Roman = { "", "I", "II", "III", "IV", "V", "VI", "VII" };

        /// <summary>A Saga's chapters: (the chapter numbers, the line). "I, II — Draw a card." is chapters 1 and 2.</summary>
        public static List<(int[] Chapters, string Line)> Chapters(GameCard saga)
        {
            var list = new List<(int[], string)>();
            foreach (var line in TextLines(saga))
            {
                var m = Regex.Match(line, @"^((?:[IVX]+)(?:,\s*[IVX]+)*) — ");
                if (!m.Success) continue;
                var nums = m.Groups[1].Value.Split(',').Select(r => Array.IndexOf(Roman, r.Trim())).Where(n => n > 0).ToArray();
                if (nums.Length > 0) list.Add((nums, line));
            }
            return list;
        }

        /// <summary>A Saga's last chapter (0: not a Saga it can read).</summary>
        public static int FinalChapter(GameCard saga) => Chapters(saga).SelectMany(c => c.Chapters).DefaultIfEmpty(0).Max();

        /// <summary>
        /// Permanents that just became tapped: their own "Whenever ~ becomes tapped" (not a land's "it deals 1 damage to you": the mana
        /// reader counts that), the table's "Whenever a creature you control becomes tapped", and a quoted ability given to them
        /// ("Elves you control have "Whenever this creature becomes tapped during your turn, untap it …"").
        /// </summary>
        public static List<Reminder> BecomesTapped(IReadOnlyList<Seat> seats, IReadOnlyList<GameCard> tapped, int activeSeat, Phase now)
        {
            var list = new List<Reminder>();
            foreach (var t in tapped)
            {
                if (!t.LostAbilities)
                    foreach (var line in TextLines(t))
                    {
                        string l = Regex.Replace(Abilities.Tilde(line, t.Card.Name), @"^[\w' ]+ — (?=Whenever)", "");
                        if (!Regex.IsMatch(l, @"^Whenever (?:~|this (?:creature|land|artifact|permanent|enchantment)) becomes tapped\b", RegexOptions.IgnoreCase)) continue;
                        if (t.IsLandNow && Regex.IsMatch(l, @"becomes tapped, it deals \d+ damage to you\.?$", RegexOptions.IgnoreCase)) continue;
                        if (Regex.IsMatch(l, @"becomes tapped during your turn\b", RegexOptions.IgnoreCase) && activeSeat != t.Seat) continue;
                        list.Add(new Reminder(t, now, line));
                    }
                foreach (var s in seats)
                    foreach (var o in s.Battlefield.Where(o => !o.FaceDown && o.MergedInto == 0 && !o.LostAbilities))
                        foreach (var line in TextLines(o))
                        {
                            var given = Regex.Match(line, @"^(.+?) have [""“](Whenever this creature becomes tapped( during your turn)?,[^""”]+)[""”]", RegexOptions.IgnoreCase);
                            if (given.Success && Statics.ReadWho(given.Groups[1].Value) is { } gw && Statics.Fits(gw, t, t.Seat, o, s.Index, seats) &&
                                (!given.Groups[3].Success || activeSeat == t.Seat))
                            { list.Add(new Reminder(t, now, given.Groups[2].Value + $" ({o.ShownName})")); continue; }
                            var other = Regex.Match(line, @"^Whenever an? (.+?) becomes tapped\b", RegexOptions.IgnoreCase);
                            if (other.Success && o.Id != t.Id && Statics.ReadWho(other.Groups[1].Value) is { } w && Statics.Fits(w, t, t.Seat, o, s.Index, seats))
                                list.Add(new Reminder(o, now, line + $" ({t.ShownName})"));
                        }
            }
            return list;
        }

        /// <summary>A permanent became the target of <paramref name="bySeat"/>'s spell or ability: its "Whenever ~ becomes the target of a spell or ability (an opponent controls)".</summary>
        public static List<Reminder> Targeted(GameCard aimed, int bySeat, Phase now)
        {
            var list = new List<Reminder>();
            if (aimed.LostAbilities) return list;
            foreach (var line in TextLines(aimed))
            {
                var m = Regex.Match(Abilities.Tilde(line, aimed.Card.Name), @"^Whenever (?:~|this (?:creature|permanent)) becomes the target of a spell or ability( an opponent controls)?\b", RegexOptions.IgnoreCase);
                if (!m.Success || (m.Groups[1].Success && bySeat == aimed.Seat)) continue;
                list.Add(new Reminder(aimed, now, line, Who: bySeat));
            }
            // Ward: "Whenever this becomes the target of a spell or ability an opponent controls, counter it unless that player pays …".
            if (bySeat != aimed.Seat)
                foreach (var w in Keywords.PrintedRaw(aimed.ShownText).Concat(aimed.TempKeywords.Select(k => k.ToLowerInvariant())))
                {
                    var wm = Regex.Match(w, @"^ward\s*[—-]?\s*(.+)$", RegexOptions.IgnoreCase);
                    if (!wm.Success) continue;
                    // "Ward {2}", "Ward—Pay 3 life", "Ward—Sacrifice a creature", "Ward—Discard a card".
                    string cost = wm.Groups[1].Value.Trim().TrimEnd('.');
                    bool mana = cost.StartsWith("{");
                    string label = mana ? $"Ward {cost.ToUpperInvariant()}" : $"Ward—{char.ToUpperInvariant(cost[0])}{cost[1..]}";
                    var verb = Regex.Match(cost, @"^(pay|sacrifice|discard|exile|return|tap|collect|remove|put)\b\s*(.*)$", RegexOptions.IgnoreCase);
                    string does = mana ? $"pays {cost.ToUpperInvariant()}"
                                : verb.Success ? $"{verb.Groups[1].Value.ToLowerInvariant()}{(verb.Groups[1].Value.EndsWith("h", StringComparison.OrdinalIgnoreCase) ? "es" : "s")} {verb.Groups[2].Value}".TrimEnd()
                                : cost;
                    list.Add(new Reminder(aimed, now, $"{label}: counter that spell or ability unless its controller {does}.", Who: bySeat));
                }
            return list;
        }

        /// <summary>
        /// A card is going to a graveyard (<paramref name="from"/> where it was): "Whenever an opponent discards a card" (from a hand),
        /// "Whenever a card is put into an opponent's graveyard from anywhere" (with "if ~ has three or more quest counters on it"),
        /// "Whenever an artifact is put into a graveyard from the battlefield", and its own "When ~ is put into a graveyard from the
        /// battlefield / from anywhere". A creature's "dies" is <see cref="Deaths"/>.
        /// </summary>
        public static List<Reminder> ToGraveyard(IReadOnlyList<Seat> seats, GameCard card, Zone from, int ownerSeat, Phase now, bool discardOnly = false)
        {
            var list = new List<Reminder>();
            foreach (var line in discardOnly ? Enumerable.Empty<string>() : TextLines(card))
            {
                var m = Regex.Match(Abilities.Tilde(line, card.Card.Name), @"^When (?:~|this \w+) is put into a graveyard from (the battlefield|anywhere)\b", RegexOptions.IgnoreCase);
                if (m.Success && (m.Groups[1].Value.Equals("anywhere", StringComparison.OrdinalIgnoreCase) || from == Zone.Battlefield)) list.Add(new Reminder(card, now, line));
            }
            foreach (var s in seats)
                foreach (var o in s.Battlefield.Where(o => o.Id != card.Id && !o.FaceDown && o.MergedInto == 0 && !o.LostAbilities))
                    foreach (var line in TextLines(o))
                    {
                        string tag = $" ({card.ShownName})";
                        var d = Regex.Match(line, @"^Whenever (an opponent|a player|you) discards? a card\b", RegexOptions.IgnoreCase);
                        if (d.Success && from == Zone.Hand)
                        {
                            string who = d.Groups[1].Value.ToLowerInvariant();
                            if ((who == "an opponent" && s.Index != ownerSeat) || who == "a player" || (who == "you" && s.Index == ownerSeat))
                                list.Add(new Reminder(o, now, line + tag, Who: ownerSeat));
                            continue;
                        }
                        if (discardOnly) continue;
                        var g = Regex.Match(line, @"^Whenever a card is put into (an opponent's|a|your) graveyard from anywhere\b", RegexOptions.IgnoreCase);
                        if (g.Success)
                        {
                            string whose = g.Groups[1].Value.ToLowerInvariant();
                            if (whose == "an opponent's" && s.Index == ownerSeat || whose == "your" && s.Index != ownerSeat) continue;
                            var need = Regex.Match(line, @"if (?:~|this \w+|" + Regex.Escape(o.Card.Name) + @") has (\w+) or more (\w+) counters on it", RegexOptions.IgnoreCase);
                            if (need.Success && Abilities.Number(need.Groups[1].Value) is int k && o.Counters.GetValueOrDefault(CardRules.Kind(need.Groups[2].Value)) < k) continue;
                            list.Add(new Reminder(o, now, line + tag, Who: ownerSeat));
                            continue;
                        }
                        var b = Regex.Match(line, @"^Whenever an? (.+?) is put into (?:a|your|an opponent's) graveyard from the battlefield\b", RegexOptions.IgnoreCase);
                        if (b.Success && from == Zone.Battlefield && Statics.ReadWho(b.Groups[1].Value) is { } w && Statics.Fits(w, card, card.Seat, o, s.Index, seats))
                            list.Add(new Reminder(o, now, line + tag));
                    }
            return list;
        }

        private static IEnumerable<string> TextLines(GameCard c) =>
            string.IsNullOrWhiteSpace(c.ShownText) ? Enumerable.Empty<string>()
                : c.ShownText.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0);

        private static bool IsTrigger(string line) => line.StartsWith("When", StringComparison.OrdinalIgnoreCase);

        /// <summary>The line speaks of the card itself: its name, "this creature", or "~".</summary>
        private static bool AboutItself(string line, GameCard c)
        {
            string name = c.FaceName(c.BackUp ? 1 : 0);
            string front = name.Split(',')[0];                                   // "Krenko, Mob Boss" is "Krenko" in its text
            // A legend goes by its first name in its own text: "Edgar Markov" is "Edgar", "Kaalia of the Vast" is "Kaalia".
            string first = c.FaceType(c.BackUp ? 1 : 0).Contains("Legendary", StringComparison.OrdinalIgnoreCase) ? name.Split(' ', ',')[0] : "";
            return line.Contains("this creature", StringComparison.OrdinalIgnoreCase) || line.Contains("this vehicle", StringComparison.OrdinalIgnoreCase) ||
                   line.Contains('~') || (name.Length > 0 && line.Contains(name, StringComparison.OrdinalIgnoreCase)) ||
                   (front.Length > 2 && line.Contains(front, StringComparison.OrdinalIgnoreCase)) ||
                   (first.Length >= 3 && Regex.IsMatch(line, $@"\b{Regex.Escape(first)}\b(?! (?:creatures?|cards?|spells?|tokens?)\b)", RegexOptions.IgnoreCase));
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
        public static List<Reminder> Deaths(IEnumerable<Seat> seats, IReadOnlyList<GameCard> died, Phase? now = null)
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
                        if (IsTrigger(line) && AnyCreature(line))
                        {
                            // "Whenever a creature an opponent controls dies" / "… you control dies": only for the ones that fit.
                            var fits = died.Where(d => !Regex.IsMatch(line, @"\b(?:an opponent controls|your opponents control)\b[^.]*\bdies?\b", RegexOptions.IgnoreCase) || d.Seat != s.Index)
                                           .Where(d => !Regex.IsMatch(line, @"\byou control\b[^.]*\bdies?\b", RegexOptions.IgnoreCase) || d.Seat == s.Index).ToList();
                            if (fits.Count > 0) AddOnce(list, c, line + (fits.Count > 1 ? $" ({fits.Count} died)" : ""));
                        }
            return now is Phase p ? list.Select(r => r with { Phase = p }).ToList() : list;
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
