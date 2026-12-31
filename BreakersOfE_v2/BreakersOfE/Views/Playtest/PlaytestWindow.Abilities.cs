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
        /// <summary>
        /// Why an ability can't be used right now, or null: {T} in its cost while the card is tapped; its own counter limit
        /// reached ("can't cause the total number of +1/+0 counters on ~ to be greater than four", Clockwork Avian at 4).
        /// Greyed out in the menu, with this as its tip.
        /// </summary>
        private string? CantUseNow(GameCard c, Ability a) => _game.CantUseNow(_game.Seats[c.Seat], c, a);

        private void AddAbilityButtons(StackPanel row, GameCard c)
        {
            var list = AbilitiesHere(c);
            if (list.Count == 0) return;
            // A planeswalker shows every loyalty ability, in printed order; anything else up to three, then "Abilities ▾".
            int shown = list.All(x => x.Kind == AbilityKind.Loyalty) ? list.Count : list.Count <= 3 ? list.Count : 2;
            foreach (var a in list.Take(shown))
            {
                var ab = a;
                var b = BarButton(ab.Label, () => UseAbility(c, ab), CantUseNow(c, ab) ?? AbilityTip(c, ab));
                b.IsEnabled = CantUseNow(c, ab) == null;
                row.Children.Add(b);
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
                        var it = new MenuItem { Header = ab.Label, ToolTip = CantUseNow(c, ab) ?? AbilityTip(c, ab), IsEnabled = CantUseNow(c, ab) == null };
                        it.Click += (_, _) => UseAbility(c, ab);
                        m.Items.Add(it);
                    }
                    m.PlacementTarget = more!.IsVisible ? more : null;
                    m.Placement = more.IsVisible ? PlacementMode.Bottom : PlacementMode.MousePoint;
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
                var it = new MenuItem { Header = ab.Label, ToolTip = CantUseNow(c, ab) ?? AbilityTip(c, ab), IsEnabled = CantUseNow(c, ab) == null };
                ToolTipService.SetShowOnDisabled(it, true);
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
                var copy = new Ability { Kind = a.Kind, From = a.From, Text = a.Text, CostText = a.CostText, EffectText = a.EffectText, Word = a.Word, ManaCost = a.ManaCost, Timing = a.Timing, Triggered = a.Triggered };
                copy.Effects.AddRange(a.Effects);
                copy.Choices.AddRange(a.Choices);
                copy.Choices.Add(new CostChoice(ChoiceKind.Sacrifice, Math.Max(1, count), filter, Text: "Kicker — " + cost));
                copy.OtherCosts.AddRange(a.OtherCosts);
                return copy;
            }
            if (cost.StartsWith("{"))
            {
                var (sources, unusable) = PaySources(c.IsInstantOrSorceryNow ? c : null, c.Id);
                var dlg = new ManaPayDialog(this, c, false, 0, new Dictionary<string, int>(Me.Mana), sources, cost, "Pay the kicker", unusable: unusable);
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
            // An optional blight ("you may blight 1": paid means "If ~'s additional cost was paid"), or "Blight 2 or pay {1}".
            bool blightAsked = false;
            if (a.OptionalBlight > 0)
            {
                blightAsked = true;
                bool either = a.BlightOrPay.Length > 0;
                var r = System.Windows.MessageBox.Show(this,
                    either ? $"{c.ShownName}: as an additional cost, blight {a.OptionalBlight} or pay {a.BlightOrPay}.\n\nYes: blight {a.OptionalBlight} (pick the creature next).\nNo: pay {a.BlightOrPay}."
                           : $"{c.ShownName}: pay the additional cost, blight {a.OptionalBlight}?\n\nYes: blight (pick the creature next).\nNo: don't.",
                    "Additional cost", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (r == MessageBoxResult.Cancel) return;
                var copy = CopyOf(a, true);
                if (r == MessageBoxResult.Yes)
                {
                    if (!Me.Battlefield.Any(o => o.IsCreatureNow && o.MergedInto == 0))
                    {
                        System.Windows.MessageBox.Show(this, $"{c.ShownName}: blight needs a creature of yours, and you have none.", "Blight", MessageBoxButton.OK, MessageBoxImage.Information);
                        if (!either) { _game.Kicked = false; } else return;
                    }
                    else
                    {
                        copy.Choices.Add(new CostChoice(ChoiceKind.PutCounter, 1, "creature", Text: $"Blight {a.OptionalBlight}", Counter: "-1/-1", Amount: a.OptionalBlight));
                        _game.Kicked = !either;
                    }
                }
                else if (either) copy.ManaCost += a.BlightOrPay;
                a = copy;
            }
            if (a.Gift.Length > 0 && c.GiftPromised is bool promised) _game.Kicked = promised;   // answered as it was cast
            else if (a.Gift.Length > 0)
            {
                // "Gift a card" (Dawn's Truce): promised or not; "If the gift was promised, …" reads like a kicker.
                var r = System.Windows.MessageBox.Show(this,
                    $"{c.ShownName}: promise the gift ({a.Gift}) to an opponent?\n\nYes: promised (they get it first, then the spell does more).\nNo: not promised.",
                    "Gift", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (r == MessageBoxResult.Cancel) return;
                _game.Kicked = r == MessageBoxResult.Yes;
            }
            else if (a.AsksKicked && blightAsked)
            {
                // Answered by the blight question.
            }
            else if (a.AsksKicked)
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
            // The most X can be: "X can't be greater than …" (Soul Immolation), or an ability's room left ("can't cause the total
            // number of +1/+0 counters on ~ to be greater than four", Clockwork Avian: 4 less what's on it).
            int? xMax = a.XMax.Length > 0 ? _game.XCap(Me, a.XMax) : null;
            string xNote = xMax is int xm0 ? $"X can't be greater than {a.XMax} ({xm0})." : "";
            if (CardRules.AbilityCounterCap(a.Text) is { } room && Me.Find(c.Id) is { } self)
            {
                int on = self.Counters.GetValueOrDefault(room.Kind);
                xMax = Math.Max(0, room.Max - on);
                xNote = $"Up to {xMax} more: {on} of {room.Max} {room.Kind} counters on it.";
            }
            _payMark = -1;
            bool paysMana = a.Kind != AbilityKind.Spell && a.ManaCost.Length > 0 && S.TapForMana;
            if (a.Kind == AbilityKind.Spell && (a.HasX || ManaPayment.HasX(c, c.BackUp)) && c.ChosenX > 0)
            {
                // X given in the pay window as it was cast: every X in its text is that X (base X/X, roll X dice …).
                // Kept on the card (Undo puts the spell back with it); cleared as the card leaves the stack.
                x = c.ChosenX;
            }
            else if (paysMana)
            {
                // An ability's mana ("{X}, {T}: …", "{2}{R}: …"): the pay window, like a spell (pool first, then what you tick).
                int mark = _game.UndoMark;
                var (sources, unusable) = PaySources(null, c.Id);
                var pay = new ManaPayDialog(this, c, false, 0, new Dictionary<string, int>(Me.Mana), sources, a.ManaCost, a.Label, unusable: unusable,
                                            xMax: a.HasX ? xMax : null, xNote: a.HasX ? xNote : "", startX: a.HasX && xMax is int s0 ? Math.Min(1, s0) : 0);
                pay.ShowDialog();
                if (pay.Result == ManaPayDialog.Outcome.Cancel) return;
                x = a.HasX ? pay.X : 0;
                // Tapped mana goes into the pool; the ability takes its cost out of it as it's done (one Undo with it).
                if (pay.Result == ManaPayDialog.Outcome.Pay && pay.Taps.Count > 0) { _game.PayForSpell(Me, c, "", pay.Taps); _payMark = mark; }
            }
            else if (a.HasX)
            {
                string? s = BreakersOfE.Views.Dialogs.TextPromptDialog.Ask(this, c.ShownName, xMax is int top ? $"What's X? ({xNote})" : "What's X?", xMax is int t1 ? Math.Min(1, t1).ToString() : "1");
                if (s == null || !int.TryParse(s.Trim(), out x) || x < 0) return;
                x = Math.Min(x, 200);
            }
            if (xMax is int cap && x > cap && a.XMax.Length > 0)
            {
                System.Windows.MessageBox.Show(this, $"{c.ShownName}: X can't be greater than {a.XMax} ({cap}). X = {cap}.", "X", MessageBoxButton.OK, MessageBoxImage.Information);
                x = cap;
            }
            // Blight X: X -1/-1 counters on a creature of yours, picked next (no creature: it can't be paid).
            if (a.Choices.Any(ch => ch.Kind == ChoiceKind.PutCounter && ch.Amount < 0))
            {
                if (!Me.Battlefield.Any(o => o.IsCreatureNow && o.MergedInto == 0))
                {
                    System.Windows.MessageBox.Show(this, $"{c.ShownName}: blight X needs a creature of yours to put the -1/-1 counters on, and you have none.", "Blight", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                _game.Note($"{c.ShownName}: blight {x}: pick the creature for the {x} -1/-1 counter{(x == 1 ? "" : "s")}.");
            }
            // "Discard X cards", "Sacrifice X creatures": as many as X.
            for (int i = a.Choices.Count - 1; i >= 0; i--)
                if (a.Choices[i].PerX)
                {
                    if (x <= 0) a.Choices.RemoveAt(i);
                    else a.Choices[i] = a.Choices[i] with { Count = x };
                }
            // A spell whose additional costs were paid as it was cast (Pirate's Pillage's discard): not asked again.
            if (a.Kind == AbilityKind.Spell && c.CostsPaid && a.Choices.Count > 0)
            {
                var noCosts = CopyOf(a, true);
                noCosts.Choices.Clear();
                a = noCosts;
            }
            ChooseCosts(c, a, 0, new List<int>(), paid => AfterCosts(c, a, x, paid));
        }

        private void AfterCosts(GameCard c, Ability a, int x, List<int> paid)
        {
            if (a.Spread is { } sp) { StartSpread(c, a, x, paid, sp); return; }
            if (a.NeedsTwoTargets) { _firstTarget = 0; PickAbilityTarget(c, a, x, paid); return; }
            bool onlyOpponents = System.Text.RegularExpressions.Regex.IsMatch(a.Text, @"\btarget opponent\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var opponents = _game.Others(Me).ToList();
            // "Any number of target players …" (Stonespeaker Crystal, Ral Zarek's −1), "Two target players …": tick the players
            // (every seat at the table), and the card does it to each of them together.
            var many = a.Effects.FirstOrDefault(e => e.On == EffectOn.Player && (e.What == "any" || e.What.StartsWith("players:")));
            if (many != null)
            {
                string spec = many.What == "any" ? "any" : many.What[8..].Split('|')[0];
                int all = _game.Seats.Count;
                (int min, int max) = spec == "any" ? (0, all) : spec.StartsWith("upto") ? (0, int.TryParse(spec[4..], out int u) ? u : 2) : (int.TryParse(spec, out int k) ? k : 2, int.TryParse(spec, out int k2) ? k2 : 2);
                List<int> chosen;
                if (min == max && max == all) chosen = _game.Seats.Select(s2 => s2.Index).ToList();   // "two target players" at a table of two: both
                else
                {
                    var pick = new PlayerPickWindow(this, $"{c.ShownName}: which players?", many.Text.Replace("~", c.ShownName) + ".", _game.Seats, min, max);
                    if (pick.ShowDialog() != true) return;
                    chosen = pick.Picked;
                }
                if (chosen.Count == 0) { RunAbility(c, a, -4, x, paid); return; }          // none: the rest of the card still happens
                RunAbility(c, a, 0, x, paid, chosen.Select(i => (Game.PlayerTarget(i), 0)).ToList());
                return;
            }
            if (a.NeedsPlayer && !a.NeedsTarget)
            {
                // One player: "target opponent" (the opponents), "target player" (anyone, you too). At a table of two, an opponent is just them.
                var who = onlyOpponents ? opponents : _game.Seats.ToList();
                if (who.Count == 1) { RunAbility(c, a, who[0].Index == Me.Index ? -1 : Game.PlayerTarget(who[0].Index), x, paid); return; }
                var pm = new ContextMenu { Placement = PlacementMode.MousePoint };
                pm.Items.Add(new MenuItem { Header = $"{c.ShownName}: which player?", IsEnabled = false });
                foreach (var p in who)
                {
                    var player = p;
                    pm.Items.Add(Item(player.Index == Me.Index ? "You" : $"{player.Name}  ·  {player.Life} life",
                                      () => RunAbility(c, a, player.Index == Me.Index ? -1 : Game.PlayerTarget(player.Index), x, paid)));
                }
                pm.IsOpen = true;
                return;
            }
            if (!a.NeedsTarget)
            {
                // "Target opponent sacrifices …, discards …" (Cruel Ultimatum): which opponent (asked when there's more than one).
                if (onlyOpponents && opponents.Count > 1)
                {
                    var pick = new PlayerPickWindow(this, $"{c.ShownName}: target opponent", "Pick the opponent it targets.", opponents, 1, 1);
                    if (pick.ShowDialog() != true || pick.Picked.Count == 0) return;
                    RunAbility(c, a, Game.PlayerTarget(pick.Picked[0]), x, paid);
                    return;
                }
                RunAbility(c, a, onlyOpponents && opponents.Count == 1 ? Game.PlayerTarget(opponents[0].Index) : 0, x, paid);
                return;
            }
            if (a.Effects.Any(e => e.On == EffectOn.AnyTarget))
            {
                var m = new ContextMenu { Placement = PlacementMode.MousePoint };
                m.Items.Add(new MenuItem { Header = $"{c.ShownName}: the target", IsEnabled = false });
                // "Target player or planeswalker" (Sarkhan the Mad's −4): no creatures.
                bool walkersOnly = a.Effects.Where(e => e.On == EffectOn.AnyTarget).All(e => e.Text.Contains("player or planeswalker", StringComparison.OrdinalIgnoreCase));
                m.Items.Add(Item(walkersOnly ? "A planeswalker (click it)…" : "A creature or planeswalker (click it)…", () => PickAbilityTarget(c, a, x, paid)));
                // A player with hexproof or shroud ("You have hexproof"): greyed, and the tip says why.
                MenuItem PlayerItem(string label, Seat who, Action go)
                {
                    var why = _game.PlayerUntargetableWhy(who, Me.Index);
                    var mi = Item(why == null ? label : label + "  (can't be targeted)", go);
                    if (why != null) { mi.IsEnabled = false; mi.ToolTip = why; ToolTipService.SetShowOnDisabled(mi, true); }
                    return mi;
                }
                m.Items.Add(PlayerItem("You", Me, () => RunAbility(c, a, -1, x, paid)));
                foreach (var o in opponents)
                {
                    var opp = o;
                    m.Items.Add(PlayerItem($"{opp.Name}  ·  {opp.Life} life", opp, () => RunAbility(c, a, opponents.Count == 1 ? -2 : Game.PlayerTarget(opp.Index), x, paid)));
                }
                m.IsOpen = true;
                return;
            }
            PickAbilityTarget(c, a, x, paid);
        }

        /// <summary>"Add {B} or {G} for each permanent destroyed this way" (Culling Ritual): how the mana is split, picked from a menu.</summary>
        private void AskManaSplit(GameCard c, Game.AbilityFollowUp f)
        {
            string one = f.What[3].ToString(), two = f.What[4].ToString();
            var seat = f.Seat >= 0 && f.Seat < _game.Seats.Count ? _game.Seats[f.Seat] : Me;
            var m = new ContextMenu { Placement = PlacementMode.MousePoint };
            m.Items.Add(new MenuItem { Header = $"{c.ShownName}: add {f.N} mana, {{{one}}} or {{{two}}} each", IsEnabled = false });
            for (int k = f.N; k >= 0; k--)
            {
                int ones = k, twos = f.N - k;
                string label = string.Join(" + ", new[] { ones > 0 ? $"{{{one}}} × {ones}" : "", twos > 0 ? $"{{{two}}} × {twos}" : "" }.Where(t => t.Length > 0));
                m.Items.Add(Item(label, () => _game.AddMana(seat, new string(one[0], ones) + new string(two[0], twos), c.ShownName)));
            }
            m.IsOpen = true;
        }

        /// <summary>A villainous choice (This Is How It Ends): the player facing it picks one; "shuffle another creature" picks which.</summary>
        private void AskVillainous(GameCard c, Game.AbilityFollowUp f)
        {
            var who = _game.Seats[f.Seat];
            var options = f.What.Split("||");
            var m = new ContextMenu { Placement = PlacementMode.MousePoint };
            m.Items.Add(new MenuItem { Header = $"{c.ShownName}: {who.Name} faces a villainous choice", IsEnabled = false });
            foreach (var opt in options)
            {
                string option = opt.Trim();
                string shown = char.ToUpperInvariant(option[0]) + option[1..];
                m.Items.Add(Item(shown, () =>
                {
                    if (!System.Text.RegularExpressions.Regex.IsMatch(option, @"shuffles? another creature", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    { _game.FaceChoice(who.Index, option); return; }
                    var theirs = _game.Seats.SelectMany(s => s.Battlefield)
                                      .Where(o => o.MergedInto == 0 && o.IsCreatureNow && (o.OwnerSeat >= 0 ? o.OwnerSeat : o.Seat) == who.Index).ToList();
                    if (theirs.Count == 0) { _game.FaceChoice(who.Index, option); return; }
                    var dlg = new CardPickWindow(this, $"{c.ShownName}: {who.Name}'s choice", "Pick the creature to shuffle into its owner's library.", theirs, 1, 1,
                                                 caption: o => o.ShownName);
                    if (dlg.ShowDialog() == true && dlg.Picked.Count > 0) _game.FaceChoice(who.Index, option, dlg.Picked[0]);
                    else AskVillainous(c, f);                                  // it's a must: asked again
                }));
            }
            m.IsOpen = true;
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
                Zone.Library => seat.Library.FindIndex(l => l.Id == id) is int at && at >= 0 && at < seat.Library.Count / 2 ? "→ stays on top of the library" : "→ going to the bottom of the library",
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
            // The other player's spell or ability (Sheoldred's trigger as they draw on their turn): the table turns to them first,
            // so it's done as theirs (their targets, their choices), the way Their Blocks turns it.
            if (c.Seat != Me.Index && _game.Seats.Count > 1) SwitchTo(c.Seat, cover: false, "");
            if (c.IsAbilityItem) { ResolveAbilityItem(c); return; }
            var (x, y) = SpotFor(c);
            // "You may have ~ enter as a copy of any creature on the battlefield" (Clone): which one (or none: itself, a 0/0 Clone dies).
            if (!c.IsInstantOrSorceryNow && !c.FaceDown && c.PendingTarget == 0 && S.UseAbilities != AbilityUse.Off && CardRules.EntersAsCopy(c) is { } copyKind)
            {
                _game.Resolve(c, x, y, PickCopy(c, copyKind));
                return;
            }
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

        /// <summary>Where Undo stood before an ability's mana was tapped: joined with the ability itself, so one Undo untaps them too.</summary>
        private int _payMark = -1;

        /// <summary>The modes still to do after the one running now (a "choose two" spell does them one after the other).</summary>
        private Queue<Ability>? _modeQueue;
        private int _modeCardId;

        /// <summary>A mode to change (its costs) without touching the card's own read.</summary>
        private static Ability CopyOf(Ability a, bool withCosts)
        {
            var copy = new Ability
            {
                Kind = a.Kind, From = a.From, Text = a.Text, CostText = a.CostText, EffectText = a.EffectText,
                ChooseCount = a.ChooseCount, ChooseExactly = a.ChooseExactly, Escalate = a.Escalate, Triggered = a.Triggered,
            };
            copy.Effects.AddRange(a.Effects);
            if (!withCosts) return copy;                                    // the spell's extra costs are paid once, with the first mode
            copy.ManaCost = a.ManaCost; copy.Life = a.Life; copy.LifeX = a.LifeX; copy.HalfLife = a.HalfLife; copy.Energy = a.Energy; copy.Timing = a.Timing; copy.Gift = a.Gift;
            copy.Choices.AddRange(a.Choices);
            copy.OtherCosts.AddRange(a.OtherCosts);
            return copy;
        }

        /// <summary>The next mode of a "choose two" spell, once the one before is done.</summary>
        private void NextMode(GameCard c)
        {
            if (_modeQueue is not { Count: > 0 } q || _modeCardId != c.Id) { _modeQueue = null; return; }
            var next = q.Dequeue();
            var card = _game.FindAny(c.Id) ?? c;
            Dispatcher.BeginInvoke(new Action(() => UseAbility(card, next)), System.Windows.Threading.DispatcherPriority.Background);
        }

        /// <summary>"Choose two" / "Choose three" / "one or more": tick the modes (the menu stays open), then they're done one after the other.</summary>
        private void ChooseModes(GameCard c, List<Ability> modes, double x, double y)
        {
            int most = modes[0].ChooseCount;
            bool exactly = modes[0].ChooseExactly;
            var picked = new List<Ability>();
            var m = new ContextMenu { Placement = PlacementMode.MousePoint, StaysOpen = true };
            var go = new MenuItem { Header = "Resolve with the ticked modes", IsEnabled = false, FontWeight = FontWeights.SemiBold };
            string esc = modes[0].Escalate;
            m.Items.Add(new MenuItem
            {
                Header = (most >= 99 ? $"{c.ShownName}: choose one or more" : exactly ? $"{c.ShownName}: choose exactly {most}" : $"{c.ShownName}: choose up to {most}") +
                         (esc.Length > 0 ? $" (escalate: {esc} for each mode after the first)" : ""),
                IsEnabled = false,
            });
            foreach (var mode in modes)
            {
                var pick = mode;
                var mi = new MenuItem { Header = pick.Label, ToolTip = AbilityTip(c, pick), IsCheckable = true, StaysOpenOnClick = true };
                mi.Click += (_, _) =>
                {
                    if (mi.IsChecked) picked.Add(pick); else picked.Remove(pick);
                    go.IsEnabled = exactly ? picked.Count == most : picked.Count > 0 && picked.Count <= most;
                    go.Header = exactly && picked.Count != most ? $"Resolve (tick {most}: {picked.Count} ticked)" : "Resolve with the ticked modes";
                };
                m.Items.Add(mi);
            }
            m.Items.Add(new Separator());
            go.Click += (_, _) =>
            {
                m.IsOpen = false;
                // Each mode on its own, in the order printed: its own target, its own player (one at a time, as the rules say).
                var order = modes.Where(picked.Contains).Select((a, i) => CopyOf(a, i == 0)).ToList();
                var first = order[0];
                int extra = order.Count - 1;
                if (extra > 0 && esc.Length > 0)
                {
                    // Escalate: "Tap an untapped creature you control" is picked like any cost; anything else is noted for you to pay.
                    if (System.Text.RegularExpressions.Regex.IsMatch(esc, @"^Tap an untapped creature you control$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                        first.Choices.Add(new CostChoice(ChoiceKind.Tap, extra, "creature", Text: $"Escalate: tap {extra} untapped creature{(extra == 1 ? "" : "s")} you control"));
                    else _game.Note($"{c.ShownName}: escalate — pay {esc} {extra} time{(extra == 1 ? "" : "s")} (one for each mode after the first).");
                }
                _modeQueue = new Queue<Ability>(order.Skip(1));
                _modeCardId = c.Id;
                UseAbility(c, first);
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
            c.IsAbilityItem ||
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
                ChoiceKind.PutCounter => Me.Battlefield.Where(o => o.MergedInto == 0 && o.IsCreatureNow),
                ChoiceKind.RemoveCounter => Me.Battlefield.Where(o => o.MergedInto == 0 &&
                                                                 (choice.Counter.Length > 0 ? o.Counters.GetValueOrDefault(choice.Counter) > 0 : o.Counters.Count > 0)),
                _ => Me.Battlefield.Where(o => o.MergedInto == 0),
            };
            return pool.Where(o => !taken.Contains(o.Id) && (!choice.Other || o.Id != c.Id) &&
                                   !(choice.Kind is ChoiceKind.Discard or ChoiceKind.ExileFromGraveyard && o.Id == c.Id) &&
                                   Abilities.Fits(o, choice.Filter)).ToList();
        }

        /// <summary>
        /// A spell's additional costs as it's cast: for each ("discard a card", "sacrifice a creature"), a window of the cards that
        /// can pay it, pick exactly that many. Null: cancelled, or there isn't enough to pay with (then it can't be cast).
        /// </summary>
        private List<(ChoiceKind Kind, int Id)>? AskCastCosts(GameCard c)
        {
            var spell = Abilities.ReadSpell(c.ShownText, c.ShownName).FirstOrDefault();
            var result = new List<(ChoiceKind Kind, int Id)>();
            if (spell == null) return result;
            var taken = new List<int>();
            foreach (var choice in spell.Choices.Where(ch => !ch.Random && ch.Count < 999 && !ch.PerX &&
                                                             ch.Kind is ChoiceKind.Discard or ChoiceKind.Sacrifice or ChoiceKind.ExileFromGraveyard or ChoiceKind.ExileFromBattlefield or ChoiceKind.ReturnToHand or ChoiceKind.Tap))
            {
                var options = Candidates(c, choice, taken);
                string text = choice.Text.Replace("~", c.ShownName);
                if (options.Count < choice.Count)
                {
                    System.Windows.MessageBox.Show(this, $"{c.ShownName}: \"{text}\" needs {choice.Count}, and there {(options.Count == 1 ? "is" : "are")} {options.Count}.\n\nIt can't be cast without paying its costs: it stays in your hand.",
                                                   "Can't be cast", MessageBoxButton.OK, MessageBoxImage.Information);
                    return null;
                }
                Render();
                var dlg = new CardPickWindow(this, $"{c.ShownName}: as you cast it", $"{text}. Pick {choice.Count}. Cancel: don't cast it (it stays in your hand).",
                                             options, choice.Count, choice.Count);
                if (dlg.ShowDialog() != true || dlg.Picked.Count < choice.Count) return null;
                foreach (var id in dlg.Picked) { result.Add((choice.Kind, id)); taken.Add(id); }
            }
            return result;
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
                ChoiceKind.RemoveCounter => "Remove a counter from", ChoiceKind.PutCounter => "Put the counters on", ChoiceKind.Choose => "Choose", _ => "Return",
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
            // "Destroy up to one target artifact or enchantment" (Curious Farm Animals) and nothing on the table it could target:
            // it goes ahead with no target (picking none is allowed).
            if (!a.NeedsTwoTargets && System.Text.RegularExpressions.Regex.IsMatch(a.EffectText, @"\bup to one target\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) &&
                a.Effects.FirstOrDefault(e => e.On == EffectOn.Target) is { } aimedAt &&
                !_game.Seats.SelectMany(s => s.Battlefield).Any(o => o.MergedInto == 0 && a.TargetMismatch(o, aimedAt, Me.Index, _game.Seats, _game.ActiveSeat, c) == null))
            {
                _game.Note($"{c.ShownName}: nothing it can target, so no target (\"up to one\").");
                RunAbility(c, a, 0, x, paid);
                return;
            }
            _pendingAbility = (a, x, paid);
            // "Destroy target land" (Melt Terrain): the player first (opponents first), then a window of that player's lands that
            // fit: basic and nonbasic apart, tapped first, a line, then untapped (a pile on the table can't be told apart).
            if (!a.NeedsTwoTargets && LandTargetFilter(a) is { } landFilter)
            {
                var owners = _game.Seats.Where(s => s.Battlefield.Any(o => o.MergedInto == 0 && o.IsLandNow && Abilities.Fits(o, landFilter)))
                                  .OrderBy(s => s.Index == Me.Index ? 1 : 0).ThenBy(s => s.Index).ToList();
                if (owners.Count > 0)
                {
                    var m = new ContextMenu { Placement = PlacementMode.MousePoint };
                    m.Items.Add(new MenuItem { Header = $"{c.ShownName}: whose land?", IsEnabled = false });
                    foreach (var owner in owners)
                    {
                        var who = owner;
                        int count = who.Battlefield.Count(o => o.MergedInto == 0 && o.IsLandNow && Abilities.Fits(o, landFilter));
                        m.Items.Add(Item($"{(who.Index == Me.Index ? "Yours" : who.Name)} ({count} land{(count == 1 ? "" : "s")})", () => PickLandOf(c, who, landFilter)));
                    }
                    m.Items.Add(new Separator());
                    m.Items.Add(Item("Cancel", () => { _pendingAbility = null; Render(); }));
                    Render();
                    m.IsOpen = true;
                    return;
                }
            }
            StartPick(c, PickKind.Ability);
            if (_pick == null) _pendingAbility = null;                     // nothing to pick
        }

        /// <summary>That player's lands for a land target: basic and nonbasic apart, tapped first, then untapped.</summary>
        private void PickLandOf(GameCard c, Seat who, string landFilter)
        {
            var lands = who.Battlefield.Where(o => o.MergedInto == 0 && o.IsLandNow && Abilities.Fits(o, landFilter))
                           .OrderBy(o => o.IsBasicLand ? 0 : 1).ThenBy(o => o.Tapped ? 0 : 1).ThenBy(o => o.ShownName).ToList();
            var dlg = new CardPickWindow(this, $"{c.ShownName}: pick the target", $"{(who.Index == Me.Index ? "Your" : who.Name + "'s")} lands.", lands, 1, 1,
                                         caption: o => o.ShownName,
                                         groupOf: o => (o.IsBasicLand ? "Basic lands" : "Nonbasic lands", o.Tapped ? "Tapped" : "Untapped"));
            if (dlg.ShowDialog() != true || dlg.Picked.Count == 0 || _game.FindAny(dlg.Picked[0]) is not { } land) { _pendingAbility = null; Render(); return; }
            _pick = (c.Id, PickKind.Ability, false);
            _exactTarget = true;                                                 // picked in the window: no "Which one?" for its pile
            try { CompletePick(land); }
            finally { _exactTarget = false; }
        }

        /// <summary>The target was picked card by card (the land window): a pile on the table isn't asked about again.</summary>
        private bool _exactTarget;

        /// <summary>The kind of land an ability targets ("land", "nonbasic land"), or null when its target isn't a land.</summary>
        private static string? LandTargetFilter(Ability a)
        {
            foreach (var ef in a.Effects.Where(x => x.On == EffectOn.Target))
            {
                var m = System.Text.RegularExpressions.Regex.Match(ef.Text, @"\btarget ((?:(?:non)?basic |tapped |untapped |non\w+ )*)lands?\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (m.Success) return Abilities.FilterFor((m.Groups[1].Value.Replace("tapped ", "").Replace("untapped ", "") + "land").Trim());
            }
            return null;
        }

        /// <summary>Activate it, then do what's left: look at or search the library, discard, make a token by hand.</summary>
        private void RunAbility(GameCard c, Ability a, int target, int x, List<int>? paid = null,
                                List<(int Target, int Amount)>? spread = null, int target2 = 0, bool resolving = false)
        {
            // An activated ability goes on the stack (its costs paid now); either player can respond; R resolves it.
            if (!resolving && UsesStack(c, a))
            {
                _game.PutAbilityOnStack(Me, c, a, target, x, paid, spread, target2);
                if (_payMark >= 0) { _game.JoinUndoSince(_payMark); _payMark = -1; }
                Render();
                return;
            }
            var left = _game.Activate(Me, c, a, target, x, TokenFor, paid, card => FreeSpot(card.Lane, _game.Seats[card.Seat]), spread, target2, resolving ? 2 : 0);
            if (_payMark >= 0) { _game.JoinUndoSince(_payMark); _payMark = -1; }   // the mana tapped for it and the ability: one Undo
            foreach (var f in left)
            {
                switch (f.Kind)
                {
                    case EffectKind.Mana when f.What == "onecolor":
                    {
                        // "Add ten mana of any one color" (The Aetherspark's −10): pick the color.
                        var into = f.Seat >= 0 && f.Seat < _game.Seats.Count ? _game.Seats[f.Seat] : Me;
                        int amount = f.N;
                        var cm = new ContextMenu { Placement = PlacementMode.MousePoint };
                        cm.Items.Add(new MenuItem { Header = $"{c.ShownName}: add {amount} mana of one color", IsEnabled = false });
                        foreach (var (word, letter) in ColorLetters)
                        {
                            char l = letter;
                            cm.Items.Add(Item($"{char.ToUpperInvariant(word[0])}{word[1..]}  {{{l}}} × {amount}", () => _game.AddMana(into, new string(l, amount), c.ShownName)));
                        }
                        cm.IsOpen = true;
                        break;
                    }
                    case EffectKind.Mana when f.What.StartsWith("or:") && f.What.Length == 5:
                        AskManaSplit(c, f);
                        break;
                    case EffectKind.Villainous when f.Seat >= 0 && f.Seat < _game.Seats.Count:
                        AskVillainous(c, f);
                        break;
                    case EffectKind.LookTop when f.Seat >= 0 && f.Seat < _game.Seats.Count:
                        // "the top N cards of target player's library": that player's
                        if (_game.Seats[f.Seat].Library.Count > 0) OpenBrowser(Zone.Library, Math.Max(1, f.N), _game.Seats[f.Seat]);
                        break;
                    case EffectKind.Scry:
                    case EffectKind.Surveil:
                        if (Me.Library.Count > 0)
                        {
                            // Scry: each on top or the bottom; surveil: on top or into the graveyard. A look only, not a reveal.
                            bool surveil = f.Kind == EffectKind.Surveil;
                            var looked = Me.Library.Take(Math.Max(1, f.N)).ToList();
                            Render();
                            var sw = new ScryWindow(this, c.ShownName, looked, surveil);
                            if (sw.ShowDialog() == true) _game.ArrangeTop(Me, sw.TopCards, sw.Rest, surveil);
                            else _game.Note($"{c.ShownName}: {(surveil ? "surveil" : "scry")} {looked.Count}: all kept on top.");
                            Render();
                        }
                        break;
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
                    case EffectKind.Coin when f.What.StartsWith("show:"):
                    case EffectKind.Die when f.What.StartsWith("show:"):
                    {
                        // The coins and dice the card says, tumbling, then what they came up (the log has it too).
                        var results = f.What[5..].Split(',', StringSplitOptions.RemoveEmptyEntries);
                        Render();
                        new RollWindow(this, c.ShownName, f.Text, results, f.Kind == EffectKind.Die ? f.N : 0).ShowDialog();
                        break;
                    }
                    case EffectKind.Proliferate:
                    {
                        // "Proliferate X times": each time, the window (your side first, switch sides freely), then one more of each counter.
                        for (int time = 1; time <= Math.Max(1, f.N); time++)
                        {
                            var (perms, players) = _game.ProliferateChoices();
                            Render();
                            if (perms.Count == 0 && players.Count == 0) { _game.Note($"{c.ShownName}: nothing has counters to proliferate."); break; }
                            var seatsInOrder = _game.Seats.OrderBy(s2 => s2.Index == Me.Index ? 0 : 1).ToList();
                            var pw = new ProliferateWindow(this, c.ShownName, time, Math.Max(1, f.N), Me, seatsInOrder, perms, players, o => Picture(o));
                            if (pw.ShowDialog() == true) _game.Proliferate(c.ShownName, pw.Cards.ToList(), pw.Players.ToList());
                            else _game.Note($"{c.ShownName}: proliferate {time}: nothing chosen.");
                            Render();
                        }
                        break;
                    }
                    case EffectKind.ExileTop when f.What == "playable" && f.Choices is { Count: > 0 } exiledIds:
                    {
                        // "Choose one. You may play that card this turn" (Chandra, Flameshaper): the pick goes with the hand, marked.
                        var exiled = exiledIds.Select(id => _game.FindAny(id)).Where(o => o != null).Select(o => o!).ToList();
                        Render();
                        var dlg = new CardPickWindow(this, $"{c.ShownName}: choose one", "Choose one of the exiled cards. You may play it this turn " +
                                                     "(it waits with your hand, marked Playable this turn; its cost is paid as usual). The others stay in exile.", exiled, 1, 1);
                        if (dlg.ShowDialog() == true && dlg.Picked.Count > 0 && _game.FindAny(dlg.Picked[0]) is { } chosen) _game.MakePlayable(chosen);
                        else _game.Note($"{c.ShownName}: no card chosen: all three stay in exile.");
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
                        DiscardWindow(c, _game.Seats[f.Seat], f.N, f.Text);     // "Target opponent discards three cards": that player picks exactly three
                        break;
                    case EffectKind.Discard:
                        if (Me.Hand.Count > 0)
                        {
                            // "Discard up to two cards", "discard any number of cards": your pick. "Any number of target players each discard a card"
                            // (Ral's −1): that's players, and each discards exactly one.
                            bool upTo = System.Text.RegularExpressions.Regex.IsMatch(f.Text, @"\bdiscards? (?:up to \w+|any number of) cards?", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                            _discardDown = Math.Min(f.N, Me.Hand.Count);
                            _discardCount = 0;
                            _afterDiscard = null;
                            _discardMust = !upTo;
                            _discardWhy = upTo ? $"{c.ShownName}: click up to {_discardDown} card{(_discardDown == 1 ? "" : "s")} to discard, then Done."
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
                            bool may = f.Text.StartsWith("You may", StringComparison.OrdinalIgnoreCase);   // Manhole Missile: none is fine
                            int need = Math.Min(Math.Max(1, f.N), Me.Hand.Count);
                            Render();
                            var dlg = new CardPickWindow(this, $"{c.ShownName}: {(bottom ? "on the bottom" : "on top")} of your library",
                                may ? $"You may pick {need} card{(need == 1 ? "" : "s")} from your hand to put on the {(bottom ? "bottom" : "top")} of your library (none is fine)."
                                    : $"Pick {need} card{(need == 1 ? "" : "s")} from your hand to put on the {(bottom ? "bottom" : "top")} of your library.",
                                Me.Hand.ToList(), may ? 0 : need, need, need > 1 ? (bottom ? "The first one you pick goes to the bottom first." : "The first one you pick ends up on top.") : "");
                            if (dlg.ShowDialog() == true)
                            {
                                var chosen = dlg.Picked.Select(id => Me.Find(id)).Where(o => o != null).Select(o => o!).ToList();
                                if (!bottom) chosen.Reverse();                                   // the first picked ends up on top
                                foreach (var o in chosen) _game.Move(o, Zone.Library, bottom ? Place.Bottom : Place.Top);
                                _game.LastDid = chosen.Count > 0;                                // "If you do, draw a card" reads this
                                Render();
                            }
                            else if (may) _game.LastDid = false;
                            else _game.Note($"{c.ShownName}: put {need} card{(need == 1 ? "" : "s")} from your hand on the {(bottom ? "bottom" : "top")} of your library yourself.");
                        }
                        else if (f.Text.StartsWith("You may", StringComparison.OrdinalIgnoreCase)) _game.LastDid = false;   // no card to put back
                        break;
                    case EffectKind.Token:
                        _game.Note($"Make it yourself: {f.N} × {f.Token?.Describe} (Tokens ▾ → Any Token…): the card pool has no token that matches.");
                        break;
                    case EffectKind.Mana:
                        _game.Note($"{c.ShownName}: {f.Text}. Add it to the pool (click the colors beside your life).");
                        break;
                }
            }
            // The rest of the card waits for the choice just asked (printed order): it goes on once that's answered.
            var cont = left.FirstOrDefault(f => f.Kind == EffectKind.Continue);
            Action? then = cont == null ? null : () => RunRest(cont);
            // Edicts with a choice: each player chooses what they sacrifice, one after the other.
            var sacAsks = left.Where(f => f.Kind == EffectKind.OpponentSacrifices && f.Choices != null).ToList();
            if (then != null && sacAsks.Count > 0) { ChooseSacrifices(sacAsks, 0, then); then = null; }
            else ChooseSacrifices(sacAsks, 0);
            if (then != null && _discardDown > 0)
            {
                // Your own discard is clicked in the hand: the rest goes on once it's done.
                var before = _afterDiscard;
                _afterDiscard = () => { before?.Invoke(); RunRest(cont!); };
                then = null;
            }
            // The last time counter came off a suspended card (Greater Gargadon): it's cast now.
            if (_game.SuspendReady.Count > 0) Dispatcher.BeginInvoke(new Action(AskSuspended), System.Windows.Threading.DispatcherPriority.Background);
            if (then != null) then();
            else if (cont == null) NextMode(c);                              // "choose two": the next mode
        }

        /// <summary>
        /// Whether an ability goes on the stack: an activated ability (its own costs: {T}, mana, loyalty, sacrifice …) while spells go
        /// on the stack too (⚙ Table). Mana abilities don't (they're not on the stack), nor what's done from a reminder.
        /// </summary>
        private bool UsesStack(GameCard c, Ability a) =>
            S.StackFirst && S.UseAbilities == AbilityUse.Do && !a.Continued && (a.CostText.Length > 0 || a.Triggered) &&
            a.Kind is AbilityKind.Activated or AbilityKind.Loyalty or AbilityKind.Equip or AbilityKind.Cycling &&
            !(a.Effects.Count > 0 && a.Effects.All(e => e.Kind == EffectKind.Mana)) &&
            _game.Seats[c.Seat].ZoneOf(c) is Zone.Battlefield or Zone.Hand or Zone.Graveyard;

        /// <summary>An ability on the stack resolves: it leaves the stack and does what it says (its costs were paid as it was activated).</summary>
        /// <summary>"You may have ~ enter as a copy of any creature (you control)": which one, in a window. Null: none (it enters as itself).</summary>
        private GameCard? PickCopy(GameCard c, string copyKind)
        {
            bool yoursOnly = copyKind.EndsWith(" you control");
            string kindOnly = yoursOnly ? copyKind[..^" you control".Length] : copyKind;
            var copyable = _game.Seats.SelectMany(s2 => s2.Battlefield)
                                .Where(o => o.MergedInto == 0 && o.Id != c.Id && (!yoursOnly || o.Seat == c.Seat) &&
                                            (kindOnly == "permanent" || Abilities.Fits(o, kindOnly))).ToList();
            if (copyable.Count == 0) return null;
            var dlg = new CardPickWindow(this, $"{c.ShownName}: enter as a copy", $"{c.ShownName} may enter as a copy of any {copyKind} on the battlefield. Pick it (None: it enters as itself).",
                                         copyable, 0, 1, caption: o => o.FaceDown ? "Face-down 2/2" : $"{o.ShownName} ({_game.Seats[o.Seat].Name})");
            return dlg.ShowDialog() == true && dlg.Picked.Count > 0 ? _game.FindAny(dlg.Picked[0]) : null;
        }

        /// <summary>
        /// Put a card straight onto the battlefield (searched for, from the graveyard …: not cast). A Mirror Image still
        /// may enter as a copy, so it asks which first (and doesn't die as a 0/0).
        /// </summary>
        private void PutStraightOn(GameCard c)
        {
            var at = SpotFor(c);                                                  // a basic land onto its pile; anything else the next free spot in its lane
            if (!c.FaceDown && S.UseAbilities != AbilityUse.Off && CardRules.EntersAsCopy(c) is { } copyKind && PickCopy(c, copyKind) is { } copyOf)
                _game.PutAsCopy(c, copyOf, at.X, at.Y);
            else
                _game.Move(c, Zone.Battlefield, Place.Top, at.X, at.Y);
        }

        private void ResolveAbilityItem(GameCard item)
        {
            int mark = _game.UndoMark;
            _resolveMark = mark;                                             // joined with what it asks (Render, once it's answered)
            var sa = _game.StackAbility(item);
            _game.RemoveAbilityItem(item);
            if (sa is not { } r) { _game.Note($"{item.ShownName}: the table can't find what it does any more (do it yourself)."); Render(); return; }
            RunAbility(r.Source, r.Ability, r.Target, r.X, null, r.Spread, r.Target2, resolving: true);
            _game.JoinUndoSince(mark);
            Render();
        }

        /// <summary>The undo mark of the ability item resolving now (-1: none): its follow-up choices join its Undo.</summary>
        private int _resolveMark = -1;

        /// <summary>What's left of a card after a choice was answered: done now, in printed order.</summary>
        private void RunRest(Game.AbilityFollowUp cont)
        {
            if (_game.Continue(cont) is not { } r) { Render(); return; }
            RunAbility(r.Source, r.More, r.Target, r.X, null, null, r.Target2);
            Render();
        }

        /// <summary>
        /// "Target opponent discards three cards" (Cruel Ultimatum): their hand in a window, and that player picks exactly
        /// that many (all of it when they have fewer).
        /// </summary>
        private void DiscardWindow(GameCard source, Seat who, int count, string text)
        {
            if (who.Hand.Count == 0) { _game.Note($"{who.Name}'s hand is empty: nothing to discard."); return; }
            int need = Math.Min(Math.Max(1, count), who.Hand.Count);
            bool upTo = text.Contains("up to", StringComparison.OrdinalIgnoreCase);
            Render();
            var dlg = new CardPickWindow(this, $"{source.ShownName}: {who.Name} discards",
                $"{text.Replace("~", source.ShownName)}. {who.Name} picks {(upTo ? "up to " : "")}{need} card{(need == 1 ? "" : "s")} from {(who.IsYou ? "your" : "their")} hand.",
                who.Hand.ToList(), upTo ? 0 : need, need, must: !upTo);
            if (dlg.ShowDialog() == true)
            {
                foreach (var id in dlg.Picked)
                    if (who.Find(id) is { } d) _game.Move(d, Zone.Graveyard);
            }
            else if (!upTo) _game.Note($"{source.ShownName}: {who.Name} still discards {need} card{(need == 1 ? "" : "s")} (do it from their hand).");
            Render();
        }

        /// <summary>"Each opponent sacrifices a creature": the player picks which (a menu of the ones that qualify), then the next player.</summary>
        private void ChooseSacrifices(List<Game.AbilityFollowUp> asks, int index, Action? then = null)
        {
            if (index >= asks.Count) { then?.Invoke(); return; }
            var f = asks[index];
            var choices = f.Choices!.Select(id => _game.FindAny(id)).Where(o => o != null).Select(o => o!).ToList();
            if (choices.Count == 0 || f.Seat < 0 || f.Seat >= _game.Seats.Count) { ChooseSacrifices(asks, index + 1, then); return; }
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
                    // "You gain life equal to that creature's toughness" (Consuming Vapors): from the one they picked.
                    int? stat = f.What.EndsWith(":power") ? pick.PowerNow : f.What.EndsWith(":toughness") ? pick.ToughnessNow : f.What.EndsWith(":mana value") ? (int)pick.Card.ManaValue : null;
                    _game.Move(pick, Zone.Graveyard);
                    if (stat is int life && life > 0 && f.What.StartsWith("gain:")) { _game.ChangeLife(Me, life); _game.Note($"{f.Text}: you gain {life} life ({pick.ShownName})."); }
                    else if (stat is int loss && loss > 0 && f.What.StartsWith("lose:")) { _game.ChangeLife(Me, -loss); _game.Note($"{f.Text}: you lose {loss} life ({pick.ShownName})."); }
                    if (f.N > 1)
                    {
                        var rest = f with { N = f.N - 1, Choices = f.Choices!.Where(id => id != pick.Id).ToList() };
                        asks[index] = rest;
                        ChooseSacrifices(asks, index, then);
                    }
                    else ChooseSacrifices(asks, index + 1, then);
                };
                m.Items.Add(mi);
            }
            m.Items.Add(new Separator());
            m.Items.Add(Item("They'll do it themselves", () => ChooseSacrifices(asks, index + 1, then)));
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
            List<int> picked;
            if (fits.Select(o => o.Card.Name).Distinct().Count() == 1)
            {
                // Only one kind of card it can find (a basic Plains, Loyal Warhound): no choice to make, so the table takes it.
                picked = fits.Take(max).Select(o => o.Id).ToList();
                _game.Note($"{source.ShownName}: found {(picked.Count == 1 ? "a" : picked.Count.ToString())} {fits[0].ShownName} (the only kind it can find); {(picked.Count == 1 ? "it goes" : "they go")} {dest}.");
            }
            else
            {
                var dlg = new CardPickWindow(this, $"{source.ShownName}: search your library", $"Only the {what} cards it allows. They go {dest}.", fits, 0, max);   // a search may find nothing (your call)
                if (dlg.ShowDialog() != true || dlg.Picked.Count == 0) { _game.Note($"{source.ShownName}: nothing found (your call)."); return true; }
                picked = dlg.Picked.ToList();
            }
            foreach (var id in picked)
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
                // "with haste": a token without it (a Goblin that "can't block") is a poor match, even the deck's own (it would be sick).
                if (spec.With.Length > 0)
                {
                    bool hasIt = text.Contains(spec.With.TrimStart('"', '“', '\'').Split(' ')[0], StringComparison.OrdinalIgnoreCase);
                    score += hasIt ? 4 : -8;
                    if (!hasIt && text.Trim().Length > 0 && !text.TrimStart().StartsWith("(")) score -= 4;   // rules of another token: worse than a plain one (the table adds a keyword it lacks)
                }
                else if (text.Trim().Length == 0 || text.StartsWith("(")) score += 2;                 // a plain token for a plain description
                // A two-sided token ("Vampire // Treasure") matched by its other side: a one-sided Treasure first. And a colored
                // token for a colorless one with no size ("two Treasure tokens"): not it.
                if (name.Contains(" // ")) score -= 4;
                if (colors.Length == 0 && have.Length > 0 && spec.Power.Length == 0) score -= 3;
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
                    if (s >= 0 && PlaytestDecks.NoRealPicture(t.ScryfallId)) s -= 1;            // a printing with a real picture first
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
