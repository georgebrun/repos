using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using BreakersOfE.Filtering;
using BreakersOfE.ViewModels;
using Microsoft.EntityFrameworkCore;


namespace BreakersOfE.Views.Pages
{
    // Set checklist and the set browser.
    // Part of PoolPage (split from Poolpage.xaml.cs; same class, no behavior change).
    public partial class PoolPage
    {
        // ══════════════════════════════════════════════════════════════════
        // SET CHECKLIST — while viewing cards from the set browser: printings
        // you own are bright, the rest dimmed (gallery); "Missing Only" hides
        // the ones you own; the status line shows Owned X of Y. By printing,
        // like Set Completion. Read-only.
        // ══════════════════════════════════════════════════════════════════
        private bool _missingOnly;

        private static bool IsMissingPrinting(object card) =>
            card is Models.IOwnedCard c && c.OwnedNonFoil + c.OwnedFoil + c.OwnedEtched == 0;

        private static string ChecklistNote(IReadOnlyList<object> rows)
        {
            int total = rows.Count;
            if (total == 0) return "";
            int owned = rows.Count(r => !IsMissingPrinting(r));
            double pct = owned * 100.0 / total;
            return $"   ·   Owned {owned:N0} of {total:N0} ({pct:0.#}%)   ·   Missing {total - owned:N0}";
        }

        /// <summary>
        /// Turn the checklist on or off for the current view. Re-applies the
        /// filters when the Missing Only filter actually changed.
        /// </summary>
        private void UpdateChecklist(bool reapply = true)
        {
            bool checklist = _inSetsContext && !IsBrowser(_viewMode);

            BtnMissingOnly.Visibility = checklist ? Visibility.Visible : Visibility.Collapsed;
            BtnMissingOnly.IsChecked = _missingOnly;
            Gallery.DimWhen = checklist ? IsMissingPrinting : null;

            Func<object, bool>? extra = checklist && _missingOnly ? IsMissingPrinting : null;
            Func<IReadOnlyList<object>, string>? note = checklist ? ChecklistNote : null;
            bool changed = (_vm.ExtraFilter != null) != (extra != null) ||
                           (_vm.StatusNote != null) != (note != null);
            _vm.ExtraFilter = extra;
            _vm.StatusNote = note;

            if (changed && reapply && _vm.AllRows.Count > 0 && !IsBrowser(_viewMode))
                _vm.ApplyFilters();
        }

        private void BtnMissingOnly_Click(object sender, RoutedEventArgs e)
        {
            _missingOnly = BtnMissingOnly.IsChecked == true;
            UpdateChecklist();
        }

        // ══════════════════════════════════════════════════════════════════
        // SET BROWSER — tiles built from the in-memory pool, grouped by set
        // type, newest first. Click a tile → Edition filter + gallery.
        // ══════════════════════════════════════════════════════════════════
        private List<SetTile>? _setTiles;                            // per pool load (the Cards pool's sets)
        /// <summary>What the Sets page shows: releases (a set with its Commander decks, promos, tokens …) or single sets.</summary>
        private List<SetTile> _releaseTiles = new();
        /// <summary>The release whose page is open (its parts), or null for all releases.</summary>
        private string? _openRelease;
        /// <summary>A part's cards are open, opened from this release's page ("◀ release" goes back to it).</summary>
        private string? _partOfRelease;
        private List<(string section, List<SetTile> tiles)> _setGroups = new();
        private List<SetBrowserRow> _setRows = new();
        private int _setsPerRow = 1;
        private SetTile? _setHighlighted;

        private const double SetTileWidth = 300;   // matches XAML
        private const double SetTileMargin = 8;

        private bool _setTilesBuilding;

