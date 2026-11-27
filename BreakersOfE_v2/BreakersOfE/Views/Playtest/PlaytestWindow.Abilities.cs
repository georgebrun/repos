using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using BreakersOfE.Models;
using BreakersOfE.Playtest;

namespace BreakersOfE.Views.Playtest
{
    // A card's activated abilities as buttons (the action bar) and a menu
    // (right-click): planeswalker loyalty, Equip, Cycling from the hand, and
    // "{cost}: effect" on anything. Each is a "you may": pressing it pays what
    // the table can pay and does what it can read (⚙ Table: or just reminds
    // you, or is off). Part of PlaytestWindow (same class).
    public partial class PlaytestWindow
    {
        /// <summary>An ability waiting for its target to be clicked, with its X.</summary>
        private (Ability Ability, int X, List<int> Paid)? _pendingAbility;

        /// <summary>Two targets (fights): the first one clicked (yours), while the second is picked.</summary>
        private int _firstTarget;

        /// <summary>Several targets being picked ("divided as you choose", "each of up to two targets", "Tap two target creatures"): the ones so far, with their share of the damage.</summary>
        private List<(int Target, int Amount)>? _spread;
        private int _spreadMax, _spreadLeft;
        private bool _spreadDivided, _spreadPlayers;

        /// <summary>The abilities shown for a card where it is: the battlefield's, the hand's (cycling, channel) or the graveyard's.</summary>
        private List<Ability> AbilitiesHere(GameCard c)
        {
            if (S.UseAbilities == AbilityUse.Off) return new List<Ability>();
            var zone = Me.ZoneOf(c);
            return zone is Zone.Battlefield or Zone.Hand or Zone.Graveyard
                ? Abilities.Of(c).Where(a => a.From == zone).ToList()
                : new List<Ability>();
        }

        private string AbilityTip(GameCard c, Ability a)
        {
            string text = a.Text.Replace("~", c.ShownName);
            string how = S.UseAbilities == AbilityUse.Remind ? "Logs it for you to do."
                : a.Understood ? "The table does all of it."
                : a.PartlyUnderstood ? "The table does what it can read; the log tells you the rest."
                : "The table pays what it can; the log tells you what to do.";
            string extra = a.Kind == AbilityKind.Loyalty && c.LoyaltyUsedTurn == _game.Turn ? "\nAlready used a loyalty ability this turn." : "";
            if (a.Tap && Keywords.IsSick(c, _game.Turn, Keywords.For(c, _game.Seats[c.Seat], _game.Seats, _game.ActiveSeat))) extra += "\nSummoning sick: {T} abilities wait until your next turn.";
            if (a.Timing.Length > 0) extra += "\n" + a.Timing;
            return $"{text}\n\n{how}{extra}";
        }

        /// <summary>The ability buttons for the action bar: up to three, then "Abilities ▾" with the rest.</summary>
        private void AddAbilityButtons(StackPanel row, GameCard c)
        {
            var list = AbilitiesHere(c);
            if (list.Count == 0) return;
            int shown = list.Count <= 3 ? list.Count : 2;
            foreach (var a in list.Take(shown))
            {
                var ab = a;
                row.Children.Add(BarButton(ab.Label, () => UseAbility(c, ab), AbilityTip(c, ab)));
            }
            if (list.Count > shown)
            {
                Button? more = null;
                more = BarButton($"Abilities ({list.Count - shown}) ▾", () =>
                {
                    var m = new ContextMenu();
                    foreach (var a in list.Skip(shown))
                    {
                        var ab = a;
                        var it = new MenuItem { Header = ab.Label, ToolTip = AbilityTip(c, ab) };
                        it.Click += (_, _) => UseAbility(c, ab);
                        m.Items.Add(it);
                    }
                    m.PlacementTarget = more;
                    m.Placement = PlacementMode.Bottom;
                    m.IsOpen = true;
                }, "More of its abilities");
                row.Children.Add(more);
            }
        }

        /// <summary>"Abilities" in a card's right-click menu (null when it has none here).</summary>
        private MenuItem? AbilitiesMenu(GameCard c)
        {
            var list = AbilitiesHere(c);
            if (list.Count == 0) return null;
            var mi = new MenuItem { Header = S.UseAbilities == AbilityUse.Remind ? "Abilities (remind me)" : "Abilities" };
            foreach (var a in list)
            {
                var ab = a;
                var it = new MenuItem { Header = ab.Label, ToolTip = AbilityTip(c, ab) };
                it.Click += (_, _) => UseAbility(c, ab);
                mi.Items.Add(it);
            }
            return mi;
        }

