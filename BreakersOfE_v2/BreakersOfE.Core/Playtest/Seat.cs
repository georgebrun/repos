using System;
using System.Collections.Generic;
using System.Linq;
using BreakersOfE.Models;

namespace BreakersOfE.Playtest
{
    /// <summary>
    /// One player at the table: their deck's cards in each zone, life, and
    /// the mulligan. Lists run top first: Library[0] is the top card,
    /// Graveyard[0] the last card put there.
    /// </summary>
    public sealed class Seat
    {
        public int Index { get; init; }
        public string Name { get; set; } = "You";
        public string DeckName { get; set; } = "";
        /// <summary>The deck's id (its sleeves and playmat follow it).</summary>
        public string DeckId { get; set; } = "";
        public bool IsCommanderGame { get; set; }

        /// <summary>Ascend: got the city's blessing (ten or more permanents with a card with ascend). Kept the rest of the game.</summary>
        public bool CityBlessing { get; set; }

        public int Life { get; set; } = 20;

        // The log's grammar: "You have 3 poison" but "George has 3 poison".
        public bool IsYou => Name.Equals("You", StringComparison.OrdinalIgnoreCase);
        /// <summary>"have" for You, else "has".</summary>
        public string Has => IsYou ? "have" : "has";
        /// <summary>"play" for You, else "plays".</summary>
        public string Plays => IsYou ? "play" : "plays";
        /// <summary>"Your" for You, else "George's".</summary>
        public string Whose => IsYou ? "Your" : Game.Poss(Name);
        /// <summary>"your" / "George's" inside a sentence (the name keeps its capital).</summary>
        public string WhoseInLine => IsYou ? "your" : Game.Poss(Name);
        public int StartingLife { get; set; } = 20;

        public List<GameCard> Library { get; set; } = new();
        public List<GameCard> Hand { get; set; } = new();
        public List<GameCard> Battlefield { get; set; } = new();
        public List<GameCard> Graveyard { get; set; } = new();
        public List<GameCard> Exile { get; set; } = new();
        public List<GameCard> Command { get; set; } = new();
        public List<GameCard> Sideboard { get; set; } = new();
        public List<GameCard> Stack { get; set; } = new();

        /// <summary>This turn: creatures of this player's that died ("Activate only if a creature died this turn").</summary>
        public int CreaturesDied { get; set; }

        /// <summary>This turn: spells this player cast, and of those noncreature, and instants and sorceries ("Activate only if you've cast …").</summary>
        public int SpellsCast { get; set; }

        /// <summary>This turn: the type lines of the spells this player cast ("The first historic spell you cast each turn …").</summary>
        public List<string> CastTypes { get; set; } = new();

        /// <summary>Life lost this turn ("for each 1 life your opponents have lost this turn", "unless an opponent lost life this turn").</summary>
        public int LifeLostThisTurn { get; set; }

        /// <summary>Lands played this turn (not put onto the battlefield by an effect), and extra land plays a spell gave this turn.</summary>
        public int LandsPlayedThisTurn { get; set; }
        public int ExtraLandsThisTurn { get; set; }
        public int NoncreatureCast { get; set; }
        public int InstantSorceryCast { get; set; }

        /// <summary>This turn: this player attacked ("Activate only if you attacked this turn").</summary>
        public bool AttackedThisTurn { get; set; }

        /// <summary>Tried to draw from an empty library (that loses the game).</summary>
        public bool DrewFromEmpty { get; set; }

        /// <summary>Combat damage taken from each commander (by the commander's card id): 21 from one loses the game.</summary>
        public Dictionary<int, int> CommanderDamage { get; set; } = new();

        // ── Counters on you ──────────────────────────────────────────────
        public int Poison { get; set; }
        public int Energy { get; set; }
        public int Experience { get; set; }

        // ── Mana pool ────────────────────────────────────────────────────
        /// <summary>Unspent mana by kind ("W", "U", "B", "R", "G", "C"). Empties as steps end (unless something keeps it).</summary>
        public Dictionary<string, int> Mana { get; set; } = new();

        /// <summary>Keep this turn's mana as steps end (a card's "this mana doesn't empty until end of turn"): off again at the cleanup.</summary>
        public bool KeepManaThisTurn { get; set; }

        public int ManaTotal => Mana.Values.Sum();

        /// <summary>"Sacrifice it at the beginning of the next end step" and the like: logged when the end step comes.</summary>
        public List<string> AtNextEndStep { get; set; } = new();

        /// <summary>The emblems this player has ("You have no maximum hand size."): kept in the command zone for the game.</summary>
        public List<string> Emblems { get; set; } = new();

        /// <summary>Who gave each emblem (the planeswalker's name, by the same index as <see cref="Emblems"/>): finds its emblem card.</summary>
        public List<string> EmblemFrom { get; set; } = new();

        /// <summary>An emblem or a permanent says "You have no maximum hand size".</summary>
        public bool NoMaxHandSize =>
            Emblems.Any(e => e.Contains("no maximum hand size", StringComparison.OrdinalIgnoreCase)) ||
            Battlefield.Any(o => !o.FaceDown && (o.ShownText ?? "").Contains("You have no maximum hand size", StringComparison.OrdinalIgnoreCase));

