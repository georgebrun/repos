using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using BreakersOfE.Models;

namespace BreakersOfE.Playtest
{
    /// <summary>When unspent mana leaves the pool.</summary>
    public enum ManaEmptying
    {
        /// <summary>As each step and phase ends (the rules, 500.4).</summary>
        EveryStep,
        /// <summary>Only at the end of the turn (the cleanup).</summary>
        EndOfTurn,
        /// <summary>Never: it stays until you spend it or empty it.</summary>
        Never,
    }

    /// <summary>Where in a zone a card goes.</summary>
    public enum Place { Top, Bottom }

    /// <summary>
    /// The steps of a turn the table shows. Untap happens as a new turn
    /// starts (it has nothing to stop for); Cleanup happens as the end step is left.
    /// </summary>
    public enum Phase { Upkeep, Draw, Main1, Combat, Main2, End }

    /// <summary>
    /// A game at the playtest table: the seats, the turn, the log, and every
    /// move a player can make. Each move can be undone. No screen code: the
    /// table window draws <see cref="Seats"/> and calls these methods, and
    /// redraws on <see cref="Changed"/>.
    ///
    /// Stage 1 plays one seat (goldfish); the game already holds any number,
    /// for the opponent later and for the Raspberry Pi table.
    /// </summary>
    public sealed class Game
    {
        public const int HandSize = 7;

        public List<Seat> Seats { get; private set; } = new();
        public int Turn { get; private set; } = 1;

        /// <summary>The step of the turn now. A game starts in the first main phase (the first turn has no draw).</summary>
        public Phase Phase { get; private set; } = Phase.Main1;

        /// <summary>The steps entered by the last step / turn move, in order (for "at the beginning of …" reminders).</summary>
        public List<Phase> LastPassed { get; private set; } = new();

        private int _stackCounter;

        /// <summary>What happened, newest last ("Turn 3", "Drew Forest", "Cast Llanowar Elves").</summary>
        public List<string> Log { get; private set; } = new();

        /// <summary>Raised after every change (and after Undo).</summary>
        public event Action? Changed;

        /// <summary>Raised for each new log line.</summary>
        public event Action<string>? Logged;

        /// <summary>The first mulligan is free for players whose deck is Commander-style (each player by their own deck's format).</summary>
        public bool FreeFirstMulligan { get; set; } = true;

        private int _nextId = 1;

        // ── Undo ─────────────────────────────────────────────────────────
        private sealed record Snapshot(string What, List<Seat> Seats, int Turn, int LogCount, Phase Phase, int StackCounter, int ActiveSeat);

        // ── Whose turn ───────────────────────────────────────────────────
        /// <summary>The seat whose turn it is (0 in a game on your own). Passes round the table at each new turn.</summary>
        public int ActiveSeat { get; private set; }

        /// <summary>The player whose turn it is.</summary>
        public Seat Active => Seats[Math.Clamp(ActiveSeat, 0, Math.Max(0, Seats.Count - 1))];

        /// <summary>A card anywhere at the table, any player's (ids are never shared).</summary>
        public GameCard? FindAny(int id)
        {
            foreach (var s in Seats)
                if (s.Find(id) is { } c) return c;
            return null;
        }

        /// <summary>Everyone but this player.</summary>
        public IEnumerable<Seat> Others(Seat seat) =>
            _onlyOpponent >= 0 && _onlyOpponent < Seats.Count && _onlyOpponent != seat.Index ? new[] { Seats[_onlyOpponent] }
                                                                                           : Seats.Where(s => s.Index != seat.Index);

        /// <summary>While a "target opponent" card resolves: the opponent picked (the other players aren't touched). -1: none.</summary>
        private int _onlyOpponent = -1;

        /// <summary>The other players lose life (an opponent's damage); on your own, it's logged.</summary>
        private int HurtOthers(Seat seat, int n, string why)
        {
            var others = Others(seat).ToList();
            if (others.Count == 0) { Write($"{why}: no opponent at the table (theirs to count)."); return 0; }
            bool damage = why.Contains("damage", StringComparison.OrdinalIgnoreCase);
            int lost = 0;
            foreach (var o in others) { int before = o.Life; if (damage) DamagePlayer(o, n); else ChangeLife(o, -n); lost += before - o.Life; }
            return damage ? lost : n * others.Count;
        }

        /// <summary>
        /// Damage to a player: their life goes down by it, unless an emblem holds it at 1 ("If you control a creature, damage
        /// that would reduce your life total to less than 1 reduces it to 1 instead", Serra the Benevolent) and they control a creature.
        /// </summary>
        private void DamagePlayer(Seat seat, int n)
        {
            if (n <= 0) return;
            if (seat.Life - n < 1 && seat.Emblems.Any(CardRules.LifeFloor) &&
                seat.Battlefield.Any(o => o.IsCreatureNow && o.MergedInto == 0))
            {
                int take = Math.Max(0, seat.Life - 1);
                if (take > 0) ChangeLife(seat, -take);
                Write($"{seat.Whose} emblem: the damage would bring {(seat.IsYou ? "you" : "them")} below 1, so life stays at {seat.Life}.");
                return;
            }
            ChangeLife(seat, -n);
        }

        /// <summary>A player picked as a target: -100 - their seat (one named player at a table of any size).</summary>
        public static int PlayerTarget(int seatIndex) => -100 - seatIndex;

        /// <summary>
        /// The players a target means: -1 you, -100 - n the player at seat n, -3 every player, the players ticked
        /// ("any number of target players", "two target players"); otherwise (-2) the other players.
        /// </summary>
        private List<Seat> PlayersFor(Seat seat, int target)
        {
            if (_playerTargets.Count > 0) return _playerTargets.Select(i => Seats[i]).ToList();
            if (target == -4) return new List<Seat>();                         // "any number of target players": none picked
            if (target <= -100 && -target - 100 < Seats.Count) return new List<Seat> { Seats[-target - 100] };
            if (target == -1 || Seats.Count == 1) return new List<Seat> { seat };
            if (target == -3) return Seats.ToList();
            return Others(seat).ToList();
        }

        /// <summary>One player a target means (the first, when it means several).</summary>
        private Seat PlayerFor(Seat seat, int target) => PlayersFor(seat, target).FirstOrDefault() ?? seat;

        /// <summary>The players ticked for this card ("any number of target players"): seat numbers.</summary>
        private List<int> _playerTargets = new();

        /// <summary>Damage to one target: a card id on the battlefield (anyone's), -1 = you, -2 = the other players, -100 - n one player.</summary>
        private void DamageTo(Seat seat, int target, int n, string source)
        {
            if (n <= 0) return;
            if (target <= -100 && -target - 100 < Seats.Count) { var hit = Seats[-target - 100]; Write($"{source} deals {n} damage to {hit.Name}."); DamagePlayer(hit, n); }
            else if (target == -1) DamagePlayer(seat, n);
            else if (target == -2) HurtOthers(seat, n, $"{source} deals {n} damage to an opponent");
            else if (FindAny(target) is { } o && Seats[o.Seat].ZoneOf(o) == Zone.Battlefield) MarkDamage(o, n);
        }

        /// <summary>The power of the card using the ability, and of the creature sacrificed to pay for it (as they were, before paying).</summary>
        private int _selfPower, _sacPower, _sacToughness;
        /// <summary>What was sacrificed for the ability now being done ("If the sacrificed creature was a Hamster").</summary>
        private GameCard? _sacCard;
        private readonly List<Snapshot> _undo = new();
        private const int UndoDepth = 100;

        public bool CanUndo => _undo.Count > 0;
        public string UndoWhat => _undo.Count > 0 ? _undo[^1].What : "";

        /// <summary>Before each move: remember the table so Undo can put it back.</summary>
        /// <summary>When unspent mana empties (the table's setting): every step as the rules say, at the end of the turn, or never.</summary>
        public ManaEmptying ManaEmpties { get; set; } = ManaEmptying.EndOfTurn;

        /// <summary>Inside one move made of several (tapping for mana and sacrificing): no undo step or redraw of their own.</summary>
        private int _batch;

        private void Remember(string what)
        {
            if (_batch > 0) return;
            _undo.Add(new Snapshot(what, Seats.Select(s => s.Clone()).ToList(), Turn, Log.Count, Phase, _stackCounter, ActiveSeat));
            if (_undo.Count > UndoDepth) { _undo.RemoveAt(0); _undoBase++; }
        }

        /// <summary>
        /// Moves dropped off the front of the undo list (it keeps the last <see cref="UndoDepth"/>). Marks count from the start of
        /// the game, so a mark taken before the list was trimmed still points at the same move (the cast and its lands: one Undo).
        /// </summary>
        private int _undoBase;

        /// <summary>A mark (<see cref="UndoMark"/>) as an index into the undo list now; -1 when that move is gone.</summary>
        private int UndoIndex(int mark) => mark - _undoBase;

        /// <summary>
        /// The last two moves as one for Undo (paying for a spell, then casting it): Undo takes both back, so the lands
        /// tapped to pay untap with the spell going back to the hand. <paramref name="mark"/> is the undo count before the first.
        /// </summary>
        public void JoinUndoSince(int mark)
        {
            mark = Math.Max(0, UndoIndex(mark));
            if (_undo.Count <= mark + 1) return;
            var first = _undo[mark];
            string what = _undo[^1].What;
            _undo.RemoveRange(mark + 1, _undo.Count - mark - 1);
            _undo[mark] = first with { What = what };
        }

        /// <summary>How many moves Undo has (to join the next ones with <see cref="JoinUndoSince"/>).</summary>
        public int UndoMark => _undoBase + _undo.Count;

        /// <summary>Take back the last move. False when there's nothing to undo.</summary>
        public bool Undo()
        {
            if (_undo.Count == 0) return false;
            var s = _undo[^1];
            _undo.RemoveAt(_undo.Count - 1);
            Seats = s.Seats;
            Turn = s.Turn;
            Phase = s.Phase;
            _stackCounter = s.StackCounter;
            ActiveSeat = s.ActiveSeat;
            LastPassed = new List<Phase>();
            if (Log.Count > s.LogCount) Log.RemoveRange(s.LogCount, Log.Count - s.LogCount);
            Write($"Undid: {s.What}");
            RefreshStars();
            Changed?.Invoke();
            return true;
        }

        private void Write(string line)
        {
            Log.Add(line);
            Logged?.Invoke(line);
        }

        /// <summary>Creatures that died during this move (sacrificed, destroyed …): their "When ~ dies" is reminded as the move ends.</summary>
        private readonly List<GameCard> _diedPending = new();
        /// <summary>Deaths already reminded during this move (combat, lethal damage): not reminded twice.</summary>
        private readonly HashSet<int> _deathReminded = new();

        /// <summary>"When ~ dies", "whenever a creature dies": reminded once for each creature that died.</summary>
        private void RemindDeaths(IReadOnlyList<GameCard> died)
        {
            var fresh = died.Where(d => _deathReminded.Add(d.Id)).ToList();
            if (fresh.Count > 0) Remind(Reminders.Deaths(Seats, fresh));
        }

        private void Done()
        {
            if (_batch == 0 && _diedPending.Count > 0)
            {
                var died = _diedPending.ToList();
                _diedPending.Clear();
                RemindDeaths(died);
            }
            if (_batch == 0) _deathReminded.Clear();
            if (_batch == 0)
            {
                RefreshStars();
                Changed?.Invoke();
            }
        }

        /// <summary>Every creature with a * in its power or toughness: counted again from the table as it is now (<see cref="Stars"/>).</summary>
        public void RefreshStars()
        {
            foreach (var s in Seats)
                foreach (var c in s.Battlefield)
                {
                    // "Enchanted creature gets +1/+1" (a Monster Role), "Equipped creature gets +2/+0": from what's attached to it.
                    int ap = 0, at = 0;
                    foreach (var o in Seats.SelectMany(x => x.Battlefield).Where(o => o.AttachedTo == c.Id && !o.FaceDown))
                        foreach (var line in CardRules.Lines(o))
                        {
                            var m = Regex.Match(line, @"^(?:Enchanted|Equipped) creature gets ([+-]\d+)/([+-]\d+)(?=\.|,| and |$)(?!.*\bfor each\b)", RegexOptions.IgnoreCase);
                            if (m.Success) { ap += int.Parse(m.Groups[1].Value); at += int.Parse(m.Groups[2].Value); }
                        }
                    c.AttachedPower = ap; c.AttachedToughness = at;
                    if (!c.HasStar) { c.StarPower = c.StarToughness = null; continue; }
                    (c.StarPower, c.StarToughness) = Stars.Count(c, s, Seats);
                }
        }

        // ── Starting ─────────────────────────────────────────────────────
        /// <summary>
        /// Sit a deck down: commanders to the command zone, the main deck
        /// shuffled into the library, the sideboard and tokens set aside, and
        /// an opening hand of 7. <paramref name="layouts"/> gives each
        /// printing's Scryfall layout by ScryfallId (from the card pool).
        /// </summary>
        public Seat AddSeat(Deck deck, string playerName, int startingLife,
                            IReadOnlyDictionary<string, string>? layouts = null,
                            IReadOnlyDictionary<string, string>? loyalties = null)
        {
            var seat = new Seat
            {
                Index = Seats.Count,
                Name = playerName,
                DeckName = deck.Name,
                DeckId = deck.DeckId ?? "",
                IsCommanderGame = deck.DeckType != DeckType.Standard && deck.DeckType != DeckType.Limited,
                Life = startingLife,
                StartingLife = startingLife,
            };
            string LayoutOf(DeckCard c) =>
                layouts != null && layouts.TryGetValue(c.ScryfallId ?? "", out var l) ? l : "";

            foreach (var line in deck.Cards)
            {
                if (line.IsTokenLine)
                {
                    seat.Tokens.Add(line);
                    continue;
                }
                bool commander = line.IsCommander || line.Category == DeckCardCategory.Commander;
                int copies = Math.Max(1, line.TotalQuantity);
                for (int i = 0; i < copies; i++)
                {
                    var gc = new GameCard
                    {
                        Id = _nextId++, Card = line, Layout = LayoutOf(line), Seat = seat.Index,
                        IsCommander = commander,
                        Loyalty = loyalties != null && loyalties.TryGetValue(line.ScryfallId ?? "", out var lo) ? lo : "",
                    };
                    if (commander) seat.Command.Add(gc);
                    else if (line.Category == DeckCardCategory.Sideboard) seat.Sideboard.Add(gc);
                    else seat.Library.Add(gc);
                }
            }
            Seats.Add(seat);
            ShuffleList(seat.Library);
            Write($"{seat.Name}: {deck.Name} ({seat.Library.Count + seat.Command.Count} cards). Shuffled.");
            DrawCore(seat, HandSize);
            Write($"{seat.Name} drew an opening hand of {seat.Hand.Count}.");
            Done();
            return seat;
        }

        // ── Library ──────────────────────────────────────────────────────
        private static void ShuffleList(List<GameCard> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = RandomNumberGenerator.GetInt32(i + 1);         // fair, not System.Random
                (list[i], list[j]) = (list[j], list[i]);
            }
        }

        public void Shuffle(Seat seat)
        {
            Remember("Shuffle");
            ShuffleList(seat.Library);
            Write($"{seat.Name} shuffled the library.");
            Done();
        }

        private int DrawCore(Seat seat, int n)
        {
            int drawn = 0;
            for (; drawn < n && seat.Library.Count > 0; drawn++)
            {
                var c = seat.Library[0];
                seat.Library.RemoveAt(0);
                seat.Hand.Add(c);
            }
            if (drawn < n) seat.DrewFromEmpty = true;                     // drawing from an empty library loses the game
            return drawn;
        }

        /// <summary>Draw <paramref name="n"/> cards. Fewer when the library runs out (logged).</summary>
        public int Draw(Seat seat, int n = 1)
        {
            if (n <= 0) return 0;
            Remember(n == 1 ? "Draw" : $"Draw {n}");
            int got = DrawCore(seat, n);
            if (got == 1 && n == 1) Write($"{seat.Name} drew a card.");
            else if (got > 0) Write($"{seat.Name} drew {got} cards.");
            if (got < n) Write($"{seat.Whose} library is empty: couldn't draw {n - got} (that loses the game).");
            Done();
            return got;
        }

        /// <summary>Play with the top card of the library revealed, or stop.</summary>
        public void SetTopRevealed(Seat seat, bool on)
        {
            if (seat.TopRevealed == on) return;
            Remember(on ? "Top card revealed" : "Top card hidden");
            seat.TopRevealed = on;
            Write(on ? $"{seat.Name} {seat.Plays} with the top card of the library revealed."
                     : $"{seat.Name} stopped revealing the top card of the library.");
            Done();
        }

        /// <summary>The top <paramref name="n"/> cards of the library to the graveyard (mill) or exile, as one move.</summary>
        public int MoveTop(Seat seat, int n, Zone to)
        {
            if (n <= 0 || seat.Library.Count == 0 || (to != Zone.Graveyard && to != Zone.Exile)) return 0;
            Remember(to == Zone.Graveyard ? $"Mill {n}" : $"Exile the top {n}");
            int moved = 0;
            var milledNow = new List<int>();
            var exiledNow = new List<int>();
            for (; moved < n && seat.Library.Count > 0; moved++)
            {
                var c = seat.Library[0];
                seat.Library.RemoveAt(0);
                seat.ZoneList(to).Insert(0, c);
                _shownFromLibrary?.Add(c.Id);                                // shown to the table (mill, exile)
                if (to == Zone.Graveyard) milledNow.Add(c.Id);
                else exiledNow.Add(c.Id);
            }
            if (to == Zone.Exile) { _lastExiledTop.Clear(); _lastExiledTop.AddRange(exiledNow); }
            if (to == Zone.Graveyard) { _lastMilled.Clear(); _lastMilled.AddRange(milledNow); }
            Write(to == Zone.Graveyard
                ? $"{seat.Name} milled {moved} card{(moved == 1 ? "" : "s")}."
                : $"{seat.Name} exiled the top {moved} card{(moved == 1 ? "" : "s")} of the library.");
            Done();
            return moved;
        }

        // ── Mulligan (London) ────────────────────────────────────────────
        /// <summary>Hand back into the library, shuffle, draw 7 again.</summary>
        public void Mulligan(Seat seat)
        {
            if (seat.Kept) return;
            Remember("Mulligan");
            seat.Library.AddRange(seat.Hand);
            seat.Hand.Clear();
            ShuffleList(seat.Library);
            DrawCore(seat, HandSize);
            seat.Mulligans++;
            Write($"{seat.Name} took a mulligan ({seat.Mulligans}).");
            Done();
        }

        /// <summary>Cards to put on the bottom for keeping now (the first is free when <see cref="FreeFirstMulligan"/>).</summary>
        public int ToBottomOnKeep(Seat seat) =>
            Math.Max(0, seat.Mulligans - (FirstMulliganFree(seat) && seat.Mulligans > 0 ? 1 : 0));

        /// <summary>Is this player's first mulligan free? Commander-style decks only (Standard and Limited never).</summary>
        public bool FirstMulliganFree(Seat seat) => FreeFirstMulligan && seat.IsCommanderGame;

        /// <summary>Two or more players: who takes the first turn (before anyone plays). <paramref name="how"/>: "Coin flip" and the like, for the log.</summary>
        public void ChooseFirst(int seat, string how)
        {
            if (Seats.Count < 2) return;
            ActiveSeat = Math.Clamp(seat, 0, Seats.Count - 1);
            var s = Active;
            Write($"{how}: {(s.IsYou ? "you go" : s.Name + " goes")} first.");
            Done();
        }

        /// <summary>Keep the hand. Then <see cref="Seat.BottomPending"/> cards go to the bottom, one by one (<see cref="PutOnBottom"/>).</summary>
        public void Keep(Seat seat)
        {
            if (seat.Kept) return;
            Remember("Keep");
            seat.Kept = true;
            seat.BottomPending = Math.Min(ToBottomOnKeep(seat), seat.Hand.Count);
            Write(seat.BottomPending > 0
                ? $"{seat.Name} kept {seat.Hand.Count}; {seat.BottomPending} to put on the bottom."
                : $"{seat.Name} kept {seat.Hand.Count}.");
            Done();
        }

        /// <summary>After a mulligan: this card from the hand to the bottom of the library.</summary>
        public void PutOnBottom(Seat seat, GameCard card)
        {
            if (seat.BottomPending <= 0) return;
            var c = seat.Hand.FirstOrDefault(x => x.Id == card.Id);
            if (c == null) return;
            Remember("Put on the bottom");
            seat.Hand.Remove(c);
            seat.Library.Add(c);
            seat.BottomPending--;
            Write($"{seat.Name} put a card on the bottom.");
            Done();
        }

        // ── Moving cards ─────────────────────────────────────────────────
        /// <summary>
        /// Move a card to a zone. Leaving the battlefield turns it back to how
        /// it's printed (untapped, front up, no counters). A token that leaves
        /// the battlefield is gone. <paramref name="x"/>/<paramref name="y"/>:
        /// where it goes on the battlefield (0–1). <paramref name="backUp"/>:
        /// played on its back face (a modal double-faced card's other side).
        /// <paramref name="tapped"/>: it enters the battlefield tapped (straight away, or as it resolves from the stack).
        /// </summary>
        public void Move(GameCard card, Zone to, Place place = Place.Top, double x = 0, double y = 0,
                         bool backUp = false, bool faceDown = false, bool tapped = false)
        {
            // Undying / persist: a creature that dies with no +1/+1 (or -1/-1) counters comes back with one.
            string? back = null;
            double bx = 0, by = 0;
            if (to == Zone.Graveyard && Seats[card.Seat].Find(card.Id) is { } dying && Seats[card.Seat].ZoneOf(dying) == Zone.Battlefield &&
                dying.IsCreatureNow && !dying.IsToken && dying.MergedInto == 0 && !dying.ExileIfDies)
            {
                if (HasKeyword(dying, "Undying") && dying.Counters.GetValueOrDefault("+1/+1") <= 0) back = "+1/+1";
                else if (HasKeyword(dying, "Persist") && dying.Counters.GetValueOrDefault("-1/-1") <= 0) back = "-1/-1";
                bx = dying.X; by = dying.Y;
            }
            MoveCore(card, to, place, x, y, backUp, faceDown, tapped);
            if (back == null) return;
            var owner = Seats[card.OwnerSeat >= 0 && card.OwnerSeat < Seats.Count ? card.OwnerSeat : card.Seat];
            if (owner.Find(card.Id) is not { } dead || owner.ZoneOf(dead) != Zone.Graveyard) return;
            Write($"{dead.ShownName} has {(back == "+1/+1" ? "undying" : "persist")}: it returns with a {back} counter.");
            MoveCore(dead, Zone.Battlefield, Place.Top, bx, by);
            if (owner.Find(card.Id) is { } returned && owner.ZoneOf(returned) == Zone.Battlefield) AddCounters(returned, back, 1);
        }

        private void MoveCore(GameCard card, Zone to, Place place = Place.Top, double x = 0, double y = 0,
                              bool backUp = false, bool faceDown = false, bool tapped = false)
        {
            var seat = Seats[card.Seat];
            var c = seat.Find(card.Id);
            if (c == null) return;
            var from = seat.ZoneOf(c);
            if (from == null) return;
            if (from == to && to != Zone.Battlefield && to != Zone.Library) return;
            if (to == Zone.Command && !c.IsCommander) return;            // only commanders live there
            // "If that creature would die this turn, exile it instead" (Lava Coil): exiled, not dead.
            bool exiledInstead = from == Zone.Battlefield && to == Zone.Graveyard && c.ExileIfDies;
            if (exiledInstead) to = Zone.Exile;

            Remember(MoveWhat(c, to));
            if (from == Zone.Library && to != Zone.Library && !faceDown) _shownFromLibrary?.Add(c.Id);   // off the library by a card: shown to the table
            if (from == Zone.Battlefield && to == Zone.Graveyard && c.IsCreatureNow && c.MergedInto == 0)
            {
                seat.CreaturesDied++;
                _diedPending.Add(c);             // its "When ~ dies" (Curious Farm Animals, sacrificed for its own ability): reminded once the move is done
            }
            if (from == Zone.Battlefield && to != Zone.Battlefield) LeaveTogether(seat, c, to, place);
            if (from == Zone.Battlefield && to != Zone.Battlefield && c.CopiedFrom != null) { c.Card = c.CopiedFrom; c.CopiedFrom = null; }   // a Clone is a Clone again
            seat.ZoneList(from.Value).Remove(c);
            if (from == Zone.Exile) c.PlayableTurn = 0;                     // "you may play it this turn": used (or moved)
            // Another player's card under this player's control (Gix): anywhere but the battlefield or the stack, it's its owner's again.
            if (c.OwnerSeat >= 0 && c.OwnerSeat != c.Seat && to != Zone.Battlefield && to != Zone.Stack && c.OwnerSeat < Seats.Count)
            {
                c.Seat = c.OwnerSeat;
                c.OwnerSeat = -1;
                seat = Seats[c.Seat];
            }
            if ((from == Zone.Battlefield || from == Zone.Stack) && to != Zone.Battlefield && to != Zone.Stack) c.Reset();

            if (c.IsToken && to != Zone.Battlefield)
            {
                Write($"{c.FaceName(0)} (token) left the battlefield and is gone.");
                Done();
                return;
            }

            if (to == Zone.Battlefield)
            {
                c.X = Math.Clamp(x, 0, 1);
                c.Y = Math.Clamp(y, 0, 1);
                c.PendingTarget = 0;
                c.PendingMutate = false;
                if (from != Zone.Battlefield && from != Zone.Stack)        // off the stack: the face it was cast on
                {
                    c.BackUp = backUp;
                    c.FaceDown = faceDown;
                    if (from == Zone.Command && c.IsCommander)
                        seat.CommanderCasts[c.Id] = seat.CommanderCasts.GetValueOrDefault(c.Id) + 1;
                }
                if (from != Zone.Battlefield) c.EnteredTurn = Turn;          // summoning sickness counts from here
                if (from != Zone.Battlefield && (tapped || c.PendingTapped)) c.Tapped = true;     // Play Tapped
                c.PendingTapped = false;
                // A planeswalker enters with its loyalty, a battle with its defense (as counters).
                if (from != Zone.Battlefield && !c.FaceDown && c.EntersWith is { } enters && !c.Counters.ContainsKey(enters.Kind))
                    c.Counters[enters.Kind] = enters.Count;
                seat.Battlefield.Add(c);                                  // last added draws on top
                if (from != Zone.Battlefield && !c.FaceDown) Enters(seat, c);
                // "When ~ enters, …" (Minsc & Boo's Boo): a reminder, with Do it when the table can read it.
                if (from != Zone.Battlefield && !c.FaceDown && Reminders.Enters(c, Phase) is { Count: > 0 } entered0 &&
                    entered0.Where(r => InterveningIfHolds(seat, r.Text)).ToList() is { Count: > 0 } entered) Remind(entered);
                // "Whenever a land you control enters, if you control seven or more lands, …" (Nissa, Vastwood Seer), landfall.
                if (from != Zone.Battlefield && !c.FaceDown && c.FaceType(c.BackUp ? 1 : 0).Contains("Land", StringComparison.OrdinalIgnoreCase) &&
                    Reminders.LandEnters(seat, Phase) is { Count: > 0 } landfall) Remind(landfall);
            }
            else if (to == Zone.Stack)
            {
                if (from != Zone.Stack) { c.BackUp = backUp; c.CastFrom = from; c.FaceDown = faceDown; }   // face down: a morph cast as a 2/2
                if (tapped) c.PendingTapped = true;                          // enters tapped as it resolves
                if (from != Zone.Stack)                                       // cast: counted for "if you've cast … this turn"
                {
                    string castType = c.FaceDown ? "Creature" : c.FaceType(c.BackUp ? 1 : 0);
                    seat.SpellsCast++;
                    if (!castType.Contains("Creature", StringComparison.OrdinalIgnoreCase)) seat.NoncreatureCast++;
                    if (castType.Contains("Instant", StringComparison.OrdinalIgnoreCase) || castType.Contains("Sorcery", StringComparison.OrdinalIgnoreCase)) seat.InstantSorceryCast++;
                    // "Whenever you cast an instant or sorcery spell, …" (Metallurgic Summonings): a reminder, with Do it when the table can read it.
                    if (Reminders.Casts(seat, c, Phase) is { Count: > 0 } onCast) Remind(onCast);
                }
                c.StackOrder = ++_stackCounter;
                if (from == Zone.Command && c.IsCommander)
                    seat.CommanderCasts[c.Id] = seat.CommanderCasts.GetValueOrDefault(c.Id) + 1;
                seat.Stack.Insert(0, c);
            }
            else
            {
                var list = seat.ZoneList(to);
                bool atBottom = to == Zone.Library && place == Place.Bottom;
                if (to == Zone.Hand || atBottom) list.Add(c);
                else list.Insert(0, c);
            }
            if (exiledInstead) Write($"{c.ShownName} would die, but it's exiled instead.");
            Write(MoveLine(seat, c, from.Value, to, place) +
                  (to == Zone.Battlefield && from != Zone.Battlefield && c.Tapped ? " It entered tapped." :
                   to == Zone.Stack && c.PendingTapped ? " It enters tapped." : ""));
            Done();
            if (to == Zone.Battlefield && from != Zone.Battlefield) Settle();     // a 0/0 with no counters, a creature entering under a -1/-1 effect
        }

        /// <summary>A copy of a deck line to change (a token copy "except it's a 4/4 black Zombie").</summary>
        private static DeckCard CopyOf(DeckCard src) =>
            System.Text.Json.JsonSerializer.Deserialize<DeckCard>(System.Text.Json.JsonSerializer.Serialize(src)) ?? src;

        /// <summary>
        /// A two-sided token card made for one of its sides ("Sorcerer // Monster" for a Monster Role): that side up.
        /// </summary>
        private static void FaceToward(GameCard tok, TokenSpec spec)
        {
            var names = BreakersOfE.Models.CardFaces.Sides(tok.Card.Name ?? "");
            if (names.Length < 2 || !tok.HasBack) return;
            string want = spec.Types.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            if (want.Length > 0 && names[1].Trim().Equals(want, StringComparison.OrdinalIgnoreCase) && !names[0].Trim().Equals(want, StringComparison.OrdinalIgnoreCase))
                tok.BackUp = true;
        }

        /// <summary>
        /// What a permanent's own text does as it enters: "enters tapped", "enters with four +1/+0 counters on it" (X from what was
        /// paid), and evolve on the other creatures of its controller ("a +1/+1 counter when a bigger creature enters").
        /// </summary>
        private void Enters(Seat seat, GameCard c)
        {
            if (CardRules.EntersTapped(c) && !c.Tapped) { c.Tapped = true; Write($"{c.ShownName} enters tapped."); }
            bool was = _effectCounters;
            _effectCounters = true;                                  // replacement effects (Benevolent Hydra) count these
            try
            {
                foreach (var (kind, n) in CardRules.EntersCounters(c, c.ChosenX))
                {
                    int had = c.Counters.GetValueOrDefault(kind);
                    int put = WithBonus(c, kind, n);
                    if (CardRules.CounterCap(c, kind) is int cap) put = Math.Min(put, Math.Max(0, cap - had));
                    if (put <= 0) continue;
                    c.Counters[kind] = had + put;
                    Write($"{c.ShownName} enters with {put} {kind} counter{(put == 1 ? "" : "s")}.");
                }
                // Evolve: each other creature of theirs with evolve gets a +1/+1 counter if this one is bigger in power or toughness.
                if (c.IsCreatureNow && c.PowerNow is int p && c.ToughnessNow is int t)
                    foreach (var o in seat.Battlefield.Where(o => o.Id != c.Id && o.MergedInto == 0 && !o.FaceDown && o.IsCreatureNow && CardRules.HasEvolve(o)).ToList())
                        if (o.PowerNow is int op && o.ToughnessNow is int ot && (p > op || t > ot))
                        {
                            int put = WithBonus(o, "+1/+1", 1);
                            o.Counters["+1/+1"] = o.Counters.GetValueOrDefault("+1/+1") + put;
                            Write($"{o.ShownName} evolves: +1/+1 counter ({c.ShownName} is {p}/{t}, bigger than its {op}/{ot}).");
                        }
            }
            finally { _effectCounters = was; }
            c.ChosenX = 0;                                                       // used: not again if it comes back
        }

        private static string MoveWhat(GameCard c, Zone to) => to switch
        {
            Zone.Battlefield => $"Play {c.FaceName(0)}",
            Zone.Graveyard => $"{c.ShownName} to the graveyard",
            Zone.Exile => $"Exile {c.ShownName}",
            Zone.Hand => $"{c.ShownName} to the hand",
            Zone.Library => $"{c.ShownName} to the library",
            Zone.Command => $"{c.ShownName} to the command zone",
            Zone.Stack => $"Cast {c.FaceName(c.BackUp ? 1 : 0)}",
            _ => $"Move {c.ShownName}",
        };

        private static string MoveLine(Seat seat, GameCard c, Zone from, Zone to, Place place)
        {
            string name = c.FaceDown ? "a face-down card" : c.ShownName;
            string who = seat.Name;
            return (from, to) switch
            {
                (Zone.Battlefield, Zone.Battlefield) => $"{who} moved {name}.",
                (_, Zone.Battlefield) when c.FaceDown => $"{who} played a card face down.",
                (Zone.Command, Zone.Battlefield) => $"{who} cast {name} from the command zone (tax next time: {seat.CommanderTax(c)}).",
                (Zone.Hand, Zone.Battlefield) => $"{who} played {name}.",
                (Zone.Stack, Zone.Battlefield) => $"{name} resolved onto the battlefield.",
                (Zone.Stack, Zone.Graveyard) => $"{name} went to the graveyard from the stack.",
                (_, Zone.Stack) => $"{who} cast {name} (on the stack).",
                (_, Zone.Battlefield) => $"{who} put {name} onto the battlefield from the {ZoneWord(from)}.",
                (Zone.Library, Zone.Hand) => $"{who} put a card from the library into the hand.",
                (_, Zone.Library) => $"{who} put {(from == Zone.Hand ? "a card" : name)} on the {(place == Place.Bottom ? "bottom" : "top")} of the library.",
                _ => $"{who}: {name} from the {ZoneWord(from)} to the {ZoneWord(to)}.",
            };
        }

