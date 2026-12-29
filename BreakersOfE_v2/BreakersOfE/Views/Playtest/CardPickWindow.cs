using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BreakersOfE.Playtest;
using BreakersOfE.Services;

namespace BreakersOfE.Views.Playtest
{
    /// <summary>
    /// Pick cards from a set the table offers ("Return target creature card from your graveyard to the battlefield",
    /// "any number of target creature cards", "a permanent card from among them"): click to tick (a number shows the
    /// order), between <c>min</c> and <c>max</c>, then OK. Cancel (or Esc) picks none. The result is in the order clicked.
    /// </summary>
    internal sealed class CardPickWindow : Window
    {
        private const double CardW = 140;
        private readonly List<int> _picked = new();
        private readonly Dictionary<int, (Border Frame, TextBlock Order)> _tiles = new();
        private readonly Button _ok = new() { Content = "OK", Padding = new Thickness(18, 5, 18, 5), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        private readonly TextBlock _count = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        private readonly int _min, _max;

        /// <summary>The cards picked, in the order clicked (empty: none, or cancelled).</summary>
        internal IReadOnlyList<int> Picked => _picked;

        internal CardPickWindow(Window owner, string title, string prompt, IReadOnlyList<GameCard> cards, int min, int max, string orderNote = "",
                                Func<GameCard, string>? caption = null, Func<GameCard, (string Section, string Part)>? groupOf = null, bool must = false)
        {
            _min = Math.Max(0, Math.Min(min, cards.Count));
            _max = Math.Max(_min, Math.Min(max, cards.Count));
            Owner = owner;
            Title = title;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            MaxWidth = Math.Max(700, SystemParameters.WorkArea.Width * 0.9);
            MaxHeight = Math.Max(500, SystemParameters.WorkArea.Height * 0.9);
            SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
            SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

            var root = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };
            var top = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            top.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold });
            var sub = new TextBlock
            {
                Text = prompt + (orderNote.Length > 0 ? " " + orderNote : ""), FontSize = 13, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0), MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Left,
            };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            top.Children.Add(sub);
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);

            var buttons = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Content = _min == 0 ? "None" : "Cancel", Padding = new Thickness(18, 5, 18, 5), IsCancel = true };
            _ok.Click += (_, _) => { DialogResult = true; };
            cancel.Click += (_, _) => { _picked.Clear(); DialogResult = false; };
            right.Children.Add(_ok);
            // A must ("discards three cards", the rules say so): no Cancel, and the window stays until the picks are made.
            if (!must) right.Children.Add(cancel);
            else
            {
                cancel.IsCancel = false;
                Closing += (_, e) => { if (DialogResult != true) e.Cancel = true; };
            }
            DockPanel.SetDock(right, Dock.Right);
            buttons.Children.Add(right);
            buttons.Children.Add(_count);
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);

            var row = new WrapPanel { MaxWidth = Math.Max(4, Math.Min(cards.Count, 6)) * (CardW + 12) };
            if (groupOf != null) row.MaxWidth = 6 * (CardW + 12);
            string lastSection = "\0", lastPart = "\0";
            foreach (var c in cards)
            {
                // Sections ("Basic lands", "Nonbasic lands") and their parts ("Tapped · 3", a line, "Untapped · 2"), each on its own row.
                if (groupOf != null)
                {
                    var (section, part) = groupOf(c);
                    if (section != lastSection)
                    {
                        row.Children.Add(new TextBlock { Text = section, FontSize = 15, FontWeight = FontWeights.SemiBold, Width = row.MaxWidth, Margin = new Thickness(6, lastSection == "\0" ? 0 : 14, 0, 2) });
                        lastSection = section; lastPart = "\0";
                    }
                    if (part != lastPart)
                    {
                        if (lastPart != "\0")
                            row.Children.Add(new Border { Height = 2, Width = row.MaxWidth - 12, Margin = new Thickness(6, 6, 6, 6), Background = new SolidColorBrush(Color.FromArgb(0x90, 0x90, 0x90, 0x90)) });
                        int n = cards.Count(o => groupOf(o) == (section, part));
                        var label = new TextBlock { Text = $"{part} · {n}", FontSize = 12, FontWeight = FontWeights.SemiBold, Width = row.MaxWidth, Margin = new Thickness(6, 2, 0, 2) };
                        label.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
                        row.Children.Add(label);
                        lastPart = part;
                    }
                }
                var img = new Image { Width = CardW, Height = CardW * 680.0 / 488.0, Stretch = Stretch.Fill, Source = CardPictures.CardBack };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                var grid = new Grid();
                grid.Children.Add(img);
                var order = new TextBlock
                {
                    FontSize = 22, FontWeight = FontWeights.Bold, Foreground = Brushes.Black, Background = Brushes.Gold,
                    Padding = new Thickness(8, 0, 8, 2), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 6, 6, 0), Visibility = Visibility.Collapsed,
                };
                grid.Children.Add(order);
                var frame = new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = grid, BorderBrush = Brushes.Gold, BorderThickness = new Thickness(0), Cursor = Cursors.Hand, ToolTip = c.ShownName };
                var box = new StackPanel { Margin = new Thickness(6) };
                box.Children.Add(frame);
                box.Children.Add(new TextBlock { Text = caption?.Invoke(c) ?? c.ShownName, FontSize = 12, Width = CardW, TextWrapping = caption != null ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });
                if (c.Tapped && caption != null) img.Opacity = 0.75;                     // tapped: a little dimmer (the caption says so)
                int id = c.Id;
                frame.MouseLeftButtonUp += (_, _) => Toggle(id);
                _tiles[id] = (frame, order);
                row.Children.Add(box);
                _ = LoadAsync(img, c);
            }
            root.Children.Add(new ScrollViewer { Content = row, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            Content = root;
            PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { _picked.Clear(); DialogResult = false; } };
            Refresh();
        }

        private void Toggle(int id)
        {
            if (_picked.Contains(id)) _picked.Remove(id);
            else if (_picked.Count < _max) _picked.Add(id);
            else if (_max == 1) { _picked.Clear(); _picked.Add(id); }               // one to pick: a click changes it
            Refresh();
        }

        private void Refresh()
        {
            foreach (var (id, t) in _tiles)
            {
                int at = _picked.IndexOf(id);
                t.Frame.BorderThickness = new Thickness(at >= 0 ? 4 : 0);
                t.Order.Visibility = at >= 0 && _max > 1 ? Visibility.Visible : Visibility.Collapsed;
                t.Order.Text = (at + 1).ToString();
            }
            _ok.IsEnabled = _picked.Count >= _min;
            string range = _min == _max ? $"{_max}" : _max >= 99 ? (_min == 0 ? "any number" : $"at least {_min}") : $"{_min} to {_max}";
            _count.Text = $"Picked {_picked.Count} (pick {range}).";
        }

        private static async System.Threading.Tasks.Task LoadAsync(Image img, GameCard c)
        {
            try
            {
                var pic = await PlaytestWindow.LanguagePicture(c.Card, false, 300)
                          ?? await ImageCacheService.GetPictureAsync(c.Card.ScryfallId, c.Card.ImageNormalUrl, 300);
                img.Source = (ImageSource?)pic ?? CardPictures.NotFound;
            }
            catch
            {
                img.Source = CardPictures.NotFound;
            }
        }
    }
}
