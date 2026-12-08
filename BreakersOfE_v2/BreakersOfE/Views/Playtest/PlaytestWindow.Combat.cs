using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using BreakersOfE.Playtest;

namespace BreakersOfE.Views.Playtest
{
    // Combat, as an assist: in the combat step the player whose turn it is picks
    // attackers (Attack on a creature's bar, or Attack with All), then Declare
    // Attackers; the defending player picks blocks (Block… on their creature's
    // bar, after the table turns to them); then Combat Damage works it all out as
    // one move (first strike, trample, deathtouch, lifelink, infect; lethal damage
    // to the graveyard). Everything can be undone. Part of PlaytestWindow.
    public partial class PlaytestWindow
    {
        /// <summary>Creatures picked to attack, before Declare Attackers: id → what it attacks (0 = the player, else a planeswalker's id).</summary>
        private readonly Dictionary<int, int> _attackPick = new();

        /// <summary>The defending player said Done Blocking this combat (no blocks is their choice, so Combat Damage doesn't ask).</summary>
        private bool _blocksDone;

        /// <summary>Who lost the last game (-1: nobody, or a draw), for ⚙ Table → Who goes first → the player who lost.</summary>
        private int _lastLoser = -1;

        /// <summary>The game-over bar's losers, put away with Keep Playing (it comes back when something new is lost).</summary>
        private string _gameOverSeen = "";

        private bool MyTurn => _game.Seats.Count < 2 || _game.ActiveSeat == Me.Index;

        /// <summary>The player across the table whose permanents can be attacked (none on your own).</summary>
        private Seat? Defender => _game.Seats.Count > 1 ? _game.Seats.FirstOrDefault(s => s.Index != _game.ActiveSeat) : null;

