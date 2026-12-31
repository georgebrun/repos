using System;
using System.Collections.Generic;
using System.Linq;
using BreakersOfE.Models;

namespace BreakersOfE.Playtest
{
    /// <summary>The battlefield's rows: creatures and the like at the top, artifacts and enchantments above the lands, lands at the bottom.</summary>
    public enum Lane { Top, Support, Land }

    /// <summary>Where a card is during a game.</summary>
    public enum Zone
    {
        Library,
        Hand,
        Battlefield,
        Graveyard,
        Exile,
        Command,
        Sideboard,
        /// <summary>Cast and waiting to resolve (spells go here first when the table's "stack" setting is on).</summary>
        Stack,
    }

    /// <summary>
    /// One physical card in a game (a deck line with 4 copies makes 4 of
    /// these). The printing's data stays on <see cref="Card"/>; everything
    /// that changes during play (tapped, turned over, counters, where it sits)
    /// is here. No screen code: the playtest table and, later, other tables
    /// (the Raspberry Pi app) show the same game.
    /// </summary>
    public sealed class GameCard
    {
        public int Id { get; init; }
        public DeckCard Card { get; set; } = null!;

        /// <summary>Entered as a copy of another permanent (Clone): its own card, put back as it leaves the battlefield; null otherwise.</summary>
        public DeckCard? CopiedFrom { get; set; }

        /// <summary>Scryfall's layout: "normal", "transform", "modal_dfc", "flip", "meld", "double_faced_token" …</summary>
        public string Layout { get; set; } = "";

        public int Seat { get; set; }          // the player it sits with (its controller; see OwnerSeat)
        public bool IsToken { get; init; }
        public bool IsCommander { get; init; }

        /// <summary>Printed loyalty (planeswalkers) or defense (battles), per side like "4" or "— // 3": the counters it enters with.</summary>
        public string Loyalty { get; init; } = "";

        // ── Changes during play ──────────────────────────────────────────
        public bool Tapped { get; set; }

        /// <summary>Showing its back face (transformed, or a modal card played on its back).</summary>
        public bool BackUp { get; set; }

        /// <summary>Face down (morph, manifest, disguise): shows the sleeve; only its owner may look.</summary>
        public bool FaceDown { get; set; }

        /// <summary>A Kamigawa flip card turned upside down (its picture turned 180°).</summary>
        public bool Flipped { get; set; }

