using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace BreakersOfE.Views.Playtest
{
    /// <summary>
    /// Coins flipping and dice rolling, as the card says (five coins for Ral Zarek's −7, X six-sided dice for Attempted Murder,
    /// a d20 …): each one tumbles for a moment, then lands on what the table already rolled (the log has it too). OK closes it.
    /// </summary>
    internal sealed class RollWindow : Window
    {
        private readonly List<(Border Face, TextBlock Text, string Final)> _pieces = new();
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(70) };
        private readonly TextBlock _summary = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Hidden };
        private readonly Button _ok = new() { Content = "OK", Padding = new Thickness(22, 5, 22, 5), IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), IsEnabled = false };
        private readonly bool _coins;
        private readonly int _sides;
        private int _ticks;

        /// <param name="results">Coins: "H"/"T" (heads, tails) or "W"/"L" (won, lost the flip); dice: the numbers rolled.</param>
        /// <param name="sides">Dice: how many sides (0 for coins).</param>
        public RollWindow(Window owner, string source, string what, IReadOnlyList<string> results, int sides)
        {
            Owner = owner;
            _coins = sides == 0;
            _sides = Math.Max(2, sides);
            Title = source;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            MaxWidth = 760;
            SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
            SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

            var root = new StackPanel { Margin = new Thickness(20, 16, 20, 16), MinWidth = 320 };
            root.Children.Add(new TextBlock { Text = source, FontSize = 18, FontWeight = FontWeights.SemiBold });
            var sub = new TextBlock { Text = what, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 12), MaxWidth = 700 };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            root.Children.Add(sub);
            var row = new WrapPanel { MaxWidth = 700 };
            foreach (var r in results)
            {
                var text = new TextBlock
                {
                    FontSize = _coins ? 15 : 22, FontWeight = FontWeights.Bold, Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                };
                var face = new Border
                {
                    Width = 64, Height = 64, Margin = new Thickness(0, 0, 10, 10), Child = text,
                    CornerRadius = new CornerRadius(_coins ? 32 : 10), BorderThickness = new Thickness(2), BorderBrush = Brushes.White,
                    Background = new SolidColorBrush(_coins ? Color.FromRgb(0xB0, 0x8A, 0x2E) : Color.FromRgb(0x2F, 0x5F, 0xB8)),
                    RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(0),
                    ToolTip = _coins ? "Coin" : $"d{_sides}",
                };
                row.Children.Add(face);
                _pieces.Add((face, text, r));
            }
            root.Children.Add(row);
            root.Children.Add(_summary);
            root.Children.Add(_ok);
            Content = root;

            _summary.Text = Summary(results);
            _timer.Tick += (_, _) => Tumble();
            Loaded += (_, _) => _timer.Start();
            Closed += (_, _) => _timer.Stop();
        }

        private string Summary(IReadOnlyList<string> results)
        {
            if (!_coins) return results.Count == 1 ? $"Rolled {results[0]}." : $"Rolled {string.Join(", ", results)} (total {results.Sum(r => int.TryParse(r, out int v) ? v : 0)}).";
            if (results.All(r => r is "W" or "L")) return results.Count == 1 ? (results[0] == "W" ? "You won the flip." : "You lost the flip.") : $"Won {results.Count(r => r == "W")} of {results.Count}.";
            int heads = results.Count(r => r == "H");
            return $"{heads} heads, {results.Count - heads} tails.";
        }

        private static string Shown(string r) => r switch { "H" => "Heads", "T" => "Tails", "W" => "Won", "L" => "Lost", _ => r };

        /// <summary>Each piece spins and shows a random face; after a moment they land, one after another.</summary>
        private void Tumble()
        {
            _ticks++;
            bool any = false;
            for (int i = 0; i < _pieces.Count; i++)
            {
                var (face, text, final) = _pieces[i];
                bool landed = _ticks > 10 + i * 2;
                if (landed)
                {
                    text.Text = Shown(final);
                    ((RotateTransform)face.RenderTransform).Angle = 0;
                    if (_coins && final is "T" or "L") face.Background = new SolidColorBrush(Color.FromRgb(0x7A, 0x7A, 0x7A));
                    continue;
                }
                any = true;
                ((RotateTransform)face.RenderTransform).Angle = (_ticks * 37 + i * 50) % 360;
                text.Text = _coins ? (RandomNumberGenerator.GetInt32(2) == 0 ? "Heads" : "Tails") : (RandomNumberGenerator.GetInt32(_sides) + 1).ToString();
            }
            if (any) return;
            _timer.Stop();
            _summary.Visibility = Visibility.Visible;
            _ok.IsEnabled = true;
            _ok.Focus();
        }
    }
}
