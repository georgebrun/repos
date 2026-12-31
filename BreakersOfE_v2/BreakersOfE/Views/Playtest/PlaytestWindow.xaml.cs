using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BreakersOfE.Models;
using BreakersOfE.Playtest;
using BreakersOfE.Services;

namespace BreakersOfE.Views.Playtest
{
    /// <summary>
    /// The playtest table (stage 1: solo goldfish). Draws the game
    /// (<see cref="Game"/>, in Core) and turns mouse and keys into moves:
    /// drag cards between hand, battlefield and the piles, double-click to
    /// play or tap, hover to see a card in the side panel. Its settings are its
    /// own (<see cref="PlaytestSettings"/>, the ⚙ Table button).
    /// Parts: this file (start, drawing), .Drag.cs (mouse), .Menus.cs (right-click, keys, buttons).
    /// </summary>
    public partial class PlaytestWindow : Wpf.Ui.Controls.FluentWindow
    {
        private readonly Deck _deck;
        private readonly Dictionary<string, string> _layouts;
        private readonly Dictionary<string, string> _loyalties;
        private Game _game = null!;
        /// <summary>The player at the near side of the table (two players: whose side you sit at, PlaytestWindow.Seats.cs).</summary>
        private Seat Me => _game.Seats[Math.Clamp(_viewSeat, 0, Math.Max(0, _game.Seats.Count - 1))];
        private static PlaytestSettings S => PlaytestSettings.Current;

        /// <summary>The card under the mouse (keys act on it).</summary>
        private int _hoverId;

