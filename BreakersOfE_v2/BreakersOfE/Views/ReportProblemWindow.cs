using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BreakersOfE.Services;

namespace BreakersOfE.Views
{
    /// <summary>
    /// Report a Problem: the user says what happened; BoE writes it up (with the version, Windows, where they were and, from the
    /// playtest table, the end of the game's log), copies it, and opens a new GitHub issue in the browser. The user signs in, pastes
    /// and submits. Nothing is sent from BoE itself (no key, no server).
    /// </summary>
    internal sealed class ReportProblemWindow : Window
    {
        private const string NewIssueUrl = "https://github.com/georgebrun/repos/issues/new";
        private const int LogLines = 150;

        private readonly RadioButton _boe = new() { Content = "Breakers of E: collection, decks, sets, import/export, phone lists …", Margin = new Thickness(0, 2, 0, 2) };
        private readonly RadioButton _playtest = new() { Content = "Playtest table: a card or ability the table gets wrong or doesn't do", Margin = new Thickness(0, 2, 0, 2) };
        private readonly RadioButton _idea = new() { Content = "An idea or a feature you'd like", Margin = new Thickness(0, 2, 0, 2) };
        private readonly TextBox _title = new() { Margin = new Thickness(0, 2, 0, 0) };
        private readonly TextBox _card = new() { Margin = new Thickness(0, 2, 0, 0) };
        private readonly StackPanel _cardRow = new();
        private readonly TextBox _what = new()
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 140, MaxHeight = 280,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 2, 0, 0),
        };
        private readonly CheckBox _withLog = new() { IsChecked = true, Margin = new Thickness(0, 8, 0, 0) };
        private readonly Button _go = new() { Content = "Copy and Open GitHub", Padding = new Thickness(14, 4, 14, 4), IsDefault = true };

        private readonly string _where;
        private readonly IReadOnlyList<string> _log;

        /// <summary>Open it. <paramref name="where"/>: where the user is ("Playtest table · Edgar Markov"); <paramref name="log"/>: the game's log, if any.</summary>
        public static void Open(Window? owner, string where, IReadOnlyList<string>? log = null, bool playtest = false)
        {
            var w = new ReportProblemWindow(owner, where, log ?? Array.Empty<string>(), playtest);
            w.ShowDialog();
        }

        private ReportProblemWindow(Window? owner, string where, IReadOnlyList<string> log, bool playtest)
        {
            _where = where;
            _log = log;
            Owner = owner;
            Title = "Report a Problem";
            Width = 600;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
            ShowInTaskbar = false;
            SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
            SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

            var root = new StackPanel { Margin = new Thickness(16, 12, 16, 12) };
            root.Children.Add(new TextBlock { Text = "Report a Problem", FontSize = 18, FontWeight = FontWeights.SemiBold });
            root.Children.Add(Hint("Tell us what happened. BoE writes it up, copies it, and opens a new issue on GitHub in your browser: " +
                                   "sign in, click in the description box, paste (Ctrl+V), and click Create. You need a free GitHub account."));

            root.Children.Add(Label("What is it about?"));
            foreach (var r in new[] { _boe, _playtest, _idea }) { r.GroupName = "kind"; r.Checked += (_, _) => Refresh(); root.Children.Add(r); }
            (playtest ? _playtest : _boe).IsChecked = true;

            root.Children.Add(Label("Title (a few words)"));
            root.Children.Add(_title);

            _cardRow.Children.Add(Label("The card"));
            _cardRow.Children.Add(_card);
            root.Children.Add(_cardRow);

            root.Children.Add(Label("What did you do, what did you expect, and what happened instead?"));
            root.Children.Add(_what);

            _withLog.Content = $"Add the end of this game's log (the last {LogLines} lines): it shows how the table read the cards";
            root.Children.Add(_withLog);
            root.Children.Add(Hint("Added for you: BoE's version, your Windows version" + (where.Length > 0 ? $", and where you were ({where})" : "") +
                                   ". Nothing is sent until you submit it on GitHub."));

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var cancel = new Button { Content = "Cancel", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
            _go.Click += (_, _) => Go();
            buttons.Children.Add(_go);
            buttons.Children.Add(cancel);
            root.Children.Add(buttons);
            Content = root;

            _title.TextChanged += (_, _) => Refresh();
            _what.TextChanged += (_, _) => Refresh();
            Loaded += (_, _) => Keyboard.Focus(_title);
            Refresh();
        }

        private static TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0) };

        private static TextBlock Hint(string text)
        {
            var t = new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            return t;
        }

        /// <summary>The card box for the playtest table; the log only when there is one; Copy once there's a title and a description.</summary>
        private void Refresh()
        {
            bool table = _playtest.IsChecked == true;
            _cardRow.Visibility = table ? Visibility.Visible : Visibility.Collapsed;
            _withLog.Visibility = table && _log.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            _go.IsEnabled = _title.Text.Trim().Length > 0 && _what.Text.Trim().Length > 0;
        }

        private string Kind => _playtest.IsChecked == true ? "Playtest" : _idea.IsChecked == true ? "Feature" : "BoE";

        /// <summary>The issue's text, in GitHub's Markdown.</summary>
        private string Body()
        {
            var sb = new StringBuilder();
            sb.AppendLine($"**About:** {(Kind == "Playtest" ? "Playtest table" : Kind == "Feature" ? "Idea / feature request" : "Breakers of E")}");
            if (Kind == "Playtest" && _card.Text.Trim().Length > 0) sb.AppendLine($"**Card:** {_card.Text.Trim()}");
            sb.AppendLine();
            sb.AppendLine(_what.Text.Trim());
            sb.AppendLine();
            sb.AppendLine("---");
            sb.AppendLine($"BoE {AppInfo.Version} · {Environment.OSVersion.VersionString}" + (_where.Length > 0 ? $" · {_where}" : ""));
            if (Kind == "Playtest" && _withLog.IsChecked == true && _log.Count > 0)
            {
                var tail = _log.Skip(Math.Max(0, _log.Count - LogLines)).ToList();
                sb.AppendLine();
                sb.AppendLine($"<details><summary>Playtest log (last {tail.Count} lines)</summary>");
                sb.AppendLine();
                sb.AppendLine("```");
                foreach (var line in tail) sb.AppendLine(line.Replace("```", "'''"));
                sb.AppendLine("```");
                sb.AppendLine("</details>");
            }
            return sb.ToString();
        }

        private void Go()
        {
            string body = Body();
            try { Clipboard.SetText(body); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "The report couldn't be copied (another program may be holding the clipboard). Try again.\n\n" + ex.Message,
                                "Report a Problem", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string title = $"[{Kind}] {_title.Text.Trim()}";
            string url = NewIssueUrl + "?title=" + Uri.EscapeDataString(title);
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"The browser couldn't be opened. The report is copied: go to\n{NewIssueUrl}\nand paste it there.\n\n{ex.Message}",
                                "Report a Problem", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            MessageBox.Show(this, "The report is copied, and GitHub is opening in your browser.\n\nSign in if it asks, click in the description box, " +
                                  "paste (Ctrl+V), and click Create.", "Report a Problem", MessageBoxButton.OK, MessageBoxImage.Information);
            DialogResult = true;
        }
    }
}