        /// <summary>
        /// Show the set tiles. The first time (per pool load) they're built off
        /// the UI thread — it takes a while on a slower computer — with a
        /// "Building the set list…" note, so BoE doesn't look frozen.
        /// </summary>
        private async void ShowSetTiles(bool scrollToTop)
        {
            if (_setTiles == null)
            {
                if (_setTilesBuilding || _currentTag != "Cards") return;   // tiles come from the Cards pool
                _setTilesBuilding = true;
                ShowBusy("Building the set list…");
                var cards = _vm.AllRows.OfType<Models.PoolCard>().ToList();
                try
                {
                    var (sets, releases, groups) = await System.Threading.Tasks.Task.Run(() => BuildSetData(cards));
                    _setTiles = sets;
                    _releaseTiles = releases;
                    _setGroups = groups;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Set tiles: {ex.Message}");
                }
                finally
                {
                    _setTilesBuilding = false;
                    HideBusy();
                }
                if (_setTiles == null || _viewMode != PoolViewMode.Sets) return;
            }
            RebuildSetRows();
            _vm.Title = SetsTitle();
            _vm.StatusText = SetsStatus();
            UpdateBackButton();
            if (scrollToTop && SetList.Items.Count > 0) SetList.ScrollIntoView(SetList.Items[0]);
        }

        /// <summary>The tiles from the Cards pool's rows (and the other tables' sets): runs off the UI thread.</summary>
        private static (List<SetTile> sets, List<SetTile> releases, List<(string section, List<SetTile> tiles)> groups)
            BuildSetData(List<Models.PoolCard> cards)
        {
            var bySet = new Dictionary<string, SetTile>(StringComparer.OrdinalIgnoreCase);

            // The set browser always sits on the Cards pool, whose rows already
            // carry their owned counts (OwnedCountService, filled on load) — no
            // second collection read, and no reflection over 100K rows.
            foreach (var card in cards)
            {
                string code = card.SetCode ?? "";
                if (string.IsNullOrWhiteSpace(code)) continue;
                string date = card.ReleasedAt ?? "";

                if (!bySet.TryGetValue(code, out var tile))
                {
                    tile = new SetTile
                    {
                        Code = code,
                        Name = string.IsNullOrEmpty(card.SetName) ? code : card.SetName,
                        SetType = card.SetType ?? "",
                        SymbolPath = Services.AppFolderService.SetSymbolPath(code),
                        ReleasedAt = date,
                    };
                    bySet[code] = tile;
                }

                tile.CardCount++;
                decimal? usd = card.PriceUsd;
                if (usd is decimal u) tile.TotalValue += u;

                // Completion: one pool row = one printing of this set.
                if (card.OwnedTotal > 0)
                    tile.OwnedCount++;
                else
                    tile.MissingValue += usd ?? card.PriceUsdFoil ?? card.PriceUsdEtched ?? 0m;
                // A set's date = its earliest card (ISO dates compare as text).
                if (!string.IsNullOrEmpty(date) &&
                    (string.IsNullOrEmpty(tile.ReleasedAt) ||
                     string.CompareOrdinal(date, tile.ReleasedAt) < 0))
                    tile.ReleasedAt = date;
            }

            var setTiles = bySet.Values.ToList();
            List<SetTile> releaseTiles;

            // Releases, from Scryfall's set families (saved by Update Database).
            // Without that list every set is its own tile, as before.
            if (Services.SetFamilies.Available)
            {
                var all = new List<SetTile>(setTiles);
                all.AddRange(OtherTableTiles());
                releaseTiles = all
                    .GroupBy(t => Services.SetFamilies.ReleaseOf(t.Code), StringComparer.OrdinalIgnoreCase)
                    .Select(g => MakeRelease(g.Key, g.ToList()))
                    .ToList();
            }
            else releaseTiles = setTiles.ToList();

            var groups = releaseTiles
                .GroupBy(t => SetGrouping.SectionFor(t.SetType))
                .OrderBy(g => SetGrouping.OrderOf(g.Key))
                .Select(g => (section: g.Key, tiles: g.OrderByDescending(t => t.ReleasedAt, StringComparer.Ordinal)
                                      .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                                      .ToList()))
                .ToList();
            return (setTiles, releaseTiles, groups);
        }

