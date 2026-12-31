using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using BreakersOfE.Services;
using BreakersOfE.ViewModels;
using Microsoft.EntityFrameworkCore;
using Wpf.Ui.Controls;

namespace BreakersOfE.Views.Dialogs
{
    /// <summary>
    /// Settings → Hidden sets → Choose Hidden Sets… (and Hidden Sets… on a
    /// Sets page tile's right-click): every release, grouped like the Sets
    /// page, with a tick for hidden. A release is its set with its Commander
    /// decks, promos, tokens …; ticking it hides all of them. Done saves
    /// (<see cref="HiddenSets.Replace"/>); Cancel changes nothing.
    /// </summary>
    public partial class HiddenSetsWindow : FluentWindow
    {
        /// <summary>One line: a section header or a release.</summary>
        public sealed class Row : INotifyPropertyChanged
        {
            private readonly HiddenSetsWindow? _owner;
            public bool IsHeader { get; init; }
            public bool IsRelease => !IsHeader;
            public string Text { get; init; } = "";
            public string Count { get; set; } = "";
            public string Section { get; init; } = "";
            public SetTile Tile { get; init; } = new();
            public List<string> Codes { get; init; } = new();
            public int Printings { get; init; }
            public string Sub { get; init; } = "";
            public string ToolTip { get; init; } = "";

            public Row(HiddenSetsWindow? owner = null) { _owner = owner; }