        public static string ZoneWord(Zone z) => z switch
        {
            Zone.Command => "command zone",
            _ => z.ToString().ToLowerInvariant(),
        };

        /// <summary>Move a card within the battlefield (dragged).</summary>
        public void Reposition(GameCard card, double x, double y)
        {
            var c = Seats[card.Seat].Find(card.Id);
            if (c == null) return;
            // Dragging isn't worth an Undo step of its own, nor a log line.
            c.X = Math.Clamp(x, 0, 1);
            c.Y = Math.Clamp(y, 0, 1);
            var bf = Seats[card.Seat].Battlefield;
            bf.Remove(c);
            bf.Add(c);                                                   // dropped card on top
            Done();
        }

        // ── On the battlefield ───────────────────────────────────────────
        public void Tap(GameCard card)
        {
            var c = Seats[card.Seat].Find(card.Id);
            if (c == null || Seats[card.Seat].ZoneOf(c) != Zone.Battlefield) return;
            Remember(c.Tapped ? $"Untap {c.ShownName}" : $"Tap {c.ShownName}");
            c.Tapped = !c.Tapped;
            Write($"{Seats[card.Seat].Name} {(c.Tapped ? "tapped" : "untapped")} {(c.FaceDown ? "a face-down card" : c.ShownName)}.");
            Done();
        }

        /// <summary>Tap or untap several cards as one move (a pile of basic lands).</summary>
        public void SetTapped(Seat seat, IEnumerable<GameCard> cards, bool tapped)
        {
            var live = cards.Select(c => seat.Find(c.Id)).Where(c => c != null && c.Tapped != tapped).ToList();
            if (live.Count == 0) return;
            string name = live[0]!.ShownName;
            Remember($"{(tapped ? "Tap" : "Untap")} {live.Count} {name}");
            foreach (var c in live) c!.Tapped = tapped;
            Write($"{seat.Name} {(tapped ? "tapped" : "untapped")} {(live.Count == 1 ? name : $"{live.Count} × {name}")}.");
            Done();
        }

        /// <summary>Move several battlefield cards to one spot (a pile dragged), no Undo step, like any drag.</summary>
        public void RepositionMany(Seat seat, IEnumerable<GameCard> cards, double x, double y)
        {
            foreach (var card in cards)
                if (seat.Find(card.Id) is { } c)
                {
                    c.X = Math.Clamp(x, 0, 1);
                    c.Y = Math.Clamp(y, 0, 1);
                }
            Done();
        }

        public void UntapAll(Seat seat)
        {
            if (!seat.Battlefield.Any(c => c.Tapped)) return;
            Remember("Untap all");
            var stays = seat.Battlefield.Where(c => c.Tapped && CardRules.DoesntUntap(c)).ToList();
            foreach (var c in seat.Battlefield.Except(stays)) c.Tapped = false;
            Write($"{seat.Name} untapped everything" + (stays.Count > 0 ? $" but {string.Join(", ", stays.Select(c => c.ShownName))} (doesn't untap)." : "."));
            Done();
        }

        /// <summary>Turn a double-faced card or two-sided token over (counters and tapped stay).</summary>
        public void TurnOver(GameCard card)
        {
            var c = Seats[card.Seat].Find(card.Id);
            if (c == null || !c.HasBack) return;
            Remember($"Turn over {c.ShownName}");
            string was = c.ShownName;
            c.BackUp = !c.BackUp;
            Write($"{Seats[card.Seat].Name} turned {was} over: {c.ShownName}.");
            Done();
        }

        /// <summary>A Kamigawa flip card: turn it upside down (or back).</summary>
        public void Flip(GameCard card)
        {
            var c = Seats[card.Seat].Find(card.Id);
            if (c == null) return;
            Remember($"Flip {c.ShownName}");
            c.Flipped = !c.Flipped;
            Write($"{Seats[card.Seat].Name} flipped {c.FaceName(0)}{(c.Flipped ? "" : " back")}.");
            Done();
        }

        /// <summary>"Farm Animals'" / "Loran's": a name made possessive.</summary>
        public static string Poss(string name) => name.EndsWith("s", StringComparison.OrdinalIgnoreCase) ? name + "'" : name + "'s";

        public void SetFaceDown(GameCard card, bool down)
        {
            var c = Seats[card.Seat].Find(card.Id);
            if (c == null || c.FaceDown == down) return;
            Remember(down ? "Turn face down" : $"Turn {c.ShownName} face up");
            c.FaceDown = down;
            Write(down ? $"{Seats[card.Seat].Name} turned a card face down."
                       : $"{Seats[card.Seat].Name} turned {c.ShownName} face up.");
            // "When ~ is turned face up, …" (Willbender): a reminder, with Do it when the table can read it.
            if (!down && Reminders.Enters(c, Phase).Where(r => Regex.IsMatch(r.Text, @"\bturned face up\b", RegexOptions.IgnoreCase)).ToList() is { Count: > 0 } turned)
                Remind(turned);
            Done();
        }