        /// <summary>
        /// One release from its sets: the face is the release's own set (else the
        /// likeliest main set); its tile adds up every part. A release of one set
        /// is just that set's tile.
        /// </summary>
        internal static SetTile MakeRelease(string root, List<SetTile> parts)
        {
            var main = parts.FirstOrDefault(p => p.Table == "Cards" && string.Equals(p.Code, root, StringComparison.OrdinalIgnoreCase))
                       ?? parts.OrderBy(SetGrouping.MainRank)
                               .ThenBy(p => p.ReleasedAt, StringComparer.Ordinal)
                               .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                               .First();
            foreach (var p in parts)
            {
                p.Label = SetGrouping.LabelFor(p.Table, p.SetType, ReferenceEquals(p, main));
                p.PartsText = "";
            }
            if (parts.Count == 1) return main;

            var ordered = parts
                .OrderBy(p => ReferenceEquals(p, main) ? 0 : 1)
                .ThenBy(p => SetGrouping.LabelOrder(p.Label))
                .ThenBy(p => p.ReleasedAt, StringComparer.Ordinal)
                .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (var p in ordered) p.PartsText = p.Label;     // shown on the release page

            return new SetTile
            {
                Code = main.Code,
                Name = main.Name,
                SetType = main.SetType,
                SymbolPath = main.SymbolPath,
                ReleasedAt = main.ReleasedAt,
                Table = "Release",
                CardCount = ordered.Sum(p => p.CardCount),
                TotalValue = ordered.Sum(p => p.TotalValue),
                OwnedCount = ordered.Sum(p => p.OwnedCount),
                MissingValue = ordered.Sum(p => p.MissingValue),
                Parts = ordered,
                PartsText = string.Join(" · ", ordered.Select(p => p.Label).Distinct()),
            };
        }

        /// <summary>
        /// Set tiles from the other pool tables a release can have parts in:
        /// tokens, art series, oversized and front cards (each with your
        /// owned counts from its own collection table).
        /// </summary>
        private static List<SetTile> OtherTableTiles()
        {
            var list = new List<SetTile>();
            try
            {
                using var db = new Data.AppDbContext();
                void Add(string table, List<object> rows, Func<object, (string Code, string Name, string Type, string Date, decimal? Price)> get)
                {
                    Services.OwnedCountService.Fill(table, rows);
                    var by = new Dictionary<string, SetTile>(StringComparer.OrdinalIgnoreCase);
                    foreach (var r in rows)
                    {
                        var (code, name, type, date, price) = get(r);
                        if (string.IsNullOrWhiteSpace(code)) continue;
                        if (!by.TryGetValue(code, out var tile))
                            by[code] = tile = new SetTile
                            {
                                Code = code,
                                Name = string.IsNullOrEmpty(name) ? code : name,
                                SetType = type ?? "",
                                SymbolPath = Services.AppFolderService.SetSymbolPath(code),
                                ReleasedAt = date ?? "",
                                Table = table,
                            };
                        tile.CardCount++;
                        if (price is decimal v) tile.TotalValue += v;
                        bool owned = r is Models.IOwnedCard oc && oc.OwnedNonFoil + oc.OwnedFoil + oc.OwnedEtched > 0;
                        if (owned) tile.OwnedCount++;
                        else tile.MissingValue += price ?? 0m;
                        if (!string.IsNullOrEmpty(date) &&
                            (string.IsNullOrEmpty(tile.ReleasedAt) || string.CompareOrdinal(date, tile.ReleasedAt) < 0))
                            tile.ReleasedAt = date;
                    }
                    list.AddRange(by.Values);
                }

                Add("Tokens", db.TokenCards.AsNoTracking().ToList().Cast<object>().ToList(),
                    r => { var c = (Models.TokenCard)r; return (c.SetCode, c.SetName, c.SetType, c.ReleasedAt, null); });
                Add("ArtSeries", db.ArtSeriesCards.AsNoTracking().ToList().Cast<object>().ToList(),
                    r => { var c = (Models.ArtSeriesCard)r; return (c.SetCode, c.SetName, c.SetType, c.ReleasedAt, null); });
                Add("Oversized", db.OversizedCards.AsNoTracking().ToList().Cast<object>().ToList(),
                    r => { var c = (Models.OversizedCard)r; return (c.SetCode, c.SetName, c.SetType, c.ReleasedAt, c.PriceUsd ?? c.PriceUsdFoil ?? c.PriceUsdEtched); });
                Add("FrontCards", db.FrontCards.AsNoTracking().ToList().Cast<object>().ToList(),
                    r => { var c = (Models.FrontCard)r; return (c.SetCode, c.SetName, c.SetType, c.ReleasedAt, null); });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Release parts: {ex.Message}");
            }
            return list;
        }