        /// <summary>Open the table for a deck (its own window; BoE stays usable behind it).</summary>
        public static void Open(Deck deck, Window? owner)
        {
            if (deck.PlayCards.Count == 0)
            {
                System.Windows.MessageBox.Show("This deck has no cards to play yet.", "Playtest",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var w = new PlaytestWindow(deck);
            if (owner != null) w.Owner = owner;
            w.Show();
        }

        private PlaytestWindow(Deck deck)
        {
            InitializeComponent();
            _deck = deck;
            DeckCollectionService.FillLanguages(deck);   // a Japanese … copy shows its own language's picture
            _layouts = PlaytestDecks.Layouts(deck);
            _loyalties = PlaytestDecks.Loyalties(deck);
            ManaSources.Register(PlaytestDecks.Produced(deck));
            WindowTitleBar.Title = $"Playtest — {deck.Name} (work in progress)";
            DeckText.Text = deck.Name;
            PreviewKeyDown += Window_PreviewKeyDown;
            // R, Space and the other keys need the keyboard in this window: after a pay window or a message closes, nothing in it may have it.
            Activated += (_, _) => Dispatcher.BeginInvoke(new Action(KeepKeys), System.Windows.Threading.DispatcherPriority.Input);
            PreviewMouseMove += Window_PreviewMouseMove;
            PreviewMouseLeftButtonDown += Window_PreviewMouseLeftButtonDown;
            HandArea.MouseMove += HandArea_MouseMove;
            HandRow.MouseLeave += HandRow_MouseLeave;
            PreviewMouseLeftButtonUp += Window_PreviewMouseLeftButtonUp;
            LostMouseCapture += (_, _) => { if (_drag != null && Mouse.Captured == null) CancelDrag(); };
            Closed += (_, _) => { KeepGameOnClose(); _game.Changed -= Render; };
            ApplySettings();
            NewGame(OfferSavedGame());
        }

        // ── Starting ─────────────────────────────────────────────────────
        /// <summary>A new game, or (<paramref name="resume"/>) the one left last time.</summary>
        private void NewGame(Game.State? resume = null)
        {
            if (_game != null) _game.Changed -= Render;
            _game = resume != null ? Game.Load(resume) : new Game();
            _viewSeat = 0;                                                // the first player's side until the game is set up
            _game.FreeFirstMulligan = S.FreeFirstMulligan;                // each player by their own deck's format (Game.FirstMulliganFree)
            LogList.Items.Clear();
            foreach (var line in _game.Log) LogList.Items.Add(line);
            _game.Logged += line =>
            {
                LogList.Items.Add(line);
                LogList.ScrollIntoView(line);
            };
            _game.ShowReminders = S.ShowReminders;
            _game.TestLog = S.TestLog;
            _game.Reminded += list =>                                     // combat's "whenever … attacks / blocks / dies"
            {
                // A trigger that must happen ("When ~ enters, create a Monster Role token attached to it": no "may", no target
                // or choice) is done by the table straight away; the rest wait in the bar.
                foreach (var r in list.ToList())
                    if (MustDo(r) is { } now)
                    {
                        list.Remove(r);
                        var rem = r;
                        Dispatcher.BeginInvoke(new Action(() => { if (_game.FindAny(rem.Card.Id) is { } live) AsSeat(live.Seat, () => UseAbility(live, now)); }),
                                               System.Windows.Threading.DispatcherPriority.Background);
                    }
                _reminders.AddRange(list);
                _raisedLately.AddRange(list);                              // kept when the step changes (a draw trigger during Next Turn)
                RenderReminders();
            };
            _gameOverSeen = "";
            _seatLayouts.Clear();
            _seatCombos.Clear();
            KnowDeck(0, _deck);
            ComboBanner.Visibility = Visibility.Collapsed;
            _reminders.Clear();
            RenderReminders();
            if (resume == null)
            {
                int life = S.StartingLife > 0 ? S.StartingLife : PlaytestDecks.DefaultLife(_deck);
                _game.AddSeat(_deck, _oppDeck != null ? S.PlayerNameOrDefault() : "You", life, _layouts, _loyalties);   // two players: named, so the log reads the same from either side
                if (_oppDeck != null) SeatOpponent(_oppDeck);           // Player 2 across the table
                if (_game.Seats.Count > 1)
                {
                    bool loserKnown = S.GoesFirst == FirstPlayer.LastLoser && _lastLoser is 0 or 1;
                    int first = S.GoesFirst switch
                    {
                        FirstPlayer.You => 0,
                        FirstPlayer.PlayerTwo => 1,
                        FirstPlayer.LastLoser when loserKnown => _lastLoser,
                        _ => System.Security.Cryptography.RandomNumberGenerator.GetInt32(2),
                    };
                    _game.ChooseFirst(first, S.GoesFirst == FirstPlayer.CoinFlip || (S.GoesFirst == FirstPlayer.LastLoser && !loserKnown) ? "Coin flip"
                                           : S.GoesFirst == FirstPlayer.LastLoser ? "The player who lost the last game goes first" : "Who goes first");
                }
            }
            else
            {
                _game.Note($"Carried on from the game saved {resume.Saved:g}.");
                FindOpponentDeck();
            }
            // Whose side you sit at: the first player's in a new game (opening hands go round), whoever's turn it is in one carried on.
            _viewSeat = _game.Seats.Count > 1 ? _game.ActiveSeat : 0;    // whoever goes first decides their opening hand first
            _lastActive = _game.ActiveSeat;
            _openingHands = resume == null && _game.Seats.Count > 1;
            _quietTurn = false;
            PassCover.Visibility = Visibility.Collapsed;
            if (LogList.Items.Count > 0) LogList.ScrollIntoView(LogList.Items[^1]);
            _game.ManaEmpties = S.ManaEmpties;
            _game.Changed += Render;
            // A yes/no the table can't answer for you (a land's "you may pay 2 life. If you don't, it enters tapped").
            _game.Ask = (card, question) => MessageBox.Show(this, question, card.ShownName, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
            _game.Choose = (card, question, choices) =>
            {
                var dlg = new ChoiceWindow(this, card.ShownName, question, choices);
                return dlg.ShowDialog() == true ? dlg.Chosen : null;
            };
            _hoverId = _selectedId = _lastPlayedId = 0;
            _discardDown = 0; _discardWhy = ""; _discardMust = false;
            _handScroll = 0;
            _oppHoverId = 0;
            _portraitBadge = "\0";
            ApplySettings();                                              // both sides' sleeves and playmats
            Render();
        }

        /// <summary>The table's settings (after the ⚙ Table window, and at the start).</summary>
        private void ApplySettings()
        {
            _sleeve = LoadSleeve(SleeveOf(_game is null || _game.Seats.Count == 0 ? null : Me));   // the near-side player's look
            TableBorder.Background = TableBrush(S.TableColor);
            string matFile = PlaymatOf(_game is null || _game.Seats.Count == 0 ? null : Me);
            string mat = S.PlaymatFilePath(matFile);
            _matSource = mat.Length > 0 ? ImageCacheService.LoadBitmap(mat, 2400) : null;
            _matKey = PlaytestSettings.PlaymatKey(matFile);
            ShowPlaymat();
            if (_game is not null) ShowOpponentLook();
            if (_game is not null) _game.ManaEmpties = S.ManaEmpties;
            // The message bar along the bottom (the game log), or none.
            LogBar.Visibility = LogSplitter.Visibility = S.ShowLog ? Visibility.Visible : Visibility.Collapsed;
            LogRowDef.MinHeight = S.ShowLog ? 30 : 0;
            LogRowDef.Height = S.ShowLog ? (LogRowDef.Height.Value < 40 ? new GridLength(40) : LogRowDef.Height) : new GridLength(0);
            if (!S.ShowCardPanel) HoverLayer.Children.Clear();
        }

        // ── Sizes ────────────────────────────────────────────────────────
        private static double CardW => 100 * Math.Clamp(S.CardScale, 0.6, 1.8);
        private static double CardH => CardW * 680.0 / 488.0;
        private static double PileW => 64;
        private static double PileH => PileW * 680.0 / 488.0;
        internal const double CardAspect = 488.0 / 680.0;

        private void Area_SizeChanged(object sender, SizeChangedEventArgs e) => Render();

        /// <summary>The battlefield's shape (width ÷ height): what the playmat is fitted to.</summary>
        internal double FieldAspect => AspectOf(MatBox);

        // ── The playmat: the chosen part of the picture (Fit…), filling the battlefield ──
        private BitmapSource? _matSource;
        private string _matKey = "";

        private void FieldArea_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            LayoutMat();
            ShowPlaymat();
        }

        private void ShowPlaymat()
        {
            PlaymatImage.Source = _matSource == null ? null : Framed(_matSource, S.FramingOf(_matKey), FieldAspect);
            PlaymatShade.Opacity = PlaymatImage.Source != null ? Math.Clamp(S.PlaymatDim, 0, 0.85) : 0;
        }

        /// <summary>
        /// A picture placed in a frame shaped <paramref name="aspect"/> (width ÷ height)
        /// the way its framing says (moved, smaller or bigger). Where the
        /// picture doesn't reach, <paramref name="gap"/> shows (none = see-through,
        /// so the table color shows under a playmat).
        /// </summary>
        internal static ImageSource Framed(BitmapSource src, Framing f, double aspect, Brush? gap = null)
        {
            try
            {
                double fh = 1000, fw = 1000 * Math.Clamp(aspect, 0.1, 10);
                var (l, t, w, h) = f.Place(src.PixelWidth, src.PixelHeight, fw, fh);
                var frame = new Rect(0, 0, fw, fh);
                var g = new DrawingGroup { ClipGeometry = new RectangleGeometry(frame) };
                g.Children.Add(new GeometryDrawing(gap ?? Brushes.Transparent, null, new RectangleGeometry(frame)));
                g.Children.Add(new ImageDrawing(src, new Rect(l, t, w, h)));
                var img = new DrawingImage(g);
                img.Freeze();
                return img;
            }
            catch
            {
                return src;
            }
        }

        // ── Pictures ─────────────────────────────────────────────────────
        private ImageSource _sleeve = CardPictures.CardBack;
        private readonly Dictionary<string, ImageSource> _pics = new();
        private readonly HashSet<string> _loading = new();
        private bool _renderQueued;

        /// <summary>A picture finished loading (the zone browser redraws too).</summary>
        internal event Action? PicturesArrived;

        /// <summary>The table color from "#RRGGBB" (the default when it can't be read).</summary>
        internal static SolidColorBrush TableBrush(string? hex)
        {
            try
            {
                if (ColorConverter.ConvertFromString(hex ?? "") is Color c) return new SolidColorBrush(c);
            }
            catch
            {
                // Not a color: the default below.
            }
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(PlaytestSettings.DefaultTableColor));
        }

        /// <summary>A sleeve picture (by file name) framed as a card back; "" = the Magic card back.</summary>
        private static ImageSource LoadSleeve(string file)
        {
            string p = S.SleeveFilePath(file);
            if (p.Length == 0) return CardPictures.CardBack;
            var bmp = ImageCacheService.LoadBitmap(p, 800);
            if (bmp == null) return CardPictures.CardBack;
            return Framed(bmp, S.FramingOf(PlaytestSettings.SleeveKey(file)), CardAspect, Brushes.Black);
        }

        /// <summary>A seat's sleeve file: each player has their own (Player 1, Player 2), whatever deck they play.</summary>
        private static string SleeveOf(Seat? s) => s != null && s.Index > 0 ? S.OpponentSleeve : S.Sleeve;

        /// <summary>A seat's playmat file: each player's own.</summary>
        private static string PlaymatOf(Seat? s) => s != null && s.Index > 0 ? S.OpponentPlaymat : S.Playmat;

        /// <summary>The picture for a card as it shows now: the sleeve while face down (or while loading).</summary>
        private ImageSource Picture(GameCard c, bool hidden = false)
        {
            if (hidden || c.FaceDown) return _sleeve;
            bool back = c.BackUp && c.HasBack;
            string key = PicKey(c.Card, back);
            if (_pics.TryGetValue(key, out var pic)) return pic;
            if (_loading.Add(key)) _ = LoadAsync(key, c.Card, back);
            return _sleeve;
        }

        /// <summary>Front picture of a card that isn't on the table (the modal-face chooser).</summary>
        private ImageSource FacePicture(DeckCard card, bool back)
        {
            string key = PicKey(card, back);
            if (_pics.TryGetValue(key, out var pic)) return pic;
            if (_loading.Add(key)) _ = LoadAsync(key, card, back);
            return _sleeve;
        }

        /// <summary>Picture key: the printing, its face and (a Japanese … copy) its language.</summary>
        private static string PicKey(DeckCard card, bool back)
        {
            string lang = CardLanguage.ScryfallCode(card.Language);
            return (back ? "B:" + (string.IsNullOrEmpty(card.ImageBackUrl) ? card.ScryfallId : card.ImageBackUrl) : "F:" + card.ScryfallId + "|" + card.ImageNormalUrl) + (lang.Length > 0 ? "|" + lang : "");
        }

        /// <summary>The line's language picture (its copies come from a Japanese … collection row), or null.</summary>
        internal static Task<System.Windows.Media.Imaging.BitmapImage?> LanguagePicture(DeckCard card, bool back, int width) =>
            ImageCacheService.GetLanguagePictureAsync(card.ScryfallId, card.SetCode, card.CollectorNumber, card.Language, back, width);

        private async Task LoadAsync(string key, DeckCard card, bool back)
        {
            ImageSource? pic = null;
            try
            {
                pic = await LanguagePicture(card, back, 300);
                if (pic == null && back)
                {
                    if (!string.IsNullOrEmpty(card.LocalImageBackPath) && System.IO.File.Exists(card.LocalImageBackPath))
                        pic = await Task.Run(() => ImageCacheService.LoadBitmap(card.LocalImageBackPath, 300));
                    pic ??= await ImageCacheService.GetPictureAsync(null, card.ImageBackUrl, 300);
                }
                else if (pic == null)
                {
                    pic = await ImageCacheService.GetPictureAsync(card.ScryfallId, card.ImageNormalUrl, 300);
                    if (pic == null && !string.IsNullOrEmpty(card.LocalImagePath) && System.IO.File.Exists(card.LocalImagePath))
                        pic = await Task.Run(() => ImageCacheService.LoadBitmap(card.LocalImagePath, 300));
                }
            }
            catch
            {
                pic = null;
            }
            await Dispatcher.InvokeAsync(() =>
            {
                // A token with no real picture (Scryfall's "failed to upload" stand-in, or none came): its slip, as printed.
                if ((card.IsToken || card.IsTokenLine) && (pic == null || PlaytestDecks.NoRealPicture(card.ScryfallId)))
                    pic = SlipPrinter.Picture(SlipSource(card), back ? 1 : 0) ?? pic;
                _pics[key] = pic ?? CardPictures.NotFound;
                _loading.Remove(key);
                QueueRender();
                PicturesArrived?.Invoke();
            });
        }

        /// <summary>
        /// What a token's slip is made from: the pool's token (its colors and layout) when there is one, else the deck line.
        /// </summary>
        private static object SlipSource(DeckCard card) =>
            PlaytestDecks.AllTokens().FirstOrDefault(t => string.Equals(t.ScryfallId, card.ScryfallId, StringComparison.OrdinalIgnoreCase)) as object ?? card;

        /// <summary>Many pictures arrive at once: draw once for all of them.</summary>
        private void QueueRender()
        {
            if (_renderQueued) return;
            _renderQueued = true;
            Dispatcher.BeginInvoke(new Action(() => { _renderQueued = false; Render(); }),
                System.Windows.Threading.DispatcherPriority.Background);
        }

        // ── Drawing the table ────────────────────────────────────────────
        /// <summary>A reveal window is open: the table holds still, so the cards move when it closes (everyone sees them go).</summary>
        private bool _holdTable;

        private void Render()
        {
            if (_game == null || _game.Seats.Count == 0) return;
            if (_holdTable) return;
            if (_drag?.Started == true) return;          // not mid-drag: the dragged card's place would jump
            // An ability that resolved with a choice to make (Ral's −1: the discard): once nothing is left to answer,
            // its resolution and the choice are one Undo (back on the stack), then the next Undo takes back activating it.
            if (_resolveMark >= 0 && _discardDown == 0 && _pick == null && _pendingAbility == null)
            {
                _game.JoinUndoSince(_resolveMark);
                _resolveMark = -1;
            }
            _visuals.Clear();
            if (_selectedId != 0 && Find(_selectedId) == null) _selectedId = 0;    // gone (a token left, or Undo)
            RenderField();
            RenderFan();
            RenderHand();
            RenderPiles();
            RenderMulligan();
            RenderCombat();
            RenderGameOver();
            LifeText.Text = Me.Life.ToString();
            var taken = Me.CommanderDamage.Where(kv => kv.Value > 0).Select(kv => $"{(_game.FindAny(kv.Key)?.ShownName ?? "Commander").ToUpperInvariant()} · {kv.Value}/21").ToList();
            MyInfo.Text = string.Join("\n", taken);
            MyInfo.Visibility = taken.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            TurnText.Text = _game.Seats.Count > 1 ? $"Turn {_game.Turn} · {(_game.Active.IsYou ? "You" : _game.Active.Name)}" : $"Turn {_game.Turn}";
            BtnSwitchSides.Visibility = _game.Seats.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            RenderPhaseBar();
            RenderPlayerCounters();
            RenderMana();
            RenderBadge();
            RenderOpponent();
            RenderStack();
            CheckCombos();
            QueueSeatCheck();
            if (!_askingLegend && _game.LegendClashes().Count > 0)
            {
                _askingLegend = true;
                Dispatcher.BeginInvoke(new Action(AskLegendRule), System.Windows.Threading.DispatcherPriority.Background);
            }
            BtnUndo.IsEnabled = _game.CanUndo;
            BtnUndo.ToolTip = _game.CanUndo ? $"Undo: {_game.UndoWhat} (Ctrl+Z)" : "Nothing to undo (Ctrl+Z)";
            BtnTokens.ToolTip = Me.Tokens.Count > 0
                ? "Make a token: this deck's Tokens part, or Any Token… from the card pool"
                : "Make a token: Any Token… finds any token in the card pool (Suggested Tokens… on the deck page fills this deck's list)";
            // The action bar goes beside the selected card once the new pictures are laid out.
            Dispatcher.BeginInvoke(new Action(PlaceActionBar), System.Windows.Threading.DispatcherPriority.Loaded);
            Dispatcher.BeginInvoke(new Action(KeepKeys), System.Windows.Threading.DispatcherPriority.Input);
            // The grown card under the mouse follows the redraw (or goes, when the mouse has moved off).
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (Find(_hoverId) is { } hc && _visuals.TryGetValue(hc.Id, out var hv) && PointerOn(hv)) ShowHover(hc);
                else if (OppHovered() is { } oc && _oppVisuals.TryGetValue(oc.Id, out var ov) && PointerOn(ov)) ShowGrown(oc, ov);
                else HoverLayer.Children.Clear();
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        /// <summary>One card as it sits on the table: picture, counters, tapped / flipped.</summary>
        private FrameworkElement CardVisual(GameCard c, double w, double h, bool hidden = false)
        {
            var img = new Image
            {
                Source = Picture(c, hidden), Width = w, Height = h, Stretch = Stretch.Fill,
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var grid = new Grid { Width = w, Height = h };
            grid.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(w * 0.045), ClipToBounds = true, Child = img,
                // Selected: gold. Under the mouse: a light edge.
                BorderThickness = new Thickness(c.Id == _selectedId ? 3 : c.Id == _hoverId ? 2 : 0),
                BorderBrush = c.Id == _selectedId ? Brushes.Gold : new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)),
            });
            // Nothing covers the card's name or rules text: tags and counters sit on its picture (the art), and only its
            // power/toughness or loyalty shows over the printed box, bottom right.
            bool walkerBox = !c.IsCreatureNow && (c.TypeNow.Contains("Planeswalker", StringComparison.OrdinalIgnoreCase) || c.TypeNow.Contains("Battle", StringComparison.OrdinalIgnoreCase));
            string boxKind = c.TypeNow.Contains("Battle", StringComparison.OrdinalIgnoreCase) ? "Defense" : "Loyalty";
            if (!hidden && !c.FaceDown)
            {
                // Counters (and damage) as chips down the right of the picture.
                var chips = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, h * 0.22, w * 0.03, 0), IsHitTestVisible = true,
                };
                foreach (var kv in c.Counters.Where(k => k.Value > 0 && !(walkerBox && k.Key.Equals(boxKind, StringComparison.OrdinalIgnoreCase))))
                    chips.Children.Add(CounterChip(kv.Key, kv.Value, w));
                if (c.Damage > 0)
                {
                    bool lethal = c.ToughnessNow is int t && c.Damage >= t;
                    chips.Children.Add(Chip("✸", c.Damage.ToString(), lethal ? Color.FromArgb(240, 190, 30, 30) : Color.FromArgb(235, 150, 60, 20), w,
                                            $"{c.Damage} damage marked" + (lethal ? " (lethal)" : "")));
                }
                if (chips.Children.Count > 0) grid.Children.Add(chips);
            }
            // Tags along the bottom of the picture: token, face down, land · creature, owner, combat.
            var tags = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(w * 0.05, h * 0.455, w * 0.05, 0), IsHitTestVisible = false };
            if (!hidden && c.IsToken && !c.IsAbilityItem) tags.Children.Add(PicTag("TOKEN", Color.FromArgb(225, 30, 30, 30), w));
            if (c.IsAbilityItem) tags.Children.Add(PicTag("ABILITY", Color.FromArgb(225, 0x2F, 0x6F, 0xDE), w));   // an ability on the stack, not a token
            if (c.FaceDown && !hidden) tags.Children.Add(PicTag("FACE DOWN", Color.FromArgb(225, 30, 30, 30), w));
            bool animated = c.Animated.Length > 0;
            if (!hidden && !c.FaceDown && animated && c.FaceType(c.BackUp ? 1 : 0).Contains("Land", StringComparison.OrdinalIgnoreCase))
                tags.Children.Add(PicTag("LAND · CREATURE", Color.FromArgb(235, 70, 55, 30), w));
            // Another player's card under this player's control (Gix): whose it is.
            if (!hidden && c.OwnerSeat >= 0 && c.OwnerSeat != c.Seat && c.OwnerSeat < _game.Seats.Count)
                tags.Children.Add(PicTag("OWNER: " + _game.Seats[c.OwnerSeat].Name.ToUpperInvariant(), Color.FromArgb(235, 90, 30, 90), w));
            if (!hidden && CombatMark(c) is { Length: > 0 } mark)
                tags.Children.Add(PicTag(mark, c.Blocking != 0 ? Color.FromArgb(230, 30, 70, 140) : Color.FromArgb(230, 160, 30, 30), w));
            if (tags.Children.Count > 0) grid.Children.Add(tags);
            // Power and toughness when counters or until-end-of-turn changes make them differ from what's printed.
            // A printed * the table counted (Tarmogoyf, a Lhurgoyf) shows too, so you can see what it made of it.
            bool starred = c.IsCreatureNow && c.HasStar && (c.StarPower != null || c.StarToughness != null);
            if (!hidden && !c.FaceDown && (c.PowerToughnessChanged || starred || animated || c.IsToken && c.IsCreatureNow) && c.PowerNow is int pw && c.ToughnessNow is int tn)
            {
                int printedP = int.TryParse(c.Card.Power, out int pp) ? pp : pw, printedT = int.TryParse(c.Card.Toughness, out int pt) ? pt : tn;
                int boost = (pw - printedP) + (tn - printedT);                    // up: green, down: red
                grid.Children.Add(BoxBadge($"{pw}/{tn}", boost, w, h,
                    starred && c.PowerMod == 0 && c.ToughnessMod == 0 && !c.PowerToughnessChanged
                        ? $"Its * counted by the table from its rules text ({c.Card.Power}/{c.Card.Toughness} printed)"
                        : c.PowerMod != 0 || c.ToughnessMod != 0
                        ? $"Until end of turn: {(c.PowerMod >= 0 ? "+" : "")}{c.PowerMod}/{(c.ToughnessMod >= 0 ? "+" : "")}{c.ToughnessMod}"
                        : "With its counters"));
            }
            // A planeswalker's loyalty (a battle's defense) over its printed box, as it is now.
            // In the hand, library or graveyard it has no counters: the printed box shows as it is, no badge (it read 0).
            if (!hidden && !c.FaceDown && walkerBox && _game.Seats[c.Seat].ZoneOf(c) == Zone.Battlefield && (c.Counters.ContainsKey(boxKind) || c.EntersWith != null))
            {
                int now = c.Counters.GetValueOrDefault(boxKind);
                int printed = c.EntersWith?.Count ?? now;
                grid.Children.Add(BoxBadge(now.ToString(), now - printed, w, h, $"{boxKind}: {now} (printed {printed})"));
            }
            if (!hidden && S.ShowKeywords && _game.Seats[c.Seat].ZoneOf(c) == Zone.Battlefield && (!c.FaceDown || c.Counters.Count > 0 || c.TempKeywords.Count > 0))
                AddKeywordBadges(grid, c, w, h);
            // Damage being divided ("8 damage divided as you choose", Chandra's −4): what each target would take, and whether it dies.
            if (!hidden && _spread != null && _spreadDivided && _spreadWord == "damage" && _spread.Where(t => t.Target == c.Id).Sum(t => t.Amount) is int share && share > 0)
            {
                bool walker = !c.IsCreatureNow && c.Counters.ContainsKey("Loyalty");
                int left = walker ? c.Counters.GetValueOrDefault("Loyalty") : (c.ToughnessNow ?? 0) - c.Damage;
                bool dies = share >= left && !Keywords.For(c, _game.Seats[c.Seat], _game.Seats, _game.ActiveSeat).Contains("Indestructible") || walker && share >= left;
                grid.Children.Add(new Border
                {
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, h * 0.30, 0, 0),
                    Padding = new Thickness(7, 2, 7, 3), CornerRadius = new CornerRadius(6), BorderBrush = Brushes.White, BorderThickness = new Thickness(1),
                    Background = new SolidColorBrush(dies ? Color.FromArgb(245, 180, 30, 30) : Color.FromArgb(245, 150, 90, 20)),
                    Child = new TextBlock { Text = dies ? $"{share} · dies" : $"{share} · lives", Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = Math.Max(11, w * 0.11) },
                    ToolTip = dies ? $"{share} damage: enough to destroy it" : $"{share} damage: it survives ({left} needed)",
                });
            }
            double angle = (c.Tapped ? 90 : 0) + (c.Flipped ? 180 : 0);
            if (angle != 0) grid.RenderTransform = new RotateTransform(angle, w / 2, h / 2);
            grid.Tag = c.Id;
            return grid;
        }

        /// <summary>The number over the printed P/T or loyalty box (bottom right): green when up, red when down.</summary>
        private static Border BoxBadge(string text, int change, double w, double h, string tip) => new()
        {
            VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 0, w * 0.03, h * 0.015), Padding = new Thickness(6, 1, 6, 2), CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(change > 0 ? Color.FromArgb(240, 30, 120, 50) : change < 0 ? Color.FromArgb(240, 170, 40, 40) : Color.FromArgb(240, 120, 95, 20)),
            BorderBrush = Brushes.White, BorderThickness = new Thickness(1), ToolTip = tip,
            Child = new TextBlock { Text = text, Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = Math.Max(11, w * 0.13) },
        };

        /// <summary>A small tag on the picture (TOKEN, FACE DOWN, ATTACKING …).</summary>
        private static Border PicTag(string text, Color back, double w) => new()
        {
            Margin = new Thickness(1), Padding = new Thickness(5, 0, 5, 1), CornerRadius = new CornerRadius(5),
            Background = new SolidColorBrush(back), BorderBrush = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), BorderThickness = new Thickness(1),
            Child = new TextBlock { Text = text, Foreground = Brushes.White, FontSize = Math.Clamp(w * 0.075, 8, 13), FontWeight = FontWeights.Bold },
        };

        /// <summary>One kind of counter as a chip on the picture: its sign and how many (the kind in full on the tooltip).</summary>
        private static Border CounterChip(string kind, int count, double w)
        {
            string k = kind.Trim();
            var pt = System.Text.RegularExpressions.Regex.Match(k, @"^([+-])(\d+)/([+-])(\d+)$");
            (string glyph, Color back) = pt.Success
                ? (k.Replace("+0", "").Replace("/", "").Replace("-0", "") switch
                    {
                        "+1+1" => "▲", "-1-1" => "▼", _ => k,
                    }, pt.Groups[1].Value == "-" || pt.Groups[3].Value == "-" ? Color.FromArgb(240, 170, 40, 40) : Color.FromArgb(240, 30, 120, 50))
                : k.ToLowerInvariant() switch
                {
                    "loyalty" => ("◆", Color.FromArgb(240, 60, 60, 70)),
                    "time" => ("⏳", Color.FromArgb(240, 40, 70, 130)),
                    "depletion" => ("▽", Color.FromArgb(240, 40, 90, 120)),
                    "charge" => ("⚡", Color.FromArgb(240, 120, 90, 20)),
                    "shield" => ("⛨", Color.FromArgb(240, 70, 90, 110)),
                    "stun" => ("✖", Color.FromArgb(240, 110, 60, 20)),
                    "oil" => ("●", Color.FromArgb(240, 50, 50, 50)),
                    "defense" => ("⛊", Color.FromArgb(240, 90, 60, 40)),
                    _ => (k.Length <= 3 ? k : k[..2], Color.FromArgb(240, 70, 70, 80)),
                };
            return Chip(glyph, count.ToString(), back, w, $"{count} × {k} counter{(count == 1 ? "" : "s")}");
        }

        private static Border Chip(string glyph, string count, Color back, double w, string tip)
        {
            double size = Math.Clamp(w * 0.085, 9, 15);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = glyph, Foreground = Brushes.White, FontSize = size, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = count, Foreground = Brushes.White, FontSize = size, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
            return new Border
            {
                Child = row, Background = new SolidColorBrush(back), CornerRadius = new CornerRadius(size), Padding = new Thickness(6, 1, 7, 2),
                Margin = new Thickness(0, 0, 0, 3), HorizontalAlignment = HorizontalAlignment.Right,
                BorderBrush = Brushes.White, BorderThickness = new Thickness(1), ToolTip = tip,
            };
        }

        private static Border Badge(string text, double w, bool top) => new()
        {
            VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, top ? w * 0.09 : 0, 0, 0), Padding = new Thickness(5, 0, 5, 1),
            CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(Color.FromArgb(220, 30, 30, 30)),
            Child = new TextBlock { Text = text, Foreground = Brushes.White, FontSize = Math.Max(9, w * 0.09), FontWeight = FontWeights.Bold },
        };

        private void RenderField()
        {
            Field.Children.Clear();
            double w = CardW, h = CardH;
            double fw = Math.Max(1, Field.ActualWidth - w), fh = Math.Max(1, Field.ActualHeight - h);
            // A land that stepped out of its pile (tapped, hexproof, a counter …) still sits where the pile is: drawn beside it
            // instead, so no card covers another.
            var placed = new List<(double X, double Y)>();
            (double X, double Y) Free(double x, double y)
            {
                for (int k = 0; k < 30 && placed.Any(p => Math.Abs(p.X - x) < w * 0.5 && Math.Abs(p.Y - y) < h * 0.5); k++)
                    x = x + w * 1.12 > fw ? Math.Max(0, x - w * 1.12 * (k + 1)) : x + w * 1.12;
                placed.Add((x, y));
                return (x, y);
            }
            foreach (var group in FieldGroups())
            {
                // What's attached to it first, so it sits behind: cascading down under the card, each
                // showing its rules text (its picture, name and cost tucked under the card above).
                if (group.Count == 1)
                {
                    var attached = AttachedTo(group[0]);
                    var (peek, shown) = Cascade(group[0], attached.Count, h, fh);
                    for (int k = shown - 1; k >= 0; k--)
                    {
                        var a = attached[k];
                        var av = CardVisual(a, w, h);
                        if (k == shown - 1 && shown < attached.Count && av is Grid ag)
                            ag.Children.Add(Badge($"+{attached.Count - shown} MORE UNDER", w, top: false));
                        Canvas.SetLeft(av, group[0].X * fw);
                        Canvas.SetTop(av, group[0].Y * fh + (k + 1) * peek);
                        Hook(av, a, Zone.Battlefield);
                        Field.Children.Add(av);
                    }
                    // The rest (no room): still selectable through the card's menu and the zoom.
                    foreach (var a in attached.Skip(shown)) _visuals.Remove(a.Id);
                }
                // A pile of basic lands acts as its face card: selected, hovered and acted on as one.
                var c = Face(group);
                if (group.Count > 1)
                {
                    if (group.Any(g => g.Id == _selectedId)) _selectedId = c.Id;
                    if (group.Any(g => g.Id == _hoverId)) _hoverId = c.Id;
                }
                var v = group.Count > 1 ? PileVisual(group, w, h) : CardVisual(c, w, h);
                int merged = Me.Battlefield.Count(o => o.MergedInto == c.Id);
                if (merged > 0 && v is Grid vg) vg.Children.Add(Badge($"MUTATED ×{merged + 1}", w, top: false));
                var at = c.IsLandNow && AttachedTo(c).Count == 0 ? Free(c.X * fw, c.Y * fh) : (c.X * fw, c.Y * fh);
                if (!(c.IsLandNow && AttachedTo(c).Count == 0)) placed.Add(at);
                Canvas.SetLeft(v, at.Item1);
                Canvas.SetTop(v, at.Item2);
                Hook(v, c, Zone.Battlefield);
                foreach (var m in group) _visuals[m.Id] = v;
                Field.Children.Add(v);
            }
        }

        private void RenderPiles()
        {
            double w = PileW, h = PileH;

            // Library: the sleeve, face down.
            LibrarySlot.Children.Clear();
            if (Me.Library.Count > 0 && Me.TopRevealed)
            {
                var top = CardVisual(Me.Library[0], w, h);
                Hook(top, Me.Library[0], Zone.Library);
                LibrarySlot.Children.Add(top);
            }
            else LibrarySlot.Children.Add(Me.Library.Count > 0 ? SleeveVisual(w, h) : EmptySlot(w, h));
            LibraryText.Text = Me.TopRevealed ? $"LIBRARY · {Me.Library.Count} · TOP SHOWN" : $"LIBRARY · {Me.Library.Count}";

            // Graveyard and exile: the last card put there.
            FillTopCard(GraveyardSlot, Me.Graveyard, Zone.Graveyard, w, h);
            GraveyardText.Text = $"GRAVEYARD · {Me.Graveyard.Count}";
            // Exile, apart from suspended cards: those sit beside it with their time counters.
            var suspended = Me.Exile.Where(Game.IsSuspended).ToList();
            var exiled = Me.Exile.Where(c => !Game.IsSuspended(c)).ToList();
            FillTopCard(ExileSlot, exiled, Zone.Exile, w, h);
            ExileText.Text = $"EXILE · {exiled.Count}";
            SuspendSlot.Children.Clear();
            SuspendPile.Visibility = suspended.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var c in suspended)
            {
                var v = CardVisual(c, w, h);
                Hook(v, c, Zone.Exile);
                var spot = new Grid { Margin = new Thickness(2, 0, 2, 0) };
                spot.Children.Add(v);
                spot.Children.Add(TimeBadge(c));
                SuspendSlot.Children.Add(spot);
            }
            SuspendText.Text = suspended.Count == 1 ? "SUSPENDED" : $"SUSPENDED · {suspended.Count}";

            // Command zone: commanders waiting, with their tax.
            CommandSlot.Children.Clear();
            bool any = Me.Command.Count > 0 || Me.Battlefield.Concat(Me.Graveyard).Concat(Me.Exile).Concat(Me.Hand).Concat(Me.Library)
                                                .Any(c => c.IsCommander);
            CommandPile.Visibility = any || Me.Emblems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var c in Me.Command)
            {
                var v = CardVisual(c, w, h);
                v.Margin = new Thickness(2, 0, 2, 0);
                Hook(v, c, Zone.Command);
                CommandSlot.Children.Add(v);
            }
            if (Me.Command.Count == 0 && any) CommandSlot.Children.Add(EmptySlot(w, h));
            // Emblems live in the command zone, as their emblem cards (grown on hover, zoomed on a double-click).
            foreach (var ev in EmblemRow(Me, w, h)) CommandSlot.Children.Add(ev);
            var taxes = Me.Command.Concat(Me.Battlefield).Concat(Me.Graveyard).Concat(Me.Exile)
                          .Where(c => c.IsCommander && Me.CommanderTax(c) > 0).ToList();
            CommandText.Text = taxes.Count == 0 ? "COMMAND ZONE"
                : "TAX " + string.Join(" · ", taxes.Select(c => $"+{Me.CommanderTax(c)}"));
        }

        /// <summary>
        /// The trigger as an ability to do now, when it must happen and needs nothing from you: the table reads it all, it has
        /// no "may", no "if", no target, player or choice, and it's yours. Null otherwise (it waits in the reminders).
        /// </summary>
        private Ability? MustDo(Reminder r)
        {
            if (S.UseAbilities != AbilityUse.Do) return null;           // either player's: it's done as that player's (AsSeat)
            // An "if" the table already checked before raising it (Loyal Warhound's "if an opponent controls more lands than you",
            // landfall's "if you control seven or more lands", eminence) doesn't make it a choice: it must happen.
            string must = System.Text.RegularExpressions.Regex.Replace(r.Text,
                @"\bif (?:an opponent controls more lands than you|you control \w+ or more lands|\S+ is in the command zone or on the battlefield),", "",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (System.Text.RegularExpressions.Regex.IsMatch(must, @"\bmay\b|\bunless\b|\bif\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return null;
            if (Reminders.Doable(r) is not { } a || !a.Understood) return null;
            if (a.NeedsTarget || a.NeedsPlayer || a.NeedsTwoTargets || a.Choices.Count > 0) return null;
            return a;
        }

        // ── Emblems as cards ─────────────────────────────────────────────
        private readonly Dictionary<string, GameCard> _emblemCards = new();

        /// <summary>
        /// The emblem's card: the Token Pool's emblem whose text matches (one with a real picture first), else the one named
        /// for its planeswalker ("Serra the Benevolent Emblem"), else a slip of its text. For showing only: the table reads
        /// the emblem's text for what it does.
        /// </summary>
        private GameCard EmblemCard(Seat seat, int index)
        {
            string text = seat.Emblems[index];
            string from = index < seat.EmblemFrom.Count ? seat.EmblemFrom[index] : "";
            string key = seat.Index + "|" + index + "|" + text;
            if (_emblemCards.TryGetValue(key, out var known)) return known;
            static string Norm(string t) => System.Text.RegularExpressions.Regex.Replace((t ?? "").ToLowerInvariant().Replace("’", "'"), @"[^a-z0-9']+", " ").Trim();
            var emblems = PlaytestDecks.AllTokens()
                .Where(t => string.Equals(t.Layout, "emblem", StringComparison.OrdinalIgnoreCase) || (t.TypeLine ?? "").StartsWith("Emblem", StringComparison.OrdinalIgnoreCase))
                .ToList();
            string want = Norm(text);
            var pick = emblems.Where(t => Norm(t.OracleText) == want)
                              .Concat(from.Length > 0 ? emblems.Where(t => (t.Name ?? "").Equals(from + " Emblem", StringComparison.OrdinalIgnoreCase)) : Enumerable.Empty<TokenCard>())
                              .OrderBy(t => PlaytestDecks.NoRealPicture(t.ScryfallId) ? 1 : 0)
                              .FirstOrDefault();
            DeckCard card = pick != null
                ? DeckService.FromTokenCard(pick)
                : new DeckCard
                {
                    Name = from.Length > 0 ? from + " Emblem" : "Emblem", TypeLine = "Emblem", OracleText = text, IsToken = true,
                    ScryfallId = "emblem-" + (uint)text.GetHashCode(), Category = DeckCardCategory.Tokens,
                };
            var gc = new GameCard { Id = -100000 - _emblemCards.Count, Card = card, Seat = seat.Index, IsToken = true };
            _emblemCards[key] = gc;
            return gc;
        }

        /// <summary>A player's emblems for their row: the first three as cards, then a "+N more" card that opens all of them in a window.</summary>
        private List<FrameworkElement> EmblemRow(Seat seat, double w, double h)
        {
            var row = new List<FrameworkElement>();
            int shown = seat.Emblems.Count > 3 ? 3 : seat.Emblems.Count;
            for (int i = 0; i < shown; i++) row.Add(EmblemVisual(seat, i, w, h));
            if (seat.Emblems.Count > shown)
            {
                var more = new Border
                {
                    Width = w, Height = h, Margin = new Thickness(2, 0, 2, 0), CornerRadius = new CornerRadius(Math.Max(4, w * 0.06)), Cursor = Cursors.Hand,
                    Background = new SolidColorBrush(Color.FromArgb(235, 60, 45, 90)), BorderBrush = Brushes.Gold, BorderThickness = new Thickness(1.5),
                    ToolTip = $"All {seat.Emblems.Count} emblems",
                    Child = new TextBlock
                    {
                        Text = $"+{seat.Emblems.Count - shown}\nmore", Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = Math.Max(10, w * 0.16),
                        TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    },
                };
                more.MouseLeftButtonUp += (_, e) => { e.Handled = true; ShowAllEmblems(seat); };
                row.Add(more);
            }
            return row;
        }

        /// <summary>Every emblem of a player as cards, big enough to read, in a window.</summary>
        private void ShowAllEmblems(Seat seat)
        {
            double bw = 220, bh = bw / CardAspect;
            var wrap = new WrapPanel { Margin = new Thickness(12), MaxWidth = 4 * (bw + 12) };
            for (int i = 0; i < seat.Emblems.Count; i++)
            {
                var gc = EmblemCard(seat, i);
                var v = CardVisual(gc, bw, bh);
                v.Margin = new Thickness(6);
                v.ToolTip = "Emblem: " + seat.Emblems[i];
                wrap.Children.Add(v);
            }
            var win = new Window
            {
                Owner = this, Title = $"{seat.Name}: emblems ({seat.Emblems.Count})", SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
                MaxHeight = SystemParameters.WorkArea.Height * 0.9,
                Content = new ScrollViewer { Content = wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            };
            win.SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
            win.ShowDialog();
        }

        /// <summary>One emblem, small, as its card: hover grows it, a double-click zooms it, the text is on its tip.</summary>
        private FrameworkElement EmblemVisual(Seat seat, int index, double w, double h)
        {
            var gc = EmblemCard(seat, index);
            var v = CardVisual(gc, w, h);
            v.Margin = new Thickness(2, 0, 2, 0);
            v.ToolTip = "Emblem: " + seat.Emblems[index];
            v.Cursor = Cursors.Hand;
            v.MouseEnter += (_, _) => ShowGrown(gc, v);
            v.MouseLeave += (_, _) => HoverLayer.Children.Clear();
            v.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) { e.Handled = true; Zoom(gc); } };
            return v;
        }

        /// <summary>A suspended card's time counters, big on the card: "⏳ 3".</summary>
        private static FrameworkElement TimeBadge(GameCard c)
        {
            int left = c.Counters.Where(kv => kv.Key.Equals("time", StringComparison.OrdinalIgnoreCase)).Sum(kv => kv.Value);
            return new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x1E, 0x3A, 0x8A)), CornerRadius = new CornerRadius(9),
                BorderBrush = Brushes.White, BorderThickness = new Thickness(1.5), Padding = new Thickness(7, 1, 7, 2),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
                Child = new TextBlock { Text = $"⏳ {left}", Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 14 },
                ToolTip = $"{left} time counter{(left == 1 ? "" : "s")}",
            };
        }

        private void FillTopCard(Grid slot, List<GameCard> pile, Zone zone, double w, double h)
        {
            slot.Children.Clear();
            if (pile.Count == 0) { slot.Children.Add(EmptySlot(w, h)); return; }
            var v = CardVisual(pile[0], w, h);
            Hook(v, pile[0], zone);
            slot.Children.Add(v);
        }

        private FrameworkElement SleeveVisual(double w, double h)
        {
            var img = new Image { Source = _sleeve, Width = w, Height = h, Stretch = Stretch.Fill };
            return new Border { CornerRadius = new CornerRadius(w * 0.045), ClipToBounds = true, Child = img };
        }

        private static FrameworkElement EmptySlot(double w, double h) => new Border
        {
            Width = w, Height = h, CornerRadius = new CornerRadius(w * 0.045),
            BorderBrush = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromArgb(25, 255, 255, 255)),
        };

        // ── The opening hand ─────────────────────────────────────────────
        private void RenderMulligan()
        {
            if (RenderPickBar()) return;                              // choosing what to attach to / mutate onto
            BtnKeep.Content = "Keep (K)";
            BtnSkipDiscard.Visibility = Visibility.Collapsed;
            BtnSkipDiscard.Content = "Skip";
            BtnSkipDiscard.ToolTip = "Pass the turn without discarding (your call)";
            BtnKeep.Visibility = BtnMulligan.Visibility = Visibility.Visible;
            if (_discardDown > 0)
            {
                // End of turn with too many cards: click the ones to discard (or Skip).
                MulliganBar.Visibility = Visibility.Visible;
                MulliganButtons.Visibility = Visibility.Visible;
                BtnKeep.Visibility = BtnMulligan.Visibility = Visibility.Collapsed;
                // A discard an effect asks for has no Skip: the cards have to go. "Up to": Done when you've picked.
                // The end of turn keeps Skip (a card that gives no maximum hand size).
                BtnSkipDiscard.Visibility = _discardMust ? Visibility.Collapsed : Visibility.Visible;
                if (_discardWhy.Length > 0 && !_discardMust) { BtnSkipDiscard.Content = "Done"; BtnSkipDiscard.ToolTip = "Keep the rest of your hand"; }
                MulliganTitle.Text = _discardWhy.Length > 0 ? _discardWhy
                    : $"End of turn: {Me.Hand.Count} cards in hand, the most is {S.MaxHandSize}. Click {_discardDown} to discard.";
                MulliganInfo.Text = _discardMust ? "Discarding isn't optional: click the card" + (_discardDown == 1 ? "" : "s") + " in your hand."
                    : _discardWhy.Length > 0 ? "Done when you've discarded the ones you want (none is fine)."
                    : "Or Skip if something lets you keep more (Reliquary Tower, Thought Vessel …). No maximum: ⚙ Table.";
                return;
            }
            if (Me.Kept && Me.BottomPending == 0)
            {
                MulliganBar.Visibility = Visibility.Collapsed;
                return;
            }
            MulliganBar.Visibility = Visibility.Visible;
            if (Me.Kept)
            {
                MulliganButtons.Visibility = Visibility.Collapsed;
                MulliganTitle.Text = $"Click {Me.BottomPending} card{(Me.BottomPending == 1 ? "" : "s")} in your hand to put on the bottom of your library.";
                MulliganInfo.Text = "London mulligan: one card for each mulligan" +
                                    (_game.FirstMulliganFree(Me) ? " (the first was free)." : ".");
                return;
            }
            MulliganButtons.Visibility = Visibility.Visible;
            var sum = Game.Summarize(Me.Hand);
            int bottom = _game.ToBottomOnKeep(Me);
            MulliganTitle.Text = (Me.Mulligans == 0 ? "Opening hand" : $"Mulligan {Me.Mulligans}") +
                $": {sum.Lands} land{(sum.Lands == 1 ? "" : "s")}, {sum.Spells} spell{(sum.Spells == 1 ? "" : "s")}" +
                (bottom > 0 ? $" · keeping puts {bottom} on the bottom" : "");
            var parts = new List<string>();
            if (sum.LandColors.Length > 0) parts.Add($"Lands make {ColorWords(sum.LandColors)}");
            if (sum.SpellColors.Length > 0) parts.Add($"spells need {ColorWords(sum.SpellColors)}");
            if (sum.MissingColors.Length > 0) parts.Add($"no land yet for {ColorWords(sum.MissingColors)}");
            if (sum.ManaValues.Count > 0) parts.Add("mana values " + string.Join(", ", sum.ManaValues));
            if (sum.ModalLands > 0) parts.Add($"{sum.ModalLands} spell{(sum.ModalLands == 1 ? "" : "s")} with a land on the back");
            MulliganInfo.Text = parts.Count == 0 ? "" : string.Join(" · ", parts) + ".";
            BtnKeep.ToolTip = bottom > 0 ? $"Keep, then pick {bottom} card{(bottom == 1 ? "" : "s")} to put on the bottom" : "Keep this hand";
        }

        private static string ColorWords(string colors) => string.Join(" ", colors.Select(c => c switch
        {
            'W' => "white", 'U' => "blue", 'B' => "black", 'R' => "red", 'G' => "green", _ => c.ToString(),
        }));

        // ── The card under the mouse ─────────────────────────────────────
        /// <summary>The card under the mouse: grown to 200% where it sits (the hand lifts its own card).</summary>
        private void ShowInPanel(GameCard? c) => ShowHover(c);

        /// <summary>The window is in front but nothing in it has the keyboard (a dialog just closed): the window takes it, so the keys work.</summary>
        private void KeepKeys()
        {
            if (IsActive && !IsKeyboardFocusWithin) Keyboard.Focus(this);
        }

        /// <summary>The live card with this id (cards are copied by Undo, so look them up by id).</summary>
        private GameCard? Find(int id) => id == 0 || _game.Seats.Count == 0 ? null : Me.Find(id);

        /// <summary>✕ on the work-in-progress note: hidden until the table is opened again.</summary>
        private void PreviewNotice_Close(object sender, RoutedEventArgs e) => PreviewNotice.Visibility = Visibility.Collapsed;
    }
}