        /// <summary>Counters by kind ("+1/+1", "-1/-1", "Loyalty", or the user's own): never 0 or less.</summary>
        public Dictionary<string, int> Counters { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Damage marked on it this turn (cleared at the end of the turn, or when it leaves).</summary>
        public int Damage { get; set; }

        /// <summary>The turn it came onto the battlefield (summoning sickness: a creature can't attack or tap until your next turn). 0 = not known.</summary>
        public int EnteredTurn { get; set; }

        /// <summary>Summoning sickness taken off by hand ("Remove Summoning Sickness"): it can attack and tap this turn. Gone when it leaves.</summary>
        public bool NoSickness { get; set; }

        /// <summary>Keywords gained until end of turn ("gains flying until end of turn"): gone at the cleanup, or when it leaves.</summary>
        public List<string> TempKeywords { get; set; } = new();

        /// <summary>The turn a loyalty ability was last activated (one per turn).</summary>
        public int LoyaltyUsedTurn { get; set; }

        /// <summary>"Until end of turn" changes to power and toughness (Giant Growth: +3/+3): gone at the cleanup, or when it leaves.</summary>
        public int PowerMod { get; set; }
        public int ToughnessMod { get; set; }

        /// <summary>The card it's attached to (an Aura, Equipment, Fortification …); 0 = none.</summary>
        public int AttachedTo { get; set; }

        /// <summary>Mutate: part of the merged permanent whose top card has this id (drawn as that one); 0 = not merged under anything.</summary>
        public int MergedInto { get; set; }

        /// <summary>
        /// Cast with a target waiting on the stack: an Aura's card to attach to
        /// (<see cref="PendingMutate"/> false) or a creature to mutate onto. 0 = none.
        /// </summary>
        public int PendingTarget { get; set; }
        public bool PendingMutate { get; set; }

        /// <summary>Combat: it's attacking (declared this combat).</summary>
        public bool Attacking { get; set; }

        /// <summary>What it attacks: 0 = the defending player, else a planeswalker's (or battle's) id.</summary>
        public int AttackTarget { get; set; }

        /// <summary>Combat: the attacker it blocks (0 = not blocking).</summary>
        public int Blocking { get; set; }

        /// <summary>Combat damage has been dealt this combat (on the attackers; Undo takes it back with them).</summary>
        public bool DealtCombat { get; set; }

        /// <summary>"If that creature would die this turn, exile it instead": it goes to exile if it dies this turn.</summary>
        public bool ExileIfDies { get; set; }

        /// <summary>Blocking: its place in the attacker's damage order (lowest takes damage first).</summary>
        public int BlockOrder { get; set; }

        /// <summary>Played tapped (Play Tapped): it enters the battlefield tapped, from the stack too.</summary>
        public bool PendingTapped { get; set; }

        /// <summary>The X given in the pay window as it was cast (0: none): its effects use it, so it isn't asked again.</summary>
        public int ChosenX { get; set; }

        /// <summary>"Gift …" (Dawn's Truce): promised (true) or not (false) as it was cast; null: not asked yet (asked as it resolves).</summary>
        public bool? GiftPromised { get; set; }

        /// <summary>Where it was cast from (on the stack): rebound only works for a spell cast from the hand.</summary>
        public Zone? CastFrom { get; set; }

        /// <summary>"Becomes the color(s) of your choice" (Cerulean Wisps): the new colors until it leaves ("" = as printed).</summary>
        public string ColorNow { get; set; } = "";

        /// <summary>Exiled "until end of turn you may play it" (Chandra's +2): playable this turn only, then stays in exile.</summary>
        public int PlayableTurn { get; set; }

        /// <summary>An activated ability waiting on the stack (not a card): the card it's from (its id). 0 = a real card.</summary>
        public int AbilityOf { get; set; }
        public bool IsAbilityItem => AbilityOf != 0;

        /// <summary>A token copy made "except it isn't legendary" (Quantum Misalignment): shows a Not legendary pill.</summary>
        public bool NotLegendary { get; set; }

        /// <summary>A spell whose additional costs (discard a card, sacrifice …) were paid as it was cast: not asked again as it resolves.</summary>
        public bool CostsPaid { get; set; }
        /// <summary>The power and toughness of what was sacrificed to cast it ("X is the sacrificed creature's power").</summary>
        public int SacPower { get; set; }
        public int SacToughness { get; set; }

        /// <summary>
        /// A face-down permanent can be turned face up: it has morph, megamorph or disguise (for that cost), or it's a creature card
        /// (manifest, cloak: for its mana cost). Null when it can't (Obscuring Aether turned face down: an enchantment, no morph).
        /// </summary>
        public string? FaceUpCost
        {
            get
            {
                if (!FaceDown) return null;
                var m = System.Text.RegularExpressions.Regex.Match(Card.OracleText ?? "", @"(?m)^(Morph|Megamorph|Disguise)\s*((?:\{[^}]+\})+|—[^(\n]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (m.Success) return $"{m.Groups[1].Value} {m.Groups[2].Value.Trim()}";
                if (FaceType(0).Contains("Creature", StringComparison.OrdinalIgnoreCase)) return $"its mana cost {Card.ManaCost}".Trim();
                return null;
            }
        }

        /// <summary>"Loses all abilities until end of turn" (Humble): its abilities are greyed out until the turn ends.</summary>
        public bool LostAbilities => TempKeywords.Contains(LostAll) || StaticLostAll;
        /// <summary>Lost all abilities to a card on the battlefield ("Creatures lose all abilities"), counted again each time the table refreshes.</summary>
        public bool StaticLostAll { get; set; }
        public const string LostAll = "Lost all abilities";

        /// <summary>Its owner, when another player controls it (Gix's free cards); -1: the player it sits with owns it.</summary>
        public int OwnerSeat { get; set; } = -1;
        /// <summary>Mutating onto the top (true) or underneath.</summary>
        public bool PendingOnTop { get; set; }

        /// <summary>An Aura (the face that's up).</summary>
        public bool IsAura => FaceType(BackUp ? 1 : 0).Contains("Aura", StringComparison.OrdinalIgnoreCase);

        /// <summary>Equipment or a Fortification.</summary>
        public bool IsEquipment => FaceType(BackUp ? 1 : 0) is var t &&
                                   (t.Contains("Equipment", StringComparison.OrdinalIgnoreCase) || t.Contains("Fortification", StringComparison.OrdinalIgnoreCase));

        /// <summary>Has mutate (read from its rules text).</summary>
        public bool HasMutate => Card.OracleText.Replace("\r", "").Split('\n')
                                     .Any(l => l.TrimStart().StartsWith("Mutate", StringComparison.OrdinalIgnoreCase));

        /// <summary>When it went on the stack (higher = later = resolves first).</summary>
        public int StackOrder { get; set; }

        /// <summary>Position on the battlefield, 0–1 across and down (so it holds when the window is resized).</summary>
        public double X { get; set; }
        public double Y { get; set; }

        // ── Read from the printing ───────────────────────────────────────
        public string ScryfallId => Card.ScryfallId;

        /// <summary>A second picture to turn over to (double-faced cards and tokens).</summary>
        public bool HasBack => !string.IsNullOrEmpty(Card.ImageBackUrl);

        /// <summary>A modal double-faced card (spell // land and the like): played on either face.</summary>
        public bool IsModal => Layout.Equals("modal_dfc", StringComparison.OrdinalIgnoreCase);

        /// <summary>A Kamigawa flip card (the other half printed upside down).</summary>
        public bool CanFlip => Layout.Equals("flip", StringComparison.OrdinalIgnoreCase);

        /// <summary>The name of one face (0 = front, 1 = back).</summary>
        public string FaceName(int side) => FaceValue(Card.Name, side);

        /// <summary>The type line of one face.</summary>
        public string FaceType(int side) => FaceValue(Card.TypeLine, side);

        private static string FaceValue(string value, int side)
        {
            var sides = CardFaces.Sides(value);
            return side < sides.Length && sides[side] != CardFaces.None ? sides[side] : sides[0];
        }

        /// <summary>The face showing now (on the battlefield): "Delver of Secrets", "Insectile Aberration".</summary>
        public string ShownName => FaceName(BackUp ? 1 : 0);

        /// <summary>A land (the face that's up; a land // spell card counts by the face it's played on).</summary>
        public bool IsLandNow => FaceType(BackUp ? 1 : 0).Contains("Land", StringComparison.OrdinalIgnoreCase);

        /// <summary>A land on its front: for the opening-hand count.</summary>
        public bool IsLandFront => FaceType(0).Contains("Land", StringComparison.OrdinalIgnoreCase);

        /// <summary>A land on either face (a modal spell // land card counts as both).</summary>
        public bool IsLandEitherFace => Card.TypeLine.Contains("Land", StringComparison.OrdinalIgnoreCase);

        /// <summary>"+1/+1 ×3 · Loyalty ×4".</summary>
        public string CountersText =>
            string.Join(" · ", Counters.Where(c => c.Value > 0).Select(c => $"{c.Key} ×{c.Value}"));

        /// <summary>Everything that changed during play goes back to how a card is printed (it left the battlefield).</summary>
        /// <summary>Abilities it gained for good ("This Saga gains "{T}: Add {C}.""): one per line, read as its own text. Empty: none.</summary>
        public string Gained { get; set; } = "";

        /// <summary>"As this enters, choose a card name": the name chosen. Empty: none.</summary>
        public string ChosenName { get; set; } = "";

        /// <summary>"As this Aura enters, choose a color": "Blue". Empty: none. Read in its text for "the chosen color".</summary>
        public string ChosenColor { get; set; } = "";

        /// <summary>Discarded with madness: in exile, castable for its madness cost (<see cref="ManaPayment.CostOf"/> asks that instead).</summary>
        public bool Madness { get; set; }

        public void Reset()
        {
            Gained = "";
            ChosenName = "";
            ChosenColor = "";
            Madness = false;
            StaticLegendary = false;
            Tapped = false;
            BackUp = false;
            FaceDown = false;
            Flipped = false;
            Damage = 0;
            PowerMod = 0;
            ToughnessMod = 0;
            TempKeywords.Clear();
            LoyaltyUsedTurn = 0;
            AttachedTo = 0;
            MergedInto = 0;
            PendingTarget = 0;
            PendingMutate = false;
            PendingTapped = false;
            Attacking = false;
            AttackTarget = 0;
            Blocking = 0;
            BlockOrder = 0;
            ExileIfDies = false;
            DealtCombat = false;
            Animated = "";
            NoSickness = false;
            Counters.Clear();
            ChosenX = 0;
            GiftPromised = null;
            CastFrom = null;
            CostsPaid = false;
            SacPower = SacToughness = 0;
            ColorNow = "";
            ExiledWith = 0;
            StaticPower = StaticToughness = 0;
            AttachedPower = AttachedToughness = 0;                     // off the battlefield: no Equipment's +1/+1 left on its P/T
            StaticFrom = new List<string>();
        }

        /// <summary>The rules text of the face that's up.</summary>
        public string ShownText
        {
            get
            {
                var sides = CardFaces.TextSides(Card.OracleText);
                int s = BackUp ? 1 : 0;
                string text = s < sides.Length ? sides[s] : sides[0];
                if (ChosenColor.Length > 0) text = text.Replace("the chosen color", ChosenColor.ToLowerInvariant());   // "protection from the chosen color"
                return Gained.Length > 0 ? text + "\n" + Gained : text;
            }
        }

        /// <summary>An instant or sorcery (on the face that's up): goes to the graveyard when it resolves.</summary>
        public bool IsInstantOrSorceryNow
        {
            get
            {
                string t = FaceType(BackUp ? 1 : 0);
                return t.Contains("Instant", StringComparison.OrdinalIgnoreCase) || t.Contains("Sorcery", StringComparison.OrdinalIgnoreCase);
            }
        }

        /// <summary>A basic land (Forest, Plains, Wastes, Snow-Covered Island …): piled together with others of its name on the table.</summary>
        public bool IsBasicLand => Card.TypeLine.Contains("Basic", StringComparison.OrdinalIgnoreCase) &&
                                   Card.TypeLine.Contains("Land", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Where it sits when played: lands along the bottom; non-creature
        /// artifacts and enchantments (Auras too, until they can be attached) in the row above the lands;
        /// everything else (creatures, planeswalkers, battles) along the top.
        /// </summary>
        public Lane Lane
        {
            get
            {
                string t = TypeNow;
                bool Has(string w) => t.Contains(w, StringComparison.OrdinalIgnoreCase);
                if (Has("Land") && !Has("Creature")) return Lane.Land;
                if ((Has("Artifact") || Has("Enchantment")) && !Has("Creature")) return Lane.Support;
                return Lane.Top;
            }
        }

        /// <summary>A creature (the face that's up).</summary>
        public bool IsCreatureNow => TypeNow.Contains("Creature", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Made a creature by an effect ("They become 6/6 Elemental creatures. They're still lands", Nissa): "6/6|Elemental|forever"
        /// or "3/3|Elemental|eot" (until end of turn). Empty: as printed.
        /// </summary>
        public string Animated { get; set; } = "";

        /// <summary>The type line now: as printed, plus "Creature — Elemental" while it's been made a creature.</summary>
        public string TypeNow => (StaticLegendary && !FaceDown && !FaceType(BackUp ? 1 : 0).Contains("Legendary", StringComparison.OrdinalIgnoreCase) ? "Legendary " : "") + TypeBase;

        private string TypeBase => FaceDown ? "Creature" : Animated.Length == 0 ? FaceType(BackUp ? 1 : 0)
            : FaceType(BackUp ? 1 : 0) + " Creature" + (Animated.Split('|') is { Length: > 1 } ap && ap[1].Length > 0 ? " — " + ap[1] : "");

        /// <summary>Legendary because of a card on the battlefield ("All nonland permanents are legendary"), counted again each refresh.</summary>
        public bool StaticLegendary { get; set; }

        private int? AnimatedPart(int i) =>
            Animated.Length > 0 && Animated.Split('|')[0].Split('/') is { Length: 2 } pt && int.TryParse(pt[i], out int v) ? v
            : StaticBase.Split('/') is { Length: 2 } sb && int.TryParse(sb[i], out int b) ? b : null;

        /// <summary>Base power and toughness from an Aura on it ("Enchanted creature is … with base power and toughness 0/1"): "0/1". Empty: none.</summary>
        public string StaticBase { get; set; } = "";

        /// <summary>Toughness now, with +1/+1 and -1/-1 counters and until-end-of-turn changes (a printed * as the table counted it; null when it couldn't).</summary>
        public int? ToughnessNow => FaceDown ? 2 + CounterBoost(1) + ToughnessMod + AttachedToughness + StaticToughness : (AnimatedPart(1) ?? Printed(Card.Toughness) ?? WithStar(Card.Toughness, StarToughness)) is int n ? n + CounterBoost(1) + ToughnessMod + AttachedToughness + StaticToughness : null;

        /// <summary>Power now, the same way.</summary>
        public int? PowerNow => FaceDown ? 2 + CounterBoost(0) + PowerMod + AttachedPower + StaticPower : (AnimatedPart(0) ?? Printed(Card.Power) ?? WithStar(Card.Power, StarPower)) is int n ? n + CounterBoost(0) + PowerMod + AttachedPower + StaticPower : null;

        /// <summary>What its Auras and Equipment give it ("Enchanted creature gets +1/+1", a Monster Role), counted by the table.</summary>
        public int AttachedPower { get; set; }
        public int AttachedToughness { get; set; }

        /// <summary>What the table's lords and anthems give it now ("Other Goblins you control get +1/+1"), counted by the table (<see cref="Statics"/>).</summary>
        /// <summary>In exile because of this card ("exile … until ~ leaves the battlefield"): its id. 0: not.</summary>
        public int ExiledWith { get; set; }

        public int StaticPower { get; set; }
        public int StaticToughness { get; set; }
        /// <summary>Which cards give it that ("Goblin Chieftain +1/+1"), for its tip.</summary>
        public List<string> StaticFrom { get; set; } = new();

        /// <summary>A printed * (Tarmogoyf's "*/1+*", a Lhurgoyf's "*/*") as the table counted it from its rules text (<see cref="Stars"/>): null when it couldn't.</summary>
        public int? StarPower { get; set; }
        public int? StarToughness { get; set; }

        /// <summary>Its power or toughness has a * in it (the face that's up).</summary>
        public bool HasStar => Face(Card.Power).Contains('*') || Face(Card.Toughness).Contains('*');

        private string Face(string value)
        {
            var t = CardFaces.Sides(value);
            int s = BackUp ? 1 : 0;
            return s < t.Length ? t[s] : t.Length > 0 ? t[0] : "";
        }

        /// <summary>"*" → the count; "1+*" → 1 plus it; "*+1" the same.</summary>
        private int? WithStar(string value, int? star)
        {
            if (star is not int s) return null;
            var m = System.Text.RegularExpressions.Regex.Match(Face(value).Replace(" ", ""), @"^(?:(\d+)\+)?\*(?:\+(\d+))?$");
            if (!m.Success) return null;
            return s + (m.Groups[1].Success ? int.Parse(m.Groups[1].Value) : 0) + (m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0);
        }

        /// <summary>The printed number on the face that's up (null for * or none).</summary>
        private int? Printed(string value)
        {
            var t = CardFaces.Sides(value);
            int s = BackUp ? 1 : 0;
            string v = s < t.Length ? t[s] : t[0];
            return int.TryParse(v, out int n) ? n : null;
        }

        /// <summary>What its P/T counters add to power (0) or toughness (1): +1/+1, -1/-1, +1/+0 (Clockwork Avian), +0/+1, +2/+2 …</summary>
        private int CounterBoost(int part)
        {
            int sum = 0;
            foreach (var kv in Counters)
            {
                var m = System.Text.RegularExpressions.Regex.Match(kv.Key.Trim(), @"^([+-]\d+)/([+-]\d+)$");
                if (m.Success) sum += int.Parse(m.Groups[part + 1].Value) * kv.Value;
            }
            return sum;
        }

        /// <summary>Power and toughness differ from what's printed (counters or until-end-of-turn changes).</summary>
        public bool PowerToughnessChanged => IsCreatureNow && (CounterBoost(0) != 0 || CounterBoost(1) != 0 || AttachedPower != 0 || AttachedToughness != 0 || StaticPower != 0 || StaticToughness != 0 || PowerMod != 0 || ToughnessMod != 0);

        /// <summary>
        /// The counters it enters the battlefield with, from the face that's up:
        /// ("Loyalty", 4) for a planeswalker, ("Defense", 5) for a battle; null for anything else.
        /// </summary>
        public (string Kind, int Count)? EntersWith
        {
            get
            {
                string t = FaceType(BackUp ? 1 : 0);
                string kind = t.Contains("Planeswalker", StringComparison.OrdinalIgnoreCase) ? "Loyalty"
                            : t.Contains("Battle", StringComparison.OrdinalIgnoreCase) ? "Defense" : "";
                if (kind.Length == 0) return null;
                var sides = CardFaces.Sides(Loyalty);
                int s = BackUp ? 1 : 0;
                string v = s < sides.Length ? sides[s] : sides[0];
                if ((!int.TryParse(v, out int n) || n <= 0) && sides.Length > 1)
                    int.TryParse(sides.FirstOrDefault(x => int.TryParse(x, out _)) ?? "", out n);   // a one-sided value printed for the other face
                return n > 0 ? (kind, n) : null;
            }
        }

        public GameCard Clone() => new()
        {
            Id = Id, Card = Card, CopiedFrom = CopiedFrom, Layout = Layout, Seat = Seat, IsToken = IsToken, IsCommander = IsCommander, Loyalty = Loyalty,
            PowerMod = PowerMod, ToughnessMod = ToughnessMod, EnteredTurn = EnteredTurn,
            TempKeywords = new List<string>(TempKeywords), LoyaltyUsedTurn = LoyaltyUsedTurn,
            StarPower = StarPower, StarToughness = StarToughness,
            Attacking = Attacking, AttackTarget = AttackTarget, Blocking = Blocking, BlockOrder = BlockOrder, ExileIfDies = ExileIfDies, DealtCombat = DealtCombat,
            Tapped = Tapped, BackUp = BackUp, FaceDown = FaceDown, Flipped = Flipped, Damage = Damage, StackOrder = StackOrder,
            AttachedTo = AttachedTo, MergedInto = MergedInto, PendingTarget = PendingTarget, PendingMutate = PendingMutate, PendingOnTop = PendingOnTop, PendingTapped = PendingTapped, ChosenX = ChosenX, GiftPromised = GiftPromised, CastFrom = CastFrom, AbilityOf = AbilityOf, NotLegendary = NotLegendary, CostsPaid = CostsPaid, SacPower = SacPower, SacToughness = SacToughness, ColorNow = ColorNow, PlayableTurn = PlayableTurn, Animated = Animated, OwnerSeat = OwnerSeat, NoSickness = NoSickness, AttachedPower = AttachedPower, AttachedToughness = AttachedToughness, StaticPower = StaticPower, StaticToughness = StaticToughness, ExiledWith = ExiledWith, StaticFrom = new List<string>(StaticFrom), Gained = Gained, ChosenName = ChosenName, ChosenColor = ChosenColor, Madness = Madness, StaticLegendary = StaticLegendary, StaticLostAll = StaticLostAll, StaticBase = StaticBase,
            Counters = new Dictionary<string, int>(Counters, StringComparer.OrdinalIgnoreCase),
            X = X, Y = Y,
        };

        public override string ToString() => ShownName;
    }
}
