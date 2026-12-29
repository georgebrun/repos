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
    /// An attacker blocked by two or more creatures (or with trample): its player divides its combat damage among the blockers as
    /// they choose (there's no damage order any more), with trample the rest to the player once every blocker has lethal damage.
    /// Each row shows what it would do ("3 · dies"). OK when it all adds up to the attacker's power.
    /// </summary>
    internal sealed class DamageAssignWindow : Window
    {
        private readonly GameCard _attacker;
        private readonly int _power;
        private readonly bool _trample;
        private readonly List<(GameCard Blocker, int Lethal)> _blockers;
        private readonly Dictionary<int, int> _amounts = new();              // blocker id → damage; 0 = the player (trample)
        private readonly StackPanel _rows = new();
        private readonly TextBlock _status = new() { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap };
        private readonly Button _ok = new() { Content = "OK", Padding = new Thickness(18, 5, 18, 5), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        private readonly string _defender;

        /// <summary>The damage chosen: (blocker id, amount), and (0, amount) for the player.</summary>
        public List<(int Target, int Amount)> Split => _amounts.Where(kv => kv.Value > 0).Select(kv => (kv.Key, kv.Value)).ToList();

        public DamageAssignWindow(Window owner, GameCard attacker, int power, bool trample, List<(GameCard Blocker, int Lethal)> blockers, string defender)
        {
            Owner = owner;
            _attacker = attacker;
            _power = power;
            _trample = trample;
            _blockers = blockers;
            _defender = defender;
            Title = $"{attacker.ShownName}: divide its combat damage";
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
            SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

            // The suggestion: lethal damage to each blocker in turn, the rest to the last one (with trample, to the player).
            int left = power;
            foreach (var (b, lethal) in blockers) { int give = Math.Min(left, lethal); _amounts[b.Id] = give; left -= give; }
            if (left > 0)
            {
                if (trample) _amounts[0] = left;
                else if (blockers.Count > 0) _amounts[blockers[^1].Blocker.Id] += left;
            }

            var root = new StackPanel { Margin = new Thickness(18, 14, 18, 14), MinWidth = 420 };
            root.Children.Add(new TextBlock { Text = $"{attacker.ShownName} deals {power} combat damage", FontSize = 17, FontWeight = FontWeights.SemiBold });
            var sub = new TextBlock
            {
                Text = "Divide it among its blockers as you choose" + (trample ? $"; with trample, what's left once every blocker has lethal damage can go to {defender}." : "."),
                FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 10), MaxWidth = 480,
            };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            root.Children.Add(sub);
            root.Children.Add(_rows);
            root.Children.Add(_status);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            _ok.Click += (_, _) => DialogResult = true;
            buttons.Children.Add(_ok);
            buttons.Children.Add(new Button { Content = "Cancel", Padding = new Thickness(14, 5, 14, 5), IsCancel = true });
            root.Children.Add(buttons);
            Content = root;
            Build();
        }

        private void Build()
        {
            _rows.Children.Clear();
            foreach (var (b, lethal) in _blockers)
                _rows.Children.Add(Row(b.Id, $"{b.ShownName}  {b.PowerNow}/{b.ToughnessNow}" + (b.Damage > 0 ? $" ({b.Damage} damage on it)" : ""), lethal));
            if (_trample) _rows.Children.Add(Row(0, _defender + " (trample)", 0));
            int given = _amounts.Values.Sum();
            bool lethalAll = _blockers.All(t => _amounts.GetValueOrDefault(t.Blocker.Id) >= t.Lethal);
            bool playerOk = _amounts.GetValueOrDefault(0) == 0 || lethalAll;
            _ok.IsEnabled = given == _power && playerOk;
            _status.Text = given != _power ? $"{given} of {_power} given: {(given < _power ? $"{_power - given} left to give" : $"{given - _power} too many")}."
                         : !playerOk ? $"Trample: every blocker needs lethal damage before any goes to {_defender}."
                         : "All of it is given.";
            _status.Foreground = _ok.IsEnabled ? new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50)) : new SolidColorBrush(Color.FromRgb(0xE0, 0xA0, 0x30));
        }

        private FrameworkElement Row(int id, string label, int lethal)
        {
            int n = _amounts.GetValueOrDefault(id);
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var minus = new Button { Content = "−", Width = 30, Margin = new Thickness(8, 0, 4, 0), IsEnabled = n > 0 };
            var plus = new Button { Content = "+", Width = 30, IsEnabled = _amounts.Values.Sum() < _power };
            minus.Click += (_, _) => { _amounts[id] = Math.Max(0, n - 1); Build(); };
            plus.Click += (_, _) => { _amounts[id] = n + 1; Build(); };
            var count = new TextBlock { Text = n.ToString(), Width = 28, TextAlignment = TextAlignment.Center, FontSize = 15, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
            var chip = new Border
            {
                CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(id != 0 && n >= lethal && n > 0 ? Color.FromRgb(0xB0, 0x28, 0x28) : Color.FromRgb(0x55, 0x55, 0x55)),
                Child = new TextBlock
                {
                    Foreground = Brushes.White, FontSize = 11, FontWeight = FontWeights.SemiBold,
                    Text = id == 0 ? $"{n} to the player" : n == 0 ? $"none (lethal: {lethal})" : n >= lethal ? $"{n} · dies" : $"{n} · lives (lethal: {lethal})",
                },
            };
            DockPanel.SetDock(chip, Dock.Right);
            DockPanel.SetDock(plus, Dock.Right);
            DockPanel.SetDock(count, Dock.Right);
            DockPanel.SetDock(minus, Dock.Right);
            row.Children.Add(chip);
            row.Children.Add(plus);
            row.Children.Add(count);
            row.Children.Add(minus);
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, MinWidth = 220 });
            return row;
        }
    }
}
