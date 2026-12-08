using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BreakersOfE.Playtest;

namespace BreakersOfE.Views.Playtest
{
    /// <summary>
    /// Playing a card: what to tap for its cost. The pool pays first; a suggestion of
    /// untapped sources is ticked (click a source to tick or untick it, and pick what a
    /// dual land makes). Pay taps them and spends the mana; Skip plays it unpaid; Cancel
    /// doesn't play it.
    /// </summary>
    internal sealed class ManaPayDialog : Window
    {
        public enum Outcome { Cancel, Skip, Pay }

        public Outcome Result { get; private set; } = Outcome.Cancel;
        /// <summary>The cost paid (X counted), and what was tapped for it.</summary>
        public string Cost { get; private set; } = "";
        public int X { get; private set; }
        public List<(GameCard Card, ManaOption Option)> Taps { get; } = new();

        private readonly GameCard _card;
        private readonly bool _back;
        private readonly int _tax;
        private readonly IReadOnlyDictionary<string, int> _pool;
        private readonly IReadOnlyList<(GameCard Card, List<ManaOption> Options, string[] Makes)> _sources;
        private readonly Dictionary<int, int> _picked = new();             // card id → the option it taps for
        private readonly WrapPanel _tiles = new() { Margin = new Thickness(0, 6, 0, 0) };
        private readonly StackPanel _costRow = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _status = new() { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
        private readonly TextBox _x = new() { Width = 50, Text = "0", Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        private readonly Button _pay = new() { Content = "Pay", Padding = new Thickness(16, 4, 16, 4), IsDefault = true };

        /// <summary>A cost of its own instead of the card's (a kicker: "{5}"); null = the card's mana cost.</summary>
        private readonly string? _fixedCost;

        /// <summary>The most X can be ("X can't be greater than …", an ability's room left); null = no limit.</summary>
        private readonly int? _xMax;
        private bool _settingX;                                              // X set from the clicked mana: don't re-suggest

        public ManaPayDialog(Window owner, GameCard card, bool back, int tax, IReadOnlyDictionary<string, int> pool,
                             IReadOnlyList<(GameCard Card, List<ManaOption> Options, string[] Makes)> sources, string? fixedCost = null, string what = "",
                             int? xMax = null, string xNote = "", int startX = 0)
        {
            _card = card; _back = back; _tax = tax; _pool = pool; _sources = sources; _fixedCost = fixedCost; _xMax = xMax;
            if (startX > 0) _x.Text = startX.ToString();
            Owner = owner;
            Title = (what.Length > 0 ? what + " for " : "Pay for ") + card.FaceName(back ? 1 : 0);
            Width = 620;
            SizeToContent = SizeToContent.Height;
            MaxHeight = 640;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
            SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

            var root = new StackPanel { Margin = new Thickness(16, 12, 16, 12) };
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(new TextBlock { Text = $"{card.FaceName(back ? 1 : 0)}: pay ", FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            head.Children.Add(_costRow);
            if (HasX)
            {
                head.Children.Add(new TextBlock { Text = "   X =", VerticalAlignment = VerticalAlignment.Center });
                head.Children.Add(_x);
                _x.TextChanged += (_, _) => { if (!_settingX) Suggest(); Rebuild(); };
            }
            root.Children.Add(head);
            if (HasX)
                root.Children.Add(Small((xNote.Length > 0 ? xNote + " " : _xMax is int mx ? $"X can be at most {mx}. " : "") +
                                        "Type X, or click mana sources: each one past the rest of the cost adds 1 to X."));
            if (tax > 0) root.Children.Add(Small($"Commander tax {{{tax}}} included."));
            root.Children.Add(Small(pool.Values.Sum() > 0
                ? "Your pool pays first: " + ManaSources.Symbols(string.Concat(pool.SelectMany(kv => Enumerable.Repeat(kv.Key, kv.Value)))) + "."
                : "Your pool is empty."));
            root.Children.Add(Small(sources.Count > 0 ? "Untapped mana sources (the suggestion is ticked; click one to tick or untick it):" : "No untapped mana sources."));
            root.Children.Add(new ScrollViewer { Content = _tiles, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            root.Children.Add(_status);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var skip = new Button { Content = "Skip (play it unpaid)", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(8, 0, 0, 0) };
            var cancel = new Button { Content = "Cancel", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
            _pay.Click += (_, _) =>
            {
                Result = Outcome.Pay;
                Cost = CurrentCost();
                X = CurrentX();
                Taps.Clear();
                foreach (var s in _sources.Where(s => _picked.ContainsKey(s.Card.Id))) Taps.Add((s.Card, s.Options[_picked[s.Card.Id]]));
                DialogResult = true;
            };
            skip.Click += (_, _) => { Result = Outcome.Skip; X = CurrentX(); DialogResult = true; };
            buttons.Children.Add(_pay);
            buttons.Children.Add(skip);
            buttons.Children.Add(cancel);
            root.Children.Add(buttons);
            Content = root;

            Suggest();
            Rebuild();
        }

        private static TextBlock Small(string text)
        {
            var t = new TextBlock { Text = text, FontSize = 12, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
            t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            return t;
        }

        /// <summary>Whether this cost has an X: the card's own, or a given cost with {X} (an ability's "{X}, {T}: …").</summary>
        private bool HasX => _fixedCost != null ? _fixedCost.Contains("{X}", StringComparison.OrdinalIgnoreCase) : ManaPayment.HasX(_card, _back);

        private int CurrentX()
        {
            int n = int.TryParse(_x.Text.Trim(), out int v) && v > 0 ? Math.Min(v, 99) : 0;
            return _xMax is int max ? Math.Min(n, Math.Max(0, max)) : n;
        }

        private string CurrentCost(int? x = null)
        {
            int xv = x ?? CurrentX();
            if (_fixedCost == null) return ManaPayment.CostOf(_card, _back, _tax, xv);
            return Regex.Replace(_fixedCost, @"\{X\}", xv > 0 ? "{" + xv + "}" : "", RegexOptions.IgnoreCase);
        }

        /// <summary>
        /// X from the mana clicked: the pool and the ticked sources, less the rest of the cost ({B}{B} for Black Sun's Zenith).
        /// </summary>
        private void XFromClicks()
        {
            if (!HasX) return;
            if (CurrentCost(0) == CurrentCost(1)) return;                      // X isn't paid in mana (Soul Immolation's blight): the X you typed stays
            var made = _sources.Where(s => _picked.ContainsKey(s.Card.Id)).Select(s => s.Makes[_picked[s.Card.Id]]);
            int have = ManaPayment.After(_pool, made).Values.Sum();
            int rest = ManaPayment.Short(new Dictionary<string, int>(), CurrentCost(0));
            int x = Math.Max(0, have - rest);
            if (_xMax is int max) x = Math.Min(x, Math.Max(0, max));
            _settingX = true;
            try { _x.Text = x.ToString(); }
            finally { _settingX = false; }
        }

        private void Suggest()
        {
            _picked.Clear();
            foreach (var (c, o) in ManaPayment.Suggest(CurrentCost(), _pool, _sources))
            {
                var s = _sources.First(x => x.Card.Id == c.Id);
                _picked[c.Id] = s.Options.IndexOf(o);
            }
        }

        private void Rebuild()
        {
            string cost = CurrentCost();
            _costRow.Children.Clear();
            foreach (Match m in Regex.Matches(cost, @"\{([^}]+)\}"))
            {
                string sym = m.Groups[1].Value.ToUpperInvariant();
                _costRow.Children.Add(sym.Length == 1 && "WUBRGC".Contains(sym) ? PlaytestWindow.Pip(sym, 22)
                                     : PlaytestWindow.Pip(sym.Contains('/') ? sym[..1] : "C", 22, sym.Contains('/') ? sym.Replace("/", "") : sym));
            }
            if (cost.Length == 0) _costRow.Children.Add(new TextBlock { Text = "nothing", VerticalAlignment = VerticalAlignment.Center });

            _tiles.Children.Clear();
            foreach (var src in _sources)
            {
                var s = src;
                bool on = _picked.TryGetValue(s.Card.Id, out int which);
                var tile = new Border
                {
                    Width = 132, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(6),
                    BorderThickness = new Thickness(2), Cursor = Cursors.Hand,
                    BorderBrush = on ? Brushes.Gold : new SolidColorBrush(Color.FromArgb(0x50, 0x80, 0x80, 0x80)),
                    Background = on ? new SolidColorBrush(Color.FromArgb(0x40, 0xD4, 0xA0, 0x20)) : new SolidColorBrush(Color.FromArgb(0x20, 0x80, 0x80, 0x80)),
                };
                var sp = new StackPanel();
                sp.Children.Add(new TextBlock { Text = s.Card.ShownName, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = s.Card.ShownName });
                if (s.Options.Count == 1)
                {
                    var pips = PlaytestWindow.Pips(s.Makes[0], 16);
                    pips.Margin = new Thickness(0, 4, 0, 0);
                    sp.Children.Add(pips);
                    if (s.Options[0].Cost.Length > 0 || s.Options[0].Damage > 0 || s.Options[0].Sacrifice)
                        sp.Children.Add(new TextBlock { Text = s.Options[0].Label, FontSize = 10, TextWrapping = TextWrapping.Wrap });
                }
                else
                {
                    var box = new ComboBox { Margin = new Thickness(0, 4, 0, 0), FontSize = 11 };
                    foreach (var o in s.Options) box.Items.Add(o.Label);
                    box.SelectedIndex = on ? which : 0;
                    box.SelectionChanged += (_, _) =>
                    {
                        _picked[s.Card.Id] = Math.Max(0, box.SelectedIndex);
                        XFromClicks();
                        Rebuild();
                    };
                    sp.Children.Add(box);
                }
                tile.Child = sp;
                tile.MouseLeftButtonUp += (_, e) =>
                {
                    if (e.OriginalSource is DependencyObject d && FindParent<ComboBox>(d) != null) return;   // choosing in the box
                    if (!_picked.Remove(s.Card.Id)) _picked[s.Card.Id] = 0;
                    XFromClicks();
                    Rebuild();
                };
                _tiles.Children.Add(tile);
            }

            var made = _sources.Where(s => _picked.ContainsKey(s.Card.Id)).Select(s => s.Makes[_picked[s.Card.Id]]);
            int shortBy = ManaPayment.Short(ManaPayment.After(_pool, made), cost);
            int taps = _picked.Count;
            _status.Text = cost.Length == 0 ? "Nothing to pay."
                : shortBy == 0 ? $"Covered: Pay taps {taps} source{(taps == 1 ? "" : "s")} and spends {cost}."
                : $"Short by {shortBy}: Pay spends what there is (the rest is yours to pay), or tick more.";
            _status.Foreground = shortBy == 0 ? new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50)) : new SolidColorBrush(Color.FromRgb(0xE0, 0xA0, 0x30));
        }

        private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
        {
            while (d != null)
            {
                if (d is T t) return t;
                d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return null;
        }
    }
}
