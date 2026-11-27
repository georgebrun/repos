using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BreakersOfE.Models;
using BreakersOfE.Playtest;
using BreakersOfE.Services;

namespace BreakersOfE.Views.Playtest
{
    /// <summary>
    /// Cards revealed to the table ("Reveal cards from the top of your library until …", Venture Forth's exiled cards):
    /// every card turned over, in the order it came off the library, the one it stopped on marked in gold, and where
    /// each one went. For both players to see; Close (or Esc / Enter) goes back to the game.
    /// </summary>
    internal sealed class RevealedCardsWindow : Window
    {
        private const double CardW = 150;

        internal RevealedCardsWindow(Window owner, string source, string player, string verb, IReadOnlyList<GameCard> cards, int foundId, Func<int, string> whereNow)
        {
            Owner = owner;
            bool until = verb.StartsWith("until:");                  // "reveal cards … until": one card is the one it stopped on
            verb = verb.Replace("until:", "");
            string heading = verb switch { "exiled" => "exiled face up", "milled" => "milled", _ => "revealed" };
            Title = $"{char.ToUpperInvariant(heading[0])}{heading[1..]}: {source}";
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            MaxWidth = Math.Max(700, SystemParameters.WorkArea.Width * 0.9);
            MaxHeight = Math.Max(500, SystemParameters.WorkArea.Height * 0.9);
            ResizeMode = ResizeMode.CanResizeWithGrip;
            SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
            SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

            var root = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };
            var top = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            top.Children.Add(new TextBlock { Text = $"{(source.Length > 0 ? source + ": " : "")}{heading}, shown to the table", FontSize = 18, FontWeight = FontWeights.SemiBold });
            var found = cards.FirstOrDefault(o => o.Id == foundId);
            string line = $"{(player.Length > 0 ? player + " " : "")}{verb} {cards.Count} card{(cards.Count == 1 ? "" : "s")} from the top of the library, in this order" +
                          (!until ? "." : found != null ? $", stopping on {found.ShownName} (gold)." : ", and none of them was the one it was looking for.");
            var sub = new TextBlock { Text = line, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            top.Children.Add(sub);
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);

            var close = new Button { Content = "Close", Padding = new Thickness(18, 5, 18, 5), IsCancel = true, IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            close.Click += (_, _) => Close();
            DockPanel.SetDock(close, Dock.Bottom);
            root.Children.Add(close);

            var row = new WrapPanel { MaxWidth = Math.Max(4, Math.Min(cards.Count, 6)) * (CardW + 12) };
            for (int i = 0; i < cards.Count; i++)
            {
                var c = cards[i];
                bool hit = c.Id == foundId;
                var img = new Image { Width = CardW, Height = CardW * 680.0 / 488.0, Stretch = Stretch.Fill, Source = CardPictures.CardBack };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                var box = new StackPanel { Margin = new Thickness(6) };
                box.Children.Add(new TextBlock { Text = $"{i + 1}", FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 2), Opacity = 0.7 });
                box.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = img, ToolTip = c.ShownName,
                    BorderThickness = new Thickness(hit ? 4 : 0), BorderBrush = Brushes.Gold,
                });
                box.Children.Add(new TextBlock
                {
                    Text = c.ShownName, FontSize = 12, Width = CardW, FontWeight = hit ? FontWeights.SemiBold : FontWeights.Normal,
                    TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 4, 0, 0),
                });
                var went = new TextBlock
                {
                    Text = whereNow(c.Id), FontSize = 11, Width = CardW, TextAlignment = TextAlignment.Center,
                    Foreground = hit ? Brushes.Gold : null,
                };
                if (!hit) went.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
                box.Children.Add(went);
                row.Children.Add(box);
                _ = LoadAsync(img, c);
            }
            root.Children.Add(new ScrollViewer { Content = row, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            Content = root;
            PreviewKeyDown += (_, e) => { if (e.Key is Key.Escape or Key.Enter or Key.Space) { Close(); e.Handled = true; } };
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
