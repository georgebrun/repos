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
        /// <summary>How much the payment was short by when Pay was pressed (house rule only: the rules grey Pay out).</summary>
        public int Short { get; private set; }

        /// <summary>Sources that can't pay now (summoning sick, tapped): shown greyed out, with why.</summary>
        private readonly IReadOnlyList<(GameCard Card, string Why)> _unusable;
        /// <summary>Short pays anyway (house rule: the spell goes to the graveyard); false: the rules, Pay waits until it's covered.</summary>
        private readonly bool _shortHouse;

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
                             int? xMax = null, string xNote = "", int startX = 0,
                             IReadOnlyList<(GameCard Card, string Why)>? unusable = null, bool shortIsHouseRule = false)
        {
            _card = card; _back = back; _tax = tax; _pool = pool; _sources = sources; _fixedCost = fixedCost; _xMax = xMax;
            _unusable = unusable ?? Array.Empty<(GameCard, string)>();
            _shortHouse = shortIsHouseRule;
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
            root.Children.Add(Small(sources.Count > 0 ? "Mana sources (the suggestion is ticked; click one to tick or untick it" +
                                    (sources.Any(x => x.Options.Any(o => o.Help.Length > 0)) ? "; creatures and artifacts that can convoke or improvise are here too" : "") + "):"
                                  : "No untapped mana sources."));
            root.Children.Add(new ScrollViewer { Content = _tiles, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            root.Children.Add(_status);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var skip = new Button { Content = "Skip (I'll pay it myself)", ToolTip = "Play it without the table paying: for mana you count yourself", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(8, 0, 0, 0) };
            var cancel = new Button { Content = "Cancel", ToolTip = "Don't cast it: it stays where it was, and nothing is tapped", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
            _pay.Click += (_, _) =>
            {
                Result = Outcome.Pay;
                Cost = CurrentCost();
                Short = ShortNow();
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
            // With an X: the X box has the keyboard, its number selected, so typing a number sets it.
            if (HasX) Loaded += (_, _) => { Keyboard.Focus(_x); _x.SelectAll(); };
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
            // The same source several times (five Plains, three Eldrazi Spawn): one tile with how many to use, like the table's piles,
            // so the rest isn't a long scroll away.
            var groups = new List<List<(GameCard Card, List<ManaOption> Options, string[] Makes)>>();
            foreach (var src in _sources)
            {
                var g = Groupable(src) ? groups.FirstOrDefault(x => Groupable(x[0]) && x[0].Card.ShownName == src.Card.ShownName &&
                                                                     x[0].Makes[0] == src.Makes[0] && x[0].Options[0].Label == src.Options[0].Label) : null;
                if (g != null) g.Add(src); else groups.Add(new() { src });
            }
            foreach (var grp in groups)
            {
                if (grp.Count > 1) { _tiles.Children.Add(GroupTile(grp)); continue; }
                var s = grp[0];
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
                        TrimSurplus(s.Card.Id);
                        XFromClicks();
                        Rebuild();
                    };
                    sp.Children.Add(box);
                }
                tile.Child = sp;
                tile.MouseLeftButtonUp += (_, e) =>
                {
                    if (e.OriginalSource is DependencyObject d && FindParent<ComboBox>(d) != null) return;   // choosing in the box
                    if (!_picked.Remove(s.Card.Id)) { _picked[s.Card.Id] = 0; TrimSurplus(s.Card.Id); }
                    XFromClicks();
                    Rebuild();
                };
                _tiles.Children.Add(tile);
            }

            // Sources that can't pay now, the same card for the same reason on one tile ("Forest ×7", tapped).
            foreach (var same in _unusable.GroupBy(u => (u.Card.ShownName, u.Why)))
            {
                var (card, why) = same.First();
                int count = same.Count();
                var grey = new Border
                {
                    Width = 132, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(6),
                    BorderThickness = new Thickness(1), Opacity = 0.45, ToolTip = $"{card.ShownName}{(count > 1 ? $" ×{count}" : "")} can't pay now: {why}.",
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 0x80, 0x80, 0x80)), Background = new SolidColorBrush(Color.FromArgb(0x10, 0x80, 0x80, 0x80)),
                };
                var gp = new StackPanel();
                gp.Children.Add(new TextBlock { Text = count > 1 ? $"{card.ShownName} ×{count}" : card.ShownName, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
                gp.Children.Add(new TextBlock { Text = why, FontSize = 10, FontStyle = FontStyles.Italic });
                grey.Child = gp;
                _tiles.Children.Add(grey);
            }

            int shortBy = ShortNow();
            int taps = _picked.Count;
            _status.Text = cost.Length == 0 ? "Nothing to pay."
                : shortBy == 0 ? $"Covered: Pay taps {taps} source{(taps == 1 ? "" : "s")} and spends {cost}."
                : _shortHouse ? $"Short by {shortBy}: tick more, or Pay spends what's ticked and the spell goes to the graveyard (house rule)."
                : $"Short by {shortBy}: tick more sources. It can't be cast without paying its cost: Cancel leaves it where it was (nothing tapped).";
            _pay.IsEnabled = shortBy == 0 || cost.Length == 0 || _shortHouse;
            _status.Foreground = shortBy == 0 ? new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50)) : new SolidColorBrush(Color.FromRgb(0xE0, 0xA0, 0x30));
        }

        /// <summary>
        /// A source with one way to make mana and nothing to choose (a basic land, an Eldrazi Spawn, Elvish Mystic): it can share a tile
        /// with its like. Not creatures and artifacts that are only here to convoke or improvise (each is its own choice).
        /// </summary>
        private static bool Groupable((GameCard Card, List<ManaOption> Options, string[] Makes) s) =>
            s.Options.Count == 1 && s.Options[0].Help.Length == 0;

        /// <summary>
        /// Several of the same source as one tile, with a box for how many to use (tap, or sacrifice for a Spawn).
        /// Click ticks one more (all ticked: unticks them all); right-click unticks one.
        /// </summary>
        private Border GroupTile(List<(GameCard Card, List<ManaOption> Options, string[] Makes)> grp)
        {
            int ticked = grp.Count(x => _picked.ContainsKey(x.Card.Id));
            bool on = ticked > 0;
            var opt = grp[0].Options[0];
            string verb = !opt.NoTap ? "Tap" : opt.Sacrifice ? "Sacrifice" : "Use";
            var tile = new Border
            {
                Width = 132, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(2), Cursor = Cursors.Hand,
                BorderBrush = on ? Brushes.Gold : new SolidColorBrush(Color.FromArgb(0x50, 0x80, 0x80, 0x80)),
                Background = on ? new SolidColorBrush(Color.FromArgb(0x40, 0xD4, 0xA0, 0x20)) : new SolidColorBrush(Color.FromArgb(0x20, 0x80, 0x80, 0x80)),
                ToolTip = "Pick how many in the box. Or click: one more (with all of them, none). Right-click: one less.",
            };
            var sp = new StackPanel();
            string name = grp[0].Card.ShownName;
            sp.Children.Add(new TextBlock { Text = $"{name} ×{grp.Count}", FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = name });
            var pips = PlaytestWindow.Pips(grp[0].Makes[0], 16);
            pips.Margin = new Thickness(0, 4, 0, 0);
            sp.Children.Add(pips);
            if (opt.Cost.Length > 0 || opt.Damage > 0 || opt.Sacrifice || opt.Counter.Length > 0)
                sp.Children.Add(new TextBlock { Text = opt.Label, FontSize = 10, TextWrapping = TextWrapping.Wrap });

            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            row.Children.Add(new TextBlock { Text = verb, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
            var box = new ComboBox { Margin = new Thickness(4, 0, 4, 0), FontSize = 11, MinWidth = 44 };
            for (int n = 0; n <= grp.Count; n++) box.Items.Add(n.ToString());
            box.SelectedIndex = ticked;                                        // before the handler: setting it isn't a choice
            box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) SetGroupCount(grp, box.SelectedIndex); };
            row.Children.Add(box);
            row.Children.Add(new TextBlock { Text = $"of {grp.Count}", FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(row);
            tile.Child = sp;

            tile.MouseLeftButtonUp += (_, e) =>
            {
                if (e.OriginalSource is DependencyObject d && FindParent<ComboBox>(d) != null) return;   // choosing in the box
                SetGroupCount(grp, ticked >= grp.Count ? 0 : ticked + 1);
            };
            tile.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (ticked > 0) SetGroupCount(grp, ticked - 1);
            };
            return tile;
        }

        /// <summary>
        /// Use exactly <paramref name="want"/> of a grouped source: the ones already ticked stay first. More than before:
        /// a suggested other source it replaces comes off (lands first), as with one tile.
        /// </summary>
        private void SetGroupCount(List<(GameCard Card, List<ManaOption> Options, string[] Makes)> grp, int want)
        {
            want = Math.Clamp(want, 0, grp.Count);
            int had = grp.Count(x => _picked.ContainsKey(x.Card.Id));
            var order = grp.Where(x => _picked.ContainsKey(x.Card.Id)).Concat(grp.Where(x => !_picked.ContainsKey(x.Card.Id))).ToList();
            for (int k = 0; k < order.Count; k++)
            {
                if (k < want) _picked[order[k].Card.Id] = 0;
                else _picked.Remove(order[k].Card.Id);
            }
            if (want > had) TrimSurplus(order[want - 1].Card.Id, grp.Select(x => x.Card.Id).ToList());
            XFromClicks();
            Rebuild();
        }

        /// <summary>
        /// A source was just ticked (a creature to convoke, an artifact to improvise, another land): the others it makes
        /// unneeded come off (lands first), so Pay doesn't tap more than the cost. Not with X (each one more adds to X).
        /// </summary>
        private void TrimSurplus(int justTicked, ICollection<int>? keep = null)
        {
            if (HasX || ShortNow() > 0) return;
            var others = _sources.Where(x => x.Card.Id != justTicked && (keep == null || !keep.Contains(x.Card.Id)) && _picked.ContainsKey(x.Card.Id))
                                 .OrderBy(x => x.Card.IsLandNow ? 0 : 1).ToList();
            foreach (var o in others)
            {
                int was = _picked[o.Card.Id];
                _picked.Remove(o.Card.Id);
                if (ShortNow() > 0) _picked[o.Card.Id] = was;                  // still needed
            }
        }

        /// <summary>How much of the cost the pool and the ticked sources leave unpaid now.</summary>
        private int ShortNow()
        {
            var made = _sources.Where(s => _picked.ContainsKey(s.Card.Id)).Select(s => s.Makes[_picked[s.Card.Id]]);
            return ManaPayment.Short(ManaPayment.After(_pool, made), CurrentCost());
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