        /// <summary>The bar over the hand during the combat step: what's being chosen, and the buttons to move on.</summary>
        private void RenderCombat()
        {
            CombatBar.Visibility = Visibility.Collapsed;
            CombatButtons.Children.Clear();
            if (_game.Phase != Phase.Combat) { _attackPick.Clear(); _blocksDone = false; return; }
            if (_pick != null || !Me.Kept) return;
            var attackers = _game.Seats.SelectMany(s => s.Battlefield.Where(c => c.Attacking)).ToList();
            CombatBar.Visibility = Visibility.Visible;
            bool two = Defender != null;
            string Step(int n, string what) => two ? $"Step {n} of 3 · {what}" : what;
            if (!_game.InCombat)
            {
                _blocksDone = false;
                if (!MyTurn)
                {
                    CombatTitle.Text = $"Combat: {_game.Active.Name} chooses attackers.";
                    CombatInfo.Text = "Switch Sides to choose for them.";
                    return;
                }
                // Gone or tapped since they were picked: dropped.
                foreach (var id in _attackPick.Keys.ToList())
                    if (Me.Find(id) is not { } c || Me.ZoneOf(c) != Zone.Battlefield || c.Tapped) _attackPick.Remove(id);
                CombatTitle.Text = Step(1, _attackPick.Count == 0 ? $"{_game.Active.Name}: choose attackers." : $"{_game.Active.Name}: {_attackPick.Count} picked to attack.");
                CombatInfo.Text = "Click a creature, then Attack on its bar (again to take it back), or Attack with All. Declare when you're set.";
                Button? all = null;
                all = CombatButton(AttackableWalkers().Count > 0 ? "Attack with All…" : "Attack with All", () =>
                {
                    void Everyone(int target)
                    {
                        foreach (var c in Me.Battlefield.Where(ReadyToAttack)) _attackPick[c.Id] = target;   // not the summoning sick or defenders
                        Render();
                    }
                    if (AttackableWalkers().Count > 0) AttackMenu(all!, "Everyone attacks:", Everyone); else Everyone(0);
                });
                CombatButtons.Children.Add(all);
                if (_attackPick.Count > 0) CombatButtons.Children.Add(CombatButton("Clear", () => { _attackPick.Clear(); Render(); }));
                CombatButtons.Children.Add(CombatButton(_attackPick.Count > 0 ? $"Declare Attackers ({_attackPick.Count})" : "Declare Attackers", () =>
                {
                    var list = _attackPick.Select(kv => (kv.Key, kv.Value)).ToList();
                    _attackPick.Clear();
                    _game.DeclareAttackers(Me, list);
                }, enabled: _attackPick.Count > 0));
                CombatButtons.Children.Add(CombatButton("No Attack", NextStep, tip: "On to the second main phase"));
                return;
            }
            int total = attackers.Sum(a => Math.Max(0, a.PowerNow ?? 0));
            var blockers = _game.Seats.SelectMany(s => s.Battlefield.Where(c => c.Blocking != 0)).ToList();
            if (!MyTurn)
            {
                // The defending player: blocks.
                CombatTitle.Text = Step(2, $"{Me.Name} blocks: {attackers.Count} attacking ({total} power), {blockers.Count} blocking.");
                CombatInfo.Text = "Click one of your creatures, then Block… on its bar. Done Blocking hands it back for combat damage (no blocks is fine).";
                CombatButtons.Children.Add(CombatButton("Done Blocking", () =>
                {
                    _blocksDone = true;
                    _game.BlocksDone();
                    SwitchTo(_game.ActiveSeat, cover: true, $"{_game.Active.Name}: combat damage");
                }));
                return;
            }
            bool blocksDue = Defender is { } dd && !_blocksDone && blockers.Count == 0 &&
                             dd.Battlefield.Any(c => c.IsCreatureNow && !c.Tapped && c.MergedInto == 0);
            CombatTitle.Text = two
                ? Step(blocksDue ? 2 : 3, blocksDue ? $"{Defender!.Name} blocks next: {attackers.Count} attacking ({total} power)."
                                                     : $"Combat damage: {attackers.Count} attacking ({total} power)" + (blockers.Count > 0 ? $", {blockers.Count} blocking." : ", no blocks."))
                : $"Attacking with {attackers.Count} ({total} power)" + (blockers.Count > 0 ? $"; {blockers.Count} blocking." : ".");
            CombatInfo.Text = blocksDue ? $"Their Blocks turns the table to {Defender!.Name} to choose blocks; then Combat Damage."
                            : two ? "Combat Damage deals it all, then on to Main 2 (Undo takes it back)."
                            : "Combat Damage deals it (on your own, damage to a player is yours to count).";
            if (Defender is { } d)
                CombatButtons.Children.Add(CombatButton("Their Blocks", () => SwitchTo(d.Index, cover: true, $"{d.Name}: your blocks"), tip: "Turn the table to the defending player"));
            Button? dmg = null;
            dmg = CombatButton("Combat Damage", () =>
            {
                if (!blocksDue) { _game.CombatDamage(); return; }
                // No blocks yet, and they have creatures that could: ask first.
                var m = new ContextMenu { PlacementTarget = dmg, Placement = PlacementMode.Top };
                m.Items.Add(new MenuItem { Header = $"{Defender!.Name} hasn't blocked yet.", IsEnabled = false });
                m.Items.Add(Item("Their Blocks", () => SwitchTo(Defender!.Index, cover: true, $"{Defender!.Name}: your blocks")));
                m.Items.Add(Item("Deal Damage Anyway (no blocks)", () => _game.CombatDamage()));
                m.IsOpen = true;
            });
            CombatButtons.Children.Add(dmg);
        }

        private Button CombatButton(string text, Action act, bool enabled = true, string tip = "")
        {
            var b = new Button { Content = text, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(8, 0, 0, 0), IsEnabled = enabled };
            if (tip.Length > 0) b.ToolTip = tip;
            b.Click += (_, _) => act();
            return b;
        }

        /// <summary>The defending player's planeswalkers and battles: what an attacker can attack instead of the player.</summary>
        private List<GameCard> AttackableWalkers() =>
            Defender?.Battlefield.Where(o => o.MergedInto == 0 && o.AttachedTo == 0 &&
                                             (o.FaceType(o.BackUp ? 1 : 0).Contains("Planeswalker", StringComparison.OrdinalIgnoreCase) ||
                                              o.FaceType(o.BackUp ? 1 : 0).Contains("Battle", StringComparison.OrdinalIgnoreCase))).ToList()
            ?? new List<GameCard>();

