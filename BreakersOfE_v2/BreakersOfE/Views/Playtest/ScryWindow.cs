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
    /// Scry N (or surveil N): the top N cards, each on top or on the bottom (surveil: into the graveyard). All start on top in
    /// the library's order; a click on a card sends it to the bottom, another click brings it back on top (after the others).
    /// The numbers show the order on top (1 ends up on top). Only the player looking sees them (a scry isn't a reveal).
    /// </summary>
    internal sealed class ScryWindow : Window
    {
        private const double CardW = 150;
        private readonly List<int> _top = new();
        private readonly List<int> _rest = new();
        private readonly Dictionary<int, (Border Frame, TextBlock Tag)> _tiles = new();
        private readonly TextBlock _count = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        private readonly string _restWord;

        /// <summary>Kept on top, the first one on top.</summary>
        internal IReadOnlyList<int> TopCards => _top;                 // (not "Top": that's the window's own position)

        /// <summary>To the bottom (scry, in the order sent) or the graveyard (surveil).</summary>
        internal IReadOnlyList<int> Rest => _rest;

        internal ScryWindow(Window owner, string source, IReadOnlyList<GameCard> cards, bool surveil)
        {
            _restWord = surveil ? "GRAVEYARD" : "BOTTOM";
            _top.AddRange(cards.Select(c => c.Id));
            Owner = owner;
            Title = $"{source}: {(surveil ? "surveil" : "scry")} {cards.Count}";
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            MaxWidth = Math.Max(700, SystemParameters.WorkArea.Width * 0.9);
            MaxHeight = Math.Max(500, SystemParameters.WorkArea.Height * 0.9);
            SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
            SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

            var root = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };
            var head = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            head.Children.Add(new TextBlock { Text = Title, FontSize = 18, FontWeight = FontWeights.SemiBold });
            var sub = new TextBlock
            {
                Text = surveil
                    ? "Click a card to put it into your graveyard; click again to keep it. The numbers are the order on top (1 ends up on top)."
                    : "Click a card to put it on the bottom; click again to keep it on top. The numbers are the order on top (1 ends up on top). Only you see these cards.",
                FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Left,
            };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            head.Children.Add(sub);
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);

            var buttons = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            var ok = new Button { Content = "Done", Padding = new Thickness(18, 5, 18, 5), IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right };
            ok.Click += (_, _) => DialogResult = true;
            DockPanel.SetDock(ok, Dock.Right);
            buttons.Children.Add(ok);
            buttons.Children.Add(_count);
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);

            var row = new WrapPanel { MaxWidth = Math.Max(4, Math.Min(cards.Count, 6)) * (CardW + 12) };
            foreach (var c in cards)
            {
                var img = new Image { Width = CardW, Height = CardW * 680.0 / 488.0, Stretch = Stretch.Fill, Source = CardPictures.CardBack };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                var grid = new Grid();
                grid.Children.Add(img);
                var tag = new TextBlock
                {
                    FontSize = 15, FontWeight = FontWeights.Bold, Padding = new Thickness(8, 1, 8, 2),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 8),
                };
                grid.Children.Add(tag);
                var frame = new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = grid, BorderThickness = new Thickness(3), Cursor = Cursors.Hand, ToolTip = c.ShownName };
                var box = new StackPanel { Margin = new Thickness(6) };
                box.Children.Add(frame);
                box.Children.Add(new TextBlock { Text = c.ShownName, FontSize = 12, Width = CardW, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });
                int id = c.Id;
                frame.MouseLeftButtonUp += (_, _) => Toggle(id);
                _tiles[id] = (frame, tag);
                row.Children.Add(box);
                _ = LoadAsync(img, c);
            }
            root.Children.Add(new ScrollViewer { Content = row, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            Content = root;
            Refresh();
        }

        private void Toggle(int id)
        {
            if (_top.Remove(id)) _rest.Add(id);
            else if (_rest.Remove(id)) _top.Add(id);
            Refresh();
        }

        private void Refresh()
        {
            foreach (var (id, t) in _tiles)
            {
                int at = _top.IndexOf(id);
                bool top = at >= 0;
                t.Tag.Text = top ? $"TOP {at + 1}" : _restWord;
                t.Tag.Background = top ? Brushes.Gold : new SolidColorBrush(Color.FromRgb(0x55, 0x5B, 0x66));
                t.Tag.Foreground = top ? Brushes.Black : Brushes.White;
                t.Frame.BorderBrush = top ? Brushes.Gold : Brushes.Transparent;
                t.Frame.Opacity = top ? 1 : 0.7;
            }
            _count.Text = $"{_top.Count} on top · {_rest.Count} {(_restWord == "BOTTOM" ? "on the bottom" : "into the graveyard")}.";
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
