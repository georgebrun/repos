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


namespace BreakersOfE.Views.Pages
{
    // View modes (Grid, Gallery, Sets, Decks), the gallery feed and grid-row focus.
    // Part of PoolPage (split from Poolpage.xaml.cs; same class, no behavior change).
    public partial class PoolPage
    {
        // ══════════════════════════════════════════════════════════════════
        // CARD GALLERY — its own view (Views/Controls/GalleryView). This page
        // feeds it the grid's sorted/filtered cards and shares the selection.
        // ══════════════════════════════════════════════════════════════════
        private bool _galleryMode => _viewMode == PoolViewMode.Gallery;

        // ── View modes: Grid, Gallery, Sets, Decks ──────────────────────
        private enum PoolViewMode { Grid, Gallery, Sets, Decks }

        /// <summary>A browser (set or deck tiles), not a card view.</summary>
        private static bool IsBrowser(PoolViewMode m) => m == PoolViewMode.Sets || m == PoolViewMode.Decks;
        private PoolViewMode _viewMode = PoolViewMode.Grid;

        /// <summary>
        /// Edit pages: this table's own Grid / Gallery choice (remembered per
        /// table). Null = follow the switch above the navigation (View).
        /// </summary>
        private bool? _embeddedGallery;
        /// <summary>Edit pages: what a table starts as before it's ever switched.</summary>
        private bool? _embeddedGalleryDefault;
        /// <summary>Edit → Sets: always card pictures (the Grid / Gallery button is hidden).</summary>
        private bool _fixedGallery;

        /// <summary>The card view: the Edit table's own choice, else the switch above the navigation.</summary>
        private PoolViewMode SwitchMode =>
            _embeddedGallery is bool g
                ? (g ? PoolViewMode.Gallery : PoolViewMode.Grid)
                : Services.CardViewModeService.Mode == Services.CardViewMode.Gallery
                    ? PoolViewMode.Gallery : PoolViewMode.Grid;

        /// <summary>Edit pages: the table's Grid / Gallery button.</summary>
        private void BtnViewMode_Click(object sender, RoutedEventArgs e)
        {
            if (_embeddedGallery == null || _fixedGallery) return;
            _embeddedGallery = !_embeddedGallery.Value;
            Services.GridLayoutService.SetEditGallery(EditGalleryKey(_currentTag), _embeddedGallery.Value);
            SetViewMode(SwitchMode);
        }

        /// <summary>
        /// Switch flipped. In the set browser nothing changes on screen; the
        /// switch just decides what opening a set shows.
        /// </summary>
        private void OnCardViewModeChanged(Services.CardViewMode _)
        {
            if (_embeddedGallery != null) return;      // Edit tables have their own switch
            if (!IsBrowser(_viewMode)) SetViewMode(SwitchMode);
        }

        /// <summary>
        /// "◀ All Decks", "◀ All Sets", or "◀ Adventures in the Forgotten Realms"
        /// (a part's cards, opened from its release page). Shown on a card view
        /// opened from a browser, and on a release page.
        /// </summary>
        private void UpdateBackButton()
        {
            bool cardView = !IsBrowser(_viewMode);
            bool releasePage = _viewMode == PoolViewMode.Sets && _openRelease != null;
            BtnBackToSets.Visibility = (cardView && (_inSetsContext || _inDecksContext)) || releasePage
                ? Visibility.Visible : Visibility.Collapsed;
            if (_inDecksContext)
            {
                BtnBackToSets.Content = "◀  All Decks";
                BtnBackToSets.ToolTip = "Back to the deck browser";
            }
            else if (cardView && _partOfRelease != null)
            {
                string name = FindRelease(_partOfRelease)?.Name ?? "Release";
                BtnBackToSets.Content = $"◀  {name}";
                BtnBackToSets.ToolTip = "Back to this release's sets";
            }
            else
            {
                BtnBackToSets.Content = "◀  All Sets";
                BtnBackToSets.ToolTip = "Back to the set browser";
            }
        }