        /// <summary>"Draw a card at the beginning of the next turn's upkeep": logged when the upkeep comes.</summary>
        public List<string> AtNextUpkeep { get; set; } = new();

        /// <summary>Spells exiled by rebound (card ids): offered to cast free at this player's next upkeep.</summary>
        public List<int> Rebound { get; set; } = new();

        /// <summary>Turns this player still skips ("Target player skips their next two turns"): no untap, upkeep or draw.</summary>
        public int SkipTurns { get; set; }

        /// <summary>This player lost (an upkeep cost unpaid, a Pact): the game is over, the other seat wins.</summary>
        public bool Lost { get; set; }

        /// <summary>"{G}{G}{W}" (nothing: "empty").</summary>
        public string ManaText => ManaTotal == 0 ? "empty"
            : string.Concat(ManaSources.Colors.SelectMany(m => Enumerable.Repeat("{" + m + "}", Mana.GetValueOrDefault(m))));

        /// <summary>The deck's Tokens part: what the Tokens button offers.</summary>
        public List<DeckCard> Tokens { get; set; } = new();

        // ── The opening hand ─────────────────────────────────────────────
        public int Mulligans { get; set; }

        /// <summary>Playing with the top card of the library revealed (Courser of Kruphix, Future Sight …).</summary>
        public bool TopRevealed { get; set; }

        /// <summary>The opening hand is kept (no more mulligans).</summary>
        public bool Kept { get; set; }

        /// <summary>After keeping a mulliganed hand: cards still to put on the bottom.</summary>
        public int BottomPending { get; set; }

        /// <summary>Times each commander (by card id) has been cast from the command zone: tax = 2 each.</summary>
        public Dictionary<int, int> CommanderCasts { get; set; } = new();

        public int CommanderTax(GameCard c) => 2 * CommanderCasts.GetValueOrDefault(c.Id);

        public List<GameCard> ZoneList(Zone z) => z switch
        {
            Zone.Library => Library,
            Zone.Hand => Hand,
            Zone.Battlefield => Battlefield,
            Zone.Graveyard => Graveyard,
            Zone.Exile => Exile,
            Zone.Command => Command,
            Zone.Sideboard => Sideboard,
            Zone.Stack => Stack,
            _ => throw new ArgumentOutOfRangeException(nameof(z)),
        };

        public static readonly Zone[] AllZones =
            { Zone.Library, Zone.Hand, Zone.Battlefield, Zone.Graveyard, Zone.Exile, Zone.Command, Zone.Sideboard, Zone.Stack };

        /// <summary>Where a card is now (null when it isn't this seat's any more: a token that left the battlefield).</summary>
        public Zone? ZoneOf(GameCard c)
        {
            foreach (var z in AllZones)
                if (ZoneList(z).Any(x => x.Id == c.Id)) return z;
            return null;
        }

        /// <summary>The live card with this id (cards are copied for Undo, so match by id).</summary>
        public GameCard? Find(int id)
        {
            foreach (var z in AllZones)
                foreach (var c in ZoneList(z))
                    if (c.Id == id) return c;
            return null;
        }

        public Seat Clone()
        {
            List<GameCard> Copy(List<GameCard> l) => l.Select(c => c.Clone()).ToList();
            return new Seat
            {
                Index = Index, Name = Name, DeckName = DeckName, DeckId = DeckId, IsCommanderGame = IsCommanderGame,
                Life = Life, StartingLife = StartingLife,
                Library = Copy(Library), Hand = Copy(Hand), Battlefield = Copy(Battlefield),
                Graveyard = Copy(Graveyard), Exile = Copy(Exile), Command = Copy(Command), Sideboard = Copy(Sideboard),
                Stack = Copy(Stack), Poison = Poison, Energy = Energy, Experience = Experience,
                Mana = new Dictionary<string, int>(Mana), KeepManaThisTurn = KeepManaThisTurn,
                AtNextEndStep = new List<string>(AtNextEndStep), AtNextUpkeep = new List<string>(AtNextUpkeep), Emblems = new List<string>(Emblems), EmblemFrom = new List<string>(EmblemFrom),
                Rebound = new List<int>(Rebound), SkipTurns = SkipTurns, Lost = Lost,
                Tokens = Tokens,
                Mulligans = Mulligans, Kept = Kept, BottomPending = BottomPending, TopRevealed = TopRevealed,
                CommanderCasts = new Dictionary<int, int>(CommanderCasts),
                CreaturesDied = CreaturesDied, AttackedThisTurn = AttackedThisTurn,
                SpellsCast = SpellsCast, CastTypes = new List<string>(CastTypes), LifeLostThisTurn = LifeLostThisTurn, LandsPlayedThisTurn = LandsPlayedThisTurn, ExtraLandsThisTurn = ExtraLandsThisTurn, NoncreatureCast = NoncreatureCast, InstantSorceryCast = InstantSorceryCast,
                DrewFromEmpty = DrewFromEmpty, CommanderDamage = new Dictionary<int, int>(CommanderDamage),
            };
        }
    }
}