        /// <summary>A menu of what to attack: the player, or one of their planeswalkers (battles) with its loyalty.</summary>
        private void AttackMenu(FrameworkElement at, string header, Action<int> pick)
        {
            var m = new ContextMenu { PlacementTarget = at.IsVisible ? at : null, Placement = at.IsVisible ? PlacementMode.Bottom : PlacementMode.MousePoint };
            m.Items.Add(new MenuItem { Header = header, IsEnabled = false });
            m.Items.Add(Item(Defender!.Name, () => pick(0)));
            foreach (var w in AttackableWalkers())
            {
                var pw = w;
                string left = pw.Counters.TryGetValue("Loyalty", out int l) ? $" (loyalty {l})" : pw.Counters.TryGetValue("Defense", out int d) ? $" (defense {d})" : "";
                m.Items.Add(Item(pw.ShownName + left, () => pick(pw.Id)));
            }
            m.IsOpen = true;
        }

        private bool CanAttack(GameCard c) => c.IsCreatureNow && !c.Tapped && c.MergedInto == 0 && c.AttachedTo == 0;

        /// <summary>Why a creature can't attack by the rules now (summoning sick, defender), or null.</summary>
        private string? WhyNotAttack(GameCard c)
        {
            var kw = Keywords.For(c, Me, _game.Seats, _game.ActiveSeat);
            if (Keywords.IsSick(c, _game.Turn, kw)) return $"{c.ShownName} came under your control this turn (summoning sick) and has no haste";
            if (kw.Contains("Defender")) return $"{c.ShownName} has defender";
            return null;
        }

        /// <summary>Able to attack by the rules: what Attack with All picks.</summary>
        private bool ReadyToAttack(GameCard c) => CanAttack(c) && WhyNotAttack(c) == null;

