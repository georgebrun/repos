using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BreakersOfE.Playtest;
using BreakersOfE.Services;

namespace BreakersOfE.Views.Playtest
{
    // The turn and its helpers: the steps of the turn (phase bar, Next Step),
    // "at the beginning of …" reminders, the stack, counters on you, damage
    // on creatures, combo alerts, and keeping a game to carry on later.
    // Part of PlaytestWindow (same class).
    public partial class PlaytestWindow
    {
        // ── The steps of the turn ────────────────────────────────────────
        private void RenderPhaseBar()
        {
            PhaseBar.Children.Clear();
            foreach (Phase p in Enum.GetValues(typeof(Phase)))
            {
                bool now = p == _game.Phase;
                var chip = new Border
                {
                    Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 4, 0), CornerRadius = new CornerRadius(6),
                    Cursor = Cursors.Hand,
                    Background = now ? new SolidColorBrush(Color.FromRgb(0x2F, 0x6F, 0xDE)) : new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)),
                    ToolTip = now ? $"Now: {Game.PhaseName(p)}" : $"Go to {Game.PhaseName(p)}" + (p <= _game.Phase ? " (next turn)" : ""),
                    Child = new TextBlock
                    {
                        Text = Game.PhaseName(p), FontWeight = now ? FontWeights.SemiBold : FontWeights.Normal,
                        Foreground = now ? Brushes.White : (Brush)FindResource("TextFillColorSecondaryBrush"),
                    },
                };
                var target = p;
                chip.MouseLeftButtonUp += (_, _) => GoToPhase(target);
                PhaseBar.Children.Add(chip);
            }
        }

        private void BtnNextStep_Click(object sender, RoutedEventArgs e) => NextStep();

        /// <summary>P / Next Step: on to the next step (leaving the end step is the cleanup: hand size first).</summary>
        private void NextStep()
        {
            EnsureActiveView();
            if (!Me.Kept) _game.Keep(Me);
            void Go()
            {
                _game.NextStep(Me, S.DrawOnNewTurn);
                ShowReminders();
            }
            if (_game.Phase == Phase.End) AfterCleanup(Go); else Go();
        }

        /// <summary>A step clicked on the phase bar: forward to it (through the next turn when it's behind).</summary>
        private void GoToPhase(Phase target)
        {
            if (target == _game.Phase) return;
            EnsureActiveView();
            if (!Me.Kept) _game.Keep(Me);
            void Go()
            {
                _game.GoTo(Me, target, S.DrawOnNewTurn);
                ShowReminders();
            }
            if (target < _game.Phase) AfterCleanup(Go); else Go();       // behind: crosses the end of the turn
        }

        // ── Reminders ────────────────────────────────────────────────────
        private List<Reminder> _reminders = new();
        /// <summary>Triggers raised since the step last changed: they stay when the step's own reminders come up.</summary>
        private readonly List<Reminder> _raisedLately = new();

        /// <summary>The "at the beginning of …" lines for the steps just entered (reminders only: your call).</summary>
        private void ShowReminders()
        {
            if (_game.SuspendReady.Count > 0) Dispatcher.BeginInvoke(new Action(AskSuspended), System.Windows.Threading.DispatcherPriority.Background);
            if (_game.EndStepDue.Count > 0) Dispatcher.BeginInvoke(new Action(AskEndStep), System.Windows.Threading.DispatcherPriority.Background);
            var raised = _reminders.Where(r => _raisedLately.Contains(r)).ToList();   // a trigger as the turn changed (Sheoldred as you draw): not put away
            _raisedLately.Clear();
            _reminders = S.ShowReminders ? Reminders.For(_game.Seats, _game.LastPassedBy) : new List<Reminder>();
            // The upkeep's triggers are asked in the upkeep window (one at a time), not in the reminder bar.
            if (_game.UpkeepDue.Count > 0)
            {
                var asked = _game.UpkeepDue.Select(u => u.CardId).ToHashSet();
                _reminders.RemoveAll(r => r.Phase == Phase.Upkeep && asked.Contains(r.Card.Id));
                Dispatcher.BeginInvoke(new Action(AskUpkeep), System.Windows.Threading.DispatcherPriority.Background);
            }
            foreach (var r in _reminders)
                _game.Note($"Reminder ({Game.PhaseName(r.Phase)}): {r.Card.ShownName}: {r.Text}");
            _reminders.AddRange(raised);                                  // already in the log
            RenderReminders();
        }

        /// <summary>
        /// Suspend: the last time counter came off in the upkeep. Each card asks: cast it now without paying its mana cost
        /// (onto the stack, resolved as usual), or leave it in exile.
        /// </summary>
        private void AskSuspended()
        {
            var ready = _game.SuspendReady.ToList();
            _game.SuspendReady.Clear();
            foreach (var id in ready)
            {
                if (_game.FindAny(id) is not { } c || _game.Seats[c.Seat].ZoneOf(c) != Zone.Exile) continue;
                bool creature = c.Card.TypeLine.Contains("Creature", StringComparison.OrdinalIgnoreCase);
                // You must cast it if you can (any X is 0). Only when it can't be cast (no legal target) does it stay, no longer suspended.
                var r = MessageBox.Show(this,
                    $"Suspend: the last time counter came off {c.ShownName}. It's cast now, without paying its mana cost" +
                    (creature ? " (a creature cast this way has haste)" : "") + "; any X is 0.\n\n" +
                    "OK: cast it (it goes on the stack; resolve it as usual).\nCancel: only if it can't be cast (no legal target): it stays in exile, no longer suspended.",
                    $"Suspend — casting {c.ShownName}", MessageBoxButton.OKCancel, MessageBoxImage.Information);
                if (r != MessageBoxResult.OK) { _game.Note($"{c.ShownName} couldn't be cast: it stays in exile, no longer suspended."); continue; }
                _game.Move(c, Zone.Stack);
                if (creature && _game.FindAny(c.Id) is { } cast && !cast.TempKeywords.Contains("Haste")) cast.TempKeywords.Add("Haste");
            }
            Render();
        }

        /// <summary>
        /// The upkeep window: each thing the upkeep asks, in order. A cost (Pact of Negation, cumulative upkeep, Krosan Cloudscraper):
        /// Pay… opens the pay window, Don't pay loses the game or sacrifices the card. "At the beginning of your upkeep, …": OK does it
        /// (Do it / Skip when it's a may; what the table can't read is yours to do). Rebound: cast it free, or leave it in exile.
        /// </summary>
        private void AskUpkeep()
        {
            var due = _game.UpkeepDue.ToList();
            _game.UpkeepDue.Clear();
            _upkeepAfterUndo = null;
            for (int index = 0; index < due.Count; index++)
            {
                var item = due[index];
                var card = item.CardId != 0 ? _game.FindAny(item.CardId) : null;
                var seat = _game.Seats[item.Seat];
                ImageSource? pic = card != null ? Picture(card) : null;
                Render();
                switch (item.Kind)
                {
                    case "lose":
                    case "sacrifice":
                    {
                        if (item.Kind == "sacrifice" && (card == null || _game.Seats[card.Seat].ZoneOf(card) != Zone.Battlefield)) break;
                        string consequence = item.Kind == "lose" ? "lose the game" : $"sacrifice {item.Source}";
                        bool paid = false;
                        while (!paid)
                        {
                            var w = new UpkeepWindow(this, item.Source, item.Text, pic,
                                                     new[] { item.Cost.Length > 0 ? $"Pay {item.Cost}…" : "I paid it", $"Don't pay ({consequence})" }, must: true);
                            w.ShowDialog();
                            if (w.Answer != 0) break;
                            if (item.Cost.Length == 0 || seat.Index != Me.Index) { _game.Note($"{item.Source}: paid."); paid = true; break; }
                            var (sources, unusable) = PaySources(null);
                            var pay = new ManaPayDialog(this, card ?? new GameCard { Id = -1, Card = new Models.DeckCard { Name = item.Source } }, false, 0,
                                                        new Dictionary<string, int>(Me.Mana), sources, item.Cost, "Upkeep", unusable: unusable);
                            pay.ShowDialog();
                            if (pay.Result == ManaPayDialog.Outcome.Cancel) continue;              // back to the question
                            if (pay.Result == ManaPayDialog.Outcome.Skip) { _game.Note($"{item.Source}: {item.Cost} paid by hand."); paid = true; break; }
                            paid = _game.PayMana(Me, item.Cost, pay.Taps, $"{item.Source}, upkeep");
                            if (!paid) _game.Undo();                                           // short: nothing spent, asked again
                        }
                        if (paid) break;
                        _game.UpkeepNotPaid(item);
                        if (_game.Seats[item.Seat].Lost)
                        {
                            // The game-over bar says who won. Undo takes it back, and this one and the rest are asked again.
                            _upkeepAfterUndo = due.Skip(index).ToList();
                            Render();
                            return;
                        }
                        break;
                    }
                    case "trigger":
                    {
                        if (card == null) break;
                        var rem = new Reminder(card, Phase.Upkeep, item.Text);
                        var doIt = Reminders.Doable(rem);
                        bool may = System.Text.RegularExpressions.Regex.IsMatch(item.Text, @",\s*you may\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        if (doIt == null)
                        {
                            new UpkeepWindow(this, item.Source, item.Text, pic, new[] { "OK" }, must: false,
                                             note: "The table can't do this one: it's yours to do.").ShowDialog();
                            _game.Note($"Upkeep: {item.Source}: {item.Text} (yours to do).");
                            break;
                        }
                        var tw = new UpkeepWindow(this, item.Source, item.Text, pic, may ? new[] { "Do it", "Skip" } : new[] { "OK" }, must: !may,
                                                  note: may ? "" : "It's a must: OK does it (Undo takes it back).");
                        tw.ShowDialog();
                        if (tw.Answer == 0 && _game.FindAny(card.Id) is { } live) UseAbility(live, doIt);
                        else _game.Note($"Upkeep: {item.Source}: skipped.");
                        break;
                    }
                    case "rebound":
                    {
                        if (card == null || _game.Seats[card.Seat].ZoneOf(card) != Zone.Exile) break;
                        var rw = new UpkeepWindow(this, item.Source, item.Text, pic, new[] { "Cast it (free)", "Leave it in exile" }, must: true,
                                                  note: "Rebound: cast from exile, it goes on the stack (resolve it as usual) and then to the graveyard. Left alone, it stays in exile.");
                        rw.ShowDialog();
                        if (rw.Answer == 0) _game.CastRebound(card);
                        else _game.Note($"{item.Source} stays in exile (not cast).");
                        break;
                    }
                }
            }
            _game.AfterUpkeep();                                              // answered: the draw, then the main phase
            Render();
        }

        /// <summary>The upkeep's questions still to ask when a "you lose the game" (Pact of Negation unpaid) is undone.</summary>
        private List<Game.UpkeepItem>? _upkeepAfterUndo;

        private bool _askingLegend;

        /// <summary>
        /// The legend rule: two or more legendary permanents with the same name under one player. That player keeps one (picked
        /// here); the rest go to the graveyard (a token is gone). A copy that "isn't legendary" isn't counted.
        /// </summary>
        private void AskLegendRule()
        {
            try
            {
                foreach (var group in _game.LegendClashes())
                {
                    var live = group.Select(o => _game.FindAny(o.Id)).Where(o => o != null).Select(o => o!).ToList();
                    if (live.Count < 2) continue;
                    var who = _game.Seats[live[0].Seat];
                    Render();
                    var dlg = new CardPickWindow(this, $"Legend rule: {live[0].ShownName}",
                        $"{(who.IsYou ? "You control" : who.Name + " controls")} {live.Count} legendary permanents named {live[0].ShownName}. Keep one; the others go to the graveyard (a token is gone).",
                        live, 1, 1, caption: o => o.ShownName + (o.IsToken ? " (token)" : ""));
                    if (dlg.ShowDialog() == true && dlg.Picked.Count > 0 && _game.FindAny(dlg.Picked[0]) is { } keep) _game.KeepLegend(keep);
                    else if (_game.FindAny(live[^1].Id) is { } newest) _game.KeepLegend(_game.FindAny(live[0].Id) ?? newest);   // it's a must: the first one stays
                }
            }
            finally { _askingLegend = false; }
            Render();
        }

        /// <summary>"At the beginning of the next end step, sacrifice it": asked now, Yes does it.</summary>
        private void AskEndStep()
        {
            var due = _game.EndStepDue.ToList();
            _game.EndStepDue.Clear();
            foreach (var (id, verb, source) in due)
            {
                if (_game.FindAny(id) is not { } c || _game.Seats[c.Seat].ZoneOf(c) != Zone.Battlefield) continue;
                string Verb = verb == "exile" ? "Exile" : verb == "destroy" ? "Destroy" : "Sacrifice";
                if (verb == "destroy" && Keywords.For(c, _game.Seats[c.Seat], _game.Seats, _game.ActiveSeat).Any(k => k.StartsWith("Indestructible")))
                { _game.Note($"End step: {source} would destroy {c.ShownName}, but it's indestructible."); continue; }
                // Not optional: the card says to (Undo takes it back if you must).
                MessageBox.Show(this, $"End step: {source} says to {verb} {c.ShownName} now.\n\nOK: {verb} it.",
                                $"End step — {Verb} {c.ShownName}", MessageBoxButton.OK, MessageBoxImage.Information);
                _game.Move(c, verb == "exile" ? Zone.Exile : Zone.Graveyard);
            }
            Render();
        }

        private void RenderReminders()
        {
            ReminderList.Children.Clear();
            ReminderBar.Visibility = _reminders.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var r in _reminders.ToList())
            {
                var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                var x = new Button { Content = "✕", Padding = new Thickness(6, 0, 6, 1), FontSize = 11, Margin = new Thickness(8, 0, 0, 0), ToolTip = "Put this one away", Focusable = false };
                var rem = r;
                x.Click += (_, _) => { _reminders.Remove(rem); RenderReminders(); };
                DockPanel.SetDock(x, Dock.Right);
                row.Children.Add(x);
                // One the table can carry out ("…, you may create Boo, a legendary 1/1 red Hamster"): Do it.
                if (Reminders.Doable(rem) is { } doIt)
                {
                    var go = new Button
                    {
                        Content = "▶ Do it", Padding = new Thickness(12, 2, 12, 3), FontSize = 12.5, FontWeight = FontWeights.Bold, Margin = new Thickness(8, 0, 0, 0),
                        ToolTip = doIt.EffectText, Focusable = false, Foreground = Brushes.White,
                        Background = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)), BorderBrush = Brushes.White, Cursor = Cursors.Hand,
                    };
                    go.Click += (_, _) =>
                    {
                        _reminders.Remove(rem);
                        RenderReminders();
                        if (_game.FindAny(rem.Card.Id) is not { } live) return;
                        if (live.Seat != Me.Index) SwitchTo(live.Seat, cover: false, "");   // the other player's card: done from their side
                        UseAbility(live, doIt);
                    };
                    DockPanel.SetDock(go, Dock.Right);
                    row.Children.Add(go);
                }
                var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White, Cursor = Cursors.Hand, FontSize = 12.5 };
                text.Inlines.Add(new System.Windows.Documents.Run($"{Game.PhaseName(r.Phase)} · {r.Card.ShownName}: ") { FontWeight = FontWeights.SemiBold });
                text.Inlines.Add(new System.Windows.Documents.Run(r.Text));
                text.ToolTip = "Click to select the card";
                text.MouseLeftButtonUp += (_, _) => Select(rem.Card.Id);
                row.Children.Add(text);
                ReminderList.Children.Add(row);
            }
        }

        private void RemindersDone_Click(object sender, RoutedEventArgs e)
        {
            _reminders.Clear();
            RenderReminders();
        }

        // ── The stack ────────────────────────────────────────────────────
        private void RenderStack()
        {
            StackCards.Children.Clear();
            var stack = _game.StackTopFirst();
            StackPanelBox.Visibility = stack.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            double w = PileW, h = PileH;
            for (int i = 0; i < stack.Count; i++)
            {
                var c = stack[i];
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
                var v = CardVisual(c, w, h);
                Hook(v, c, Zone.Stack);
                row.Children.Add(v);
                row.Children.Add(new TextBlock
                {
                    Text = (i == 0 ? "Resolves next:\n" : "") + (c.FaceDown ? "A face-down 2/2 spell" : c.ShownName), Foreground = Brushes.White, FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), MaxWidth = 170, TextWrapping = TextWrapping.Wrap,
                });
                StackCards.Children.Add(row);
            }
        }

        /// <summary>The top of the stack resolves (R): an instant or sorcery to the graveyard, anything else onto the battlefield.</summary>
        private void ResolveTop()
        {
            var top = _game.StackTopFirst().FirstOrDefault();
            if (top == null) return;
            ResolveCard(top);
        }

        private void ResolveTop_Click(object sender, RoutedEventArgs e) => ResolveTop();

        private void ResolveAll_Click(object sender, RoutedEventArgs e)
        {
            // One at a time: a spell that asks (its mode, its target) stops there, and so does anything that leaves the table waiting
            // for a click (a target, a discard); two "each opponent loses 1 life" triggers both go.
            for (int i = 0; i < 200 && _game.StackTopFirst().FirstOrDefault() is { } top; i++)
            {
                bool asks = !top.IsAbilityItem && AsksOnResolve(top);
                ResolveCard(top);
                if (asks || _pick != null || _pendingAbility != null || _discardDown > 0) return;
                if (_game.StackTopFirst().FirstOrDefault()?.Id == top.Id) return;      // it didn't leave the stack: don't go round again
            }
        }

        // ── Counters on you ──────────────────────────────────────────────
        private static readonly (string Kind, string Icon, string Tip)[] PlayerCounterKinds =
        {
            ("Poison", "☠", "Poison counters (ten loses the game)"),
            ("Energy", "⚡", "Energy counters"),
            ("Experience", "✦", "Experience counters"),
        };

        private void RenderPlayerCounters()
        {
            PlayerCounters.Children.Clear();
            foreach (var (kind, icon, tip) in PlayerCounterKinds)
            {
                int n = kind switch { "Poison" => Me.Poison, "Energy" => Me.Energy, _ => Me.Experience };
                var t = new TextBlock
                {
                    Text = $"{icon} {n}", FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(5, 1, 5, 1),
                    Foreground = kind == "Poison" && n >= 10 ? Brushes.OrangeRed : n > 0 ? Brushes.White : new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)),
                    Cursor = Cursors.Hand, ToolTip = $"{tip}: click +1, right-click −1",
                };
                var k = kind;
                t.MouseLeftButtonUp += (_, e) => { e.Handled = true; _game.ChangePlayerCounter(Me, k, 1); };
                t.MouseRightButtonUp += (_, e) => { e.Handled = true; _game.ChangePlayerCounter(Me, k, -1); };
                PlayerCounters.Children.Add(t);
            }
        }

        // ── Until end of turn (Giant Growth and the like) ────────────────
        private MenuItem PumpMenu(GameCard c)
        {
            string now = c.PowerMod != 0 || c.ToughnessMod != 0
                ? $" ({(c.PowerMod >= 0 ? "+" : "")}{c.PowerMod}/{(c.ToughnessMod >= 0 ? "+" : "")}{c.ToughnessMod})" : "";
            var mi = new MenuItem { Header = "Until End of Turn" + now };
            foreach (var (dp, dt) in new[] { (1, 1), (2, 2), (3, 3), (2, 0), (-1, -1), (-2, -2), (-3, -3) })
            {
                int pp = dp, tt = dt;
                var it = new MenuItem { Header = $"{(pp >= 0 ? "+" : "")}{pp}/{(tt >= 0 ? "+" : "")}{tt}" };
                it.Click += (_, _) => _game.Pump(c, pp, tt);
                mi.Items.Add(it);
            }
            var other = new MenuItem { Header = "Other…" };
            other.Click += (_, _) =>
            {
                string? s = BreakersOfE.Views.Dialogs.TextPromptDialog.Ask(this, "Until end of turn", "Power/toughness change, like +4/+0 or -2/-2:", "+1/+1");
                var g = System.Text.RegularExpressions.Regex.Match(s ?? "", @"^\s*([+-]?\d{1,3})\s*/\s*([+-]?\d{1,3})\s*$");
                if (g.Success) _game.Pump(c, int.Parse(g.Groups[1].Value), int.Parse(g.Groups[2].Value));
            };
            mi.Items.Add(other);
            if (now.Length > 0)
            {
                mi.Items.Add(new Separator());
                var clear = new MenuItem { Header = "Clear Changes" };
                clear.Click += (_, _) => _game.ClearPump(c);
                mi.Items.Add(clear);
            }
            return mi;
        }

        // ── Damage on a creature ─────────────────────────────────────────
        private MenuItem DamageMenu(GameCard c)
        {
            var mi = new MenuItem { Header = c.Damage > 0 ? $"Damage ({c.Damage})" : "Damage" };
            foreach (int n in new[] { 1, 2, 3, 5 })
            {
                int k = n;
                var it = new MenuItem { Header = $"Mark {k}" };
                it.Click += (_, _) => _game.MarkDamage(c, k);
                mi.Items.Add(it);
            }
            var other = new MenuItem { Header = "Mark Other…" };
            other.Click += (_, _) => { if (AskNumber("Mark damage", "How much damage?") is int k) _game.MarkDamage(c, k); };
            mi.Items.Add(other);
            if (c.Damage > 0)
            {
                mi.Items.Add(new Separator());
                var less = new MenuItem { Header = "Take 1 Off" };
                less.Click += (_, _) => _game.MarkDamage(c, -1);
                mi.Items.Add(less);
                var clear = new MenuItem { Header = "Clear Damage" };
                clear.Click += (_, _) => _game.MarkDamage(c, -c.Damage);
                mi.Items.Add(clear);
            }
            return mi;
        }

        // ── Combos ───────────────────────────────────────────────────────
        private Combo? _shownCombo;

        private void CheckCombos()
        {
            if (ComboFor(Me) is not { } watch || !S.ComboAlerts) return;
            var fresh = watch.Check(Me);
            foreach (var c in fresh)
                _game.Note($"Combo ready: {string.Join(" + ", c.Cards)}" + (c.Results.Count > 0 ? $" ({string.Join("; ", c.Results)})" : ""));
            if (fresh.Count == 0) return;
            _shownCombo = fresh[0];
            ComboText.Text = $"Combo ready: {string.Join(" + ", _shownCombo.Cards)}" +
                (_shownCombo.Results.Count > 0 ? $"\n{string.Join(" · ", _shownCombo.Results.Take(3))}" : "") +
                (fresh.Count > 1 ? $"\n(and {fresh.Count - 1} more: see the game log)" : "");
            ComboBanner.Visibility = Visibility.Visible;
        }

        private void ComboClose_Click(object sender, RoutedEventArgs e) => ComboBanner.Visibility = Visibility.Collapsed;

        private void ComboSteps_Click(object sender, RoutedEventArgs e)
        {
            var c = _shownCombo;
            if (c == null) return;
            string text = $"{string.Join(" + ", c.Cards)}\n\n" +
                          (c.Requires.Count > 0 ? "Also needs: " + string.Join("; ", c.Requires) + "\n\n" : "") +
                          (c.Prerequisites.Length > 0 ? "Before you start: " + c.Prerequisites + "\n\n" : "") +
                          (c.ManaNeeded.Length > 0 ? "Mana: " + c.ManaNeeded + "\n\n" : "") +
                          (c.Steps.Length > 0 ? "How it goes:\n" + c.Steps + "\n\n" : "") +
                          (c.Results.Count > 0 ? "Result: " + string.Join("; ", c.Results) + "\n\n" : "") +
                          "From Commander Spellbook. Open its page?";
            if (System.Windows.MessageBox.Show(this, text, "Combo", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(c.Url) { UseShellExecute = true }); }
                catch { /* no browser */ }
            }
        }

        // ── Keeping a game for later ─────────────────────────────────────
        /// <summary>When the table closes: keep an unfinished game for next time (⚙ Table can switch this off).</summary>
        private void KeepGameOnClose()
        {
            SaveTestLog();
            if (!S.KeepGames) return;
            if (_game.HasMoves) SavedGames.Save(_deck, _game);
        }

        /// <summary>
        /// Test log on: the game's whole log, saved as "Playtest Logs\{deck} {date time}.txt" in the data folder when the
        /// table closes (to send for checking). Quiet if it can't be written.
        /// </summary>
        private void SaveTestLog()
        {
            if (!S.TestLog || _game.Log.Count == 0) return;
            try
            {
                string folder = System.IO.Path.Combine(BreakersOfE.Services.AppFolderService.RootFolder, "Playtest Logs");
                System.IO.Directory.CreateDirectory(folder);
                string name = BreakersOfE.Services.AppFolderService.SafeFileName($"{_deck.Name} {DateTime.Now:yyyy-MM-dd HHmm}") + ".txt";
                System.IO.File.WriteAllLines(System.IO.Path.Combine(folder, name), _game.Log);
            }
            catch { /* the log is a help, not the game */ }
        }

        /// <summary>Opening the table: a game left last time? Carry on, or start fresh.</summary>
        private Game.State? OfferSavedGame()
        {
            if (!S.KeepGames) return null;
            var s = SavedGames.Load(_deck);
            if (s == null) return null;
            string when = s.Saved == default ? "" : $" ({s.Saved:g})";
            var r = System.Windows.MessageBox.Show(
                $"You left a game with {_deck.Name} on turn {s.Turn}, {Game.PhaseName(s.Phase)}{when}.\n\n" +
                "Yes: carry on where you left off.\nNo: start a new game (the old one is let go).",
                "Playtest", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r == MessageBoxResult.Yes) return s;
            SavedGames.Delete(_deck);
            return null;
        }
    }
}