        private void SetViewMode(PoolViewMode mode)
        {
            var previous = _viewMode;
            var selected = PoolGrid.SelectedItem;

            _viewMode = mode;
            UpdateChecklist();
            if (previous != mode) ViewModeChanged?.Invoke();

            PoolGrid.Visibility = mode == PoolViewMode.Grid ? Visibility.Visible : Visibility.Collapsed;
            Gallery.Visibility = mode == PoolViewMode.Gallery ? Visibility.Visible : Visibility.Collapsed;
            SetList.Visibility = mode == PoolViewMode.Sets ? Visibility.Visible : Visibility.Collapsed;
            DeckList.Visibility = mode == PoolViewMode.Decks ? Visibility.Visible : Visibility.Collapsed;

            // Header buttons: Edition sort only matters in the grid; the
            // browsers use none of the card-view buttons.
            bool cardView = !IsBrowser(mode);
            ShowCardPanel(cardView);
            BtnClearFilters.Visibility = cardView ? Visibility.Visible : Visibility.Collapsed;
            // Edit tables: their own Grid / Gallery button.
            BtnViewMode.Visibility = cardView && _embeddedGallery != null && !_fixedGallery ? Visibility.Visible : Visibility.Collapsed;
            BtnViewMode.Content = mode == PoolViewMode.Gallery ? "Show as Grid" : "Show as Gallery";
            // Filters panel + sort: every card view (grid and gallery), never the browsers.
            var cv = cardView ? Visibility.Visible : Visibility.Collapsed;
            BtnFilters.Visibility = SortLabel.Visibility = SortBox.Visibility = BtnSortDir.Visibility = cv;
            FilterPanelView.Visibility = cardView && BtnFilters.IsChecked == true
                ? Visibility.Visible : Visibility.Collapsed;
            BtnEditionOrder.Visibility = mode == PoolViewMode.Grid ? Visibility.Visible : Visibility.Collapsed;
            BtnColumns.Visibility = mode == PoolViewMode.Grid ? Visibility.Visible : Visibility.Collapsed;
            BtnSetCompletion.Visibility = mode == PoolViewMode.Sets ? Visibility.Visible : Visibility.Collapsed;
            BtnHiddenSets.Visibility = mode == PoolViewMode.Sets ? Visibility.Visible : Visibility.Collapsed;
            BtnStatistics.Visibility = cardView && (_currentTag == Services.CollectionEditService.CardsTable || _currentTag == DeckTableTag)
                ? Visibility.Visible : Visibility.Collapsed;
            BtnPhone.Visibility = cardView && IsPhoneListTable ? Visibility.Visible : Visibility.Collapsed;
            BtnPlaytest.Visibility = global::BreakersOfE.Services.Features.Playtest && cardView && _currentTag == DeckTableTag && _openDeck != null ? Visibility.Visible : Visibility.Collapsed;
            DeckRulesPanel.Visibility = cardView && _currentTag == DeckTableTag && _openDeck != null
                ? Visibility.Visible : Visibility.Collapsed;
            BtnLegality.Visibility = mode == PoolViewMode.Grid &&
                                     (_currentTag == Services.CollectionEditService.CardsTable || _currentTag == PoolCardsTag)
                ? Visibility.Visible : Visibility.Collapsed;
            bool showTotals = mode == PoolViewMode.Grid &&
                              (IsCollectionKind(KindOf(_currentTag)) || _currentTag == DeckTableTag);
            TotalsGrid.Visibility = showTotals ? Visibility.Visible : Visibility.Collapsed;
            if (showTotals)
            {
                HookTotalsScroll();
                QueueTotalsSync();
            }
            UpdateBackButton();

            if (mode == PoolViewMode.Sets)
            {
                _vm.Title = SetsTitle();
                if (_setTiles != null) _vm.StatusText = SetsStatus();
            }
            else if (mode == PoolViewMode.Decks)
            {
                _vm.Title = "Decks";
                _vm.StatusText = _deckTiles.Count == 1 ? "1 deck" : $"{_deckTiles.Count:N0} decks";
            }

            // Wait for layout so the new view has a real width to size rows.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                switch (mode)
                {
                    case PoolViewMode.Gallery:
                        ShowGalleryBusy(() =>
                        {
                            Gallery.Show(GridOrder(), selected);
                            Gallery.SelectCards(PoolGrid.SelectedItems.Cast<object>());   // several on Edit pages
                            if (selected != null) Gallery.ScrollToCard(selected, toTop: true);
                        });
                        break;
                    case PoolViewMode.Grid:
                        // (several selected in the gallery stay selected)
                        if (selected != null && previous != PoolViewMode.Grid && PoolGrid.SelectedItems.Count <= 1)
                            FocusGridRow(selected);
                        break;
                    case PoolViewMode.Sets:
                        // Still loading (the rows on hand may be the table we came from,
                        // e.g. a release's tokens): OnItemsChanged builds the tiles.
                        if (_vm.AllRows.Count == 0 || _vm.IsLoading || _currentTag != "Cards") break;
                        ShowSetTiles(scrollToTop: true);
                        break;
                    case PoolViewMode.Decks:
                        RebuildDeckRows();
                        break;
                }
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        /// <summary>
        /// Select a card in the grid, put its row at the top (same two-step as
        /// search), and give the row keyboard focus. Without focus the DataGrid
        /// draws selection with its faint "inactive" color, which is nearly
        /// invisible on the dark theme, and arrow keys don't start from it.
        /// </summary>
        private void FocusGridRow(object card)
        {
            PoolGrid.SelectedItem = card;

            int idx = PoolGrid.Items.IndexOf(card);
            if (idx < 0) return;

            PoolGrid.UpdateLayout();
            int jump = Math.Min(idx + 50, PoolGrid.Items.Count - 1);
            PoolGrid.ScrollIntoView(PoolGrid.Items[jump]);
            PoolGrid.UpdateLayout();
            PoolGrid.ScrollIntoView(card);
            PoolGrid.UpdateLayout();

            if (PoolGrid.Columns.Count > 0)
                PoolGrid.CurrentCell = new DataGridCellInfo(card, PoolGrid.Columns[0]);

            if (PoolGrid.ItemContainerGenerator.ContainerFromItem(card) is DataGridRow row)
            {
                row.IsSelected = true;
                row.Focus();
            }
            else
            {
                PoolGrid.Focus();
            }
        }

        /// <summary>Gallery follows the grid's data and order.</summary>
        private void RebuildGalleryIfVisible()
        {
            if (!_galleryMode) return;
            ShowGalleryBusy(() =>
            {
                Gallery.Show(GridOrder(), PoolGrid.SelectedItem);
                Gallery.SelectCards(PoolGrid.SelectedItems.Cast<object>());
            });
        }

        // ── "Still working" note (slower computers) ─────────────────────
        private int _busyCount;

        /// <summary>A note over the table ("Building the set list…") while a long job runs.</summary>
        private void ShowBusy(string text)
        {
            _busyCount++;
            BusyText.Text = text;
            BusyOverlay.Visibility = Visibility.Visible;
        }

        private void HideBusy()
        {
            if (_busyCount > 0) _busyCount--;
            if (_busyCount == 0) BusyOverlay.Visibility = Visibility.Collapsed;
        }

        /// <summary>
        /// Laying out the gallery for a big table (the pool's 100,000 cards)
        /// takes seconds: show "Laying out N cards…" first, let it draw, then do it.
        /// </summary>
        private void ShowGalleryBusy(Action show)
        {
            int n = _vm.Items is System.Collections.ICollection c ? c.Count : 0;
            if (n < 5000) { show(); return; }
            ShowBusy($"Laying out {n:N0} cards…");
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try { show(); }
                finally { HideBusy(); }
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        /// <summary>The grid's cards in display order (sort + filters applied).</summary>
        private System.Collections.IEnumerable GridOrder() =>
            CollectionViewSource.GetDefaultView(PoolGrid.ItemsSource)
                ?? (System.Collections.IEnumerable)Array.Empty<object>();
    }
}