            // ── A release's sets, one by one (▸) ──────────────────────────
            /// <summary>One set of a release (a part row under it).</summary>
            public bool IsPart { get; init; }
            /// <summary>The release a part row belongs to.</summary>
            public Row? Parent { get; init; }
            /// <summary>A release's part rows (its sets), when it has more than one.</summary>
            public List<Row> Parts { get; } = new();
            public bool HasParts => Parts.Count > 0;
            /// <summary>Its parts are listed under it.</summary>
            public bool Expanded { get; set; }
            public string ExpandText => Expanded ? "▾" : "▸";
            /// <summary>Releases with parts: the ▸ button; others keep the space so the ticks line up.</summary>
            public Visibility ExpandVisibility => HasParts ? Visibility.Visible : IsPart ? Visibility.Collapsed : Visibility.Hidden;
            public Thickness Indent => IsPart ? new Thickness(34, 0, 0, 0) : new Thickness(4, 0, 0, 0);
            public FontWeight NameWeight => IsPart ? FontWeights.Normal : FontWeights.SemiBold;
            public void RefreshExpand() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ExpandText)));

            /// <summary>Ticked: all its sets hidden; null: some of them.</summary>
            public bool? Hidden
            {
                get
                {
                    if (_owner == null || Codes.Count == 0) return false;
                    int n = Codes.Count(c => _owner._hidden.Contains(c));
                    return n == 0 ? false : n == Codes.Count ? true : null;
                }
                set
                {
                    if (_owner == null) return;
                    bool hide = value == true;
                    foreach (var c in Codes)
                        if (hide) _owner._hidden.Add(c); else _owner._hidden.Remove(c);
                    Refresh();
                    Parent?.Refresh();                       // a part: its release may be partly hidden now
                    foreach (var p in Parts) p.Refresh();    // a release: its parts follow
                    _owner.UpdateStatus();
                }
            }

            public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Hidden)));
            public event PropertyChangedEventHandler? PropertyChanged;
        }

        private readonly HashSet<string> _hidden = new(HiddenSets.All, StringComparer.OrdinalIgnoreCase);
        private List<Row> _releases = new();
        private readonly System.Collections.ObjectModel.ObservableCollection<Row> _shown = new();

        private HiddenSetsWindow(Window? owner)
        {
            InitializeComponent();
            if (owner != null) Owner = owner;
            KeyDown += (_, e) => { if (e.Key == Key.F1) HelpWindow.Open("hidden-sets"); };
            Loaded += async (_, _) => await LoadAsync();
            UpdateStatus();
        }

        /// <summary>Open the window; Done saves the hidden sets. True when they changed.</summary>
        public static bool Open(Window? owner)
        {
            int before = HiddenSets.Version;
            new HiddenSetsWindow(owner).ShowDialog();
            return HiddenSets.Version != before;
        }

        private async Task LoadAsync()
        {
            List<SetTile> releases;
            try { releases = await Task.Run(ReadReleases); }
            catch (Exception ex)
            {
                LoadingText.Text = $"Couldn't read the sets: {ex.Message}";
                return;
            }
            if (releases.Count == 0)
            {
                LoadingText.Text = "No sets yet: Update Database (bottom-left) downloads the card data.";
                return;
            }
            LoadingText.Visibility = Visibility.Collapsed;
            _releases = releases
                .OrderBy(t => SetGrouping.OrderOf(SetGrouping.SectionFor(t.SetType)))
                .ThenByDescending(t => t.ReleasedAt, StringComparer.Ordinal)
                .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                .Select(t =>
                {
                    var codes = t.AllCodes.Select(c => c.ToLowerInvariant()).Distinct().ToList();
                    string parts = t.IsRelease ? string.Join(" · ", t.Parts.Select(p => p.Label).Distinct()) : "";
                    string year = t.YearText;
                    var row = new Row(this)
                    {
                        Section = SetGrouping.SectionFor(t.SetType),
                        Tile = t,
                        Codes = codes,
                        Printings = t.CardCount,
                        Sub = string.Join(" · ", new[] { year, parts, $"{t.CardCount:N0} printing{(t.CardCount == 1 ? "" : "s")}" }
                                                .Where(x => x.Length > 0)),
                        ToolTip = $"{t.Name}\nSet codes: {string.Join(", ", codes.Select(c => c.ToUpperInvariant()))}",
                    };
                    if (t.IsRelease)
                        foreach (var p in t.Parts)
                            row.Parts.Add(new Row(this)
                            {
                                IsPart = true,
                                Parent = row,
                                Section = row.Section,
                                Tile = p,
                                Codes = new List<string> { p.Code.ToLowerInvariant() },
                                Printings = p.CardCount,
                                Sub = $"{p.Label} · {p.CardCount:N0} printing{(p.CardCount == 1 ? "" : "s")} · {p.Code.ToUpperInvariant()}",
                                ToolTip = $"{p.Name} ({p.Code.ToUpperInvariant()}): just this set of {t.Name}",
                            });
                    return row;
                })
                .ToList();
            ApplyFilter();
            UpdateStatus();
            FindBox.Focus();
        }

        /// <summary>
        /// Every set of every pool table, made into releases the way the Sets
        /// page makes them (Scryfall's set families). Runs off the UI thread.
        /// </summary>
        private static List<SetTile> ReadReleases()
        {
            var parts = new List<SetTile>();
            using var db = new Data.AppDbContext();
            void Add(string table, IEnumerable<(string Code, string Name, string Type, string Date)> rows)
            {
                var by = new Dictionary<string, SetTile>(StringComparer.OrdinalIgnoreCase);
                foreach (var (code, name, type, date) in rows)
                {
                    if (string.IsNullOrWhiteSpace(code)) continue;
                    if (!by.TryGetValue(code, out var tile))
                        by[code] = tile = new SetTile
                        {
                            Code = code,
                            Name = string.IsNullOrEmpty(name) ? code : name,
                            SetType = type ?? "",
                            SymbolPath = AppFolderService.SetSymbolPath(code),
                            ReleasedAt = date ?? "",
                            Table = table,
                        };
                    tile.CardCount++;
                    if (!string.IsNullOrEmpty(date) &&
                        (string.IsNullOrEmpty(tile.ReleasedAt) || string.CompareOrdinal(date, tile.ReleasedAt) < 0))
                        tile.ReleasedAt = date;
                }
                parts.AddRange(by.Values);
            }

            Add("Cards", db.PoolCards.AsNoTracking().Select(c => new { c.SetCode, c.SetName, c.SetType, c.ReleasedAt })
                           .AsEnumerable().Select(c => (c.SetCode, c.SetName, c.SetType, c.ReleasedAt)));
            Add("Tokens", db.TokenCards.AsNoTracking().Select(c => new { c.SetCode, c.SetName, c.SetType, c.ReleasedAt })
                           .AsEnumerable().Select(c => (c.SetCode, c.SetName, c.SetType, c.ReleasedAt)));
            Add("ArtSeries", db.ArtSeriesCards.AsNoTracking().Select(c => new { c.SetCode, c.SetName, c.SetType, c.ReleasedAt })
                           .AsEnumerable().Select(c => (c.SetCode, c.SetName, c.SetType, c.ReleasedAt)));
            Add("Oversized", db.OversizedCards.AsNoTracking().Select(c => new { c.SetCode, c.SetName, c.SetType, c.ReleasedAt })
                           .AsEnumerable().Select(c => (c.SetCode, c.SetName, c.SetType, c.ReleasedAt)));
            Add("FrontCards", db.FrontCards.AsNoTracking().Select(c => new { c.SetCode, c.SetName, c.SetType, c.ReleasedAt })
                           .AsEnumerable().Select(c => (c.SetCode, c.SetName, c.SetType, c.ReleasedAt)));
            Add("Planes", db.PlanarCards.AsNoTracking().Select(c => new { c.SetCode, c.SetName, c.SetType, c.ReleasedAt })
                           .AsEnumerable().Select(c => (c.SetCode, c.SetName, c.SetType, c.ReleasedAt)));
            Add("Schemes", db.SchemeCards.AsNoTracking().Select(c => new { c.SetCode, c.SetName, c.SetType, c.ReleasedAt })
                           .AsEnumerable().Select(c => (c.SetCode, c.SetName, c.SetType, c.ReleasedAt)));
            Add("Vanguards", db.VanguardCards.AsNoTracking().Select(c => new { c.SetCode, c.SetName, c.SetType, c.ReleasedAt })
                           .AsEnumerable().Select(c => (c.SetCode, c.SetName, c.SetType, c.ReleasedAt)));
            Add("Conspiracies", db.ConspiracyCards.AsNoTracking().Select(c => new { c.SetCode, c.SetName, c.SetType, c.ReleasedAt })
                           .AsEnumerable().Select(c => (c.SetCode, c.SetName, c.SetType, c.ReleasedAt)));

            // The same set code in two tables (a Planechase set's cards and planes): one part.
            parts = parts.GroupBy(p => p.Code, StringComparer.OrdinalIgnoreCase)
                         .Select(g =>
                         {
                             var first = g.OrderBy(p => p.Table == "Cards" ? 0 : 1).First();
                             first.CardCount = g.Sum(p => p.CardCount);
                             return first;
                         })
                         .ToList();

            if (!SetFamilies.Available) return parts;
            return parts.GroupBy(t => SetFamilies.ReleaseOf(t.Code), StringComparer.OrdinalIgnoreCase)
                        .Select(g => Pages.PoolPage.MakeRelease(g.Key, g.ToList()))
                        .ToList();
        }

        private void ApplyFilter()
        {
            string find = FindBox.Text.Trim();
            bool onlyHidden = OnlyHiddenCheck.IsChecked == true;
            var shown = _releases.Where(r =>
                    (!onlyHidden || r.Hidden != false) &&
                    (find.Length == 0 ||
                     r.Tile.Name.Contains(find, StringComparison.OrdinalIgnoreCase) ||
                     r.Codes.Any(c => c.Equals(find, StringComparison.OrdinalIgnoreCase)) ||
                     (r.Tile.IsRelease && r.Tile.Parts.Any(p => p.Name.Contains(find, StringComparison.OrdinalIgnoreCase)))))
                .ToList();

            _shown.Clear();
            foreach (var g in shown.GroupBy(r => r.Section))
            {
                _shown.Add(new Row { IsHeader = true, Text = g.Key, Section = g.Key, Count = g.Count().ToString("N0") });
                foreach (var r in g)
                {
                    _shown.Add(r);
                    if (r.Expanded) foreach (var p in r.Parts) _shown.Add(p);
                }
            }
            if (!ReferenceEquals(RowList.ItemsSource, _shown)) RowList.ItemsSource = _shown;
            var rows = _shown;
            if (_releases.Count > 0 && rows.Count == 0)
                StatusText.Text = onlyHidden ? "No hidden sets match." : "No sets match.";
            else UpdateStatus();
        }

        private void Filter_Changed(object sender, RoutedEventArgs e) => ApplyFilter();

        /// <summary>The releases a section header stands for (as listed now: Find and Only hidden apply).</summary>
        private IEnumerable<Row> SectionRows(object sender) =>
            (sender as FrameworkElement)?.DataContext is Row h
                ? _shown.Where(r => r.IsRelease && !r.IsPart && r.Section == h.Section).ToList()
                : Enumerable.Empty<Row>();

        /// <summary>▸ / ▾: list a release's sets under it, or fold them away.</summary>
        private void Expand_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not Row r || !r.HasParts) return;
            r.Expanded = !r.Expanded;
            r.RefreshExpand();
            int at = _shown.IndexOf(r);
            if (at < 0) return;
            if (r.Expanded)
                for (int i = 0; i < r.Parts.Count; i++) _shown.Insert(at + 1 + i, r.Parts[i]);
            else
                foreach (var p in r.Parts) _shown.Remove(p);
        }

        private void HideSection_Click(object sender, RoutedEventArgs e)
        {
            foreach (var r in SectionRows(sender)) r.Hidden = true;
        }

        private void ShowSection_Click(object sender, RoutedEventArgs e)
        {
            foreach (var r in SectionRows(sender)) r.Hidden = false;
        }

        private void ShowAll_Click(object sender, RoutedEventArgs e)
        {
            _hidden.Clear();
            foreach (var r in _releases) { r.Refresh(); foreach (var p in r.Parts) p.Refresh(); }
            UpdateStatus();
        }

        /// <summary>"4 releases hidden (12 sets, 3,456 printings)".</summary>
        private void UpdateStatus()
        {
            if (_releases.Count == 0)
            {
                StatusText.Text = _hidden.Count == 0 ? "Nothing hidden." : $"{_hidden.Count:N0} set{(_hidden.Count == 1 ? "" : "s")} hidden.";
                return;
            }
            var full = _releases.Where(r => r.Hidden == true).ToList();
            int partly = _releases.Count(r => r.Hidden == null);
            int printings = _releases.Sum(r => r.Hidden == true ? r.Printings
                                             : r.Hidden == null ? r.Tile.Parts.Where(p => _hidden.Contains(p.Code)).Sum(p => p.CardCount) : 0);
            static string Releases(int n) => $"{n:N0} release{(n == 1 ? "" : "s")}";
            var parts = new List<string>();
            if (full.Count > 0) parts.Add($"{Releases(full.Count)} hidden");
            if (partly > 0) parts.Add(full.Count > 0 ? $"{partly:N0} partly" : $"{Releases(partly)} partly hidden");
            StatusText.Text = parts.Count == 0
                ? "Nothing hidden."
                : string.Join(", ", parts) +
                  $" ({_hidden.Count:N0} set{(_hidden.Count == 1 ? "" : "s")}, {printings:N0} printing{(printings == 1 ? "" : "s")}).";
        }

        private void Done_Click(object sender, RoutedEventArgs e)
        {
            HiddenSets.Replace(_hidden);
            DialogResult = true;
        }
    }
}
