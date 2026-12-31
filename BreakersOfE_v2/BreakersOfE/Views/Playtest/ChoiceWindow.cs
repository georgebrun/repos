using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace BreakersOfE.Views.Playtest
{
    /// <summary>
    /// Pick one from a list, or type it ("As this enters, choose a card name", "choose a color"): an editable drop-down that finds as
    /// you type. OK takes what's in the box, even a name not in the list.
    /// </summary>
    internal sealed class ChoiceWindow : Window
    {
        private readonly ComboBox _box;

        /// <summary>What was chosen (trimmed), or null: cancelled or left empty.</summary>
        public string? Chosen { get; private set; }

        public ChoiceWindow(Window owner, string title, string prompt, IReadOnlyList<string> choices)
        {
            Owner = owner;
            Title = title;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
            SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

            var root = new StackPanel { Margin = new Thickness(18, 14, 18, 14), MinWidth = 360 };
            root.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold });
            var sub = new TextBlock { Text = prompt, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 10), MaxWidth = 440 };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            root.Children.Add(sub);
            _box = new ComboBox { IsEditable = true, IsTextSearchEnabled = true, ItemsSource = choices.ToList(), MinWidth = 320, FontSize = 14 };
            if (choices.Count > 0 && choices.Count <= 8) _box.SelectedIndex = 0;     // a short list (the colors): the first one ready
            root.Children.Add(_box);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            var ok = new Button { Content = "OK", Padding = new Thickness(18, 5, 18, 5), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Cancel", Padding = new Thickness(14, 5, 14, 5), IsCancel = true };
            ok.Click += (_, _) =>
            {
                string text = (_box.Text ?? "").Trim();
                Chosen = text.Length > 0 ? text : null;
                DialogResult = Chosen != null;
            };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            root.Children.Add(buttons);
            Content = root;
            Loaded += (_, _) => _box.Focus();
        }
    }
}