        /// <summary>
        /// The kicker cost, paid as the spell resolves: mana through the pay window (the lands you tick), or a sacrifice
        /// added to the spell's picks (the spell to go on with). Null when you cancel.
        /// </summary>
        private Ability? PayKicker(GameCard c, Ability a, string cost)
        {
            var sac = System.Text.RegularExpressions.Regex.Match(cost, @"^Sacrifice (a|an|one|two|three|four|\d+) (.+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (sac.Success)
            {
                int count = Abilities.Number(sac.Groups[1].Value) ?? 1;
                string filter = System.Text.RegularExpressions.Regex.Replace(sac.Groups[2].Value, @"s\b", "");     // "two lands" → land; "artifact or creature"
                var copy = new Ability { Kind = a.Kind, From = a.From, Text = a.Text, CostText = a.CostText, EffectText = a.EffectText, Word = a.Word, ManaCost = a.ManaCost, Timing = a.Timing };
                copy.Effects.AddRange(a.Effects);
                copy.Choices.AddRange(a.Choices);
                copy.Choices.Add(new CostChoice(ChoiceKind.Sacrifice, Math.Max(1, count), filter, Text: "Kicker — " + cost));
                copy.OtherCosts.AddRange(a.OtherCosts);
                return copy;
            }
            if (cost.StartsWith("{"))
            {
                var sources = Me.Battlefield
                    .Where(o => !o.Tapped && o.MergedInto == 0 && !(o.IsCreatureNow && Keywords.IsSick(o, _game.Turn, Keywords.For(o, Me, _game.Seats, _game.ActiveSeat))))
                    .Select(o => (Card: o, Options: Mana(o)))
                    .Where(t => t.Options.Count > 0)
                    .Select(t => (t.Card, t.Options, Makes: t.Options.Select(op => ManaPayment.Makes(t.Card, op, Me, _game.Seats)).ToArray()))
                    .ToList();
                var dlg = new ManaPayDialog(this, c, false, 0, new Dictionary<string, int>(Me.Mana), sources, cost, "Pay the kicker");
                dlg.ShowDialog();
                if (dlg.Result == ManaPayDialog.Outcome.Cancel) return null;
                if (dlg.Result == ManaPayDialog.Outcome.Pay) _game.PayForSpell(Me, c, dlg.Cost, dlg.Taps);
                return a;
            }
            _game.Note($"{c.ShownName}: kicker — {cost} (yours to pay).");
            return a;
        }

        /// <summary>Another player's discard ("Target player discards two cards"): their hand in a menu, one card at a time.</summary>
        private void PickDiscards(GameCard source, Seat who, int left)
        {
            if (left <= 0) return;
            if (who.Hand.Count == 0) { _game.Note($"{who.Name}'s hand is empty: nothing to discard."); return; }
            var m = new ContextMenu { Placement = PlacementMode.MousePoint };
            m.Items.Add(new MenuItem { Header = $"{source.ShownName}: {who.Name} discards {(left == 1 ? "one more card" : $"{left} more cards")}", IsEnabled = false });
            foreach (var h in who.Hand.ToList())
            {
                var pick = h;
                var mi = new MenuItem { Header = pick.ShownName };
                mi.MouseEnter += (_, _) => ShowInPanel(pick);
                mi.Click += (_, _) =>
                {
                    _game.Move(pick, Zone.Graveyard);
                    Render();
                    PickDiscards(source, who, left - 1);
                };
                m.Items.Add(mi);
            }
            m.IsOpen = true;
        }

        /// <summary>Press an ability: X first, then the cards it costs (what to sacrifice, tap, exile …), then its target, then it's done as one move.</summary>
        private void UseAbility(GameCard c, Ability a)
        {
            if (S.UseAbilities == AbilityUse.Remind) { _game.Remind(Me, c, a); return; }
            // "Activate only if …" not met now: say so first (activating it anyway is your call).
            if (_game.NotMet(Me, c, a) is { } why &&
                System.Windows.MessageBox.Show(this, $"{c.ShownName}: {why}\n\nActivate it anyway?", "Activate Only If",
                                               MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            // Kicker: "If ~ was kicked, …" reads differently when it was, so ask (paying the kicker cost is yours).
            _game.Kicked = false;
            if (a.AsksKicked)
            {
                var kickCost = System.Text.RegularExpressions.Regex.Match(c.Card.OracleText ?? "", @"\bKicker(?:—| )([^\n(]+)");
                var r = System.Windows.MessageBox.Show(this,
                    $"{c.ShownName}: was it kicked{(kickCost.Success ? $" (kicker {kickCost.Groups[1].Value.Trim()})" : "")}?\n\nYes: kicked (you pay the kicker next: tick the lands, or pick what to sacrifice).\nNo: not kicked.",
                    "Kicker", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (r == MessageBoxResult.Cancel) return;
                _game.Kicked = r == MessageBoxResult.Yes;
                // Kicked: pay the kicker now. Mana ("{5}") from lands you pick; "Sacrifice two lands" picked like a sacrifice cost.
                if (_game.Kicked && kickCost.Success)
                {
                    if (PayKicker(c, a, kickCost.Groups[1].Value.Trim().TrimEnd('.')) is not { } withKicker) return;
                    a = withKicker;
                }
            }
            int x = 0;
            if (a.HasX && c.ChosenX > 0 && a.Kind == AbilityKind.Spell)
            {
                x = c.ChosenX;                                                    // given in the pay window as it was cast
                c.ChosenX = 0;
            }
            else if (a.HasX)
            {
                string? s = BreakersOfE.Views.Dialogs.TextPromptDialog.Ask(this, c.ShownName, "What's X?", "1");
                if (s == null || !int.TryParse(s.Trim(), out x) || x < 0) return;
                x = Math.Min(x, 200);
            }
            // "Discard X cards", "Sacrifice X creatures": as many as X.
            for (int i = a.Choices.Count - 1; i >= 0; i--)
                if (a.Choices[i].PerX)
                {
                    if (x <= 0) a.Choices.RemoveAt(i);
                    else a.Choices[i] = a.Choices[i] with { Count = x };
                }
            ChooseCosts(c, a, 0, new List<int>(), paid => AfterCosts(c, a, x, paid));
        }

        private void AfterCosts(GameCard c, Ability a, int x, List<int> paid)
        {
            if (a.Spread is { } sp) { StartSpread(c, a, x, paid, sp); return; }
            if (a.NeedsTwoTargets) { _firstTarget = 0; PickAbilityTarget(c, a, x, paid); return; }
            if (a.NeedsPlayer && !a.NeedsTarget)
            {
                var pm = new ContextMenu { Placement = PlacementMode.MousePoint };
                pm.Items.Add(new MenuItem { Header = $"{c.ShownName}: which player?", IsEnabled = false });
                pm.Items.Add(Item("You", () => RunAbility(c, a, -1, x, paid)));
                pm.Items.Add(Item(Opp is { } other ? other.Name : "An opponent", () => RunAbility(c, a, -2, x, paid)));
                pm.IsOpen = true;
                return;
            }
            if (!a.NeedsTarget) { RunAbility(c, a, 0, x, paid); return; }
            if (a.Effects.Any(e => e.On == EffectOn.AnyTarget))
            {
                var m = new ContextMenu { Placement = PlacementMode.MousePoint };
                m.Items.Add(new MenuItem { Header = $"{c.ShownName}: the target", IsEnabled = false });
                m.Items.Add(Item("A creature or planeswalker (click it)…", () => PickAbilityTarget(c, a, x, paid)));
                m.Items.Add(Item("You", () => RunAbility(c, a, -1, x, paid)));
                m.Items.Add(Item("An opponent", () => RunAbility(c, a, -2, x, paid)));
                m.IsOpen = true;
                return;
            }
            PickAbilityTarget(c, a, x, paid);
        }

        /// <summary>Where a revealed card ended up: "→ onto the battlefield", "→ bottom of the library" …</summary>
        private string WhereNow(int id)
        {
            if (_game.FindAny(id) is not { } o) return "";
            var seat = _game.Seats[o.Seat];
            return seat.ZoneOf(o) switch
            {
                Zone.Battlefield => "→ going onto the battlefield",
                Zone.Hand => "→ going into the hand",
                Zone.Exile => "→ going into exile",
                Zone.Graveyard => "→ going into the graveyard",
                Zone.Library => seat.Library.FindIndex(l => l.Id == o.Id) is int at && at >= 0 && at < seat.Library.Count / 2 ? "→ stays on top of the library" : "→ going to the bottom of the library",
                var z => "→ " + z.ToString().ToLowerInvariant(),
            };
        }

        /// <summary>
        /// Resolve a card on the stack: an instant or sorcery does what it says
        /// (its mode asked first, then its extra costs, X and target), as one
        /// move; anything else (and a spell the table can't read) resolves as before.
        /// </summary>
        private void ResolveCard(GameCard c)
        {
            var (x, y) = SpotFor(c);
            if (!c.IsInstantOrSorceryNow || S.UseAbilities == AbilityUse.Off || c.PendingTarget != 0) { _game.Resolve(c, x, y); return; }
            var spells = Abilities.ReadSpell(c.ShownText, c.ShownName);
            if (spells.Count == 0 || spells.All(s => !s.PartlyUnderstood))
            {
                _game.Resolve(c, x, y);
                if (spells.Count > 0) _game.Note($"For you to do: {c.ShownText.Replace("\n", " ")}");
                return;
            }
            if (S.UseAbilities == AbilityUse.Remind)
            {
                _game.Resolve(c, x, y);
                _game.Note($"{c.ShownName}: {c.ShownText.Replace("\n", " ")}");
                return;
            }
            if (spells.Count == 1) { UseAbility(c, spells[0]); return; }
            if (spells[0].ChooseCount > 1) { ChooseModes(c, spells, x, y); return; }
            var m = new ContextMenu { Placement = PlacementMode.MousePoint };
            m.Items.Add(new MenuItem { Header = $"{c.ShownName}: choose one", IsEnabled = false });
            foreach (var mode in spells)
            {
                var pick = mode;
                var mi = new MenuItem { Header = pick.Label, ToolTip = AbilityTip(c, pick) };
                mi.Click += (_, _) => UseAbility(c, pick);
                m.Items.Add(mi);
            }
            m.Items.Add(new Separator());
            m.Items.Add(Item("Just resolve it (I'll do the rest)", () => _game.Resolve(c, x, y)));
            m.IsOpen = true;
        }

        /// <summary>"Choose two" / "Choose three" / "one or more": tick the modes (the menu stays open), then resolve them together.</summary>
        private void ChooseModes(GameCard c, List<Ability> modes, double x, double y)
        {
            int most = modes[0].ChooseCount;
            var picked = new List<Ability>();
            var m = new ContextMenu { Placement = PlacementMode.MousePoint, StaysOpen = true };
            var go = new MenuItem { Header = "Resolve with the ticked modes", IsEnabled = false, FontWeight = FontWeights.SemiBold };
            m.Items.Add(new MenuItem
            {
                Header = most >= 99 ? $"{c.ShownName}: choose one or more" : $"{c.ShownName}: choose {most}", IsEnabled = false,
            });
            foreach (var mode in modes)
            {
                var pick = mode;
                var mi = new MenuItem { Header = pick.Label, ToolTip = AbilityTip(c, pick), IsCheckable = true, StaysOpenOnClick = true };
                mi.Click += (_, _) =>
                {
                    if (mi.IsChecked) picked.Add(pick); else picked.Remove(pick);
                    go.IsEnabled = picked.Count > 0 && picked.Count <= most;
                };
                m.Items.Add(mi);
            }
            m.Items.Add(new Separator());
            go.Click += (_, _) =>
            {
                m.IsOpen = false;
                var all = new Ability
                {
                    Kind = AbilityKind.Spell, From = Zone.Stack, Text = string.Join(" • ", picked.Select(p => p.Text)),
                    EffectText = string.Join(" ", picked.Select(p => p.EffectText)),
                };
                foreach (var p in picked) all.Effects.AddRange(p.Effects);
                all.Choices.AddRange(modes[0].Choices);
                all.OtherCosts.AddRange(modes[0].OtherCosts);
                UseAbility(c, all);
            };
            m.Items.Add(go);
            m.Items.Add(Item("Just resolve it (I'll do the rest)", () => { m.IsOpen = false; _game.Resolve(c, x, y); }));
            m.Items.Add(Item("Cancel", () => m.IsOpen = false));
            m.IsOpen = true;
        }

        /// <summary>
        /// A counterspell resolving: which spell on the stack it counters, then (for "unless its controller pays {3}")
        /// whether its controller pays: from their pool, another way, or not at all.
        /// </summary>
        private void OfferCounter(GameCard c, Game.AbilityFollowUp f)
        {
            var parts = f.What.Split('|', StringSplitOptions.RemoveEmptyEntries);
            string unless = parts.FirstOrDefault(p => p.StartsWith("unless:"))?["unless:".Length..] ?? "";
            string where = parts.FirstOrDefault(p => p is "exile" or "top" or "hand") ?? "";
            var spells = _game.StackTopFirst().Where(o => o.Id != c.Id).ToList();
            if (spells.Count == 0) { _game.Note($"{c.ShownName}: there's no spell on the stack to counter ({f.Text})."); return; }

            void Counter(GameCard spell)
            {
                if (unless.Length == 0) { _game.CounterSpell(spell, where); return; }
                var payer = _game.Seats[spell.Seat];
                bool covers = ManaPayment.Short(payer.Mana, unless) == 0;
                var pm = new ContextMenu { Placement = PlacementMode.MousePoint };
                pm.Items.Add(new MenuItem { Header = $"{payer.Name}: pay {unless}, or {spell.ShownName} is countered", IsEnabled = false });
                pm.Items.Add(Item(covers ? $"Pay {unless} from {(payer.IsYou ? "your" : payer.Name + "'s")} pool" : $"Pay {unless} from the pool (it has {payer.ManaText}: tap mana first)",
                                  () => _game.PayToKeep(payer, spell, unless), enabled: covers));
                pm.Items.Add(Item($"{payer.Name} paid another way: {spell.ShownName} stays", () => _game.Note($"{payer.Name} paid {unless}: {spell.ShownName} isn't countered.")));
                pm.Items.Add(Item($"Don't pay: counter {spell.ShownName}", () => _game.CounterSpell(spell, where)));
                pm.IsOpen = true;
            }

            if (spells.Count == 1) { Counter(spells[0]); return; }
            var m = new ContextMenu { Placement = PlacementMode.MousePoint };
            m.Items.Add(new MenuItem { Header = $"{c.ShownName}: counter which spell?", IsEnabled = false });
            foreach (var sp in spells)
            {
                var spell = sp;
                m.Items.Add(Item($"{spell.ShownName} ({(_game.Seats[spell.Seat].IsYou ? "yours" : _game.Seats[spell.Seat].Name + "'s")})", () => Counter(spell)));
            }
            m.Items.Add(new Separator());
            m.Items.Add(Item("None (I'll do it)", () => { }));
            m.IsOpen = true;
        }

        /// <summary>A spell the table would ask about as it resolves (so Resolve All stops there).</summary>
        private bool AsksOnResolve(GameCard c) =>
            c.IsInstantOrSorceryNow && S.UseAbilities == AbilityUse.Do && c.PendingTarget == 0 &&
            Abilities.ReadSpell(c.ShownText, c.ShownName).Any(s => s.PartlyUnderstood);

        /// <summary>The cards that could pay a choice: what's on the battlefield to sacrifice, tap or return; the graveyard to exile; the hand to discard.</summary>
        private List<GameCard> Candidates(GameCard c, CostChoice choice, List<int> taken)
        {
            IEnumerable<GameCard> pool = choice.Kind switch
            {
                ChoiceKind.ExileFromGraveyard => Me.Graveyard,
                ChoiceKind.Discard => Me.Hand,
                ChoiceKind.Tap => Me.Battlefield.Where(o => !o.Tapped && o.MergedInto == 0),
                ChoiceKind.RemoveCounter => Me.Battlefield.Where(o => o.MergedInto == 0 &&
                                                                 (choice.Counter.Length > 0 ? o.Counters.GetValueOrDefault(choice.Counter) > 0 : o.Counters.Count > 0)),
                _ => Me.Battlefield.Where(o => o.MergedInto == 0),
            };
            return pool.Where(o => !taken.Contains(o.Id) && (!choice.Other || o.Id != c.Id) &&
                                   !(choice.Kind is ChoiceKind.Discard or ChoiceKind.ExileFromGraveyard && o.Id == c.Id) &&
                                   Abilities.Fits(o, choice.Filter)).ToList();
        }

        /// <summary>Each choice in turn, one card at a time from a menu at the mouse; random discards are the table's. Then <paramref name="done"/>.</summary>
        private void ChooseCosts(GameCard c, Ability a, int index, List<int> paid, Action<List<int>> done)
        {
            int at = 0, need = 0;
            CostChoice? choice = null;
            foreach (var ch in a.Choices)
            {
                if (ch.Random || ch.Count >= 999) continue;
                int had = paid.Count - at;
                if (had < ch.Count) { choice = ch; need = ch.Count - Math.Max(0, had); break; }
                at += ch.Count;
            }
            if (choice == null) { done(paid); return; }
            var options = Candidates(c, choice, paid);
            if (options.Count < need)
            {
                var r = System.Windows.MessageBox.Show(this,
                    $"{c.ShownName}: \"{choice.Text.Replace("~", c.ShownName)}\" needs {need} more, and there {(options.Count == 1 ? "is" : "are")} {options.Count}.\n\n" +
                    "OK: go ahead and pay the rest yourself.\nCancel: don't activate it.",
                    "Playtest", MessageBoxButton.OKCancel, MessageBoxImage.Information);
                if (r != MessageBoxResult.OK) return;
                paid.AddRange(options.Select(o => o.Id));
                paid.AddRange(Enumerable.Repeat(0, need - options.Count));        // the rest: yours
                ChooseCosts(c, a, index + 1, paid, done);
                return;
            }
            string verb = choice.Kind switch
            {
                ChoiceKind.Sacrifice => "Sacrifice", ChoiceKind.Tap => "Tap", ChoiceKind.ExileFromGraveyard => "Exile",
                ChoiceKind.Discard => "Discard", ChoiceKind.ExileFromBattlefield => "Exile",
                ChoiceKind.RemoveCounter => "Remove a counter from", ChoiceKind.PutCounter => "Put a counter on", _ => "Return",
            };
            var m = new ContextMenu { Placement = PlacementMode.MousePoint };
            m.Items.Add(new MenuItem { Header = $"{c.ShownName}: {verb} {(need == 1 ? "one" : $"{need} more")} ({choice.Text.Replace("~", c.ShownName)})", IsEnabled = false });
            foreach (var o in options.Take(40))
            {
                var pick = o;
                var mi = new MenuItem { Header = pick.ShownName + (pick.Tapped ? " (tapped)" : "") + (pick.IsToken ? " (token)" : "") };
                mi.MouseEnter += (_, _) => ShowInPanel(pick);
                mi.Click += (_, _) => { paid.Add(pick.Id); ChooseCosts(c, a, index + 1, paid, done); };
                m.Items.Add(mi);
            }
            m.Items.Add(new Separator());
            m.Items.Add(Item("Cancel", () => { }));
            m.IsOpen = true;
        }

        // ── Several targets ──────────────────────────────────────────────
        /// <summary>Start picking several targets: up to the most it allows, damage divided as you say.</summary>
        /// <summary>What's being split: "damage", or "counters" ("Distribute two +1/+1 counters among…").</summary>
        private string _spreadWord = "damage";

        private void StartSpread(GameCard c, Ability a, int x, List<int> paid, Effect sp)
        {
            string[] parts = sp.What.Split(':');
            int most = parts.Length > 1 && int.TryParse(parts[1], out int k) ? k : 1;
            _spreadMax = most < 0 ? Math.Max(1, x) : most;                    // "Tap X target creatures"
            _spreadDivided = sp.What.StartsWith("divided:");
            _spreadWord = sp.Kind == EffectKind.Counters ? "counters" : "damage";
            _spreadLeft = _spreadDivided ? sp.Amount(x) : 0;
            _spreadPlayers = sp.On == EffectOn.AnyTarget;
            _spread = new List<(int Target, int Amount)>();
            _pendingAbility = (a, x, paid);
            if (_spreadDivided && _spreadLeft <= 0) { FinishSpread(c); return; }
            // "Untap up to six target lands", "Tap two target creatures": a window of the cards that fit, tick them, OK.
            if (sp.What.StartsWith("multi:") && !_spreadPlayers &&
                System.Text.RegularExpressions.Regex.Match(sp.Text, @"\btarget (.+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } tm)
            {
                string filter = Abilities.FilterFor(System.Text.RegularExpressions.Regex.Replace(tm.Groups[1].Value,
                    @"\s+(you control|you don't control|an opponent controls|your opponents control)$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
                bool mine = tm.Groups[1].Value.EndsWith("you control", StringComparison.OrdinalIgnoreCase) && !tm.Groups[1].Value.Contains("don't");
                var seats = mine ? new[] { Me } : _game.Seats.ToArray();
                var fits = seats.SelectMany(s2 => s2.Battlefield.Where(o => o.MergedInto == 0 && Abilities.Fits(o, filter))).ToList();
                // Untapping: the tapped ones first; tapping: the untapped ones first.
                fits = sp.Kind == EffectKind.Untap ? fits.OrderBy(o => o.Tapped ? 0 : 1).ToList()
                     : sp.Kind == EffectKind.Tap ? fits.OrderBy(o => o.Tapped ? 1 : 0).ToList() : fits;
                if (fits.Count > 0)
                {
                    bool upTo = sp.Text.Contains("up to", StringComparison.OrdinalIgnoreCase);
                    var dlg = new CardPickWindow(this, $"{c.ShownName}: pick the targets", sp.Text.Replace("~", c.ShownName) + ".",
                                                 fits, upTo ? 0 : Math.Min(_spreadMax, fits.Count), _spreadMax);
                    if (dlg.ShowDialog() != true) { _spread = null; _pendingAbility = null; Render(); return; }
                    foreach (var id in dlg.Picked) _spread!.Add((id, 1));
                    FinishSpread(c);
                    return;
                }
            }
            NextSpread(c);
        }

        /// <summary>The next target: a menu (a creature, you, an opponent, Done) when players count, else a click on the table.</summary>
        private void NextSpread(GameCard c)
        {
            if (!_spreadPlayers) { StartPick(c, PickKind.Ability); if (_pick == null) FinishSpread(c); return; }
            var m = new ContextMenu { Placement = PlacementMode.MousePoint };
            m.Items.Add(new MenuItem
            {
                Header = $"{c.ShownName}: target {_spread!.Count + 1}" + (_spreadMax < 99 ? $" of up to {_spreadMax}" : "") +
                         (_spreadDivided ? $" ({_spreadLeft} {_spreadWord} left)" : ""),
                IsEnabled = false,
            });
            m.Items.Add(Item("A creature or planeswalker (click it)…", () => StartPick(c, PickKind.Ability)));
            if (!_spread.Any(t => t.Target == -1)) m.Items.Add(Item("You", () => AddSpreadTarget(c, -1)));
            if (!_spread.Any(t => t.Target == -2)) m.Items.Add(Item(Opp is { } other ? other.Name : "An opponent", () => AddSpreadTarget(c, -2)));
            m.Items.Add(new Separator());
            m.Items.Add(Item("Done", () => FinishSpread(c), enabled: _spread.Count > 0));
            m.Items.Add(Item("Cancel", () => { _spread = null; _pendingAbility = null; Render(); }));
            m.IsOpen = true;
        }

        private string TargetName(int id) => id == -1 ? "you" : id == -2 ? (Opp?.Name ?? "an opponent") : _game.FindAny(id)?.ShownName ?? "that";

        /// <summary>One more target (with its share, when the damage is divided); the last one finishes.</summary>
        private void AddSpreadTarget(GameCard c, int id)
        {
            if (_spread == null) return;
            if (_spread.Any(t => t.Target == id)) { NextSpread(c); return; }             // each target once
            int amount = 0;
            if (_spreadDivided)
            {
                bool last = _spread.Count + 1 >= _spreadMax;
                string? s = BreakersOfE.Views.Dialogs.TextPromptDialog.Ask(this, c.ShownName,
                    $"How many of the {_spreadLeft} {_spreadWord} to {TargetName(id)}?", (last ? _spreadLeft : 1).ToString());
                if (s == null || !int.TryParse(s.Trim(), out amount) || amount <= 0) { NextSpread(c); return; }
                amount = Math.Min(amount, _spreadLeft);
                _spreadLeft -= amount;
            }
            _spread.Add((id, amount));
            if (_spread.Count >= _spreadMax || (_spreadDivided && _spreadLeft <= 0)) FinishSpread(c);
            else NextSpread(c);
        }

        /// <summary>Those are the targets: the damage left over (if any) goes to the last one, then it's done as one move.</summary>
        private void FinishSpread(GameCard c)
        {
            var list = _spread;
            var pa = _pendingAbility;
            _spread = null;
            _pendingAbility = null;
            _pick = null;
            if (list == null || pa is not { } p) { Render(); return; }
            if (_spreadDivided && _spreadLeft > 0 && list.Count > 0)
                list[^1] = (list[^1].Target, list[^1].Amount + _spreadLeft);
            int first = list.Select(t => t.Target).FirstOrDefault(t => t > 0);
            RunAbility(c, p.Ability, first, p.X, p.Paid, list);
        }

        private void PickAbilityTarget(GameCard c, Ability a, int x, List<int> paid)
        {
            _pendingAbility = (a, x, paid);
            StartPick(c, PickKind.Ability);
            if (_pick == null) _pendingAbility = null;                     // nothing to pick
        }

        /// <summary>Activate it, then do what's left: look at or search the library, discard, make a token by hand.</summary>
        private void RunAbility(GameCard c, Ability a, int target, int x, List<int>? paid = null,
                                List<(int Target, int Amount)>? spread = null, int target2 = 0)
        {
            var left = _game.Activate(Me, c, a, target, x, TokenFor, paid, card => FreeSpot(card.Lane, _game.Seats[card.Seat]), spread, target2);
            foreach (var f in left)
            {
                switch (f.Kind)
                {
                    case EffectKind.LookTop when f.Seat >= 0 && f.Seat < _game.Seats.Count:
                        // "the top N cards of target player's library": that player's
                        if (_game.Seats[f.Seat].Library.Count > 0) OpenBrowser(Zone.Library, Math.Max(1, f.N), _game.Seats[f.Seat]);
                        break;
                    case EffectKind.Scry:
                    case EffectKind.Surveil:
                    case EffectKind.LookTop:
                        if (Me.Library.Count > 0) OpenBrowser(Zone.Library, Math.Max(1, f.N));
                        break;
                    case EffectKind.Search:
                        if (Me.Library.Count == 0) break;
                        if (!SearchPick(c, f.Text)) OpenBrowser(Zone.Library);         // a search the table can't narrow: the whole library, as before
                        break;
                    case EffectKind.Counter:
                        OfferCounter(c, f);
                        break;
                    case EffectKind.ToLibraryTop when f.What == "choice":
                        if (_game.FindAny(f.N) is { } toLib)
                        {
                            // The owner picks: Yes = on top, No = on the bottom.
                            var top = System.Windows.MessageBox.Show(this,
                                $"{toLib.ShownName}: its owner puts it on the top or the bottom of their library.\n\nYes: on top.\nNo: on the bottom.",
                                "Top or Bottom", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
                            _game.Move(toLib, Zone.Library, top ? Place.Top : Place.Bottom);
                            _game.Note($"{toLib.ShownName} went on the {(top ? "top" : "bottom")} of its owner's library.");
                            Render();
                        }
                        break;
                    case EffectKind.RevealUntil when f.Choices is { Count: > 0 } shown:
                    {
                        // Revealed (or exiled face up) to the table: every card turned over, in order.
                        var cards = shown.Select(id => _game.FindAny(id)).Where(o => o != null).Select(o => o!).ToList();
                        string who = f.Seat >= 0 && f.Seat < _game.Seats.Count ? _game.Seats[f.Seat].Name : "";
                        _holdTable = true;                                   // the table shows them where they were until this closes
                        try { new RevealedCardsWindow(this, c.ShownName, who, f.What, cards, f.N, WhereNow).ShowDialog(); }
                        finally { _holdTable = false; }
                        Render();
                        break;
                    }
                    case EffectKind.LookHand when f.Seat >= 0 && f.Seat < _game.Seats.Count:
                    {
                        // "Look at target player's hand" (Glasses of Urza): the window names whose hand it is, and it's just to look.
                        var handSeat = _game.Seats[f.Seat];
                        bool own = handSeat.Index == Me.Index;
                        if (handSeat.Hand.Count == 0) { _game.Note($"{(own ? "Your" : handSeat.Name + "'s")} hand is empty."); break; }
                        new ZoneBrowserWindow(this, _game, handSeat, Zone.Hand, 0, o => Picture(o), _ => { }, o => ShowInPanel(o))
                        {
                            Whose = own ? "Your" : handSeat.Name + "'s",
                            LookOnly = !own,
                        }.Show();
                        break;
                    }
                    case EffectKind.FromGraveyard when f.Choices != null:
                    {
                        // The cards it can take (only those), how many, where they go; then the rest of the card.
                        var parts = f.What.Split('|');
                        int min = parts.Length > 1 && int.TryParse(parts[1], out int mn) ? mn : 0;
                        int max = parts.Length > 2 && int.TryParse(parts[2], out int mx) ? mx : 1;
                        string dest = parts[0];
                        string kind = parts.Length > 6 && parts[6].Length > 0 ? parts[6] + " " : "";
                        var offered = f.Choices.Select(id => _game.FindAny(id)).Where(o => o != null).Select(o => o!).ToList();
                        IReadOnlyList<int> picks = Array.Empty<int>();
                        Render();
                        if (offered.Count == 0) _game.Note($"{c.ShownName}: no {kind}card to pick ({f.Text}).");
                        else
                        {
                            string where = dest switch
                            {
                                "top" => "on top of the library", "bottom" => "on the bottom of the library", "hand" => "into the hand",
                                "exile" => "into exile", "battlefield tapped" => "onto the battlefield tapped", _ => "onto the battlefield",
                            };
                            var dlg = new CardPickWindow(this, $"{c.ShownName}: pick", $"{f.Text}. These are the {kind}cards it can take; they go {where}.",
                                                         offered, min, max, dest == "top" && max > 1 ? "The first one you pick ends up on top." : "");
                            if (dlg.ShowDialog() == true) picks = dlg.Picked.ToList();
                        }
                        var source = _game.PickSource(f) ?? c;
                        var more = _game.AfterPick(f, picks, card => FreeSpot(card.Lane, _game.Seats[card.Seat]));
                        Render();
                        if (more != null) RunAbility(source, more, 0, 0, null);
                        break;
                    }
                    case EffectKind.CastFromAmong when f.Choices is { Count: > 0 } freeIds:
                    {
                        // Gix: the exiled cards to play (lands) or cast (spells) without paying their mana costs; any number, or none.
                        var freeCards = freeIds.Select(id => _game.FindAny(id)).Where(o => o != null).Select(o => o!).ToList();
                        Render();
                        var dlg = new CardPickWindow(this, $"{c.ShownName}: play or cast free", $"{f.Text}. Pick the ones to play now: lands go onto the battlefield, " +
                                                     "spells go on the stack without paying their mana costs (resolve them as usual). They're yours to use; they still belong to their owner.", freeCards, 0, freeCards.Count);
                        if (dlg.ShowDialog() == true)
                            foreach (var id in dlg.Picked)
                            {
                                if (_game.FindAny(id) is not { } fc) continue;
                                bool land = fc.FaceType(0).Contains("Land", StringComparison.OrdinalIgnoreCase);
                                // Under your control (they stay their owner's: anywhere else, they go back to them).
                                if (land && f.What == "lands") { var at = FreeSpot(fc.Lane); _game.TakeUnderControl(fc, Me, Zone.Battlefield, at.X, at.Y); }
                                else if (!land) _game.TakeUnderControl(fc, Me, Zone.Stack);
                            }
                        Render();
                        break;
                    }
                    case EffectKind.Explore when f.N > 0 && _game.FindAny(f.N) is { } explored:
                        if (System.Windows.MessageBox.Show(this, $"Explore: {explored.ShownName} wasn't a land.\n\nPut it into your graveyard?\n\nYes: into the graveyard.\nNo: it stays on top of your library.",
                                "Explore", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                        {
                            _game.Move(explored, Zone.Graveyard);
                            Render();
                        }
                        else _game.Note($"{explored.ShownName} stays on top of the library.");
                        break;
                    case EffectKind.FromGraveyard:
                        if (Me.Graveyard.Count > 0) OpenBrowser(Zone.Graveyard);
                        else _game.Note($"{c.ShownName}: your graveyard is empty ({f.Text}).");
                        break;
                    case EffectKind.Discard when f.Seat >= 0 && f.Seat != Me.Index && f.Seat < _game.Seats.Count:
                        PickDiscards(c, _game.Seats[f.Seat], f.N);              // "Target player discards two cards": the player across the table picks
                        break;
                    case EffectKind.Discard:
                        if (Me.Hand.Count > 0)
                        {
                            bool upTo = f.Text.Contains("up to", StringComparison.OrdinalIgnoreCase) || f.Text.Contains("any number", StringComparison.OrdinalIgnoreCase);
                            _discardDown = Math.Min(f.N, Me.Hand.Count);
                            _discardCount = 0;
                            _afterDiscard = null;
                            _discardWhy = upTo ? $"{c.ShownName}: click up to {_discardDown} card{(_discardDown == 1 ? "" : "s")} to discard, then Skip when you're done."
                                               : $"{c.ShownName}: click {_discardDown} card{(_discardDown == 1 ? "" : "s")} to discard.";
                            Render();
                        }
                        break;
                    case EffectKind.DrawThatMany when f.Text.StartsWith("If you do", StringComparison.OrdinalIgnoreCase):
                    {
                        // "You may discard a card. If you do, draw a card": the draw only once a card was discarded.
                        int draws = f.N;
                        if (_discardDown > 0) _afterDiscard = () => { if (_discardCount > 0) _game.Draw(Me, draws); else Render(); };
                        break;
                    }
                    case EffectKind.DrawThatMany:
                    {
                        int plus = f.N;
                        if (_discardDown > 0) _afterDiscard = () => { if (_discardCount + plus > 0) _game.Draw(Me, _discardCount + plus); else Render(); };
                        else if (plus > 0) _game.Draw(Me, plus);
                        break;
                    }
                    case EffectKind.PutBack:
                        if (Me.Hand.Count > 0)
                        {
                            // "Put a card from your hand on the bottom of your library" (Mordenkainen): your hand in a window, click the card(s).
                            bool bottom = f.What == "bottom";
                            int need = Math.Min(Math.Max(1, f.N), Me.Hand.Count);
                            Render();
                            var dlg = new CardPickWindow(this, $"{c.ShownName}: {(bottom ? "on the bottom" : "on top")} of your library",
                                $"Pick {need} card{(need == 1 ? "" : "s")} from your hand to put on the {(bottom ? "bottom" : "top")} of your library.",
                                Me.Hand.ToList(), need, need, need > 1 ? (bottom ? "The first one you pick goes to the bottom first." : "The first one you pick ends up on top.") : "");
                            if (dlg.ShowDialog() == true)
                            {
                                var chosen = dlg.Picked.Select(id => Me.Find(id)).Where(o => o != null).Select(o => o!).ToList();
                                if (!bottom) chosen.Reverse();                                   // the first picked ends up on top
                                foreach (var o in chosen) _game.Move(o, Zone.Library, bottom ? Place.Bottom : Place.Top);
                                Render();
                            }
                            else _game.Note($"{c.ShownName}: put {need} card{(need == 1 ? "" : "s")} from your hand on the {(bottom ? "bottom" : "top")} of your library yourself.");
                        }
                        break;
                    case EffectKind.Token:
                        _game.Note($"Make it yourself: {f.N} × {f.Token?.Describe} (Tokens ▾ → Any Token…): the card pool has no token that matches.");
                        break;
                    case EffectKind.Mana:
                        _game.Note($"{c.ShownName}: {f.Text}. Add it to the pool (click the colors beside your life).");
                        break;
                }
            }
            // Edicts with a choice: each player chooses what they sacrifice, one after the other.
            ChooseSacrifices(left.Where(f => f.Kind == EffectKind.OpponentSacrifices && f.Choices != null).ToList(), 0);
        }

        /// <summary>"Each opponent sacrifices a creature": the player picks which (a menu of the ones that qualify), then the next player.</summary>
        private void ChooseSacrifices(List<Game.AbilityFollowUp> asks, int index)
        {
            if (index >= asks.Count) return;
            var f = asks[index];
            var choices = f.Choices!.Select(id => _game.FindAny(id)).Where(o => o != null).Select(o => o!).ToList();
            if (choices.Count == 0 || f.Seat < 0 || f.Seat >= _game.Seats.Count) { ChooseSacrifices(asks, index + 1); return; }
            var who = _game.Seats[f.Seat];
            var m = new ContextMenu { Placement = PlacementMode.MousePoint };
            m.Items.Add(new MenuItem { Header = $"{(who.IsYou ? "You choose" : who.Name + " chooses")} what to sacrifice ({f.Text})", IsEnabled = false });
            foreach (var o in choices)
            {
                var pick = o;
                var mi = new MenuItem
                {
                    Header = pick.ShownName + (pick.PowerNow is int p && pick.ToughnessNow is int t ? $"  {p}/{t}" : "  (power varies: the table can't count it)") +
                             (pick.IsToken ? " (token)" : ""),
                };
                mi.Click += (_, _) =>
                {
                    _game.Move(pick, Zone.Graveyard);
                    if (f.N > 1)
                    {
                        var rest = f with { N = f.N - 1, Choices = f.Choices!.Where(id => id != pick.Id).ToList() };
                        asks[index] = rest;
                        ChooseSacrifices(asks, index);
                    }
                    else ChooseSacrifices(asks, index + 1);
                };
                m.Items.Add(mi);
            }
            m.Items.Add(new Separator());
            m.Items.Add(Item("They'll do it themselves", () => ChooseSacrifices(asks, index + 1)));
            m.IsOpen = true;
        }

        private static readonly (string Word, char Letter)[] ColorLetters =
            { ("white", 'W'), ("blue", 'U'), ("black", 'B'), ("red", 'R'), ("green", 'G') };

        /// <summary>
        /// "Search your library for a basic Forest card, reveal it, put it into your hand" (and "a land card", "up to two basic land
        /// cards … onto the battlefield tapped", "a creature card"): a window with only the cards it allows; they go where it says.
        /// False when the wording isn't one the table can narrow.
        /// </summary>
        private bool SearchPick(GameCard source, string text)
        {
            var R = System.Text.RegularExpressions.RegexOptions.IgnoreCase;
            var m = System.Text.RegularExpressions.Regex.Match(text.Replace("~", source.ShownName),
                @"^Search your library for (up to (\w+)|an?|one|two|three|X) (.+?) cards?(?: with [^,]+?)?(?:, reveal (?:it|them|those cards))?(?:,| and) put (?:it|them|that card|those cards) (into your hand|onto the battlefield(?: tapped)?|on top of your library)", R);
            if (!m.Success) return false;
            string howMany = m.Groups[1].Value.ToLowerInvariant();
            int max = m.Groups[2].Success ? Abilities.Number(m.Groups[2].Value) ?? 1 : howMany switch { "two" => 2, "three" => 3, _ => 1 };
            string what = m.Groups[3].Value.Trim();
            bool basic = System.Text.RegularExpressions.Regex.IsMatch(what, @"\bbasic\b", R);
            string filter = Abilities.FilterFor(System.Text.RegularExpressions.Regex.Replace(what, @"\bbasic\s+", "", R));
            var fits = Me.Library.Where(o => Abilities.Fits(o, filter) && (!basic || o.FaceType(0).Contains("Basic", StringComparison.OrdinalIgnoreCase)))
                                 .GroupBy(o => o.Card.Name).SelectMany(g => g).ToList();
            string dest = m.Groups[4].Value.ToLowerInvariant();
            Render();
            if (fits.Count == 0) { _game.Note($"{source.ShownName}: no {what} card in your library."); return true; }
            var dlg = new CardPickWindow(this, $"{source.ShownName}: search your library", $"Only the {what} cards it allows. They go {dest}.", fits, 0, max);   // a search may find nothing (your call)
            if (dlg.ShowDialog() != true || dlg.Picked.Count == 0) { _game.Note($"{source.ShownName}: nothing found (your call)."); return true; }
            foreach (var id in dlg.Picked)
            {
                if (Me.Find(id) is not { } o) continue;
                if (dest.StartsWith("onto the battlefield")) { var at = SpotFor(o); _game.Move(o, Zone.Battlefield, Place.Top, at.X, at.Y, tapped: dest.EndsWith("tapped")); }
                else if (dest == "on top of your library") _game.Move(o, Zone.Library, Place.Top);
                else _game.Move(o, Zone.Hand);
            }
            if (dest != "on top of your library") _game.Shuffle(Me);            // "then shuffle" (the card's own Shuffle came first; once more is harmless)
            Render();
            return true;
        }

        /// <summary>
        /// The token an ability makes: the deck's Tokens part first, then any
        /// token in the card pool, matched by its types, power/toughness,
        /// colors and "with …". Null when nothing matches.
        /// </summary>
        private (DeckCard Card, string Layout, double X, double Y)? TokenFor(TokenSpec spec)
        {
            var types = spec.Types.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                            .Where(w => !w.Equals("creature", StringComparison.OrdinalIgnoreCase) && !w.Equals("artifact", StringComparison.OrdinalIgnoreCase) &&
                                        !w.Equals("enchantment", StringComparison.OrdinalIgnoreCase) && !w.Equals("legendary", StringComparison.OrdinalIgnoreCase))
                            .ToList();
            if (types.Count == 0) types = spec.Types.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            string colors = string.Concat(ColorLetters.Where(cl => spec.Colors.Contains(cl.Word)).Select(cl => cl.Letter));

            int Score(string name, string typeLine, string power, string toughness, string cardColors, string text)
            {
                string all = name + " " + typeLine;
                if (!types.All(t => all.Contains(t, StringComparison.OrdinalIgnoreCase))) return -1;
                bool counted = spec.With.Contains("power and toughness are each equal to", StringComparison.OrdinalIgnoreCase);   // a */* token (Mordenkainen's Dog Illusion)
                if (spec.Power.Length > 0 && spec.Power != "X" && (power != spec.Power || toughness != spec.Toughness) && !(counted && (power.Contains('*') || toughness.Contains('*')))) return -1;
                int score = 10;
                string have = string.Concat((cardColors ?? "").ToUpperInvariant().Where(ch => "WUBRG".Contains(ch)).Distinct().OrderBy(ch => ch));
                if (have == string.Concat(colors.OrderBy(ch => ch))) score += 5; else if (colors.Length > 0) return -1;
                if (spec.With.Length > 0) score += text.Contains(spec.With.Split(' ')[0], StringComparison.OrdinalIgnoreCase) ? 4 : -3;
                else if (text.Trim().Length == 0 || text.StartsWith("(")) score += 2;                 // a plain token for a plain description
                return score;
            }

            DeckCard? best = null;
            string layout = "";
            int bestScore = -1;
            foreach (var t in Me.Tokens)
            {
                int s = Score(t.Name, t.TypeLine, t.Power, t.Toughness, t.ColorIdentity, t.OracleText) + 3;   // the deck's own first
                if (s > bestScore) { bestScore = s; best = t; layout = MyLayouts.GetValueOrDefault(t.ScryfallId ?? "", ""); }
            }
            if (best == null || bestScore < 13)
                foreach (var t in PlaytestDecks.AllTokens())
                {
                    int s = Score(t.Name, t.TypeLine, t.Power, t.Toughness, t.Colors, t.OracleText);
                    if (s > bestScore) { bestScore = s; best = Services.DeckService.FromTokenCard(t); layout = t.Layout ?? ""; }
                }
            // No token printed at that size ("create a 3/3 colorless Construct": Metallurgic Summonings' X/X): the nearest of that kind,
            // made at the size the card says.
            if (best == null && spec.Power.Length > 0 && spec.Power != "X")
            {
                var sized = spec with { Power = "", Toughness = "" };
                if (TokenFor(sized) is { } near)
                {
                    bool counted = spec.With.Contains("power and toughness are each equal to", StringComparison.OrdinalIgnoreCase);
                    var made = counted ? Resized(near.Card, "*", "*") : Resized(near.Card, spec.Power, spec.Toughness);
                    var (sx, sy) = FreeSpot(LaneOf(made));
                    return (made, near.Layout, sx, sy);
                }
            }
            if (best == null) return null;
            var (px, py) = FreeSpot(LaneOf(best));
            return (best, layout, px, py);
        }

        /// <summary>A copy of a token card at another power and toughness (its picture stays; the table shows the P/T it has).</summary>
        private static DeckCard Resized(DeckCard card, string power, string toughness)
        {
            var copy = new DeckCard();
            foreach (var prop in typeof(DeckCard).GetProperties().Where(pr => pr.CanRead && pr.CanWrite && pr.GetIndexParameters().Length == 0))
                prop.SetValue(copy, prop.GetValue(card));
            copy.Power = power;
            copy.Toughness = toughness;
            return copy;
        }
    }
}
