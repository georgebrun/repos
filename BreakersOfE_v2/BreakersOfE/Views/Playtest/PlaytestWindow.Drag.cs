using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BreakersOfE.Playtest;

namespace BreakersOfE.Views.Playtest
{
    // The mouse at the table: hover shows a card in the side panel, a click
    // selects it (PlaytestWindow.Select.cs), a double-click zooms it, and a
    // card dragged onto the battlefield, the hand or a pile goes there.
    // Part of PlaytestWindow (same class).
    public partial class PlaytestWindow
    {
        private sealed class DragState
        {
            public int Id;
            public Zone From;
            public Point Start;
            public Point Grab;
            public bool Started;
            public FrameworkElement Source = null!;
            public Image? Ghost;
        }

        private DragState? _drag;

        /// <summary>Give a card's picture its mouse: hover, press (drag or double-click), right-click.</summary>
        private void Hook(FrameworkElement v, GameCard c, Zone zone)
        {
            int id = c.Id;
            v.MouseEnter += (_, _) =>
            {
                // In the hand, the card under the mouse goes by position (HandArea_MouseMove), not by which picture is on top.
                if (zone == Zone.Hand || _drag?.Started == true) return;
                // A card with things attached (or one of them): fan them out; the fan then follows the mouse itself.
                if (zone == Zone.Battlefield && FanHostOf(id) is int host)
                {
                    if (_fanHostId == host) return;
                    _fanHostId = host;
                    _hoverId = 0;                                // so the card is taken up again below
                }
                if (_hoverId == id) { ShowInPanel(Find(id)); return; }      // back on the same card: grow it again
                _hoverId = id;
                ShowInPanel(Find(id));
                QueueRender();                                   // the gold edge moves to this card
            };
            _visuals[id] = v;
            v.MouseLeave += (_, _) => { if (zone != Zone.Hand) HoverLeft(id); };
            v.MouseLeftButtonDown += (_, e) => CardDown(id, zone, v, e);
            v.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                ShowCardMenu(id, zone, v);
            };
        }

        /// <summary>The menu a click opens, held back a moment so a double-click can zoom instead.</summary>
        private System.Windows.Threading.DispatcherTimer? _clickMenu;