        /// <summary>The release with this code (a release of several parts), or null.</summary>
        private SetTile? FindRelease(string? code) =>
            code == null ? null : _releaseTiles.FirstOrDefault(t => t.IsRelease && string.Equals(t.Code, code, StringComparison.OrdinalIgnoreCase));

        /// <summary>"Sets", or "Sets — Adventures in the Forgotten Realms" on a release page.</summary>
        private string SetsTitle() => FindRelease(_openRelease) is { } r ? $"Sets — {r.Name}" : "Sets";

        /// <summary>"53 parts" on a release page; "812 releases" (or "… sets" without the families) on the Sets page.</summary>
        private string SetsStatus()
        {
            if (FindRelease(_openRelease) is { } r) return r.Parts.Count == 1 ? "1 part" : $"{r.Parts.Count:N0} parts";
            bool releases = _releaseTiles.Any(t => t.IsRelease);
            string what = releases ? "releases" : "sets";
            int hidden = _releaseTiles.Count(t => t.IsHidden);
            if (hidden == 0 || _setsShown < 0) return $"{_releaseTiles.Count:N0} {what}";
            return $"{_releaseTiles.Count - hidden:N0} {what}   ·   {hidden:N0} hidden" +
                   (_setsHiddenShown > 0 ? " (at the end)" : " (Hidden: Left Out)");
        }

        /// <summary>
        /// Edit → Sets: the same set and release tiles, opening each part as
        /// card pictures only (with − / + under each); no Grid / Gallery switch.
        /// </summary>
        public void ShowSetsForEdit()
        {
            _fixedGallery = true;
            _embeddedGallery = true;
            ShowSets();
        }

        /// <summary>Edit → Sets: copies were added or removed, so the tiles' owned counts are rebuilt next time they show.</summary>
        public void SetCountsChanged() => _setTiles = null;

        /// <summary>A release's page: its parts as tiles (set, Commander, promos, tokens …).</summary>
        private void ShowRelease(string code)
        {
            _openRelease = code;
            _partOfRelease = null;
            ResetSearch();
            SetViewMode(PoolViewMode.Sets);
        }

        /// <summary>
        /// Open one set's cards. Cards-pool sets open here (the Cards pool is
        /// loaded); a part in another table (tokens, oversized …) loads that
        /// table, filtered to the set.
        /// </summary>
        private void OpenPart(SetTile tile)
        {
            _partOfRelease = _openRelease;          // from a release page: "◀ release" goes back to it
            _openRelease = null;
            if (tile.Table == "Cards" || tile.Table == "Release")
            {
                OpenSet(tile);
                return;
            }

            _vm.UseFilters(SetsFilterKey);
            _vm.Filters.ClearAll();
            var f = _vm.Filters.GetOrCreate("Edition", ColumnToProperty["Edition"]);
            f.SelectedValues.Clear();
            f.SelectedValues.Add(tile.Code);
            f.AllSelected = false;

            PoolGrid.SelectedItem = null;
            ResetSearch();
            LoadPoolCore(tile.Table);               // the table's rows arrive with the set's filter on
            RefreshFunnelIcons();
            SetViewMode(SwitchMode);
            _vm.Title = $"Sets — {tile.Name}";
        }

