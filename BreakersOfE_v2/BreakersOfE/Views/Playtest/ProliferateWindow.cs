using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BreakersOfE.Playtest;

namespace BreakersOfE.Views.Playtest
{
    /// <summary>
    /// Proliferate: choose any number of permanents and players with counters; each gets one more of each kind already there.
    /// The caster's side shows first; the buttons along the top switch to another player's side and back (what's ticked stays
    /// ticked). OK proliferates; None (or Esc) chooses nothing.
    /// </summary>
    internal sealed class ProliferateWindow : Window
    {
        private readonly HashSet<int> _cards = new();
        private readonly HashSet<int> _players = new();
        private readonly StackPanel _side = new();
        private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 8) };
        private readonly TextBlock _count = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
        private readonly IReadOnlyList<Seat> _seats;
        private readonly List<GameCard> _permanents;
        private readonly List<Seat> _withCounters;
        private readonly Func<GameCard, ImageSource?> _picture;
        private int _shown;

        public IReadOnlyCollection<int> Cards => _cards;
        public IReadOnlyCollection<int> Players => _players;

        public ProliferateWindow(Window owner, string source, int time, int times, Seat caster, IReadOnlyList<Seat> seats,
                                 List<GameCard> permanents, List<Seat> playersWithCounters, Func<GameCard, ImageSource?> picture)
        {
            Owner = owner;
            _seats = seats;
            _permanents = permanents;
            _withCounters = playersWithCounters;
            _picture = picture;
            _shown = caster.Index;
            Title = $"{source}: proliferate";
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Width = 760;
            SizeToContent = SizeToContent.Height;
            MaxHeight = Math.Max(500, SystemParameters.WorkArea.Height * 0.9);
            SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
            SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

            var root = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };
            var top = new StackPanel();
            top.Children.Add(new TextBlock { Text = $"{source}: proliferate" + (times > 1 ? $" ({time} of {times})" : ""), FontSize = 18, FontWeight = FontWeights.SemiBold });
            var sub = new TextBlock
            {
                Text = "Tick any number of permanents and players with counters: each gets one more of each kind of counter already there. " +
                       "Your side first; the buttons switch sides (what you tick stays ticked).",
                FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0),
            };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            top.Children.Add(sub);
            top.Children.Add(_tabs);
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);

            var buttons = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var ok = new Button { Content = "OK", Padding = new Thickness(18, 5, 18, 5), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            ok.Click += (_, _) => DialogResult = true;
            var none = new Button { Content = "None", Padding = new Thickness(18, 5, 18, 5), IsCancel = true };
            right.Children.Add(ok);
            right.Children.Add(none);
            DockPanel.SetDock(right, Dock.Right);
            buttons.Children.Add(right);
            buttons.Children.Add(_count);
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);
            root.Children.Add(new ScrollViewer { Content = _side, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 520 });
            Content = root;
            Build();
        }

        private void Build()
        {
            _tabs.Children.Clear();
            foreach (var s in _seats)
            {
                var seat = s;
                int ticked = _permanents.Count(p => p.Seat == seat.Index && _cards.Contains(p.Id)) + (_players.Contains(seat.Index) ? 1 : 0);
                var b = new Button
                {
                    Content = (seat.IsYou ? "Your side" : seat.Name + "'s side") + (ticked > 0 ? $" ({ticked})" : ""),
                    Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 6, 0),
                    FontWeight = seat.Index == _shown ? FontWeights.Bold : FontWeights.Normal,
                };
                b.Click += (_, _) => { _shown = seat.Index; Build(); };
                _tabs.Children.Add(b);
            }

            _side.Children.Clear();
            var shown = _seats.First(s2 => s2.Index == _shown);
            if (_withCounters.Any(p => p.Index == shown.Index))
            {
                string what = string.Join(", ", new[] { shown.Poison > 0 ? $"{shown.Poison} poison" : "", shown.Energy > 0 ? $"{shown.Energy} energy" : "", shown.Experience > 0 ? $"{shown.Experience} experience" : "" }.Where(t => t.Length > 0));
                var pc = new CheckBox { Content = $"{(shown.IsYou ? "You" : shown.Name)} (the player: {what})", IsChecked = _players.Contains(shown.Index), Margin = new Thickness(0, 0, 0, 8), FontWeight = FontWeights.SemiBold };
                pc.Click += (_, _) => { if (pc.IsChecked == true) _players.Add(shown.Index); else _players.Remove(shown.Index); Build(); };
                _side.Children.Add(pc);
            }
            var mine = _permanents.Where(p => p.Seat == shown.Index).ToList();
            if (mine.Count == 0 && !_withCounters.Any(p => p.Index == shown.Index))
                _side.Children.Add(new TextBlock { Text = "Nothing with counters on this side.", FontStyle = FontStyles.Italic, Margin = new Thickness(0, 4, 0, 4) });
            if (mine.Count > 1)
            {
                var all = new Button { Content = "Tick all on this side", Padding = new Thickness(10, 2, 10, 3), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
                all.Click += (_, _) => { foreach (var p in mine) _cards.Add(p.Id); Build(); };
                _side.Children.Add(all);
            }
            var wrap = new WrapPanel();
            foreach (var p in mine)
            {
                var card = p;
                bool on = _cards.Contains(card.Id);
                var tile = new Border
                {
                    Width = 150, Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(6), CornerRadius = new CornerRadius(6),
                    BorderThickness = new Thickness(2), Cursor = System.Windows.Input.Cursors.Hand,
                    BorderBrush = on ? Brushes.Gold : new SolidColorBrush(Color.FromArgb(0x50, 0x80, 0x80, 0x80)),
                    Background = on ? new SolidColorBrush(Color.FromArgb(0x40, 0xD4, 0xA0, 0x20)) : new SolidColorBrush(Color.FromArgb(0x20, 0x80, 0x80, 0x80)),
                };
                var sp = new StackPanel();
                if (_picture(card) is { } pic) sp.Children.Add(new Image { Source = pic, Width = 136, Height = 190, Stretch = Stretch.Uniform });
                sp.Children.Add(new TextBlock { Text = card.ShownName, FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
                sp.Children.Add(new TextBlock { Text = card.CountersText, FontSize = 11, TextWrapping = TextWrapping.Wrap });
                tile.Child = sp;
                tile.MouseLeftButtonUp += (_, _) => { if (!_cards.Remove(card.Id)) _cards.Add(card.Id); Build(); };
                wrap.Children.Add(tile);
            }
            _side.Children.Add(wrap);
            int n = _cards.Count + _players.Count;
            _count.Text = n == 0 ? "Nothing chosen yet." : $"{n} chosen.";
        }
    }
}