        /// <summary>Pick one attacker; one that can't attack by the rules asks first (your call).</summary>
        private void PickAttacker(GameCard c, int target)
        {
            if (WhyNotAttack(c) is { } why &&
                MessageBox.Show(this, $"{why}.\n\nAttack with it anyway?", "Attack", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            _attackPick[c.Id] = target;
            Render();
        }

        /// <summary>A creature's combat buttons on its action bar: Attack (picking attackers) or Block… (the defending player's).</summary>
        private void AddCombatButtons(StackPanel row, GameCard c)
        {
            if (_game.Phase != Phase.Combat || !c.IsCreatureNow || c.MergedInto != 0) return;
            if (MyTurn && !_game.InCombat && CanAttack(c))
            {
                bool picked = _attackPick.ContainsKey(c.Id);
                bool walkers = AttackableWalkers().Count > 0;
                if (picked)
                    row.Children.Add(BarButton("Don't Attack", () => { _attackPick.Remove(c.Id); Render(); }, "Take it out of the attack"));
                if (!walkers)
                {
                    if (!picked) row.Children.Add(BarButton("Attack", () => PickAttacker(c, 0), "It attacks the defending player"));
                }
                else
                {
                    // They control a planeswalker (or battle): the player or it.
                    var at = BarButton(picked ? "Attack Instead…" : "Attack…", () => { }, $"Attack {Defender!.Name} or one of their planeswalkers");
                    at.Click += (_, _) => AttackMenu(at, $"{c.ShownName} attacks:", target => PickAttacker(c, target));
                    row.Children.Add(at);
                }
            }
            // An attacker blocked by two or more: which blocker takes its damage first.
            if (MyTurn && c.Attacking && _game.Seats.SelectMany(s => s.Battlefield).Count(b => b.Blocking == c.Id) > 1)
            {
                var order = BarButton("Damage Order…", () => { }, "Which blocker takes its damage first");
                order.Click += (_, _) =>
                {
                    var m = new ContextMenu { PlacementTarget = order.IsVisible ? order : null, Placement = order.IsVisible ? PlacementMode.Bottom : PlacementMode.MousePoint };
                    m.Items.Add(new MenuItem { Header = $"{c.ShownName} deals damage in this order (click one to put it first):", IsEnabled = false });
                    foreach (var b in _game.Seats.SelectMany(s => s.Battlefield).Where(b => b.Blocking == c.Id).OrderBy(b => b.BlockOrder).ToList())
                    {
                        var blocker = b;
                        m.Items.Add(Item($"{blocker.ShownName}  {blocker.PowerNow}/{blocker.ToughnessNow}", () => _game.FirstInDamageOrder(blocker)));
                    }
                    m.IsOpen = true;
                };
                row.Children.Add(order);
            }
            if (!MyTurn && _game.InCombat && !_game.CombatDealt && !c.Tapped)
            {
                var block = BarButton(c.Blocking != 0 ? "Blocking…" : "Block…", () => { }, "Choose the attacker it blocks");
                block.Click += (_, _) =>
                {
                    var m = new ContextMenu { PlacementTarget = block.IsVisible ? block : null, Placement = block.IsVisible ? PlacementMode.Bottom : PlacementMode.MousePoint };
                    foreach (var a in _game.Seats.SelectMany(s => s.Battlefield.Where(o => o.Attacking)))
                    {
                        var attacker = a;
                        var mi = Item($"{attacker.ShownName}  {attacker.PowerNow}/{attacker.ToughnessNow}", () => _game.Block(c, attacker));
                        mi.IsChecked = c.Blocking == attacker.Id;
                        m.Items.Add(mi);
                    }
                    if (c.Blocking != 0) m.Items.Add(Item("Don't Block", () => _game.Block(c, null)));
                    m.IsOpen = true;
                };
                row.Children.Add(block);
            }
        }

        /// <summary>
        /// Two players: someone has lost (0 life, 10 poison, 21 commander damage, an empty library). The bar says who and why,
        /// with Play Again, Undo (the last move) or Keep Playing (put away until something new is lost).
        /// </summary>
        private void RenderGameOver()
        {
            GameOverBar.Visibility = Visibility.Collapsed;
            GameOverButtons.Children.Clear();
            if (_game.Seats.Count < 2) return;
            var losers = _game.Losers();
            string key = string.Join("|", losers.Select(l => $"{l.Seat.Index}:{l.Why}"));
            if (losers.Count == 0) { _gameOverSeen = ""; return; }
            if (key == _gameOverSeen) return;
            var winners = _game.Seats.Where(s => losers.All(l => l.Seat.Index != s.Index)).ToList();
            GameOverTitle.Text = winners.Count == 1 ? $"{winners[0].Name} {(winners[0].IsYou ? "win" : "wins")}!" : "It's a draw: everyone lost.";
            GameOverInfo.Text = string.Join("  ·  ", losers.Select(l => $"{l.Seat.Name} lost: {l.Why}."));
            GameOverBar.Visibility = Visibility.Visible;
            _lastLoser = losers.Count == 1 ? losers[0].Seat.Index : -1;          // "the player who lost the last game" goes first, if chosen
            GameOverButtons.Children.Add(CombatButton("Play Again", () => StartOver(_oppDeck), tip: "A new game against the same deck"));
            GameOverButtons.Children.Add(CombatButton("Undo", UndoMove, tip: _game.CanUndo ? $"Undo: {_game.UndoWhat}" : "Nothing to undo", enabled: _game.CanUndo));
            GameOverButtons.Children.Add(CombatButton("Keep Playing", () => { _gameOverSeen = key; RenderGameOver(); }, tip: "Put this away (it's your call)"));
        }

        /// <summary>The combat mark on a card: picked to attack, attacking (and what), blocking (what).</summary>
        private string CombatMark(GameCard c)
        {
            if (c.Attacking)
                return c.AttackTarget > 0 && _game.FindAny(c.AttackTarget) is { } t ? $"ATTACKING {t.ShownName.ToUpperInvariant()}" : "ATTACKING";
            if (c.Blocking != 0) return _game.FindAny(c.Blocking) is { } a ? $"BLOCKING {a.ShownName.ToUpperInvariant()}" : "BLOCKING";
            if (_attackPick.TryGetValue(c.Id, out int target))
                return target > 0 && _game.FindAny(target) is { } w ? $"WILL ATTACK {w.ShownName.ToUpperInvariant()}" : "WILL ATTACK";
            return "";
        }
    }
}