        /// <summary>Set Completion button (set browser): the sortable completion table.</summary>
        private void BtnSetCompletion_Click(object sender, RoutedEventArgs e)
        {
            if (_setTiles == null) return;
            var tiles = _setTiles.Where(t => !t.IsHidden).ToList();      // Settings → Hidden sets: not counted
            var win = new SetCompletionWindow(tiles, Window.GetWindow(this));
            win.SetOpened += tile =>
            {
                win.Close();
                // Left the set browser meanwhile? Go back to it (Cards pool) first.
                if (!_inSetsContext || _currentTag != "Cards") ShowSets();
                OpenSet(tile);
            };
            win.Show();
        }

        /// <summary>Flatten sections into header rows + rows of N tiles.</summary>
        private void RebuildSetRows()
        {
            if (SetList == null) return;

            double avail = SetList.ActualWidth - SystemParameters.VerticalScrollBarWidth - 4;
            int perRow = Math.Max(1, (int)(avail / (SetTileWidth + SetTileMargin)));
            _setsPerRow = perRow;

            var rows = new List<SetBrowserRow>();
            // A release page: its parts under the release's name; else every section.
            var groups = FindRelease(_openRelease) is { } release
                ? new List<(string section, List<SetTile> tiles)> { (release.Name, release.Parts) }
                : _setGroups;
            bool showHidden = Services.AppSettingsService.Current.SetsShowHidden;
            bool allReleases = FindRelease(_openRelease) == null;
            // All releases: hidden ones leave their sections for a "Hidden" section at
            // the end (Hidden: Shown), or the page (Hidden: Left Out). A release's
            // page keeps its hidden parts in place, greyed.
            var hiddenTiles = new List<SetTile>();
            if (allReleases && showHidden)
                hiddenTiles = groups.SelectMany(g => g.tiles).Where(t => t.IsHidden)
                                    .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
            if (hiddenTiles.Count > 0)
                groups = groups.Append((HiddenSection, hiddenTiles)).ToList();
            int shown = 0;
            foreach (var (section, all) in groups)
            {
                var tiles = section == HiddenSection ? all
                          : (allReleases || !showHidden) ? all.Where(t => !t.IsHidden).ToList()
                          : all;
                if (tiles.Count == 0) continue;
                if (section != HiddenSection) shown += tiles.Count;
                rows.Add(new SetBrowserRow
                {
                    IsHeader = true,
                    HeaderText = section,
                    HeaderCount = tiles.Count.ToString("N0"),
                });
                for (int i = 0; i < tiles.Count; i += perRow)
                    rows.Add(new SetBrowserRow
                    {
                        Tiles = tiles.GetRange(i, Math.Min(perRow, tiles.Count - i))
                    });
            }
            _setRows = rows;
            _setsShown = shown;
            _setsHiddenShown = hiddenTiles.Count;
            SetList.ItemsSource = rows;
            if (_viewMode == PoolViewMode.Sets && _setTiles != null) _vm.StatusText = SetsStatus();
        }

        /// <summary>The section hidden releases go to (Settings → Hidden sets), last.</summary>
        private const string HiddenSection = "Hidden";
        private int _setsShown = -1, _setsHiddenShown;

        private void SetList_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (_viewMode != PoolViewMode.Sets || !e.WidthChanged || _setGroups.Count == 0) return;
            double avail = SetList.ActualWidth - SystemParameters.VerticalScrollBarWidth - 4;
            int perRow = Math.Max(1, (int)(avail / (SetTileWidth + SetTileMargin)));
            if (perRow != _setsPerRow) RebuildSetRows();
        }

