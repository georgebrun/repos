using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BreakersOfE.Playtest;

namespace BreakersOfE.Views.Playtest
{
    // Keyword badges down the left of a creature (its own, from its Auras and
    // Equipment, and from the battlefield), and "Zz" when it's summoning sick.
    // Reminders only: nothing is stopped. Part of PlaytestWindow (same class).
    public partial class PlaytestWindow
    {
        private static string Short(string keyword) => keyword switch
        {
            "First strike" => "1st strike",
            "Double strike" => "2× strike",
            "Indestructible" => "Indestruct.",
            "Protection" => "Protection",
            _ => keyword,
        };

        private void AddKeywordBadges(Grid grid, GameCard c, double w, double h)
        {
            // Any permanent (a land given hexproof and indestructible, an artifact …), not just creatures; and what changed this
            // turn that isn't a keyword: a new color (Cerulean Wisps), a copy that isn't legendary (Quantum Misalignment).
            var keywords = c.FaceDown ? c.TempKeywords.ToList() : Keywords.For(c, _game.Seats[c.Seat], _game.Seats, _game.ActiveSeat);
            if (c.ColorNow.Length > 0) keywords.Insert(0, char.ToUpperInvariant(c.ColorNow[0]) + c.ColorNow[1..] + " (this turn)");
            if (c.NotLegendary) keywords.Add("Not legendary");
            double size = Math.Clamp(w * 0.075, 8.5, 14);
            if (keywords.Count > 0)
            {
                var list = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(w * 0.03, h * 0.13, 0, 0),
                    ToolTip = string.Join(", ", keywords),
                };
                const int most = 5;
                foreach (var k in keywords.Take(keywords.Count > most ? most - 1 : most))
                    list.Children.Add(KeywordPill(Short(k), size, PillColor(k)));
                if (keywords.Count > most)
                    list.Children.Add(KeywordPill($"+{keywords.Count - (most - 1)} more", size, Color.FromArgb(225, 25, 25, 25)));
                grid.Children.Add(list);
            }
            if (Keywords.IsSick(c, _game.Turn, keywords))
            {
                var zz = KeywordPill("Zz", size * 1.1, Color.FromArgb(230, 40, 70, 130));
                zz.HorizontalAlignment = HorizontalAlignment.Right;
                zz.VerticalAlignment = VerticalAlignment.Top;
                zz.Margin = new Thickness(0, h * 0.13, w * 0.03, 0);
                zz.ToolTip = "Summoning sick: it came in this turn, so it can't attack or use {T} abilities until your next turn (no haste).";
                grid.Children.Add(zz);
            }
        }

        /// <summary>Most pills are dark; a color change is tinted that color, and losing abilities stands out.</summary>
        private static Color PillColor(string k) => k.Split(' ')[0].ToLowerInvariant() switch
        {
            "white" => Color.FromArgb(235, 150, 140, 100),
            "blue" => Color.FromArgb(235, 30, 90, 170),
            "black" => Color.FromArgb(235, 70, 50, 80),
            "red" => Color.FromArgb(235, 170, 40, 30),
            "green" => Color.FromArgb(235, 30, 120, 50),
            "colorless" => Color.FromArgb(235, 110, 110, 110),
            "lost" or "not" => Color.FromArgb(235, 120, 60, 20),
            _ => Color.FromArgb(225, 25, 25, 25),
        };

        private static Border KeywordPill(string text, double size, Color back) => new()
        {
            Background = new SolidColorBrush(back), CornerRadius = new CornerRadius(4),
            Padding = new Thickness(4, 0, 4, 1), Margin = new Thickness(0, 0, 0, 2), HorizontalAlignment = HorizontalAlignment.Left,
            BorderBrush = new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)), BorderThickness = new Thickness(1),
            Child = new TextBlock { Text = text, Foreground = Brushes.White, FontSize = size, FontWeight = FontWeights.SemiBold },
        };
    }
}
