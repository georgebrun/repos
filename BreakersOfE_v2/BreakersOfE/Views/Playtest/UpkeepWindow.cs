using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BreakersOfE.Views.Playtest
{
    /// <summary>
    /// One thing the upkeep asks (Pact of Negation's payment, cumulative upkeep, "at the beginning of your upkeep, …", rebound):
    /// the card, what it says, and a button for each answer. <see cref="Answer"/> is the button pressed (its index); a must has
    /// no way out but its buttons.
    /// </summary>
    internal sealed class UpkeepWindow : Window
    {
        public int Answer { get; private set; } = -1;
        private readonly bool _must;

        public UpkeepWindow(Window owner, string source, string text, ImageSource? picture, IReadOnlyList<string> answers, bool must, string note = "")
        {
            Owner = owner;
            _must = must;
            Title = $"Upkeep — {source}";
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
            SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

            var root = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };
            if (picture != null)
            {
                var img = new Image { Source = picture, Width = 180, Height = 251, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Top };
                DockPanel.SetDock(img, Dock.Left);
                root.Children.Add(img);
            }
            var right = new StackPanel { MaxWidth = 460 };
            var bar = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)), CornerRadius = new CornerRadius(5), Padding = new Thickness(10, 4, 10, 5),
                Child = new TextBlock { Text = "UPKEEP · " + source, Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 13, TextWrapping = TextWrapping.Wrap },
            };
            right.Children.Add(bar);
            right.Children.Add(new TextBlock { Text = text, FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });
            if (note.Length > 0)
            {
                var n = new TextBlock { Text = note, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
                n.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
                right.Children.Add(n);
            }
            var buttons = new WrapPanel { Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
            for (int i = 0; i < answers.Count; i++)
            {
                int k = i;
                var b = new Button { Content = answers[i], Padding = new Thickness(16, 5, 16, 5), Margin = new Thickness(8, 0, 0, 0), IsDefault = i == 0 };
                b.Click += (_, _) => { Answer = k; DialogResult = true; };
                buttons.Children.Add(b);
            }
            right.Children.Add(buttons);
            root.Children.Add(right);
            Content = root;
            Closing += (_, e) => { if (_must && Answer < 0) e.Cancel = true; };   // a must: answered with a button
        }
    }
}
