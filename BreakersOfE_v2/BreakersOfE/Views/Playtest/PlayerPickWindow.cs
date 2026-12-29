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
    /// Pick players ("any number of target players", "two target players", "target opponent"): a tick box for each player at the
    /// table (ready for eight), with their life. OK when the number ticked fits: from <c>min</c> to <c>max</c>.
    /// </summary>
    internal sealed class PlayerPickWindow : Window
    {
        private readonly List<(CheckBox Box, int Seat)> _boxes = new();
        private readonly Button _ok = new() { Content = "OK", Padding = new Thickness(18, 5, 18, 5), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        private readonly TextBlock _status = new() { Margin = new Thickness(0, 8, 0, 0), FontSize = 12 };
        private readonly int _min, _max;

        public List<int> Picked => _boxes.Where(b => b.Box.IsChecked == true).Select(b => b.Seat).ToList();

        public PlayerPickWindow(Window owner, string title, string prompt, IEnumerable<Seat> players, int min, int max, IEnumerable<int>? ticked = null)
        {
            Owner = owner;
            Title = title;
            var list = players.ToList();
            _min = Math.Min(min, list.Count);
            _max = Math.Max(_min, Math.Min(max, list.Count));
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
            SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

            var root = new StackPanel { Margin = new Thickness(18, 14, 18, 14), MinWidth = 340 };
            root.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold });
            var sub = new TextBlock { Text = prompt, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 10), MaxWidth = 440 };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            root.Children.Add(sub);
            var set = (ticked ?? Enumerable.Empty<int>()).ToHashSet();
            foreach (var p in list)
            {
                var box = new CheckBox
                {
                    Content = $"{(p.IsYou ? "You" : p.Name)}  ·  {p.Life} life", IsChecked = set.Contains(p.Index), Margin = new Thickness(0, 3, 0, 3), FontSize = 14,
                };
                box.Click += (_, _) =>
                {
                    // Exactly one: ticking another unticks the first.
                    if (_max == 1 && box.IsChecked == true) foreach (var other in _boxes.Where(b => b.Box != box)) other.Box.IsChecked = false;
                    Check();
                };
                _boxes.Add((box, p.Index));
                root.Children.Add(box);
            }
            root.Children.Add(_status);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            _ok.Click += (_, _) => DialogResult = true;
            buttons.Children.Add(_ok);
            buttons.Children.Add(new Button { Content = "Cancel", Padding = new Thickness(14, 5, 14, 5), IsCancel = true });
            root.Children.Add(buttons);
            Content = root;
            Check();
        }

        private void Check()
        {
            int n = _boxes.Count(b => b.Box.IsChecked == true);
            _ok.IsEnabled = n >= _min && n <= _max;
            _status.Text = _min == _max ? $"Pick {_min}: {n} ticked." : _max >= _boxes.Count && _min == 0 ? $"Any number: {n} ticked." : $"Pick {_min} to {_max}: {n} ticked.";
        }
    }
}