        /// <summary>Add (or with a negative number, take off) counters of a kind.</summary>
        public void AddCounters(GameCard card, string kind, int n)
        {
            var c = Seats[card.Seat].Find(card.Id);
            if (c == null || n == 0 || string.IsNullOrWhiteSpace(kind)) return;
            kind = kind.Trim();
            int now = c.Counters.GetValueOrDefault(kind);
            if (n > 0 && _effectCounters) n = WithBonus(c, kind, n);
            // "This ability can't cause the total number of +1/+0 counters on ~ to be greater than four" (Clockwork Avian): that ability only.
            if (n > 0 && _effectCounters && _abilityCap is { } ac && ac.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase) && c.Id == _abilitySource && now + n > ac.Max)
            {
                int room = Math.Max(0, ac.Max - now);
                Write($"The ability can't put {c.ShownName} over {ac.Max} {kind} counters: {room} of {n} put on.");
                n = room;
                if (n == 0) return;
            }
            // "~ can't have more than four … counters on it" (a card that says so of itself).
            if (n > 0 && CardRules.CounterCap(c, kind) is int cap && now + n > cap)
            {
                int room = Math.Max(0, cap - now);
                Write($"{c.ShownName} can't have more than {cap} {kind} counters: {room} of {n} put on.");
                n = room;
                if (n == 0) return;
            }
            int next = Math.Max(0, now + n);
            if (next == now) return;
            Remember($"{kind} counter on {c.ShownName}");
            if (next == 0) c.Counters.Remove(kind); else c.Counters[kind] = next;
            if (_effectCounters && next > now) _countersPut += next - now;
            // The last time counter off a suspended card some other way (Greater Gargadon's sacrifices): it's cast, as in the upkeep.
            if (next == 0 && now > 0 && kind.Equals("Time", StringComparison.OrdinalIgnoreCase) && Seats[c.Seat].ZoneOf(c) == Zone.Exile && !SuspendReady.Contains(c.Id))
            {
                SuspendReady.Add(c.Id);
                Write($"Suspend: the last time counter came off {c.ShownName}: cast it without paying its mana cost.");
            }
            Write($"{Seats[card.Seat].Name}: {c.ShownName} has {(next == 0 ? "no" : next.ToString())} {kind} counter{(next == 1 ? "" : "s")}.");
            Done();
            // A planeswalker with no loyalty left (or a battle with no defense) goes to the graveyard, whatever took the last one off.
            var seatNow = Seats[c.Seat];
            if (next == 0 && seatNow.ZoneOf(c) == Zone.Battlefield && !c.IsCreatureNow &&
                (kind.Equals("Loyalty", StringComparison.OrdinalIgnoreCase) && c.TypeNow.Contains("Planeswalker", StringComparison.OrdinalIgnoreCase) ||
                 kind.Equals("Defense", StringComparison.OrdinalIgnoreCase) && c.TypeNow.Contains("Battle", StringComparison.OrdinalIgnoreCase)))
            {
                Write(kind.Equals("Loyalty", StringComparison.OrdinalIgnoreCase) ? $"{c.ShownName} has no loyalty left: it goes to the graveyard." : $"{c.ShownName} has no defense left: it's defeated.");
                Move(c, Zone.Graveyard);
            }
            Settle();
        }

        /// <summary>Counters an ability or spell puts on (not ones set by hand): replacement effects apply to these.</summary>
        private bool _effectCounters;

        /// <summary>The ability being done's own limit on a kind of counter on its card (Clockwork Avian), and that card.</summary>
        private (string Kind, int Max)? _abilityCap;
        private int _abilitySource;

        /// <summary>
        /// "X can't be greater than …" counted now: "the greatest toughness (power) among creatures you control" (Soul Immolation),
        /// or anything <see cref="Stars"/> can count. Null when it can't be counted (no limit then).
        /// </summary>
        public int? XCap(Seat seat, string phrase)
        {
            if (string.IsNullOrWhiteSpace(phrase)) return null;
            var m = Regex.Match(phrase, @"^the greatest (toughness|power) among creatures you control$", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                var mine = seat.Battlefield.Where(o => o.IsCreatureNow && o.MergedInto == 0).ToList();
                if (mine.Count == 0) return 0;
                return Math.Max(0, mine.Max(o => (m.Groups[1].Value.Equals("power", StringComparison.OrdinalIgnoreCase) ? o.PowerNow : o.ToughnessNow) ?? 0));
            }
            return Stars.Phrase(phrase, seat, Seats);
        }

        /// <summary>How many counters the ability's cost took off its card ("It deals that much damage").</summary>
        private int _removed;

        /// <summary>The creature picked for "Target creature you control deals damage equal to its power to any target" (Blood).</summary>
        private GameCard? _chosenCard;

        /// <summary>The card's counters as the ability began, before its costs (Ratchet Bomb is sacrificed with them on).</summary>
        private Dictionary<string, int> _countersAtStart = new();

        /// <summary>The cards the last graveyard pick moved ("Create a token that's a copy of it", "that card's mana value").</summary>
        private List<GameCard> _lastPicked = new();

        /// <summary>The cards an edict just sacrificed ("You gain life equal to that creature's toughness").</summary>
        private List<(int Power, int Toughness, int Mv)> _lastEdict = new();

        /// <summary>How many counters the ability being done has put on so far ("If you put two or more … this way").</summary>
        private int _countersPut;

        /// <summary>
        /// "That many plus one +1/+1 counters are put on it instead" (Benevolent Hydra, Hardened Scales): the number that's really put on.
        /// </summary>
        private int WithBonus(GameCard target, string kind, int n)
        {
            if (n <= 0 || kind != "+1/+1" || !target.IsCreatureNow) return n;
            foreach (var src in Seats[target.Seat].Battlefield.Where(o => o.MergedInto == 0 && !o.FaceDown).ToList())
                if (CardRules.CounterBonus(src) is { } bonus && (!bonus.OthersOnly || src.Id != target.Id))
                {
                    Write($"{src.ShownName}: {n} + {bonus.More} = {n + bonus.More} +1/+1 counters on {target.ShownName}.");
                    n += bonus.More;
                }
            return n;
        }

        /// <summary>Take summoning sickness off a creature by hand (an effect the table can't read): it can attack and tap this turn.</summary>
        public void RemoveSickness(GameCard card)
        {
            var c = Seats[card.Seat].Find(card.Id);
            if (c == null || c.NoSickness) return;
            Remember($"No summoning sickness on {c.ShownName}");
            c.NoSickness = true;
            Write($"{c.ShownName}: summoning sickness removed (it can attack and use {{T}} this turn).");
            Done();
        }

        public void ClearCounters(GameCard card)
        {
            var c = Seats[card.Seat].Find(card.Id);
            if (c == null || c.Counters.Count == 0) return;
            Remember($"Remove counters from {c.ShownName}");
            c.Counters.Clear();
            Write($"{Seats[card.Seat].Name} removed every counter from {c.ShownName}.");
            Done();
        }

        /// <summary>
        /// Tokens onto the battlefield (one move): from the deck's Tokens part,
        /// any token of the card pool, or a copy of a card. Several fan out
        /// from (<paramref name="x"/>, <paramref name="y"/>).
        /// </summary>
        /// <param name="spotFor">Where each token after the first goes (a free spot on the table each), so five Eldrazi Spawn don't
        /// spread over the card beside them; null: a little cascade from the first.</param>
        public GameCard CreateToken(Seat seat, DeckCard token, double x, double y, string layout = "", int count = 1, string loyalty = "",
                                    Func<GameCard, (double X, double Y)>? spotFor = null)
        {
            count = Math.Clamp(count, 1, 100);
            string name = CardFaces.Sides(token.Name)[0];
            Remember(count == 1 ? $"Create {name}" : $"Create {count} {name}");
            GameCard first = null!;
            for (int i = 0; i < count; i++)
            {
                var gc = new GameCard
                {
                    Id = _nextId++, Card = token, Layout = layout, Seat = seat.Index, IsToken = true, Loyalty = loyalty,
                    X = Math.Clamp(x + i * 0.025, 0, 1), Y = Math.Clamp(y + (i % 2) * 0.02, 0, 1), EnteredTurn = Turn,
                };
                if (gc.EntersWith is { } enters) gc.Counters[enters.Kind] = enters.Count;     // a token copy of a planeswalker
                if (i > 0 && spotFor != null) { var at = spotFor(gc); gc.X = at.X; gc.Y = at.Y; }
                seat.Battlefield.Add(gc);
                Enters(seat, gc);
                first ??= gc;
            }
            Write(count == 1 ? $"{seat.Name} created a {name} token." : $"{seat.Name} created {count} {name} tokens.");
            Done();
            return first;
        }

        // ── Life and turns ───────────────────────────────────────────────
        public void ChangeLife(Seat seat, int delta)
        {
            if (delta == 0) return;
            Remember(delta > 0 ? $"Gain {delta} life" : $"Lose {-delta} life");
            seat.Life += delta;
            Write($"{seat.Name} {(delta > 0 ? "gained" : "lost")} {Math.Abs(delta)} life: {seat.Life}.");
            Done();
        }

        public void SetLife(Seat seat, int life)
        {
            if (life == seat.Life) return;
            Remember($"Life {life}");
            seat.Life = life;
            Write($"{seat.Whose} life is now {life}.");
            Done();
        }

        /// <summary>Next turn: untap everything and (when <paramref name="draw"/>) draw a card.</summary>
        /// <summary>Next turn, straight to its first main phase: cleanup, untap, upkeep, draw (when <paramref name="draw"/>).</summary>
        public void NextTurn(Seat seat, bool draw)
        {
            Remember($"Turn {Turn + 1}");
            LastPassed = new List<Phase>();
            int turn = Turn;
            do StepCore(seat, draw); while (!(Turn > turn && Phase == Phase.Main1) && !(Turn > turn && Phase == Phase.Upkeep && UpkeepDue.Count > 0));
            // The upkeep asks something (Pact of Negation, Phyrexian Arena, cumulative upkeep): the turn waits in the upkeep
            // (no draw yet); once it's answered, <see cref="AfterUpkeep"/> goes on to the first main phase.
            UpkeepThen = Phase == Phase.Upkeep ? (Phase.Main1, draw) : null;
            Done();
        }

        /// <summary>Where the turn was going when the upkeep stopped it to ask (null: it didn't).</summary>
        public (Phase Target, bool Draw)? UpkeepThen { get; private set; }

        /// <summary>The upkeep's questions are answered: on to where the turn was going (the draw, then the main phase).</summary>
        public void AfterUpkeep()
        {
            if (UpkeepThen is not { } go || Phase != Phase.Upkeep) { UpkeepThen = null; return; }
            UpkeepThen = null;
            Remember($"To {PhaseName(go.Target)}");
            do StepCore(Active, go.Draw); while (Phase != go.Target);
            Done();
        }

        /// <summary>The next step of the turn (from the end step: the next turn's upkeep).</summary>
        public void NextStep(Seat seat, bool draw)
        {
            Remember(Phase == Phase.End ? $"Turn {Turn + 1}" : $"To {PhaseName(Next(Phase))}");
            LastPassed = new List<Phase>();
            StepCore(seat, draw);
            Done();
        }

        /// <summary>Forward to a step (later this turn, or the next turn's when it's behind), as one move.</summary>
        public void GoTo(Seat seat, Phase target, bool draw)
        {
            if (target == Phase) return;
            Remember($"To {PhaseName(target)}");
            LastPassed = new List<Phase>();
            int turn = Turn;
            do StepCore(seat, draw); while (Phase != target && !(Turn > turn && Phase == Phase.Upkeep && UpkeepDue.Count > 0));
            UpkeepThen = Phase != target ? (target, draw) : null;               // waits in the upkeep to ask first
            Done();
        }

        private static Phase Next(Phase p) => p == Phase.End ? Phase.Upkeep : p + 1;

        /// <summary>One step on. Leaving the end step is the cleanup (damage wears off) and a new turn's untap.</summary>
        private void StepCore(Seat _, bool draw)
        {
            if (Phase == Phase.Combat) EndCombatCore();                    // leaving combat: nobody's attacking or blocking any more
            EmptyPools(Phase == Phase.End);
            var seat = Active;                                           // the step belongs to the player whose turn it is
            if (Phase == Phase.End)
            {
                foreach (var s in Seats)
                    foreach (var c in s.Battlefield)
                    {
                        c.Damage = 0; c.PowerMod = 0; c.ToughnessMod = 0; c.TempKeywords.Clear(); c.ExileIfDies = false; c.ColorNow = "";
                        if (c.Animated.EndsWith("|eot")) c.Animated = "";             // "… until end of turn"
                    }
                foreach (var s in Seats) { s.CreaturesDied = 0; s.AttackedThisTurn = false; s.SpellsCast = s.NoncreatureCast = s.InstantSorceryCast = 0; }
                Turn++;
                if (Seats.Count > 1) ActiveSeat = (ActiveSeat + 1) % Seats.Count;      // the turn passes round the table
                // A player skipping turns (Ral Zarek's −7): their turn is skipped whole (no untap, upkeep or draw); it passes on.
                for (int guard = 0; Active.SkipTurns > 0 && guard < 400; guard++)
                {
                    Active.SkipTurns--;
                    Write($"── Turn {Turn}: {Active.Whose} turn is skipped" + (Active.SkipTurns > 0 ? $" ({Active.SkipTurns} more to skip) ──" : " (the last one to skip) ──"));
                    Turn++;
                    if (Seats.Count > 1) ActiveSeat = (ActiveSeat + 1) % Seats.Count;
                }
                seat = Active;
                foreach (var c in seat.Battlefield)
                {
                    if (c.Tapped && CardRules.DoesntUntap(c)) { Write($"{c.ShownName} doesn't untap during the untap step."); continue; }
                    c.Tapped = false;
                }
                Phase = Phase.Upkeep;
                Write(Seats.Count > 1 ? $"── Turn {Turn}: {seat.Whose} turn ──" : $"── Turn {Turn} ──");
                Write($"{seat.Name} untapped.");
            }
            else
            {
                Phase = Next(Phase);
                if (Phase == Phase.End && _endStepActions.Count > 0)
                {
                    EndStepDue.AddRange(_endStepActions);                          // "sacrifice it at the beginning of the next end step": asked now
                    _endStepActions.Clear();
                }
                if (Phase == Phase.End)
                    foreach (var s in Seats.Where(s => s.AtNextEndStep.Count > 0))
                    {
                        foreach (var line in s.AtNextEndStep) Write($"End step: {line}");
                        s.AtNextEndStep.Clear();
                    }
                if (Phase == Phase.Draw && draw)
                {
                    if (DrawCore(seat, 1) == 1) Write($"{seat.Name} drew a card.");
                    else Write($"{seat.Whose} library is empty: couldn't draw (that loses the game).");
                }
            }
            if (Phase == Phase.Upkeep) UpkeepCore(seat);
            LastPassed.Add(Phase);
        }

        /// <summary>
        /// Play or cast another player's card under this player's control ("You may play land cards and cast spells from among
        /// cards exiled this way", Gix): it comes to their side (the battlefield or their stack) and stays its owner's.
        /// </summary>
        public void TakeUnderControl(GameCard card, Seat controller, Zone to, double x = 0.3, double y = 0.1)
        {
            var ownerSeat = Seats[card.Seat];
            var c = ownerSeat.Find(card.Id);
            if (c == null || ownerSeat.ZoneOf(c) is not { } from) return;
            if (ownerSeat.Index == controller.Index) { Move(c, to, Place.Top, x, y); return; }
            Remember($"{controller.Name} takes {c.ShownName}");
            ownerSeat.ZoneList(from).Remove(c);
            c.OwnerSeat = ownerSeat.Index;
            c.Seat = controller.Index;
            controller.ZoneList(from).Insert(0, c);                       // on their side, then moved as if theirs
            Write($"{controller.Name} {(controller.IsYou ? "take" : "takes")} {c.ShownName} (owned by {ownerSeat.Name}).");
            Done();
            Move(c, to, Place.Top, x, y);
        }

        /// <summary>An opponent's permanent that stops this player's spells and abilities searching their library (Ashiok, Dream Render), or null.</summary>
        public GameCard? SearchStoppedBy(Seat seat) =>
            Seats.Where(s => s.Index != seat.Index).SelectMany(s => s.Battlefield)
                 .FirstOrDefault(o => !o.FaceDown && o.MergedInto == 0 &&
                                      Regex.IsMatch(o.ShownText ?? "", @"Spells and abilities your opponents control can't cause their controller to search their library", RegexOptions.IgnoreCase));

        /// <summary>
        /// Suspended cards whose last time counter just came off (in the upkeep): the table asks whether to cast each
        /// without paying its mana cost. Cleared as the table asks.
        /// </summary>
        public List<int> SuspendReady { get; } = new();

        /// <summary>
        /// One thing the upkeep asks, in the upkeep window: Kind "lose" (pay Cost or lose the game: Pact of Negation),
        /// "sacrifice" (pay Cost or sacrifice the card: cumulative upkeep, Krosan Cloudscraper), "trigger" (an "at the beginning
        /// of your upkeep" line: OK, or Do it / Skip when it's a may), "rebound" (cast it free from exile, or leave it).
        /// </summary>
        public sealed record UpkeepItem(int CardId, int Seat, string Source, string Text, string Kind, string Cost);

        /// <summary>What this upkeep asks (the table's upkeep window goes through them in order, then clears this).</summary>
        public List<UpkeepItem> UpkeepDue { get; } = new();

        /// <summary>An upkeep cost not paid: the consequence (sacrifice the card, or lose the game).</summary>
        public void UpkeepNotPaid(UpkeepItem item)
        {
            var seat = Seats[item.Seat];
            if (item.Kind == "lose") { Lose(seat, $"{item.Source}: the upkeep cost wasn't paid"); return; }
            if (item.Kind == "sacrifice" && FindAny(item.CardId) is { } c && Seats[c.Seat].ZoneOf(c) == Zone.Battlefield)
            {
                Write($"{item.Source}: not paid, so it's sacrificed.");
                Move(c, Zone.Graveyard);
            }
        }

        /// <summary>A player loses the game (an unpaid Pact): the game is over, the other seat (or seats) win. Undo takes it back.</summary>
        public void Lose(Seat seat, string why)
        {
            Remember($"{seat.Name} loses");
            seat.Lost = true;
            var rest = Seats.Where(s => s.Index != seat.Index && !s.Lost).ToList();
            Write($"Game over: {seat.Name} {(seat.IsYou ? "lose" : "loses")} the game ({why})." +
                  (rest.Count == 1 ? $" {rest[0].Name} {(rest[0].IsYou ? "win" : "wins")}." : rest.Count > 1 ? $" {string.Join(", ", rest.Select(r => r.Name))} play on." : ""));
            Done();
        }

        /// <summary>A rebound spell cast from exile, without paying its mana cost: onto the stack (it won't rebound again).</summary>
        public void CastRebound(GameCard card)
        {
            if (FindAny(card.Id) is not { } c || Seats[c.Seat].ZoneOf(c) != Zone.Exile) return;
            Write($"Rebound: {c.ShownName} is cast from exile without paying its mana cost.");
            Move(c, Zone.Stack);
        }

        /// <summary>"At the beginning of the next end step, sacrifice it" (Apprentice Necromancer): the card, what to do, and why.</summary>
        private readonly List<(int Id, string Verb, string Source)> _endStepActions = new();

        /// <summary>The end-step actions due now: the table asks (Do it), then clears this.</summary>
        public List<(int Id, string Verb, string Source)> EndStepDue { get; } = new();

        /// <summary>A suspended card: in exile with time counters on it (suspend, or "Exile ~ with three time counters on it. It gains suspend").</summary>
        public static bool IsSuspended(GameCard c) => TimeCounters(c) > 0;

        private static int TimeCounters(GameCard c) =>
            c.Counters.Where(kv => kv.Key.Equals("time", StringComparison.OrdinalIgnoreCase)).Sum(kv => kv.Value);

        /// <summary>
        /// The active player's upkeep: "at the beginning of your next upkeep" notes (Pact of Negation), and a time counter off
        /// each of their suspended cards; the last one off, and it's cast without paying its mana cost (asked).
        /// </summary>
        private void UpkeepCore(Seat seat)
        {
            UpkeepDue.Clear();
            foreach (var s in Seats.Where(s => s.AtNextUpkeep.Count > 0 && s.Index == seat.Index))
            {
                foreach (var line in s.AtNextUpkeep)
                {
                    if (line.StartsWith("PAY|"))
                    {
                        var p = line.Split('|');
                        UpkeepDue.Add(new UpkeepItem(0, s.Index, p[3], $"Pay {p[1]}. If you don't, you lose the game.", "lose", p[1]));
                        Write($"Upkeep: {p[3]}: pay {p[1]} or lose the game.");
                    }
                    else Write($"Upkeep: {line}");
                }
                s.AtNextUpkeep.Clear();
            }
            // The upkeep's triggers, in the upkeep window: cumulative upkeep (an age counter, then pay for each or sacrifice it),
            // "sacrifice ~ unless you pay" (Krosan Cloudscraper), and "at the beginning of your upkeep, …" (Phyrexian Arena).
            foreach (var c in seat.Battlefield.Where(o => !o.FaceDown && o.MergedInto == 0 && !o.LostAbilities).ToList())
            {
                foreach (var line in Reminders.Lines(c.ShownText, Phase.Upkeep, true))
                {
                    string l = Abilities.Tilde(line, c.Card.Name);
                    var cum = Regex.Match(l, @"^Cumulative upkeep((?:\{[^}]+\})+|[^(]+?)\s*(?:\(|$)", RegexOptions.IgnoreCase);
                    if (cum.Success)
                    {
                        AddCounters(c, "Age", 1);
                        int age = c.Counters.GetValueOrDefault("Age");
                        string each = cum.Groups[1].Value.Trim();
                        string total = each.StartsWith("{") ? string.Concat(Enumerable.Repeat(each, age)) : each;
                        Write($"Upkeep: {c.ShownName}: cumulative upkeep: an age counter ({age}); pay {(each.StartsWith("{") ? total : $"{each} × {age}")} or sacrifice it.");
                        UpkeepDue.Add(new UpkeepItem(c.Id, seat.Index, c.ShownName,
                            each.StartsWith("{") ? $"Cumulative upkeep {each}: {age} age counter{(age == 1 ? "" : "s")}, so pay {total}, or sacrifice {c.ShownName}."
                                                 : $"Cumulative upkeep — {each}: {age} age counter{(age == 1 ? "" : "s")}, so pay it {age} time{(age == 1 ? "" : "s")}, or sacrifice {c.ShownName}.",
                            "sacrifice", each.StartsWith("{") ? total : ""));
                        continue;
                    }
                    var unless = Regex.Match(l, @"^At the beginning of your upkeep, sacrifice ~ unless you pay ((?:\{[^}]+\})+)\.?$", RegexOptions.IgnoreCase);
                    if (unless.Success)
                    {
                        UpkeepDue.Add(new UpkeepItem(c.Id, seat.Index, c.ShownName, $"Pay {unless.Groups[1].Value}, or sacrifice {c.ShownName}.", "sacrifice", unless.Groups[1].Value));
                        continue;
                    }
                    if (Regex.IsMatch(l, @"^(Echo|Vanishing|Fading)\b", RegexOptions.IgnoreCase)) continue;      // the reminder bar keeps these
                    UpkeepDue.Add(new UpkeepItem(c.Id, seat.Index, c.ShownName, line, "trigger", ""));
                }
            }
            // Rebound: each spell exiled this way may be cast now, without paying its mana cost.
            foreach (var id in seat.Rebound.ToList())
            {
                if (seat.Find(id) is { } rb && seat.ZoneOf(rb) == Zone.Exile)
                    UpkeepDue.Add(new UpkeepItem(rb.Id, seat.Index, rb.ShownName, $"Rebound: cast {rb.ShownName} from exile without paying its mana cost?", "rebound", ""));
                seat.Rebound.Remove(id);
            }
            foreach (var c in seat.Exile.Where(IsSuspended).ToList())
            {
                string key = c.Counters.Keys.First(k => k.Equals("time", StringComparison.OrdinalIgnoreCase));
                c.Counters[key]--;
                int left = c.Counters[key];
                if (left <= 0)
                {
                    c.Counters.Remove(key);
                    Write($"Suspend: the last time counter came off {c.ShownName}: cast it without paying its mana cost" +
                          (c.Card.TypeLine.Contains("Creature", StringComparison.OrdinalIgnoreCase) ? " (a creature cast this way has haste)." : "."));
                    SuspendReady.Add(c.Id);
                }
                else Write($"Suspend: a time counter came off {c.ShownName} ({left} left).");
            }
        }

        public static string PhaseName(Phase p) => p switch
        {
            Phase.Upkeep => "Upkeep",
            Phase.Draw => "Draw",
            Phase.Main1 => "Main 1",
            Phase.Combat => "Combat",
            Phase.Main2 => "Main 2",
            _ => "End",
        };

        // ── Mana ─────────────────────────────────────────────────────────
        /// <summary>
        /// Tap cards for mana (one move, one undo): each makes the option's mana
        /// (with Mana Reflection, Mana Flare, Wild Growth … from the battlefield)
        /// plus <paramref name="chosen"/> (Utopia Sprawl's color, already picked).
        /// Its cost comes out of the pool (a Signet's {1}), its damage off your
        /// life (a Talisman), and a Treasure is sacrificed.
        /// </summary>
        public void TapForMana(Seat seat, IList<GameCard> cards, ManaOption option, string chosen = "")
        {
            var live = cards.Select(c => seat.Find(c.Id)).Where(c => c != null && !c.Tapped && seat.ZoneOf(c) == Zone.Battlefield)
                            .Select(c => c!).ToList();
            if (live.Count == 0) return;
            string name = live[0].ShownName;
            Remember($"Tap {(live.Count == 1 ? name : $"{live.Count} {name}")} for mana");
            _batch++;
            try
            {
                string made = "";
                int damage = 0;
                bool short_ = false;
                var because = new List<string>();
                foreach (var c in live)
                {
                    // A counter as part of the cost (Saprazzan Skerry): none left, nothing made.
                    if (option.Counter.Length > 0)
                    {
                        int have = c.Counters.GetValueOrDefault(option.Counter);
                        if (have <= 0) { Write($"{c.ShownName} has no {option.Counter.ToLowerInvariant()} counters to remove: no mana."); continue; }
                        if (have == 1) c.Counters.Remove(option.Counter); else c.Counters[option.Counter] = have - 1;
                        Write($"A {option.Counter.ToLowerInvariant()} counter comes off {c.ShownName} ({have - 1} left).");
                    }
                    var extra = option.Help.Length > 0 ? new ManaExtra() : ManaSources.ExtraFor(c, seat, Seats);   // convoke / improvise: no extras
                    foreach (var b in extra.Because) if (!because.Contains(b)) because.Add(b);
                    if (!option.NoTap) c.Tapped = true;                             // Eldrazi Spawn: sacrificed, not tapped
                    if (option.Cost.Length > 0 && !PayCore(seat, option.Cost)) short_ = true;
                    string one = ManaSources.Total(option, extra, chosen);
                    foreach (char ch in one) seat.Mana[ch.ToString()] = seat.Mana.GetValueOrDefault(ch.ToString()) + 1;
                    made += one;
                    damage += option.Damage;
                }
                string who = live.Count == 1 ? (live[0].FaceDown ? "a face-down card" : name) : $"{live.Count} × {name}";
                if (option.Help.Length > 0) Write($"{seat.Name} tapped {who} to {option.Help} (pays {(option.Mana == "C" ? "{1}" : ManaSources.Symbols(option.Mana))}).");
                else Write($"{seat.Name} tapped {who} for {ManaSources.Symbols(made)}" +
                      (because.Count > 0 ? $" ({string.Join(", ", because)})" : "") +
                      (option.Cost.Length > 0 ? (short_ ? $", paying {option.Cost} (the pool was short: pay the rest yourself)" : $", paying {option.Cost} from the pool") : "") +
                      $". Pool: {seat.ManaText}.");
                if (damage > 0)
                {
                    seat.Life -= damage;
                    Write($"{name} dealt {damage} damage to {(seat.IsYou ? "you" : seat.Name)}: {seat.Life} life.");
                }
                if (option.Sacrifice)
                    foreach (var c in live) Move(c, Zone.Graveyard);
                CheckDeaths();                                                   // the Skerry's last depletion counter: sacrificed
            }
            finally
            {
                _batch--;
            }
            Done();
        }

        /// <summary>
        /// Pay for a spell as it's played (one move): tap these sources for their mana, then take the cost out of the pool.
        /// Short: logged, the rest is yours to pay. Then it's played (its own move).
        /// </summary>
        public void PayForSpell(Seat seat, GameCard card, string cost, IList<(GameCard Card, ManaOption Option)> taps)
        {
            var c = seat.Find(card.Id);
            if (c == null) return;
            Remember($"Pay {cost} for {c.ShownName}");
            _batch++;
            try
            {
                var before = new Dictionary<string, int>(seat.Mana);
                foreach (var (src, option) in taps) TapForMana(seat, new List<GameCard> { src }, option);
                if (cost.Length == 0) _freshMana = Added(before, seat.Mana);          // an ability's cost: taken as it's activated, this mana first
                else if (PayCore(seat, cost, Added(before, seat.Mana))) Write($"Paid {cost} for {c.ShownName}. Pool: {seat.ManaText}.");
                else Write($"Paid what the pool had toward {cost} for {c.ShownName}: the rest is yours to pay. Pool: {seat.ManaText}.");
            }
            finally
            {
                _batch--;
            }
            Done();
        }

        /// <summary>Pay a cost that isn't for a card on the stack (an upkeep cost: Pact of Negation, cumulative upkeep): tap, then spend. True when it was all paid.</summary>
        public bool PayMana(Seat seat, string cost, IList<(GameCard Card, ManaOption Option)> taps, string why)
        {
            Remember($"Pay {cost} ({why})");
            bool ok;
            _batch++;
            try
            {
                var before = new Dictionary<string, int>(seat.Mana);
                foreach (var (src, option) in taps) TapForMana(seat, new List<GameCard> { src }, option);
                ok = cost.Length == 0 || PayCore(seat, cost, Added(before, seat.Mana));
                Write(ok ? $"{seat.Name} paid {cost} ({why}). Pool: {seat.ManaText}." : $"{seat.Name} couldn't pay all of {cost} ({why}).");
            }
            finally { _batch--; }
            Done();
            return ok;
        }

        /// <summary>Take a cost ("{1}", "{W/U}", "{2}{G}") out of the pool: colors first, then generic from colorless and the biggest piles. False when the pool was short.</summary>
        /// <summary>The mana just tapped in the pay window for an ability (its cost is taken out as it's activated): spent first.</summary>
        private Dictionary<string, int>? _freshMana;

        /// <summary>The mana a tap just made (what the pool has now beyond what it had).</summary>
        private static Dictionary<string, int> Added(Dictionary<string, int> before, Dictionary<string, int> now) =>
            now.Where(kv => kv.Value > before.GetValueOrDefault(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value - before.GetValueOrDefault(kv.Key));

        /// <param name="prefer">The mana just tapped for this cost: spent first, so the pool's earlier mana stays (Doubling Cube's {3}
        /// paid with the three lands ticked, the {U}{U} already there left to double).</param>
        private static bool PayCore(Seat seat, string cost, Dictionary<string, int>? prefer = null)
        {
            bool Take(string m)
            {
                if (seat.Mana.GetValueOrDefault(m) <= 0) return false;
                if (--seat.Mana[m] == 0) seat.Mana.Remove(m);
                if (prefer != null && prefer.GetValueOrDefault(m) > 0) prefer[m]--;
                return true;
            }
            bool ok = true;
            int generic = 0;
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(cost, @"\{([^}]+)\}"))
            {
                string s = m.Groups[1].Value.ToUpperInvariant();
                if (int.TryParse(s, out int n)) generic += n;
                else if (s.Contains('/')) ok &= s.Split('/').Any(Take) || (s.Split('/').Any(h => int.TryParse(h, out _)) && (generic += 2) > 0);
                else if (s.Length == 1 && "WUBRGC".Contains(s)) ok &= Take(s);
            }
            for (int i = 0; i < generic; i++)
            {
                var fresh = prefer?.Where(kv => kv.Value > 0 && seat.Mana.GetValueOrDefault(kv.Key) > 0).ToList();
                string? from = fresh is { Count: > 0 }
                    ? (fresh.Any(kv => kv.Key == "C") ? "C" : fresh.OrderByDescending(kv => kv.Value).First().Key)
                    : seat.Mana.GetValueOrDefault("C") > 0 ? "C"
                    : seat.Mana.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).Select(kv => kv.Key).FirstOrDefault();
                if (from == null) { ok = false; break; }
                Take(from);
            }
            return ok;
        }

        /// <summary>Mana an effect adds, in one move ("BBG": {B}{B}{G}, Culling Ritual's split).</summary>
        public void AddMana(Seat seat, string symbols, string from)
        {
            if (symbols.Length == 0) return;
            Remember($"{from}: add mana");
            foreach (char ch in symbols) seat.Mana[ch.ToString()] = seat.Mana.GetValueOrDefault(ch.ToString()) + 1;
            Write($"{from}: {ManaSources.Symbols(symbols)} added. Pool: {seat.ManaText}.");
            Done();
        }

        /// <summary>Add (or with a negative number, spend) mana of one kind by hand.</summary>
        public void ChangeMana(Seat seat, string kind, int delta)
        {
            int now = seat.Mana.GetValueOrDefault(kind);
            int next = Math.Max(0, now + delta);
            if (next == now) return;
            Remember(delta > 0 ? $"Add {{{kind}}}" : $"Spend {{{kind}}}");
            if (next == 0) seat.Mana.Remove(kind); else seat.Mana[kind] = next;
            Write($"{seat.Name} {(delta > 0 ? "added" : "spent")} {ManaSources.Symbols(new string(kind[0], Math.Abs(next - now)))}. Pool: {seat.ManaText}.");
            Done();
        }

        /// <summary>Empty the pool now (spent on something, or let go).</summary>
        public void EmptyMana(Seat seat)
        {
            if (seat.ManaTotal == 0) return;
            Remember("Empty the mana pool");
            seat.Mana.Clear();
            Write($"{seat.Name} emptied {seat.WhoseInLine} mana pool.");
            Done();
        }

        /// <summary>Keep this turn's mana as steps end (until the cleanup).</summary>
        public void SetKeepMana(Seat seat, bool keep)
        {
            if (seat.KeepManaThisTurn == keep) return;
            Remember(keep ? "Keep mana this turn" : "Let mana empty");
            seat.KeepManaThisTurn = keep;
            Write(keep ? $"{seat.Whose} mana stays until end of turn." : $"{seat.Whose} mana empties as steps end again.");
            Done();
        }

        /// <summary>
        /// As a step ends, unspent mana empties: except what Omnath, Upwelling and
        /// the like keep, or what Kruphix turns colorless, or all of it this turn
        /// when you've said so (until the cleanup).
        /// </summary>
        private void EmptyPools(bool cleanup)
        {
            foreach (var s in Seats)
            {
                bool keepAll = s.KeepManaThisTurn && !cleanup;
                if (cleanup) s.KeepManaThisTurn = false;
                if (ManaEmpties == ManaEmptying.Never || (ManaEmpties == ManaEmptying.EndOfTurn && !cleanup)) continue;
                if (s.ManaTotal == 0 || keepAll) continue;
                var k = ManaSources.KeepingFor(s, Seats);
                string lost = "", greyed = "";
                foreach (var m in ManaSources.Colors)
                {
                    int n = s.Mana.GetValueOrDefault(m);
                    if (n == 0 || k.Keep.Contains(m)) continue;
                    s.Mana.Remove(m);
                    if (k.ToColorless) { s.Mana["C"] = s.Mana.GetValueOrDefault("C") + n; greyed += new string(m[0], n); }
                    else lost += new string(m[0], n);
                }
                string why = k.Because.Count > 0 ? $" ({string.Join(", ", k.Because)})" : "";
                if (lost.Length > 0) Write($"{s.Whose} unspent {ManaSources.Symbols(lost)} emptied" + (s.ManaTotal > 0 ? $"; kept {s.ManaText}{why}." : "."));
                else if (greyed.Length == 0 && s.ManaTotal > 0) Write($"{s.Whose} mana stays: {s.ManaText}{why}.");
                if (greyed.Length > 0) Write($"{s.Whose} unspent {ManaSources.Symbols(greyed)} became colorless{why}. Pool: {s.ManaText}.");
            }
        }

        // ── Abilities ────────────────────────────────────────────────────
        /// <summary>What an activated ability leaves for the table to do (look at cards, search, discard, make a token it couldn't match, add mana).</summary>
        public sealed record AbilityFollowUp(EffectKind Kind, int N, string Text, TokenSpec? Token = null, int Seat = -1, IReadOnlyList<int>? Choices = null, string What = "");

        /// <summary>
        /// Activate an ability (one move, one undo): pay its costs (mana from the
        /// pool, {T}, life, loyalty, counters, sacrificing it), then do each
        /// effect the table reads, on <paramref name="target"/> when it needs one
        /// (a card id; -1 = you, -2 = an opponent). <paramref name="x"/> is X.
        /// <paramref name="tokenFor"/> finds the token an effect makes (its card,
        /// layout and spot). What's left for you (scry, search …) comes back.
        /// </summary>
        public List<AbilityFollowUp> Activate(Seat seat, GameCard card, Ability ability, int target = 0, int x = 0,
                                              Func<TokenSpec, (DeckCard Card, string Layout, double X, double Y)?>? tokenFor = null,
                                              IReadOnlyList<int>? paid = null,
                                              Func<GameCard, (double X, double Y)>? spotFor = null,
                                              IReadOnlyList<(int Target, int Amount)>? spread = null, int target2 = 0, int part = 0)
        {
            var left = new List<AbilityFollowUp>();
            bool costs = part != 2, effects = part != 1;                    // 1: costs only (onto the stack); 2: it resolves (costs paid)
            _kicked = Kicked;
            Kicked = false;                                                  // one spell's answer only
            var c = seat.Find(card.Id);
            if (c == null) return left;
            string name = c.ShownName;
            bool spell = ability.Kind == AbilityKind.Spell;
            // A spell with {X} in its mana cost: X is what was chosen as it was cast, for every X in its text.
            if (spell && x == 0 && c.ChosenX > 0 && ManaPayment.HasX(c, c.BackUp)) x = c.ChosenX;
            _selfPower = c.PowerNow ?? 0;
            _sacPower = _sacToughness = 0;
            _sacCard = null;
            _chosenCard = null;
            _lastEdict = new();
            _countersAtStart = new Dictionary<string, int>(c.Counters, StringComparer.OrdinalIgnoreCase);
            // A mode of a "choose two" spell is its own Undo step, named for the mode (Undo says which one it took back).
            // "Target opponent …" (Cruel Ultimatum): the opponent picked; at a table of two, the one across (named in the log).
            if (Regex.IsMatch(ability.Text, @"\btarget opponent\b", RegexOptions.IgnoreCase))
            {
                if (target <= -100 && -target - 100 < Seats.Count && -target - 100 != seat.Index) _onlyOpponent = -target - 100;
                else if (Seats.Count > 2 && !ability.Continued) Write($"{name}: no opponent picked: it goes to every opponent (pick one to target just them).");
            }
            Remember(part == 1 ? $"{name}: {ability.Label} (onto the stack)" : part == 2 ? $"{name}: {ability.Label} resolves" : ability.Continued ? $"{name}: the rest" : spell ? (ability.ChooseCount > 1 ? $"{name}, mode: {ability.Label.Replace("~", name)}" : $"Resolve {name}") : $"{name}: {ability.Label}");
            _batch++;
            try
            {
                if (part == 1) Write(ability.Triggered ? $"{Poss(name)} triggered ability: {ability.Text.Replace("~", name)} — on the stack."
                                                       : $"{seat.Name} activated {name}: {ability.Text.Replace("~", name)}" + (ability.HasX ? $" (X = {x})" : "") + " — on the stack.");
                else if (part == 2) Write($"{Poss(name)} ability resolves: {ability.EffectText.Replace("~", name)}");
                else if (ability.Continued) Write($"{name} goes on: {ability.Text.Replace("~", name)}");
                else Write(spell ? $"{name} resolves: {ability.Text.Replace("~", name)}" + (ability.HasX ? $" (X = {x})" : "")
                            : $"{seat.Name} activated {name}: {ability.Text.Replace("~", name)}" + (ability.HasX ? $" (X = {x})" : ""));
                if (!ability.Continued && Regex.IsMatch(ability.Text, @"\btarget opponent\b", RegexOptions.IgnoreCase) && Others(seat).Count() == 1)
                    Write($"{name} targets {Others(seat).First().Name}.");
                if (TestLog && costs) WriteHowRead(ability, target, target2, x, paid, spread);
                // ── Costs ──
                if (costs && ability.ManaCost.Length > 0)
                {
                    string cost = ability.ManaCost.Replace("{X}", x > 0 ? "{" + x + "}" : "");
                    // "This ability costs {1} less to activate for each legendary creature you control": counted now.
                    var less = Regex.Match(ability.Timing, @"costs \{(\d+)\} less to activate for each (.+?)\.", RegexOptions.IgnoreCase);
                    if (less.Success)
                    {
                        if (Stars.Phrase(less.Groups[2].Value, seat, Seats) is int times)
                        {
                            int off = int.Parse(less.Groups[1].Value) * times;
                            var generic = Regex.Match(cost, @"\{(\d+)\}");
                            if (generic.Success && off > 0)
                            {
                                int left0 = Math.Max(0, int.Parse(generic.Groups[1].Value) - off);
                                cost = cost.Remove(generic.Index, generic.Length).Insert(generic.Index, left0 > 0 ? "{" + left0 + "}" : "");
                                Write($"It costs {Math.Min(off, int.Parse(generic.Groups[1].Value))} less ({times} × {less.Groups[2].Value}).");
                            }
                        }
                        else
                        {
                            Write($"It costs less for each {less.Groups[2].Value}: the table can't count that, so pay it from the pool yourself.");
                            cost = "";
                        }
                    }
                    if (cost.Length > 0 && !PayCore(seat, cost, _freshMana)) Write($"The pool was short of {cost}: pay the rest yourself.");
                    else if (cost.Length > 0) Write($"Paid {cost} from the pool. Pool: {seat.ManaText}.");
                    _freshMana = null;
                }
                if (costs)
                {
                    if (ability.Tap)
                    {
                        if (c.Tapped) Write($"{name} was already tapped: {{T}} can't be paid (Undo takes it back).");
                        c.Tapped = true;
                    }
                    if (ability.Untap) c.Tapped = false;
                    if (ability.Life > 0) { seat.Life -= ability.Life; Write($"{seat.Name} paid {ability.Life} life: {seat.Life}."); }
                    if (ability.LifeX && x > 0) { seat.Life -= x; Write($"{seat.Name} paid {x} life: {seat.Life}."); }
                    if (ability.HalfLife) { int half = (seat.Life + 1) / 2; seat.Life -= half; Write($"{seat.Name} paid half {(seat.IsYou ? "your" : "their")} life ({half}): {seat.Life}."); }
                    if (ability.Exert) Write($"{name} is exerted: it won't untap during {seat.WhoseInLine} next untap step.");
                    if (ability.PutCount > 0) AddCounters(c, ability.PutKind, ability.PutCount);
                    if (ability.MillCost > 0) MoveTop(seat, ability.MillCost, Zone.Graveyard);
                    if (ability.ExileTopCost > 0) MoveTop(seat, ability.ExileTopCost, Zone.Exile);
                    if (ability.TapEnchanted && seat.Find(c.AttachedTo) is { } host) { host.Tapped = true; Write($"Tapped {host.ShownName}."); }
                    if (ability.Kind == AbilityKind.Loyalty)
                    {
                        if (c.LoyaltyUsedTurn == Turn) Write($"{name} already used a loyalty ability this turn (one per turn).");
                        c.LoyaltyUsedTurn = Turn;
                        int change = ability.LoyaltyX ? ability.Loyalty * x : ability.Loyalty;
                        int now = c.Counters.GetValueOrDefault("Loyalty");
                        if (now + change < 0) Write($"{name} has only {now} loyalty: it can't pay {change}.");
                        AddCounters(c, "Loyalty", change);
                    }
                    _removed = 0;
                    if (ability.RemoveCount != 0)
                    {
                        // "Remove a counter from ~": whichever kind it has the most of; "Remove all … counters": every one;
                        // "Remove one or more +1/+1 counters": X of them. How many came off is "that much" (Relic Amulet, Arcee).
                        string kind = ability.RemoveKind == "*" ? c.Counters.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).FirstOrDefault() ?? "" : ability.RemoveKind;
                        int want = ability.RemoveCount < 0 ? Math.Max(1, x) : ability.RemoveCount;
                        if (kind.Length > 0)
                        {
                            int have = c.Counters.FirstOrDefault(kv => kv.Key.Equals(kind, StringComparison.OrdinalIgnoreCase)).Value;
                            string key = c.Counters.Keys.FirstOrDefault(k => k.Equals(kind, StringComparison.OrdinalIgnoreCase)) ?? kind;
                            _removed = Math.Min(want, have);
                            AddCounters(c, key, -Math.Min(want, Math.Max(1, have)));
                        }
                        else Write($"{name} has no counters to remove.");
                    }
                    if (ability.Energy > 0)
                    {
                        if (seat.Energy < ability.Energy) Write($"{seat.Name} {seat.Has} only {seat.Energy} energy: {ability.Energy} needed.");
                        seat.Energy = Math.Max(0, seat.Energy - ability.Energy);
                        Write($"Paid {ability.Energy} energy: {seat.Energy} left.");
                    }
                    // The cards chosen to pay with, in the order of its choices.
                    int next = 0;
                    foreach (var choice in ability.Choices)
                    {
                        var chosen = new List<GameCard>();
                        if (choice.Random || choice.Count >= 999)
                        {
                            var hand = seat.Hand.Where(h => h.Id != c.Id && Abilities.Fits(h, choice.Filter)).ToList();
                            int take = Math.Min(choice.Count, hand.Count);
                            for (int i = 0; i < take; i++)
                            {
                                var pick = hand[RandomNumberGenerator.GetInt32(hand.Count)];
                                hand.Remove(pick);
                                chosen.Add(pick);
                            }
                        }
                        else
                            for (int i = 0; i < choice.Count && paid != null && next < paid.Count; i++)
                                if (seat.Find(paid[next++]) is { } p) chosen.Add(p);
                        if (chosen.Count < Math.Min(choice.Count, 999) && !choice.Random && choice.Count < 999)
                            Write($"Cost for you to pay: {choice.Text.Replace("~", name)} ({chosen.Count} of {choice.Count} chosen).");
                        foreach (var p in chosen)
                            switch (choice.Kind)
                            {
                                case ChoiceKind.Sacrifice:
                                    _sacPower = p.PowerNow ?? 0;
                                    _sacToughness = p.ToughnessNow ?? 0;
                                    _sacCard = p;
                                    Move(p, Zone.Graveyard);
                                    break;
                                case ChoiceKind.Tap: p.Tapped = true; Write($"Tapped {p.ShownName}."); break;
                                case ChoiceKind.Choose: _chosenCard = p; Write($"Chosen: {p.ShownName}."); break;
                                case ChoiceKind.ExileFromGraveyard: Move(p, Zone.Exile); break;
                                case ChoiceKind.Discard: Move(p, Zone.Graveyard); break;
                                case ChoiceKind.ReturnToHand: Move(p, Zone.Hand); break;
                                case ChoiceKind.ExileFromBattlefield: Move(p, Zone.Exile); break;
                                case ChoiceKind.RemoveCounter:
                                {
                                    string kind = choice.Counter.Length > 0 ? choice.Counter
                                                : p.Counters.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).FirstOrDefault() ?? "";
                                    if (kind.Length > 0) AddCounters(p, kind, -1);
                                    break;
                                }
                                case ChoiceKind.PutCounter: AddCounters(p, choice.Counter, choice.Amount < 0 ? x : Math.Max(1, choice.Amount)); break;   // blight X
                            }
                    }
                    foreach (var other in ability.OtherCosts) Write($"Cost for you to pay: {other.Replace("~", name)}.");
                    if (ability.Kind == AbilityKind.Cycling || ability.DiscardSelf) Move(c, Zone.Graveyard);
                    if (ability.ExileSelf) Move(c, Zone.Exile);
                    if (ability.ReturnSelfToHand) Move(c, Zone.Hand);
                    if (ability.SacrificeSelf) Move(c, Zone.Graveyard);
                }
                // A resolving instant or sorcery stays on the stack while its effects happen; it goes to the graveyard last
                // (rule 608.2n), unless it says where it goes itself ("Shuffle ~ into its owner's library", Black Sun's
                // Zenith), or it has rebound and was cast from the hand (exile, cast again at the next upkeep).
                bool goesElsewhere = ability.Effects.Any(e => e.On == EffectOn.Self && (e.Kind == EffectKind.ShuffleIn || e.Kind == EffectKind.ToLibraryTop && e.What == "beneath"));

                if (effects)
                {
                    if (part == 2 && c.SacPower + c.SacToughness > 0) { _sacPower = c.SacPower; _sacToughness = c.SacToughness; }
                    _shownFromLibrary = new List<int>();
                    _effectCounters = true;
                    _countersPut = 0;
                    _abilityCap = CardRules.AbilityCounterCap(ability.Text);
                    _abilitySource = c.Id;
                    try { DoEffects(seat, c, name, ability, target, x, tokenFor, spotFor, left, spread, target2); }
                    finally { _effectCounters = false; _abilityCap = null; }
                    bool waiting = left.Any(f => f.Kind == EffectKind.Continue || f.Kind == EffectKind.FromGraveyard && f.What.Split('|').Length > 5);
                    if (spell && !waiting && !goesElsewhere && seat.Find(c.Id) is { } done && seat.ZoneOf(done) == Zone.Stack) SpellLeavesStack(seat, done);
                    ShowFromLibrary(left);
                }
                CheckDeaths();                                                    // lethal damage, toughness 0, no loyalty
            }
            finally
            {
                _shownFromLibrary = null;
                _onlyOpponent = -1;
                _batch--;
            }
            Done();
            return left;
        }

        // ── Activated abilities on the stack ────────────────────────────
        /// <summary>The abilities waiting on the stack, by their stack item's id, with what was chosen for them.</summary>
        private readonly Dictionary<int, (Ability Ability, int Target, int X, List<(int Target, int Amount)>? Spread, int Target2)> _stackAbilities = new();

        /// <summary>
        /// Activate an ability onto the stack: its costs are paid now (tap, mana, sacrifice …: one Undo), and it waits there as an
        /// item ("Rogue's Passage: {4}, {T}: …") that either player can respond to; R resolves it (its effects happen then).
        /// </summary>
        public GameCard? PutAbilityOnStack(Seat seat, GameCard card, Ability ability, int target = 0, int x = 0, IReadOnlyList<int>? paid = null,
                                           IReadOnlyList<(int Target, int Amount)>? spread = null, int target2 = 0)
        {
            if (seat.Find(card.Id) is not { } c) return null;
            int mark = UndoMark;
            Activate(seat, c, ability, target, x, null, paid, null, spread, target2, part: 1);
            var src = FindAny(card.Id) ?? c;
            var face = new DeckCard
            {
                Name = $"{src.ShownName} — ability", TypeLine = "Ability", OracleText = ability.Text.Replace("~", src.ShownName),
                ManaCost = "", ScryfallId = src.Card.ScryfallId, ImageNormalUrl = src.Card.ImageNormalUrl, LocalImagePath = src.Card.LocalImagePath, ImageBackUrl = "",
            };
            Remember($"{src.ShownName}: ability on the stack");
            var item = new GameCard { Id = _nextId++, Card = face, Layout = src.Layout, Seat = seat.Index, IsToken = true, AbilityOf = src.Id, StackOrder = ++_stackCounter };
            seat.Stack.Insert(0, item);
            _stackAbilities[item.Id] = (ability, target, x, spread?.ToList(), target2);
            if (target != 0 && target > 0 && FindAny(target) is { } t) Write($"Target: {(t.FaceDown && t.Seat != seat.Index ? "a face-down card" : t.ShownName)}.");
            Done();
            JoinUndoSince(mark);
            return item;
        }

        /// <summary>What an ability on the stack does when it resolves: its card (where it is now) and what was chosen; null if unknown.</summary>
        public (GameCard Source, Ability Ability, int Target, int X, List<(int Target, int Amount)>? Spread, int Target2)? StackAbility(GameCard item)
        {
            if (!_stackAbilities.TryGetValue(item.Id, out var a) || FindAny(item.AbilityOf) is not { } src) return null;
            return (src, a.Ability, a.Target, a.X, a.Spread, a.Target2);
        }

        /// <summary>An ability item leaves the stack (resolved, or countered): it's gone.</summary>
        public void RemoveAbilityItem(GameCard item)
        {
            var seat = Seats[item.Seat];
            if (seat.Find(item.Id) is not { } it || seat.ZoneOf(it) != Zone.Stack) return;
            Remember($"{it.ShownName} leaves the stack");
            seat.Stack.Remove(it);
            Done();
        }

        /// <summary>
        /// A spell's additional costs, paid as it's cast ("As an additional cost to cast this spell, discard a card", Pirate's Pillage):
        /// the cards chosen are discarded, sacrificed or exiled now, and the spell won't ask again as it resolves.
        /// </summary>
        public void PayCastCosts(Seat seat, GameCard spell, IReadOnlyList<(ChoiceKind Kind, int Id)> picks)
        {
            if (seat.Find(spell.Id) is not { } c) return;
            Remember($"{c.ShownName}: additional cost");
            _batch++;
            try
            {
                foreach (var (kind, id) in picks)
                {
                    if (FindAny(id) is not { } p) continue;
                    switch (kind)
                    {
                        case ChoiceKind.Discard: Write($"{seat.Name} discarded {p.ShownName} to cast {c.ShownName}."); Move(p, Zone.Graveyard); break;
                        case ChoiceKind.Sacrifice:
                            c.SacPower = p.PowerNow ?? 0; c.SacToughness = p.ToughnessNow ?? 0;
                            Write($"{seat.Name} sacrificed {p.ShownName} to cast {c.ShownName}.");
                            Move(p, Zone.Graveyard);
                            break;
                        case ChoiceKind.ExileFromGraveyard: case ChoiceKind.ExileFromBattlefield: Move(p, Zone.Exile); break;
                        case ChoiceKind.ReturnToHand: Move(p, Zone.Hand); break;
                        case ChoiceKind.Tap: p.Tapped = true; Write($"Tapped {p.ShownName} to cast {c.ShownName}."); break;
                    }
                }
                c.CostsPaid = true;
            }
            finally { _batch--; }
            Done();
        }

        /// <summary>
        /// Casting a spell: the mana tapped just before it (clicked lands, mana added by hand) joins its Undo, so Undo puts the
        /// spell back in the hand, untaps those sources and takes their mana out of the pool. <paramref name="mark"/> is the cast's own start.
        /// </summary>
        public void JoinManaBefore(int mark)
        {
            mark = UndoIndex(mark);
            if (mark <= 0 || mark > _undo.Count) return;
            int first = mark;
            var cast = mark < _undo.Count ? _undo[mark] : null;
            while (first - 1 >= 0 && (_undo[first - 1].What.EndsWith(" for mana") || _undo[first - 1].What.EndsWith(": add mana")) &&
                   _undo[first - 1].Turn == Turn && _undo[first - 1].Phase == Phase)
                first--;
            if (first < mark) JoinUndoSince(first + _undoBase);
        }

        // ── The legend rule ──────────────────────────────────────────────
        /// <summary>Two or more legendary permanents with the same name under one player: they keep one, the rest go to the graveyard.</summary>
        public List<List<GameCard>> LegendClashes() =>
            Seats.SelectMany(s => s.Battlefield.Where(o => o.MergedInto == 0 && !o.FaceDown && !o.NotLegendary &&
                                                          o.TypeNow.Contains("Legendary", StringComparison.OrdinalIgnoreCase))
                                               .GroupBy(o => o.ShownName, StringComparer.OrdinalIgnoreCase)
                                               .Where(g => g.Count() > 1).Select(g => g.ToList()))
                 .ToList();

        /// <summary>The legend rule: keep this one; the others of its name under that player go to the graveyard (a token is gone).</summary>
        public void KeepLegend(GameCard keep)
        {
            var seat = Seats[keep.Seat];
            var rest = seat.Battlefield.Where(o => o.Id != keep.Id && o.MergedInto == 0 && !o.FaceDown && !o.NotLegendary &&
                                                   o.TypeNow.Contains("Legendary", StringComparison.OrdinalIgnoreCase) &&
                                                   o.ShownName.Equals(keep.ShownName, StringComparison.OrdinalIgnoreCase)).ToList();
            if (rest.Count == 0) return;
            Remember($"Legend rule: {keep.ShownName}");
            _batch++;
            try
            {
                Write($"Legend rule: {seat.Name} {(seat.IsYou ? "keep" : "keeps")} one {keep.ShownName}; the other{(rest.Count == 1 ? "" : "s")} go{(rest.Count == 1 ? "es" : "")} to the graveyard.");
                foreach (var o in rest) Move(o, Zone.Graveyard);
            }
            finally { _batch--; }
            Done();
        }

        /// <summary>The mana value of the card just revealed ("equal to that card's mana value").</summary>
        private int _revealedMv;

        /// <summary>
        /// "Whenever equipped creature deals combat damage during your turn, put that many loyalty counters on The Aetherspark":
        /// the creature just dealt combat damage; what's attached to it with that line gets the loyalty.
        /// </summary>
        private void LoyaltyFromCombat(GameCard from, int amount)
        {
            if (amount <= 0 || ActiveSeat != from.Seat) return;
            foreach (var eq in Seats[from.Seat].Battlefield.Where(o => o.AttachedTo == from.Id && !o.FaceDown).ToList())
                if (Regex.IsMatch(eq.ShownText ?? "", @"Whenever equipped creature deals combat damage during your turn, put that many loyalty counters on", RegexOptions.IgnoreCase))
                {
                    Write($"{from.ShownName} dealt {amount} combat damage: {amount} loyalty on {eq.ShownName}.");
                    AddCounters(eq, "Loyalty", amount);
                }
        }

        /// <summary>The cards an effect just exiled off the top of the library (for "Choose one. You may play that card this turn").</summary>
        private List<int> _lastExiled = new();

        /// <summary>
        /// An exiled card that can be played this turn (Chandra, Flameshaper's +2): shown with the hand as "Playable this turn",
        /// cast by paying its cost as usual. Not played by the end of the turn, it simply stays in exile.
        /// </summary>
        public void MakePlayable(GameCard card)
        {
            if (FindAny(card.Id) is not { } c || Seats[c.Seat].ZoneOf(c) != Zone.Exile) return;
            Remember($"{c.ShownName}: playable this turn");
            c.PlayableTurn = Turn;
            Write($"{c.ShownName} can be played this turn (it's with {Seats[c.Seat].WhoseInLine} hand, marked Playable this turn). Not played by the end of the turn, it stays in exile.");
            Done();
        }

        /// <summary>Exiled cards this player may play this turn.</summary>
        public List<GameCard> PlayableFromExile(Seat seat) => seat.Exile.Where(o => o.PlayableTurn == Turn && Turn > 0).ToList();

        /// <summary>The permanents with counters and the players with counters (poison, energy, experience) proliferate can pick now.</summary>
        public (List<GameCard> Permanents, List<Seat> Players) ProliferateChoices() =>
            (Seats.SelectMany(s => s.Battlefield.Where(o => o.MergedInto == 0 && o.Counters.Any(kv => kv.Value > 0))).ToList(),
             Seats.Where(s => s.Poison > 0 || s.Energy > 0 || s.Experience > 0).ToList());

        /// <summary>Proliferate once: each picked permanent and player gets one more of each kind of counter already there (one move).</summary>
        public void Proliferate(string source, IEnumerable<int> cardIds, IEnumerable<int> playerSeats)
        {
            var cards = cardIds.Select(FindAny).Where(o => o != null).Select(o => o!).ToList();
            var players = playerSeats.Where(i => i >= 0 && i < Seats.Count).Select(i => Seats[i]).ToList();
            Remember($"{source}: proliferate");
            _batch++;
            try
            {
                if (cards.Count == 0 && players.Count == 0) Write($"{source}: proliferate: nothing chosen.");
                foreach (var o in cards)
                    foreach (var kind in o.Counters.Where(kv => kv.Value > 0).Select(kv => kv.Key).ToList()) AddCounters(o, kind, 1);
                foreach (var pl in players)
                {
                    if (pl.Poison > 0) ChangePlayerCounter(pl, "Poison", 1);
                    if (pl.Energy > 0) ChangePlayerCounter(pl, "Energy", 1);
                    if (pl.Experience > 0) ChangePlayerCounter(pl, "Experience", 1);
                }
            }
            finally { _batch--; }
            Done();
        }

        /// <summary>A follow-up the player answers (a pick or a window) before the rest of the card goes on.</summary>
        private static bool WaitsForAnswer(AbilityFollowUp f) => f.Kind switch
        {
            EffectKind.Discard or EffectKind.PutBack or EffectKind.Search or EffectKind.Scry or EffectKind.Surveil or
            EffectKind.LookTop or EffectKind.Explore or EffectKind.Counter or EffectKind.Proliferate => true,
            EffectKind.OpponentSacrifices or EffectKind.ToLibraryTop => f.Choices != null || f.What == "choice",
            _ => false,
        };

        /// <summary>"Yes, I did" / "No, I didn't" for a "You may …" just answered: an "If you do, …" next reads it (null: not asked).</summary>
        public bool? LastDid { get; set; }

        /// <summary>What's left of a card, from <paramref name="from"/> on: kept until the choice before it is answered.</summary>
        private void StashRest(Seat seat, GameCard c, string name, Ability ability, Effect from, int x, List<AbilityFollowUp> left)
        {
            var rest = ability.Effects.SkipWhile(f => !ReferenceEquals(f, from)).ToList();
            int key = ++_pickKey;
            _pickRest[key] = (c.Id, seat.Index, name, rest, x);
            _restTargets[key] = (_restTarget, _restTarget2);
            left.Add(new AbilityFollowUp(EffectKind.Continue, rest.Count, string.Join(". ", rest.Select(r => r.Text.Replace("~", name))), Seat: seat.Index, What: key.ToString()));
        }

        /// <summary>The rest of a card, once the choice before it is answered: its card and what's left to do (null: nothing).</summary>
        public (GameCard Source, Ability More, int X, int Target, int Target2)? Continue(AbilityFollowUp f)
        {
            if (!int.TryParse(f.What, out int key) || !_pickRest.Remove(key, out var rest)) return null;
            _restTargets.Remove(key, out var t);
            if (FindAny(rest.SourceId) is not { } src) return null;
            return (src, RestAbility(src, rest.More), rest.X, t.Target, t.Target2);
        }

        /// <summary>The targets of a card whose rest waits (the rest still means them: "that creature").</summary>
        private readonly Dictionary<int, (int Target, int Target2)> _restTargets = new();
        private int _restTarget, _restTarget2;

        /// <summary>The rest of a card as an ability: a spell's rest still resolves the spell (it leaves the stack last).</summary>
        private Ability RestAbility(GameCard src, List<Effect> more)
        {
            bool spell = Seats[src.Seat].ZoneOf(src) == Zone.Stack && src.IsInstantOrSorceryNow;
            string text = string.Join(". ", more.Select(r => r.Text));
            var a = new Ability { Kind = spell ? AbilityKind.Spell : AbilityKind.Activated, Text = text, CostText = "", EffectText = text, Continued = true };
            a.Effects.AddRange(more);
            return a;
        }

        /// <summary>
        /// A resolved instant or sorcery leaves the stack, as the last step of resolving: to the graveyard, or with rebound
        /// (cast from the hand) to exile, to be cast again at its owner's next upkeep.
        /// </summary>
        private void SpellLeavesStack(Seat seat, GameCard c)
        {
            if (CardRules.HasRebound(c) && c.CastFrom == Zone.Hand)
            {
                Move(c, Zone.Exile);
                if (seat.Find(c.Id) is { } ex) { seat.Rebound.Add(ex.Id); Write($"{ex.ShownName} has rebound: exiled. At {seat.WhoseInLine} next upkeep it can be cast from exile without paying its mana cost."); }
                return;
            }
            Move(c, Zone.Graveyard);
        }

        /// <summary>An ability's or spell's effects, in order (inside <see cref="Activate"/>'s one move).</summary>
        private void DoEffects(Seat seat, GameCard c, string name, Ability ability, int target, int x,
                               Func<TokenSpec, (DeckCard Card, string Layout, double X, double Y)?>? tokenFor,
                               Func<GameCard, (double X, double Y)>? spotFor, List<AbilityFollowUp> left,
                               IReadOnlyList<(int Target, int Amount)>? spread = null, int target2 = 0)
        {
            // ── Effects ──
            GameCard? picked = target > 0 ? FindAny(target) : null;                 // yours or an opponent's
            _restTarget = target;
            _restTarget2 = target2;
            _playerTargets = spread?.Where(t => t.Target <= -100 && -t.Target - 100 < Seats.Count).Select(t => -t.Target - 100).Distinct().ToList() ?? new List<int>();
            if (target <= -100) _restTarget = target;
            bool? won = null;                                         // the last coin flip
            int lastLost = 0;                                         // life the other players just lost
            int lastDestroyed = 0, lastDealt = 0;                     // what the effect before destroyed, and the damage it dealt
            var lastMade = new List<GameCard>();                      // the tokens just created ("Put X +1/+1 counters on it")
            bool waitForPick = false;                                 // a pick from the graveyard: the rest waits for it
            var lastRolls = new List<int>();                          // the dice just rolled ("For each even result, …")
            int lastHeads = 0;                                        // "the number of coins that came up heads"
            _lastShuffledOwner = -1;
            // "Gift a card" promised (Dawn's Truce): they get it before the spell's other effects.
            if (ability.Gift.Length > 0 && _kicked)
            {
                if (Regex.IsMatch(ability.Gift, @"^an? (extra )?card$", RegexOptions.IgnoreCase))
                    foreach (var o in Others(seat).ToList()) { Write($"{name}: the gift is promised: {o.Name} draws a card."); Draw(o, 1); }
                else Write($"{name}: the gift is promised: give an opponent {ability.Gift} yourself.");
            }
            int asked = left.Count;                                   // follow-ups from the effects before this one
            foreach (var e0 in ability.Effects)
            {
                if (waitForPick) break;
                // A choice just asked for (what to discard, sacrifice, put back, search for …): what the card says after it
                // waits for the answer, so it happens in printed order (Cruel Ultimatum, Manhole Missile).
                if (left.Count > asked && left.Skip(asked).Any(WaitsForAnswer) && e0.Kind != EffectKind.DrawThatMany)
                {
                    StashRest(seat, c, name, ability, e0, x, left);
                    waitForPick = true;
                    break;
                }
                asked = left.Count;
                var e = e0;
                // "If you do, …" after a "you may" the player answered no (Manhole Missile): it doesn't happen.
                if (LastDid == false && ReferenceEquals(e0, ability.Effects[0]) && Regex.IsMatch(e.Text, @"^If you do\b", RegexOptions.IgnoreCase))
                {
                    Write($"{name}: you didn't, so \"{e.Text.Replace("~", name)}\" doesn't happen.");
                    LastDid = null;
                    continue;
                }
                LastDid = null;
                // Ashiok, Dream Render: "Spells and abilities your opponents control can't cause their controller to search their library."
                if (e.Kind == EffectKind.Search && SearchStoppedBy(seat) is { } stopper)
                {
                    Write($"{stopper.ShownName}: {seat.Name} can't search {(seat.IsYou ? "your" : "their")} library ({e.Text.Replace("~", name)} doesn't happen).");
                    continue;
                }
                if (e.Cond == "yourturn") { if (ActiveSeat != seat.Index) { Write($"Not {seat.WhoseInLine} turn: {e.Text.Replace("~", name)} doesn't happen."); continue; } }
                else if (e.Cond is "kicked" or "unkicked")
                {
                    if ((e.Cond == "kicked") != _kicked) continue;           // kicked: this one; not kicked: the other
                }
                else if (e.Cond.StartsWith("control:"))
                {
                    // "If you control a Wizard, draw a card".
                    string kind = e.Cond[8..];
                    if (!seat.Battlefield.Any(o => o.MergedInto == 0 && Abilities.Fits(o, kind)))
                    {
                        Write($"{seat.Name} controls no {kind}: {e.Text.Replace("~", name)} doesn't happen.");
                        continue;
                    }
                }
                else if (e.Cond.StartsWith("countersput:"))
                {
                    int need = int.Parse(e.Cond[12..]);
                    if (_countersPut < need)
                    {
                        Write($"{_countersPut} counter{(_countersPut == 1 ? "" : "s")} put on this way (needs {need}): {e.Text.Replace("~", name)} doesn't happen.");
                        continue;
                    }
                }
                else if (e.Cond.StartsWith("sacrificed:"))
                {
                    // "If the sacrificed creature was a Hamster, draw X cards" (Minsc & Boo).
                    string kind = e.Cond[11..];
                    if (_sacCard == null || !Abilities.Fits(_sacCard, kind))
                    {
                        Write($"The sacrificed card wasn't a {kind}: {e.Text.Replace("~", name)} doesn't happen.");
                        continue;
                    }
                }
                else if (e.Cond.StartsWith("nocounters:"))
                {
                    // "If there are no depletion counters on ~, sacrifice it" (Saprazzan Skerry).
                    string ck = e.Cond[11..];
                    if (seat.Find(c.Id) is { } still && still.Counters.Keys.Any(k => k.Equals(ck, StringComparison.OrdinalIgnoreCase) && still.Counters[k] > 0)) continue;
                }
                else if (e.Cond.Length > 0 && won is bool w && (e.Cond == "win") != w) continue;   // the other half of the flip
                int n = e.Amount(x);
                if (e.Per.Length > 0)
                {
                    // "… for each Elf you control": counted now. "For each creature destroyed this way": what the effect before destroyed.
                    if (System.Text.RegularExpressions.Regex.IsMatch(e.Per, @"destroyed this way$")) n *= lastDestroyed;
                    else if (e.Per is "even result" or "odd result")
                    {
                        // Attempted Murder: one for each die that came up even (or odd).
                        int times = lastRolls.Count(r => r % 2 == 0 == (e.Per == "even result"));
                        if (times == 0) { Write($"No {e.Per}s: {e.Text.Replace("~", name)} doesn't happen."); continue; }
                        n *= times;
                    }
                    else if (Stars.Phrase(e.Per, seat, Seats) is int times)
                    {
                        n *= times;
                        if (e.Kind == EffectKind.Pump) e = e with { P = e.P * times, T = e.T * times };   // "+1/+1 … for each basic land type"
                    }
                    else { Write($"For you to do: {e.Text.Replace("~", name)} (the table can't count \"{e.Per}\")."); continue; }
                }
                GameCard? on = e.On == EffectOn.Self ? seat.Find(c.Id)
                             : e.Second ? (target2 > 0 ? FindAny(target2) : null)                  // "another target creature"
                             : e.On is EffectOn.Target or EffectOn.AnyTarget ? picked
                             : e.On == EffectOn.Enchanted && seat.Find(c.Id) is { AttachedTo: > 0 } self ? seat.Find(self.AttachedTo)
                             : null;
                IEnumerable<GameCard> each = e.What.StartsWith("multi:") && spread != null
                                               ? spread.Select(sp => FindAny(sp.Target)).Where(o => o != null && Seats[o.Seat].ZoneOf(o) == Zone.Battlefield).Select(o => o!).ToList()
                                           : e.On == EffectOn.EachYours ? seat.Battlefield.Where(o => o.IsCreatureNow && o.MergedInto == 0).ToList()
                                           : e.On == EffectOn.EachCreature ? Seats.SelectMany(s => s.Battlefield.Where(o => o.IsCreatureNow && o.MergedInto == 0)).ToList()
                                           : on != null && Seats[on.Seat].ZoneOf(on) == Zone.Battlefield ? new[] { on } : Array.Empty<GameCard>();
                switch (e.Kind)
                {
                    case EffectKind.Draw when e.What.StartsWith("sacrificed"):
                        Draw(seat, e.What.EndsWith("power") ? _sacPower : _sacToughness);
                        break;
                    case EffectKind.Draw when e.What == "reveal":
                    {
                        // "Reveal the top card of your library and put it into your hand": shown to the table as it goes.
                        if (seat.Library.FirstOrDefault() is not { } shown) { Write($"{name}: the library is empty: nothing to reveal."); _revealedMv = 0; break; }
                        _revealedMv = (int)Math.Round(shown.Card.ManaValue);
                        Write($"{seat.Name} revealed {shown.ShownName} (mana value {_revealedMv}) and put it into {(seat.IsYou ? "your" : "their")} hand.");
                        Move(shown, Zone.Hand);
                        break;
                    }
                    case EffectKind.Draw when e.What == "greatest power":
                        Draw(seat, seat.Battlefield.Where(o => o.IsCreatureNow && o.MergedInto == 0).Select(o => o.PowerNow ?? 0).DefaultIfEmpty(0).Max());
                        break;
                    case EffectKind.Chosen: break;                           // picked and done as it was cast or activated
                    case EffectKind.Discard when e.On is EffectOn.Player or EffectOn.Opponents:
                        // "Target player discards two cards" (Bog Down): that player picks them (you, or the player across the table).
                        foreach (var ds in e.On == EffectOn.Opponents ? Others(seat).ToList()
                                         : _playerTargets.Count > 0 || target == -4 ? PlayersFor(seat, target) : new List<Seat> { PlayerFor(seat, target) })
                            left.Add(new AbilityFollowUp(EffectKind.Discard, Math.Max(1, n), e.Text, Seat: ds.Index));
                        break;
                    case EffectKind.Draw when e.What == "my hand":
                        Draw(seat, seat.Hand.Count);
                        break;
                    case EffectKind.Draw when e.What == "their hand":
                        Draw(seat, Others(seat).FirstOrDefault()?.Hand.Count ?? 0);
                        break;
                    case EffectKind.Draw when e.What == "and others":
                        Draw(seat, n);
                        foreach (var os in Others(seat).ToList()) Draw(os, n);
                        break;
                    case EffectKind.Mana when e.What == "double":
                        // "Double the amount of each type of unspent mana you have" (Doubling Cube).
                        foreach (var mk in seat.Mana.Keys.ToList()) seat.Mana[mk] *= 2;
                        Write(seat.ManaTotal > 0 ? $"{Poss(seat.Name)} unspent mana doubled: {seat.ManaTotal} in the pool." : "No unspent mana to double.");
                        break;
                    case EffectKind.Draw: Draw(seat, n); break;
                    case EffectKind.TopSplit:
                    {
                        // "Put all land cards revealed this way into your hand and the rest into your graveyard" (Mulch).
                        var sParts = e.What.Split('|');
                        var shown = seat.Library.Take(Math.Max(1, n)).ToList();
                        Write($"{seat.Name} revealed {string.Join(", ", shown.Select(o => o.ShownName))}.");
                        foreach (var rc2 in shown)
                        {
                            string dest = Abilities.Fits(rc2, sParts[0]) ? sParts[1] : sParts[2];
                            switch (dest)
                            {
                                case "hand": Move(rc2, Zone.Hand); break;
                                case "graveyard": Move(rc2, Zone.Graveyard); break;
                                case "bottom": Move(rc2, Zone.Library, Place.Bottom); break;
                                case "battlefield":
                                    var rAt2 = spotFor?.Invoke(rc2) ?? (0.3, 0.1);
                                    Move(rc2, Zone.Battlefield, Place.Top, rAt2.X, rAt2.Y);
                                    break;
                            }
                        }
                        break;
                    }
                    case EffectKind.TopCardIf:
                    {
                        // "Reveal the top card. If it's a land card, put it onto the battlefield. Otherwise, put it into your hand."
                        var tParts = e.What.Split('|');
                        // "… then reveals the top card of their library. If it's a permanent card, they put it onto the battlefield" (Chaos Warp): the owner's.
                        var topSeat = tParts.Contains("owner") && _lastShuffledOwner >= 0 && _lastShuffledOwner < Seats.Count ? Seats[_lastShuffledOwner] : seat;
                        if (topSeat.Library.FirstOrDefault() is not { } topCard) { Write("The library is empty: nothing to reveal."); break; }
                        _shownFromLibrary?.Add(topCard.Id);
                        bool fits = tParts[0] == "permanent" ? IsPermanentCard(topCard) : Abilities.Fits(topCard, tParts[0]);
                        string whereTo = fits ? tParts[1] : tParts.Length > 2 ? tParts[2] : "top";
                        Write($"{topSeat.Name} revealed {topCard.ShownName}: {(fits ? "it's" : "not")} a {tParts[0]} card.");
                        switch (whereTo)
                        {
                            case "battlefield":
                                var tAt = spotFor?.Invoke(topCard) ?? (0.3, 0.1);
                                Move(topCard, Zone.Battlefield, Place.Top, tAt.X, tAt.Y);
                                break;
                            case "hand": Move(topCard, Zone.Hand); break;
                            case "graveyard": Move(topCard, Zone.Graveyard); break;
                            case "bottom": Move(topCard, Zone.Library, Place.Bottom); break;
                            default: Write("It stays on top."); break;
                        }
                        break;
                    }
                    case EffectKind.Counter:
                        left.Add(new AbilityFollowUp(e.Kind, n, e.Text, What: e.What));
                        break;
                    case EffectKind.ExileIfDies:
                        foreach (var o in each)
                        {
                            o.ExileIfDies = true;
                            Write($"{o.ShownName}: if it would die this turn, it's exiled instead.");
                        }
                        break;
                    case EffectKind.MustAttack when e.On == EffectOn.Player:
                    {
                        // "Creatures target player controls attack this turn if able".
                        var whose = PlayerFor(seat, target);
                        foreach (var o in whose.Battlefield.Where(o => o.IsCreatureNow && o.MergedInto == 0))
                            if (!o.TempKeywords.Contains("Must attack")) o.TempKeywords.Add("Must attack");
                        Write($"{Poss(whose.Name)} creatures attack this turn if able.");
                        break;
                    }
                    case EffectKind.MustAttack:
                    case EffectKind.MustBlock:
                        foreach (var o in each)
                        {
                            string kw = e.Kind == EffectKind.MustAttack ? "Must attack" : e.What == "lure" ? "Lure" : e.What == "blocked" ? "Must be blocked" : "Must block";
                            if (!o.TempKeywords.Contains(kw)) o.TempKeywords.Add(kw);
                            Write(e.Kind == EffectKind.MustAttack ? $"{o.ShownName} attacks this turn if able."
                                  : e.What == "lure" ? $"All creatures able to block {o.ShownName} this turn do so."
                                  : e.What == "blocked" ? $"{o.ShownName} must be blocked this turn if able."
                                  : $"{o.ShownName} blocks this turn if able.");
                        }
                        break;
                    case EffectKind.TapAll:
                    {
                        var tapParts = e.What.Split('|');
                        foreach (var ts in Seats.Where(s => (!tapParts.Contains("yours") || s == seat) && (!tapParts.Contains("theirs") || s != seat)).ToList())
                            SetTapped(ts, ts.Battlefield.Where(o => !o.Tapped && o.MergedInto == 0 && Abilities.Fits(o, tapParts[0])).ToList(), true);
                        break;
                    }
                    case EffectKind.ShuffleGraveyard:
                        foreach (var gc in seat.Graveyard.ToList()) Move(gc, Zone.Library);
                        Shuffle(seat);
                        break;
                    case EffectKind.DoubleCounters:
                        foreach (var o in each) AddCounters(o, e.What, o.Counters.GetValueOrDefault(e.What));
                        break;
                    case EffectKind.PutBack:
                        left.Add(new AbilityFollowUp(EffectKind.PutBack, n, e.Text, What: e.What));
                        break;
                    case EffectKind.GainLife when e.What == "per creature":
                        ChangeLife(seat, n * seat.Battlefield.Count(o => o.IsCreatureNow && o.MergedInto == 0));
                        break;
                    case EffectKind.GainLife when e.What.StartsWith("sacrificed"):
                        ChangeLife(seat, e.What.EndsWith("power") ? _sacPower : _sacToughness);
                        break;
                    case EffectKind.GainLife when e.What == "dealt":
                        if (lastDealt > 0) ChangeLife(seat, lastDealt);
                        break;
                    case EffectKind.GainLife when e.What == "lost":
                        if (lastLost > 0) ChangeLife(seat, lastLost); else Write("No life was lost this way: nothing to gain.");
                        break;
                    case EffectKind.GainLife when e.What.StartsWith("target:"):
                        if (picked != null && (e.What.EndsWith("power") ? picked.PowerNow : e.What.EndsWith("mana value") ? (int)picked.Card.ManaValue : picked.ToughnessNow) is int lifeFrom && lifeFrom > 0)
                            ChangeLife(seat, lifeFrom);
                        else Write($"For you to do: {e.Text.Replace("~", name)}.");
                        break;
                    case EffectKind.GainLife when e.What.StartsWith("that:"):
                    case EffectKind.LoseLife when e.What.StartsWith("that:"):
                    {
                        // From what was just sacrificed by an edict, picked from a graveyard, or targeted.
                        string stat = e.What[5..];
                        int? Of(GameCard g) => stat switch { "power" => g.PowerNow, "toughness" => g.ToughnessNow, _ => (int)g.Card.ManaValue };
                        int? amount = _lastEdict.Count > 0 ? _lastEdict.Sum(t => stat == "power" ? t.Power : stat == "toughness" ? t.Toughness : t.Mv)
                                    : _lastPicked.Count > 0 ? _lastPicked.Sum(g => Of(g) ?? 0)
                                    : on != null ? Of(on) : null;
                        int pendingEdict = left.Count(f => f.Kind == EffectKind.OpponentSacrifices);
                        if (amount == null || amount == 0 && pendingEdict > 0)
                        {
                            if (pendingEdict > 0)
                            {
                                // The player picks what to sacrifice: the life comes with their pick.
                                for (int li = 0; li < left.Count; li++)
                                    if (left[li].Kind == EffectKind.OpponentSacrifices) left[li] = left[li] with { What = (e.Kind == EffectKind.GainLife ? "gain:" : "lose:") + stat };
                                break;
                            }
                            Write($"{e.Text.Replace("~", name)}: yours to count.");
                            break;
                        }
                        ChangeLife(seat, e.Kind == EffectKind.GainLife ? amount.Value : -amount.Value);
                        break;
                    }
                    case EffectKind.GainLife: ChangeLife(seat, n); break;
                    case EffectKind.LoseLife when e.What.StartsWith("target:"):
                        // "Destroy target nonblack creature. You lose life equal to that creature's toughness" (Vendetta).
                        if (picked != null && (e.What.EndsWith("power") ? picked.PowerNow : e.What.EndsWith("mana value") ? (int)picked.Card.ManaValue : picked.ToughnessNow) is int lifeTo && lifeTo > 0)
                            ChangeLife(seat, -lifeTo);
                        else Write($"For you to do: {e.Text.Replace("~", name)}.");
                        break;
                    case EffectKind.LoseLife when e.What == "become":
                        ChangeLife(seat, n - seat.Life);                       // "Your life total becomes 10"
                        break;
                    case EffectKind.LoseLife when e.What.EndsWith("exchange"):
                    {
                        // "Two target players exchange life totals" (Soul Conduit): the two players ticked (at a table of two: you both).
                        var pair = _playerTargets.Count == 2 ? _playerTargets.Select(i => Seats[i]).ToList()
                                 : Others(seat).FirstOrDefault() is { } other ? new List<Seat> { seat, other } : new List<Seat>();
                        if (pair.Count == 2)
                        {
                            int a = pair[0].Life, b = pair[1].Life;
                            ChangeLife(pair[0], b - a);
                            ChangeLife(pair[1], a - b);
                        }
                        else Write("Exchange life totals: there's no other player at the table.");
                        break;
                    }
                    case EffectKind.LoseLife when e.What == "half": ChangeLife(seat, -((seat.Life + 1) / 2)); break;
                    case EffectKind.LoseLife: ChangeLife(seat, -n); break;
                    case EffectKind.OpponentsLoseLife:
                        lastLost = HurtOthers(seat, n, $"Each opponent loses {n} life");
                        if (e.What.Length > 0 && Abilities.Number(e.What) is int gain) ChangeLife(seat, gain < 0 ? x : gain);
                        break;
                    case EffectKind.Counters when e.What == "Energy|you":
                        ChangePlayerCounter(seat, "Energy", Math.Max(1, n));        // "You get {E}{E}"
                        break;
                    case EffectKind.Counters when e.What.EndsWith("|made"):
                    {
                        // On the token just made: "Create a 0/0 Ooze token. Put X +1/+1 counters on it".
                        string kind = e.What[..^5];
                        var onTokens = lastMade.Where(o => seat.Find(o.Id) != null && seat.ZoneOf(o) == Zone.Battlefield).ToList();
                        // "Put X +1/+1 counters on it, where X is two plus …" (Slime Against Humanity): X counted now.
                        if (n <= 0 && Regex.Match(e.Text, @", where X is (.+)$", RegexOptions.IgnoreCase) is { Success: true } xIs &&
                            Stars.Count(xIs.Groups[1].Value.Replace("~", name), seat, Seats) is int counted)
                        {
                            n = counted;
                            Write($"{name}: X is {n}.");
                        }
                        if (n <= 0 || onTokens.Count == 0) { Write($"For you to do: {e.Text.Replace("~", name)}."); break; }
                        foreach (var o in onTokens) AddCounters(o, kind, n);
                        break;
                    }
                    case EffectKind.Counters when e.What.EndsWith("|player"):
                    {
                        // "Put a +1/+1 counter on each creature target player controls" (Collective Effort).
                        var whose = target <= -100 || _playerTargets.Count > 0 ? PlayersFor(seat, target) : target == -1 || Seats.Count == 1 ? new List<Seat> { seat } : Others(seat).ToList();
                        foreach (var ps in whose)
                            foreach (var o in ps.Battlefield.Where(o => o.IsCreatureNow && o.MergedInto == 0).ToList()) AddCounters(o, e.What[..^7], n);
                        break;
                    }
                    case EffectKind.Counters when e.What.Contains("|with:"):
                    {
                        // "Put a +1/+1 counter on each creature you control with a +1/+1 counter on it" (Dueling Coach).
                        var wParts = e.What.Split("|with:");
                        foreach (var o in each.Where(o => o.Counters.GetValueOrDefault(wParts[1]) > 0).ToList()) AddCounters(o, wParts[0], n);
                        break;
                    }
                    case EffectKind.Counters when e.What.StartsWith("divided:"):
                    {
                        // "Distribute two +1/+1 counters among one or two target creatures": as you split them.
                        string dk = e.What.Split(':').Skip(2).FirstOrDefault() ?? "+1/+1";
                        if (spread == null || spread.Count == 0) { Write($"For you to do: {e.Text.Replace("~", name)}."); break; }
                        foreach (var (dt, da) in spread)
                            if (FindAny(dt) is { } dc && Seats[dc.Seat].ZoneOf(dc) == Zone.Battlefield) AddCounters(dc, dk, da);
                        break;
                    }
                    case EffectKind.Counters when e.What.EndsWith("|entered"):
                        // "…on each creature you control that entered this turn" (Guinan).
                        foreach (var o in each.Where(o => o.EnteredTurn == Turn).ToList()) AddCounters(o, e.What[..^8], n);
                        break;
                    case EffectKind.Counters when e.What.EndsWith("|walkers"):
                        // "…and a loyalty counter on each other planeswalker you control" (Ajani, the Greathearted).
                        foreach (var o in seat.Battlefield.Where(o => o.Id != c.Id && o.MergedInto == 0 && o.FaceType(o.BackUp ? 1 : 0).Contains("Planeswalker", StringComparison.OrdinalIgnoreCase)).ToList())
                            AddCounters(o, e.What[..^8].Equals("loyalty", StringComparison.OrdinalIgnoreCase) ? "Loyalty" : e.What[..^8], n);
                        break;
                    case EffectKind.Counters when e.What.EndsWith("|move"):
                    {
                        // "Move a +1/+1 counter from ~ onto target creature" (Simic Fluxmage).
                        string mk = e.What[..^5];
                        if (seat.Find(c.Id) is not { } mover || mover.Counters.GetValueOrDefault(mk) <= 0) { Write($"{name} has no {mk} counter to move."); break; }
                        if (on == null || Seats[on.Seat].ZoneOf(on) != Zone.Battlefield) { Write($"For you to do: {e.Text.Replace("~", name)}."); break; }
                        AddCounters(mover, mk, -1);
                        AddCounters(on, mk, 1);
                        break;
                    }
                    case EffectKind.Counters when e.What.EndsWith("|remove"):
                        // "Remove a time counter from ~" (Greater Gargadon): wherever it is; "Remove a -1/-1 counter from target creature".
                        if ((e.On == EffectOn.Target ? on : seat.Find(c.Id)) is { } rc && rc.Counters.GetValueOrDefault(e.What[..^7]) > 0) AddCounters(rc, e.What[..^7], -Math.Min(n, rc.Counters[e.What[..^7]]));
                        else Write($"{name} has no {e.What[..^7]} counter to remove.");
                        break;
                    case EffectKind.Counters when e.What == "double" || e.What.StartsWith("double:"):
                        // "Double the number of each kind of counter on target creature" (Ferrafor): as many again of each kind;
                        // "Double the number of +1/+1 counters on each creature you control" (Bristly Bill): that kind only.
                        foreach (var o in each)
                            foreach (var kv in o.Counters.ToList())
                                if (e.What == "double" || kv.Key.Equals(e.What[7..], StringComparison.OrdinalIgnoreCase)) AddCounters(o, kv.Key, kv.Value);
                        break;
                    case EffectKind.Counters when e.What.StartsWith("multi:"):
                        // "Support 2": a counter on each one picked.
                        foreach (var o in each) AddCounters(o, e.What.Split('|').ElementAtOrDefault(1) ?? "+1/+1", Math.Max(1, n));
                        break;
                    case EffectKind.Counters: foreach (var o in each) AddCounters(o, e.What, n); break;
                    case EffectKind.Pump when e.What == "|player":
                    {
                        // "Creatures target player controls get -1/-1" (Marsh Casualties, Day): you, or the player across the table.
                        var whose = target <= -100 || _playerTargets.Count > 0 ? PlayersFor(seat, target) : target == -1 || Seats.Count == 1 ? new List<Seat> { seat } : Others(seat).ToList();
                        foreach (var ps in whose)
                            foreach (var o in ps.Battlefield.Where(o => o.IsCreatureNow && o.MergedInto == 0).ToList()) Pump(o, e.P, e.T);
                        break;
                    }
                    case EffectKind.Pump:
                    {
                        // "Zombies you control get +2/+1 …. Other creatures you control get +1/+1" (In Oketra's Name): the
                        // "other" ones are the creatures the sentence before didn't cover.
                        var named = ability.Effects.TakeWhile(f => !ReferenceEquals(f, e0))
                                           .Where(f => f.Kind == EffectKind.Pump && f.What.StartsWith("|type:")).Select(f => f.What[6..]).ToList();
                        foreach (var o in each)
                        {
                            if (e.Other && o.Id == c.Id) continue;                  // "Other creatures you control"
                            if (e.Other && named.Any(t => Abilities.Fits(o, t))) continue;
                            if (e.What == "|attacking" && !o.Attacking) continue;  // "Attacking creatures get +1/+0"
                            if (e.What == "|blocking" && o.Blocking == 0) continue;    // "Blocking creatures get +0/+3" (Piety)
                            if (e.What.StartsWith("|type:") && !Abilities.Fits(o, e.What[6..])) continue;           // "Dragons you control get +1/+1"
                            if (e.What == "|double") { Pump(o, o.PowerNow ?? 0, o.ToughnessNow ?? 0); continue; }   // "Double ~'s power and toughness"
                            if (e.What.StartsWith("|sac:")) { int sv = e.What.EndsWith("power") ? _sacPower : _sacToughness; Pump(o, -sv, -sv); continue; }   // Tip the Scales
                            if (e.What.StartsWith("|with:") && !Keywords.For(o, Seats[o.Seat], Seats, ActiveSeat).Contains(e.What[6..], StringComparer.OrdinalIgnoreCase)) continue;   // "Creatures you control with flying"
                            Pump(o, e.P, e.T);
                            if (!e.What.StartsWith('|')) foreach (var k in Keywords.ListOf(e.What)) if (!o.TempKeywords.Contains(k)) o.TempKeywords.Add(k);
                        }
                        break;
                    }
                    case EffectKind.GainKeywords:
                    {
                        // "Creatures without flying can't block this turn": What is "keywords|-flying".
                        var kwParts = e.What.Split('|');
                        // "Permanents you control gain indestructible": every permanent of yours, not just creatures.
                        if (kwParts.Contains("permanents")) each = seat.Battlefield.Where(o => o.MergedInto == 0).ToList();
                        foreach (var o in each)
                        {
                            if (kwParts.Length > 1 && kwParts[1] != "permanents")
                            {
                                bool flies = Keywords.For(o, Seats[o.Seat], Seats, ActiveSeat).Contains("Flying");
                                if (kwParts[1] == "-flying" && flies || kwParts[1] == "flying" && !flies) continue;
                            }
                            foreach (var k in kwParts[0].Split(", ")) if (!o.TempKeywords.Contains(k)) o.TempKeywords.Add(k);
                            if (kwParts.Contains("you") && o == each.FirstOrDefault()) Write($"{seat.Name} also gains {kwParts[0].ToLowerInvariant()} until end of turn (yours to keep in mind).");
                            Write(kwParts[0].StartsWith('-') ? $"{o.ShownName} loses {kwParts[0].Replace("-", "").ToLowerInvariant()} until end of turn."
                                                             : $"{o.ShownName} gains {kwParts[0].ToLowerInvariant()} until end of turn.");
                        }
                        break;
                    }
                    case EffectKind.Mill:
                    {
                        // "Target player mills": you (-1) or the player across the table; "Each player / each opponent mills".
                        var millSeats = e.What == "each" ? Seats.ToList()
                                      : e.On == EffectOn.Player && (target <= -100 || _playerTargets.Count > 0) ? PlayersFor(seat, target)
                                      : e.What == "others" || e.On == EffectOn.Player && target != -1 ? Others(seat).ToList()
                                      : new List<Seat> { seat };
                        if (millSeats.Count == 0) { Write($"{e.Text.Replace("~", name)}: no opponent at the table."); break; }
                        foreach (var millSeat in millSeats) MoveTop(millSeat, n, Zone.Graveyard);
                        break;
                    }
                    case EffectKind.Token when e.What == "controller":
                        // "That creature's controller creates a 3/3 Frog Lizard": under the player who had it.
                        if (picked != null && tokenFor?.Invoke(e.Token!) is { } ct) CreateToken(Seats[picked.Seat], ct.Card, ct.X, ct.Y, ct.Layout, Math.Max(1, n));
                        else left.Add(new AbilityFollowUp(EffectKind.Token, Math.Max(1, n), e.Text, e.Token));
                        break;
                    case EffectKind.Token when e.What == "attach":
                    {
                        // A Role (an Aura token) made already attached: to the card itself, or to the target.
                        var host = e.On == EffectOn.Target ? on : seat.Find(c.Id);
                        if (host == null || Seats[host.Seat].ZoneOf(host) != Zone.Battlefield) { Write($"{e.Text.Replace("~", name)}: nothing to attach it to."); break; }
                        if (tokenFor?.Invoke(e.Token!) is { } rt)
                        {
                            var roleTok = CreateToken(Seats[host.Seat], rt.Card, host.X, host.Y, rt.Layout);
                            FaceToward(roleTok, e.Token!);
                            Attach(roleTok, host);
                        }
                        else left.Add(new AbilityFollowUp(EffectKind.Token, 1, e.Text, e.Token));
                        break;
                    }
                    case EffectKind.Token:
                        if (tokenFor?.Invoke(e.Token!) is { } t)
                        {
                            var made = CreateToken(seat, t.Card, t.X, t.Y, t.Layout, Math.Max(1, n), spotFor: spotFor);
                            lastMade = seat.Battlefield.Where(o => o.IsToken && o.Card == t.Card).TakeLast(Math.Max(1, n)).ToList();
                            if (e.Token!.Tapped)
                                foreach (var o in seat.Battlefield.Where(o => o.IsToken && o.Card == t.Card && !o.Tapped).TakeLast(Math.Max(1, n))) o.Tapped = true;
                        }
                        else
                        {
                            lastMade = new List<GameCard>();
                            left.Add(new AbilityFollowUp(EffectKind.Token, Math.Max(1, n), e.Text, e.Token));
                        }
                        break;
                    case EffectKind.Damage when e.On == EffectOn.EachCreature && e.What != "own power":
                        foreach (var s in Seats)
                            foreach (var o in s.Battlefield.Where(o => o.MergedInto == 0 && (o.IsCreatureNow ||
                                         e.What.Contains("+walkers") && o.FaceType(o.BackUp ? 1 : 0).Contains("Planeswalker", StringComparison.OrdinalIgnoreCase))).ToList())
                            {
                                bool flies = Keywords.For(o, s, Seats, ActiveSeat).Contains("Flying");
                                string which = e.What.Replace("+players", "").Replace("+walkers", "");
                                if (which == "|attacking" && !o.Attacking || which == "|blocking" && o.Blocking == 0) continue;
                                if (e.Other && o.Id == c.Id) continue;                                            // "each other creature with flying"
                                if (which.StartsWith("|non:") && Abilities.Fits(o, which[5..])) continue;          // "each non-Dragon creature"
                                if (which == "flying" && !flies || which == "-flying" && flies) continue;
                                MarkDamage(o, n);
                            }
                        if (e.What.EndsWith("+players"))
                        {
                            DamagePlayer(seat, n);
                            HurtOthers(seat, n, $"Each other player takes {n} damage");
                        }
                        break;
                    case EffectKind.Animate:
                    {
                        // "They become 6/6 Elemental creatures. They're still lands": up into the creatures' row, attack and block like any creature.
                        var ap = e.What.Split('|');
                        string anim = string.Join("|", ap.Skip(1));
                        foreach (var o in each.ToList())
                        {
                            bool wasCreature = o.IsCreatureNow;
                            // "with power and toughness each equal to its mana value" (Karn's Touch).
                            o.Animated = ap.ElementAtOrDefault(1) == "mv/mv" ? anim.Replace("mv/mv", $"{(int)o.Card.ManaValue}/{(int)o.Card.ManaValue}") : anim;
                            if (!wasCreature && spotFor?.Invoke(o) is { } at) { o.X = at.X; o.Y = at.Y; }
                            Write($"{o.ShownName} is now a {ap.ElementAtOrDefault(1)} {ap.ElementAtOrDefault(2)} creature (still a {o.FaceType(o.BackUp ? 1 : 0)})" +
                                  (ap.ElementAtOrDefault(3) == "eot" ? " until end of turn." : "."));
                        }
                        break;
                    }
                    case EffectKind.DestroyByCounters:
                    {
                        // "Destroy each nonland permanent with mana value equal to the number of charge counters on ~" (Ratchet Bomb):
                        // counted as it was activated (it's sacrificed as part of the cost).
                        var dp = e.What.Split('|');
                        int count = _countersAtStart.FirstOrDefault(kv => kv.Key.Equals(dp.ElementAtOrDefault(1) ?? "", StringComparison.OrdinalIgnoreCase)).Value;
                        var gone = Seats.SelectMany(s2 => s2.Battlefield.Where(o => o.MergedInto == 0 && Abilities.Fits(o, dp[0]) && (int)o.Card.ManaValue == count)).ToList();
                        foreach (var o in gone) if (Seats[o.Seat].Find(o.Id) is { } live && Seats[o.Seat].ZoneOf(live) == Zone.Battlefield) Move(live, Zone.Graveyard);
                        Write($"{name} had {count} {dp.ElementAtOrDefault(1)} counter{(count == 1 ? "" : "s")}: {gone.Count} permanent{(gone.Count == 1 ? "" : "s")} with mana value {count} destroyed.");
                        break;
                    }
                    case EffectKind.RevealLands:
                    {
                        // "Reveal cards … until you reveal X land cards. Put those land cards onto the battlefield tapped and the rest on the bottom
                        // in a random order" (Open the Way): shown to the table like any reveal.
                        int need = Math.Max(0, n), found = 0;
                        var passed = new List<GameCard>();
                        while (found < need && seat.Library.Count > 0)
                        {
                            var nextUp = seat.Library[0];
                            _shownFromLibrary?.Add(nextUp.Id);
                            if (nextUp.FaceType(0).Contains("Land", StringComparison.OrdinalIgnoreCase))
                            {
                                var at = spotFor?.Invoke(nextUp) ?? (0.3, 0.6);
                                Move(nextUp, Zone.Battlefield, Place.Top, at.X, at.Y, tapped: e.What == "tapped");
                                found++;
                            }
                            else { seat.Library.RemoveAt(0); passed.Add(nextUp); }
                        }
                        foreach (var r in passed.OrderBy(_ => RandomNumberGenerator.GetInt32(int.MaxValue))) seat.Library.Add(r);
                        Write($"{name}: {found} land{(found == 1 ? "" : "s")} onto the battlefield{(e.What == "tapped" ? " tapped" : "")}, {passed.Count} card{(passed.Count == 1 ? "" : "s")} to the bottom in a random order.");
                        break;
                    }
                    case EffectKind.ToHand when e.What == "and self":
                    {
                        // "Return ~ and another target creature to their owners' hands" (Coastal Wizard).
                        if (on != null && on.Id != c.Id && Seats[on.Seat].ZoneOf(on) == Zone.Battlefield) Move(on, Zone.Hand);
                        if (seat.Find(c.Id) is { } selfBack && seat.ZoneOf(selfBack) == Zone.Battlefield) Move(selfBack, Zone.Hand);
                        break;
                    }
                    case EffectKind.CopyToken when e.What.StartsWith("picked"):
                    {
                        // "Create a token that's a copy of it, except it's a 4/4 black Zombie" (The Scarab God): the card just picked or exiled.
                        var src = _lastPicked.LastOrDefault();
                        if (src == null) { Write($"{e.Text.Replace("~", name)}: no card to copy."); break; }
                        var cp = e.What.Split('|');
                        var card = src.Card;
                        if (cp.Length >= 3)
                        {
                            var pt = cp[1].Split('/');
                            card = CopyOf(src.Card);
                            card.Power = pt[0]; card.Toughness = pt[1];
                            card.TypeLine = Regex.Replace(card.TypeLine ?? "", @"—.*$", "— " + cp[2].Split(' ').Last()).Trim();
                        }
                        var spot = spotFor?.Invoke(src) ?? (0.4, 0.3);
                        CreateToken(seat, card, spot.X, spot.Y, src.Layout, 1, src.Loyalty);
                        if (cp.Length >= 3) Write($"The copy of {src.ShownName} is a {cp[1]} {cp[2]}.");
                        break;
                    }
                    case EffectKind.CastFromAmong:
                    {
                        var free = _lastExiledTop.Where(id => FindAny(id) is { } o && Seats[o.Seat].ZoneOf(o) == Zone.Exile).ToList();
                        if (free.Count == 0) { Write($"{name}: nothing exiled to play."); break; }
                        left.Add(new AbilityFollowUp(EffectKind.CastFromAmong, free.Count, e.Text.Replace("~", name), Seat: seat.Index, Choices: free, What: e.What));
                        break;
                    }
                    case EffectKind.Emblem:
                        seat.Emblems.Add(e.What);
                        while (seat.EmblemFrom.Count < seat.Emblems.Count - 1) seat.EmblemFrom.Add("");
                        seat.EmblemFrom.Add(name);
                        Write($"{seat.Name} {(seat.IsYou ? "get" : "gets")} an emblem: \"{e.What}\"");
                        break;
                    case EffectKind.ExchangeHandLibrary:
                    {
                        var oldHand = seat.Hand.ToList();
                        var oldLibrary = seat.Library.ToList();
                        seat.Hand.Clear(); seat.Hand.AddRange(oldLibrary);
                        seat.Library.Clear(); seat.Library.AddRange(oldHand);
                        Write($"{seat.Name} exchanged {(seat.IsYou ? "your" : "their")} hand ({oldHand.Count}) and library ({oldLibrary.Count}).");
                        break;
                    }
                    case EffectKind.TransformReturn:
                    {
                        if (seat.Find(c.Id) is not { } tr || seat.ZoneOf(tr) != Zone.Battlefield || !tr.HasBack) { Write($"For you to do: {e.Text.Replace("~", name)}."); break; }
                        double tx = tr.X, ty = tr.Y;
                        Move(tr, Zone.Exile);
                        Move(tr, Zone.Battlefield, Place.Top, tx, ty, backUp: true);
                        if (seat.Find(c.Id) is { } nw) Write($"{name} was exiled and returned transformed: {nw.ShownName}.");
                        break;
                    }
                    case EffectKind.Damage when e.What == "revealed mv":
                    {
                        // "~ deals damage equal to that card's mana value to that permanent or player" (Erratic Explosion).
                        int mv = FindAny(_revealedFound) is { } rv ? (int)Math.Round(rv.Card.ManaValue) : 0;
                        if (mv <= 0) { Write($"{name}: the revealed card's mana value is 0 (or nothing was revealed): no damage."); break; }
                        lastDealt = mv;
                        if (target == 0) Write($"{name} deals {mv} damage: yours to mark."); else DamageTo(seat, target, mv, name);
                        break;
                    }
                    case EffectKind.Damage when e.What == "revealed":
                        // "~ deals damage to you equal to the number of cards revealed this way" (Madcap Experiment).
                        if (_lastRevealed > 0) DamagePlayer(seat, _lastRevealed);
                        break;
                    case EffectKind.Damage when e.What == "controller":
                        // "Destroy target land. ~ deals 2 damage to that land's controller" (Melt Terrain).
                        if (picked != null) { DamagePlayer(Seats[picked.Seat], n); Write($"{name} deals {n} damage to {Seats[picked.Seat].Name}."); }
                        else Write($"For you to do: {e.Text.Replace("~", name)}.");
                        break;
                    case EffectKind.Damage when e.What == "opponents:creatures+walkers":
                        foreach (var os in Others(seat).ToList())
                            foreach (var o in os.Battlefield.Where(o => o.MergedInto == 0 && (o.IsCreatureNow || o.FaceType(o.BackUp ? 1 : 0).Contains("Planeswalker", StringComparison.OrdinalIgnoreCase))).ToList())
                                MarkDamage(o, n);
                        break;
                    case EffectKind.Damage when e.What == "own power":
                        // "Each creature deals damage to itself equal to its power" (Wave of Reckoning).
                        foreach (var s2 in Seats)
                            foreach (var o in s2.Battlefield.Where(o => o.IsCreatureNow && o.MergedInto == 0).ToList()) MarkDamage(o, Math.Max(0, o.PowerNow ?? 0));
                        break;
                    case EffectKind.Damage when e.What == "opponents:creatures":
                        // "~ deals 1 damage to each creature you don't control" (Barrage of Boulders).
                        foreach (var os in Others(seat).ToList())
                            foreach (var o in os.Battlefield.Where(o => o.IsCreatureNow && o.MergedInto == 0).ToList()) MarkDamage(o, n);
                        break;
                    case EffectKind.Damage when e.What == "each player":
                        DamagePlayer(seat, n);
                        HurtOthers(seat, n, $"{name} deals {n} damage to each other player");
                        break;
                    case EffectKind.Damage when e.What == "opponents+creatures":
                        // "~ deals X damage to each opponent and each creature they control" (Soul Immolation).
                        foreach (var os in Others(seat).ToList())
                            foreach (var o in os.Battlefield.Where(o => o.IsCreatureNow && o.MergedInto == 0).ToList()) MarkDamage(o, n);
                        HurtOthers(seat, n, $"Each opponent takes {n} damage");
                        break;
                    case EffectKind.Damage when e.On == EffectOn.Everything:
                        foreach (var s in Seats)
                            foreach (var o in s.Battlefield.Where(o => o.IsCreatureNow && o.MergedInto == 0).ToList()) MarkDamage(o, n);
                        DamagePlayer(seat, n);
                        HurtOthers(seat, n, $"Each other player takes {n} damage");
                        break;
                    case EffectKind.Damage when e.What.StartsWith("divided:") || e.What.StartsWith("each:"):
                        if (spread == null || spread.Count == 0) { Write($"For you to do: {e.Text.Replace("~", name)}."); break; }
                        foreach (var (dt, da) in spread) DamageTo(seat, dt, e.What.StartsWith("each:") ? n : da, name);
                        break;
                    case EffectKind.Damage when e.What is "power" or "sacrificed" or "removed" or "chosen power":
                    {
                        // Its own power, the sacrificed creature's, the counters its cost removed ("that much"), the chosen creature's (Blood).
                        int dmg = e.What switch
                        {
                            "power" => _selfPower, "removed" => _removed,
                            "chosen power" => _chosenCard is { } ch && FindAny(ch.Id) is { } chLive ? chLive.PowerNow ?? 0 : 0,
                            _ => _sacPower,
                        };
                        string by = e.What == "chosen power" && _chosenCard != null ? _chosenCard.ShownName : name;
                        int whom = e.On == EffectOn.You ? -1 : e.On == EffectOn.Opponents ? -2 : target;
                        if (whom == 0) Write($"{by} deals {dmg} damage: yours to mark."); else DamageTo(seat, whom, dmg, by);
                        break;
                    }
                    case EffectKind.Damage when e.What == "own":
                        if (on != null && Seats[on.Seat].ZoneOf(on) == Zone.Battlefield) MarkDamage(on, on.PowerNow ?? 0);
                        break;
                    case EffectKind.Damage when e.What == "back":
                        if (picked != null && Seats[picked.Seat].ZoneOf(picked) == Zone.Battlefield && seat.Find(c.Id) is { } hitBack && seat.ZoneOf(hitBack) == Zone.Battlefield)
                            MarkDamage(hitBack, picked.PowerNow ?? 0);
                        break;
                    case EffectKind.Fight:
                    {
                        // "~ fights target creature" (Faunsbane Troll): the card itself and the one picked.
                        var fA = e.What == "self" ? seat.Find(c.Id) : picked;
                        var fB = e.What == "self" ? picked : target2 > 0 ? FindAny(target2) : null;
                        if (fA == null || fB == null || Seats[fA.Seat].ZoneOf(fA) != Zone.Battlefield || Seats[fB.Seat].ZoneOf(fB) != Zone.Battlefield)
                        {
                            Write($"For you to do: {e.Text.Replace("~", name)} (one of them isn't on the battlefield).");
                            break;
                        }
                        int pA = fA.PowerNow ?? 0, pB = fB.PowerNow ?? 0;
                        Write(e.What is "fight" or "self" ? $"{fA.ShownName} ({pA}) and {fB.ShownName} ({pB}) fight."
                                                : $"{fA.ShownName} deals {pA} damage to {fB.ShownName}.");
                        MarkDamage(fB, pA);
                        if (e.What is "fight" or "self") MarkDamage(fA, pB);
                        break;
                    }
                    case EffectKind.DrawThatMany:
                        left.Add(new AbilityFollowUp(EffectKind.DrawThatMany, n, e.Text));
                        break;
                    case EffectKind.DiscardRandom:
                    {
                        int drop = Math.Min(Math.Max(1, n), seat.Hand.Count);
                        for (int i = 0; i < drop; i++)
                        {
                            var gone = seat.Hand[RandomNumberGenerator.GetInt32(seat.Hand.Count)];
                            Move(gone, Zone.Graveyard);
                        }
                        if (drop == 0) Write("No card in hand to discard.");
                        break;
                    }
                    case EffectKind.Discover: DiscoverCore(seat, n); break;
                    case EffectKind.Amass:
                    {
                        var army = seat.Battlefield.FirstOrDefault(o => o.MergedInto == 0 && o.FaceType(o.BackUp ? 1 : 0).Contains("Army", StringComparison.OrdinalIgnoreCase));
                        if (army == null && tokenFor?.Invoke(new TokenSpec("0", "0", "black", $"{e.What} Army creature", false, "")) is { } armyToken)
                            army = CreateToken(seat, armyToken.Card, armyToken.X, armyToken.Y, armyToken.Layout);
                        if (army != null) AddCounters(army, "+1/+1", n);
                        else Write($"For you to do: {e.Text} (make a 0/0 black {e.What} Army token: Tokens ▾ → Any Token…, then put {n} +1/+1 counters on it).");
                        break;
                    }
                    case EffectKind.Incubate:
                    {
                        if (tokenFor?.Invoke(new TokenSpec("", "", "", "Incubator artifact", false, "")) is { } incToken)
                        {
                            var incubator = CreateToken(seat, incToken.Card, incToken.X, incToken.Y, incToken.Layout);
                            AddCounters(incubator, "+1/+1", n);
                        }
                        else Write($"For you to do: {e.Text} (an Incubator artifact token with {n} +1/+1 counters: Tokens ▾ → Any Token…).");
                        break;
                    }
                    case EffectKind.Earthbend:
                        if (on != null && Seats[on.Seat].ZoneOf(on) == Zone.Battlefield)
                        {
                            AddCounters(on, "+1/+1", n);
                            if (!on.TempKeywords.Contains("Haste")) on.TempKeywords.Add("Haste");
                            Write($"{on.ShownName} is now a 0/0 creature with haste that's still a land, with {n} +1/+1 counters.");
                        }
                        break;
                    case EffectKind.OpponentSacrifices:
                    {
                        var sacParts = e.What.Split('|');
                        string sacFilter = sacParts[0];
                        bool sacGreatest = sacParts.Contains("greatest");
                        var sacSeats = sacParts.Contains("all") ? Seats.ToList()
                                     : e.On == EffectOn.Player && (target <= -100 || _playerTargets.Count > 0) ? PlayersFor(seat, target)
                                     : e.On == EffectOn.Player && target == -1 ? new List<Seat> { seat }
                                     : Others(seat).ToList();
                        if (sacSeats.Count == 0) { Write($"{e.Text.Replace("~", name)}: no opponent at the table."); break; }
                        foreach (var sacSeat in sacSeats)
                        {
                            var sacCan = sacSeat.Battlefield.Where(o => o.MergedInto == 0 && Abilities.Fits(o, sacFilter)).ToList();
                            // A power the table couldn't count (a * it doesn't read): always one of the choices, the player decides.
                            var sacUnknown = sacCan.Where(o => o.PowerNow == null).ToList();
                            if (sacGreatest && sacCan.Count > sacUnknown.Count)
                            {
                                int most = sacCan.Where(o => o.PowerNow != null).Max(o => o.PowerNow!.Value);
                                sacCan = sacCan.Where(o => o.PowerNow == most || o.PowerNow == null).ToList();
                            }
                            int sacNeed = Math.Max(1, n);
                            if (sacCan.Count == 0) Write($"{sacSeat.Name} {sacSeat.Has} no {sacFilter} to sacrifice.");
                            else if (sacCan.Count <= sacNeed && (sacUnknown.Count == 0 || !sacGreatest))
                                foreach (var o in sacCan) { _lastEdict.Add((o.PowerNow ?? 0, o.ToughnessNow ?? 0, (int)o.Card.ManaValue)); Move(o, Zone.Graveyard); }
                            else left.Add(new AbilityFollowUp(EffectKind.OpponentSacrifices, sacNeed, e.Text.Replace("~", name), Seat: sacSeat.Index, Choices: sacCan.Select(o => o.Id).ToList()));
                        }
                        break;
                    }
                    case EffectKind.ExileGraveyard:
                    {
                        var whose = target <= -100 || _playerTargets.Count > 0 ? PlayersFor(seat, target) : target == -1 ? new List<Seat> { seat } : Others(seat).ToList();
                        if (whose.Count == 0) { Write($"{e.Text.Replace("~", name)}: no opponent at the table."); break; }
                        foreach (var ws in whose)
                            foreach (var gc in ws.Graveyard.ToList()) Move(gc, Zone.Exile);
                        break;
                    }
                    case EffectKind.Damage when e.On == EffectOn.Self && e.What == "revealedmv":
                        // "Sarkhan deals damage to himself equal to that card's mana value": the card just revealed.
                        if (seat.Find(c.Id) is { } mad && seat.ZoneOf(mad) == Zone.Battlefield)
                        {
                            if (_revealedMv > 0) MarkDamage(mad, _revealedMv);
                            else Write($"{name}: the revealed card's mana value is 0: no damage.");
                        }
                        break;
                    case EffectKind.Damage when e.What.StartsWith("eachpower:"):
                    {
                        // "Each Dragon creature you control deals damage equal to its power to target player or planeswalker" (Sarkhan the Mad).
                        string kind = e.What[10..];
                        var dealers = seat.Battlefield.Where(o => o.MergedInto == 0 && o.IsCreatureNow && Abilities.Fits(o, kind)).ToList();
                        if (dealers.Count == 0) { Write($"{name}: you control no {kind} creatures: no damage."); break; }
                        foreach (var d in dealers)
                        {
                            int pw = Math.Max(0, d.PowerNow ?? 0);
                            if (pw == 0) continue;
                            if (target > 0 && FindAny(target) is { } tw && Seats[tw.Seat].ZoneOf(tw) != Zone.Battlefield) break;   // the planeswalker's gone
                            DamageTo(seat, target == 0 ? -2 : target, pw, d.ShownName);
                            if (target is -1 or -2 or <= -100) Write($"{d.ShownName} deals {pw} damage.");
                        }
                        break;
                    }
                    case EffectKind.Damage when e.On == EffectOn.Self:
                        // "… and 3 damage to itself" (Psionic Entity).
                        if (seat.Find(c.Id) is { } hurtSelf && seat.ZoneOf(hurtSelf) == Zone.Battlefield) MarkDamage(hurtSelf, n);
                        break;
                    case EffectKind.Damage:
                        lastDealt = n;
                        if (target <= -100) DamageTo(seat, target, n, name);
                        else if (target == -1 || e.On == EffectOn.You) DamagePlayer(seat, n);
                        else if (on != null && Seats[on.Seat].ZoneOf(on) == Zone.Battlefield) MarkDamage(on, n);
                        else if (target == -2 || e.On == EffectOn.Opponents) HurtOthers(seat, n, $"{name} deals {n} damage to an opponent");
                        else Write($"{name} deals {n} damage to the target: yours to mark.");
                        break;
                    case EffectKind.Tap when e.What == "toggle":
                        foreach (var o in each.ToList()) SetTapped(Seats[o.Seat], new[] { o }, !o.Tapped);
                        break;
                    case EffectKind.Tap: foreach (var g in each.GroupBy(o => o.Seat).ToList()) SetTapped(Seats[g.Key], g, true); break;
                    case EffectKind.Bolster:
                    {
                        var least = seat.Battlefield.Where(o => o.IsCreatureNow && o.MergedInto == 0 && o.ToughnessNow != null)
                                                    .OrderBy(o => o.ToughnessNow).FirstOrDefault();
                        if (least != null) AddCounters(least, "+1/+1", n);
                        else Write("Bolster: no creature to put the counters on.");
                        break;
                    }
                    case EffectKind.Manifest:
                        if (seat.Library.FirstOrDefault() is { } top)
                        {
                            var at = spotFor?.Invoke(top) ?? (0.3, 0.1);
                            Move(top, Zone.Battlefield, Place.Top, at.X, at.Y, faceDown: true);
                            Write("Manifested: a face-down 2/2 creature (turn it face up for its mana cost if it's a creature card).");
                        }
                        break;
                    case EffectKind.SetBase:
                        foreach (var o in each.ToList())
                        {
                            if (e.What == "noabilities")
                            {
                                if (!o.TempKeywords.Contains(GameCard.LostAll)) o.TempKeywords.Add(GameCard.LostAll);
                                Write($"{o.ShownName} loses all its abilities until end of turn (they're greyed out).");
                            }
                            int bp = (o.PowerNow ?? 0) - o.PowerMod, bt = (o.ToughnessNow ?? 0) - o.ToughnessMod;      // with its counters
                            int counters = o.Counters.GetValueOrDefault("+1/+1") - o.Counters.GetValueOrDefault("-1/-1");
                            int sp = e.P < 0 ? x : e.P, st = e.T < 0 ? x : e.T;                 // "base power and toughness X/X"
                            Pump(o, sp + counters - bp - o.PowerMod, st + counters - bt - o.ToughnessMod);
                        }
                        break;
                    case EffectKind.ShuffleIn when e.On is EffectOn.Target or EffectOn.Enchanted:
                        // "Its owner shuffles it into their library".
                        if (on != null && Seats[on.Seat].ZoneOf(on) == Zone.Battlefield) { var owner = Seats[on.Seat]; Move(on, Zone.Library); Shuffle(owner); _lastShuffledOwner = owner.Index; }
                        break;
                    case EffectKind.ShuffleIn:
                        if (seat.Find(c.Id) is { } self2 && seat.ZoneOf(self2) != Zone.Library) { Move(self2, Zone.Library); Shuffle(seat); }
                        break;
                    case EffectKind.ExileGraveyards:
                        // "Any number of target players' graveyards": -3 is both (all of them).
                        foreach (var s in Seats.Where(s => e.What != "others" || s != seat)
                                               .Where(s => e.On != EffectOn.Player || target != -4 && target == -3 || target != -4 && (_playerTargets.Count > 0 || target <= -100 ? PlayersFor(seat, target).Contains(s) : target == -1 || Seats.Count == 1 ? s == seat : s != seat)))
                            foreach (var dead in s.Graveyard.Where(o => e.What != "creature" || Abilities.Fits(o, "creature")).ToList()) Move(dead, Zone.Exile);
                        break;
                    case EffectKind.Untap: foreach (var g in each.GroupBy(o => o.Seat).ToList()) SetTapped(Seats[g.Key], g, false); break;
                    case EffectKind.ToHand: foreach (var o in each.ToList()) Move(o, Zone.Hand); break;
                    case EffectKind.Sacrifice:
                    case EffectKind.Destroy: foreach (var o in each.ToList()) Move(o, Zone.Graveyard); break;
                    case EffectKind.Exile: foreach (var o in each.ToList()) Move(o, Zone.Exile); break;
                    case EffectKind.Transform: if (on != null) TurnOver(on); break;
                    case EffectKind.Attach: if (on != null && seat.Find(c.Id) is { } eq) Attach(eq, on); break;
                    case EffectKind.Shuffle: Shuffle(seat); break;
                    case EffectKind.DestroyAll:
                    case EffectKind.ExileAll:
                    case EffectKind.BounceAll:
                    {
                        var allParts = e.What.Split('|');
                        string filter = allParts[0];
                        bool yours = allParts.Contains("yours");
                        // "with power 2 or less": a creature whose power the table can't count is left for you.
                        bool Sized(GameCard o)
                        {
                            foreach (var part in allParts.Skip(1))
                            {
                                var mvLim = Regex.Match(part, @"^mv<=(\d+)$");
                                if (mvLim.Success) { if (o.Card.ManaValue > int.Parse(mvLim.Groups[1].Value)) return false; continue; }
                                var lim = Regex.Match(part, @"^(power|toughness)(<=|>=)(\d+)$");
                                if (!lim.Success) continue;
                                int? v = lim.Groups[1].Value == "power" ? o.PowerNow : o.ToughnessNow;
                                int k = int.Parse(lim.Groups[3].Value);
                                if (v == null || (lim.Groups[2].Value == "<=" ? v > k : v < k)) return false;
                            }
                            return true;
                        }
                        bool theirs = allParts.Contains("theirs");
                        var hit = Seats.Where(s => (!yours || s == seat) && (!theirs || s != seat))
                                       .SelectMany(s => s.Battlefield.Where(o => o.MergedInto == 0 && Abilities.Fits(o, filter) && Sized(o))).ToList();
                        var to = e.Kind == EffectKind.DestroyAll ? Zone.Graveyard : e.Kind == EffectKind.ExileAll ? Zone.Exile
                               : allParts.Contains("bottom") ? Zone.Library : Zone.Hand;
                        foreach (var o in hit) if (Seats[o.Seat].Find(o.Id) is { } live && Seats[o.Seat].ZoneOf(live) == Zone.Battlefield) Move(live, to, to == Zone.Library ? Place.Bottom : Place.Top);
                        lastDestroyed = hit.Count;
                        Write($"{e.Text.Replace("~", name)}: {hit.Count} {(hit.Count == 1 ? "permanent" : "permanents")}.");
                        break;
                    }
                    case EffectKind.Regenerate:
                        foreach (var o in each)
                        {
                            if (!o.TempKeywords.Contains("Regenerate")) o.TempKeywords.Add("Regenerate");
                            Write($"{o.ShownName} has a regeneration shield this turn (the next time it would be destroyed: tap it, remove it from combat, clear its damage).");
                        }
                        break;
                    case EffectKind.ExileTop when e.On == EffectOn.Player:
                    {
                        // "Exile the top X cards of target opponent's library": the player across the table (you, at a table of one).
                        var whose = PlayerFor(seat, target);
                        MoveTop(whose, n, Zone.Exile);
                        break;
                    }
                    case EffectKind.ExileTop when e.What == "each":
                        foreach (var es in Seats.ToList()) MoveTop(es, Math.Max(1, n), Zone.Exile);
                        break;
                    case EffectKind.ExileTop:
                        _lastExiled = seat.Library.Take(Math.Max(0, n)).Select(o => o.Id).ToList();
                        MoveTop(seat, n, Zone.Exile);
                        break;
                    case EffectKind.Explore:
                        if ((e.On == EffectOn.Target ? on : seat.Find(c.Id)) is { } explorer && Seats[explorer.Seat].ZoneOf(explorer) == Zone.Battlefield)
                        {
                            if (seat.Library.FirstOrDefault() is not { } eTop) { Write($"{explorer.ShownName} explores: the library is empty, so a +1/+1 counter."); AddCounters(explorer, "+1/+1", 1); break; }
                            _shownFromLibrary?.Add(eTop.Id);                                 // revealed to the table
                            if (eTop.FaceType(0).Contains("Land", StringComparison.OrdinalIgnoreCase))
                            {
                                Write($"{explorer.ShownName} explores: revealed {eTop.ShownName}, a land, into the hand.");
                                Move(eTop, Zone.Hand);
                            }
                            else
                            {
                                AddCounters(explorer, "+1/+1", 1);
                                Write($"{explorer.ShownName} explores: revealed {eTop.ShownName}, a +1/+1 counter.");
                                left.Add(new AbilityFollowUp(EffectKind.Explore, eTop.Id, $"Put {eTop.ShownName} into your graveyard?", Seat: seat.Index));   // asked: graveyard or stays on top
                            }
                        }
                        break;
                    case EffectKind.FaceDown when e.What == "up":
                        // "Turn target face-down creature face up".
                        if (on is { FaceDown: true }) { on.FaceDown = false; Write($"{on.ShownName} is turned face up."); }
                        break;
                    case EffectKind.FaceDown:
                        if (seat.Find(c.Id) is { } fd && seat.ZoneOf(fd) == Zone.Battlefield && !fd.FaceDown)
                        {
                            fd.FaceDown = true;
                            Write($"{name} is face down: a 2/2 with no name or abilities.");
                        }
                        break;
                    case EffectKind.CommanderToHand:
                        if (seat.Command.FirstOrDefault() is { } cmd) Move(cmd, Zone.Hand);
                        else Write("No commander in the command zone.");
                        break;
                    case EffectKind.Coin when e.What == "many":
                    {
                        // "Flip five coins": each, and how many came up heads.
                        var flips = Enumerable.Range(0, Math.Clamp(n, 1, 100)).Select(_ => RandomNumberGenerator.GetInt32(2) == 0).ToList();
                        lastHeads = flips.Count(f => f);
                        Write($"{seat.Name} flipped {flips.Count} coins: {string.Join(", ", flips.Select(f => f ? "heads" : "tails"))} ({flips.Count(f => f)} heads).");
                        left.Add(new AbilityFollowUp(EffectKind.Coin, flips.Count, e.Text.Replace("~", name), Seat: seat.Index, What: "show:" + string.Join(",", flips.Select(f => f ? "H" : "T"))));
                        break;
                    }
                    case EffectKind.Coin:
                        won = RandomNumberGenerator.GetInt32(2) == 0;
                        Write($"{seat.Name} flipped a coin: {(won.Value ? "won the flip" : "lost the flip")}.");
                        left.Add(new AbilityFollowUp(EffectKind.Coin, 1, e.Text.Replace("~", name), Seat: seat.Index, What: "show:" + (won.Value ? "W" : "L")));
                        break;
                    case EffectKind.Die when e.What.Length > 0:
                    {
                        // "Roll X six-sided dice": every result, and their total.
                        int sides = Math.Max(2, n), dice = e.What == "x" ? x : int.TryParse(e.What, out int k) ? k : 1;
                        if (dice <= 0) { Write($"{e.Text.Replace("~", name)}: no dice to roll (X is {Math.Max(0, dice)})."); break; }
                        var rolls = Enumerable.Range(0, Math.Min(dice, 100)).Select(_ => RandomNumberGenerator.GetInt32(sides) + 1).ToList();
                        lastRolls = rolls;
                        Write($"{seat.Name} rolled {rolls.Count} {sides}-sided {(rolls.Count == 1 ? "die" : "dice")}: {string.Join(", ", rolls)} (total {rolls.Sum()}).");
                        left.Add(new AbilityFollowUp(EffectKind.Die, sides, e.Text.Replace("~", name), Seat: seat.Index, What: "show:" + string.Join(",", rolls)));
                        break;
                    }
                    case EffectKind.Villainous:
                    {
                        // "… faces a villainous choice — A, or B": the one whose creature was shuffled in (or the opponent) picks.
                        int who = _lastShuffledOwner >= 0 && _lastShuffledOwner < Seats.Count && _lastShuffledOwner != seat.Index ? _lastShuffledOwner
                                : Others(seat).FirstOrDefault()?.Index ?? seat.Index;
                        Write($"{Seats[who].Name} faces a villainous choice: {e.What.Replace("||", ", or ")}.");
                        left.Add(new AbilityFollowUp(e.Kind, 1, e.Text, Seat: who, What: e.What));
                        break;
                    }
                    case EffectKind.Die:
                    {
                        int roll = RandomNumberGenerator.GetInt32(Math.Max(2, n)) + 1;
                        lastRolls = new List<int> { roll };
                        Write($"{seat.Name} rolled a {Math.Max(2, n)}-sided die: {roll}.");
                        left.Add(new AbilityFollowUp(EffectKind.Die, Math.Max(2, n), e.Text.Replace("~", name), Seat: seat.Index, What: "show:" + roll));
                        break;
                    }
                    case EffectKind.SkipTurns:
                    {
                        // "Target opponent skips their next X turns, where X is the number of coins that came up heads" (Ral Zarek).
                        bool coins = e.What == "heads" || e.N < 0 && ability.Effects.Any(f => f.Kind == EffectKind.Coin && f.What == "many");
                        int turns = coins ? lastHeads : e.N < 0 ? x : Math.Max(1, e.N);
                        var skippers = e.On == EffectOn.You ? new List<Seat> { seat } : e.On == EffectOn.Opponents ? Others(seat).ToList() : PlayersFor(seat, target);
                        if (Seats.Count == 1 && e.On != EffectOn.You) { Write($"{e.Text.Replace("~", name)}: no opponent at the table."); break; }
                        foreach (var sk in skippers)
                        {
                            if (turns <= 0) { Write($"{sk.Name} skips no turns (0)."); continue; }
                            sk.SkipTurns += turns;
                            Write($"{sk.Name} skips {(sk.IsYou ? "your" : "their")} next {(turns == 1 ? "turn" : turns + " turns")} ({sk.SkipTurns} to skip in all): no untap, upkeep or draw.");
                        }
                        break;
                    }
                    case EffectKind.BecomeColor:
                        foreach (var o in each.ToList())
                        {
                            o.ColorNow = e.What;
                            Write($"{o.ShownName} is {e.What} until end of turn.");
                        }
                        break;
                    case EffectKind.RevealUntil:
                        RevealUntilCore(seat, e.What, spotFor);
                        // Shown to the table: every card turned over, in order, the one it stopped on marked.
                        if (_revealedIds.Count > 0)
                            left.Add(new AbilityFollowUp(EffectKind.RevealUntil, _revealedFound, e.Text, Seat: seat.Index, Choices: _revealedIds.ToList(),
                                                         What: e.What.Contains("exile") ? "until:exiled" : "until:revealed"));
                        break;
                    case EffectKind.ExileWithCounters:
                        if (seat.Find(c.Id) is { } selfOut && seat.ZoneOf(selfOut) != Zone.Exile)
                        {
                            Move(selfOut, Zone.Exile);
                            if (seat.Find(c.Id) is { } inExile && seat.ZoneOf(inExile) == Zone.Exile)
                            {
                                AddCounters(inExile, e.What, n);
                                Write($"{inExile.ShownName} is exiled with {n} {e.What} counter{(n == 1 ? "" : "s")} on it.");
                            }
                        }
                        break;
                    case EffectKind.AtNextUpkeep:
                    {
                        // "At the beginning of your next upkeep, pay {3}{U}{U}. If you don't, you lose the game" (Pact of Negation):
                        // asked in the upkeep window (pay, or lose the game).
                        var payM = Regex.Match(e.Text, @"^At the beginning of your next upkeep, pay ((?:\{[^}]+\})+)$", RegexOptions.IgnoreCase);
                        var after = ability.Effects.SkipWhile(f => !ReferenceEquals(f, e0)).Skip(1).FirstOrDefault();
                        if (payM.Success && after != null && Regex.IsMatch(after.Text, @"^If you don't, you lose the game$", RegexOptions.IgnoreCase))
                        {
                            seat.AtNextUpkeep.Add($"PAY|{payM.Groups[1].Value}|lose|{name}");
                            Write($"At {seat.WhoseInLine} next upkeep: pay {payM.Groups[1].Value}, or lose the game ({name}).");
                            break;
                        }
                        seat.AtNextUpkeep.Add(e.Text.Replace("~", name) + $" ({name})");
                        Write($"At the next upkeep: {e.Text.Replace("~", name)} (the log will remind you).");
                        break;
                    }
                    case EffectKind.Note when Regex.IsMatch(e.Text, @"^If you don't, you lose the game$", RegexOptions.IgnoreCase) &&
                                              seat.AtNextUpkeep.LastOrDefault()?.StartsWith("PAY|") == true:
                        break;                                                   // goes with the upkeep payment above
                    case EffectKind.UntapAll:
                    {
                        string filter = e.What.Split('|')[0];
                        var them = seat.Battlefield.Where(o => o.Tapped && o.MergedInto == 0 && Abilities.Fits(o, filter)).ToList();
                        SetTapped(seat, them, false);
                        break;
                    }
                    case EffectKind.ToLibraryTop when e.What == "beneath":
                        // "Put target nonland permanent into its owner's library just beneath the top X cards" (Unexpectedly Absent); "Put ~ … third from the top".
                        if (e.On == EffectOn.Self) on = seat.Find(c.Id);
                        if (on != null && Seats[on.Seat].ZoneOf(on) is Zone.Battlefield or Zone.Stack or Zone.Graveyard)
                        {
                            var ownerLib = Seats[on.Seat];
                            Move(on, Zone.Library, Place.Top);
                            if (ownerLib.Find(on.Id) is { } inLib && ownerLib.Library.Remove(inLib))
                            {
                                int at = Math.Clamp(n, 0, ownerLib.Library.Count);
                                ownerLib.Library.Insert(at, inLib);
                                Write($"{inLib.ShownName} is {(at == 0 ? "on top of" : $"beneath the top {at} cards of")} its owner's library.");
                            }
                        }
                        break;
                    case EffectKind.ToLibraryTop when e.What == "choice":
                        // "Target creature's owner puts it on their choice of the top or bottom of their library": asked next.
                        if (on != null && Seats[on.Seat].ZoneOf(on) == Zone.Battlefield) left.Add(new AbilityFollowUp(e.Kind, on.Id, e.Text, What: e.What));
                        break;
                    case EffectKind.ToLibraryTop:
                        if (on != null)
                        {
                            Move(on, Zone.Library, e.What == "bottom" ? Place.Bottom : Place.Top);
                            var lib = Seats[on.Seat].Library;
                            if (e.What == "second" && lib.Count > 1 && lib[0].Id == on.Id) { lib.RemoveAt(0); lib.Insert(1, on); Write($"{on.ShownName} is second from the top."); }
                        }
                        break;
                    case EffectKind.ReturnAllFromGraveyard:
                    {
                        var rParts = e.What.Split('|');
                        if (rParts.Contains("top"))
                        {
                            // "Return the top creature card of your graveyard to the battlefield".
                            if (seat.Graveyard.FirstOrDefault(o => Abilities.Fits(o, rParts[0])) is { } topDead)
                            {
                                var tAt = spotFor?.Invoke(topDead) ?? (0.3, 0.1);
                                Move(topDead, Zone.Battlefield, Place.Top, tAt.X, tAt.Y);
                            }
                            else Write($"No {rParts[0]} card in the graveyard.");
                            break;
                        }
                        if (rParts.Contains("random"))
                        {
                            // "Return two cards at random from your graveyard to your hand".
                            var pool = seat.Graveyard.Where(o => Abilities.Fits(o, rParts[0])).ToList();
                            for (int ri = 0; ri < Math.Max(1, n) && pool.Count > 0; ri++)
                            {
                                var pick = pool[RandomNumberGenerator.GetInt32(pool.Count)];
                                pool.Remove(pick);
                                Move(pick, Zone.Hand);
                            }
                            break;
                        }
                        if (rParts.Contains("hand"))
                        {
                            // "Return all instant and sorcery cards from your graveyard to your hand" (Metallurgic Summonings).
                            foreach (var gc in seat.Graveyard.Where(o => Abilities.Fits(o, rParts[0])).ToList()) Move(gc, Zone.Hand);
                            break;
                        }
                        foreach (var gc in seat.Graveyard.Where(o => Abilities.Fits(o, rParts[0])).ToList())
                        {
                            var rAt = spotFor?.Invoke(gc) ?? (0.3, 0.1);
                            Move(gc, Zone.Battlefield, Place.Top, rAt.X, rAt.Y, tapped: rParts.Contains("tapped"));
                        }
                        break;
                    }
                    case EffectKind.CopyToken:
                        if (on != null)
                        {
                            var copyAt = spotFor?.Invoke(on) ?? (Math.Min(1, on.X + 0.04), on.Y);
                            var copy = CreateToken(seat, on.Card, copyAt.X, copyAt.Y, on.Layout, Math.Max(1, n), on.Loyalty);   // "create five of those tokens" (kicked)
                            if (e.What == "notlegendary")
                            {
                                // "…, except it isn't legendary" (Quantum Misalignment): a Not legendary pill; the legend rule leaves it be.
                                foreach (var made in seat.Battlefield.Where(o => o.IsToken && o.Card == on.Card && o.Id >= copy.Id)) made.NotLegendary = true;
                                Write($"The copy of {on.ShownName} isn't legendary.");
                            }
                            if (e.What.StartsWith("haste"))
                            {
                                // "…except it has haste and "At the beginning of the end step, sacrifice it"" (Chandra, Flameshaper).
                                if (!copy.TempKeywords.Contains("Haste")) copy.TempKeywords.Add("Haste");
                                if (e.What.Contains('|'))
                                {
                                    _endStepActions.Add((copy.Id, "sacrifice", name));                    // done at the end step (it's not a choice)
                                    Write($"The copy of {on.ShownName} has haste; at the beginning of the next end step it's sacrificed.");
                                }
                                else Write($"The copy of {on.ShownName} has haste.");
                            }
                        }
                        break;
                    case EffectKind.ReturnToBattlefield:
                    {
                        var returning = e.On == EffectOn.Self ? seat.Find(c.Id) : picked != null ? FindAny(picked.Id) : null;
                        if (returning == null || Seats[returning.Seat].ZoneOf(returning) is not (Zone.Exile or Zone.Graveyard)) break;
                        var backAt = spotFor?.Invoke(returning) ?? (0.3, 0.1);
                        Move(returning, Zone.Battlefield, Place.Top, backAt.X, backAt.Y, backUp: e.What == "transformed" ? !returning.BackUp && returning.HasBack : false);
                        break;
                    }
                    case EffectKind.AtNextEndStep:
                    {
                        // "Destroy that creature at the beginning of the next end step" (Blood Frenzy): done then, on the creature picked.
                        var endVerb = Regex.Match(e.Text, @"^(?:At the beginning of the next end step, )?(sacrifice|exile|destroy) (that creature|target creature|~)\b", RegexOptions.IgnoreCase);
                        GameCard? endOn = !endVerb.Success ? null : endVerb.Groups[2].Value == "~" ? seat.Find(c.Id) : picked;
                        if (endOn != null && Seats[endOn.Seat].ZoneOf(endOn) == Zone.Battlefield)
                        {
                            string verb = endVerb.Groups[1].Value.ToLowerInvariant();
                            _endStepActions.Add((endOn.Id, verb, name));
                            Write($"At the beginning of the next end step: {verb} {endOn.ShownName}.");
                            break;
                        }
                        seat.AtNextEndStep.Add(e.Text.Replace("~", name) + $" ({name})");
                        Write($"At the next end step: {e.Text.Replace("~", name)} (the log will remind you).");
                        break;
                    }
                    case EffectKind.Energy:
                        seat.Energy += n;
                        Write($"{seat.Name} {seat.Has} {seat.Energy} energy.");
                        break;
                    case EffectKind.DiscardHand:
                        foreach (var h in seat.Hand.ToList()) Move(h, Zone.Graveyard);
                        break;
                    case EffectKind.Monstrosity:
                        if (on == null) break;
                        if (on.Counters.ContainsKey("Monstrous")) { Write($"{on.ShownName} is already monstrous: nothing happens."); break; }
                        AddCounters(on, "+1/+1", n);
                        AddCounters(on, "Monstrous", 1);
                        break;
                    case EffectKind.Adapt:
                        if (on == null) break;
                        if (on.Counters.GetValueOrDefault("+1/+1") > 0) { Write($"{on.ShownName} already has +1/+1 counters: adapt does nothing."); break; }
                        AddCounters(on, "+1/+1", n);
                        break;
                    case EffectKind.SetCounter:
                        if (on != null) AddCounters(on, e.What, n - on.Counters.GetValueOrDefault(e.What));
                        break;
                    case EffectKind.ReturnSelf:
                        if (seat.Find(c.Id) is { } back && seat.ZoneOf(back) == Zone.Graveyard)
                        {
                            if (e.What.StartsWith("Hand")) Move(back, Zone.Hand);
                            else
                            {
                                var spot = spotFor?.Invoke(back) ?? (0.3, 0.1);
                                Move(back, Zone.Battlefield, Place.Top, spot.X, spot.Y);
                                var rsParts = e.What.Split('|');
                                if (rsParts[0].EndsWith("tapped")) back.Tapped = true;
                                if (rsParts.Length > 1) AddCounters(back, rsParts[1], 1);           // "with a finality counter on it"
                            }
                        }
                        break;
                    case EffectKind.Note when Regex.IsMatch(e.Text, @"^Choose one(?: of them)?$", RegexOptions.IgnoreCase) && _lastExiled.Count > 1 &&
                                              ability.Effects.SkipWhile(f => !ReferenceEquals(f, e0)).Skip(1).FirstOrDefault() is { } nextE &&
                                              Regex.IsMatch(nextE.Text, @"^(?:Until end of turn, )?you may play (?:that card|it)(?: this turn)?$", RegexOptions.IgnoreCase):
                    {
                        // "Exile the top three cards of your library. Choose one. You may play that card this turn." (Chandra, Flameshaper)
                        var still = _lastExiled.Where(id => FindAny(id) is { } ex && Seats[ex.Seat].ZoneOf(ex) == Zone.Exile).ToList();
                        if (still.Count > 0) left.Add(new AbilityFollowUp(EffectKind.ExileTop, 1, $"{name}: choose one of the exiled cards: you may play it this turn", Seat: seat.Index, Choices: still, What: "playable"));
                        _lastExiled = new();                                   // the next line ("You may play that card") goes with the pick
                        break;
                    }
                    case EffectKind.Note when Regex.IsMatch(e.Text, @"^(?:Until end of turn, )?you may play (?:that card|it|those cards|them)(?: this turn)?$", RegexOptions.IgnoreCase):
                        // "Exile the top card of your library. You may play that card this turn." (impulse draw): all of them.
                        foreach (var id in _lastExiled) if (FindAny(id) is { } pl && Seats[pl.Seat].ZoneOf(pl) == Zone.Exile) MakePlayable(pl);
                        if (_lastExiled.Count == 0 && !Regex.IsMatch(ability.Text, @"Choose one", RegexOptions.IgnoreCase)) Write($"Note: {e.Text.Replace("~", name)}.");
                        break;
                    case EffectKind.Note: Write($"Note: {e.Text.Replace("~", name)}."); break;
                    case EffectKind.Opponents: Write($"For the other players: {e.Text.Replace("~", name)}."); break;
                    case EffectKind.FromGraveyard:
                    {
                        var pick = GravePick(seat, e, x);
                        if (pick == null) { left.Add(new AbilityFollowUp(e.Kind, n, e.Text)); break; }      // as before: the graveyard opens
                        if (ability.SacrificeSelf || ability.DiscardSelf || ability.Kind == AbilityKind.Spell) pick.Ids.Remove(c.Id);   // it was targeted before it got there
                        // What follows waits for the pick ("Draw a card" after Footbottom Feast); "That creature gains haste" and
                        // "At the beginning of the next end step, sacrifice it" (Apprentice Necromancer) go with the card picked.
                        var rest = ability.Effects.SkipWhile(f => !ReferenceEquals(f, e0)).Skip(1).ToList();
                        static bool IsHaste(Effect r) => Regex.IsMatch(r.Text, @"^(That creature|That card|It|They|Those creatures) gains? haste", RegexOptions.IgnoreCase);
                        bool haste = rest.Any(IsHaste);
                        string atEnd = rest.Where(r => r.Kind == EffectKind.AtNextEndStep)
                                           .Select(r => Regex.Match(r.Text, @"\b(sacrifice|exile) (it|them|that creature|those creatures)\b", RegexOptions.IgnoreCase))
                                           .Where(mm => mm.Success).Select(mm => mm.Groups[1].Value.ToLowerInvariant()).FirstOrDefault() ?? "";
                        rest = rest.Where(r => !IsHaste(r) && !(atEnd.Length > 0 && r.Kind == EffectKind.AtNextEndStep)).ToList();
                        int key = ++_pickKey;
                        _pickRest[key] = (c.Id, seat.Index, name, rest, x);
                        left.Add(new AbilityFollowUp(EffectKind.FromGraveyard, pick.Max, e.Text.Replace("~", name), Seat: seat.Index, Choices: pick.Ids,
                                                     What: $"{pick.Dest}|{pick.Min}|{pick.Max}|{(haste ? "haste" : "")}|{atEnd}|{key}|{pick.What}"));
                        waitForPick = true;
                        break;
                    }
                    case EffectKind.Proliferate:
                    {
                        // "Proliferate (X times)": the player picks, each time, any number of permanents and players with counters
                        // (theirs first, then the other side's): one more of each kind already there.
                        int times = e.N < 0 ? n : Math.Max(1, n);
                        if (times <= 0) { Write($"{name}: proliferate 0 times."); break; }
                        left.Add(new AbilityFollowUp(EffectKind.Proliferate, times, e.Text.Replace("~", name), Seat: seat.Index));
                        break;
                    }
                    case EffectKind.LookHand:
                    {
                        var handSeat = target <= -100 ? PlayerFor(seat, target) : target == -1 ? seat : Others(seat).FirstOrDefault();
                        if (handSeat == null) { Write($"{e.Text.Replace("~", name)}: no opponent at the table."); break; }
                        Write($"{seat.Name} looks at {(handSeat == seat ? seat.WhoseInLine : handSeat.Whose)} hand.");
                        left.Add(new AbilityFollowUp(e.Kind, 0, e.Text, Seat: handSeat.Index));
                        break;
                    }
                    case EffectKind.LookTop when e.On == EffectOn.Player:
                    {
                        // "Look at the top N cards of target player's library": whose library goes with it.
                        var lookSeat = target <= -100 ? PlayerFor(seat, target) : target == -1 ? seat : Others(seat).FirstOrDefault();
                        if (lookSeat == null) { Write($"{e.Text.Replace("~", name)}: no opponent at the table."); break; }
                        left.Add(new AbilityFollowUp(e.Kind, n, e.Text, Seat: lookSeat.Index));
                        break;
                    }
                    case EffectKind.Mana:
                    {
                        // "Add {U}{U}": straight into the pool (shown by your life); anything else is yours to add.
                        var fixedMana = Regex.Match(e.Text, @"^Add ((?:\{[WUBRGC]\})+)\.?$", RegexOptions.IgnoreCase);
                        // "Add {B} or {G} for each permanent destroyed this way" (Culling Ritual): how many counted; which colors are asked.
                        var orEach = Regex.Match(e.Text, @"^Add \{([WUBRGC])\} or \{([WUBRGC])\} for each ", RegexOptions.IgnoreCase);
                        if (orEach.Success && e.Per.Length > 0)
                        {
                            if (n <= 0) { Write($"{name}: no mana (nothing counted)."); break; }
                            left.Add(new AbilityFollowUp(e.Kind, n, e.Text, Seat: seat.Index, What: "or:" + orEach.Groups[1].Value.ToUpperInvariant() + orEach.Groups[2].Value.ToUpperInvariant()));
                            break;
                        }
                        // "Add ten mana of any one color" (The Aetherspark's −10): the color is asked.
                        var oneColor = Regex.Match(e.Text, @"^Add (\w+) mana of any one color$", RegexOptions.IgnoreCase);
                        if (oneColor.Success && Abilities.Number(oneColor.Groups[1].Value) is int many && many > 0)
                        {
                            left.Add(new AbilityFollowUp(e.Kind, many, e.Text, Seat: seat.Index, What: "onecolor"));
                            break;
                        }
                        if (!fixedMana.Success) { left.Add(new AbilityFollowUp(e.Kind, n, e.Text)); break; }
                        foreach (Match sym in Regex.Matches(fixedMana.Groups[1].Value, @"\{([WUBRGC])\}", RegexOptions.IgnoreCase))
                        {
                            string one = sym.Groups[1].Value.ToUpperInvariant();
                            seat.Mana[one] = seat.Mana.GetValueOrDefault(one) + 1;
                        }
                        Write($"{name}: {fixedMana.Groups[1].Value} added. Pool: {seat.ManaText}.");
                        break;
                    }
                    case EffectKind.Scry:
                    case EffectKind.Surveil:
                    case EffectKind.LookTop:
                    case EffectKind.Search:
                    case EffectKind.Discard:
                        left.Add(new AbilityFollowUp(e.Kind, n, e.Text));
                        break;
                    default:
                        Write($"For you to do: {e.Text.Replace("~", name)}.");
                        break;
                }
            }
        }

        /// <summary>
        /// Discover N: cards come off the top of the library until a nonland card with
        /// mana value N or less; it goes to the hand (cast it without paying its mana
        /// cost, or keep it), the rest to the bottom in a random order.
        /// </summary>
        private void DiscoverCore(Seat seat, int n)
        {
            var passed = new List<GameCard>();
            GameCard? found = null;
            while (seat.Library.Count > 0)
            {
                var top = seat.Library[0];
                seat.Library.RemoveAt(0);
                if (!top.FaceType(0).Contains("Land", StringComparison.OrdinalIgnoreCase) && top.Card.ManaValue <= n) { found = top; break; }
                passed.Add(top);
            }
            ShuffleList(passed);
            seat.Library.AddRange(passed);
            if (found != null)
            {
                seat.Hand.Add(found);
                Write($"{seat.Name} discovered {found.ShownName} (mana value {found.Card.ManaValue}): it's in the hand, to cast without paying its mana cost or keep. " +
                      $"{passed.Count} card{(passed.Count == 1 ? "" : "s")} went to the bottom in a random order.");
            }
            else Write($"Discover {n}: no nonland card with mana value {n} or less; {passed.Count} card{(passed.Count == 1 ? "" : "s")} went back to the bottom.");
        }

        /// <summary>
        /// "Reveal (exile) cards from the top of your library until you reveal a creature card", and where they go
        /// (<see cref="EffectKind.RevealUntil"/>): the card that fits to the hand or the battlefield, the rest to the
        /// bottom in a random order; with nowhere said, revealed cards stay on top and exiled ones in exile.
        /// </summary>
        /// <summary>Test log on: each ability's reading goes into the log too (<see cref="WriteHowRead"/>).</summary>
        public bool TestLog { get; set; }

        /// <summary>The test log's lines for one ability: what was picked, then each effect as read ("  · read: Damage on AnyTarget N=3 …").</summary>
        private void WriteHowRead(Ability ability, int target, int target2, int x, IReadOnlyList<int>? paid, IReadOnlyList<(int Target, int Amount)>? spread)
        {
            string Who(int id) => id == -1 ? "you" : id == -2 ? "an opponent" : id > 0 ? FindAny(id)?.ShownName ?? $"#{id}" :
                                  id <= -100 && -id - 100 < Seats.Count ? Seats[-id - 100].Name : "none";       // a player picked by seat ("target opponent")
            Write($"  · picked: target {Who(target)}" + (target2 > 0 ? $", second target {Who(target2)}" : "") + (x > 0 ? $", X={x}" : "") +
                  (paid is { Count: > 0 } ? $", paid with {string.Join(", ", paid.Select(Who))}" : "") +
                  (spread is { Count: > 0 } ? $", split {string.Join(", ", spread.Select(sp => $"{Who(sp.Target)}:{sp.Amount}"))}" : "") +
                  (_kicked ? ", kicked" : "") + (ability.Timing.Length > 0 ? $" | timing: {ability.Timing}" : ""));
            foreach (var e in ability.Effects)
                Write($"  · read: {e.Kind} on {e.On}" + (e.N != 0 ? $" N={e.N}" : "") + (e.P != 0 || e.T != 0 ? $" {e.P:+0;-0;0}/{e.T:+0;-0;0}" : "") +
                      (e.What.Length > 0 ? $" [{e.What}]" : "") + (e.Cond.Length > 0 ? $" if {e.Cond}" : "") + (e.Per.Length > 0 ? $" per {e.Per}" : "") +
                      (e.Second ? " (second target)" : "") + (e.Other ? " (others)" : "") + $" — \"{e.Text}\"");
            foreach (var o in ability.OtherCosts) Write($"  · cost not read: {o}");
        }

        /// <summary>Set just before <see cref="Activate"/>: was the spell kicked? ("If ~ was kicked, …"; read once, then cleared.)</summary>
        public bool Kicked { get; set; }
        private bool _kicked;

        /// <summary>How many cards the last "reveal until" showed ("~ deals damage to you equal to the number of cards revealed this way").</summary>
        private int _lastRevealed;

        // ── Picking cards from a graveyard ───────────────────────────────
        // "Return target creature card from your graveyard to the battlefield" (Apprentice Necromancer), "Put any number of target
        // creature cards from your graveyard on top of your library" (Footbottom Feast), "You may return a permanent card from among
        // them to your hand" (Seed of Hope): the table lists the cards that can be picked; the player ticks them.
        public sealed record GravePickSpec(string Dest, int Min, int Max, List<int> Ids, string What);

        private int _pickKey;
        private readonly Dictionary<int, (int SourceId, int SeatIndex, string Name, List<Effect> More, int X)> _pickRest = new();

        private static readonly HashSet<string> PickTypeWords = new(StringComparer.OrdinalIgnoreCase)
        {
            "creature", "artifact", "enchantment", "land", "planeswalker", "instant", "sorcery", "permanent", "battle",
            "nonland", "noncreature", "nonartifact", "legendary", "historic", "basic",
        };

        private static bool IsPermanentCard(GameCard o) =>
            new[] { "Creature", "Artifact", "Enchantment", "Land", "Planeswalker", "Battle" }.Any(t => o.FaceType(0).Contains(t, StringComparison.OrdinalIgnoreCase));

        /// <summary>The cards a "… from your graveyard" line can pick, how many, and where they go; null when the table can't tell.</summary>
        private GravePickSpec? GravePick(Seat seat, Effect e, int x)
        {
            string t = e.Text;
            const RegexOptions R = RegexOptions.IgnoreCase;
            bool Rx(string pattern) => Regex.IsMatch(t, pattern, R);
            string dest = Rx(@"\bon top of (?:your|its owner's|their owners'?) librar") ? "top"
                        : Rx(@"\bon the bottom of") ? "bottom"
                        : Rx(@"\b(?:to|onto) the battlefield tapped\b") ? "battlefield tapped"
                        : Rx(@"\b(?:to|onto) the battlefield\b") ? "battlefield"
                        : Rx(@"^(?:You may )?Exile\b") ? "exile"
                        : Rx(@"\b(?:to|into) (?:your|its owner's|their owners'?) hands?\b") ? "hand" : "";
            if (dest.Length == 0) return null;
            bool among = Rx(@"\bfrom among (?:them|the milled cards|the cards milled this way)\b");
            bool anyGrave = Rx(@"\bfrom (?:a|any|a single) graveyard\b|\bgraveyards\b|\btarget player's graveyard\b|\ban opponent's graveyard\b");
            var pool = among ? _lastMilled.Select(FindAny).Where(o => o != null && Seats[o.Seat].ZoneOf(o) == Zone.Graveyard).Select(o => o!).ToList()
                     : anyGrave ? Seats.SelectMany(s2 => s2.Graveyard).ToList()
                     : seat.Graveyard.ToList();
            // The kind of card: the type words just before "card(s)".
            string filter = "";
            var before = Regex.Match(t, @"^(.*?)\bcards?\b", R);
            if (before.Success)
            {
                var kept = new List<string>();
                foreach (var w in before.Groups[1].Value.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Reverse())
                {
                    string lw = w.TrimEnd(',').ToLowerInvariant();
                    if (PickTypeWords.Contains(lw) || lw is "or" or "and") kept.Insert(0, lw); else break;
                }
                filter = Regex.Replace(string.Join(" ", kept), @"^(?:or|and)\s+|\s+(?:or|and)$", "").Trim();
            }
            int min = 1, max = 1;
            Match m;
            if (Rx(@"\bany number of\b")) { min = 0; max = 99; }
            else if ((m = Regex.Match(t, @"\bup to (\w+)\b", R)).Success)
            { min = 0; max = m.Groups[1].Value.Equals("X", StringComparison.OrdinalIgnoreCase) ? Math.Max(0, x) : Abilities.Number(m.Groups[1].Value) ?? 1; }
            else if (Rx(@"\bX target\b|\bX [\w ]*cards\b")) min = max = Math.Max(0, x);
            else if ((m = Regex.Match(t, @"\b(two|three|four|five) (?:target )?", R)).Success && Abilities.Number(m.Groups[1].Value) is int k) min = max = k;
            if (Rx(@"\byou may\b")) min = 0;
            bool permanent = filter.Contains("permanent", StringComparison.OrdinalIgnoreCase);
            string fits = Regex.Replace(filter, @"\bpermanent\b", "", R).Trim();
            // "… card with mana value 3 or less" (Ral Zarek's −2), "with power 2 or less": only those.
            var lim = Regex.Match(t, @"\bcards? with (?:a )?(mana value|power|toughness) (\w+) or (less|greater)\b", R);
            int? limit = lim.Success ? (lim.Groups[2].Value.Equals("X", StringComparison.OrdinalIgnoreCase) ? x : Abilities.Number(lim.Groups[2].Value)) : null;
            bool Within(GameCard o)
            {
                if (limit is not int l) return true;
                string what = lim.Groups[1].Value.ToLowerInvariant();
                int v = what == "mana value" ? (int)o.Card.ManaValue : what == "power" ? ParseStat(o.Card.Power) : ParseStat(o.Card.Toughness);
                return lim.Groups[3].Value.Equals("less", StringComparison.OrdinalIgnoreCase) ? v <= l : v >= l;
            }
            static int ParseStat(string? v) => int.TryParse(v, out int n) ? n : 0;
            var ids = pool.Where(o => (fits.Length == 0 || Abilities.Fits(o, fits)) && (!permanent || IsPermanentCard(o)) && Within(o)).Select(o => o.Id).ToList();
            return new GravePickSpec(dest, Math.Min(min, ids.Count), max, ids, filter);
        }

        /// <summary>
        /// The player picked (in the order clicked): the cards go where the line says, haste and the end-step sacrifice go
        /// with them, and what the card says after that comes back as an ability to do now (null: nothing more).
        /// </summary>
        public Ability? AfterPick(AbilityFollowUp f, IReadOnlyList<int> picked, Func<GameCard, (double X, double Y)>? spotFor)
        {
            var parts = f.What.Split('|');
            string dest = parts[0];
            bool haste = parts.Length > 3 && parts[3] == "haste";
            string atEnd = parts.Length > 4 ? parts[4] : "";
            int key = parts.Length > 5 && int.TryParse(parts[5], out int k) ? k : 0;
            _pickRest.Remove(key, out var rest);
            string source = rest.Name ?? "";
            var cards = picked.Select(FindAny).Where(o => o != null).Select(o => o!).ToList();
            _lastPicked = cards.ToList();
            if (cards.Count == 0 && f.Choices is { Count: > 0 }) Write($"{source}: no card picked.");
            // On top: the first one picked ends up on top.
            var order = dest == "top" ? Enumerable.Reverse(cards).ToList() : cards;
            foreach (var o in order)
            {
                switch (dest)
                {
                    case "top": Move(o, Zone.Library, Place.Top); break;
                    case "bottom": Move(o, Zone.Library, Place.Bottom); break;
                    case "exile": Move(o, Zone.Exile); break;
                    case "hand": Move(o, Zone.Hand); break;
                    default:
                        var at = spotFor?.Invoke(o) ?? (0.3, 0.1);
                        Move(o, Zone.Battlefield, Place.Top, at.X, at.Y, tapped: dest.EndsWith("tapped"));
                        if (FindAny(o.Id) is { } now && Seats[now.Seat].ZoneOf(now) == Zone.Battlefield)
                        {
                            if (haste && !now.TempKeywords.Contains("Haste")) { now.TempKeywords.Add("Haste"); Write($"{now.ShownName} gains haste."); }
                            if (atEnd.Length > 0)
                            {
                                _endStepActions.Add((now.Id, atEnd, source));                     // asked at the end step, with Do it
                                Write($"At the beginning of the next end step: {atEnd} {now.ShownName}.");
                            }
                        }
                        break;
                }
            }
            var src = FindAny(rest.SourceId);
            if (rest.More is not { Count: > 0 } more)
            {
                // Nothing after the pick: a spell that waited for it leaves the stack now (last).
                if (src != null && Seats[src.Seat].ZoneOf(src) == Zone.Stack && src.IsInstantOrSorceryNow) SpellLeavesStack(Seats[src.Seat], src);
                return null;
            }
            return src != null ? RestAbility(src, more) : null;
        }

        /// <summary>The card a pick came from (to carry on with its effects).</summary>
        public GameCard? PickSource(AbilityFollowUp f)
        {
            var parts = f.What.Split('|');
            return parts.Length > 5 && int.TryParse(parts[5], out int k) && _pickRest.TryGetValue(k, out var r) ? FindAny(r.SourceId) : null;
        }

        /// <summary>Cards a card's effects took off a library (milled, exiled, revealed): shown to the table when it's done.</summary>
        private List<int>? _shownFromLibrary;

        /// <summary>Whose library the last "shuffles it into their library" went into (Chaos Warp's reveal is theirs).</summary>
        private int _lastShuffledOwner = -1;

        /// <summary>The cards the last mill put in the graveyard ("… from among them": Seed of Hope).</summary>
        private readonly List<int> _lastMilled = new();

        /// <summary>The cards the last "exile the top N" put in exile ("… from among cards exiled this way": Gix).</summary>
        private readonly List<int> _lastExiledTop = new();

        /// <summary>
        /// Every card the effects took off a library, or turned over on top of it, shown to the table at the end (one window):
        /// "Any card with reveal, mill or exile shows the cards to all players". "Reveal until" has its own window already.
        /// </summary>
        private void ShowFromLibrary(List<AbilityFollowUp> left)
        {
            if (_shownFromLibrary is not { Count: > 0 } ids) return;
            var already = left.Where(f => f.Kind == EffectKind.RevealUntil && f.Choices != null).SelectMany(f => f.Choices!).ToHashSet();
            var cards = ids.Distinct().Where(id => !already.Contains(id)).Select(FindAny).Where(o => o != null).Select(o => o!).ToList();
            if (cards.Count == 0) return;
            var zones = cards.Select(o => Seats[o.Seat].ZoneOf(o)).Distinct().ToList();
            string verb = zones.Count == 1 && zones[0] == Zone.Graveyard ? "milled" : zones.Count == 1 && zones[0] == Zone.Exile ? "exiled" : "revealed";
            left.Insert(0, new AbilityFollowUp(EffectKind.RevealUntil, 0, "", Seat: cards[0].Seat, Choices: cards.Select(o => o.Id).ToList(), What: verb));   // shown first
        }

        /// <summary>The cards the last "reveal until" turned over, in order, and the one it stopped on (0: none).</summary>
        private readonly List<int> _revealedIds = new();
        private int _revealedFound;

        private void RevealUntilCore(Seat seat, string what, Func<GameCard, (double X, double Y)>? spotFor)
        {
            var parts = what.Split('|');
            string filter = parts[0];
            bool exile = parts.Contains("exile"), toHand = parts.Contains("hand"), toField = parts.Contains("battlefield");
            bool restDown = parts.Contains("bottom"), allDown = parts.Contains("allbottom");
            string verb = exile ? "exiled" : "revealed";
            int i = 0;
            while (i < seat.Library.Count && !Abilities.Fits(seat.Library[i], filter)) i++;
            _lastRevealed = Math.Min(i + 1, seat.Library.Count);
            GameCard? found = i < seat.Library.Count ? seat.Library[i] : null;
            var passed = seat.Library.Take(i).ToList();
            _revealedIds.Clear();
            _revealedIds.AddRange(passed.Select(p => p.Id));
            if (found != null) _revealedIds.Add(found.Id);
            _revealedFound = found?.Id ?? 0;
            string seen = passed.Count == 0 ? "" : $" (before it: {string.Join(", ", passed.Select(p => p.ShownName))})";
            if (found == null)
            {
                Write($"{seat.Name} {verb} the whole library ({passed.Count} card{(passed.Count == 1 ? "" : "s")}): no {filter} card.");
                // "… and the rest on the bottom" (Venture Forth): with nothing found, they all go to the bottom.
                if (restDown || allDown) { seat.Library.RemoveRange(0, passed.Count); ShuffleList(passed); seat.Library.AddRange(passed); }
                else if (exile) foreach (var p in passed) Move(p, Zone.Exile);
                return;
            }
            Write($"{seat.Name} {verb} {found.ShownName}{seen}.");
            if (toHand || toField)
            {
                if (toField)
                {
                    var at = spotFor?.Invoke(found) ?? (0.3, 0.1);
                    Move(found, Zone.Battlefield, Place.Top, at.X, at.Y);
                }
                else Move(found, Zone.Hand);
                if (restDown)
                {
                    foreach (var p in passed) seat.Library.Remove(p);
                    ShuffleList(passed);
                    seat.Library.AddRange(passed);
                    if (passed.Count > 0) Write($"{passed.Count} card{(passed.Count == 1 ? "" : "s")} went to the bottom in a random order.");
                }
                else if (exile) foreach (var p in passed) Move(p, Zone.Exile);
                else if (passed.Count > 0) Write($"The other {passed.Count} revealed: yours to put where the card says.");
                return;
            }
            if (allDown)
            {
                var all = seat.Library.Take(i + 1).ToList();
                seat.Library.RemoveRange(0, all.Count);
                ShuffleList(all);
                seat.Library.AddRange(all);
                Write($"The {all.Count} revealed card{(all.Count == 1 ? "" : "s")} went to the bottom in a random order.");
                return;
            }
            if (exile) foreach (var p in seat.Library.Take(i + 1).ToList()) Move(p, Zone.Exile);
            else Write($"They're still on top of the library: {found.ShownName} is the card.");
        }

        // ── Counterspells ────────────────────────────────────────────────
        /// <summary>Counter a spell on the stack (one move): to its owner's graveyard, or <paramref name="where"/> "exile", "top" (of its library), "hand".</summary>
        public void CounterSpell(GameCard spell, string where = "")
        {
            var s = Seats[spell.Seat];
            var c = s.Find(spell.Id);
            if (c == null || s.ZoneOf(c) != Zone.Stack) return;
            Remember($"Counter {c.ShownName}");
            _batch++;
            try
            {
                Write($"{c.ShownName} is countered" + (where switch
                {
                    "exile" => ": exiled instead of going to the graveyard.",
                    "top" => ": on top of its owner's library instead.",
                    "hand" => ": back to its owner's hand instead.",
                    _ => ".",
                }));
                switch (where)
                {
                    case "exile": Move(c, Zone.Exile); break;
                    case "top": Move(c, Zone.Library, Place.Top); break;
                    case "hand": Move(c, Zone.Hand); break;
                    default: Move(c, Zone.Graveyard); break;
                }
            }
            finally
            {
                _batch--;
            }
            Done();
        }

        /// <summary>"Unless its controller pays {3}": they pay it from their pool (one move). False (nothing taken) when the pool hasn't got it.</summary>
        public bool PayToKeep(Seat payer, GameCard spell, string cost)
        {
            if (ManaPayment.Short(payer.Mana, cost) > 0) return false;
            Remember($"Pay {cost} for {spell.ShownName}");
            PayCore(payer, cost);
            Write($"{payer.Name} paid {cost} so {spell.ShownName} isn't countered. Pool: {payer.ManaText}.");
            Done();
            return true;
        }

        // ── "Activate only if …" ─────────────────────────────────────────
        /// <summary>Your main phase, on your turn, with nothing on the stack: when sorceries, loyalty abilities and equip can be used.</summary>
        public bool SorceryTime(Seat seat) =>
            ActiveSeat == seat.Index && Phase is Phase.Main1 or Phase.Main2 && Seats.All(s2 => s2.Stack.Count == 0);

        /// <summary>
        /// Why an ability on the battlefield can't be used right now, or null: it lost all its abilities; {T} in its cost
        /// while it's tapped or summoning sick; {Q} while untapped; one loyalty ability per turn, at sorcery speed, and
        /// only with the loyalty to pay; "Activate only as a sorcery" / equip outside your main phase; its own counter
        /// limit reached; or it would do nothing (Command Beacon with no commander in the command zone).
        /// The table greys it out with this as its tip.
        /// </summary>
        public string? CantUseNow(Seat seat, GameCard c, Ability a)
        {
            if (seat.ZoneOf(c) != Zone.Battlefield) return null;
            if (c.LostAbilities) return $"{c.ShownName} lost all its abilities this turn.";
            if (a.Tap && c.Tapped) return "It's tapped.";
            if (a.Untap && !c.Tapped) return "It's untapped: {Q} needs it tapped.";
            if ((a.Tap || a.Untap) && Keywords.IsSick(c, Turn, Keywords.For(c, seat, Seats, ActiveSeat)))
                return "Summoning sick: {T} abilities wait until your next turn (it came under your control this turn).";
            if (a.Kind == AbilityKind.Loyalty)
            {
                if (c.LoyaltyUsedTurn == Turn) return $"{c.ShownName} already used a loyalty ability this turn (one per turn).";
                if (!SorceryTime(seat)) return "Loyalty abilities: only in your main phase with the stack empty (sorcery speed).";
                int have = c.Counters.GetValueOrDefault("Loyalty");
                if (!a.LoyaltyX && a.Loyalty < 0 && have + a.Loyalty < 0) return $"{c.ShownName} has only {have} loyalty: it can't pay {a.Loyalty}.";
            }
            if ((a.Kind == AbilityKind.Equip || Regex.IsMatch(a.Timing, @"only as a sorcery", RegexOptions.IgnoreCase)) && !SorceryTime(seat))
                return "Only as a sorcery: in your main phase with the stack empty.";
            if (CardRules.AbilityCounterCap(a.Text) is { } cap && c.Counters.GetValueOrDefault(cap.Kind) >= cap.Max)
                return $"No more {cap.Kind} counters can be put on {c.ShownName} with this ability: it has {c.Counters.GetValueOrDefault(cap.Kind)} of {cap.Max}.";
            if (a.Effects.Count > 0 && a.Effects.All(e => e.Kind == EffectKind.CommanderToHand) && !seat.Command.Any(o => o.IsCommander))
                return seat.IsCommanderGame ? "Your commander isn't in the command zone: it would do nothing." : "This deck has no commander: it would do nothing.";
            // "Return target creature card with mana value 3 or less from your graveyard …" (Ral Zarek's −2): no card it can
            // target, so it can't be activated.
            if (a.Effects.Count == 1 && a.Effects[0] is { Kind: EffectKind.FromGraveyard } fg &&
                Regex.IsMatch(fg.Text, @"\btarget\b", RegexOptions.IgnoreCase) && !Regex.IsMatch(fg.Text, @"\bup to\b|\bany number\b", RegexOptions.IgnoreCase) &&
                GravePick(seat, fg, 0) is { Ids.Count: 0 } none)
                return $"No {(none.What.Length > 0 ? none.What + " " : "")}card it can target: it would do nothing.";
            // "Each Dragon creature you control deals damage equal to its power …" (Sarkhan the Mad's −4): no Dragon, nothing happens.
            if (a.Effects.Count == 1 && a.Effects[0].What.StartsWith("eachpower:") &&
                !seat.Battlefield.Any(o => o.MergedInto == 0 && o.IsCreatureNow && Abilities.Fits(o, a.Effects[0].What[10..])))
                return $"You control no {a.Effects[0].What[10..]} creature: it would do nothing.";
            return null;
        }

        /// <summary>
        /// An ability's "Activate only if …" / "only as a sorcery" that isn't met now, said plainly
        /// ("you have 3 cards in your graveyard, not 7 or more"), or null: met, none, or one the
        /// table can't check. Only a warning: activating it is still the player's call.
        /// </summary>
        public string? NotMet(Seat seat, GameCard card, Ability ability)
        {
            // Loyalty abilities: one per planeswalker per turn, on your own turn, as a sorcery (main phase, stack empty).
            if (ability.Kind == AbilityKind.Loyalty)
            {
                var lw = new List<string>();
                if (Seats[card.Seat].Find(card.Id) is { } pw && pw.LoyaltyUsedTurn == Turn) lw.Add($"once each turn ({card.ShownName} has already used one this turn)");
                if (ActiveSeat != seat.Index || Phase is not (Phase.Main1 or Phase.Main2) || Seats.Any(s => s.Stack.Count > 0))
                    lw.Add("on your own turn, as a sorcery (your main phase, with the stack empty)");
                int now = card.Counters.GetValueOrDefault("Loyalty");
                if (ability.Loyalty < 0 && !ability.LoyaltyX && now + ability.Loyalty < 0) lw.Add($"if it has the loyalty to pay ({now} now, it costs {-ability.Loyalty})");
                if (lw.Count > 0) return "Loyalty abilities: activate only " + string.Join("; ", lw) + ".";
            }
            string timing = ability.Timing ?? "";
            if (timing.Length == 0) return null;
            var why = new List<string>();
            // "Activate only during your upkeep" (Clockwork Avian).
            if (CardRules.UpkeepOnly(timing) && (ActiveSeat != seat.Index || Phase != Phase.Upkeep)) why.Add("during your upkeep");
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(timing,
                         @"\bonly (if [^.]+?|as a sorcery)(?= and only|\.|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                string cond = m.Groups[1].Value.Trim();
                if (cond.Equals("as a sorcery", StringComparison.OrdinalIgnoreCase))
                {
                    if (ActiveSeat != seat.Index || Phase is not (Phase.Main1 or Phase.Main2) || Seats.Any(s => s.Stack.Count > 0))
                        why.Add("only as a sorcery (your main phase, with the stack empty)");
                    continue;
                }
                if (CheckIf(seat, card, cond[3..].Trim()) is { } no) why.Add(no);
            }
            return why.Count == 0 ? null : "Activate only " + string.Join("; ", why) + ".";
        }

        /// <summary>
        /// A suspended card's abilities that work from exile ("Sacrifice an artifact, creature, or land: Remove a time counter from ~.
        /// Activate only if ~ is suspended", Greater Gargadon).
        /// </summary>
        public static List<Ability> ExileAbilities(GameCard c) =>
            IsSuspended(c) ? Abilities.Read(c.ShownText ?? "", c.ShownName).Where(a => CardRules.WhileSuspended(a.Timing + " " + a.Text)).ToList() : new();

        /// <summary>One "if …" condition: null when it holds (or can't be told), else why not.</summary>
        private string? CheckIf(Seat seat, GameCard card, string cond)
        {
            var I = System.Text.RegularExpressions.RegexOptions.IgnoreCase;
            System.Text.RegularExpressions.Match m;
            string self = card.ShownName;
            string c = System.Text.RegularExpressions.Regex.Replace(cond, @"\b" + System.Text.RegularExpressions.Regex.Escape(self) + @"\b", "~", I);
            int? N(string w) => Abilities.Number(w);
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^~ is suspended$", I))
                return Seats[card.Seat].Find(card.Id) is { } sus && Seats[card.Seat].ZoneOf(sus) == Zone.Exile && IsSuspended(sus) ? null : "while it's suspended (in exile with time counters)";
            string Singular(string w) => System.Text.RegularExpressions.Regex.Replace(w.Trim(), @"(?<=[a-z])s\b", "", I)
                                             .Replace("everie", "every");
            int Count(Seat s, string what) => s.Battlefield.Count(o => o.MergedInto == 0 && Abilities.Fits(o, Singular(what)));
            string? AtLeast(int have, int need, string what) => have >= need ? null : $"if {cond} (now {have})";

            if ((m = System.Text.RegularExpressions.Regex.Match(c, @"^there are (\w+) or more cards in your graveyard$", I)).Success && N(m.Groups[1].Value) is int g)
                return AtLeast(seat.Graveyard.Count, g, "cards");
            if ((m = System.Text.RegularExpressions.Regex.Match(c, @"^there are (\w+) or more (\w+) cards in your graveyard$", I)).Success && N(m.Groups[1].Value) is int gt)
                return AtLeast(seat.Graveyard.Count(o => Abilities.Fits(o, m.Groups[2].Value)), gt, m.Groups[2].Value);
            if ((m = System.Text.RegularExpressions.Regex.Match(c, @"^there are (\w+) or more card types among cards in your graveyard$", I)).Success && N(m.Groups[1].Value) is int ct)
            {
                string[] kinds = { "Artifact", "Battle", "Creature", "Enchantment", "Instant", "Kindred", "Land", "Planeswalker", "Sorcery", "Tribal" };
                int have = kinds.Count(k => seat.Graveyard.Any(o => o.Card.TypeLine.Contains(k, StringComparison.OrdinalIgnoreCase)));
                return AtLeast(have, ct, "card types");
            }
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^you have no cards in hand$", I))
                return seat.Hand.Count == 0 ? null : $"if you have no cards in hand (now {seat.Hand.Count})";
            if ((m = System.Text.RegularExpressions.Regex.Match(c, @"^you have exactly (\w+) cards? in hand$", I)).Success && N(m.Groups[1].Value) is int ex)
                return seat.Hand.Count == ex ? null : $"if {cond} (now {seat.Hand.Count})";
            if ((m = System.Text.RegularExpressions.Regex.Match(c, @"^you have (\w+) or fewer cards in hand$", I)).Success && N(m.Groups[1].Value) is int fewer)
                return seat.Hand.Count <= fewer ? null : $"if {cond} (now {seat.Hand.Count})";
            if ((m = System.Text.RegularExpressions.Regex.Match(c, @"^you control (\w+) or more ([\w -]+?)$", I)).Success && N(m.Groups[1].Value) is int ctrl &&
                !m.Groups[2].Value.Contains(" with ", StringComparison.OrdinalIgnoreCase))
                return AtLeast(Count(seat, m.Groups[2].Value), ctrl, m.Groups[2].Value);
            if ((m = System.Text.RegularExpressions.Regex.Match(c, @"^you control an? ([\w -]+?)$", I)).Success && !m.Groups[1].Value.Contains(" with ", StringComparison.OrdinalIgnoreCase))
                return Count(seat, m.Groups[1].Value) > 0 ? null : $"if {cond} (you don't)";
            if ((m = System.Text.RegularExpressions.Regex.Match(c, @"^you control an? creature with (flying|reach|trample|haste|vigilance|deathtouch|lifelink|first strike|menace|defender)$", I)).Success)
                return seat.Battlefield.Any(o => o.IsCreatureNow && o.MergedInto == 0 && HasKeyword(o, m.Groups[1].Value)) ? null : $"if {cond} (you don't)";
            if ((m = System.Text.RegularExpressions.Regex.Match(c, @"^creatures you control have total power (\w+) or greater$", I)).Success && N(m.Groups[1].Value) is int tp)
                return AtLeast(seat.Battlefield.Where(o => o.IsCreatureNow && o.MergedInto == 0).Sum(o => Math.Max(0, o.PowerNow ?? 0)), tp, "power");
            if ((m = System.Text.RegularExpressions.Regex.Match(c, @"^~'s power is (\w+) or greater$", I)).Success && N(m.Groups[1].Value) is int pw)
                return AtLeast(Math.Max(0, card.PowerNow ?? 0), pw, "power");
            if ((m = System.Text.RegularExpressions.Regex.Match(c, @"^an opponent has (\w+) or more poison counters$", I)).Success && N(m.Groups[1].Value) is int poison)
                return Others(seat).Any() && Others(seat).Max(o => o.Poison) < poison ? $"if {cond} (most now {Others(seat).Max(o => o.Poison)})" : null;
            if ((m = System.Text.RegularExpressions.Regex.Match(c, @"^there are (\w+) or more (\w+) counters on ~$", I)).Success && N(m.Groups[1].Value) is int cn)
                return AtLeast(card.Counters.FirstOrDefault(kv => kv.Key.Equals(m.Groups[2].Value, StringComparison.OrdinalIgnoreCase)).Value, cn, "counters");
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^~ is attacking$", I))
                return card.Attacking ? null : "if it's attacking (it isn't)";
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^~ is in your graveyard$", I))
                return seat.ZoneOf(seat.Find(card.Id) ?? card) == Zone.Graveyard ? null : "if it's in your graveyard";
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^a creature died this turn$", I))
                return Seats.Sum(s => s.CreaturesDied) > 0 ? null : "if a creature died this turn (none has)";
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^you attacked this turn$", I))
                return seat.AttackedThisTurn ? null : "if you attacked this turn (you haven't)";
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^(enchanted|equipped) creature is untapped$", I))
                return seat.Find(card.AttachedTo) is { } host && host.Tapped ? $"if {cond} (it's tapped)" : null;
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^you've cast a noncreature spell this turn$", I))
                return seat.NoncreatureCast > 0 ? null : "if you've cast a noncreature spell this turn (you haven't)";
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^you've cast an instant or sorcery spell this turn$", I))
                return seat.InstantSorceryCast > 0 ? null : "if you've cast an instant or sorcery spell this turn (you haven't)";
            if ((m = System.Text.RegularExpressions.Regex.Match(c, @"^you've cast (\w+) or more spells this turn$", I)).Success && N(m.Groups[1].Value) is int casts)
                return AtLeast(seat.SpellsCast, casts, "spells");
            if ((m = System.Text.RegularExpressions.Regex.Match(c, @"^you control (\w+) or more creatures with different powers$", I)).Success && N(m.Groups[1].Value) is int powers)
                return AtLeast(seat.Battlefield.Where(o => o.IsCreatureNow && o.MergedInto == 0 && o.PowerNow != null).Select(o => o.PowerNow!.Value).Distinct().Count(), powers, "powers");
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^it's your turn$", I))
                return ActiveSeat == seat.Index ? null : "on your turn";
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^it's not your turn$", I))
                return ActiveSeat != seat.Index ? null : "when it's not your turn";
            return null;                                                     // can't tell: no warning
        }

        // ── Combat ───────────────────────────────────────────────────────
        /// <summary>Combat's "whenever … attacks / blocks / dies" reminders, as they come (the table shows them; your call).</summary>
        public event Action<List<Reminder>>? Reminded;

        /// <summary>Log and show combat's reminders (off: neither).</summary>
        public bool ShowReminders { get; set; } = true;

        private void Remind(List<Reminder> list)
        {
            if (!ShowReminders || list.Count == 0) return;
            foreach (var r in list) Write($"Reminder: {r.Card.ShownName}: {r.Text}");
            Reminded?.Invoke(list);
        }

        /// <summary>Printed (or given) "~ can't be blocked" / "~ can't block" on a creature.</summary>
        private static bool Says(GameCard c, string what) =>
            c.TempKeywords.Any(k => k.Equals(what, StringComparison.OrdinalIgnoreCase)) ||
            (c.ShownText ?? "").Replace("\r", "").Split('\n').Any(l =>
                System.Text.RegularExpressions.Regex.IsMatch(l.Trim(), $@"^(?:{System.Text.RegularExpressions.Regex.Escape(c.FaceName(c.BackUp ? 1 : 0))}|This creature|~) {System.Text.RegularExpressions.Regex.Escape(what)}\.?$",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase));

        /// <summary>The players who've lost, and why: 0 life, 10 poison, 21 combat damage from one commander, drawing from an empty library.</summary>
        public List<(Seat Seat, string Why)> Losers()
        {
            var list = new List<(Seat, string)>();
            foreach (var s in Seats)
            {
                if (s.Lost) list.Add((s, "an upkeep cost wasn't paid (Pact)"));
                else if (s.Life <= 0) list.Add((s, $"{s.Life} life"));
                else if (s.Poison >= 10) list.Add((s, $"{s.Poison} poison counters"));
                else if (s.CommanderDamage.FirstOrDefault(kv => kv.Value >= 21) is { Value: >= 21 } cd)
                    list.Add((s, $"{cd.Value} damage from {(FindAny(cd.Key)?.ShownName ?? "a commander")}"));
                else if (s.DrewFromEmpty) list.Add((s, "drew from an empty library"));
            }
            return list;
        }
        /// <summary>Someone is attacking (attackers declared this combat).</summary>
        public bool InCombat => Seats.Any(s => s.Battlefield.Any(c => c.Attacking));

        /// <summary>Combat damage has been dealt this combat.</summary>
        public bool CombatDealt => Seats.Any(s => s.Battlefield.Any(c => c.Attacking && c.DealtCombat));

        private bool HasKeyword(GameCard c, string keyword) =>
            Keywords.For(c, Seats[c.Seat], Seats, ActiveSeat).Any(k => k.StartsWith(keyword, StringComparison.OrdinalIgnoreCase));

        /// <summary>The player being attacked: the first other player (or none, on your own).</summary>
        private Seat? DefenderOf(Seat attacker) => Others(attacker).FirstOrDefault();

        // ── What can attack and block ───────────────────────────────────
        /// <summary>
        /// Why a creature can't attack now, or null: tapped, summoning sick (no haste), defender (unless something lets it
        /// attack this turn: Wall of Wonder), "can't attack", or "can't attack unless there are five or more Islands on the
        /// battlefield" (Harbor Serpent) not met. Greyed out at the table with this as its tip.
        /// </summary>
        public string? CantAttackWhy(GameCard c)
        {
            if (!c.IsCreatureNow || c.MergedInto != 0) return "It isn't a creature.";
            if (c.Tapped) return "It's tapped.";
            var kw = Keywords.For(c, Seats[c.Seat], Seats, ActiveSeat);
            if (Keywords.IsSick(c, Turn, kw)) return "Summoning sick: it came under your control this turn (no haste).";
            bool lifted = c.TempKeywords.Contains("Can attack");
            if (kw.Contains("Defender") && !lifted) return "It has defender: it can't attack.";
            if (kw.Contains("Can't attack") || Says(c, "can't attack")) return "It can't attack.";
            foreach (var line in (c.ShownText ?? "").Replace("\r", "").Split('\n'))
            {
                var m = Regex.Match(Abilities.Tilde(line.Trim(), c.Card.Name), @"^(?:~|This creature) can't attack unless (.+?)\.?$", RegexOptions.IgnoreCase);
                if (!m.Success) continue;
                var cnt = Regex.Match(m.Groups[1].Value, @"^there are (\w+) or more (\w+?)s? on the battlefield$", RegexOptions.IgnoreCase);
                if (cnt.Success && Abilities.Number(cnt.Groups[1].Value) is int need)
                {
                    int have = Seats.SelectMany(s => s.Battlefield).Count(o => o.MergedInto == 0 && Abilities.Fits(o, cnt.Groups[2].Value));
                    if (have < need) return $"It can't attack unless there are {need} or more {cnt.Groups[2].Value}s on the battlefield ({have} now).";
                }
                var ctl = Regex.Match(m.Groups[1].Value, @"^defending player controls an? (\w+)$", RegexOptions.IgnoreCase);
                if (ctl.Success && !Others(Seats[c.Seat]).Any(s => s.Battlefield.Any(o => Abilities.Fits(o, ctl.Groups[1].Value))))
                    return $"It can't attack unless the defending player controls a {ctl.Groups[1].Value}.";
            }
            return null;
        }

        /// <summary>
        /// Why a creature can't block (this attacker, when given), or null: tapped; "can't block"; "can't block creatures with power
        /// 2 or greater" (Ironclaw Orcs); flying (only flying or reach); "can't be blocked" (Rogue's Passage); landwalk.
        /// </summary>
        public string? CantBlockWhy(GameCard b, GameCard? attacker = null)
        {
            if (!b.IsCreatureNow || b.MergedInto != 0) return "It isn't a creature.";
            if (b.Tapped) return "It's tapped: a tapped creature can't block.";
            var kw = Keywords.For(b, Seats[b.Seat], Seats, ActiveSeat);
            if (kw.Contains("Can't block") || Says(b, "can't block")) return "It can't block.";
            if (attacker == null) return null;
            var akw = Keywords.For(attacker, Seats[attacker.Seat], Seats, ActiveSeat);
            if (akw.Contains("Can't be blocked") || Says(attacker, "can't be blocked")) return $"{attacker.ShownName} can't be blocked.";
            if (akw.Contains("Flying") && !kw.Contains("Flying") && !kw.Contains("Reach")) return $"{attacker.ShownName} has flying: only a creature with flying or reach can block it.";
            foreach (var walk in akw.Where(k => k.EndsWith("walk")))
            {
                string land = walk[..^4];                                                   // Islandwalk → Island
                if (Seats[b.Seat].Battlefield.Any(o => o.MergedInto == 0 && Abilities.Fits(o, land))) return $"{attacker.ShownName} has {walk.ToLowerInvariant()}: you control a {land}, so it can't be blocked.";
            }
            foreach (var line in (b.ShownText ?? "").Replace("\r", "").Split('\n'))
            {
                var m = Regex.Match(Abilities.Tilde(line.Trim(), b.Card.Name), @"^(?:~|This creature) can't block creatures with power (\w+) or (greater|less)\.?$", RegexOptions.IgnoreCase);
                if (m.Success && Abilities.Number(m.Groups[1].Value) is int lim && attacker.PowerNow is int ap &&
                    (m.Groups[2].Value.Equals("greater", StringComparison.OrdinalIgnoreCase) ? ap >= lim : ap <= lim))
                    return $"{b.ShownName} can't block creatures with power {lim} or {m.Groups[2].Value.ToLowerInvariant()} ({attacker.ShownName} has {ap}).";
            }
            return null;
        }

        /// <summary>
        /// Blocks that break a rule, checked as blocks are done: menace with one blocker, and blocks <see cref="CantBlockWhy"/>
        /// refuses. Empty: the blocks stand.
        /// </summary>
        public List<string> BlockProblems()
        {
            var list = new List<string>();
            var attackers = Seats.SelectMany(s => s.Battlefield.Where(c => c.Attacking && c.MergedInto == 0)).ToList();
            foreach (var a in attackers)
            {
                var blockers = Seats.SelectMany(s => s.Battlefield.Where(b => b.Blocking == a.Id && b.MergedInto == 0)).ToList();
                if (blockers.Count == 1 && HasKeyword(a, "Menace"))
                    list.Add($"{a.ShownName} has menace: it can't be blocked except by two or more creatures ({blockers[0].ShownName} alone).");
                foreach (var b in blockers)
                    if (CantBlockWhy(b, a) is { } why) list.Add($"{b.ShownName} can't block {a.ShownName}: {why}");
            }
            return list;
        }

        /// <summary>
        /// Declare attackers (one move): each creature attacks the defending player or one of their
        /// planeswalkers (<paramref name="attackers"/>: id and target, 0 = the player). It taps,
        /// unless it has vigilance; a summoning-sick one is noted (your call).
        /// </summary>
        public void DeclareAttackers(Seat seat, IReadOnlyList<(int Id, int Target)> attackers)
        {
            var list = attackers.Select(a => (Card: seat.Find(a.Id), a.Target)).Where(a => a.Card != null && seat.ZoneOf(a.Card) == Zone.Battlefield).ToList();
            if (list.Count == 0) return;
            Remember($"Attack with {list.Count}");
            var defender = DefenderOf(seat);
            foreach (var (card, target) in list)
            {
                var c = card!;
                c.Attacking = true;
                c.AttackTarget = target;
                c.Blocking = 0;
                c.DealtCombat = false;
                bool vigilance = HasKeyword(c, "Vigilance");
                if (!vigilance) c.Tapped = true;
                string whom = target > 0 && FindAny(target) is { } walker ? walker.ShownName : defender?.Name ?? "the defending player";
                Write($"{c.ShownName} attacks {whom}" + (vigilance ? " (vigilance: it stays untapped)." : "."));
                if (c.EnteredTurn == Turn && !c.NoSickness && !HasKeyword(c, "Haste"))
                    Write($"Note: {c.ShownName} came in this turn (summoning sick): it can't attack unless something gives it haste.");
                if (HasKeyword(c, "Defender")) Write($"Note: {c.ShownName} has defender: it can't attack.");
            }
            seat.AttackedThisTurn = true;
            foreach (var m in seat.Battlefield.Where(o => o.IsCreatureNow && !o.Attacking && o.TempKeywords.Contains("Must attack")))
                Write($"Note: {m.ShownName} attacks this turn if able.");
            Remind(Reminders.Attacks(seat, Seats, list.Select(a => a.Card!).ToList()));
            Done();
        }

        /// <summary>A creature blocks an attacker (or, <paramref name="attacker"/> null, stops blocking).</summary>
        public void Block(GameCard blocker, GameCard? attacker)
        {
            var s = Seats[blocker.Seat];
            var b = s.Find(blocker.Id);
            if (b == null || s.ZoneOf(b) != Zone.Battlefield) return;
            if ((attacker?.Id ?? 0) == b.Blocking) return;
            Remember(attacker == null ? $"{b.ShownName} doesn't block" : $"{b.ShownName} blocks {attacker.ShownName}");
            bool firstBlock = attacker != null && !Seats.Any(o => o.Battlefield.Any(x => x.Blocking == attacker.Id));
            b.Blocking = attacker?.Id ?? 0;
            b.BlockOrder = attacker == null ? 0 : Seats.SelectMany(o => o.Battlefield).Where(x => x.Blocking == attacker.Id).Max(x => x.BlockOrder) + 1;
            if (attacker == null) Write($"{b.ShownName} isn't blocking.");
            else
            {
                Write($"{b.ShownName} blocks {attacker.ShownName}.");
                if (Says(attacker, "can't be blocked")) Write($"Note: {attacker.ShownName} can't be blocked.");
                if (Says(b, "can't block")) Write($"Note: {b.ShownName} can't block.");
                if (HasKeyword(attacker, "Flying") && !HasKeyword(b, "Flying") && !HasKeyword(b, "Reach"))
                    Write($"Note: {attacker.ShownName} has flying: only a creature with flying or reach can block it.");
                if (b.Tapped) Write($"Note: {b.ShownName} is tapped: a tapped creature can't block.");
                Remind(Reminders.Blocks(b, attacker, firstBlock));
            }
            Done();
        }

        /// <summary>An attacker's damage order: this blocker takes its damage first.</summary>
        public void FirstInDamageOrder(GameCard blocker)
        {
            var s = Seats[blocker.Seat];
            var b = s.Find(blocker.Id);
            if (b == null || b.Blocking == 0) return;
            var others = Seats.SelectMany(o => o.Battlefield).Where(x => x.Blocking == b.Blocking && x.Id != b.Id).ToList();
            if (others.Count == 0) return;
            Remember($"{b.ShownName} first in the damage order");
            b.BlockOrder = others.Min(x => x.BlockOrder) - 1;
            Write($"{b.ShownName} takes {(FindAny(b.Blocking)?.ShownName ?? "the attacker")}'s damage first.");
            Done();
        }

        /// <summary>Blocks are set: menace blocked by just one creature is noted (your call).</summary>
        public void BlocksDone()
        {
            var attackers = Seats.SelectMany(s => s.Battlefield.Where(c => c.Attacking)).ToList();
            foreach (var a in attackers)
            {
                int count = Seats.Sum(s => s.Battlefield.Count(b => b.Blocking == a.Id));
                if (count == 1 && HasKeyword(a, "Menace")) Write($"Note: {a.ShownName} has menace: it can't be blocked except by two or more creatures.");
            }
            // "Blocks this turn if able", "all creatures able to block it do so": untapped ones that aren't blocking.
            var defenders = Seats.Where(s => attackers.All(a => a.Seat != s.Index)).SelectMany(s => s.Battlefield.Where(b => b.IsCreatureNow && !b.Tapped && b.MergedInto == 0)).ToList();
            foreach (var b in defenders.Where(b => b.Blocking == 0 && b.TempKeywords.Contains("Must block")))
                Write($"Note: {b.ShownName} blocks this turn if able.");
            foreach (var must in attackers.Where(a => a.TempKeywords.Contains("Must be blocked") && defenders.All(b => b.Blocking != a.Id) && defenders.Count > 0))
                Write($"Note: {must.ShownName} must be blocked this turn if able.");
            foreach (var lure in attackers.Where(a => a.TempKeywords.Contains("Lure")))
                foreach (var b in defenders.Where(b => b.Blocking != lure.Id))
                    Write($"Note: {b.ShownName} is able to block {lure.ShownName}, so it has to (all creatures able to block it do so).");
        }

        /// <summary>
        /// Combat damage (one move, one Undo): first strike and double strike first, then the rest.
        /// An unblocked attacker hits the defending player (or the planeswalker it attacks); a blocked
        /// one gives each blocker lethal damage in the order they blocked, the rest to the last (trample:
        /// the rest to the player). Blockers hit back. Deathtouch, lifelink and infect count; creatures
        /// with lethal damage go to the graveyard (indestructible ones stay; a regeneration shield is used).
        /// Then combat ends: on to the second main phase.
        /// </summary>
        /// <summary>How an attacker's damage is split among its blockers (and the player, with trample), as the attacker's player chose.</summary>
        public Dictionary<int, List<(int Target, int Amount)>> DamageSplit { get; } = new();

        /// <summary>Attackers blocked by two or more creatures (or with trample and blocked): their player divides the damage.</summary>
        public List<(GameCard Attacker, List<GameCard> Blockers, bool Trample)> DamageToDivide() =>
            Seats.SelectMany(s => s.Battlefield.Where(c => c.Attacking && c.MergedInto == 0))
                 .Select(a => (a, Seats.SelectMany(s => s.Battlefield.Where(b => b.Blocking == a.Id && b.MergedInto == 0)).OrderBy(b => b.BlockOrder).ToList(), HasKeyword(a, "Trample")))
                 .Where(t => t.Item2.Count >= 2 || t.Item2.Count >= 1 && t.Item3)
                 .Select(t => (t.a, t.Item2, t.Item3)).ToList();

        /// <summary>Damage a blocker needs to be destroyed now (deathtouch: 1).</summary>
        public int LethalFor(GameCard attacker, GameCard blocker) =>
            HasKeyword(attacker, "Deathtouch") ? 1 : Math.Max(0, (blocker.ToughnessNow ?? 0) - blocker.Damage);

        /// <summary>A creature that deals and takes no combat damage this turn (Maze of Ith).</summary>
        private static bool NoCombatDamage(GameCard c) => c.TempKeywords.Contains("No combat damage");

        public void CombatDamage()
        {
            var attackers = Seats.SelectMany(s => s.Battlefield.Where(c => c.Attacking && c.MergedInto == 0)).ToList();
            if (attackers.Count == 0 || CombatDealt) return;
            Remember("Combat damage");
            _batch++;
            try
            {
                var deathtouched = new HashSet<int>();
                var died = new List<GameCard>();
                var hitWalkers = new HashSet<int>();                                     // planeswalkers and battles dealt damage
                var blocked = attackers.Where(a => Seats.Any(s => s.Battlefield.Any(b => b.Blocking == a.Id))).Select(a => a.Id).ToHashSet();
                bool OnField(GameCard c) => Seats[c.Seat].Find(c.Id) is { } live && Seats[c.Seat].ZoneOf(live) == Zone.Battlefield;
                void Hit(GameCard from, GameCard to, int amount)
                {
                    if (amount <= 0) return;
                    if (NoCombatDamage(from) || NoCombatDamage(to)) { Write($"Combat damage between {from.ShownName} and {to.ShownName} is prevented."); return; }
                    LoyaltyFromCombat(from, amount);
                    MarkDamage(to, amount);
                    if (HasKeyword(from, "Deathtouch")) deathtouched.Add(to.Id);
                    if (HasKeyword(from, "Lifelink")) ChangeLife(Seats[from.Seat], amount);
                }
                void HitDefender(GameCard a, int amount)
                {
                    if (amount <= 0) return;
                    if (NoCombatDamage(a)) { Write($"{Poss(a.ShownName)} combat damage is prevented."); return; }
                    LoyaltyFromCombat(a, amount);
                    if (a.AttackTarget > 0 && FindAny(a.AttackTarget) is { } target && OnField(target))
                    {
                        string kind = target.FaceType(target.BackUp ? 1 : 0).Contains("Battle", StringComparison.OrdinalIgnoreCase) ? "Defense" : "Loyalty";
                        AddCounters(target, kind, -Math.Min(amount, target.Counters.GetValueOrDefault(kind)));
                        hitWalkers.Add(target.Id);
                        Write($"{a.ShownName} deals {amount} damage to {target.ShownName}.");
                    }
                    else if (DefenderOf(Seats[a.Seat]) is { } defender)
                    {
                        if (HasKeyword(a, "Infect")) ChangePlayerCounter(defender, "Poison", amount);
                        else DamagePlayer(defender, amount);
                        Write($"{a.ShownName} deals {amount} combat damage to {defender.Name}.");
                        // "Whenever a creature deals combat damage to one of your opponents, …" (Gix): reminders, with Do it.
                        if (Reminders.CombatHit(Seats[a.Seat], a, Phase) is { Count: > 0 } hit) Remind(hit);
                        if (a.IsCommander)
                        {
                            int had = defender.CommanderDamage.GetValueOrDefault(a.Id);
                            defender.CommanderDamage[a.Id] = had + amount;
                            Write($"Commander damage: {defender.Name} {defender.Has} taken {had + amount} from {a.ShownName}" + (had + amount >= 21 ? " (21 or more loses the game)." : "."));
                        }
                    }
                    else Write($"{a.ShownName} deals {amount} combat damage to the defending player (no opponent at the table: count it).");
                    if (HasKeyword(a, "Lifelink")) ChangeLife(Seats[a.Seat], amount);
                }
                bool anyFirst = attackers.Concat(Seats.SelectMany(s => s.Battlefield.Where(b => b.Blocking != 0)))
                                         .Any(c => HasKeyword(c, "First strike") || HasKeyword(c, "Double strike"));
                foreach (bool first in anyFirst ? new[] { true, false } : new[] { false })
                {
                    bool Strikes(GameCard c) => first ? HasKeyword(c, "First strike") || HasKeyword(c, "Double strike")
                                                      : !anyFirst || !HasKeyword(c, "First strike") || HasKeyword(c, "Double strike");
                    foreach (var a0 in attackers)
                    {
                        if (!OnField(a0)) continue;
                        var a = Seats[a0.Seat].Find(a0.Id)!;
                        var blockers = Seats.SelectMany(s => s.Battlefield.Where(b => b.Blocking == a.Id && b.MergedInto == 0)).Where(OnField).OrderBy(b => b.BlockOrder).ToList();
                        if (Strikes(a))
                        {
                            int power = Math.Max(0, a.PowerNow ?? 0);
                            bool trample = HasKeyword(a, "Trample");
                            if (blockers.Count == 0)
                            {
                                if (!blocked.Contains(a.Id) || trample) HitDefender(a, power);    // blocked, and the blockers are gone: no damage (trample: all of it)
                            }
                            else if (DamageSplit.TryGetValue(a.Id, out var split))
                            {
                                // As the attacker's player divided it (blockers that are gone get nothing; the player's share needs trample).
                                foreach (var (to, amount) in split)
                                {
                                    if (to == 0) { if (trample) HitDefender(a, amount); continue; }
                                    if (blockers.FirstOrDefault(b => b.Id == to) is { } bl) Hit(a, bl, amount);
                                }
                            }
                            else
                            {
                                int left = power;
                                for (int i = 0; i < blockers.Count && left > 0; i++)
                                {
                                    var b = blockers[i];
                                    int lethal = HasKeyword(a, "Deathtouch") ? 1 : Math.Max(0, (b.ToughnessNow ?? 0) - b.Damage);
                                    int give = i == blockers.Count - 1 && !trample ? left : Math.Min(left, lethal);
                                    Hit(a, b, give);
                                    left -= give;
                                }
                                if (left > 0 && trample) HitDefender(a, left);
                            }
                        }
                        foreach (var b in blockers.Where(Strikes)) Hit(b, a, Math.Max(0, b.PowerNow ?? 0));
                    }
                    // Lethal damage: to the graveyard (between first strike and the rest, too).
                    CheckDeaths(deathtouched, died);
                    foreach (var s in Seats)
                        foreach (var w in s.Battlefield.Where(w => hitWalkers.Contains(w.Id)).ToList())
                        {
                            bool battle = w.FaceType(w.BackUp ? 1 : 0).Contains("Battle", StringComparison.OrdinalIgnoreCase);
                            if (w.Counters.GetValueOrDefault(battle ? "Defense" : "Loyalty") > 0) continue;
                            Write(battle ? $"{w.ShownName} has no defense counters left: it's defeated (to the graveyard; casting its back face is the protector's opponent's call)."
                                         : $"{w.ShownName} has no loyalty left: it goes to the graveyard.");
                            if (!battle) died.Add(w);
                            Move(w, Zone.Graveyard);
                        }
                }
                foreach (var s in Seats) foreach (var a in s.Battlefield.Where(c => c.Attacking)) a.DealtCombat = true;
                DamageSplit.Clear();
                RemindDeaths(died);
                // Combat is over: on to the second main phase (part of the same move, so Undo takes both back).
                StepCore(Active, false);
                Write($"End of combat: on to {PhaseName(Phase)}.");
            }
            finally
            {
                _batch--;
            }
            Done();
        }

        /// <summary>The end of combat: nothing is attacking or blocking any more.</summary>
        private void EndCombatCore()
        {
            // "At end of combat, if ~ attacked or blocked this combat, remove a +1/+0 counter from it" (Clockwork Avian).
            foreach (var s in Seats)
                foreach (var c in s.Battlefield.Where(c => (c.Attacking || c.Blocking != 0) && c.MergedInto == 0))
                    if (CardRules.EndOfCombatRemove(c) is { Length: > 0 } kind && c.Counters.GetValueOrDefault(kind) > 0)
                    {
                        int left = c.Counters[kind] - 1;
                        if (left <= 0) c.Counters.Remove(kind); else c.Counters[kind] = left;
                        Write($"End of combat: a {kind} counter comes off {c.ShownName} ({left} left).");
                    }
            foreach (var s in Seats)
                foreach (var c in s.Battlefield)
                {
                    c.Attacking = false;
                    c.AttackTarget = 0;
                    c.Blocking = 0;
                    c.DealtCombat = false;
                }
        }

        /// <summary>Log what an ability says without doing it (the table's "just remind me").</summary>
        public void Remind(Seat seat, GameCard card, Ability ability) =>
            Note($"{card.ShownName}: {ability.Text.Replace("~", card.ShownName)}");

        // ── Until end of turn ────────────────────────────────────────────
        /// <summary>Change a creature's power and toughness until end of turn (+3/+3, -2/-0 …). It wears off at the cleanup.</summary>
        public void Pump(GameCard card, int power, int toughness)
        {
            var c = Seats[card.Seat].Find(card.Id);
            if (c == null || (power == 0 && toughness == 0)) return;
            string what = $"{(power >= 0 ? "+" : "")}{power}/{(toughness >= 0 ? "+" : "")}{toughness}";
            Remember($"{what} on {c.ShownName}");
            c.PowerMod += power;
            c.ToughnessMod += toughness;
            Write($"{c.ShownName} gets {what} until end of turn" +
                  (c.PowerNow is int p && c.ToughnessNow is int t ? $" ({p}/{t})." : "."));
            Done();
            Settle();
        }

        /// <summary>Take off every until-end-of-turn change on a creature.</summary>
        public void ClearPump(GameCard card)
        {
            var c = Seats[card.Seat].Find(card.Id);
            if (c == null || (c.PowerMod == 0 && c.ToughnessMod == 0)) return;
            Remember($"Clear changes on {c.ShownName}");
            c.PowerMod = c.ToughnessMod = 0;
            Write($"{c.ShownName} is back to its own power and toughness.");
            Done();
        }

        // ── Damage, counters on you, the stack, notes ────────────────────
        /// <summary>Mark damage on a card (a negative number takes some off). It wears off at the end of the turn.</summary>
        public void MarkDamage(GameCard card, int n)
        {
            var c = Seats[card.Seat].Find(card.Id);
            if (c == null || n == 0) return;
            // Damage to a planeswalker takes loyalty off; to a battle, defense (no damage is marked on either).
            string type = c.TypeNow;
            bool walker = !c.IsCreatureNow && type.Contains("Planeswalker", StringComparison.OrdinalIgnoreCase);
            bool battle = !c.IsCreatureNow && type.Contains("Battle", StringComparison.OrdinalIgnoreCase);
            if ((walker || battle) && n > 0)
            {
                string kind = walker ? "Loyalty" : "Defense";
                int had = c.Counters.GetValueOrDefault(kind);
                int take = Math.Min(n, had);
                Remember($"{n} damage to {c.ShownName}");
                if (take > 0) c.Counters[kind] = had - take;
                Write($"{c.ShownName} is dealt {n} damage: {kind.ToLowerInvariant()} {had} → {had - take}.");
                Done();
                if (had - take <= 0)
                {
                    Write(walker ? $"{c.ShownName} has no loyalty left: it goes to the graveyard." : $"{c.ShownName} has no defense left: it's defeated.");
                    Move(c, Zone.Graveyard);
                }
                return;
            }
            int next = Math.Max(0, c.Damage + n);
            if (next == c.Damage) return;
            Remember($"Damage on {c.ShownName}");
            c.Damage = next;
            Write(next == 0 ? $"{c.ShownName} has no damage marked."
                            : $"{c.ShownName} has {next} damage marked" +
                              (c.ToughnessNow is int t && next >= t ? $" (its toughness is {t}: that's lethal)." : "."));
            Done();
            Settle();
        }

        /// <summary>Creatures and planeswalkers that were "indestructible with lethal damage" already logged (id, damage), so it's said once.</summary>
        private readonly HashSet<(int, int)> _toldIndestructible = new();

        /// <summary>
        /// The rules' own checks, done by the table after anything that can kill: a creature with toughness 0 or less goes to the
        /// graveyard (indestructible or not); one with lethal damage (or any damage from deathtouch) is destroyed unless it's
        /// indestructible or regenerates; a planeswalker with no loyalty goes too. "Exile it instead" (Lava Coil) is kept by Move.
        /// </summary>
        private void CheckDeaths(HashSet<int>? deathtouched = null, List<GameCard>? died = null)
        {
            var dead = died ?? new List<GameCard>();
            int from = dead.Count;
            RefreshStars();                                                      // */* and what Auras give, as they are now
            for (int round = 0; round < 10; round++)
            {
                bool any = false;
                foreach (var s in Seats)
                    foreach (var c in s.Battlefield.Where(c => c.MergedInto == 0).ToList())
                    {
                        if (s.Find(c.Id) is not { } live || s.ZoneOf(live) != Zone.Battlefield) continue;
                        if (c.IsCreatureNow && c.ToughnessNow is int t)
                        {
                            if (t <= 0)
                            {
                                Write($"{c.ShownName} has toughness {t}: it goes to the graveyard.");
                                dead.Add(c); Move(c, Zone.Graveyard); any = true; continue;
                            }
                            bool lethal = c.Damage >= t && c.Damage > 0 || deathtouched != null && deathtouched.Contains(c.Id) && c.Damage > 0;
                            if (lethal)
                            {
                                if (HasKeyword(c, "Indestructible"))
                                {
                                    if (_toldIndestructible.Add((c.Id, c.Damage))) Write($"{c.ShownName} has lethal damage but is indestructible.");
                                    continue;
                                }
                                if (c.TempKeywords.Remove("Regenerate"))
                                {
                                    c.Tapped = true; c.Damage = 0; c.Attacking = false; c.Blocking = 0;
                                    Write($"{c.ShownName} regenerates: tapped, its damage cleared, out of combat.");
                                    continue;
                                }
                                Write($"{c.ShownName} has lethal damage ({c.Damage}, toughness {t}): it dies.");
                                dead.Add(c); Move(c, Zone.Graveyard); any = true; continue;
                            }
                        }
                        if (!c.IsCreatureNow && c.TypeNow.Contains("Planeswalker", StringComparison.OrdinalIgnoreCase) &&
                            c.Counters.GetValueOrDefault("Loyalty") <= 0 && !c.FaceDown && c.EntersWith != null)   // its printed loyalty known
                        {
                            Write($"{c.ShownName} has no loyalty left: it goes to the graveyard.");
                            dead.Add(c); Move(c, Zone.Graveyard); any = true; continue;
                        }
                        // "When there are no depletion counters on ~, sacrifice it" (Saprazzan Skerry).
                        if (CardRules.SacrificeWhenNo(c) is { Length: > 0 } none && c.Counters.GetValueOrDefault(none) <= 0)
                        {
                            Write($"{c.ShownName} has no {none.ToLowerInvariant()} counters left: it's sacrificed.");
                            Move(c, Zone.Graveyard); any = true; continue;
                        }
                    }
                if (!any) break;
            }
            if (died == null && dead.Count > from) RemindDeaths(dead.Skip(from).ToList());
        }

        /// <summary>The checks as their own step, after a move made outside an ability (damage marked by hand, counters, -X/-X).</summary>
        private void Settle()
        {
            if (_batch > 0) return;
            _batch++;
            try { CheckDeaths(); }
            finally { _batch--; }
            Done();
        }

        /// <summary>Poison, Energy or Experience on a player.</summary>
        public void ChangePlayerCounter(Seat seat, string kind, int delta)
        {
            int now = kind switch { "Poison" => seat.Poison, "Energy" => seat.Energy, _ => seat.Experience };
            int next = Math.Max(0, now + delta);
            if (next == now) return;
            Remember($"{kind} {next}");
            switch (kind)
            {
                case "Poison": seat.Poison = next; break;
                case "Energy": seat.Energy = next; break;
                default: seat.Experience = next; break;
            }
            Write($"{seat.Name} {seat.Has} {next} {kind.ToLowerInvariant()}" +
                  (kind == "Poison" && next >= 10 ? " counters: ten or more loses the game." : kind == "Poison" ? $" counter{(next == 1 ? "" : "s")}." : "."));
            Done();
        }

        /// <summary>
        /// Scry or surveil: the top cards looked at go back as chosen, <paramref name="top"/> on top in that order (the first
        /// ends up on top), the rest on the bottom (scry, in that order) or into the graveyard (surveil). One move; the log
        /// says only how many went where (a scry is a look, not a reveal; surveiled cards are seen in the graveyard).
        /// </summary>
        public void ArrangeTop(Seat seat, IReadOnlyList<int> top, IReadOnlyList<int> rest, bool surveil)
        {
            var cards = top.Concat(rest).Select(id => seat.Library.FirstOrDefault(o => o.Id == id)).ToList();
            if (cards.Any(o => o == null) || cards.Count == 0) return;
            Remember(surveil ? $"Surveil {cards.Count}" : $"Scry {cards.Count}");
            foreach (var o in cards) seat.Library.Remove(o!);
            seat.Library.InsertRange(0, top.Select(id => cards.First(o => o!.Id == id)!));
            foreach (var id in rest)
            {
                var o = cards.First(o => o!.Id == id)!;
                if (surveil) seat.Graveyard.Insert(0, o); else seat.Library.Add(o);
            }
            Write(surveil ? $"{seat.Name} surveiled {cards.Count}: {top.Count} on top, {rest.Count} into the graveyard" +
                            (rest.Count > 0 ? $" ({string.Join(", ", rest.Select(id => cards.First(o => o!.Id == id)!.ShownName))})." : ".")
                          : $"{seat.Name} scried {cards.Count}: {top.Count} on top, {rest.Count} on the bottom.");
            Done();
        }

        /// <summary>Everything on the stack, every seat's, the one that resolves first (the latest) first.</summary>
        public List<GameCard> StackTopFirst() =>
            Seats.SelectMany(s => s.Stack).OrderByDescending(c => c.StackOrder).ToList();

        /// <summary>A stack card resolves: an instant or sorcery to the graveyard, anything else onto the battlefield at (<paramref name="x"/>, <paramref name="y"/>).</summary>
        public void Resolve(GameCard card, double x, double y, GameCard? copyOf = null)
        {
            var seat = Seats[card.Seat];
            var c = seat.Find(card.Id);
            if (c == null || seat.ZoneOf(c) != Zone.Stack) return;
            // "You may have ~ enter as a copy of any creature on the battlefield" (Clone): it's that card as it enters
            // (so a 0/0 Clone doesn't die first); itself again once it leaves the battlefield.
            if (copyOf != null && FindAny(copyOf.Id) is { } src && !c.IsInstantOrSorceryNow)
            {
                string was = c.ShownName;
                Remember($"{was} resolves as a copy of {src.ShownName}");
                _batch++;
                try
                {
                    c.CopiedFrom ??= c.Card;
                    c.Card = CopyOf(src.Card);
                    c.Layout = src.Layout;
                    Move(c, Zone.Battlefield, Place.Top, x, y);
                    Write($"{was} entered as a copy of {src.ShownName}.");
                }
                finally { _batch--; }
                Done();
                return;
            }
            // Cast with a target (an Aura, or mutating): still there? Attach or merge. Gone? An Aura goes to the
            // graveyard (it has nothing to enchant); a mutating creature just enters on its own.
            if (c.PendingTarget != 0)
            {
                var host = seat.Find(c.PendingTarget);
                bool there = host != null && seat.ZoneOf(host) == Zone.Battlefield && host.MergedInto == 0;
                if (there && c.PendingMutate) { Merge(c, host!, c.PendingOnTop); return; }
                if (there) { Attach(c, host!); return; }
                if (!c.PendingMutate)
                {
                    Move(c, Zone.Graveyard);
                    Write($"{c.ShownName} had nothing left to enchant, so it went to the graveyard.");
                    Done();
                    return;
                }
            }
            if (c.IsInstantOrSorceryNow) Move(c, Zone.Graveyard);
            else Move(c, Zone.Battlefield, Place.Top, x, y);
        }

        /// <summary>
        /// A trigger's intervening "if" the table can check: "When ~ enters, if an opponent controls more lands than you, …"
        /// (Loyal Warhound). False when it doesn't hold (no reminder at all); true when it holds or isn't one the table knows.
        /// </summary>
        private bool InterveningIfHolds(Seat seat, string line)
        {
            int Lands(Seat s) => s.Battlefield.Count(o => o.MergedInto == 0 && o.IsLandNow);
            if (Regex.IsMatch(line, @",\s*if an opponent controls more lands than you\b", RegexOptions.IgnoreCase))
                return Others(seat).Any(o => Lands(o) > Lands(seat));
            return true;
        }

        // ── Attaching and mutate ─────────────────────────────────────────
        /// <summary>
        /// A card leaving the battlefield takes the cards merged under it
        /// (mutate) to the same place; what's attached to it stays behind:
        /// Auras go to the graveyard, Equipment and Fortifications come off.
        /// Part of the same move (one Undo).
        /// </summary>
        private void LeaveTogether(Seat seat, GameCard c, Zone to, Place place)
        {
            var merged = seat.Battlefield.Where(o => o.MergedInto == c.Id).ToList();
            var ids = merged.Select(m => m.Id).Append(c.Id).ToHashSet();
            foreach (var m in merged)
            {
                seat.Battlefield.Remove(m);
                m.Reset();
                if (m.IsToken) continue;
                var list = seat.ZoneList(to);
                if (to == Zone.Hand || (to == Zone.Library && place == Place.Bottom)) list.Add(m); else list.Insert(0, m);
            }
            if (merged.Count > 0)
                Write($"{string.Join(", ", merged.Select(m => m.FaceName(0)))} went along with it (merged by mutate).");
            foreach (var a in seat.Battlefield.Where(o => ids.Contains(o.AttachedTo)).ToList())
            {
                if (a.IsAura)
                {
                    seat.Battlefield.Remove(a);
                    a.Reset();
                    if (!a.IsToken) seat.Graveyard.Insert(0, a);
                    Write($"{a.ShownName} went to the graveyard (what it enchanted left).");
                }
                else
                {
                    a.AttachedTo = 0;
                    a.X = Math.Clamp(c.X + 0.04, 0, 1);
                    a.Y = c.Y;
                    Write($"{a.ShownName} came off and stays on the battlefield.");
                }
            }
        }

        /// <summary>Attach a card (from anywhere: the battlefield, the stack, the hand) to a card on the battlefield.</summary>
        public void Attach(GameCard card, GameCard host)
        {
            var seat = Seats[card.Seat];
            var c = seat.Find(card.Id);
            var h = Seats[host.Seat].Find(host.Id);
            if (c == null || h == null || c.Id == h.Id) return;
            while (h.MergedInto != 0 && Seats[host.Seat].Find(h.MergedInto) is { } top) h = top;      // onto the merged permanent's top
            Remember($"Attach {c.ShownName}");
            var from = seat.ZoneOf(c);
            if (from != Zone.Battlefield)
            {
                if (from != null) seat.ZoneList(from.Value).Remove(c);
                c.PendingTarget = 0;
                c.PendingMutate = false;
                c.Tapped = false;
                seat.Battlefield.Add(c);
            }
            c.AttachedTo = h.Id;
            c.X = h.X;
            c.Y = h.Y;
            Write($"{seat.Name} attached {c.ShownName} to {h.ShownName}.");
            Done();
        }

        /// <summary>Take an attached card off (it stays on the battlefield, at x, y).</summary>
        public void Unattach(GameCard card, double x, double y)
        {
            var seat = Seats[card.Seat];
            var c = seat.Find(card.Id);
            if (c == null || c.AttachedTo == 0) return;
            string host = seat.Find(c.AttachedTo)?.ShownName ?? "its card";
            Remember($"Unattach {c.ShownName}");
            c.AttachedTo = 0;
            c.X = Math.Clamp(x, 0, 1);
            c.Y = Math.Clamp(y, 0, 1);
            Write($"{seat.Name} took {c.ShownName} off {host}.");
            Done();
        }

        /// <summary>
        /// Mutate: merge a card with a creature on the battlefield, on top (it
        /// becomes the face, keeping the creature's place, tapped state,
        /// counters and attachments) or underneath (adds its abilities).
        /// </summary>
        public void Merge(GameCard card, GameCard host, bool onTop)
        {
            var seat = Seats[card.Seat];
            var c = seat.Find(card.Id);
            var h = seat.Find(host.Id);
            if (c == null || h == null || c.Id == h.Id) return;
            while (h.MergedInto != 0 && seat.Find(h.MergedInto) is { } top) h = top;
            Remember($"Mutate {c.ShownName}");
            var from = seat.ZoneOf(c);
            if (from != null) seat.ZoneList(from.Value).Remove(c);
            c.PendingTarget = 0;
            c.PendingMutate = false;
            seat.Battlefield.Add(c);
            if (onTop)
            {
                c.X = h.X; c.Y = h.Y; c.Tapped = h.Tapped; c.Damage = h.Damage;
                c.PowerMod = h.PowerMod; c.ToughnessMod = h.ToughnessMod;
                c.EnteredTurn = h.EnteredTurn;                            // the same creature: no new summoning sickness
                h.PowerMod = h.ToughnessMod = 0;
                c.Counters = new Dictionary<string, int>(h.Counters, StringComparer.OrdinalIgnoreCase);
                h.Counters.Clear();
                h.Damage = 0;
                foreach (var o in seat.Battlefield.Where(o => o.MergedInto == h.Id || o.AttachedTo == h.Id).ToList())
                {
                    if (o.MergedInto == h.Id) o.MergedInto = c.Id;
                    if (o.AttachedTo == h.Id) o.AttachedTo = c.Id;
                }
                h.MergedInto = c.Id;
                Write($"{seat.Name} mutated {c.ShownName} on top of {h.ShownName}.");
            }
            else
            {
                c.MergedInto = h.Id;
                Write($"{seat.Name} mutated {c.ShownName} underneath {h.ShownName}.");
            }
            Done();
        }

        /// <summary>The cards merged into a permanent (its top first, then the rest), for showing what it is.</summary>
        public List<GameCard> MergedCards(GameCard top)
        {
            var seat = Seats[top.Seat];
            return new[] { top }.Concat(seat.Battlefield.Where(o => o.MergedInto == top.Id)).ToList();
        }

        /// <summary>Cast a spell with a target waiting (an Aura's card, or the creature to mutate onto): onto the stack.</summary>
        public void CastWithTarget(GameCard card, GameCard target, bool mutate, bool onTop, bool backUp = false)
        {
            var seat = Seats[card.Seat];
            if (seat.Find(card.Id) == null) return;
            Move(card, Zone.Stack, backUp: backUp);
            var c = seat.Find(card.Id);                      // after the move (Undo keeps the copy from before)
            if (c == null) return;
            c.PendingTarget = target.Id;
            c.PendingMutate = mutate;
            c.PendingOnTop = onTop;
            Write(mutate ? $"(mutating {(onTop ? "on top of" : "underneath")} {target.ShownName})" : $"(targeting {target.ShownName})");
        }

        /// <summary>A line in the log that isn't a move (a combo spotted, a reminder): no Undo step.</summary>
        /// <summary>
        /// The villainous choice made (This Is How It Ends): "They lose 5 life" is done; "they shuffle another creature they own
        /// into their library" shuffles <paramref name="pickedId"/> in. Anything else is written down for the player to do.
        /// </summary>
        public void FaceChoice(int seatIndex, string option, int pickedId = 0)
        {
            if (seatIndex < 0 || seatIndex >= Seats.Count) return;
            var who = Seats[seatIndex];
            Remember($"Villainous choice: {option}");
            _batch++;
            try
            {
                Write($"{who.Name} chose: {option}.");
                var lose = Regex.Match(option, @"^(?:they|you) lose (\w+) life$", RegexOptions.IgnoreCase);
                if (lose.Success && Abilities.Number(lose.Groups[1].Value) is int k && k > 0) ChangeLife(who, -k);
                else if (Regex.IsMatch(option, @"^(?:they|you) shuffles? another creature (?:they|you) own into (?:their|your) library$", RegexOptions.IgnoreCase))
                {
                    if (FindAny(pickedId) is { } pick && Seats[pick.Seat].ZoneOf(pick) == Zone.Battlefield)
                    {
                        var owner = Seats[pick.OwnerSeat >= 0 ? pick.OwnerSeat : pick.Seat];
                        Move(pick, Zone.Library); Shuffle(owner);
                    }
                    else Write("No other creature to shuffle in.");
                }
                else Write($"For {who.Name} to do: {option}.");
                CheckDeaths();
            }
            finally { _batch--; }
            Done();
        }

        public void Note(string line)
        {
            Write(line);
        }

        // ── Saving a game to pick up later ───────────────────────────────
        /// <summary>Everything needed to carry on later (not the Undo history).</summary>
        public sealed class State
        {
            public List<Seat> Seats { get; set; } = new();
            public int Turn { get; set; } = 1;
            public Phase Phase { get; set; } = Phase.Main1;
            public List<string> Log { get; set; } = new();
            public int NextId { get; set; } = 1;
            public int StackCounter { get; set; }
            public int ActiveSeat { get; set; }
            public DateTime Saved { get; set; }
        }

        public State Save() => new()
        {
            Seats = Seats.Select(s => s.Clone()).ToList(), Turn = Turn, Phase = Phase,
            Log = Log.ToList(), NextId = _nextId, StackCounter = _stackCounter, ActiveSeat = ActiveSeat, Saved = DateTime.Now,
        };

        /// <summary>A game carried on from where it was saved.</summary>
        public static Game Load(State s)
        {
            var g = new Game
            {
                Seats = s.Seats, Turn = s.Turn, Phase = s.Phase, Log = s.Log,
                _nextId = Math.Max(s.NextId, s.Seats.SelectMany(x => Seat.AllZones.SelectMany(z => x.ZoneList(z))).Select(c => c.Id + 1).DefaultIfEmpty(1).Max()),
                _stackCounter = s.StackCounter,
                ActiveSeat = Math.Clamp(s.ActiveSeat, 0, Math.Max(0, s.Seats.Count - 1)),
            };
            g.RefreshStars();
            return g;
        }

        /// <summary>Something has happened since the game started (worth saving when the table closes).</summary>
        public bool HasMoves => _undo.Count > 0 || Turn > 1;

        // ── The opening hand at a glance ─────────────────────────────────
        /// <summary>
        /// For the keep-or-mulligan choice: lands (and spell // land cards),
        /// the colors the lands make, the colors the spells need, and the
        /// spells' mana values.
        /// </summary>
        public static HandSummary Summarize(IReadOnlyList<GameCard> hand)
        {
            var lands = hand.Where(c => c.IsLandFront).ToList();
            var either = hand.Where(c => !c.IsLandFront && c.IsLandEitherFace).ToList();
            var spells = hand.Where(c => !c.IsLandFront).ToList();
            string Colors(IEnumerable<string> s) =>
                string.Concat("WUBRG".Where(ch => s.Any(x => x.Contains(ch))));
            return new HandSummary
            {
                Lands = lands.Count,
                ModalLands = either.Count,
                Spells = spells.Count,
                LandColors = Colors(lands.Concat(either).Select(c => c.Card.ColorIdentity ?? "")),
                SpellColors = Colors(spells.Select(c => CardFaces.Sides(c.Card.ManaCost)[0])),
                ManaValues = spells.Select(c => (int)Math.Round(c.Card.ManaValue)).OrderBy(v => v).ToList(),
            };
        }
    }

    public sealed class HandSummary
    {
        public int Lands { get; init; }
        /// <summary>Spells with a land on the back (counted as spells, and noted).</summary>
        public int ModalLands { get; init; }
        public int Spells { get; init; }
        public string LandColors { get; init; } = "";
        public string SpellColors { get; init; } = "";
        public List<int> ManaValues { get; init; } = new();

        /// <summary>Colors the spells need that no land in hand makes.</summary>
        public string MissingColors => string.Concat(SpellColors.Where(c => !LandColors.Contains(c)));
    }
}