        private void QueueClickMenu(int id, Zone zone, FrameworkElement at)
        {
            _clickMenu?.Stop();
            _clickMenu = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Min(400, Math.Max(150, NativeDoubleClickTime()))) };
            _clickMenu.Tick += (_, _) =>
            {
                _clickMenu?.Stop();
                if (_selectedId == id && _drag == null && Find(id) != null) ShowCardMenu(id, zone, at.IsVisible ? at : Root);
            };
            _clickMenu.Start();
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetDoubleClickTime();

        private static int NativeDoubleClickTime()
        {
            try { return (int)GetDoubleClickTime(); }
            catch { return 300; }
        }

        private void CardDown(int id, Zone zone, FrameworkElement v, MouseButtonEventArgs e)
        {
            e.Handled = true;
            // Choosing what to attach to / mutate onto: a battlefield card answers; anything else stops.
            if (_pick != null)
            {
                if (zone == Zone.Battlefield && Find(id) is { } target) CompletePick(target);
                else CancelPick();
                return;
            }
            if (e.ClickCount == 2)
            {
                _clickMenu?.Stop();                              // the second click of a double-click: no menu, just the zoom
                _drag = null;
                Zoom(Find(id));                                  // a double-click only ever shows the card
                return;
            }
            // End of turn with too many cards: a click discards.
            if (zone == Zone.Hand && _discardDown > 0)
            {
                if (Find(id) is { } extra) DiscardForHandSize(extra);
                return;
            }
            // After a mulligan: a click puts the card on the bottom.
            if (zone == Zone.Hand && Me.BottomPending > 0)
            {
                if (Find(id) is { } bottom) _game.PutOnBottom(Me, bottom);
                return;
            }
            _drag = new DragState
            {
                Id = id, From = zone, Start = e.GetPosition(Root), Grab = e.GetPosition(v), Source = v,
            };
        }

        private void Window_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (_drag == null) { HoverWatch(); return; }
            if (e.LeftButton != MouseButtonState.Pressed) { CancelDrag(); return; }
            var p = e.GetPosition(Root);
            if (!_drag.Started)
            {
                if ((p - _drag.Start).Length < 5) return;           // not a drag yet (a click)
                var c = Find(_drag.Id);
                if (c == null) { _drag = null; return; }
                _drag.Started = true;
                // The floating card is table-size, held where it was grabbed.
                double sw = Math.Max(1, _drag.Source.ActualWidth), sh = Math.Max(1, _drag.Source.ActualHeight);
                _drag.Grab = new Point(_drag.Grab.X * CardW / sw, _drag.Grab.Y * CardH / sh);
                _drag.Ghost = new Image
                {
                    Source = Picture(c), Width = CardW, Height = CardH, Stretch = Stretch.Fill,
                    Opacity = 0.85, IsHitTestVisible = false,
                };
                DragLayer.Children.Add(_drag.Ghost);
                ActionLayer.Children.Clear();
                HoverLayer.Children.Clear();
                _drag.Source.Opacity = 0.3;
                Root.CaptureMouse();
            }
            Canvas.SetLeft(_drag.Ghost!, p.X - _drag.Grab.X);
            Canvas.SetTop(_drag.Ghost!, p.Y - _drag.Grab.Y);
        }

        private void Window_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_drag == null) return;
            var d = _drag;
            _drag = null;
            if (!d.Started)
            {
                Select(d.Id);                                        // a click selects (a pile's own click still opens it)
                // ...and opens its actions as a menu at the card (a double-click zooms instead).
                if (d.From is Zone.Hand or Zone.Battlefield or Zone.Stack or Zone.Command or Zone.Library) QueueClickMenu(d.Id, d.From, d.Source);
                return;
            }
            e.Handled = true;                                        // a drop isn't a click on what's under it
            DragLayer.Children.Clear();
            Root.ReleaseMouseCapture();
            var p = e.GetPosition(Root);
            try
            {
                DropCard(d, p, new Point(p.X - d.Grab.X, p.Y - d.Grab.Y), Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            }
            finally
            {
                Render();
            }
        }

        private void CancelDrag()
        {
            bool started = _drag?.Started == true;
            _drag = null;
            DragLayer.Children.Clear();
            if (Mouse.Captured == Root) Root.ReleaseMouseCapture();
            if (started) Render();
        }

        /// <summary>Is the point (in Root's coordinates) over this element?</summary>
        private bool Over(FrameworkElement fe, Point p)
        {
            if (!fe.IsVisible) return false;
            var q = Root.TranslatePoint(p, fe);
            return q.X >= 0 && q.Y >= 0 && q.X <= fe.ActualWidth && q.Y <= fe.ActualHeight;
        }

        private void DropCard(DragState d, Point p, Point topLeft, bool shift)
        {
            var c = Find(d.Id);
            if (c == null) return;
            if (Over(LibraryPile, p)) _game.Move(c, Zone.Library, shift ? Place.Bottom : Place.Top);
            else if (Over(GraveyardPile, p)) _game.Move(c, Zone.Graveyard);
            else if (Over(ExilePile, p)) _game.Move(c, Zone.Exile);
            else if (Over(CommandPile, p)) { if (c.IsCommander) _game.Move(c, Zone.Command); }
            else if (Over(StackPanelBox, p)) _game.Move(c, Zone.Stack);
            else if (HandArea.Parent is FrameworkElement hand && Over(hand, p)) _game.Move(c, Zone.Hand);
            else if (Over(Field, p) && CardAt(p, c.Id) is { } onto && (c.IsAura || c.IsEquipment || (c.HasMutate && d.From == Zone.Hand)) &&
                     onto.AttachedTo != c.Id)
            {
                // Dropped onto a card: an Aura or Equipment attaches; a mutate card from the hand mutates.
                if (c.HasMutate && d.From == Zone.Hand && onto.IsCreatureNow) MutateOnto(c, onto);
                else AttachTo(c, onto);
            }
            else if (Over(Field, p))
            {
                var fp = Root.TranslatePoint(topLeft, Field);
                double fw = Math.Max(1, Field.ActualWidth - CardW), fh = Math.Max(1, Field.ActualHeight - CardH);
                double x = Math.Clamp(fp.X / fw, 0, 1), y = Math.Clamp(fp.Y / fh, 0, 1);
                if (d.From == Zone.Battlefield && PileOf(c) is { Count: > 1 } pile) _game.RepositionMany(Me, pile, x, y);
                else if (d.From == Zone.Battlefield && c.AttachedTo != 0) _game.Unattach(c, x, y);     // dragged off its card
                else if (d.From == Zone.Battlefield) _game.Reposition(c, x, y);
                else PlayCard(c, x, y);
            }
        }

        /// <summary>
        /// Onto the battlefield: a modal double-faced card asks which face; no
        /// place given = the next free spot (lands along the bottom, the rest along the top).
        /// </summary>
        private void PlayCard(GameCard c, double? x = null, double? y = null, bool faceDown = false, bool tapped = false)
        {
            // "You can't cast creature spells", "Your opponents can't cast spells during your turn", "You can't play lands".
            if (_game.CantCastWhy(Me, c) is { } cant)
            {
                MessageBox.Show(this, cant, $"{c.ShownName} can't be {(c.IsLandNow ? "played" : "cast")} now", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            bool back = false;
            if (c.IsModal && !faceDown)
            {
                var pick = ModalFaceDialog.Ask(this, c.Card, FacePicture(c.Card, false), FacePicture(c.Card, true));
                if (pick == null) return;
                back = pick == 1;
            }
            // Cast from the hand or the command zone: what to tap for it (⚙ Table → Assists).
            var castFrom = Me.ZoneOf(c);
            int undoMark = _game.UndoMark;                                       // paying and casting: one Undo (the lands untap too)
            // Suspend N—{cost}: cast it, or suspend it (pay the suspend cost, exile it with N time counters; that isn't casting it).
            if (!faceDown && castFrom == Zone.Hand &&
                System.Text.RegularExpressions.Regex.Match(c.ShownText ?? "", @"(?m)^Suspend (\d+)—((?:\{[^}]+\})+)") is { Success: true } sus)
            {
                int counters = int.Parse(sus.Groups[1].Value);
                string susCost = sus.Groups[2].Value;
                var r = MessageBox.Show(this,
                    $"{c.ShownName} has suspend.\n\nYes: cast it for its mana cost.\nNo: suspend it: pay {susCost} and exile it with {counters} time counters " +
                    "(one comes off at each of your upkeeps; with the last, it's cast free).",
                    $"Cast or suspend {c.ShownName}?", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (r == MessageBoxResult.Cancel) return;
                if (r == MessageBoxResult.No)
                {
                    if (S.AskToPay)
                    {
                        var (sources, unusable) = PaySources(null, c.Id);
                        var pay = new ManaPayDialog(this, c, false, 0, new Dictionary<string, int>(Me.Mana), sources, susCost, "Pay the suspend cost", unusable: unusable);
                        pay.ShowDialog();
                        if (pay.Result == ManaPayDialog.Outcome.Cancel) return;
                        if (pay.Result == ManaPayDialog.Outcome.Pay) _game.PayForSpell(Me, c, pay.Cost, pay.Taps);
                    }
                    if (Me.Find(c.Id) is { } toExile && Me.ZoneOf(toExile) == Zone.Hand)
                    {
                        _game.Move(toExile, Zone.Exile);
                        _game.AddCounters(toExile, "time", counters);
                        _game.Note($"{toExile.ShownName} is suspended with {counters} time counters.");
                    }
                    _game.JoinUndoSince(undoMark);
                    Render();
                    return;
                }
            }
            // An instant or sorcery's additional costs (discard a card, sacrifice a creature …): chosen now, before the mana.
            // Cancel (or not enough to pay with): it isn't cast.
            List<(ChoiceKind Kind, int Id)>? castCosts = null;
            if (!faceDown && S.StackFirst && S.UseAbilities == AbilityUse.Do && (castFrom is Zone.Hand or Zone.Command or Zone.Exile or Zone.Library || castFrom == Zone.Graveyard && c.PlayableTurn == _game.Turn) &&
                (back ? c.FaceType(1) : c.FaceType(0)) is var castType && (castType.Contains("Instant", StringComparison.OrdinalIgnoreCase) || castType.Contains("Sorcery", StringComparison.OrdinalIgnoreCase)))
            {
                castCosts = AskCastCosts(c);
                if (castCosts == null) return;
            }
            // "Gift a card" (Dawn's Truce): the gift is promised (or not) as it's cast, not as it resolves.
            bool? gift = null;
            if (!faceDown && S.StackFirst && S.UseAbilities == AbilityUse.Do && (castFrom is Zone.Hand or Zone.Command or Zone.Exile or Zone.Library || castFrom == Zone.Graveyard && c.PlayableTurn == _game.Turn) &&
                Abilities.ReadSpell(c.ShownText ?? "", c.ShownName).FirstOrDefault(a => a.Gift.Length > 0) is { } giftSpell)
            {
                var r = MessageBox.Show(this,
                    $"{c.ShownName}: promise the gift ({giftSpell.Gift}) to an opponent?\n\nYes: promised (they get it first, then the spell does more).\nNo: not promised.",
                    "Gift", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (r == MessageBoxResult.Cancel) return;
                gift = r == MessageBoxResult.Yes;
            }
            bool playable = castFrom is Zone.Exile or Zone.Graveyard && c.PlayableTurn == _game.Turn ||  // "you may play that card this turn" (Chandra, Flameshaper)
                            castFrom == Zone.Library && _game.PlayableFromTop(Me).Any(t => t.Id == c.Id);   // "from the top of your library"
            if (!faceDown && S.AskToPay && (castFrom is Zone.Hand or Zone.Command || playable) && LaneOf(c, back) != Lane.Land &&
                (ManaPayment.CostOf(c, back) is { Length: > 0 } printed && (printed != "{0}" || ManaPayment.CostChanges(c, back, Me, _game.Seats).Change > 0)   // {0} (Pact of Negation): nothing to pay
                 || ManaPayment.HasX(c, back) || castFrom == Zone.Command && Me.CommanderTax(c) > 0))
            {
                var (sources, unusable) = PaySources(c, c.Id);
                // Cards on the table that make it cost more or less (The Earth Crystal, Thalia …).
                var (change, why) = ManaPayment.CostChanges(c, back, Me, _game.Seats);
                if (why.Count > 0) _game.Note($"{c.FaceName(back ? 1 : 0)} costs: " + string.Join(", ", why) + ".");
                // "X can't be greater than the greatest toughness among creatures you control" (Soul Immolation): the most X can be.
                string capPhrase = c.IsInstantOrSorceryNow ? Abilities.ReadSpell(c.ShownText ?? "", c.ShownName).FirstOrDefault()?.XMax ?? "" : "";
                int? xMax = capPhrase.Length > 0 ? _game.XCap(Me, capPhrase) : null;
                var dlg = new ManaPayDialog(this, c, back, (castFrom == Zone.Command ? Me.CommanderTax(c) : 0) + change, new Dictionary<string, int>(Me.Mana), sources,
                                            xMax: xMax, xNote: xMax is int xm ? $"X can't be greater than {capPhrase} ({xm})." : "",
                                            unusable: unusable, shortIsHouseRule: S.CantPay == CantPayCast.ToGraveyard);
                dlg.ShowDialog();
                if (dlg.Result == ManaPayDialog.Outcome.Cancel) return;                     // not cast: it stays where it was, nothing tapped
                if (dlg.Result == ManaPayDialog.Outcome.Pay) _game.PayForSpell(Me, c, dlg.Cost, dlg.Taps);
                if (Me.Find(c.Id) is not { } still || Me.ZoneOf(still) != castFrom) return;    // gone while paying
                if (dlg.Result == ManaPayDialog.Outcome.Pay && dlg.Short > 0 && S.CantPay == CantPayCast.ToGraveyard)
                {
                    // House rule: the cost couldn't be paid; what was tapped is spent and the spell goes to the graveyard (as if countered).
                    _game.Move(still, Zone.Graveyard);
                    _game.Note($"{still.ShownName} couldn't be paid for (short by {dlg.Short}): the mana is spent and it goes to the graveyard (house rule, ⚙ Table → Assists).");
                    _game.JoinUndoSince(undoMark);
                    _game.JoinManaBefore(undoMark);
                    Render();
                    return;
                }
                c = still;
                if (ManaPayment.HasX(c, back)) c.ChosenX = dlg.X;                  // its effects use this X: not asked again
            }
            // From the hand: an Aura needs its target as it's cast; a mutate card may mutate (your choice).
            if (!faceDown && Me.ZoneOf(c) == Zone.Hand)
            {
                if (LaneOf(c, back) != Lane.Land && (back ? c.FaceType(1) : c.FaceType(0)).Contains("Aura", StringComparison.OrdinalIgnoreCase))
                {
                    StartPick(c, PickKind.Attach, back);
                    return;
                }
                if (c.HasMutate && Me.Battlefield.Any(o => o.IsCreatureNow && o.MergedInto == 0))
                {
                    var r = System.Windows.MessageBox.Show(this, $"Mutate {c.FaceName(0)} onto a creature?\n\nYes: pick the creature.\nNo: cast it on its own.",
                        "Mutate", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                    if (r == MessageBoxResult.Cancel) return;
                    if (r == MessageBoxResult.Yes) { StartPick(c, PickKind.Mutate, back); return; }
                }
            }
            // Cast face down from the hand (morph, disguise …): a 2/2 for {3}, less for "Face-down creature spells you cast cost {1} less"
            // (Obscuring Aether). Paid in the pay window like any spell.
            bool morphCast = faceDown && castFrom == Zone.Hand &&
                             System.Text.RegularExpressions.Regex.IsMatch(c.Card.OracleText ?? "", @"(?m)^(Morph|Megamorph|Disguise)\b");
            if (morphCast && S.AskToPay && S.TapForMana)
            {
                int less = Me.Battlefield.Where(o => o.MergedInto == 0 && !o.FaceDown && !o.LostAbilities)
                                         .Sum(o => System.Text.RegularExpressions.Regex.Matches(o.ShownText ?? "", @"Face-down creature spells you cast cost \{(\d+)\} less", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                                                               .Sum(m => int.Parse(m.Groups[1].Value)));
                int generic = Math.Max(0, 3 - less);
                if (generic > 0)
                {
                    string fdCost = "{" + generic + "}";
                    var (sources, unusable) = PaySources(null, c.Id);
                    var pay = new ManaPayDialog(this, c, false, 0, new Dictionary<string, int>(Me.Mana), sources, fdCost, "Cast it face down (a 2/2)", unusable: unusable);
                    pay.ShowDialog();
                    if (pay.Result == ManaPayDialog.Outcome.Cancel) return;
                    if (pay.Result == ManaPayDialog.Outcome.Pay) _game.PayForSpell(Me, c, fdCost, pay.Taps);
                    if (Me.Find(c.Id) is not { } stillFd || Me.ZoneOf(stillFd) != castFrom) return;
                    c = stillFd;
                }
            }
            if (x == null || y == null)
                (x, y) = SpotFor(c, back, faceDown);                      // its lane, or its pile (basic lands)
            // Every spell goes on the stack first (⚙ Table), to be resolved (R). A land isn't cast:
            // it goes straight onto the battlefield, and so does a card put down face down (but a morph or disguise card
            // cast face down is a spell: on the stack, a 2/2 nobody else can read).
            string type = back ? c.FaceType(1) : c.FaceType(0);
            bool isLand = type.Contains("Land", StringComparison.OrdinalIgnoreCase);
            bool instant = type.Contains("Instant", StringComparison.OrdinalIgnoreCase) || type.Contains("Sorcery", StringComparison.OrdinalIgnoreCase);
            if (!isLand && (!faceDown || morphCast) && S.StackFirst)
            {
                _game.Move(c, Zone.Stack, backUp: back, faceDown: faceDown, tapped: tapped && !instant);
                if (gift is bool g && Me.Find(c.Id) is { } giftCard) { giftCard.GiftPromised = g; _game.Note($"{c.ShownName}: the gift is {(g ? "promised" : "not promised")}."); }
                if (castCosts is { Count: > 0 } && Me.Find(c.Id) is { } onStack) _game.PayCastCosts(Me, onStack, castCosts);
            }
            else if (instant && !faceDown) _game.Move(c, Zone.Graveyard);
            else
            {
                // A land played: one a turn, more when something allows it (then it just goes); past that, asked.
                bool landPlay = isLand && !faceDown;
                if (landPlay && _game.LandPlayOverWhy(Me) is { } over &&
                    MessageBox.Show(this, $"{over}.\n\nPlay {c.ShownName} anyway?", "Land for the Turn", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;
                _game.Move(c, Zone.Battlefield, Place.Top, x.Value, y.Value, backUp: back, faceDown: faceDown, tapped: tapped);
                if (landPlay) _game.CountLandPlay(Me);
            }
            _game.JoinUndoSince(undoMark);
            if (!isLand) _game.JoinManaBefore(undoMark);                    // the lands tapped just before it: Undo untaps them too
            _lastPlayedId = c.Id;
        }

    }
}