        private void SetTile_MouseLeftButtonDown(object sender,
            System.Windows.Input.MouseButtonEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not SetTile tile) return;
            if (tile.IsRelease) ShowRelease(tile.Code);   // a release of several parts: its page
            else OpenPart(tile);                          // one set: its cards
        }

        // ══════════════════════════════════════════════════════════════════
        // HIDDEN SETS (Settings → Hidden sets): greyed tiles, right-click
        // Hide / Show, a Hidden section at the end, and "Hidden: Shown / Left Out".
        // ══════════════════════════════════════════════════════════════════
        private int _hiddenVersionSeen = -1;

        /// <summary>Right-click a tile: Hide or Show it (a release: all its parts).</summary>
        private void SetTile_MouseRightButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not SetTile tile) return;
            e.Handled = true;
            var codes = tile.AllCodes.ToList();
            string what = tile.IsRelease ? $"{tile.Name} (all {codes.Count} parts)" : tile.Name;
            var menu = new ContextMenu();
            var hide = new MenuItem { Header = $"Hide {what}", IsEnabled = !tile.IsHidden,
                                      ToolTip = "Leave it out of the Card Pool's lists and searches and the Edit pages' card lists (Settings → Hidden sets)" };
            hide.Click += (_, _) => Services.HiddenSets.Set(codes, true);
            var show = new MenuItem { Header = $"Show {what}", IsEnabled = tile.IsHidden || tile.IsPartlyHidden };
            show.Click += (_, _) => Services.HiddenSets.Set(codes, false);
            menu.Items.Add(hide);
            menu.Items.Add(show);
            menu.Items.Add(new Separator());
            var choose = new MenuItem { Header = "Hidden Sets…", ToolTip = "Choose every set to hide (as in Settings)" };
            choose.Click += (_, _) => Dialogs.HiddenSetsWindow.Open(Window.GetWindow(this));
            menu.Items.Add(choose);
            menu.PlacementTarget = (UIElement)sender;
            menu.IsOpen = true;
        }

        /// <summary>"Hidden: Shown" (greyed, in a Hidden section at the end) ↔ "Hidden: Left Out" (remembered).</summary>
        private void BtnHiddenSets_Click(object sender, RoutedEventArgs e)
        {
            var s = Services.AppSettingsService.Current;
            s.SetsShowHidden = !s.SetsShowHidden;
            Services.AppSettingsService.Save(s);
            UpdateHiddenButton();
            if (_viewMode == PoolViewMode.Sets) RebuildSetRows();
        }

        private void UpdateHiddenButton()
        {
            bool show = Services.AppSettingsService.Current.SetsShowHidden;
            BtnHiddenSets.Content = show ? "Hidden: Shown" : "Hidden: Left Out";
        }

        /// <summary>Sets were hidden or shown (here, in Settings or another page): tiles, rows and lists again.</summary>
        private void OnHiddenSetsChanged()
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(OnHiddenSetsChanged)); return; }
            _hiddenVersionSeen = Services.HiddenSets.Version;
            foreach (var t in _releaseTiles) t.RefreshHidden();
            if (_setTiles != null) foreach (var t in _setTiles) t.RefreshHidden();
            if (_viewMode == PoolViewMode.Sets) RebuildSetRows();
            else if (_vm.AllRows.Count > 0 && !_vm.IsLoading)
            {
                _vm.ApplyFilters();
                SyncFilterPanel();
            }
        }

        /// <summary>The page shows again: catch up on changes made while it was away.</summary>
        private void HiddenSetsOnLoaded()
        {
            Services.HiddenSets.Changed -= OnHiddenSetsChanged;   // Loaded can come twice
            Services.HiddenSets.Changed += OnHiddenSetsChanged;
            UpdateHiddenButton();
            if (_hiddenVersionSeen == -1) _hiddenVersionSeen = Services.HiddenSets.Version;
            else if (_hiddenVersionSeen != Services.HiddenSets.Version) OnHiddenSetsChanged();
        }

        /// <summary>
        /// Show one whole set: clear other filters, filter Edition to this set
        /// (a normal filter — Clear All Filters removes it), open the gallery.
        /// </summary>
        private void OpenSet(SetTile tile)
        {
            _vm.Filters.ClearAll();
            var f = _vm.Filters.GetOrCreate("Edition", ColumnToProperty["Edition"]);
            f.SelectedValues.Clear();
            f.SelectedValues.Add(tile.Code);
            f.AllSelected = false;

            PoolGrid.SelectedItem = null;
            ResetSearch();
            _vm.ApplyFilters();
            RefreshFunnelIcons();
            SetViewMode(SwitchMode);          // grid or gallery, per the switch
            _vm.Title = $"Sets — {tile.Name}";
        }
    }
}
