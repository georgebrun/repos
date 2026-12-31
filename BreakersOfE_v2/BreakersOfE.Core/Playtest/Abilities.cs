using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace BreakersOfE.Playtest
{
    /// <summary>What an ability's effect does, as far as the table can read it.</summary>
    public enum EffectKind
    {
        Draw, GainLife, LoseLife, OpponentsLoseLife, Counters, Pump, GainKeywords, Mill, Scry, Surveil, LookTop, Search,
        Token, Damage, Tap, Untap, ToHand, Sacrifice, Exile, Destroy, Transform, Proliferate, Shuffle, Discard, Mana, Attach,
        Regenerate, ExileTop, Coin, Die, AtNextEndStep, Energy, DiscardHand, Monstrosity, Adapt, SetCounter,
        /// <summary>Not printed: what's left of a card's effects, waiting for a choice before it (the table's own follow-up).</summary>
        Continue,
        /// <summary>"Target opponent skips their next two turns": no untap, upkeep or draw for them; the turn passes on.</summary>
        SkipTurns,
        /// <summary>"Target creature becomes blue until end of turn" (Cerulean Wisps): <see cref="Effect.What"/> is the color(s).</summary>
        BecomeColor,
        /// <summary>"Destroy all creatures", "Exile all artifacts and enchantments", "Return all … to their owners' hands": <see cref="Effect.What"/> is which.</summary>
        DestroyAll, ExileAll, BounceAll,
        /// <summary>"Untap all creatures you control" (<see cref="Effect.What"/>: which).</summary>
        UntapAll,
        /// <summary>"Bolster N": counters on your creature with the least toughness.</summary>
        Bolster,
        /// <summary>"Manifest the top card of your library": face down onto the battlefield.</summary>
        Manifest,
        /// <summary>"Target creature has base power and toughness 1/1 until end of turn".</summary>
        SetBase,
        /// <summary>"Shuffle ~ into its owner's library".</summary>
        ShuffleIn,
        /// <summary>"Exile all graveyards".</summary>
        ExileGraveyards,
        /// <summary>"Put target creature on top of its owner's library".</summary>
        ToLibraryTop,
        /// <summary>"Create a token that's a copy of target creature you control".</summary>
        CopyToken,
        /// <summary>"…then return it to the battlefield (transformed)": the card exiled just before comes back.</summary>
        ReturnToBattlefield,
        /// <summary>"Draw a card at the beginning of the next turn's upkeep": logged when the upkeep comes.</summary>
        AtNextUpkeep,
        /// <summary>A card in a graveyard ("Return target creature card from your graveyard…"): the graveyard opens.</summary>
        FromGraveyard,
        /// <summary>"Return ~ from your graveyard to your hand / the battlefield".</summary>
        ReturnSelf,
        /// <summary>Information, nothing to do ("It's still a land", "You may play that card this turn").</summary>
        Note,
        /// <summary>For the other players (in a game on your own, nothing to do here).</summary>
        Opponents,
        /// <summary>
        /// Two creatures: <see cref="Effect.What"/> "fight" (each deals damage equal to its power to the other)
        /// or "bite" (the first, yours, deals damage equal to its power to the second). Two targets.
        /// </summary>
        Fight,
        /// <summary>
        /// "Counter target spell": a spell on the stack, picked as it resolves. <see cref="Effect.What"/>: "unless:{3}"
        /// (its controller may pay), and "|exile", "|top", "|hand" for where it goes instead of the graveyard.
        /// </summary>
        Counter,
        /// <summary>"If that creature would die this turn, exile it instead" (Lava Coil): it's exiled if it dies this turn.</summary>
        ExileIfDies,
        /// <summary>"Target creature attacks this turn if able": noted at attacks.</summary>
        MustAttack,
        /// <summary>"Target creature blocks this turn if able" (<see cref="Effect.What"/> "lure": "all creatures able to block it do so"): noted at blocks.</summary>
        MustBlock,
        /// <summary>"Look at target player's hand": their hand opens (you, or the player across the table).</summary>
        LookHand,
        /// <summary>
        /// "Reveal (exile) cards from the top of your library until you reveal a creature card": <see cref="Effect.What"/>
        /// is the kind of card, then "|exile" when they're exiled, then where the card goes ("|hand", "|battlefield") and
        /// "|bottom" when the rest go to the bottom in a random order ("|allbottom": all of them do).
        /// </summary>
        RevealUntil,
        /// <summary>"Exile ~ with three time counters on it" (<see cref="Effect.What"/>: the kind of counter).</summary>
        ExileWithCounters,
        /// <summary>
        /// "Reveal the top card of your library. If it's a land card, put it onto the battlefield. Otherwise, put it into your hand"
        /// (Nissa): <see cref="Effect.What"/> is the kind of card, where it goes, and where it goes otherwise ("land|battlefield|hand").
        /// </summary>
        TopCardIf,
        /// <summary>"Reveal the top four cards. Put all land cards revealed this way into your hand and the rest into your graveyard" (Mulch): <see cref="Effect.What"/> "land|hand|graveyard".</summary>
        TopSplit,
        /// <summary>
        /// "Sacrifice a creature" as part of what a spell or ability does: you pick it as you cast or activate it
        /// (the same menu as a sacrifice cost), so it's done by the time the effects run. Nothing more to do then.
        /// </summary>
        Chosen,
        /// <summary>"Exile ~, then return it to the battlefield transformed under its owner's control" (Nissa, Vastwood Seer).</summary>
        TransformReturn,
        /// <summary>"You get an emblem with "…"": <see cref="Effect.What"/> is the emblem's text.</summary>
        Emblem,
        /// <summary>"Exchange your hand and library" (Mordenkainen −10).</summary>
        ExchangeHandLibrary,
        /// <summary>"You may play land cards and cast spells from among cards exiled this way without paying their mana costs" (Gix): offered in a window.</summary>
        CastFromAmong,
        /// <summary>"Destroy each nonland permanent with mana value equal to the number of charge counters on ~" (Ratchet Bomb): <see cref="Effect.What"/> "filter|kind".</summary>
        DestroyByCounters,
        /// <summary>"Reveal cards … until you reveal X land cards. Put those land cards onto the battlefield tapped and the rest on the bottom … in a random order" (Open the Way).</summary>
        RevealLands,
        /// <summary>"They become 6/6 Elemental creatures. They're still lands" (Nissa): <see cref="Effect.What"/> "multi:6|6/6|Elemental|forever".</summary>
        Animate,
        /// <summary>"~ explores": the top card is revealed; a land goes to the hand, anything else puts a +1/+1 counter on ~ (the card stays on top or goes to the graveyard: yours).</summary>
        Explore,
        /// <summary>"Turn ~ face down".</summary>
        FaceDown,
        /// <summary>"Put your commander into your hand from the command zone".</summary>
        CommanderToHand,
        /// <summary>"…then draw that many cards (plus N)": as many as were just discarded (<see cref="Effect.N"/>: the plus).</summary>
        DrawThatMany,
        /// <summary>"Discard a card at random".</summary>
        DiscardRandom,
        /// <summary>"Discover N": exile from the top until a nonland card with mana value N or less; it goes to your hand (cast it free if you like), the rest to the bottom.</summary>
        Discover,
        /// <summary>"Amass Orcs N": N +1/+1 counters on your Army (made first, a 0/0 black token, when you have none). <see cref="Effect.What"/>: Orc, Zombie.</summary>
        Amass,
        /// <summary>"Incubate N": an Incubator artifact token with N +1/+1 counters.</summary>
        Incubate,
        /// <summary>"Earthbend N": target land you control becomes a 0/0 creature with haste (still a land) with N +1/+1 counters.</summary>
        Earthbend,
        /// <summary>"Exile target player's graveyard".</summary>
        ExileGraveyard,
        /// <summary>
        /// "Each opponent sacrifices a creature (with the greatest power among creatures they control)":
        /// <see cref="Effect.What"/> is the filter, then "|greatest", "|all" (each player). They choose when there's a choice.
        /// </summary>
        OpponentSacrifices,
        /// <summary>"… faces a villainous choice — A, or B" (<see cref="Effect.What"/>: "A||B"): the player facing it picks one.</summary>
        Villainous,
        /// <summary>"Shuffle your graveyard into your library".</summary>
        ShuffleGraveyard,
        /// <summary>"Double the number of +1/+1 counters on target creature" (<see cref="Effect.What"/>: the kind).</summary>
        DoubleCounters,
        /// <summary>"Put two cards from your hand on top of your library in any order" (Brainstorm): your hand opens to pick them.</summary>
        PutBack,
        /// <summary>"Tap all creatures your opponents control" (<see cref="Effect.What"/>: which, as for <see cref="UntapAll"/>).</summary>
        TapAll,
        /// <summary>"Return all enchantment cards from your graveyard to the battlefield" (<see cref="Effect.What"/>: which).</summary>
        ReturnAllFromGraveyard,
        /// <summary>Not read: the table logs what the card says and you finish it.</summary>
        Reminder,
    }

    /// <summary>What an effect is done to.</summary>
    public enum EffectOn
    {
        None,
        /// <summary>The card itself ("~", "this creature").</summary>
        Self,
        /// <summary>A permanent you pick ("target creature").</summary>
        Target,
        /// <summary>A creature you pick, or a player ("any target").</summary>
        AnyTarget,
        /// <summary>Each creature you control.</summary>
        EachYours,
        /// <summary>The creature this is attached to ("enchanted creature", "equipped creature").</summary>
        Enchanted,
        /// <summary>Each creature and each player.</summary>
        Everything,
        /// <summary>Each creature (<see cref="Effect.What"/>: "", "flying" or "-flying"), and "all creatures".</summary>
        EachCreature,
        You,
        Opponents,
        /// <summary>A player you pick: you or an opponent ("target player").</summary>
        Player,
    }

    /// <summary>A token an ability makes: "two 1/1 white Soldier creature tokens with lifelink".</summary>
    public sealed record TokenSpec(string Power, string Toughness, string Colors, string Types, bool Tapped, string With)
    {
        public string Describe =>
            (Power.Length > 0 ? $"{Power}/{Toughness} " : "") + (Colors.Length > 0 ? Colors + " " : "") + Types +
            (With.Length > 0 ? " with " + With : "");
    }

    /// <summary>One effect of an ability. <see cref="N"/> = -1: X.</summary>
    public sealed record Effect(EffectKind Kind, EffectOn On = EffectOn.None, int N = 0, string What = "", int P = 0, int T = 0,
                                TokenSpec? Token = null, string Text = "", string Cond = "", string Per = "", bool Other = false, bool Second = false)
    {
        public int Amount(int x) => N < 0 ? x : N;
    }

    /// <summary>A cost that's a choice of cards: what to sacrifice, tap, exile from the graveyard, discard or return.</summary>
    public enum ChoiceKind { Sacrifice, Tap, ExileFromGraveyard, Discard, ReturnToHand, ExileFromBattlefield, RemoveCounter, PutCounter, Choose }

    /// <summary>"Sacrifice another creature": Count 1, Filter "creature", Other. "Discard a card at random": Random.</summary>
    public sealed record CostChoice(ChoiceKind Kind, int Count, string Filter, bool Other = false, bool Random = false, string Text = "", string Counter = "", int Amount = 1,
                                    bool PerX = false);   // "Discard X cards": as many as X

    public enum AbilityKind
    {
        /// <summary>"{2}, {T}: …" on a permanent (or in the hand or graveyard).</summary>
        Activated,
        /// <summary>A planeswalker's "+1: …".</summary>
        Loyalty,
        /// <summary>"Equip {2}": attach to a creature you pick.</summary>
        Equip,
        /// <summary>"Cycling {2}" (and landcycling) from the hand.</summary>
        Cycling,
        /// <summary>An instant or sorcery, as it resolves (a modal one: one per mode).</summary>
        Spell,
    }

    /// <summary>
    /// An activated ability read from rules text: what it costs (mana, {T},
    /// sacrificing it, life, loyalty, counters, energy, cards you choose) and
    /// what it does. Every one is a "you may": pressing it pays what the
    /// table can pay and does what it can read; anything else is logged for you.
    /// </summary>
    public sealed class Ability
    {
        public AbilityKind Kind { get; init; }
        /// <summary>Where it's activated from: the battlefield, the hand (cycling, channel), or the graveyard.</summary>
        public Zone From { get; set; } = Zone.Battlefield;
        /// <summary>The ability as printed (the card's name as "~").</summary>
        public string Text { get; init; } = "";
        public string CostText { get; init; } = "";
        public string EffectText { get; init; } = "";
        /// <summary>The table's own: the rest of a card's effects after a choice was answered (no costs, no new resolve).</summary>
        public bool Continued { get; init; }
        /// <summary>A triggered ability the table carries out ("When ~ enters, …" with Do it): it goes on the stack too, with no cost.</summary>
        public bool Triggered { get; init; }
        /// <summary>The ability word or name in front ("Channel", "Exhaust", "Boast"), when there is one.</summary>
        public string Word { get; init; } = "";

        /// <summary>Mana to pay: "{2}{U}" ("" = none).</summary>
        public string ManaCost { get; set; } = "";
        public bool Tap { get; set; }
        public bool Untap { get; set; }
        public bool SacrificeSelf { get; set; }
        public bool DiscardSelf { get; set; }
        public bool ExileSelf { get; set; }
        public bool ReturnSelfToHand { get; set; }
        public int Life { get; set; }
        /// <summary>"Pay X life".</summary>
        public bool LifeX { get; set; }
        /// <summary>"Pay half your life, rounded up".</summary>
        public bool HalfLife { get; set; }
        public int Energy { get; set; }
        /// <summary>"Exert ~": it won't untap during your next untap step.</summary>
        public bool Exert { get; set; }
        /// <summary>"Put a -1/-1 counter on ~", "Put a page counter on ~" as a cost.</summary>
        public int PutCount { get; set; }
        public string PutKind { get; set; } = "";
        /// <summary>"Mill a card" / "Exile the top card of your library" as a cost.</summary>
        public int MillCost { get; set; }
        public int ExileTopCost { get; set; }
        /// <summary>"Tap enchanted creature" as a cost.</summary>
        public bool TapEnchanted { get; set; }
        /// <summary>A loyalty ability's change: +1, -3 (X: -1 with <see cref="LoyaltyX"/>).</summary>
        public int Loyalty { get; set; }
        public bool LoyaltyX { get; set; }
        public int RemoveCount { get; set; }
        public string RemoveKind { get; set; } = "";
        /// <summary>Cards you choose to pay with (sacrifice a creature, tap two Elves, exile a card from your graveyard …).</summary>
        public List<CostChoice> Choices { get; } = new();
        /// <summary>Costs the table can't pay for you: yours to do.</summary>
        public List<string> OtherCosts { get; } = new();
        /// <summary>"Activate only as a sorcery", "only once each turn", exhaust.</summary>
        public string Timing { get; set; } = "";

        public List<Effect> Effects { get; } = new();

        /// <summary>A mode of a spell that says "Choose two" (2), "Choose three" (3), "one or more" (99): the modes are picked together. 1 = choose one, or no modes.</summary>
        public int ChooseCount { get; set; } = 1;

        /// <summary>"Choose two" / "Choose three": exactly that many modes (not "one or both", "one or more").</summary>
        public bool ChooseExactly { get; set; }

        /// <summary>
        /// An optional blight ("As an additional cost to cast this spell, you may blight 1"): asked as it resolves; paid means
        /// "kicked" for "If ~'s additional cost was paid, …". With <see cref="BlightOrPay"/>: blight it, or pay that mana instead.
        /// </summary>
        public int OptionalBlight { get; set; }

        /// <summary>"Gift a card" (Dawn's Truce): asked as it's cast; promised means "kicked" for "If the gift was promised, …".</summary>
        public string Gift { get; set; } = "";
        public string BlightOrPay { get; set; } = "";

        /// <summary>"X can't be greater than …" (Soul Immolation: "the greatest toughness among creatures you control"); "" = no limit.</summary>
        public string XMax { get; set; } = "";

        /// <summary>Escalate's cost, paid for each mode beyond the first ("Tap an untapped creature you control", "{1}"); "" = none.</summary>
        public string Escalate { get; set; } = "";

        /// <summary>Asks for X (in the cost or the effect).</summary>
        /// (Not "where X is the number of coins that came up heads", Ral's −7: the coins say.)
        public bool HasX => ManaCost.Contains("{X}") || LoyaltyX || LifeX || RemoveCount < 0 ||
                            Effects.Any(e => (e.N < 0 && e.What != "heads" && !(e.Kind == EffectKind.SkipTurns && Effects.Any(f => f.Kind == EffectKind.Coin))) ||
                                             e.What == "multi:-1");

        /// <summary>Needs a permanent (or a player) picked.</summary>
        public bool NeedsTarget => Effects.Any(e => e.On is EffectOn.Target or EffectOn.AnyTarget);

        /// <summary>Needs a player picked: you or an opponent ("target player").</summary>
        public bool NeedsPlayer => Effects.Any(e => e.On == EffectOn.Player);

        /// <summary>Two creatures picked, one after the other (fight, "deals damage equal to its power to").</summary>
        /// <summary>
        /// Does this look like a target the card can't have? "Exile target creature with power 3 or greater" and a 2-power
        /// creature clicked: why not (null when it's fine, or when the table can't tell). Only what the table can check:
        /// power, toughness, mana value, tapped / untapped, attacking / blocking, flying, who controls it, and its types.
        /// </summary>
        public string? TargetMismatch(GameCard t, Effect e, int sourceSeat, IReadOnlyList<Seat> seats, int activeSeat, GameCard? source = null)
        {
            // Shroud, hexproof (and hexproof from), protection from: whatever it's aimed with.
            if (Keywords.UntargetableWhy(t, source, sourceSeat, seats, activeSeat) is { } cant) return cant;
            if (e.Kind == EffectKind.Fight) return null;                  // two targets in one sentence: not checked
            // "~ can't be the target of abilities your opponents control", "… of spells or abilities your opponents control".
            // Its own line, not reminder text ("You have hexproof. (You can't be the target of …)" is about the player).
            if (t.Seat != sourceSeat && !t.LostAbilities &&
                Statics.Sentences(t).Any(l => System.Text.RegularExpressions.Regex.IsMatch(Abilities.Tilde(l, t.FaceName(t.BackUp ? 1 : 0)),
                    (Kind == AbilityKind.Spell ? @"^(?:~|This (?:creature|permanent)) can't be the target of (?:spells|spells or abilities|abilities or spells) your opponents control"
                                               : @"^(?:~|This (?:creature|permanent)) can't be the target of (?:abilities|spells or abilities|abilities or spells) your opponents control"),
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                return $"{t.ShownName} can't be the target of {(Kind == AbilityKind.Spell ? "spells" : "abilities")} its opponents control";
            // Face down: a nameless colorless 2/2 creature with no types or text (its name stays hidden here too).
            if (t.FaceDown)
            {
                var fd = System.Text.RegularExpressions.Regex.Match(e.Text, @"\btarget ((?:[\w-]+ )*?)(creature|permanent|artifact|enchantment|land|planeswalker|battle)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (!fd.Success) return null;
                string adj = fd.Groups[1].Value.ToLowerInvariant();
                bool kindOk = fd.Groups[2].Value.ToLowerInvariant() is "creature" or "permanent" ||
                              System.Text.RegularExpressions.Regex.IsMatch(e.Text, @"\btarget [\w ,]*\bor (?:[\w-]+ )*?(creature|permanent)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (!kindOk) return $"A face-down card is a 2/2 creature, not {AOrAn(fd.Groups[2].Value.ToLowerInvariant())}";
                if (System.Text.RegularExpressions.Regex.IsMatch(adj, @"\b(white|blue|black|red|green|multicolored)\b")) return "A face-down card is colorless";
                return null;
            }
            var tm = System.Text.RegularExpressions.Regex.Match(e.Text, @"\btarget ((?:(?:non)?[\w-]+ )*?(?:creature|permanent|artifact|enchantment|land|planeswalker|battle)s?(?: or (?:planeswalker|battle|creature|artifact|enchantment))*)((?: (?:you control|you don't control|an opponent controls|with (?:power|toughness|mana value) \w+ or (?:greater|less)|with flying|without flying))*)(.?)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            // "target artifact, enchantment, or land" (a list): any one of them will do.
            var list = System.Text.RegularExpressions.Regex.Match(e.Text, @"\btarget ((?:(?:non)?[\w-]+, )+(?:and/)?or (?:non)?[\w-]+?)s?\b(?! card)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (list.Success)
            {
                var kindsOf = System.Text.RegularExpressions.Regex.Split(list.Groups[1].Value, @",\s*(?:and/or\s+|or\s+)?|\s+(?:and/)?or\s+").Select(w => w.Trim()).Where(w => w.Length > 0).ToList();
                return kindsOf.Any(k => Abilities.Fits(t, k)) ? null : $"{t.ShownName} isn't {AOrAn(string.Join(", ", kindsOf.Take(kindsOf.Count - 1)) + ", or " + kindsOf[^1])}";
            }
            if (!tm.Success || tm.Groups[3].Value == ",") return null;
            string kinds = tm.Groups[1].Value, rest = tm.Groups[2].Value;
            var why = new List<string>();
            // Adjectives first (not types): tapped, attacking, colors are left alone.
            if (System.Text.RegularExpressions.Regex.IsMatch(kinds, @"\btapped\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && !System.Text.RegularExpressions.Regex.IsMatch(kinds, @"\buntapped\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && !t.Tapped) why.Add("tapped");
            if (System.Text.RegularExpressions.Regex.IsMatch(kinds, @"\buntapped\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && t.Tapped) why.Add("untapped");
            if (System.Text.RegularExpressions.Regex.IsMatch(kinds, @"\battacking\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && !System.Text.RegularExpressions.Regex.IsMatch(kinds, @"\bblocking\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && !t.Attacking) why.Add("attacking");
            if (System.Text.RegularExpressions.Regex.IsMatch(kinds, @"\bblocking\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && !System.Text.RegularExpressions.Regex.IsMatch(kinds, @"\battacking\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && t.Blocking == 0) why.Add("blocking");
            // "target attacking or blocking creature" (Blood Frenzy): one or the other.
            if (System.Text.RegularExpressions.Regex.IsMatch(kinds, @"\battacking or blocking\b|\bblocking or attacking\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && !t.Attacking && t.Blocking == 0) why.Add("attacking or blocking");
            kinds = System.Text.RegularExpressions.Regex.Replace(kinds, @"\b(attacking|blocking) or (attacking|blocking)\b", "$1", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            string typeWords = System.Text.RegularExpressions.Regex.Replace(kinds, @"\b(un)?tapped\b|\battacking\b|\bblocking\b|\b(non)?(white|blue|black|red|green|colorless|multicolored|monocolored)\b|\bor\b(?= creature)|\banother\b|\bother\b", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            typeWords = System.Text.RegularExpressions.Regex.Replace(typeWords, @"\s+", " ").Trim();
            // "target artifact or enchantment" (Curious Farm Animals), "target creature or planeswalker": either one will do.
            if (typeWords.Length > 0)
            {
                var either = System.Text.RegularExpressions.Regex.Split(typeWords, @"\s+or\s+").Select(w => System.Text.RegularExpressions.Regex.Replace(w.Trim(), @"s\b", "")).Where(w => w.Length > 0).ToList();
                if (!either.Any(w => Abilities.Fits(t, w))) why.Add(typeWords);
            }
            // Colors ("target nonblack creature", Vendetta; "target red permanent"): from its mana cost (a token's from its colors).
            foreach (System.Text.RegularExpressions.Match cm in System.Text.RegularExpressions.Regex.Matches(kinds, @"\b(non)?(white|blue|black|red|green|colorless|multicolored|monocolored)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                string cost = BreakersOfE.Models.CardFaces.Sides(t.Card.ManaCost ?? "") is { Length: > 0 } sides ? sides[Math.Min(t.BackUp ? 1 : 0, sides.Length - 1)] : "";
                var letters = new HashSet<char>(System.Text.RegularExpressions.Regex.Matches(cost, @"\{([^}]+)\}").SelectMany(m => m.Groups[1].Value.ToUpperInvariant()).Where(ch => "WUBRG".Contains(ch)));
                if (letters.Count == 0 && t.IsToken) foreach (var ch in (t.Card.ColorIdentity ?? "").ToUpperInvariant().Where(ch => "WUBRG".Contains(ch))) letters.Add(ch);
                string word = cm.Groups[2].Value.ToLowerInvariant();
                bool has = word switch
                {
                    "colorless" => letters.Count == 0, "multicolored" => letters.Count >= 2, "monocolored" => letters.Count == 1,
                    _ => letters.Contains(word switch { "white" => 'W', "blue" => 'U', "black" => 'B', "red" => 'R', _ => 'G' }),
                };
                bool non = cm.Groups[1].Success;
                if (has == non) why.Add(non ? $"non{word}" : word);
            }
            int? Num2(string v) => Abilities.Number(v);
            var pm = System.Text.RegularExpressions.Regex.Match(rest, @"\bwith (power|toughness|mana value) (\w+) or (greater|less)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (pm.Success && Num2(pm.Groups[2].Value) is int lim && lim >= 0)
            {
                int? v = pm.Groups[1].Value.StartsWith("power", StringComparison.OrdinalIgnoreCase) ? t.PowerNow
                       : pm.Groups[1].Value.StartsWith("tough", StringComparison.OrdinalIgnoreCase) ? t.ToughnessNow : (int)t.Card.ManaValue;
                bool greater = pm.Groups[3].Value.Equals("greater", StringComparison.OrdinalIgnoreCase);
                if (v is int val && (greater ? val < lim : val > lim)) why.Add($"{pm.Groups[1].Value.ToLowerInvariant()} {lim} or {pm.Groups[3].Value.ToLowerInvariant()}");
            }
            bool flies = Keywords.For(t, seats[t.Seat], seats, activeSeat).Contains("Flying");
            if (System.Text.RegularExpressions.Regex.IsMatch(rest, @"\bwith flying\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && !flies) why.Add("with flying");
            if (System.Text.RegularExpressions.Regex.IsMatch(rest, @"\bwithout flying\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && flies) why.Add("without flying");
            if (System.Text.RegularExpressions.Regex.IsMatch(rest, @"\byou control\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && !System.Text.RegularExpressions.Regex.IsMatch(rest, @"\byou don't control\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && t.Seat != sourceSeat) why.Add("one you control");
            if (System.Text.RegularExpressions.Regex.IsMatch(rest, @"\b(you don't control|an opponent controls)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && t.Seat == sourceSeat) why.Add("one you don't control");
            return why.Count == 0 ? null : $"{t.ShownName} isn't {string.Join(", ", why.Select(w => w.StartsWith("one ") || w.StartsWith("with") ? w : (w.Contains(' ') && !w.StartsWith("power") && !w.StartsWith("tough") && !w.StartsWith("mana") || typeWords.Equals(w, StringComparison.OrdinalIgnoreCase) ? AOrAn(w) : w)))}";
        }

        /// <summary>"an artifact or enchantment", "a creature".</summary>
        private static string AOrAn(string w) => (w.Length > 0 && "aeiouAEIOU".Contains(w[0]) ? "an " : "a ") + w;

        /// <summary>Does it read anything about being kicked ("If ~ was kicked, …")? Then the table asks.</summary>
        public bool AsksKicked => Effects.Any(e => e.Cond is "kicked" or "unkicked");

        public bool NeedsTwoTargets => Effects.Any(e => e.Kind == EffectKind.Fight && e.On == EffectOn.Target && e.What != "self" || e.Second);

        /// <summary>
        /// Several targets: "divided as you choose among" (damage split between them),
        /// "to each of up to two targets", "Tap two target creatures". Null when one target will do.
        /// </summary>
        public Effect? Spread => Effects.FirstOrDefault(e => e.What.StartsWith("divided:") || e.What.StartsWith("each:") || e.What.StartsWith("multi:"));

        /// <summary>Everything in it is read: the table does it all.</summary>
        public bool Understood => OtherCosts.Count == 0 && Effects.Count > 0 && Effects.All(e => e.Kind != EffectKind.Reminder);

        /// <summary>Some of it is read.</summary>
        public bool PartlyUnderstood => Effects.Any(e => e.Kind != EffectKind.Reminder) || (Effects.Count > 0 && OtherCosts.Count == 0 && Choices.Count > 0);

        /// <summary>For a button: "{T}: Draw a card" (shortened).</summary>
        public string Label
        {
            get
            {
                string s = Kind switch
                {
                    AbilityKind.Equip => "Equip " + CostText,
                    AbilityKind.Cycling => Text,
                    AbilityKind.Spell => System.Text.RegularExpressions.Regex.Match(Text, @"^Choose \w+(?=:)") is { Success: true } ch ? ch.Value : EffectText,   // "Choose land" / "Choose nonland"
                    _ => (Word.Length > 0 ? Word + ": " : "") + CostText + ": " + EffectText,
                };
                s = s.Replace("~", "this");
                return s.Length > 44 ? s[..42].TrimEnd() + "…" : s;
            }
        }
    }

    /// <summary>Reads a card's activated abilities (see <see cref="Ability"/>), and a whole card pool's for the coverage report.</summary>
    public static class Abilities
    {
        /// <summary>Keep the rules-text patterns once they're built (see <see cref="Game"/>): set once, before the first is used.</summary>
        public static void KeepPatterns()
        {
            if (Regex.CacheSize < 4096) Regex.CacheSize = 4096;
        }

        static Abilities() => KeepPatterns();

        private const RegexOptions I = RegexOptions.IgnoreCase;

        private static readonly string[] Words =
        {
            "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten",
            "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen", "twenty",
        };

        /// <summary>"a" / "an" / "one" → 1, "three" → 3, "4" → 4, "X" → -1; null when it isn't a number.</summary>
        /// <summary>"Any number of" → "any"; "Two" → "2"; "Up to three" → "upto3".</summary>
        private static string PlayerCount(string words)
        {
            var w = words.Trim().ToLowerInvariant();
            if (w.StartsWith("any")) return "any";
            if (w.StartsWith("up to ")) return "upto" + (Number(w[6..]) ?? 2);
            return (Number(w) ?? 2).ToString();
        }

        public static int? Number(string s)
        {
            s = s.Trim().ToLowerInvariant();
            if (s is "a" or "an" or "another") return 1;
            if (s == "x") return -1;
            int i = Array.IndexOf(Words, s);
            if (i >= 0) return i;
            return int.TryParse(s, out int n) ? n : null;
        }

        private const string Num = @"(a|an|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|twenty|\d+|X)";

        /// <summary>The card's own name, its short name ("Omnath" for "Omnath, Locus of Mana") and "this creature" become "~".</summary>
        public static string Tilde(string text, string name)
        {
            string t = text;
            if (name.Length > 0)
            {
                t = t.Replace(name, "~");
                int comma = name.IndexOf(',');
                if (comma > 0) t = Regex.Replace(t, $@"\b{Regex.Escape(name[..comma])}\b", "~");
                // "Karlov of the Ghost Council" is "Karlov" in its own text, "Balthor the Defiled" is "Balthor".
                var shortName = Regex.Match(name, @"^([A-Z][\w'-]{3,}) (?:of|the) ");
                if (comma < 0 && shortName.Success) t = Regex.Replace(t, $@"\b{Regex.Escape(shortName.Groups[1].Value)}\b(?! (?:of|the) )", "~");
            }
            t = Regex.Replace(t, @"\bthis (creature|artifact|enchantment|land|permanent|Equipment|Vehicle|planeswalker|card|token|Aura|spell|Class|Saga)\b", "~", I);
            // "If ~'s additional cost was paid, …" (an optional blight, Burning Curiosity) reads like a kicker.
            t = Regex.Replace(t, @"\bIf the gift was promised\b", "If ~ was kicked", I);       // a gift reads like a kicker too
            return Regex.Replace(t, @"\bIf ~'s additional cost was paid\b", "If ~ was kicked", I);
        }

        /// <summary>The abilities of one face's rules text.</summary>
        public static List<Ability> Read(string rulesText, string name, bool isPlaneswalker = false)
        {
            var result = new List<Ability>();
            var lines = Tilde(rulesText, name).Replace("\r", "").Split('\n')
                                              .Select(raw => Regex.Replace(raw, @"\s*\([^)]*\)", "").Trim()).ToList();
            for (int li = 0; li < lines.Count; li++)
            {
                string line = lines[li];
                if (line.Length == 0 || line.StartsWith("\"") || line.StartsWith("“") || line.StartsWith("•")) continue;

                var equip = Regex.Match(line, @"^Equip(?: [^{—]*?)?\s*((?:\{[^}]+\})+)", I);
                if (equip.Success)
                {
                    var a = new Ability { Kind = AbilityKind.Equip, Text = line, CostText = equip.Groups[1].Value, EffectText = "Attach to target creature you control.", ManaCost = equip.Groups[1].Value, Timing = "Equip only as a sorcery." };
                    a.Effects.Add(new Effect(EffectKind.Attach, EffectOn.Target, Text: "Attach to target creature you control"));
                    result.Add(a);
                    continue;
                }
                var levelUp = Regex.Match(line, @"^Level up\s*((?:\{[^}]+\})+)", I);
                if (levelUp.Success)
                {
                    var a = new Ability { Text = line, CostText = levelUp.Groups[1].Value, EffectText = "Put a level counter on ~.", ManaCost = levelUp.Groups[1].Value, Timing = "Level up only as a sorcery." };
                    a.Effects.Add(new Effect(EffectKind.Counters, EffectOn.Self, 1, What: "Level", Text: "Put a level counter on ~"));
                    result.Add(a);
                    continue;
                }
                var cycling = Regex.Match(line, @"^((?:\w+ )?(\w*)cycling)\s*((?:\{[^}]+\})+)", I);
                if (cycling.Success)
                {
                    string kind = cycling.Groups[1].Value;
                    bool plain = kind.Equals("cycling", StringComparison.OrdinalIgnoreCase);
                    var a = new Ability { Kind = AbilityKind.Cycling, From = Zone.Hand, Text = line, CostText = cycling.Groups[3].Value, EffectText = "Discard ~: " + (plain ? "Draw a card." : $"Search your library for a card ({kind})."), ManaCost = cycling.Groups[3].Value };
                    a.Effects.Add(plain ? new Effect(EffectKind.Draw, EffectOn.You, 1, Text: "Draw a card") : new Effect(EffectKind.Search, EffectOn.You, Text: $"Search your library ({kind})"));
                    result.Add(a);
                    continue;
                }

                // An ability word or name in front: "Channel — {1}{G}, Discard ~: …", "Hunt for Heresy — {1}, {T}: …".
                string word = "";
                var named = Regex.Match(line, @"^([^:—]{2,40}?) — (.+)$");
                if (named.Success && ColonOf(named.Groups[2].Value) > 0) { word = named.Groups[1].Value.Trim(); line = named.Groups[2].Value; }

                int colon = ColonOf(line);
                if (colon <= 0) continue;
                string cost = line[..colon].Trim(), effect = line[(colon + 1)..].Trim();
                if (Regex.IsMatch(cost, @"^(When|Whenever|At|As|If|Chapter|Level)\b", I)) continue;

                // "Choose one —" and its modes on the lines below ("• Draw a card." …): one button per mode.
                var modes = new List<string>();
                var choose = Regex.Match(effect, @"Choose (one|two|three|one or more|one or both|any number)(?: that hasn't been chosen)?(?: —|\.)?$", I);
                if (choose.Success)
                    while (li + 1 < lines.Count && lines[li + 1].StartsWith("•")) modes.Add(lines[++li].TrimStart('•', ' '));

                var loyalty = Regex.Match(cost, @"^([+−\-–]?)(\d+|X)$");
                if (loyalty.Success && isPlaneswalker)
                {
                    foreach (var (text, eff) in Variants(line, effect, choose, modes))
                    {
                        var a = new Ability { Kind = AbilityKind.Loyalty, Text = text, CostText = cost.Replace('−', '-').Replace('–', '-'), EffectText = eff, Word = word };
                        bool minus = loyalty.Groups[1].Value is "−" or "-" or "–";
                        if (loyalty.Groups[2].Value.Equals("X", StringComparison.OrdinalIgnoreCase)) { a.LoyaltyX = true; a.Loyalty = minus ? -1 : 1; }
                        else a.Loyalty = int.Parse(loyalty.Groups[2].Value) * (minus ? -1 : 1);
                        ReadEffects(eff, a);
                        result.Add(a);
                    }
                    continue;
                }
                if (!LooksLikeCost(cost)) continue;
                foreach (var (text, eff) in Variants(line, effect, choose, modes))
                {
                    var ab = new Ability { Kind = AbilityKind.Activated, Text = text, CostText = cost, EffectText = eff, Word = word };
                    if (word.Equals("Exhaust", StringComparison.OrdinalIgnoreCase)) ab.Timing = "Exhaust: once per game.";
                    if (word.Equals("Boast", StringComparison.OrdinalIgnoreCase)) ab.Timing = "Boast: only if this creature attacked this turn, once each turn.";
                    ReadCosts(cost, ab);
                    ReadEffects(eff, ab);
                    if (Regex.IsMatch(eff, @"\bReturn ~ from your graveyard\b", I)) ab.From = Zone.Graveyard;
                    result.Add(ab);
                }
            }
            return result;
        }

        /// <summary>The ability once, or (modal "Choose one —") once per mode.</summary>
        private static IEnumerable<(string Text, string Effect)> Variants(string line, string effect, Match choose, List<string> modes)
        {
            bool one = choose.Success && choose.Groups[1].Value.Equals("one", StringComparison.OrdinalIgnoreCase);
            // "~ gets +1/-1 or -1/+1 until end of turn" (Endling): one button for each.
            var either = Regex.Match(effect, @"^((?:.*?\s)?)(~|target creature) gets ([+\-−]\w+/[+\-−]\w+) or ([+\-−]\w+/[+\-−]\w+) until end of turn(\.?)$", I);
            if (!choose.Success && either.Success)
            {
                foreach (var pt in new[] { either.Groups[3].Value, either.Groups[4].Value })
                {
                    string eff = $"{either.Groups[1].Value}{either.Groups[2].Value} gets {pt} until end of turn{either.Groups[5].Value}";
                    yield return (line.Replace(effect, eff), eff);
                }
                yield break;
            }
            if (!choose.Success || modes.Count == 0 || !one)
            {
                yield return (modes.Count > 0 ? line + " " + string.Join(" ", modes.Select(m => "• " + m)) : line, effect + (modes.Count > 0 && !one ? " " + string.Join(" ", modes) : ""));
                yield break;
            }
            string head = effect[..choose.Index].Trim();
            foreach (var m in modes)
                yield return (line.Replace(choose.Value, "").Trim() + " " + m, (head.Length > 0 ? head + " " : "") + m);
        }

        /// <summary>The colon between cost and effect (not one inside quotes).</summary>
        private static int ColonOf(string line)
        {
            bool quoted = false;
            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (ch is '"' or '“' or '”') quoted = !quoted;
                else if (ch == ':' && !quoted) return i;
            }
            return -1;
        }

        private static bool LooksLikeCost(string cost) =>
            cost.Contains('{') || Regex.IsMatch(cost, @"^(Sacrifice|Pay|Discard|Remove|Exile|Tap|Untap|Return|Put|Mill|Reveal|Collect|Waterbend)\b", I);

        private static void ReadCosts(string cost, Ability a)
        {
            // "Sacrifice an artifact, creature, or land" (Greater Gargadon): one cost, not three.
            cost = Regex.Replace(cost, @"\b(\w+), (\w+), (?:or|and) (\w+)\b", "$1 or $2 or $3");
            foreach (var part0 in Regex.Split(cost, @",\s*"))
            {
                string part = part0.Trim();
                if (part.Length == 0) continue;
                if (Regex.IsMatch(part, @"^(\{[^}]+\})+$"))
                {
                    foreach (Match m in Regex.Matches(part, @"\{[^}]+\}"))
                    {
                        if (m.Value == "{T}") a.Tap = true;
                        else if (m.Value == "{Q}") a.Untap = true;
                        else if (m.Value == "{E}") a.Energy++;
                        else a.ManaCost += m.Value;
                    }
                    continue;
                }
                Match g;
                if (Regex.IsMatch(part, @"^Sacrifice ~$", I)) a.SacrificeSelf = true;
                else if (Regex.IsMatch(part, @"^Discard ~$", I)) { a.DiscardSelf = true; a.From = Zone.Hand; }
                else if (Regex.IsMatch(part, @"^Reveal ~ from your hand$", I)) a.From = Zone.Hand;
                else if (Regex.IsMatch(part, @"^Exile ~ from your graveyard$", I)) { a.ExileSelf = true; a.From = Zone.Graveyard; }
                else if (Regex.IsMatch(part, @"^Exile ~ from your hand$", I)) { a.ExileSelf = true; a.From = Zone.Hand; }
                else if (Regex.IsMatch(part, @"^Pay X life$", I)) a.LifeX = true;
                else if ((g = Regex.Match(part, $@"^Blight {Num}$", I)).Success)
                    a.Choices.Add(new CostChoice(ChoiceKind.PutCounter, 1, "creature", Text: part, Counter: "-1/-1",
                                                 Amount: Number(g.Groups[1].Value) is -1 ? -1 : Math.Max(1, Number(g.Groups[1].Value) ?? 1)));   // -1: X
                else if (Regex.IsMatch(part, @"^Exile ~$", I)) a.ExileSelf = true;
                else if (Regex.IsMatch(part, @"^Return ~ to its owner's hand$", I)) a.ReturnSelfToHand = true;
                else if ((g = Regex.Match(part, @"^Pay (\d+) life$", I)).Success) a.Life += int.Parse(g.Groups[1].Value);
                else if (Regex.IsMatch(part, @"^Pay half your life$", I)) a.HalfLife = true;
                else if (Regex.IsMatch(part, @"^rounded (up|down)$", I)) { }
                else if ((g = Regex.Match(part, $@"^Pay {Num} \{{E\}}$", I)).Success) a.Energy += Math.Max(1, Number(g.Groups[1].Value) ?? 1);
                else if (Regex.IsMatch(part, @"^Exert ~$", I)) a.Exert = true;
                else if ((g = Regex.Match(part, $@"^Put {Num} (\S+) counters? on ~$", I)).Success) { a.PutCount = Number(g.Groups[1].Value) ?? 1; a.PutKind = g.Groups[2].Value; }
                else if ((g = Regex.Match(part, $@"^Mill {Num} cards?$", I)).Success) a.MillCost = Number(g.Groups[1].Value) ?? 1;
                else if (Regex.IsMatch(part, @"^Exile the top card of your library$", I)) a.ExileTopCost = 1;
                else if (Regex.IsMatch(part, @"^Tap enchanted (creature|land|permanent|artifact)$", I)) a.TapEnchanted = true;
                else if ((g = Regex.Match(part, $@"^Exile the top {Num} cards of your library$", I)).Success) a.ExileTopCost = Number(g.Groups[1].Value) ?? 1;
                else if ((g = Regex.Match(part, $@"^Remove {Num} (\S+ )?counters? from among (.+?) you control$", I)).Success)
                    a.Choices.Add(new CostChoice(ChoiceKind.RemoveCounter, Count(g.Groups[1]), Filter(g.Groups[3].Value), Text: part, Counter: g.Groups[2].Value.Trim()));
                else if ((g = Regex.Match(part, @"^Remove (a|an|one|\d+|two|three) counters? from ~$", I)).Success) { a.RemoveCount = Number(g.Groups[1].Value) ?? 1; a.RemoveKind = "*"; }
                else if ((g = Regex.Match(part, @"^Remove all (\S+) counters from ~$", I)).Success) { a.RemoveCount = 999; a.RemoveKind = g.Groups[1].Value; }
                // "You may blight 1" (paid or not: "If ~'s additional cost was paid"), "Blight 2 or pay {1}" (one or the other): asked as it's cast.
                else if ((g = Regex.Match(part, $@"^you may blight {Num}$", I)).Success) a.OptionalBlight = Number(g.Groups[1].Value) ?? 1;
                else if ((g = Regex.Match(part, $@"^Blight {Num} or pay ((?:\{{[^}}]+\}})+)$", I)).Success) { a.OptionalBlight = Number(g.Groups[1].Value) ?? 1; a.BlightOrPay = g.Groups[2].Value; }
                else if ((g = Regex.Match(part, @"^Remove (?:one or more|any number of|X) (\S+) counters from ~$", I)).Success) { a.RemoveCount = -1; a.RemoveKind = g.Groups[1].Value; }   // how many: X
                else if ((g = Regex.Match(part, $@"^Remove {Num} (\S+ )?counters? from (?:a|an|another) (.+?) you control$", I)).Success)
                    a.Choices.Add(new CostChoice(ChoiceKind.RemoveCounter, Count(g.Groups[1]), Filter(g.Groups[3].Value), Text: part, Counter: g.Groups[2].Value.Trim()));
                else if ((g = Regex.Match(part, $@"^Put {Num} (\S+) counters? on (?:a|an|another) (.+?) you control$", I)).Success)
                    a.Choices.Add(new CostChoice(ChoiceKind.PutCounter, 1, Filter(g.Groups[3].Value), Text: part, Counter: g.Groups[2].Value));
                else if ((g = Regex.Match(part, $@"^Exile (?:{Num} )?(another |other )?(.+?) you control$", I)).Success && !part.Contains("graveyard"))
                    a.Choices.Add(new CostChoice(ChoiceKind.ExileFromBattlefield, Count(g.Groups[1]), Filter(g.Groups[3].Value), g.Groups[2].Success, Text: part));
                else if ((g = Regex.Match(part, @"^Pay ((?:\{E\})+)$", I)).Success) a.Energy += g.Groups[1].Value.Length / 3;
                else if ((g = Regex.Match(part, @"^Waterbend ((?:\{[^}]+\})+)$", I)).Success) a.ManaCost += g.Groups[1].Value;
                else if ((g = Regex.Match(part, $@"^Remove {Num} (\S+) counters? from ~(?: and sacrifice it)?$", I)).Success)
                {
                    a.RemoveCount = Number(g.Groups[1].Value) ?? 1;
                    a.RemoveKind = g.Groups[2].Value;
                    if (part.EndsWith("sacrifice it", StringComparison.OrdinalIgnoreCase)) a.SacrificeSelf = true;
                }
                else if ((g = Regex.Match(part, $@"^Sacrifice (?:{Num} )?(another |other )?(.+)$", I)).Success)
                    a.Choices.Add(new CostChoice(ChoiceKind.Sacrifice, Count(g.Groups[1]), Filter(g.Groups[3].Value), g.Groups[2].Success, Text: part));
                else if ((g = Regex.Match(part, $@"^Tap (?:{Num} )?(another |other )?untapped (.+?) you control$", I)).Success)
                    a.Choices.Add(new CostChoice(ChoiceKind.Tap, Count(g.Groups[1]), Filter(g.Groups[3].Value), g.Groups[2].Success, Text: part));
                else if ((g = Regex.Match(part, $@"^Exile (?:{Num} )?(another |other )?(.+?) from your graveyard$", I)).Success)
                    a.Choices.Add(new CostChoice(ChoiceKind.ExileFromGraveyard, Count(g.Groups[1]), Filter(g.Groups[3].Value), g.Groups[2].Success, Text: part));
                else if ((g = Regex.Match(part, $@"^Discard {Num} (.+?)( at random)?$", I)).Success)
                    a.Choices.Add(new CostChoice(ChoiceKind.Discard, Math.Max(1, Number(g.Groups[1].Value) ?? 1), Filter(g.Groups[2].Value), Random: g.Groups[3].Success, Text: part));
                else if (Regex.IsMatch(part, @"^Discard your hand$", I))
                    a.Choices.Add(new CostChoice(ChoiceKind.Discard, 999, "card", Text: part));
                else if ((g = Regex.Match(part, $@"^Return {Num} (.+?) you control to (?:its|their) owners?'s? hand$", I)).Success)
                    a.Choices.Add(new CostChoice(ChoiceKind.ReturnToHand, Math.Max(1, Number(g.Groups[1].Value) ?? 1), Filter(g.Groups[2].Value), Text: part));
                else a.OtherCosts.Add(part);
                // "Discard X cards", "Sacrifice X creatures": as many as the X chosen (set when X is known).
                if (a.Choices.Count > 0 && ReferenceEquals(a.Choices[^1].Text, part) && Regex.IsMatch(part, @"^(Sacrifice|Discard|Tap|Exile|Return|Remove) X\b", I))
                    a.Choices[^1] = a.Choices[^1] with { PerX = true };
            }
        }

        /// <summary>"creatures and planeswalkers" → "creature or planeswalker"; "nonland permanents you control" → "nonland" (yours).</summary>
        private static string AllFilter(string what)
        {
            // "creatures with power 2 or less" (Puppet's Verdict): only those, not every creature.
            var pt = Regex.Match(what, @"\bwith (power|toughness) (\d+) or (less|greater)\b", I);
            string w = Regex.Replace(what, @"\s+(you control|your opponents control|with .+|that .+|other than .+)$", "", I);
            w = Regex.Replace(w, @",\s*(and\s+)?|\s+and\s+", " or ", I);
            return Filter(w) + (what.Contains("your opponents control", StringComparison.OrdinalIgnoreCase) || what.Contains("an opponent controls", StringComparison.OrdinalIgnoreCase) ? "|theirs"
                                : what.Contains("you control", StringComparison.OrdinalIgnoreCase) ? "|yours" : "") +
                   (pt.Success ? $"|{pt.Groups[1].Value.ToLowerInvariant()}{(pt.Groups[3].Value.Equals("less", StringComparison.OrdinalIgnoreCase) ? "<=" : ">=")}{pt.Groups[2].Value}" : "");
        }

        private static int Count(Group g) => g.Success ? Math.Max(1, Number(g.Value) ?? 1) : 1;

        /// <summary>"creature cards" → "creature"; "artifact or creature" stays; "untapped Elves" → "Elf".</summary>
        private static string Filter(string what)
        {
            string w = Regex.Replace(what.Trim(), @"\b(cards?|permanents?)\b", "", I).Trim();
            w = Regex.Replace(w, @"\b(\w+?)(ies)\b", "$1y");                       // Allies → Ally
            w = Regex.Replace(w, @"\b(Elv)es\b", "Elf", I);
            w = Regex.Replace(w, @"\b(\w{3,}?)s\b(?!\w)", m => m.Value.EndsWith("ss") ? m.Value : m.Groups[1].Value);
            return w.Length == 0 ? "card" : w;
        }

        /// <summary>"instant and sorcery cards" → "instant or sorcery"; "Forests" → "Forest"; "cards" → "card" (anything).</summary>
        public static string FilterFor(string what) =>
            Filter(Regex.Replace(what, @",\s*(and\s+)?|\s+and/or\s+|\s+and\s+", " or ", I));

        /// <summary>Does a card fit a choice's filter ("creature", "artifact or creature", "Food", "nontoken creature", "card")?</summary>
        private static readonly string[] ColorNames = { "white", "blue", "black", "red", "green", "colorless", "multicolored", "monocolored" };

        public static bool Fits(GameCard c, string filter)
        {
            string type = c.TypeNow + " " + c.ShownName;              // as it is now: animated, made legendary, face down
            foreach (var alt in Regex.Split(filter, @"\s+or\s+|,\s*", I))
            {
                bool all = true;
                foreach (var word in alt.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    string w = word.ToLowerInvariant();
                    if (w is "card" or "permanent" or "a" or "an") continue;
                    if (w == "nontoken") { if (c.IsToken) all = false; continue; }
                    if (w == "historic")                                         // artifacts, legendaries and Sagas
                    {
                        if (!type.Contains("Artifact", StringComparison.OrdinalIgnoreCase) && !type.Contains("Legendary", StringComparison.OrdinalIgnoreCase) &&
                            !type.Contains("Saga", StringComparison.OrdinalIgnoreCase)) all = false;
                        continue;
                    }
                    // Colors: "a red spell", "a nonblack creature", "colorless", "multicolored".
                    int ci = Array.IndexOf(ColorNames, w.StartsWith("non") ? w[3..].TrimStart('-') : w);
                    if (ci >= 0)
                    {
                        var cols = Statics.Colors(c);
                        bool has = ci < 5 ? cols.Contains("WUBRG"[ci]) : ci == 5 ? cols.Count == 0 : ci == 6 ? cols.Count > 1 : cols.Count == 1;
                        if (has == w.StartsWith("non")) all = false;
                        continue;
                    }
                    if (w.StartsWith("non")) { if (type.Contains(w[3..].TrimStart('-'), StringComparison.OrdinalIgnoreCase)) all = false; continue; }
                    if (!type.Contains(w, StringComparison.OrdinalIgnoreCase)) all = false;
                }
                if (all) return true;
            }
            return false;
        }

        /// <summary>Split an effect into its sentences ("Draw a card, then discard a card." → two; "You gain 1 life and draw a card" → two).</summary>
        private static IEnumerable<string> Sentences(string effect)
        {
            // "Exile ~, then return her to the battlefield transformed …": one thing, not two.
            effect = Regex.Replace(effect, @"\b(Exile|exile) ~, then return (it|him|her|them|~) to the battlefield transformed", "Exile ~ and return $2 to the battlefield transformed");
            foreach (var s in Regex.Split(effect, @"(?<=\.)\s+(?=[A-Z~])"))
            {
                // "Target opponent sacrifices a creature of their choice, discards three cards, then loses 5 life" / "You return a
                // creature card …, draw three cards, then gain 5 life" (Cruel Ultimatum): three or more things one player does, one by one.
                var subj = Regex.Match(s.Trim().TrimEnd('.'), @"^(Target opponent|Each opponent|Target player|Each player|You) (.+)$", I);
                if (subj.Success)
                {
                    var clauses = Regex.Split(subj.Groups[2].Value, @",\s+(?:then\s+|and\s+)?", I);
                    if (clauses.Length >= 3 && clauses.All(cl => Regex.IsMatch(cl, @"^(sacrifices?|discards?|loses?|gains?|draws?|mills?|returns?)\b", I)))
                    {
                        bool you = subj.Groups[1].Value.Equals("You", StringComparison.OrdinalIgnoreCase);
                        foreach (var cl in clauses)
                            yield return you ? (Regex.IsMatch(cl, @"^(gain|lose)\b", I) ? "You " + cl : char.ToUpperInvariant(cl[0]) + cl[1..])
                                             : (subj.Groups[1].Value.Equals("Target opponent", StringComparison.OrdinalIgnoreCase) ? "Each opponent" : subj.Groups[1].Value) + " " + cl;
                        continue;
                    }
                }
                foreach (var part in Regex.Split(s.Trim().TrimEnd('.'), @",\s+then\s+|\.\s*Then\s+", I))
                {
                    string p = part.Trim();
                    if (p.Length == 0) continue;
                    // "~ deals 2 damage to any target and 3 damage to you" (Orcish Cannonade).
                    // "~ deals X damage to any target and you gain X life" (Zenith Flare): two sentences.
                    var andGain = Regex.Match(p, @"^(~ deals \w+ damage to .+?) and you gain (\w+) life(, where X is .+)?$", I);
                    if (andGain.Success)
                    {
                        yield return andGain.Groups[1].Value + andGain.Groups[3].Value;
                        yield return $"You gain {andGain.Groups[2].Value} life";
                        continue;
                    }
                    var hurt = Regex.Match(p, @"^(~ deals \w+ damage to .+?) and (\w+) damage to you$", I);
                    if (hurt.Success)
                    {
                        yield return hurt.Groups[1].Value;
                        yield return $"You lose {hurt.Groups[2].Value} life";
                        continue;
                    }
                    // "~ deals 3 damage to any target and you gain 3 life" (Lightning Helix).
                    var gain = Regex.Match(p, @"^(.+?) and you (gain|lose) (\w+) life$", I);
                    if (gain.Success && !Regex.IsMatch(gain.Groups[1].Value, @"^(You )?(draw|gain|lose)\b", I))
                    {
                        yield return gain.Groups[1].Value;
                        yield return $"You {gain.Groups[2].Value.ToLowerInvariant()} {gain.Groups[3].Value} life";
                        continue;
                    }
                    // "~ gets +4/-4 until end of turn and can attack this turn as though it didn't have defender" (Wall of Wonder).
                    var wall = Regex.Match(p, @"^(~ gets \S+ until end of turn) and (can attack this turn as though it didn't have defender)$", I);
                    if (wall.Success)
                    {
                        yield return wall.Groups[1].Value;
                        yield return "~ " + wall.Groups[2].Value;
                        continue;
                    }
                    // "~ gets +2/+0 until end of turn and deals 1 damage to you" (Stormcloud Djinn).
                    var selfHurt = Regex.Match(p, @"^(~ gets \S+ until end of turn) and deals (\w+) damage to you$", I);
                    if (selfHurt.Success)
                    {
                        yield return selfHurt.Groups[1].Value;
                        yield return $"You lose {selfHurt.Groups[2].Value} life";
                        continue;
                    }
                    // "You gain 2 life and each opponent loses 2 life"; "Put a +1/+1 counter on ~ and draw a card".
                    var andThen = Regex.Match(p, @"^(You gain \w+ life|Put an? \S+ counter on ~) and (each opponent loses \w+ life|draw (?:a|\w+) cards?)$", I);
                    if (andThen.Success)
                    {
                        yield return andThen.Groups[1].Value;
                        yield return char.ToUpperInvariant(andThen.Groups[2].Value[0]) + andThen.Groups[2].Value[1..];
                        continue;
                    }
                    // "~ gains forestwalk until end of turn and deals 1 damage to you".
                    var walkHurt = Regex.Match(p, @"^(~ gains [a-z ]+ until end of turn) and deals (\w+) damage to you$", I);
                    if (walkHurt.Success)
                    {
                        yield return walkHurt.Groups[1].Value;
                        yield return $"You lose {walkHurt.Groups[2].Value} life";
                        continue;
                    }
                    // "You gain 2 life and scry 2" (Kayla's Command).
                    var gainScry = Regex.Match(p, @"^You gain (\w+) life and (scry|surveil) (\w+)$", I);
                    if (gainScry.Success)
                    {
                        yield return $"You gain {gainScry.Groups[1].Value} life";
                        yield return $"{char.ToUpperInvariant(gainScry.Groups[2].Value[0])}{gainScry.Groups[2].Value[1..]} {gainScry.Groups[3].Value}";
                        continue;
                    }
                    // "You draw two cards, lose 2 life, then create a Blood token" (Pointed Discussion).
                    var drawLose = Regex.Match(p, @"^(?:You )?draw (\w+ cards?), lose (\w+) life$", I);
                    if (drawLose.Success)
                    {
                        yield return "Draw " + drawLose.Groups[1].Value;
                        yield return $"You lose {drawLose.Groups[2].Value} life";
                        continue;
                    }
                    // "You gain 7 life, draw seven cards" (Ugin).
                    var gainDraw = Regex.Match(p, @"^You gain (\w+) life, draw (\w+ cards?)$", I);
                    if (gainDraw.Success)
                    {
                        yield return $"You gain {gainDraw.Groups[1].Value} life";
                        yield return "Draw " + gainDraw.Groups[2].Value;
                        continue;
                    }
                    // "~ deals 2 damage to any target and 3 damage to itself" (Psionic Entity).
                    var itself = Regex.Match(p, @"^(~ deals \w+ damage to .+?) and (\w+) damage to itself$", I);
                    if (itself.Success)
                    {
                        yield return itself.Groups[1].Value;
                        yield return $"~ deals {itself.Groups[2].Value} damage to ~";
                        continue;
                    }
                    // "Put a +1/+1 counter on each creature you control and a loyalty counter on each other planeswalker you control" (Ajani).
                    var andWalkers = Regex.Match(p, @"^(Put .+? on each creature you control) and an? (\w+) counter on each other planeswalker you control$", I);
                    if (andWalkers.Success)
                    {
                        yield return andWalkers.Groups[1].Value;
                        yield return $"Put a {andWalkers.Groups[2].Value} counter on each other planeswalker you control";
                        continue;
                    }
                    // "Untap ~ and put a +1/+1 counter on it" (Grimgrin).
                    var untapPut = Regex.Match(p, @"^(Untap ~) and (put .+)$", I);
                    if (untapPut.Success)
                    {
                        yield return untapPut.Groups[1].Value;
                        yield return "P" + untapPut.Groups[2].Value[1..];
                        continue;
                    }
                    // "Draw two cards and create two Treasure tokens" (Pirate's Pillage).
                    var drawMake = Regex.Match(p, @"^(Draw \w+ cards?) and (create .+)$", I);
                    if (drawMake.Success)
                    {
                        yield return drawMake.Groups[1].Value;
                        yield return "C" + drawMake.Groups[2].Value[1..];
                        continue;
                    }
                    // "You gain 1 life and draw a card", "You draw a card and you lose 1 life".
                    var both = Regex.Match(p, @"^(?:You )?(draw|gain|lose)(.+?) and (?:you )?(draw|gain|lose)(.+)$", I);
                    if (both.Success)
                    {
                        yield return Normal(both.Groups[1].Value + both.Groups[2].Value);
                        yield return Normal(both.Groups[3].Value + both.Groups[4].Value);
                        continue;
                    }
                    yield return Regex.Replace(p, @"^You draw\b", "Draw", I);
                }
            }
        }

        private static string Normal(string s)
        {
            s = s.Trim();
            if (s.StartsWith("draw", StringComparison.OrdinalIgnoreCase)) return "Draw" + s[4..];
            return "You " + s.ToLowerInvariant();
        }

        private static EffectOn OnOf(string who) =>
            who == "~" ? EffectOn.Self
            : Regex.IsMatch(who, @"^(enchanted|equipped) creature$", I) ? EffectOn.Enchanted
            : who.StartsWith("each creature you control", StringComparison.OrdinalIgnoreCase) ? EffectOn.EachYours
            : who.StartsWith("any target", StringComparison.OrdinalIgnoreCase) ? EffectOn.AnyTarget
            : Regex.IsMatch(who, @"^target (?:player|opponent) or planeswalker$", I) ? EffectOn.AnyTarget     // the table offers the players and their planeswalkers
            : who.StartsWith("you", StringComparison.OrdinalIgnoreCase) ? EffectOn.You
            : who.StartsWith("each opponent", StringComparison.OrdinalIgnoreCase) || who.Contains("player") || who.Contains("opponent") ? EffectOn.Opponents
            : who.StartsWith("target", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(who, @"^up to \w+ targets?", I) ? EffectOn.Target
            : EffectOn.None;

        private static void ReadEffects(string effect, Ability a)
        {
            Effect? prev = null;
            string open = "";                                         // a quote split across sentences ("You get an emblem with "…, then shuffle."")
            foreach (var s1 in Sentences(effect))
            {
                string s0 = s1;
                if (open.Length > 0) { s0 = open + ". " + s1; open = ""; }
                if (s0.Count(ch => ch == '"') % 2 == 1) { open = s0; continue; }
                string s = Regex.Replace(s0, @"^Then\s+(?!those creatures)", "", RegexOptions.IgnoreCase);       // "… token. Then creatures you control gain haste"
                if (s.Length > 0) s = char.ToUpperInvariant(s[0]) + s[1..];
                if (Regex.IsMatch(s, @"^(Activate|Any player may activate|This ability costs|Activate this ability only|You may activate|Only your opponents may activate)", I))
                {
                    a.Timing += (a.Timing.Length > 0 ? " " : "") + s + ".";
                    continue;
                }
                // "It deals 1 damage …", "Tap it", "It gains haste …": the target just picked, or the card itself.
                string it = prev?.On is EffectOn.Target or EffectOn.AnyTarget ? "target creature" : "~";
                // "Choose target creature. Roll X dice. For each even result, put two -1/-1 counters on that creature": the one chosen.
                if (it == "~" && Regex.IsMatch(s, @"^For each (even|odd) result\b", I) && a.Effects.Any(x => x is { Kind: EffectKind.Note, On: EffectOn.Target }))
                    it = "target creature";
                // "If that spell is countered this way, exile it instead …" (Dissipate, Memory Lapse, Remand): where the counter sends it.
                var instead = Regex.Match(s, @"^If that spell is countered this way, (exile it|put it on top of its owner's library|put it into its owner's hand)", I);
                if (instead.Success && prev?.Kind == EffectKind.Counter)
                {
                    string where = instead.Groups[1].Value.StartsWith("exile", StringComparison.OrdinalIgnoreCase) ? "exile"
                                 : instead.Groups[1].Value.Contains("top", StringComparison.OrdinalIgnoreCase) ? "top" : "hand";
                    var moved = prev with { What = prev.What + "|" + where };
                    a.Effects[a.Effects.Count - 1] = moved;
                    prev = moved;
                    continue;
                }
                // "Reveal cards … until you reveal a land card. Put that card onto the battlefield and the rest on the bottom …" (Venture Forth).
                if (a.Effects.LastOrDefault(x => x.Kind == EffectKind.RevealUntil) is { } untilFx && (prev?.Kind == EffectKind.RevealUntil ||
                    Regex.IsMatch(s, @"^Put the revealed cards on the bottom", I)))
                {
                    prev = untilFx;
                    var until = Regex.Match(s, @"^Put (?:that card|it) (onto the battlefield|into your hand)(?: under your control)?(?: and the rest on the bottom of your library in (?:a random|any) order)?$", I);
                    bool allDown = Regex.IsMatch(s, @"^Put (?:the revealed cards|all cards revealed this way|the exiled cards|the rest) on the bottom of your library in (?:a random|any) order$", I);
                    if (until.Success || allDown)
                    {
                        string to = allDown ? "|allbottom"
                                  : (until.Groups[1].Value.Contains("battlefield", StringComparison.OrdinalIgnoreCase) ? "|battlefield" : "|hand") +
                                    (s.Contains("the rest on the bottom", StringComparison.OrdinalIgnoreCase) ? "|bottom" : "");
                        var moved = prev with { What = prev.What + to, Text = prev.Text + ". " + s };
                        a.Effects[a.Effects.IndexOf(untilFx)] = moved;
                        prev = moved;
                        continue;
                    }
                    prev = a.Effects.Count > 0 ? a.Effects[^1] : null;
                }
                if (prev?.Kind == EffectKind.Token)
                {
                    // "Create a 1/1 Eldrazi Scion token. It has "Sacrifice ~: Add {C}."": the token card has it already.
                    if (Regex.IsMatch(s, @"^(?:It|They|~|That token|Those tokens) ha(?:s|ve) "".+""$", I))
                    {
                        var withIt = prev with { Text = prev.Text + ". " + s };
                        a.Effects[a.Effects.Count - 1] = withIt;
                        prev = withIt;
                        continue;
                    }
                    // "Create a 0/0 Ooze token. Put X +1/+1 counters on it": on the token just made.
                    var onMade = Regex.Match(s, $@"^Put {Num} (\S+) counters? on (?:it|them|each of them)(, where X is .+)?$", I);
                    if (onMade.Success)
                    {
                        var ctr = new Effect(EffectKind.Counters, EffectOn.None, onMade.Groups[3].Success ? 0 : Number(onMade.Groups[1].Value) ?? 1,
                                             What: onMade.Groups[2].Value + "|made", Text: s);
                        a.Effects.Add(ctr);
                        prev = ctr;
                        continue;
                    }
                }
                // "Reveal the top card of your library. If it's a land card, put it onto the battlefield. Otherwise, put it into your hand" (Nissa, Sage Animist).
                if (prev is { Kind: EffectKind.LookTop, On: EffectOn.You, N: 1 } && prev.Text.StartsWith("Reveal", StringComparison.OrdinalIgnoreCase))
                {
                    var ifIt = Regex.Match(s, @"^If it's an? ([\w ]+?) card, (?:you may )?put it (onto the battlefield|into your hand)$", I);
                    if (ifIt.Success)
                    {
                        var top = new Effect(EffectKind.TopCardIf, EffectOn.You, 1,
                                             What: ifIt.Groups[1].Value + "|" + (ifIt.Groups[2].Value.Contains("battlefield", StringComparison.OrdinalIgnoreCase) ? "battlefield" : "hand") + "|top",
                                             Text: prev.Text + ". " + s);
                        a.Effects[a.Effects.Count - 1] = top;
                        prev = top;
                        continue;
                    }
                }
                // "Reveal the top four cards of your library. Put all land cards revealed this way into your hand and the rest into your graveyard" (Mulch).
                if (prev is { Kind: EffectKind.LookTop, On: EffectOn.You } && prev.Text.StartsWith("Reveal", StringComparison.OrdinalIgnoreCase))
                {
                    var split = Regex.Match(s, @"^Put all ([\w ]+?) cards revealed this way (into your hand|onto the battlefield|into your graveyard) and the rest (into your hand|into your graveyard|on the bottom of your library(?: in any order)?)$", I);
                    if (split.Success)
                    {
                        static string Where(string w) => w.Contains("hand", StringComparison.OrdinalIgnoreCase) ? "hand" : w.Contains("battlefield", StringComparison.OrdinalIgnoreCase) ? "battlefield"
                                                       : w.Contains("graveyard", StringComparison.OrdinalIgnoreCase) ? "graveyard" : "bottom";
                        var both = new Effect(EffectKind.TopSplit, EffectOn.You, prev.N, What: $"{split.Groups[1].Value}|{Where(split.Groups[2].Value)}|{Where(split.Groups[3].Value)}", Text: prev.Text + ". " + s);
                        a.Effects[a.Effects.Count - 1] = both;
                        prev = both;
                        continue;
                    }
                }
                // "Choose target artifact or enchantment. Its owner shuffles it into their library" (Unravel the Aether).
                if (Regex.IsMatch(s, @"^Its owner shuffles it into their library$", I) && a.Effects.LastOrDefault() is { Kind: EffectKind.Note } chosen &&
                    Regex.IsMatch(chosen.Text, @"^Choose target ", I))
                {
                    var shuf = new Effect(EffectKind.ShuffleIn, EffectOn.Target, Text: s);
                    a.Effects.Add(shuf);
                    prev = shuf;
                    continue;
                }
                if (prev?.Kind == EffectKind.TopCardIf)
                {
                    var other = Regex.Match(s, @"^Otherwise, put it (into your hand|into your graveyard|on the bottom of your library|onto the battlefield)$", I);
                    if (other.Success)
                    {
                        string where = other.Groups[1].Value.Contains("hand", StringComparison.OrdinalIgnoreCase) ? "hand"
                                     : other.Groups[1].Value.Contains("graveyard", StringComparison.OrdinalIgnoreCase) ? "graveyard"
                                     : other.Groups[1].Value.Contains("bottom", StringComparison.OrdinalIgnoreCase) ? "bottom" : "battlefield";
                        var both = prev with { What = Regex.Replace(prev.What, @"\|top$", "|" + where), Text = prev.Text + ". " + s };
                        a.Effects[a.Effects.Count - 1] = both;
                        prev = both;
                        continue;
                    }
                }
                // "Target creature becomes blue until end of turn. Untap that creature" (Cerulean Wisps): the creature picked.
                if (Regex.IsMatch(s, @"^(Tap|Untap) (that creature|that permanent|it)$", I) && a.Effects.LastOrDefault() is { Kind: EffectKind.Note } lastNote &&
                    Regex.IsMatch(lastNote.Text, @"\btarget (creature|permanent|artifact|land)\b", I) && !a.Effects.Any(x => x.On is EffectOn.Target or EffectOn.AnyTarget))
                {
                    var tapIt = new Effect(s.StartsWith("Tap", StringComparison.OrdinalIgnoreCase) ? EffectKind.Tap : EffectKind.Untap, EffectOn.Target, Text: s);
                    a.Effects.Add(tapIt);
                    prev = tapIt;
                    continue;
                }
                // "Exile the top X cards of target player's library. You may play land cards and cast spells from among cards exiled this way
                // without paying their mana costs" (Gix): the exiled cards come up in a window to play or cast free.
                if (prev?.Kind is EffectKind.ExileTop &&
                    Regex.IsMatch(s, @"^You may (?:play (?:land cards|lands) and )?cast (?:any number of )?spells from among (?:cards exiled this way|them|those cards|the exiled cards) without paying their mana costs$", I))
                {
                    var free = new Effect(EffectKind.CastFromAmong, EffectOn.You, What: s.Contains("play land", StringComparison.OrdinalIgnoreCase) ? "lands" : "", Text: s);
                    a.Effects.Add(free);
                    prev = free;
                    continue;
                }
                // "Untap up to six target lands. They become 6/6 Elemental creatures. They're still lands" (Nissa): the same targets.
                var become = Regex.Match(s, @"^(?:They|Those (?:lands|creatures|permanents)) become (\d+)/(\d+) ([\w ]*?) ?creatures?(?: with [^.]+?)?( until end of turn)?$", I);
                if (become.Success && prev?.What.StartsWith("multi:") == true)
                {
                    var anim = new Effect(EffectKind.Animate, EffectOn.Target,
                        What: prev.What.Split('|')[0] + $"|{become.Groups[1].Value}/{become.Groups[2].Value}|{become.Groups[3].Value.Trim()}|{(become.Groups[4].Success ? "eot" : "forever")}", Text: s);
                    a.Effects.Add(anim);
                    prev = anim;
                    continue;
                }
                // "Mill two cards. You may put a permanent card from among the milled cards into your hand": the graveyard opens.
                if (prev?.Kind == EffectKind.Mill && Regex.IsMatch(s, @"^You may (put|return) an? [\w ]*?card from among (the milled cards|them|the cards milled this way) (into|to) your hand$", I))
                {
                    var fromMill = new Effect(EffectKind.FromGraveyard, EffectOn.You, Text: s);
                    a.Effects.Add(fromMill);
                    prev = fromMill;
                    continue;
                }
                // "Target opponent sacrifices a creature, discards three cards, then loses 5 life" (Cruel Ultimatum): still theirs.
                if (prev?.Kind is EffectKind.Opponents or EffectKind.OpponentSacrifices && Regex.IsMatch(s, @"^(loses|discards|sacrifices|draws|mills|gains|reveals|shuffles) ", I))
                {
                    var theirs = new Effect(EffectKind.Opponents, EffectOn.Opponents, Text: s);
                    a.Effects.Add(theirs);
                    prev = theirs;
                    continue;
                }
                // "It deals that much damage to target creature" after "Remove all charge counters" / "one or more +1/+1 counters" (Relic Amulet, Arcee).
                var thatMuch = Regex.Match(s, @"^(?:~|It) deals that much damage to (any target|target [^,.]+)$", I);
                if (thatMuch.Success && a.RemoveCount != 0)
                {
                    var much = new Effect(EffectKind.Damage, thatMuch.Groups[1].Value.StartsWith("any", StringComparison.OrdinalIgnoreCase) ? EffectOn.AnyTarget : EffectOn.Target,
                                          What: "removed", Text: s);
                    a.Effects.Add(much);
                    prev = much;
                    continue;
                }
                // "Put those land cards onto the battlefield tapped and the rest on the bottom … in a random order" (Open the Way): with the reveal.
                if (prev?.Kind == EffectKind.RevealLands &&
                    Regex.IsMatch(s, @"^Put those land cards onto the battlefield( tapped)? and the rest on the bottom of your library in a random order$", I))
                {
                    var lands = prev with { What = s.Contains("tapped", StringComparison.OrdinalIgnoreCase) ? "tapped" : "", Text = prev.Text + ". " + s };
                    a.Effects[^1] = lands;
                    prev = lands;
                    continue;
                }
                // Kicker: "If ~ was kicked, draw a card" (done only when it was), and "… instead" (Roil Eruption's 5 damage
                // instead of 3, Eject the Warp Core's -6/-6): the sentence before when it wasn't, this one when it was.
                var kick = Regex.Match(s, @"^If ~ was kicked, (.+?)( instead)?$", I);
                if (kick.Success)
                {
                    string body = Regex.Replace(kick.Groups[1].Value, @"^(permanents you control|creatures you control|you) also ", "$1 ", I);
                    if (kick.Groups[2].Success && prev != null && prev.Cond.Length == 0 && a.Effects.Count > 0 && ReferenceEquals(a.Effects[^1], prev))
                    {
                        Effect? alt = null;
                        Match km;
                        if ((km = Regex.Match(body, $@"^it deals {Num} damage(?: to [^,.]+)?$", I)).Success && prev.Kind == EffectKind.Damage)
                            alt = prev with { N = Number(km.Groups[1].Value) ?? prev.N };
                        else if ((km = Regex.Match(body, @"^(?:that creature|it|those creatures) gets? ([+\-−]\w+)/([+\-−]\w+) until end of turn$", I)).Success && prev.Kind == EffectKind.Pump)
                        {
                            int Sk(string v) { v = v.Replace('−', '-'); int sign = v.StartsWith("-") ? -1 : 1; return (Number(v.TrimStart('+', '-')) is int k && k >= 0 ? k : 0) * sign; }
                            alt = prev with { P = Sk(km.Groups[1].Value), T = Sk(km.Groups[2].Value) };
                        }
                        else if ((km = Regex.Match(body, $@"^(?:that player|you) (?:discards|draws?|mills?|gains?|loses?) {Num}", I)).Success &&
                                 prev.Kind is EffectKind.Discard or EffectKind.Draw or EffectKind.Mill or EffectKind.GainLife or EffectKind.LoseLife or EffectKind.Opponents)
                            alt = prev with { N = Number(km.Groups[1].Value) ?? prev.N };
                        else if ((km = Regex.Match(body, $@"^create {Num} (?:of those tokens|tokens? instead)", I)).Success && prev.Kind is EffectKind.Token or EffectKind.CopyToken)
                            alt = prev with { N = Number(km.Groups[1].Value) ?? prev.N };
                        else if ((km = Regex.Match(body, $@"^exile the top {Num} cards", I)).Success && prev.Kind == EffectKind.ExileTop)
                            alt = prev with { N = Number(km.Groups[1].Value) ?? prev.N };
                        if (alt != null)
                        {
                            a.Effects[^1] = prev with { Cond = "unkicked" };
                            alt = alt with { Cond = "kicked", Text = s };
                            a.Effects.Add(alt);
                            prev = alt;
                            continue;
                        }
                    }
                    else if (!kick.Groups[2].Success)
                    {
                        var onKick = ReadEffect(char.ToUpperInvariant(body[0]) + body[1..]);
                        if (onKick.Kind is not (EffectKind.Reminder or EffectKind.Note) && onKick.Cond.Length == 0)
                        {
                            onKick = onKick with { Cond = "kicked", Text = s };
                            a.Effects.Add(onKick);
                            prev = onKick;
                            continue;
                        }
                    }
                }
                // "Sacrifice a creature. When you do, …" (Tip the Scales), "Draw two cards, then sacrifice a permanent" (Perilous Research):
                // picked from a menu as it's cast or activated, like a sacrifice cost; "the sacrificed creature's toughness" then reads.
                var sacPick = Regex.Match(s, @"^(?:Then )?(?:you may )?sacrifice (a|an|one|two|three|four|five|\d+) (other |another )?(creatures?|lands?|permanents?|artifacts?|enchantments?|nonland permanents?|artifacts? or creatures?|creatures? or planeswalkers?)$", I);
                if (sacPick.Success)
                {
                    a.Choices.Add(new CostChoice(ChoiceKind.Sacrifice, Math.Max(1, Number(sacPick.Groups[1].Value) ?? 1), Filter(sacPick.Groups[3].Value), sacPick.Groups[2].Success, Text: s));
                    var sacFx = new Effect(EffectKind.Chosen, EffectOn.You, What: "sacrificed", Text: s);
                    a.Effects.Add(sacFx);
                    prev = sacFx;
                    continue;
                }
                // A second target: "Target creature gets +3/+3. Another target creature gets -3/-3" (Rites of Reaping),
                // "You may tap or untap target permanent, then you may tap or untap another target permanent" (Toils of Night and Day).
                if (a.Effects.Any(x => x.On is EffectOn.Target or EffectOn.AnyTarget) && !a.Effects.Any(x => x.Second || x.Kind == EffectKind.Fight) &&
                    Regex.IsMatch(s, @"^(Another target creature\b|You may tap or untap another target\b|Put an? \S+ counters? on another target creature\b|~ deals \w+ damage to another target creature\b)", I))
                {
                    string again = Regex.Replace(s, @"\banother target\b", "target", I);
                    again = Regex.Replace(again, @"^Target creature\b", "Target creature");
                    var second = ReadEffect(again);
                    if (second.Kind is not (EffectKind.Reminder or EffectKind.Note) && second.On is EffectOn.Target or EffectOn.AnyTarget)
                    {
                        second = second with { Second = true, Text = s };
                        a.Effects.Add(second);
                        prev = second;
                        continue;
                    }
                }
                // "Tap target creature. ~ deals 2 damage to that creature": the one picked.
                if (a.Effects.Any(x => x.On is EffectOn.Target or EffectOn.AnyTarget))
                    s = Regex.Replace(s, @"^(~ deals \w+ damage) to that creature$", "$1 to target creature", I);
                // "Sacrifice ~: Another target creature gains haste" (Torch Courier): the one target there is.
                if (!a.Effects.Any(x => x.On is EffectOn.Target or EffectOn.AnyTarget))
                {
                    s = Regex.Replace(s, @"^Another target creature\b", "Target creature other than ~", I);
                    s = Regex.Replace(s, @"\bon another target creature\b", "on target creature", I);       // "Put a +1/+1 counter on another target creature you control" (Benevolent Hydra)
                }
                // "You get an emblem with "You have no maximum hand size."" (Mordenkainen −10): kept by the player, shown on the table.
                var emblem = Regex.Match(s, @"^You get an emblem with [""“](.+?)[""”]?$", I);
                if (emblem.Success)
                {
                    var em = new Effect(EffectKind.Emblem, EffectOn.You, What: emblem.Groups[1].Value.Trim().TrimEnd('"', '”'), Text: s);
                    a.Effects.Add(em);
                    prev = em;
                    continue;
                }
                if (Regex.IsMatch(s, @"^Exchange your hand and (?:your )?library$", I))
                {
                    var ex = new Effect(EffectKind.ExchangeHandLibrary, EffectOn.You, Text: s);
                    a.Effects.Add(ex);
                    prev = ex;
                    continue;
                }
                if (IsNote(s))
                {
                    // "Choose target creature" (Attempted Murder): picked as it's cast; "that creature" after it is the one picked.
                    var noted = new Effect(EffectKind.Note, Regex.IsMatch(s, @"^Choose target (creature|permanent|artifact|land|planeswalker)$", I) ? EffectOn.Target : EffectOn.None, Text: s);
                    a.Effects.Add(noted);
                    if (noted.On == EffectOn.Target) prev = noted;
                    continue;
                }                                                            // before "It" becomes "~"
                // "You may discard a card. If you do, draw a card" (Haggle): the draw only when a card was discarded.
                var ifDo = Regex.Match(s, $@"^If you do, draw {Num} cards?$", I);
                if (ifDo.Success && prev?.Kind is EffectKind.Discard or EffectKind.DiscardRandom)
                {
                    var draw = new Effect(EffectKind.DrawThatMany, EffectOn.You, Number(ifDo.Groups[1].Value) ?? 1, What: "ifdone", Text: s);
                    a.Effects.Add(draw);
                    prev = draw;
                    continue;
                }
                // "You draw cards equal to the sacrificed creature's power, then you gain life equal to its toughness" (Momentous Fall).
                if (prev?.Kind == EffectKind.Chosen) s = Regex.Replace(s, @"^When you do, ", "", I);
                if (prev?.What.StartsWith("sacrificed") == true) s = Regex.Replace(s, @"\bequal to its (power|toughness)$", "equal to the sacrificed creature's $1", I);
                if (a.Effects.Any(x => x.Kind == EffectKind.Chosen)) s = Regex.Replace(s, @", where X is that creature's (power|toughness)$", ", where X is the sacrificed creature's $1", I);
                // "Destroy target creature. You gain life equal to its toughness" (Garruk): the creature just picked.
                else if (prev is { On: EffectOn.Target, Kind: EffectKind.Destroy or EffectKind.Exile or EffectKind.ToHand })
                    s = Regex.Replace(s, @"^You (gain|lose) life equal to (?:its|that creature's|that permanent's) (power|toughness|mana value)$", "You $1 life equal to the target's $2", I);
                s = Regex.Replace(s, @"^(It|They)\b", it);
                if (it == "target creature") s = Regex.Replace(s, @"^That creature\b", it);
                s = Regex.Replace(s, @"^(Tap|Untap|Sacrifice|Exile|Destroy|Regenerate) (it|them|that creature|those creatures)$", "$1 " + it, I);
                s = Regex.Replace(s, @"\bon (it|that creature)$", "on " + it, I);
                if (it == "target creature") s = Regex.Replace(s, @"^target creature gain\b", "target creature gains");
                var e = ReadEffect(s);
                a.Effects.Add(e);
                prev = e;
            }
            if (open.Length > 0) a.Effects.Add(IsNote(open) ? new Effect(EffectKind.Note, Text: open) : new Effect(EffectKind.Reminder, Text: open));       // a quote never closed
            // "Target creature you control deals damage equal to its power to any target" (Blood): that creature is picked like a cost.
            if (a.Effects.Any(x => x.What == "chosen power") && !a.Choices.Any(ch => ch.Kind == ChoiceKind.Choose))
                a.Choices.Add(new CostChoice(ChoiceKind.Choose, 1, "creature", Text: "the creature you control that deals the damage"));
        }

        private static readonly string Target = @"(~|target [^,.]+?|any target|each creature you control|each opponent|you|target player|target opponent|up to \w+ targets? [^,.]+?|enchanted creature|equipped creature)";

        /// <summary>One sentence of an effect.</summary>
        public static Effect ReadEffect(string s)
        {
            if (Regex.IsMatch(s, @"^Reveal the top card of your library and put it into your hand$", I)) return new(EffectKind.Draw, EffectOn.You, 1, What: "reveal", Text: s);

            // "If you win the flip, return ~ to its owner's hand": done only when the coin says so.
            var flip = Regex.Match(s, @"^If you (win|lose) the flip, (.+)$", I);
            if (flip.Success)
            {
                var inner = ReadEffect(char.ToUpperInvariant(flip.Groups[2].Value[0]) + flip.Groups[2].Value[1..]);
                return inner with { Cond = flip.Groups[1].Value.ToLowerInvariant(), Text = s };
            }
            // "Choose target creature. Roll X six-sided dice …" (Attempted Murder): the target, picked as it's cast.
            if (Regex.IsMatch(s, @"^Choose target (creature|permanent|artifact|land|planeswalker)$", I)) return new(EffectKind.Note, EffectOn.Target, Text: s);
            // "For each even result, put two -1/-1 counters on that creature" / "For each odd result, create …": times the dice that came up so.
            var parity = Regex.Match(s, @"^For each (even|odd) result, (.+)$", I);
            if (parity.Success)
            {
                string rest = Regex.Replace(parity.Groups[2].Value, @"\bthat creature\b", "target creature", I);
                var inner = ReadEffect(char.ToUpperInvariant(rest[0]) + rest[1..]);
                if (inner.Kind != EffectKind.Reminder) return inner with { Per = parity.Groups[1].Value.ToLowerInvariant() + " result", Text = s };
            }
            Match m;
            int N(int group) => Number(m.Groups[group].Value) ?? 1;
            s = Regex.Replace(s, @"\btarget creature, planeswalker, or battle$", "target creature or planeswalker", I);       // a battle is picked like a planeswalker
            s = Regex.Replace(s, @"^You create\b", "Create");                                    // "You create a Treasure token"
            s = Regex.Replace(s, @"^Domain — ", "");
            // "Create Boo, a legendary 1/1 red Hamster creature token with trample and haste" (Minsc & Boo): a named token, made like any other.
            s = Regex.Replace(s, @"^Create ([A-Z][\w',\- ]+?), an? (?:legendary )?(\d+/\d+ .+? creature token.*)$", "Create a $2");                                              // an ability word: the count is "basic land types among lands you control"
            s = Regex.Replace(s, @"^~ deals twice (\d+) damage\b", m2 => $"~ deals {2 * int.Parse(m2.Groups[1].Value)} damage");
            s = Regex.Replace(s, @"^(Tap|Untap) one or two target\b", "$1 up to two target", I);
            s = Regex.Replace(s, @"^Until end of turn, creatures you control have base power and toughness (\S+)$", "Creatures you control have base power and toughness $1 until end of turn", I);
            var plus = Regex.Match(s, @"^You gain (\d+) plus (\d+) life$", I);
            if (plus.Success) s = $"You gain {int.Parse(plus.Groups[1].Value) + int.Parse(plus.Groups[2].Value)} life";
            s = Regex.Replace(s, @"^(Put an? \S+ counter) on a creature you control$", "$1 on target creature you control", I);   // you pick it (Kayla's Command)
            s = Regex.Replace(s, @"\bdamage to any other target$", "damage to any target", I);   // the only target there is (Arzakon)
            // "If you control a Wizard, draw a card" (Stream of Unconsciousness): checked as it's done.
            var ifCtl = Regex.Match(s, @"^If you control an? ([A-Z]\w+|artifact|creature|enchantment|planeswalker|legendary creature|snow permanent), (.+)$");
            if (ifCtl.Success && !Regex.IsMatch(ifCtl.Groups[2].Value, @"\b(rather than|without paying)\b", I))
            {
                var inner = ReadEffect(char.ToUpperInvariant(ifCtl.Groups[2].Value[0]) + ifCtl.Groups[2].Value[1..]);
                if (inner.Kind is not (EffectKind.Reminder or EffectKind.Note)) return inner with { Cond = "control:" + ifCtl.Groups[1].Value, Text = s };
            }
            // "You get {E}{E}" (energy): counters on you.
            if ((m = Regex.Match(s, @"^You get ((?:\{E\})+)$", I)).Success)
                return new(EffectKind.Counters, EffectOn.You, m.Groups[1].Value.Length / 3, What: "Energy|you", Text: s);
            if ((m = Regex.Match(s, $@"^You get {Num} \{{E\}}$", I)).Success && Number(m.Groups[1].Value) is int en)
                return new(EffectKind.Counters, EffectOn.You, en, What: "Energy|you", Text: s);
            // "You may mill two cards" (Another Chance): milling is your choice; Undo if you'd rather not.
            s = Regex.Replace(s, @"^You may mill ", "Mill ", I);
            // "If the sacrificed creature was a Hamster, draw X cards" (Minsc & Boo, where X is its power): checked as it's done.
            var ifSac = Regex.Match(s, @"^If the sacrificed (?:creature|permanent|artifact) was an? ([A-Z]\w+|artifact|creature|token|legendary creature), (.+)$");
            if (ifSac.Success)
            {
                string rest = Regex.Replace(ifSac.Groups[2].Value, @"^(?:you )?draw X cards$", "draw cards equal to the sacrificed creature's power", I);
                var inner = ReadEffect(char.ToUpperInvariant(rest[0]) + rest[1..]);
                if (inner.Kind is not (EffectKind.Reminder or EffectKind.Note)) return inner with { Cond = "sacrificed:" + ifSac.Groups[1].Value, Text = s };
            }
            // "If you put two or more +1/+1 counters on creatures this way, draw a card" (Guinan, Ancient Advisor): counted as it's done.
            var ifPut = Regex.Match(s, $@"^If you put {Num} or more (\S+) counters on (?:creatures|permanents) this way, (.+)$", I);
            if (ifPut.Success)
            {
                string rest = ifPut.Groups[3].Value;
                var inner = ReadEffect(char.ToUpperInvariant(rest[0]) + rest[1..]);
                if (inner.Kind is not (EffectKind.Reminder or EffectKind.Note)) return inner with { Cond = "countersput:" + (Number(ifPut.Groups[1].Value) ?? 1), Text = s };
            }
            // "Until end of turn, target creature gains trample and gets +3/+3" (word order turned around).
            var untilFirst = Regex.Match(s, @"^Until end of turn, (target creature|~) gains ([a-z ,]+?) and gets ([+\-−]\w+/[+\-−]\w+)(, where X is .+)?$", I);
            if (untilFirst.Success) return ReadEffect($"{untilFirst.Groups[1].Value} gets {untilFirst.Groups[3].Value} and gains {untilFirst.Groups[2].Value} until end of turn{untilFirst.Groups[4].Value}") with { Text = s };
            // "You gain life equal to the number of Cats you control": one for each.
            var lifeCount = Regex.Match(s, @"^You gain life equal to the number of (.+)$", I);
            if (lifeCount.Success) return new(EffectKind.GainLife, EffectOn.You, 1, Text: s, Per: lifeCount.Groups[1].Value);
            // An action that only happens "if …" or "unless …" (Hydroblast's "Destroy target permanent if it's red"):
            // the table can't judge the condition, so it's yours, not done regardless.
            if (Regex.IsMatch(s, @"^(Destroy|Exile|Return|Tap|Untap|Sacrifice|Draw|You gain|You lose|Put|Create)\b.*\s(if|unless)\s", I) ||
                Regex.IsMatch(s, @"^~ deals .+\s(if|unless)\s", I))
                return new(EffectKind.Reminder, Text: s);
            // "Add {B} or {G} for each permanent destroyed this way" (Culling Ritual): one mana each, the colors asked.
            var manaEach = Regex.Match(s, @"^Add \{[WUBRGC]\} or \{[WUBRGC]\} for each (.+)$", I);
            if (manaEach.Success) return new(EffectKind.Mana, EffectOn.You, 1, Text: s, Per: manaEach.Groups[1].Value);
            // "… faces a villainous choice — They lose 5 life, or they shuffle another creature they own into their library".
            var villain = Regex.Match(s, @"^(?:(?:Each|Target) opponent )?(?:then )?faces? a villainous choice\s*[—-]\s*(.+?), or (.+)$", I);
            if (villain.Success) return new(EffectKind.Villainous, EffectOn.Opponents, What: villain.Groups[1].Value.Trim() + "||" + villain.Groups[2].Value.Trim(), Text: s);
            // "… for each Elf you control", "Draw a card for each creature you control": the amount times the count (counted as it's done).
            var per = Regex.Match(s, @"^(.+?) for each (.+)$", I);
            if (per.Success && !Regex.IsMatch(s, @"^You gain \w+ life for each creature you control$", I) && Regex.IsMatch(per.Groups[1].Value, @"^(Put|Draw|You gain|You lose|~ deals|Create|Each opponent loses|Target player loses|Target opponent loses|Target creature gets|~ gets|Creatures you control get)\b", I))
            {
                var inner = ReadEffect(per.Groups[1].Value);
                if (inner.Kind != EffectKind.Reminder) return inner with { Per = per.Groups[2].Value, Text = s };
            }
            // Counterspells: the spell is picked from the stack as this resolves; "unless its controller pays {3}" asks them.
            if ((m = Regex.Match(s, @"^Counter target ((?:[\w-]+ )*?)spell(?: with [^.]+?)?(?: unless its controller pays (\{[^}]+\}(?:\{[^}]+\})*))?$", I)).Success)
                return new(EffectKind.Counter, EffectOn.None, 1, What: m.Groups[2].Success ? "unless:" + m.Groups[2].Value : "", Text: s);
            // "If that creature would die this turn, exile it instead" (Lava Coil, Brutal Expulsion, Touch of the Void).
            if (Regex.IsMatch(s, @"^If (that creature|that creature or planeswalker|that permanent|a creature dealt damage this way|a permanent dealt damage this way|it) would die this turn, exile it instead$", I))
                return new(EffectKind.ExileIfDies, EffectOn.Target, Text: s);
            if (Regex.IsMatch(s, @"^If a creature would die this turn, exile it instead$", I))
                return new(EffectKind.ExileIfDies, EffectOn.EachCreature, Text: s);
            // "Target creature attacks / blocks this turn if able", "All creatures able to block target creature this turn do so".
            if ((m = Regex.Match(s, @"^(~|target creature)(?: you don't control)? attacks this turn if able$", I)).Success)
                return new(EffectKind.MustAttack, OnOf(m.Groups[1].Value), Text: s);
            if ((m = Regex.Match(s, @"^(~|target creature)(?: you don't control)? blocks (?:~ )?this turn if able$", I)).Success)
                return new(EffectKind.MustBlock, OnOf(m.Groups[1].Value), Text: s);
            if ((m = Regex.Match(s, @"^All creatures able to block (~|target creature) this turn do so$", I)).Success)
                return new(EffectKind.MustBlock, OnOf(m.Groups[1].Value), What: "lure", Text: s);
            // The rest of these wordings, as before: information for you, not guessed at
            // ("Counter target spell or ability", "… attacks each combat if able", "a creature or planeswalker dealt damage this way would die").
            if (Regex.IsMatch(s, @"^Counter target ", I) ||
                Regex.IsMatch(s, @"would die this turn, exile it instead$", I) ||
                Regex.IsMatch(s, @"^(Target creature|~)\b.*\b(blocks|attacks)\b.* if able$", I))
                return new(EffectKind.Note, Text: s);
            // After "Sacrifice a creature": "All creatures get -X/-X …, where X is the sacrificed creature's toughness" (Tip the Scales), "~ deals X damage to any target, where X is …" (Minsc & Boo).
            if ((m = Regex.Match(s, @"^All creatures get -X/-X until end of turn, where X is the sacrificed creature's (power|toughness)$", I)).Success)
                return new(EffectKind.Pump, EffectOn.EachCreature, What: "|sac:" + m.Groups[1].Value.ToLowerInvariant(), Text: s);
            if ((m = Regex.Match(s, @"^~ deals X damage to (any target|target [^,.]+), where X is the sacrificed creature's power$", I)).Success)
                return new(EffectKind.Damage, OnOf(m.Groups[1].Value), What: "sacrificed", Text: s);
            s = Regex.Replace(s, @",\s+where X is .+$", "", I);                    // X is asked for when it's activated
            s = Regex.Replace(s, @"^(Tap|Untap|Exile|Destroy|Return) another target\b", "$1 target", I);   // "another" target: still one you pick
            if (ReadTwoOrMore(s) is { } more) return more;
            if ((m = Regex.Match(s, $@"^(?:Each player|Target player) draws {Num} cards?$", I)).Success)
                return new(EffectKind.Draw, EffectOn.You, Number(m.Groups[1].Value) ?? 1, Text: s);
            if ((m = Regex.Match(s, $@"^Draw {Num} cards?$", I)).Success) return new(EffectKind.Draw, EffectOn.You, N(1), Text: s);
            if ((m = Regex.Match(s, $@"^You gain {Num} life$", I)).Success) return new(EffectKind.GainLife, EffectOn.You, N(1), Text: s);
            if ((m = Regex.Match(s, $@"^You lose {Num} life$", I)).Success) return new(EffectKind.LoseLife, EffectOn.You, N(1), Text: s);
            if ((m = Regex.Match(s, $@"^(?:Each opponent|Target player|Target opponent) loses {Num} life(?: and you gain {Num} life)?$", I)).Success)
                return new(EffectKind.OpponentsLoseLife, EffectOn.Opponents, N(1), What: m.Groups[2].Success ? m.Groups[2].Value : "", Text: s);
            if ((m = Regex.Match(s, $@"^Put {Num} (\S+) counters? on each of up to \w+ target (.+)$", I)).Success)
                return new(EffectKind.Counters, EffectOn.Target, N(1), What: m.Groups[2].Value, Text: s);
            if ((m = Regex.Match(s, $@"^Put {Num} (\S+) counters? on {Target}$", I)).Success)
                return new(EffectKind.Counters, OnOf(m.Groups[3].Value), N(1), What: m.Groups[2].Value, Text: s);
            s = Regex.Replace(s, @"^(Up to (one|two|three|four|five|X|\d+)|two|three|four|five|X|\d+) target (creatures?)( each)?\b", "target $3", I);       // "Up to two target creatures each get": you pick one, the rest are yours
            if ((m = Regex.Match(s, @"^(~|target [^,.]*?creature[^,.]*?|each creature you control|creatures you control|enchanted creature|equipped creature) gets? ([+\-−]\w+)/([+\-−]\w+)(?: and gains? ([^.]+?))? until end of turn$", I)).Success)
            {
                int Signed(string v) { v = v.Replace('−', '-'); int sign = v.StartsWith("-") ? -1 : 1; return (Number(v.TrimStart('+', '-')) is int k && k >= 0 ? k : 0) * sign; }
                string on = m.Groups[1].Value.StartsWith("creatures", StringComparison.OrdinalIgnoreCase) ? "each creature you control" : m.Groups[1].Value;
                return new(EffectKind.Pump, OnOf(on), What: m.Groups[4].Value, P: Signed(m.Groups[2].Value), T: Signed(m.Groups[3].Value), Text: s);
            }
            if ((m = Regex.Match(s, @"^(~|target [^,.]*?creature[^,.]*?|creatures you control|enchanted creature|equipped creature) gains? ([^.]+?) until end of turn$", I)).Success &&
                Keywords.ListOf(m.Groups[2].Value).Any())
                return new(EffectKind.GainKeywords, OnOf(m.Groups[1].Value.StartsWith("creatures", StringComparison.OrdinalIgnoreCase) ? "each creature you control" : m.Groups[1].Value),
                           What: string.Join(", ", Keywords.ListOf(m.Groups[2].Value)), Text: s);
            // "Target Goblin gains protection from white until end of turn", "Target Elf gets +1/+1 until end of turn": a creature type for a target.
            if ((m = Regex.Match(s, @"^[Tt]arget (?:(?:other|attacking|blocking|tapped|untapped) )?[A-Z][a-z]+(?: you control)? gains? ([^.]+?) until end of turn$")).Success && Keywords.ListOf(m.Groups[1].Value).Any())
                return new(EffectKind.GainKeywords, EffectOn.Target, What: string.Join(", ", Keywords.ListOf(m.Groups[1].Value)), Text: s);
            if ((m = Regex.Match(s, @"^[Tt]arget (?:(?:other|attacking|blocking|tapped|untapped) )?[A-Z][a-z]+(?: you control)? gets? ([+\-−]\w+)/([+\-−]\w+)(?: and gains? ([^.]+?))? until end of turn$")).Success)
            {
                int Signed2(string v) { v = v.Replace('−', '-'); int sign = v.StartsWith("-") ? -1 : 1; return (Number(v.TrimStart('+', '-')) is int k && k >= 0 ? k : 0) * sign; }
                return new(EffectKind.Pump, EffectOn.Target, What: m.Groups[3].Value, P: Signed2(m.Groups[1].Value), T: Signed2(m.Groups[2].Value), Text: s);
            }
            if ((m = Regex.Match(s, @"^(~|target [^,.]*?creature[^,.]*?|enchanted creature) gains? ([a-z ,]+?)$", I)).Success && Keywords.ListOf(m.Groups[2].Value).Any())
                return new(EffectKind.GainKeywords, OnOf(m.Groups[1].Value), What: string.Join(", ", Keywords.ListOf(m.Groups[2].Value)), Text: s);
            if ((m = Regex.Match(s, @"^(~|target [^,.]*?creature[^,.]*?|enchanted creature) can't be blocked this turn$", I)).Success)
                return new(EffectKind.GainKeywords, OnOf(m.Groups[1].Value), What: "Can't be blocked", Text: s);
            if ((m = Regex.Match(s, @"^(~|target [^,.]*?creatures?[^,.]*?) can't block this turn$", I)).Success)
                return new(EffectKind.GainKeywords, OnOf(m.Groups[1].Value), What: "Can't block", Text: s);
            if ((m = Regex.Match(s, @"^(~|target [^,.]*?creatures?[^,.]*?) can't attack or block this turn$", I)).Success)
                return new(EffectKind.GainKeywords, OnOf(m.Groups[1].Value), What: "Can't attack, Can't block", Text: s);
            if ((m = Regex.Match(s, @"^(~|target [^,.]*?creatures?[^,.]*?) can't attack this turn$", I)).Success)
                return new(EffectKind.GainKeywords, OnOf(m.Groups[1].Value), What: "Can't attack", Text: s);
            if ((m = Regex.Match(s, @"^(target [^,.]*?creature[^,.]*?) can't block ~ this turn$", I)).Success)
                return new(EffectKind.GainKeywords, OnOf(m.Groups[1].Value), What: "Can't block", Text: s);
            if ((m = Regex.Match(s, @"^(~|target [^,.]*?creature[^,.]*?) loses ([a-z ,]+?) until end of turn$", I)).Success && Keywords.ListOf(m.Groups[2].Value).Any())
                return new(EffectKind.GainKeywords, OnOf(m.Groups[1].Value), What: string.Join(", ", Keywords.ListOf(m.Groups[2].Value).Select(k => "-" + k)), Text: s);
            if ((m = Regex.Match(s, @"^Permanents you control gain ([a-z ,]+?) until end of turn$", I)).Success && Keywords.ListOf(m.Groups[1].Value).Any())
                return new(EffectKind.GainKeywords, EffectOn.EachYours, What: string.Join(", ", Keywords.ListOf(m.Groups[1].Value)) + "|permanents", Text: s);
            if (Regex.IsMatch(s, @"^You lose half your life, rounded up$", I)) return new(EffectKind.LoseLife, EffectOn.You, What: "half", Text: s);
            if ((m = Regex.Match(s, @"^You lose life equal to the target's (power|toughness|mana value)$", I)).Success)
                return new(EffectKind.LoseLife, EffectOn.You, What: "target:" + m.Groups[1].Value.ToLowerInvariant(), Text: s);
            if ((m = Regex.Match(s, @"^You gain life equal to the target's (power|toughness|mana value)$", I)).Success)
                return new(EffectKind.GainLife, EffectOn.You, What: "target:" + m.Groups[1].Value.ToLowerInvariant(), Text: s);
            if ((m = Regex.Match(s, @"^(~|target creature) must be blocked this turn if able$", I)).Success)
                return new(EffectKind.MustBlock, OnOf(m.Groups[1].Value), What: "blocked", Text: s);
            if ((m = Regex.Match(s, @"^Regenerate (~|target [^,.]+|enchanted creature|equipped creature)$", I)).Success)
                return new(EffectKind.Regenerate, OnOf(m.Groups[1].Value), Text: s);
            if ((m = Regex.Match(s, $@"^Target (?:player|opponent) mills {Num} cards?$", I)).Success) return new(EffectKind.Mill, EffectOn.Player, N(1), Text: s);
            if ((m = Regex.Match(s, $@"^Each (player|opponent) mills {Num} cards?$", I)).Success)
                return new(EffectKind.Mill, EffectOn.You, N(2), What: m.Groups[1].Value.Equals("player", StringComparison.OrdinalIgnoreCase) ? "each" : "others", Text: s);
            if ((m = Regex.Match(s, $@"^(?:You )?mill {Num} cards?$", I)).Success) return new(EffectKind.Mill, EffectOn.You, N(1), Text: s);
            if (Regex.IsMatch(s, @"^Mill a card$", I)) return new(EffectKind.Mill, EffectOn.You, 1, Text: s);
            if ((m = Regex.Match(s, $@"^Scry {Num}$", I)).Success) return new(EffectKind.Scry, EffectOn.You, N(1), Text: s);
            if ((m = Regex.Match(s, $@"^Surveil {Num}$", I)).Success) return new(EffectKind.Surveil, EffectOn.You, N(1), Text: s);
            if ((m = Regex.Match(s, $@"^(?:Look at|Reveal) the top {Num} cards? of target (?:player|opponent)'s library", I)).Success) return new(EffectKind.LookTop, EffectOn.Player, N(1), Text: s);
            if (Regex.IsMatch(s, @"^(?:Look at|Reveal) the top card of target (?:player|opponent)'s library", I)) return new(EffectKind.LookTop, EffectOn.Player, 1, Text: s);
            if ((m = Regex.Match(s, $@"^(?:Look at|Reveal) the top {Num} cards? of your library", I)).Success) return new(EffectKind.LookTop, EffectOn.You, N(1), Text: s);
            if (Regex.IsMatch(s, @"^(?:Look at|Reveal) the top card of your library", I)) return new(EffectKind.LookTop, EffectOn.You, 1, Text: s);
            if ((m = Regex.Match(s, $@"^Exile the top {Num} cards? of your library", I)).Success) return new(EffectKind.ExileTop, EffectOn.You, N(1), Text: s);
            if (Regex.IsMatch(s, @"^Exile the top card of your library", I)) return new(EffectKind.ExileTop, EffectOn.You, 1, Text: s);
            if (Regex.IsMatch(s, @"^Search your library for", I)) return new(EffectKind.Search, EffectOn.You, Text: s);
            if (Regex.IsMatch(s, @"^Investigate$", I)) return new(EffectKind.Token, EffectOn.You, 1, Token: new TokenSpec("", "", "", "Clue", false, ""), Text: s);
            // "Double the number of each kind of counter on target creature" (Ferrafor).
            if ((m = Regex.Match(s, @"^Double the number of each kind of counter on (~|target [^,.]+)$", I)).Success)
                return new(EffectKind.Counters, OnOf(m.Groups[1].Value), What: "double", Text: s);
            // "Double the number of +1/+1 counters on each creature you control" (Bristly Bill).
            if ((m = Regex.Match(s, @"^Double the number of (\S+) counters on (each creature you control|~|target [^,.]+)$", I)).Success)
                return new(EffectKind.Counters, m.Groups[2].Value.StartsWith("each", StringComparison.OrdinalIgnoreCase) ? EffectOn.EachYours : OnOf(m.Groups[2].Value),
                           What: "double:" + m.Groups[1].Value, Text: s);
            // "Support N": a +1/+1 counter on each of up to N (other) target creatures, picked in a window.
            if ((m = Regex.Match(s, $@"^Support {Num}$", I)).Success)
                return new(EffectKind.Counters, EffectOn.Target, 1, What: $"multi:{Number(m.Groups[1].Value) ?? 1}|+1/+1",
                           Text: $"Put a +1/+1 counter on each of up to {m.Groups[1].Value} target creatures");
            // "Target creature you control deals damage equal to its power to any target" (Blood): the creature is chosen as it's cast.
            if (Regex.IsMatch(s, @"^Target creature you control deals damage equal to its power to any target$", I))
                return new(EffectKind.Damage, EffectOn.AnyTarget, What: "chosen power", Text: s);
            // "Destroy each nonland permanent with mana value equal to the number of charge counters on ~" (Ratchet Bomb).
            if ((m = Regex.Match(s, @"^Destroy each (.+?) with mana value equal to the number of (\S+) counters on ~$", I)).Success)
                return new(EffectKind.DestroyByCounters, EffectOn.None, What: $"{FilterFor(m.Groups[1].Value)}|{m.Groups[2].Value}", Text: s);
            // Animating one: "Until end of turn, target land becomes a 3/3 creature that's still a land" (Lifespark Spellbomb),
            // "… target noncreature artifact you control becomes a 4/4 artifact creature" (Tough Cookie),
            // "Target noncreature artifact becomes an artifact creature with power and toughness each equal to its mana value until end of turn" (Karn's Touch).
            if ((m = Regex.Match(s, @"^(?:Until end of turn, )?(target [^,.]+?) becomes an? (\d+)/(\d+) ([\w ]*?)creature(?: that's still an? \w+)?( until end of turn)?$", I)).Success)
                return new(EffectKind.Animate, EffectOn.Target, What: $"1|{m.Groups[2].Value}/{m.Groups[3].Value}|{m.Groups[4].Value.Replace("artifact", "").Trim()}|{(s.StartsWith("Until end of turn", StringComparison.OrdinalIgnoreCase) || m.Groups[5].Success ? "eot" : "forever")}", Text: s);
            if ((m = Regex.Match(s, @"^(?:Until end of turn, )?(target [^,.]+?) becomes an? ([\w ]*?)creature with power and toughness each equal to its mana value( until end of turn)?$", I)).Success)
                return new(EffectKind.Animate, EffectOn.Target, What: $"1|mv/mv|{m.Groups[2].Value.Replace("artifact", "").Trim()}|{(s.StartsWith("Until end of turn", StringComparison.OrdinalIgnoreCase) || m.Groups[3].Success ? "eot" : "forever")}", Text: s);
            // Life from what was just sacrificed, picked or shown: "You gain life equal to that creature's toughness" (Consuming Vapors),
            // "You gain life equal to its power" (Consume), "You lose life equal to that card's mana value" (Reanimate).
            if ((m = Regex.Match(s, @"^You (gain|lose) life equal to (?:that creature's|that card's|its) (power|toughness|mana value)$", I)).Success)
                return new(m.Groups[1].Value.Equals("gain", StringComparison.OrdinalIgnoreCase) ? EffectKind.GainLife : EffectKind.LoseLife, EffectOn.You,
                           What: "that:" + m.Groups[2].Value.ToLowerInvariant(), Text: s);
            // "Return ~ and another target creature to their owners' hands" (Coastal Wizard).
            if (Regex.IsMatch(s, @"^Return ~ and another target creature to their owners' hands$", I))
                return new(EffectKind.ToHand, EffectOn.Target, What: "and self", Text: s);
            // "Create a token that's a copy of it(, except it's a 4/4 black Zombie)": the card just picked or exiled (The Scarab God).
            if ((m = Regex.Match(s, @"^Create a token that's a copy of (?:it|that card)(?:, except it's an? (\d+)/(\d+) ([\w ]+?))?$", I)).Success)
                return new(EffectKind.CopyToken, EffectOn.None, What: m.Groups[1].Success ? $"picked|{m.Groups[1].Value}/{m.Groups[2].Value}|{m.Groups[3].Value}" : "picked", Text: s);
            // "Reveal cards from the top of your library until you reveal X land cards" (Open the Way): with the next sentence.
            if ((m = Regex.Match(s, $@"^Reveal cards from the top of your library until you reveal {Num} land cards$", I)).Success)
                return new(EffectKind.RevealLands, EffectOn.You, Number(m.Groups[1].Value) ?? 1, Text: s);
            // "Create a Monster Role token attached to ~" (Faunsbane Troll), "… attached to target creature you control": made already on it.
            var role = Regex.Match(s, @"^Create an? ([A-Z][\w'-]+(?: [A-Z][\w'-]+)?) Role token attached to (~|it|(?:up to one )?target creature(?: you control)?)$", I);
            if (role.Success)
                return new(EffectKind.Token, role.Groups[2].Value.Contains("target", StringComparison.OrdinalIgnoreCase) ? EffectOn.Target : EffectOn.Self, 1,
                           What: "attach", Token: new TokenSpec("", "", "", role.Groups[1].Value + " Role", false, ""), Text: s);
            if ((m = Regex.Match(Regex.Replace(s, @" (tokens?) named [^,]+?(?= with |$)", " $1", I), $@"^Create {Num} (.+?) tokens?(?: with (.+))?$", I)).Success && ReadToken(m.Groups[2].Value, m.Groups[3].Value) is { } spec)
                return new(EffectKind.Token, EffectOn.You, N(1), Token: spec, Text: s);
            if ((m = Regex.Match(s, $@"^~ deals {Num} damage to each creature and each player$", I)).Success)
                return new(EffectKind.Damage, EffectOn.Everything, N(1), Text: s);
            if ((m = Regex.Match(s, $@"^~ deals {Num} damage to {Target}$", I)).Success)
                return new(EffectKind.Damage, OnOf(m.Groups[2].Value), N(1), Text: s);
            if ((m = Regex.Match(s, @"^You may tap or untap (target .+)$", I)).Success) return new(EffectKind.Tap, EffectOn.Target, What: "toggle", Text: s);
            if ((m = Regex.Match(s, @"^(Tap|Untap) (target [^.]+)$", I)).Success)
                return new(m.Groups[1].Value.Equals("Tap", StringComparison.OrdinalIgnoreCase) ? EffectKind.Tap : EffectKind.Untap, EffectOn.Target, Text: s);
            if ((m = Regex.Match(s, $@"^(Tap|Untap) {Target}$", I)).Success)
                return new(m.Groups[1].Value.Equals("Tap", StringComparison.OrdinalIgnoreCase) ? EffectKind.Tap : EffectKind.Untap, OnOf(m.Groups[2].Value), Text: s);
            if ((m = Regex.Match(s, @"^Return ~ from your graveyard to (your hand|the battlefield)( tapped)?$", I)).Success)
                return new(EffectKind.ReturnSelf, EffectOn.Self, What: (m.Groups[1].Value.Contains("hand") ? "Hand" : "Battlefield") + (m.Groups[2].Success ? " tapped" : ""), Text: s);
            if (Regex.IsMatch(s, @"\bcards?\b[^.]*? from (?:(?:a|your|a single|target player's|an opponent's) graveyard|graveyards)\b", I) &&
                Regex.IsMatch(s, @"^(Return|Exile|Put|Choose) (up to \w+ |any number of |X |\w+ )?target", I))
                return new(EffectKind.FromGraveyard, EffectOn.You, Text: s);
            if ((m = Regex.Match(s, $@"^Return {Target} to (?:its|their) owners?'s?'? hands?$", I)).Success)
                return new(EffectKind.ToHand, OnOf(m.Groups[1].Value), Text: s);
            if (Regex.IsMatch(s, @"^Sacrifice ~$", I)) return new(EffectKind.Sacrifice, EffectOn.Self, Text: s);
            if (Regex.IsMatch(s, @"^Exile ~$", I)) return new(EffectKind.Exile, EffectOn.Self, Text: s);
            if (Regex.IsMatch(s, @"^Exile ~, then return it to the battlefield transformed", I)) return new(EffectKind.Transform, EffectOn.Self, Text: s);
            if ((m = Regex.Match(s, @"^Destroy (target [^.]+)$", I)).Success && !s.Contains(" can't ")) return new(EffectKind.Destroy, EffectOn.Target, Text: s);
            if (Regex.IsMatch(s, @"^Exile (enchanted|equipped) creature$", I)) return new(EffectKind.Exile, EffectOn.Enchanted, Text: s);
            if ((m = Regex.Match(s, @"^Exile (target [^,.]+)$", I)).Success && !s.Contains("graveyard")) return new(EffectKind.Exile, EffectOn.Target, Text: s);
            if (Regex.IsMatch(s, @"^Transform ~$", I)) return new(EffectKind.Transform, EffectOn.Self, Text: s);
            if ((m = Regex.Match(s, @"^(Destroy|Exile) all (.+?)$", I)).Success && !s.Contains("graveyard") && !s.Contains("can't") && !s.Contains(" or all ", StringComparison.OrdinalIgnoreCase))       // "Destroy all lands or all creatures": your choice
                return new(m.Groups[1].Value.Equals("Destroy", StringComparison.OrdinalIgnoreCase) ? EffectKind.DestroyAll : EffectKind.ExileAll, EffectOn.None,
                           What: AllFilter(m.Groups[2].Value), Text: s);
            if ((m = Regex.Match(s, @"^Return all (.+?) to their owners' hands$", I)).Success)
                return new(EffectKind.BounceAll, EffectOn.None, What: AllFilter(m.Groups[1].Value), Text: s);
            if (Regex.IsMatch(s, @"^Proliferate$", I)) return new(EffectKind.Proliferate, EffectOn.You, Text: s);
            if (Regex.IsMatch(s, @"^(?:Then )?shuffle(?: your library)?$", I)) return new(EffectKind.Shuffle, EffectOn.You, Text: s);
            if ((m = Regex.Match(s, $@"^(?:then )?discard {Num} cards?$", I)).Success) return new(EffectKind.Discard, EffectOn.You, N(1), Text: s);
            if (Regex.IsMatch(s, @"^Discard your hand$", I)) return new(EffectKind.DiscardHand, EffectOn.You, Text: s);
            if ((m = Regex.Match(s, @"^You get ((?:\{E\})+)$", I)).Success) return new(EffectKind.Energy, EffectOn.You, m.Groups[1].Value.Length / 3, Text: s);
            if ((m = Regex.Match(s, $@"^Monstrosity {Num}$", I)).Success) return new(EffectKind.Monstrosity, EffectOn.Self, N(1), Text: s);
            if ((m = Regex.Match(s, $@"^Adapt {Num}$", I)).Success) return new(EffectKind.Adapt, EffectOn.Self, N(1), Text: s);
            if ((m = Regex.Match(s, @"^Level (\d+)$", I)).Success) return new(EffectKind.SetCounter, EffectOn.Self, int.Parse(m.Groups[1].Value), What: "Level", Text: s);
            if (Regex.IsMatch(s, @"^Flip a coin$", I)) return new(EffectKind.Coin, Text: s);
            if ((m = Regex.Match(s, @"^Roll (?:a|an) (?:(\w+)-sided die|d(\d+))$", I)).Success)
                return new(EffectKind.Die, N: m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : Number(m.Groups[1].Value) ?? 6, Text: s);
            if ((m = Regex.Match(s, $@"^Roll {Num} (\w+)-sided dice$", I)).Success)
                return new(EffectKind.Die, N: Number(m.Groups[2].Value) ?? 6, What: m.Groups[1].Value.ToLowerInvariant() == "x" ? "x" : (Number(m.Groups[1].Value) ?? 1).ToString(), Text: s);
            if ((m = Regex.Match(s, @"^(Reveal|Exile) cards from the top of your library until you (?:reveal|exile) an? ([\w -]+?) card$", I)).Success)
                return new(EffectKind.RevealUntil, EffectOn.You, What: m.Groups[2].Value + (m.Groups[1].Value.Equals("Exile", StringComparison.OrdinalIgnoreCase) ? "|exile" : ""), Text: s);
            if ((m = Regex.Match(s, $@"^Exile ~ with {Num} (\w+) counters? on (?:it|~|target creature)$", I)).Success)
                return new(EffectKind.ExileWithCounters, EffectOn.Self, Number(m.Groups[1].Value) ?? 1, What: m.Groups[2].Value.ToLowerInvariant(), Text: s);
            if (Regex.IsMatch(s, @"^(?:Target creature's owner|The owner of target [^,.]+?|Target [^,.]+?'s owner) puts it on (?:their|his or her) choice of the top or bottom of (?:their|his or her) library$", I))
                return new(EffectKind.ToLibraryTop, EffectOn.Target, What: "choice", Text: s);
            if (Regex.IsMatch(s, @"\bat the beginning of the next end step$", I) && Regex.IsMatch(s, @"^(Sacrifice|Exile|Return|Destroy)\b", I))
                return new(EffectKind.AtNextEndStep, Text: s);
            if (Regex.IsMatch(s, @"^Add ", I)) return new(EffectKind.Mana, EffectOn.You, Text: s);
            if ((m = Regex.Match(s, @"^All creatures get ([+\-−]\w+)/([+\-−]\w+) until end of turn$", I)).Success)
            {
                int Sg(string v) { v = v.Replace('−', '-'); int sign = v.StartsWith("-") ? -1 : 1; return (Number(v.TrimStart('+', '-')) is int k && k >= 0 ? k : 0) * sign; }
                return new(EffectKind.Pump, EffectOn.EachCreature, P: Sg(m.Groups[1].Value), T: Sg(m.Groups[2].Value), Text: s);
            }
            if ((m = Regex.Match(s, $@"^~ deals {Num} damage to each creature( with flying| without flying)?( and each player)?$", I)).Success)
                return new(EffectKind.Damage, EffectOn.EachCreature, N(1),
                           What: (m.Groups[2].Value.Trim().StartsWith("without") ? "-flying" : m.Groups[2].Success ? "flying" : "") + (m.Groups[3].Success ? "+players" : ""), Text: s);
            if (Regex.IsMatch(s, @"^(~ deals \w+ damage to each creature your opponents control|Creatures your opponents control (get|can't|gain|lose)|Each creature your opponents control)", I))
                return new(EffectKind.Opponents, EffectOn.Opponents, Text: s);
            if ((m = Regex.Match(s, $@"^(?:then )?draws? {Num} cards?$", I)).Success) return new(EffectKind.Draw, EffectOn.You, N(1), Text: s);
            if ((m = Regex.Match(s, $@"^(?:then )?discards? {Num} cards?$", I)).Success) return new(EffectKind.Discard, EffectOn.You, N(1), Text: s);
            if ((m = Regex.Match(s, $@"^You may discard {Num} cards?$", I)).Success) return new(EffectKind.Discard, EffectOn.You, N(1), Text: s);
            if ((m = Regex.Match(s, $@"^If you do, draw {Num} cards?$", I)).Success) return new(EffectKind.Draw, EffectOn.You, N(1), Text: s);
            if ((m = Regex.Match(s, $@"^You gain {Num} life for each creature you control$", I)).Success) return new(EffectKind.GainLife, EffectOn.You, N(1), What: "per creature", Text: s);
            if (Regex.IsMatch(s, @"^Discard all the cards in your hand$", I)) return new(EffectKind.DiscardHand, EffectOn.You, Text: s);
            if (Regex.IsMatch(s, @"^Destroy ~$", I)) return new(EffectKind.Destroy, EffectOn.Self, Text: s);
            if (Regex.IsMatch(s, @"^Shuffle ~ into its owner's library$", I)) return new(EffectKind.ShuffleIn, EffectOn.Self, Text: s);
            if (Regex.IsMatch(s, @"^Exile all graveyards$", I)) return new(EffectKind.ExileGraveyards, EffectOn.You, Text: s);
            if (Regex.IsMatch(s, @"^Exile all opponents' graveyards$", I)) return new(EffectKind.ExileGraveyards, EffectOn.Opponents, What: "others", Text: s);
            if ((m = Regex.Match(s, $@"^Flip {Num} coins$", I)).Success) return new(EffectKind.Coin, N: Number(m.Groups[1].Value) ?? 1, What: "many", Text: s);
            if ((m = Regex.Match(s, $@"^~ deals {Num} damage to each opponent and each creature they control$", I)).Success)
                return new(EffectKind.Damage, EffectOn.Opponents, Number(m.Groups[1].Value) ?? 1, What: "opponents+creatures", Text: s);
            if ((m = Regex.Match(s, @"^(?:Then )?(?:you may )?put (a|one|two|\d+) cards? from your hand on the bottom of your library(?: in any order)?$", I)).Success)
                return new(EffectKind.PutBack, EffectOn.You, Number(m.Groups[1].Value) ?? 1, What: "bottom", Text: s);
            if ((m = Regex.Match(s, $@"^Destroy each nonland permanent with mana value {Num} or less$", I)).Success)
                return new(EffectKind.DestroyAll, EffectOn.None, What: $"nonland|mv<={(Number(m.Groups[1].Value) is int mv && mv >= 0 ? mv : 0)}", Text: s);
            if ((m = Regex.Match(s, @"^(~|target creature(?: you control)?) explores(?: again)?$", I)).Success)
                return new(EffectKind.Explore, m.Groups[1].Value == "~" ? EffectOn.Self : EffectOn.Target, Text: s);
            if ((m = Regex.Match(s, $@"^~ deals {Num} damage to that (creature|land|permanent|artifact|enchantment|planeswalker)'s controller$", I)).Success)
                return new(EffectKind.Damage, EffectOn.Target, Number(m.Groups[1].Value) ?? 1, What: "controller", Text: s);
            if ((m = Regex.Match(s, $@"^~ deals {Num} damage to each player$", I)).Success)
                return new(EffectKind.Damage, EffectOn.You, Number(m.Groups[1].Value) ?? 1, What: "each player", Text: s);
            if (Regex.IsMatch(s, @"^Put target [^,.]+ on the bottom of its owner's library$", I)) return new(EffectKind.ToLibraryTop, EffectOn.Target, What: "bottom", Text: s);
            if ((m = Regex.Match(s, $@"^Put {Num} (\S+) counters? on each creature target player controls$", I)).Success)
                return new(EffectKind.Counters, EffectOn.Player, Number(m.Groups[1].Value) ?? 1, What: m.Groups[2].Value + "|player", Text: s);
            if ((m = Regex.Match(s, $@"^Remove {Num} (\w+) counters? from ~$", I)).Success)
                return new(EffectKind.Counters, EffectOn.Self, Number(m.Groups[1].Value) ?? 1, What: m.Groups[2].Value.ToLowerInvariant() + "|remove", Text: s);
            // "Destroy target creature. That creature's controller creates a 3/3 green Frog Lizard creature token" (Rapid Hybridization).
            var theyMake = Regex.Match(s, @"^(?:(?:That creature's|target creature's|Its|That permanent's) controller|That player) creates (.+)$", I);
            // Sarkhan the Mad's 0: "Reveal the top card of your library and put it into your hand" (shown to the table), then the damage to himself.
            if (Regex.IsMatch(s, @"^~ deals damage to (?:himself|herself|itself) equal to that card's mana value$", I)) return new(EffectKind.Damage, EffectOn.Self, What: "revealedmv", Text: s);
            // Sarkhan the Mad's −4: "Each Dragon creature you control deals damage equal to its power to target player or planeswalker".
            if ((m = Regex.Match(s, @"^Each (\w+) creature you control deals damage equal to its power to (?:target player or planeswalker|any target)$", I)).Success)
                return new(EffectKind.Damage, EffectOn.AnyTarget, What: "eachpower:" + m.Groups[1].Value, Text: s);
            if (theyMake.Success && ReadEffect("Create " + theyMake.Groups[1].Value) is { Kind: EffectKind.Token } made)
                return made with { On = EffectOn.Target, What = "controller", Text = s };
            if ((m = Regex.Match(s, @"^Return all ([\w ,]+?) cards from your graveyard to your hand$", I)).Success)
                return new(EffectKind.ReturnAllFromGraveyard, EffectOn.You, What: FilterFor(m.Groups[1].Value) + "|hand", Text: s);
            if (Regex.IsMatch(s, @"^(?:Target creature's|target creature's) controller sacrifices it$", I)) return new(EffectKind.Sacrifice, EffectOn.Target, Text: s);
            if ((m = Regex.Match(s, $@"^Put {Num} (\S+) counters? on each creature$", I)).Success)
                return new(EffectKind.Counters, EffectOn.EachCreature, Number(m.Groups[1].Value) ?? 1, What: m.Groups[2].Value, Text: s);
            if (Regex.IsMatch(s, @"^Create a token that's a copy of target [^,.]+, except it isn't legendary$", I)) return new(EffectKind.CopyToken, EffectOn.Target, What: "notlegendary", Text: s);
            if ((m = Regex.Match(s, $@"^~ deals {Num} damage to each creature target (?:opponent|player) controls$", I)).Success)
                return new(EffectKind.Damage, EffectOn.Opponents, Number(m.Groups[1].Value) ?? 1, What: "opponents:creatures", Text: s);
            if ((m = Regex.Match(s, $@"^~ deals {Num} damage to each creature and planeswalker (?:you don't control|your opponents control)$", I)).Success)
                return new(EffectKind.Damage, EffectOn.Opponents, Number(m.Groups[1].Value) ?? 1, What: "opponents:creatures+walkers", Text: s);
            if ((m = Regex.Match(s, $@"^~ deals {Num} damage to each other creature with flying$", I)).Success)
                return new(EffectKind.Damage, EffectOn.EachCreature, Number(m.Groups[1].Value) ?? 1, What: "flying", Other: true, Text: s);
            if ((m = Regex.Match(s, @"^([A-Z]\w+?)(?:es|s) you control get ([+\-−]\w+)/([+\-−]\w+) until end of turn$")).Success && m.Groups[1].Value != "Creatur")
            {
                int Sd(string v) { v = v.Replace('−', '-'); int sign = v.StartsWith("-") ? -1 : 1; return (Number(v.TrimStart('+', '-')) is int k && k >= 0 ? k : 0) * sign; }
                string kind = m.Groups[1].Value == "Elv" ? "Elf" : m.Groups[1].Value;
                return new(EffectKind.Pump, EffectOn.EachYours, What: "|type:" + kind, P: Sd(m.Groups[2].Value), T: Sd(m.Groups[3].Value), Text: s);
            }
            if (Regex.IsMatch(s, @"^Double ~'s power and toughness until end of turn$", I)) return new(EffectKind.Pump, EffectOn.Self, What: "|double", Text: s);
            if ((m = Regex.Match(s, $@"^Return {Num} cards at random from your graveyard to your hand$", I)).Success)
                return new(EffectKind.ReturnAllFromGraveyard, EffectOn.You, Number(m.Groups[1].Value) ?? 1, What: "card|hand|random", Text: s);
            if (Regex.IsMatch(s, @"^Exile the top card of each player's library$", I)) return new(EffectKind.ExileTop, EffectOn.You, 1, What: "each", Text: s);
            if (Regex.IsMatch(s, @"^~'s owner shuffles it into their library$", I)) return new(EffectKind.ShuffleIn, EffectOn.Self, Text: s);
            if (Regex.IsMatch(s, @"^Shuffle (enchanted|equipped) creature into its owner's library$", I)) return new(EffectKind.ShuffleIn, EffectOn.Enchanted, Text: s);
            if (Regex.IsMatch(s, @"^Creatures target player controls attack this turn if able$", I)) return new(EffectKind.MustAttack, EffectOn.Player, Text: s);
            if (Regex.IsMatch(s, @"^Put ~ into its owner's library third from the top$", I)) return new(EffectKind.ToLibraryTop, EffectOn.Self, 2, What: "beneath", Text: s);
            if (Regex.IsMatch(s, @"^Each creature deals damage to itself equal to its power$", I)) return new(EffectKind.Damage, EffectOn.EachCreature, What: "own power", Text: s);
            if (Regex.IsMatch(s, @"^(?:Two|2) target players exchange life totals$", I)) return new(EffectKind.LoseLife, EffectOn.Player, What: "players:2|exchange", Text: s);
            if (Regex.IsMatch(s, @"^Draw cards equal to the number of cards in target opponent's hand$", I)) return new(EffectKind.Draw, EffectOn.You, What: "their hand", Text: s);
            if ((m = Regex.Match(s, @"^Destroy up to one (target .+)$", I)).Success && !s.Contains("graveyard")) return new(EffectKind.Destroy, EffectOn.Target, Text: s);
            // "Any number of target players each discard a card" (Ral Zarek, Guest Lecturer): the players ticked; "Two target players each …".
            if ((m = Regex.Match(s, $@"^(Any number of|Up to (?:two|three|four)|Two|Three) target players each discards? {Num} cards?$", I)).Success)
                return new(EffectKind.Discard, EffectOn.Player, Number(m.Groups[2].Value) ?? 1, What: "players:" + PlayerCount(m.Groups[1].Value), Text: s);
            // "Target opponent skips their next X turns, where X is the number of coins that came up heads" (Ral's −7),
            // "Target player skips their next turn", "You skip your next two turns".
            if ((m = Regex.Match(s, $@"^(Target opponent|Target player|You|Each opponent) skips? (?:their|your) next (?:{Num} )?turns?(, where X is the number of coins that came up heads)?$", I)).Success)
                return new(EffectKind.SkipTurns, m.Groups[1].Value.StartsWith("You", StringComparison.OrdinalIgnoreCase) ? EffectOn.You
                                               : m.Groups[1].Value.StartsWith("Each", StringComparison.OrdinalIgnoreCase) ? EffectOn.Opponents : EffectOn.Player,
                           m.Groups[3].Success ? -1 : m.Groups[2].Success ? Number(m.Groups[2].Value) ?? 1 : 1,
                           What: m.Groups[3].Success ? "heads" : m.Groups[1].Value.Equals("Target opponent", StringComparison.OrdinalIgnoreCase) ? "opponent" : "", Text: s);
            // "Target player discards two cards" (Bog Down), "Each opponent discards a card": that player picks them.
            if ((m = Regex.Match(s, $@"^(Target player|Target opponent|Each opponent) discards {Num} cards?$", I)).Success)
                return new(EffectKind.Discard, m.Groups[1].Value.StartsWith("Each", StringComparison.OrdinalIgnoreCase) ? EffectOn.Opponents : EffectOn.Player,
                           Number(m.Groups[2].Value) ?? 1, Text: s);
            if ((m = Regex.Match(s, $@"^Remove {Num} (\S+) counters? from (target [^,.]+)$", I)).Success)
                return new(EffectKind.Counters, EffectOn.Target, Number(m.Groups[1].Value) ?? 1, What: m.Groups[2].Value + "|remove", Text: s);
            if (Regex.IsMatch(s, @"^Creatures you control can't be blocked this turn$", I)) return new(EffectKind.GainKeywords, EffectOn.EachYours, What: "Can't be blocked", Text: s);
            if (Regex.IsMatch(s, @"^Creatures can't be blocked this turn$", I)) return new(EffectKind.GainKeywords, EffectOn.EachCreature, What: "Can't be blocked", Text: s);
            if ((m = Regex.Match(s, $@"^Your life total becomes {Num}$", I)).Success) return new(EffectKind.LoseLife, EffectOn.You, Number(m.Groups[1].Value) ?? 0, What: "become", Text: s);
            if (Regex.IsMatch(s, @"^Draw cards equal to the number of cards in your hand$", I)) return new(EffectKind.Draw, EffectOn.You, What: "my hand", Text: s);
            if ((m = Regex.Match(s, @"^You gain life equal to (target creature)'s (power|toughness)$", I)).Success)
                return new(EffectKind.GainLife, EffectOn.Target, What: "target:" + m.Groups[2].Value.ToLowerInvariant(), Text: s);
            if (Regex.IsMatch(s, @"^Put all creatures on the bottom of their owners' libraries$", I)) return new(EffectKind.BounceAll, EffectOn.None, What: "creature|bottom", Text: s);
            if (Regex.IsMatch(s, @"^Return the top creature card of your graveyard to the battlefield$", I)) return new(EffectKind.ReturnAllFromGraveyard, EffectOn.You, 1, What: "creature|top", Text: s);
            if (Regex.IsMatch(s, @"^Turn target face-down creature face up$", I)) return new(EffectKind.FaceDown, EffectOn.Target, What: "up", Text: s);
            if (Regex.IsMatch(s, @"^Exile all creature cards from target player's graveyard$", I)) return new(EffectKind.ExileGraveyards, EffectOn.Player, What: "creature", Text: s);
            if (Regex.IsMatch(s, @"^(?:Target|target) creature's owner shuffles it into their library$", I)) return new(EffectKind.ShuffleIn, EffectOn.Target, Text: s);
            // "Exile any number of target players' graveyards" (Stonespeaker Crystal): you, them, or both, picked as it's done.
            if (Regex.IsMatch(s, @"^Exile any number of target players' graveyards$", I)) return new(EffectKind.ExileGraveyards, EffectOn.Player, What: "any", Text: s);
            // "Put a +1/+1 counter on each Vampire you control" (Edgar Markov), "each other Elf", "each attacking creature you control" (Drana).
            if ((m = Regex.Match(s, $@"^Put {Num} (\S+) counters? on each (other )?(attacking )?([A-Z]\w*?|creature)s? you control$", I)).Success &&
                (m.Groups[3].Success || m.Groups[4].Success || !m.Groups[5].Value.Equals("creature", StringComparison.OrdinalIgnoreCase)) &&
                !Regex.IsMatch(m.Groups[5].Value, @"^(planeswalker|permanent|artifact|land)$", I))
            {
                string kindWord = m.Groups[5].Value.Equals("creature", StringComparison.OrdinalIgnoreCase) ? "" : m.Groups[5].Value;
                return new(EffectKind.Counters, EffectOn.EachYours, Number(m.Groups[1].Value) ?? 1,
                           What: m.Groups[2].Value + "|type:" + kindWord + (m.Groups[3].Success ? "|other" : "") + (m.Groups[4].Success ? "|attacking" : ""), Text: s);
            }
            if ((m = Regex.Match(s, $@"^Put {Num} (\S+) counters? on each creature you control that entered this turn$", I)).Success)
                return new(EffectKind.Counters, EffectOn.EachYours, Number(m.Groups[1].Value) ?? 1, What: m.Groups[2].Value + "|entered", Text: s);
            if ((m = Regex.Match(s, $@"^(?:Then )?discard {Num} of them$", I)).Success) return new(EffectKind.Discard, EffectOn.You, Number(m.Groups[1].Value) ?? 1, Text: s);
            if (Regex.IsMatch(s, @"^The owner of target [^,.]+ shuffles it into their library$", I)) return new(EffectKind.ShuffleIn, EffectOn.Target, Text: s);
            if ((m = Regex.Match(s, $@"^Put target [^,.]+ into its owner's library just beneath the top {Num} cards of that library$", I)).Success)
                return new(EffectKind.ToLibraryTop, EffectOn.Target, Number(m.Groups[1].Value) ?? 1, What: "beneath", Text: s);
            if (Regex.IsMatch(s, @"^~ deals damage to you equal to the number of cards revealed this way$", I))
                return new(EffectKind.Damage, EffectOn.You, What: "revealed", Text: s);
            // "Exile Nissa, then return her to the battlefield transformed under her owner's control" (Nissa, Vastwood Seer, and the other
            // flip-walkers): it comes back as its other face, a new permanent (its loyalty, no damage, untapped).
            if (Regex.IsMatch(s, @"^Exile ~(?:, then| and) return (?:it|him|her|them|~) to the battlefield transformed under (?:its|his|her|their) owner's control$", I))
                return new(EffectKind.TransformReturn, EffectOn.Self, Text: s);
            // Chaos Warp: "The owner of target permanent shuffles it into their library, then reveals the top card of their library.
            // If it's a permanent card, they put it onto the battlefield."
            if (Regex.IsMatch(s, @"^If it's a permanent card, (?:they|that player) puts? it onto the battlefield$", I))
                return new(EffectKind.TopCardIf, EffectOn.You, 1, What: "permanent|battlefield|top|owner", Text: s);
            // "Choose any target. Reveal … until you reveal a nonland card. ~ deals damage equal to that card's mana value to that
            // permanent or player" (Erratic Explosion): the target is picked as it's cast.
            if (Regex.IsMatch(s, @"^~ deals damage equal to (?:that|the revealed) card's mana value to (?:that permanent or player|that creature or player|any target)$", I))
                return new(EffectKind.Damage, EffectOn.AnyTarget, What: "revealed mv", Text: s);
            if ((m = Regex.Match(s, $@"^~ deals {Num} damage to that player$", I)).Success)
                return new(EffectKind.Damage, EffectOn.Opponents, Number(m.Groups[1].Value) ?? 1, Text: s);
            if ((m = Regex.Match(s, $@"^Put {Num} (\S+) counters? on each other planeswalker you control$", I)).Success)
                return new(EffectKind.Counters, EffectOn.EachYours, Number(m.Groups[1].Value) ?? 1, What: m.Groups[2].Value + "|walkers", Text: s);
            if ((m = Regex.Match(s, @"^Creatures you control with (flying|trample|haste|vigilance|lifelink|deathtouch|reach|menace|first strike) get ([+\-−]\w+)/([+\-−]\w+) until end of turn$", I)).Success)
            {
                int Sk(string v) { v = v.Replace('−', '-'); int sign = v.StartsWith("-") ? -1 : 1; return (Number(v.TrimStart('+', '-')) is int k && k >= 0 ? k : 0) * sign; }
                return new(EffectKind.Pump, EffectOn.EachYours, What: "|with:" + m.Groups[1].Value, P: Sk(m.Groups[2].Value), T: Sk(m.Groups[3].Value), Text: s);
            }
            if ((m = Regex.Match(s, $@"^~ deals {Num} damage to each creature you don't control$", I)).Success)
                return new(EffectKind.Damage, EffectOn.Opponents, Number(m.Groups[1].Value) ?? 1, What: "opponents:creatures", Text: s);
            if ((m = Regex.Match(s, $@"^Put {Num} (\S+) counters? on each creature you control with an? (\S+) counter on (?:it|~)$", I)).Success)
                return new(EffectKind.Counters, EffectOn.EachYours, Number(m.Groups[1].Value) ?? 1, What: m.Groups[2].Value + "|with:" + m.Groups[3].Value, Text: s);
            if ((m = Regex.Match(s, @"^Move an? (\S+) counter from ~ onto (target [^,.]+)$", I)).Success)
                return new(EffectKind.Counters, EffectOn.Target, 1, What: m.Groups[1].Value + "|move", Text: s);
            if (Regex.IsMatch(s, @"^(?:Then )?you may return an? [\w ]*?card from your graveyard to your hand$", I)) return new(EffectKind.FromGraveyard, EffectOn.You, Text: s);
            if (Regex.IsMatch(s, @"^Convert ~$", I)) return new(EffectKind.Transform, EffectOn.Self, Text: s);
            if (Regex.IsMatch(s, @"^Double the amount of each type of unspent mana you have$", I)) return new(EffectKind.Mana, EffectOn.You, What: "double", Text: s);
            if ((m = Regex.Match(s, @"^(Destroy|Exile) up to one (target [^,.]+)$", I)).Success && !s.Contains("graveyard"))
                return new(m.Groups[1].Value.Equals("Destroy", StringComparison.OrdinalIgnoreCase) ? EffectKind.Destroy : EffectKind.Exile, EffectOn.Target, Text: s);
            if ((m = Regex.Match(s, @"^(target [^,.]*?(?:permanent|artifact)[^,.]*?) gains? ([a-z ,]+?)(?: until end of turn)?$", I)).Success && Keywords.ListOf(m.Groups[2].Value).Any())
                return new(EffectKind.GainKeywords, EffectOn.Target, What: string.Join(", ", Keywords.ListOf(m.Groups[2].Value)) + "|permanent", Text: s);
            // Maze of Ith: "Prevent all combat damage that would be dealt to and dealt by that creature this turn": a pill, and combat skips it.
            if (Regex.IsMatch(s, @"^Prevent all combat damage that would be dealt to and dealt by (that creature|target creature|it|~) this turn$", I))
                return new(EffectKind.GainKeywords, s.Contains("~") ? EffectOn.Self : EffectOn.Target, What: "No combat damage", Text: s);
            // Wall of Wonder: "~ can attack this turn as though it didn't have defender".
            if (Regex.IsMatch(s, @"^(~|It) can attack this turn as though it didn't have defender$", I))
                return new(EffectKind.GainKeywords, EffectOn.Self, What: "Can attack", Text: s);
            if ((m = Regex.Match(s, @"^(target [^,.]+?|~) becomes? (white|blue|black|red|green|colorless)(?: and (white|blue|black|red|green))? until end of turn$", I)).Success)
                return new(EffectKind.BecomeColor, OnOf(m.Groups[1].Value), What: m.Groups[2].Value.ToLowerInvariant() + (m.Groups[3].Success ? " and " + m.Groups[3].Value.ToLowerInvariant() : ""), Text: s);
            if (Regex.IsMatch(s, @"^Turn ~ face down$", I)) return new(EffectKind.FaceDown, EffectOn.Self, Text: s);
            if (Regex.IsMatch(s, @"^Put your commander into your hand from the command zone$", I)) return new(EffectKind.CommanderToHand, EffectOn.You, Text: s);
            if ((m = Regex.Match(s, $@"^Exile the top {Num} cards? of target (?:opponent|player)'s library$", I)).Success)
                return new(EffectKind.ExileTop, EffectOn.Player, Number(m.Groups[1].Value) ?? 1, Text: s);
            if (Regex.IsMatch(s, @"^(?:Then )?exile each opponent's graveyard$", I)) return new(EffectKind.ExileGraveyards, EffectOn.Opponents, What: "others", Text: s);
            if ((m = Regex.Match(s, @"^At the beginning of your next upkeep, (.+)$", I)).Success) return new(EffectKind.AtNextUpkeep, Text: s);
            if ((m = Regex.Match(s, $@"^Creatures target player controls get ([+\-−]\w+)/([+\-−]\w+) until end of turn$", I)).Success)
            {
                int Sg(string v) { v = v.Replace('−', '-'); int sign = v.StartsWith("-") ? -1 : 1; return (Number(v.TrimStart('+', '-')) is int k && k >= 0 ? k : 0) * sign; }
                return new(EffectKind.Pump, EffectOn.Player, What: "|player", P: Sg(m.Groups[1].Value), T: Sg(m.Groups[2].Value), Text: s);
            }
            if ((m = Regex.Match(s, @"^You and permanents you control gain ([a-z ,]+?) until end of turn$", I)).Success && Keywords.ListOf(m.Groups[1].Value).Any())
                return new(EffectKind.GainKeywords, EffectOn.EachYours, What: string.Join(", ", Keywords.ListOf(m.Groups[1].Value)) + "|permanents|you", Text: s);
            if (Regex.IsMatch(s, @"^Permanents your opponents control (lose|gain|get) ", I)) return new(EffectKind.Opponents, EffectOn.Opponents, Text: s);
            if ((m = Regex.Match(s, $@"^Bolster {Num}$", I)).Success) return new(EffectKind.Bolster, EffectOn.You, N(1), Text: s);
            if (Regex.IsMatch(s, @"^Manifest the top card of your library$", I)) return new(EffectKind.Manifest, EffectOn.You, 1, Text: s);
            if (Regex.IsMatch(s, @"^Populate$", I)) return new(EffectKind.CopyToken, EffectOn.Target, What: "populate", Text: s);
            if ((m = Regex.Match(s, @"^(~|target [^,.]*?creature[^,.]*?) has base power and toughness (\d+)/(\d+) until end of turn$", I)).Success)
                return new(EffectKind.SetBase, OnOf(m.Groups[1].Value), P: int.Parse(m.Groups[2].Value), T: int.Parse(m.Groups[3].Value), Text: s);
            if ((m = Regex.Match(s, @"^Until end of turn, (target [^,.]*?creature[^,.]*?) loses all abilities and has base power and toughness (\d+)/(\d+)$", I)).Success)
                return new(EffectKind.SetBase, OnOf(m.Groups[1].Value), What: "noabilities", P: int.Parse(m.Groups[2].Value), T: int.Parse(m.Groups[3].Value), Text: s);
            if ((m = Regex.Match(s, $@"^Creatures you control have base power and toughness {Num}/{Num} until end of turn$", I)).Success)
                return new(EffectKind.SetBase, EffectOn.EachYours, P: Number(m.Groups[1].Value) ?? 1, T: Number(m.Groups[2].Value) ?? 1, Text: s);
            if ((m = Regex.Match(s, @"^Create a token that's a copy of (target [^,.]+), except it has haste(?: and ""(.+)"")?$", I)).Success)
                return new(EffectKind.CopyToken, EffectOn.Target, What: "haste" + (m.Groups[2].Success ? "|" + m.Groups[2].Value.TrimEnd('.') : ""), Text: s);
            if ((m = Regex.Match(s, $@"^~ deals {Num} damage to each non-?(\w+) creature$", I)).Success)
                return new(EffectKind.Damage, EffectOn.EachCreature, Number(m.Groups[1].Value) ?? 1, What: "|non:" + m.Groups[2].Value, Text: s);
            if ((m = Regex.Match(s, $@"^You and target (?:opponent|player) each draw {Num} cards?$", I)).Success)
                return new(EffectKind.Draw, EffectOn.You, Number(m.Groups[1].Value) ?? 1, What: "and others", Text: s);
            if ((m = Regex.Match(s, $@"^Proliferate {Num} times$", I)).Success)
                return new(EffectKind.Proliferate, EffectOn.You, Number(m.Groups[1].Value) ?? 1, Text: s);
            if ((m = Regex.Match(s, @"^If there are no (\w+) counters on ~, sacrifice (?:it|~)$", I)).Success)
                return new(EffectKind.Sacrifice, EffectOn.Self, Cond: "nocounters:" + m.Groups[1].Value.ToLowerInvariant(), Text: s);
            if ((m = Regex.Match(s, @"^Untap all (.+?)$", I)).Success)
                return new(EffectKind.UntapAll, EffectOn.None, What: AllFilter(m.Groups[1].Value), Text: s);
            if (Regex.IsMatch(s, @"^Put target [^,.]+ on top of its owner's library$", I)) return new(EffectKind.ToLibraryTop, EffectOn.Target, Text: s);
            if (Regex.IsMatch(s, @"^Create a token that's a copy of target [^,.]+$", I)) return new(EffectKind.CopyToken, EffectOn.Target, Text: s);
            if ((m = Regex.Match(s, @"^return (it|him|her|that card|~|target creature|the exiled card) to the battlefield( transformed| tapped)?(?: under (?:its|his|her|your|their) owner's control| under your control)?$", I)).Success)
            {
                // "If ~ has dealt 3 or more damage this turn, exile her, then return her … transformed": the rest of a condition the table
                // reminds, never a target of its own.
                if (m.Groups[1].Value is "him" or "her") return new(EffectKind.Reminder, EffectOn.None, Text: s);
                return new(EffectKind.ReturnToBattlefield, m.Groups[1].Value == "~" ? EffectOn.Self : EffectOn.Target, What: m.Groups[2].Success ? "transformed" : "", Text: s);
            }
            if (Regex.IsMatch(s, @"\bat the beginning of the next turn's upkeep$", I)) return new(EffectKind.AtNextUpkeep, Text: s);
            if (IsNote(s)) return new(EffectKind.Note, Text: s);
            if (Regex.IsMatch(s, @"^(Target opponent|Each opponent|Target player|Each player|That player|Each other player|Its controller|Their controller)\b", I))
                return new(EffectKind.Opponents, EffectOn.Opponents, Text: s);
            return new(EffectKind.Reminder, Text: s);
        }

        /// <summary>
        /// Fights, damage equal to power, damage divided between targets, several targets
        /// at once, and the newer keyword actions (Discover, Amass, Incubate, Earthbend).
        /// </summary>
        private static Effect? ReadTwoOrMore(string s)
        {
            Match m;
            int K(string v) => v.ToLowerInvariant() switch
            {
                "any number of" => 99, "one or two" => 2, "one, two, or three" => 3, "one or more" => 99,
                _ => Number(v) ?? 1,
            };
            // Fights: "Target creature you control fights target creature you don't control / an opponent controls".
            if (Regex.IsMatch(s, @"^~ fights (?:up to one )?(?:another )?target creature( you don't control| an opponent controls)?$", I))
                return new(EffectKind.Fight, EffectOn.Target, What: "self", Text: s);
            if (Regex.IsMatch(s, @"^target creature(?: you control)? fights (?:up to one )?(?:another )?target creature( you don't control| an opponent controls)?$", I))
                return new(EffectKind.Fight, EffectOn.Target, What: "fight", Text: s);
            if (Regex.IsMatch(s, @"^target creature(?: you control| an opponent controls)? deals damage equal to its power to (?:up to one )?(?:another )?target (creature|creature or planeswalker|creature or planeswalker you don't control|creature you don't control|creature an opponent controls|creature or planeswalker an opponent controls|creature that player controls)$", I))
                return new(EffectKind.Fight, EffectOn.Target, What: "bite", Text: s);
            if (Regex.IsMatch(s, @"^(?:Then )?those creatures fight each other$", I))
                return new(EffectKind.Fight, EffectOn.Target, What: "fight", Text: s);
            // Damage equal to power: the card's own, the sacrificed creature's, the target's to itself, and back.
            if ((m = Regex.Match(s, $@"^~ deals damage equal to its power to {Target}$", I)).Success)
                return new(EffectKind.Damage, OnOf(m.Groups[1].Value), What: "power", Text: s);
            if ((m = Regex.Match(s, $@"^~ deals damage equal to the sacrificed (?:creature|artifact)'s power to {Target}$", I)).Success)
                return new(EffectKind.Damage, OnOf(m.Groups[1].Value), What: "sacrificed", Text: s);
            if (Regex.IsMatch(s, @"^Target creature deals damage to itself equal to its power$", I))
                return new(EffectKind.Damage, EffectOn.Target, What: "own", Text: s);
            if (Regex.IsMatch(s, @"^(That|target) creature deals damage equal to its power to ~$", I))
                return new(EffectKind.Damage, EffectOn.Self, What: "back", Text: s);
            if ((m = Regex.Match(s, @"^You gain life equal to the sacrificed creature's (power|toughness)$", I)).Success)
                return new(EffectKind.GainLife, EffectOn.You, What: "sacrificed " + m.Groups[1].Value.ToLowerInvariant(), Text: s);
            if (Regex.IsMatch(s, @"^You gain life equal to the life lost this way$", I))
                return new(EffectKind.GainLife, EffectOn.You, What: "lost", Text: s);
            // Damage divided between targets, or to each of several.
            if ((m = Regex.Match(s, $@"^~ deals {Num} damage divided as you choose among (any number of|one or two|one, two, or three|{Num}) (targets|target creatures(?: and/or planeswalkers)?|target creatures and/or players)$", I)).Success)
                return new(EffectKind.Damage, m.Groups[4].Value.Contains("creature", StringComparison.OrdinalIgnoreCase) && !m.Groups[4].Value.Contains("player", StringComparison.OrdinalIgnoreCase) ? EffectOn.Target : EffectOn.AnyTarget,
                           Number(m.Groups[1].Value) ?? 1, What: $"divided:{K(m.Groups[2].Value)}", Text: s);
            // "Distribute two +1/+1 counters among one or two target creatures" (Abzan Charm): split like divided damage.
            if ((m = Regex.Match(s, $@"^Distribute {Num} (\S+) counters among (any number of|one or two|one, two, or three|{Num}) target creatures?(?: you control)?$", I)).Success)
                return new(EffectKind.Counters, EffectOn.Target, Number(m.Groups[1].Value) ?? 1, What: $"divided:{K(m.Groups[3].Value)}:{m.Groups[2].Value}", Text: s);
            if ((m = Regex.Match(s, $@"^~ deals {Num} damage to each of (?:up to )?(\w+) (targets|target creatures?(?: and/or planeswalkers)?)$", I)).Success)
                return new(EffectKind.Damage, m.Groups[3].Value.StartsWith("targets", StringComparison.OrdinalIgnoreCase) ? EffectOn.AnyTarget : EffectOn.Target,
                           Number(m.Groups[1].Value) ?? 1, What: $"each:{K(m.Groups[2].Value)}", Text: s);
            // Several targets at once: "Tap two target creatures", "Untap up to two target lands", "Return two target creatures to their owners' hands".
            if ((m = Regex.Match(s, $@"^(Tap|Untap) (?:up to )?{Num} target ([^.]+)$", I)).Success && (Number(m.Groups[2].Value) ?? 1) != 1)
                return new(m.Groups[1].Value.Equals("Tap", StringComparison.OrdinalIgnoreCase) ? EffectKind.Tap : EffectKind.Untap, EffectOn.Target,
                           What: $"multi:{Number(m.Groups[2].Value) ?? 1}", Text: s);
            if ((m = Regex.Match(s, $@"^(Return|Destroy|Exile) (?:up to )?{Num} target ([^.]+?)(?: to their owners'? hands?)?$", I)).Success && (Number(m.Groups[2].Value) ?? 1) != 1 &&
                (m.Groups[1].Value.Equals("Return", StringComparison.OrdinalIgnoreCase) == s.Contains("hand", StringComparison.OrdinalIgnoreCase)) && !s.Contains("graveyard", StringComparison.OrdinalIgnoreCase))
            {
                var kind = m.Groups[1].Value.ToLowerInvariant() switch { "return" => EffectKind.ToHand, "destroy" => EffectKind.Destroy, _ => EffectKind.Exile };
                return new(kind, EffectOn.Target, What: $"multi:{Number(m.Groups[2].Value) ?? 1}", Text: s);
            }
            // Edicts: "Each opponent sacrifices a creature", "… with the greatest power among creatures that player controls".
            if ((m = Regex.Match(s, $@"^(Each opponent|Target opponent|Target player|Each player) sacrifices {Num} (.+?)(?: of their choice)?( with the greatest power among creatures (?:that player|they) controls?)?$", I)).Success)
            {
                string who = m.Groups[1].Value.ToLowerInvariant();
                return new(EffectKind.OpponentSacrifices, who == "target player" ? EffectOn.Player : EffectOn.Opponents, Number(m.Groups[2].Value) ?? 1,
                           What: Filter(m.Groups[3].Value) + (m.Groups[4].Success ? "|greatest" : "") + (who == "each player" ? "|all" : ""), Text: s);
            }
            // "One or two target creatures each get +2/+0 until end of turn": up to two targets.
            if ((m = Regex.Match(s, @"^(One or two|Up to (\w+)|(\w+)) target creatures each get ([+\-−]\w+)/([+\-−]\w+) until end of turn$", I)).Success)
            {
                int most = m.Groups[1].Value.Equals("One or two", StringComparison.OrdinalIgnoreCase) ? 2
                         : Number(m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value) ?? 1;
                int Sg(string v) { v = v.Replace('−', '-'); int sign = v.StartsWith("-") ? -1 : 1; return (Number(v.TrimStart('+', '-')) is int k && k >= 0 ? k : 0) * sign; }
                if (most != 1) return new(EffectKind.Pump, EffectOn.Target, What: $"multi:{most}", P: Sg(m.Groups[4].Value), T: Sg(m.Groups[5].Value), Text: s);
            }
            if ((m = Regex.Match(s, $@"^Untap up to {Num} lands$", I)).Success)
                return new(EffectKind.Untap, EffectOn.Target, What: $"multi:{Number(m.Groups[1].Value) ?? 1}", Text: s);
            if (Regex.IsMatch(s, @"^Regenerate each creature you control$", I)) return new(EffectKind.Regenerate, EffectOn.EachYours, Text: s);
            if ((m = Regex.Match(s, $@"^Investigate {Num} times$", I)).Success)
                return new(EffectKind.Token, EffectOn.You, Number(m.Groups[1].Value) ?? 1, Token: new TokenSpec("", "", "", "Clue", false, ""), Text: s);
            if (Regex.IsMatch(s, @"^Put target [^,.]+ into its owner's library second from the top$", I))
                return new(EffectKind.ToLibraryTop, EffectOn.Target, What: "second", Text: s);
            if ((m = Regex.Match(s, @"^Return all (.+?) cards from your graveyard to the battlefield( tapped)?$", I)).Success)
                return new(EffectKind.ReturnAllFromGraveyard, EffectOn.You, What: FilterFor(m.Groups[1].Value) + (m.Groups[2].Success ? "|tapped" : ""), Text: s);
            // "If it's your turn, scry 2": only on your own turn.
            if ((m = Regex.Match(s, @"^If it's your turn, (.+)$", I)).Success)
            {
                var inner = ReadEffect(char.ToUpperInvariant(m.Groups[1].Value[0]) + m.Groups[1].Value[1..]);
                if (inner.Kind != EffectKind.Reminder) return inner with { Cond = "yourturn", Text = s };
            }
            if (Regex.IsMatch(s, @"^(?:You )?draw cards equal to the greatest power among creatures you control$", I))
                return new(EffectKind.Draw, EffectOn.You, What: "greatest power", Text: s);
            if ((m = Regex.Match(s, @"^~ deals damage to (target [^,.]+?|any target) equal to the number of (.+)$", I)).Success)
                return new(EffectKind.Damage, OnOf(m.Groups[1].Value), 1, Text: s, Per: m.Groups[2].Value);
            if ((m = Regex.Match(s, @"^~ deals damage equal to the number of (.+?) to (target [^,.]+?|any target)$", I)).Success)
                return new(EffectKind.Damage, OnOf(m.Groups[2].Value), 1, Text: s, Per: m.Groups[1].Value);
            // "~ deals 1 damage to each attacking creature" (Sandstorm), "… each blocking creature".
            if ((m = Regex.Match(s, $@"^~ deals {Num} damage to each (attacking|blocking) creature$", I)).Success)
                return new(EffectKind.Damage, EffectOn.EachCreature, Number(m.Groups[1].Value) ?? 1, What: "|" + m.Groups[2].Value.ToLowerInvariant(), Text: s);
            if (Regex.IsMatch(s, @"^Look at target (player|opponent)'s hand$", I)) return new(EffectKind.LookHand, EffectOn.Player, Text: s);
            if (Regex.IsMatch(s, @"^Draw a card and reveal it$", I)) return new(EffectKind.Draw, EffectOn.You, 1, Text: s);
            if ((m = Regex.Match(s, $@"^Put up to {Num} (\S+) counters? on ~$", I)).Success)
                return new(EffectKind.Counters, EffectOn.Self, Number(m.Groups[1].Value) ?? 1, What: m.Groups[2].Value, Text: s);
            if ((m = Regex.Match(s, $@"^(?:Then )?discard {Num} cards? unless you discard an? [\w ]+ card$", I)).Success)
                return new(EffectKind.Discard, EffectOn.You, Number(m.Groups[1].Value) ?? 1, Text: s);
            if (Regex.IsMatch(s, @"^At the beginning of the next end step, (sacrifice|exile|return) (it|them|~|that creature|the token|those tokens)\b", I))
                return new(EffectKind.AtNextEndStep, Text: s);
            if (Regex.IsMatch(s, @"^You gain life equal to the damage dealt this way$", I))
                return new(EffectKind.GainLife, EffectOn.You, What: "dealt", Text: s);
            if ((m = Regex.Match(s, @"^Blocking creatures( you control)? get ([+\-−]\w+)/([+\-−]\w+) until end of turn$", I)).Success)
            {
                int Sb(string v) { v = v.Replace('−', '-'); int sign = v.StartsWith("-") ? -1 : 1; return (Number(v.TrimStart('+', '-')) is int k && k >= 0 ? k : 0) * sign; }
                return new(EffectKind.Pump, EffectOn.EachCreature, What: "|blocking", P: Sb(m.Groups[2].Value), T: Sb(m.Groups[3].Value), Text: s);
            }
            if ((m = Regex.Match(s, @"^Attacking creatures( you control)? get ([+\-−]\w+)/([+\-−]\w+) until end of turn$", I)).Success)
            {
                int Sg(string v) { v = v.Replace('−', '-'); int sign = v.StartsWith("-") ? -1 : 1; return (Number(v.TrimStart('+', '-')) is int k && k >= 0 ? k : 0) * sign; }
                return new(EffectKind.Pump, EffectOn.EachCreature, What: "|attacking", P: Sg(m.Groups[2].Value), T: Sg(m.Groups[3].Value), Text: s);
            }
            if ((m = Regex.Match(s, @"^Other creatures you control get ([+\-−]\w+)/([+\-−]\w+) until end of turn$", I)).Success)
            {
                int Sg(string v) { v = v.Replace('−', '-'); int sign = v.StartsWith("-") ? -1 : 1; return (Number(v.TrimStart('+', '-')) is int k && k >= 0 ? k : 0) * sign; }
                return new(EffectKind.Pump, EffectOn.EachYours, P: Sg(m.Groups[1].Value), T: Sg(m.Groups[2].Value), Text: s, Other: true);
            }
            if ((m = Regex.Match(s, @"^Tap all (.+?)$", I)).Success) return new(EffectKind.TapAll, EffectOn.None, What: AllFilter(m.Groups[1].Value), Text: s);
            if (Regex.IsMatch(s, @"^Creatures without flying can't block this turn$", I))
                return new(EffectKind.GainKeywords, EffectOn.EachCreature, What: "Can't block|-flying", Text: s);
            if ((m = Regex.Match(s, $@"^~ deals {Num} damage to each creature and each planeswalker$", I)).Success)
                return new(EffectKind.Damage, EffectOn.EachCreature, Number(m.Groups[1].Value) ?? 1, What: "+walkers", Text: s);
            if (Regex.IsMatch(s, @"^Put ~ on the bottom of its owner's library$", I)) return new(EffectKind.ToLibraryTop, EffectOn.Self, What: "bottom", Text: s);
            if ((m = Regex.Match(s, @"^Return ~ from your graveyard to the battlefield( tapped)? with an? (\w+) counter on (?:it|~)$", I)).Success)
                return new(EffectKind.ReturnSelf, EffectOn.Self, What: "Battlefield" + (m.Groups[1].Success ? " tapped" : "") + "|" + m.Groups[2].Value, Text: s);
            if ((m = Regex.Match(s, @"^(?:You )?draw cards equal to the sacrificed creature's (power|toughness)$", I)).Success)
                return new(EffectKind.Draw, EffectOn.You, What: "sacrificed " + m.Groups[1].Value.ToLowerInvariant(), Text: s);
            if (Regex.IsMatch(s, @"^Put ~ on top of its owner's library$", I)) return new(EffectKind.ToLibraryTop, EffectOn.Self, Text: s);
            if (Regex.IsMatch(s, @"^Create a token that's a copy of ~$", I)) return new(EffectKind.CopyToken, EffectOn.Self, Text: s);
            if (Regex.IsMatch(s, @"^Return (?:a|an|up to \w+) [^,.]*?cards? from your graveyard to (?:the battlefield|your hand)$", I))
                return new(EffectKind.FromGraveyard, EffectOn.You, Text: s);
            if (Regex.IsMatch(s, @"^Shuffle your graveyard into your library$", I)) return new(EffectKind.ShuffleGraveyard, EffectOn.You, Text: s);
            if ((m = Regex.Match(s, @"^Double the number of (\S+) counters on (target creature|~)$", I)).Success)
                return new(EffectKind.DoubleCounters, OnOf(m.Groups[2].Value), What: m.Groups[1].Value, Text: s);
            if ((m = Regex.Match(s, $@"^Put {Num} cards? from your hand on top of your library(?: in any order)?$", I)).Success)
                return new(EffectKind.PutBack, EffectOn.You, Number(m.Groups[1].Value) ?? 1, Text: s);
            // Equipment moving itself: "Attach ~ to target creature you control".
            if (Regex.IsMatch(s, @"^Attach ~ to (?:up to one )?target [^,.]+$", I)) return new(EffectKind.Attach, EffectOn.Target, Text: s);
            if (Regex.IsMatch(s, @"^Exile target (player|opponent)'s graveyard$", I)) return new(EffectKind.ExileGraveyard, EffectOn.Player, Text: s);
            // Draw and discard.
            if ((m = Regex.Match(s, $@"^(?:then )?draws? that many cards(?: plus {Num})?$", I)).Success)
                return new(EffectKind.DrawThatMany, EffectOn.You, m.Groups[1].Success ? Number(m.Groups[1].Value) ?? 0 : 0, Text: s);
            if ((m = Regex.Match(s, $@"^(?:then )?discard {Num} cards? at random$", I)).Success)
                return new(EffectKind.DiscardRandom, EffectOn.You, Number(m.Groups[1].Value) ?? 1, Text: s);
            if ((m = Regex.Match(s, $@"^(?:You may )?discard (up to {Num}|any number of) cards$", I)).Success)
                return new(EffectKind.Discard, EffectOn.You, m.Groups[2].Success ? Number(m.Groups[2].Value) ?? 1 : 99, What: "up to", Text: s);
            // Keyword actions.
            if ((m = Regex.Match(s, $@"^Discover {Num}$", I)).Success) return new(EffectKind.Discover, EffectOn.You, Number(m.Groups[1].Value) ?? 1, Text: s);
            if ((m = Regex.Match(s, $@"^Amass (\w+?)s? {Num}$", I)).Success)
                return new(EffectKind.Amass, EffectOn.You, Number(m.Groups[2].Value) ?? 1, What: m.Groups[1].Value, Text: s);
            if ((m = Regex.Match(s, $@"^Incubate {Num}$", I)).Success) return new(EffectKind.Incubate, EffectOn.You, Number(m.Groups[1].Value) ?? 1, Text: s);
            if ((m = Regex.Match(s, $@"^Earthbend {Num}$", I)).Success) return new(EffectKind.Earthbend, EffectOn.Target, Number(m.Groups[1].Value) ?? 1, Text: s);
            return null;
        }

        /// <summary>Information or a choice that's yours, with nothing for the table to do ("It's still a land", "Put the rest into your graveyard").</summary>
        private static bool IsNote(string s) => Regex.IsMatch(s,
            @"^((It|~|target creature)('s| is) still a land|(It|~|target creature|They) can't be regenerated|You may choose new targets|You may choose the same mode|" +
            @"Put the rest (on the bottom|into your graveyard|back)|put them back in any order|Put (N|\w+) of them into your hand|You may reveal an? .+ from among them|" +
            @"You may put (an?|up to \w+) .+ from among them (into your hand|onto the battlefield)|After this (main )?phase, there is an additional|" +
            @"Until (the )?end of (your next )?turn, you may play|You may play th|Spend this mana only|Prevent (?!all combat damage that would be dealt to and dealt by)|Take an extra turn|" +
            @"You may put an? (\w+ )?(land|creature|artifact|permanent) card from your hand onto the battlefield|That creature gains haste|Copy target|Counter target (activated|triggered|ability|abilit)|" +
            @"If that spell is countered this way|If you search your library this way, shuffle|" +
            @"(Then )?that player shuffles|shuffles$|shuffle and put that card on top|Choose a (creature type|color|card name|nonland card name|basic land type|number)|" +
            @"Choose target|If you control a commander as you cast|Copy it$|Tear ~ into pieces|Remove the pieces from the game|Head to AskUrza|Say the flavor text|Gotcha —|Suspect it$|~ becomes (night|day)$|" +
            @"Assemble \w+ Contraptions?|~ assembles a Contraption|This change in ownership is permanent|Choose a player$|Choose a creature card name|" +
            @"Until end of turn, you don't lose this mana|This mana can't be spent to pay generic|Target creature becomes prepared|If your library has no cards in it, you win the game|" +
            @"Destroy it at the beginning of the next end step if it didn't attack|Counter all other spells|You may shuffle$|Your opponents can't (cast|gain life)|You gain hexproof until end of turn|Goad it$|Exile the rest$|You take the initiative|Choose an artist$|If you do, it becomes plotted|If you cast a spell this way, you cast it without paying|(~|It|Target \w+|target \w+) becomes an? [\w ]+ in addition to its other types|The next time an? \w+ source of your choice|Reveal a card at random from your hand$|" +
            @"If that card has the chosen name|Choose another target creature$|(It|target creature|Target creature) becomes an? \d+/\d+ .*creature|Your opponents can't cast spells this turn|This mana can't be spent to cast|Target permanent becomes an? \w+ in addition to its other types|" +
            @"Otherwise, put it into your hand$|(They|~|That player) discards? that card$|Search target (player|opponent)'s graveyard, hand, and library|Target creature becomes that type|Those votes are revealed|" +
            @"The damage can't be prevented|Target unblocked attacking creature becomes blocked|If damage is prevented this way|For each \w+ damage prevented this way|You may exile a card from your graveyard$|Exile a card from your hand face down|The player to your right gains control|If you do, that player discards that card|Mayhem \{|" +
            @"Choose a card type$|(~|Target creature) gains banding|If that spell would be put into a graveyard|Gain control of|(Its|That creature|target creature|~|They|Those creatures) (doesn't|don't) untap during|" +
            @"The Ring tempts you|Venture into the dungeon|Learn$|Clash with an opponent|Cipher$|Escalate|Strive|You may pay \{.+\} to end this effect|X can't be 0|" +
            @"You choose (a|an) .*card from it|Choose an opponent|(Target creature|target creature|~) blocks target creature this turn if able|" +
            @"You may play an additional land|Switch .* power and toughness|~ becomes the creature type|(Target|target) land( you control)? becomes the basic land type|" +
            @"The next time a source of your choice|If that spell would be put into your graveyard|~'re still lands|They're still lands|Exile that card$|" +
            @"You may cast (that card|the copy|it|the exiled card) without paying|You may cast the exiled card|When you next cast|~ becomes an artifact creature|Goad target|" +
            @"Beam me up|Transmute|Teamwork|Converge|Raid|Delirium|You may play (it|them|that card|those cards) (this turn|until)|" +
            @"You may cast ~ for as long as it remains exiled|The flashback cost is equal to|If you don't, you lose the game|" +
            @"Reveal (those cards|them|it), put (them|it) into your hand|Put (N|\w+) of those cards into your hand|You may cast a spell with mana value|" +
            @"You become the monarch|Damage can't be prevented|Choose another player|You skip your next turn|End the turn|Epic$|Paradigm$|" +
            @"Choose any target$|(?:Then )?(?:they |that player )?reveals? the top card of their library$|A (creature|permanent) (destroyed|dealt damage) this way can't be regenerated( this turn)?|Those creatures can't block this turn|Round up each time|Remove ~ from your deck before playing if you're not playing for ante|" +
            @"At the beginning of that turn's end step, you lose the game|~ can block an additional creature this turn|Dredge \w+$|" +
            @"(That|Those) tokens? gains? haste|Lands you control don't untap during your next untap step|" +
            @"This ability can't cause the total number of|Assemble a Contraption|~ phases out$|" +
            @"(then )?sacrifices the rest$|Destroy the rest$|You gain life equal to the damage prevented this way|Choose (one|two|three|\w+) of (them|those cards)$|Choose (one|two|three)$|" +
            @"An opponent (chooses (one|two|\w+) of (those piles|them|those cards)|separates (those cards|them) into (two|\w+) piles)|Separate (them|those cards) into (two|\w+) piles|" +
            @"Put (that|one) pile into your hand and the other into your graveyard|Change the target of target spell|If you do, return ~ from your graveyard to your hand|" +
            @"If you control a commander, you may cast ~ without paying|You may cast ~ as though it had flash if you pay|If you control an? [\w ]+, you may .+ rather than pay ~'s mana cost|" +
            @"For each player, choose friend or foe|Will of the Planeswalkers|If planeswalk gets more votes|If chaos gets more votes|~ becomes the color of your choice|" +
            @"(Target|target) land becomes an? (Plains|Island|Swamp|Mountain|Forest) until end of turn|Time travel$|(then )?shuffles the rest into (their|your) library$|" +
            @"You get an emblem with|Creatures destroyed this way can't be regenerated|If you win, return ~ to its owner's hand|If you do, return ~ to its owner's hand|" +
            @"Put the rest into your hand$|Put the chosen cards into your graveyard and the rest into your hand|.+ rather than pay ~'s mana cost$|Recover \{|" +
            @"When that creature leaves the battlefield this turn, sacrifice ~|You control target player during that player's next turn|Repeat this process|" +
            @"You may cast target instant or sorcery card from your graveyard this turn|Choose odd or even|Tap any number of untapped creatures you control$|" +
            @"Put that card (into your hand|onto the battlefield under your control)$|" +
            @"(Target creature|~) becomes the color or colors of your choice until end of turn|~ can't be blocked this turn except by|" +
            @"You have no maximum hand size|You may cast spells this turn as though they had flash|A deck can have any number of cards named|Its activated abilities can't be activated|" +
            @"Score \w+ points? for your team|Reinforce \w+|You may repeat this process|Put (one|\w+) into your hand and the other into your graveyard|Put those cards onto the battlefield( tapped)?$|If ~ was kicked|X is the mana value of|Excess damage is dealt to|Any player may have ~ deal|" +
            @"Choose left or right|You and target spell's controller bid|In turn order, each player may top the high bid|The bidding ends|The high bidder loses|If you win the bidding|" +
            @"Vehicles you control become artifact creatures|(Another )?target Vehicle you control becomes an artifact creature|Sacrifice any number of lands$|" +
            @"Shuffle the rest of the revealed cards into your library|When that token leaves the battlefield|Search target opponent's graveyard, hand, and library|" +
            @"~ can't be copied|(They|~|You) may cast that card without paying|Target creature gains banding|(Target creature|target creature|Each creature .+) phases? out|" +
            @"Target instant or sorcery card in your graveyard gains flashback|Put a creature card exiled with ~ onto the battlefield|Until end of turn, you may cast that card without paying|" +
            @"If it doesn't have suspend, it gains suspend|If it isn't a land card, discard it|Spend only \w+ mana on X|" +
            @"(Target land you control|Target land|~) becomes an? \d+/\d+ .*creature.* until end of turn)", RegexOptions.IgnoreCase);

        private static readonly string[] ColorWords = { "white", "blue", "black", "red", "green", "colorless" };

        /// <summary>"1/1 white Soldier creature" → its power, toughness, colors and types; null when it isn't a token description.</summary>
        private static TokenSpec? ReadToken(string desc, string with)
        {
            var words = desc.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            bool tapped = false;
            if (words.Count > 0 && words[0].Equals("tapped", StringComparison.OrdinalIgnoreCase)) { tapped = true; words.RemoveAt(0); }
            string p = "", t = "";
            if (words.Count > 0 && Regex.Match(words[0], @"^(\d+|X|\*)/(\d+|X|\*)$") is { Success: true } pt)
            {
                p = pt.Groups[1].Value; t = pt.Groups[2].Value;
                words.RemoveAt(0);
            }
            var colors = new List<string>();
            while (words.Count > 0 && (ColorWords.Contains(words[0].ToLowerInvariant()) || words[0].Equals("and", StringComparison.OrdinalIgnoreCase)))
            {
                if (!words[0].Equals("and", StringComparison.OrdinalIgnoreCase)) colors.Add(words[0].ToLowerInvariant());
                words.RemoveAt(0);
            }
            if (words.Count == 0 || words.Count > 6) return null;
            if (words.Any(w => w.Contains("copy", StringComparison.OrdinalIgnoreCase) || w.Contains("that", StringComparison.OrdinalIgnoreCase))) return null;
            return new TokenSpec(p, t, string.Join(" and ", colors), string.Join(" ", words), tapped, with.Trim());
        }

        // ── The coverage report ──────────────────────────────────────────
        public sealed class Coverage
        {
            public int Cards { get; set; }
            public int CardsWithAbilities { get; set; }
            public int Abilities { get; set; }
            /// <summary>Of <see cref="Abilities"/>: instants and sorceries (each mode of a modal one counts).</summary>
            public int Spells { get; set; }
            public int Understood { get; set; }
            public int Partly { get; set; }
            /// <summary>The wordings not read, most common first: the sentence with numbers as N and the name as ~.</summary>
            public List<(string Wording, int Count, string Example)> Missing { get; } = new();
            /// <summary>Costs not read, most common first.</summary>
            public List<(string Wording, int Count, string Example)> MissingCosts { get; } = new();
            /// <summary>
            /// Read in full, but with a sentence that hangs on something else ("if", "instead",
            /// "unless", "for each", "only if"): worth checking that the table does the right thing.
            /// </summary>
            public List<(string Wording, int Count, string Example)> ToCheck { get; } = new();
        }

        /// <summary>Read every card (name, type line, rules text), one per Oracle card, and count what's understood.</summary>
        public static Coverage Measure(IEnumerable<(string Name, string TypeLine, string Text)> cards, int top = 60)
        {
            var cov = new Coverage();
            var missing = new Dictionary<string, (int Count, string Example)>();
            var missingCosts = new Dictionary<string, (int Count, string Example)>();
            var toCheck = new Dictionary<string, (int Count, string Example)>();
            var risky = new Regex(@"\b(if|instead|unless|for each|only if|as long as)\b", I);
            static string Norm(string s) => Regex.Replace(Regex.Replace(s, @"\b(\d+|one|two|three|four|five|six|seven|X)\b", "N", I), @"\{[^}]+\}", "{M}");
            foreach (var (name, type, text) in cards)
            {
                cov.Cards++;
                var names = CardFacesSplit(name);
                var texts = text.Replace("\r\n", "\n").Split("\n//\n");
                var types = CardFacesSplit(type);
                bool any = false;
                for (int i = 0; i < texts.Length; i++)
                {
                    string faceName = i < names.Length ? names[i] : names[0];
                    string faceType = i < types.Length ? types[i] : types[0];
                    bool spell = Regex.IsMatch(faceType, @"\b(Instant|Sorcery)\b", I);
                    var read = Read(texts[i], faceName, faceType.Contains("Planeswalker", StringComparison.OrdinalIgnoreCase));
                    if (spell) { var sp = ReadSpell(texts[i], faceName); cov.Spells += sp.Count; read.AddRange(sp); }
                    foreach (var a in read)
                    {
                        if (a.Effects.All(e => e.Kind == EffectKind.Mana) && a.Kind == AbilityKind.Activated && a.Choices.Count == 0) continue;   // mana: the mana reader's
                        any = true;
                        cov.Abilities++;
                        if (a.Understood)
                        {
                            cov.Understood++;
                            foreach (var sentence in Regex.Split(a.EffectText, @"(?<=\.)\s+").Where(x => risky.IsMatch(x)))
                            {
                                string k = Norm(sentence.Trim().TrimEnd('.'));
                                toCheck[k] = toCheck.TryGetValue(k, out var v) ? (v.Count + 1, v.Example) : (1, $"{faceName}: {a.Text}");
                            }
                        }
                        else if (a.PartlyUnderstood) cov.Partly++;
                        foreach (var e in a.Effects.Where(e => e.Kind == EffectKind.Reminder))
                        {
                            string k = Norm(e.Text);
                            missing[k] = missing.TryGetValue(k, out var v) ? (v.Count + 1, v.Example) : (1, $"{faceName}: {a.Text}");
                        }
                        foreach (var c in a.OtherCosts)
                        {
                            string k = Norm(c);
                            missingCosts[k] = missingCosts.TryGetValue(k, out var v) ? (v.Count + 1, v.Example) : (1, $"{faceName}: {a.Text}");
                        }
                    }
                }
                if (any) cov.CardsWithAbilities++;
            }
            cov.Missing.AddRange(missing.OrderByDescending(kv => kv.Value.Count).Take(top).Select(kv => (kv.Key, kv.Value.Count, kv.Value.Example)));
            cov.ToCheck.AddRange(toCheck.OrderByDescending(kv => kv.Value.Count).Take(top).Select(kv => (kv.Key, kv.Value.Count, kv.Value.Example)));
            cov.MissingCosts.AddRange(missingCosts.OrderByDescending(kv => kv.Value.Count).Take(top / 2).Select(kv => (kv.Key, kv.Value.Count, kv.Value.Example)));
            return cov;
        }

        private static string[] CardFacesSplit(string v) => (v ?? "").Split("//", StringSplitOptions.TrimEntries);

        private static readonly Regex SpellLineSkip = new(
            @"^(Kicker|Multikicker|Flashback|Buyback|Overload|Entwine|Escape|Foretell|Madness|Retrace|Jump-start|Replicate|Spectacle|Surge|Splice|" +
            @"Convoke|Delve|Improvise|Affinity|Casualty|Bargain|Gift|Cleave|Plot|Disturb|Harmonize|Warp|Squad|Demonstrate|Evoke|Emerge|Prowl|" +
            @"Rebound|Storm|Cascade|Split second|Suspend|Miracle|Ripple|Fuse|Aftermath|Awaken|Conspire|Echo|Freerunning|Blitz|Dash|" +
            @"This spell costs|This spell can't be countered|You may cast this spell|You can't cast this spell|Cast this spell only|" +
            @"~ costs|~ can't be countered|You may cast ~|You can't cast ~|Cast ~ only|" +
            @"(?:\w+ )?\w*cycling|Cycling|Enchant|Equip|Escalate|Cipher|Strive|Devoid|Overload|Tiered|Offspring|Spree)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>
        /// An instant's or sorcery's text as it resolves: one "ability" with its
        /// effects, or (Choose one —) one per mode. Keyword lines (Flash,
        /// Kicker, Flashback …) are left out; "As an additional cost to cast
        /// this spell, sacrifice a creature" becomes a cost to choose.
        /// </summary>
        public static List<Ability> ReadSpell(string rulesText, string name)
        {
            var result = new List<Ability>();
            var lines = Tilde(rulesText, name).Replace("\r", "").Split('\n')
                                              .Select(raw => Regex.Replace(raw, @"\s*\([^)]*\)", "").Trim())
                                              .Where(l => l.Length > 0).ToList();
            string extraCost = "";
            var body = new List<string>();
            var modes = new List<string>();
            string modeHead = "";
            bool chooseOne = false;
            int chooseCount = 1;
            bool exactly = false;
            string escalate = "";
            string xMax = "";
            string gift = "";
            foreach (var line in lines)
            {
                var giftLine = Regex.Match(line, @"^Gift (an? [\w ]+?)\.?$", I);
                if (giftLine.Success) { gift = giftLine.Groups[1].Value; continue; }
                if (line.StartsWith("•")) { modes.Add(line.TrimStart('•', ' ')); continue; }
                var esc = Regex.Match(line, @"^Escalate(?:—|\s+)(.+?)\.?$", I);
                if (esc.Success) { escalate = esc.Groups[1].Value.Trim(); continue; }
                var add = Regex.Match(line, @"^As an additional cost to cast (?:this spell|~), (.+?)\.$", I);
                if (add.Success)
                {
                    extraCost = add.Groups[1].Value;
                    // "blight X. X can't be greater than the greatest toughness among creatures you control" (Soul Immolation): X's limit apart.
                    var capIn = Regex.Match(extraCost, @"^(.+?)\.\s*X can't be greater than (.+)$", I);
                    if (capIn.Success) { extraCost = capIn.Groups[1].Value; xMax = capIn.Groups[2].Value.Trim().TrimEnd('.'); }
                    continue;
                }
                var capLine = Regex.Match(line, @"^X can't be greater than (.+?)\.?$", I);
                if (capLine.Success) { xMax = capLine.Groups[1].Value.Trim(); continue; }
                if (SpellLineSkip.IsMatch(line)) continue;
                if (Keywords.Printed(line).Count > 0 && !line.Contains(':')) continue;               // "Flash", "Flying" (a keyword line)
                var choose = Regex.Match(line, @"^(.*?)Choose (one or more|one or both|any number|one|two|three)(?: —|\.)?\s*(.*)$", I);
                if (choose.Success && (line.EndsWith("—") || choose.Groups[3].Value.Length == 0 || choose.Groups[1].Value.Length == 0))
                {
                    modeHead = choose.Groups[1].Value.Trim();
                    chooseOne = choose.Groups[2].Value.Equals("one", StringComparison.OrdinalIgnoreCase);
                    chooseCount = choose.Groups[2].Value.ToLowerInvariant() switch { "one" => 1, "two" or "one or both" => 2, "three" => 3, _ => 99 };
                    exactly = choose.Groups[2].Value.ToLowerInvariant() is "two" or "three";
                    continue;
                }
                body.Add(line);
            }
            Ability Make(string text, string? label = null)
            {
                var a = new Ability { Kind = AbilityKind.Spell, From = Zone.Stack, Text = label ?? text, CostText = "", EffectText = text, XMax = xMax, Gift = gift };
                if (extraCost.Length > 0)
                    ReadCosts(char.ToUpperInvariant(extraCost[0]) + extraCost[1..], a);
                ReadEffects(text, a);
                return a;
            }
            string main = string.Join(" ", body);
            if (modes.Count > 0 && chooseOne)
                foreach (var m in modes) result.Add(Make(((modeHead.Length > 0 ? modeHead + " " : "") + m + (main.Length > 0 ? " " + main : "")).Trim()));
            else if (modes.Count > 0)
                foreach (var m in modes)
                {
                    var mode = Make(((modeHead.Length > 0 ? modeHead + " " : "") + m).Trim());
                    mode.ChooseCount = chooseCount;
                    mode.ChooseExactly = exactly;
                    mode.Escalate = escalate;
                    result.Add(mode);
                }
            else if (main.Length > 0 && Regex.Match(main, @"^Choose (\w+) or (\w+)\. (.*\ba card of the chosen kind\b.*)$", I) is { Success: true } kind)
            {
                // "Choose land or nonland. Reveal cards … until you reveal a card of the chosen kind" (Abundant Harvest): one choice each, picked as it's cast.
                foreach (var k in new[] { kind.Groups[1].Value, kind.Groups[2].Value })
                {
                    string text = Regex.Replace(kind.Groups[3].Value, @"\ba card of the chosen kind\b", $"a {k.ToLowerInvariant()} card", I);
                    result.Add(Make(text, $"Choose {k.ToLowerInvariant()}: {text}"));
                }
            }
            else if (main.Length > 0 && Regex.Match(main, @"^(Destroy|Exile) all (\w+) or all (\w+)\.", I) is { Success: true } either)
            {
                // "Destroy all lands or all creatures" (Catastrophe): one or the other, picked as it's cast.
                foreach (var k in new[] { either.Groups[2].Value, either.Groups[3].Value })
                {
                    string text = $"{either.Groups[1].Value} all {k}.";
                    result.Add(Make(text, $"{either.Groups[1].Value} all {k}"));
                }
            }
            else if (main.Length > 0)
                result.Add(Make(main));
            return result;
        }

        /// <summary>The abilities a card has now (its face that's up), mana abilities aside (the mana reader's).</summary>
        public static List<Ability> Of(GameCard c) =>
            c.FaceDown ? new List<Ability>()
                       : Read(c.ShownText, c.ShownName, c.FaceType(c.BackUp ? 1 : 0).Contains("Planeswalker", StringComparison.OrdinalIgnoreCase))
                             .Where(a => !(a.Kind == AbilityKind.Activated && a.Effects.Count > 0 && a.Choices.Count == 0 && a.Effects.All(e => e.Kind == EffectKind.Mana && e.What != "double"))).ToList();   // Doubling Cube stays: it adds no mana of its own;
                                                                                                                   // "Sacrifice a creature: Add {C}{C}" too: the mana reader can't pick what to sacrifice
    }
}
