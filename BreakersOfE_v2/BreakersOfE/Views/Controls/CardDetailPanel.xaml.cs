using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace BreakersOfE.Views.Controls
{
    /// <summary>
    /// The left-side card detail panel, shared by every page that shows cards
    /// (the View tables, grid and gallery, and the Edit pages). The host page calls
    /// <see cref="ShowCard"/> when its selection changes; the panel raises
    /// <see cref="ImageDoubleClicked"/> so the host can open the detail window.
    /// Works for any card type (PoolCard, TokenCard, …) via reflection.
    /// </summary>
    public partial class CardDetailPanel : UserControl
    {
        private object? _card;
        private bool _showingBack;

        /// <summary>Raised when the user double-clicks the card image.</summary>
        public event EventHandler? ImageDoubleClicked;

        public CardDetailPanel()
        {
            InitializeComponent();
            Clear();                                // no card yet: the hint
        }

        private string Get(string prop) => CardDetailText.Get(_card, prop);

        /// <summary>Show a card, or clear the panel when card is null.</summary>
        public void ShowCard(object? card)
        {
            _card = card;
            _showingBack = false;
            BtnShowBackFace.Content = CardDetailText.ShowBack;
            if (card == null) { Clear(); return; }
            EmptyHint.Visibility = Visibility.Collapsed;
            DetailScroll.Visibility = Visibility.Visible;

            DetailSet.Text = $"{Get("SetName")} ({Get("SetCode")})";
            DetailCollectorNumber.Text = Get("CollectorNumber");
            DetailRarity.Text = Get("Rarity");
            DetailArtist.Text = Get("Artist");

            // Name, type, cost, stats and text: the front side of a double-faced card
            ShowSide(CardDetailText.FirstSide(card));

            // Finishes and prices, one line per finish
            DetailFinishes.Text = CardDetailText.Finishes(card);
            DetailPrices.Text = string.Join("\n", CardDetailText.Prices(card));

            // Your decks with this card, any printing (the deck files, cached).
            try
            {
                var uses = Services.DeckIndexService.DecksUsing(Get("Name"));
                DetailInDecks.Text = uses.Count == 0
                    ? CardDetailText.NotInDecks(otherDecksOnly: false)
                    : string.Join("\n", uses.Select(u => u.Text));
            }
            catch
            {
                DetailInDecks.Text = "";
            }

            // Card tags (Scryfall's Tagger) and links (EDHREC, Scryfall, Spellbook)
            ShowTags(card);
            CardDetailText.FillLinks(DetailLinks, card);
            DetailSalt.Text = CardDetailText.SaltText(card);

            // Set symbol (rarity-tinted)
            DetailSetSymbol.Source = CardDetailText.SetSymbol(card);

            // Card image (shared ScryfallId cache first) and the back face button
            ShowPicture(back: false);
            BtnShowBackFace.Visibility = CardDetailText.HasBack(card) ? Visibility.Visible : Visibility.Collapsed;

            // A two-sided token (paired): the button shows the token on its other side.
            _others = CardDetailText.OtherSideCards(card);
            _otherAt = -1;
            if (_others.Count > 0)
            {
                BtnShowBackFace.Visibility = Visibility.Visible;
                BtnShowBackFace.Content = CardDetailText.ShowOther(_others[0]);
            }
        }

        private System.Collections.Generic.List<object> _others = new();
        private int _otherAt = -1;

        /// <summary>Two-sided token: the next other side (picture and text), then back to this one.</summary>
        private void ShowNextOtherSide()
        {
            if (_card == null) return;
            _otherAt = _otherAt + 1 >= _others.Count ? -1 : _otherAt + 1;
            if (_otherAt < 0)
            {
                ShowPicture(back: false);
                ShowSide(CardDetailText.FirstSide(_card));
                BtnShowBackFace.Content = CardDetailText.ShowOther(_others[0]);
                return;
            }
            var o = _others[_otherAt];
            int v = ++_picVersion;
            _ = Services.CardPictures.ShowAsync(DetailCardImage, CardDetailText.Get(o, "ScryfallId"),
                CardDetailText.Get(o, "ImageNormalUrl"), CardDetailText.Get(o, "LocalImagePath"), () => v == _picVersion,
                CardDetailText.Get(_card, "Language"), CardDetailText.Get(o, "SetCode"), CardDetailText.Get(o, "CollectorNumber"));   // a Japanese token's other side in Japanese too
            var face = CardDetailText.Face(o, -1);
            DetailName.Text = face.Name + CardDetailText.OtherSideName(_card, secondSide: true);
            DetailType.Text = face.TypeLine;
            Services.ManaCostConverter.Fill(DetailManaCost, face.ManaCost);
            DetailOracle.Text = face.OracleText;
            DetailFlavor.Text = face.FlavorText;
            DetailPTLabel.Text = face.Stats?.Label ?? "";
            DetailPT.Text = face.Stats?.Value ?? "";
            DetailPTLabel.Visibility = DetailPT.Visibility = face.Stats != null ? Visibility.Visible : Visibility.Collapsed;
            BtnShowBackFace.Content = _otherAt + 1 < _others.Count ? CardDetailText.ShowOther(_others[_otherAt + 1]) : CardDetailText.ShowFront;
        }

        /// <summary>One side's name, type, mana cost, stats and text (-1 = the whole card).</summary>
        private void ShowSide(int side)
        {
            if (_card == null) return;
            var face = CardDetailText.Face(_card, side);
            DetailName.Text = face.Name + OtherSideText(_card);
            DetailType.Text = face.TypeLine;
            Services.ManaCostConverter.Fill(DetailManaCost, face.ManaCost);
            DetailOracle.Text = face.OracleText;
            DetailFlavor.Text = face.FlavorText;
            DetailPTLabel.Text = face.Stats?.Label ?? "";
            DetailPT.Text = face.Stats?.Value ?? "";
            DetailPTLabel.Visibility = DetailPT.Visibility = face.Stats != null ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>A two-sided card's first side, without its own back picture: "  // Treasure"; else nothing.</summary>
        private static string OtherSideText(object card) =>
            CardDetailText.HasBack(card) ? "" : CardDetailText.OtherSideName(card, secondSide: false);

        private void ShowTags(object? card)
        {
            try
            {
                string hint = CardDetailText.FillTags(DetailTags, card);
                DetailTagsHint.Text = hint;
                DetailTagsHint.Visibility = hint.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            catch
            {
                DetailTags.Children.Clear();
                DetailTagsHint.Visibility = Visibility.Collapsed;
            }
        }

        private int _picVersion;

        /// <summary>The card's picture (front or back): card back while it comes, "Scryfall Fail" if none.</summary>
        private void ShowPicture(bool back)
        {
            int v = ++_picVersion;
            _ = back
                ? Services.CardPictures.ShowAsync(DetailCardImage, null, Get("ImageBackUrl"), Get("LocalImageBackPath"), () => v == _picVersion,
                                                  Get("Language"), Get("SetCode"), Get("CollectorNumber"), Get("ScryfallId"), back: true)
                : Services.CardPictures.ShowAsync(DetailCardImage, Get("ScryfallId"), Get("ImageNormalUrl"), Get("LocalImagePath"), () => v == _picVersion,
                                                  Get("Language"), Get("SetCode"), Get("CollectorNumber"));   // a Japanese copy: its Japanese picture
        }

        private void BtnShowBackFace_Click(object sender, RoutedEventArgs e)
        {
            if (_card == null) return;
            if (_others.Count > 0) { ShowNextOtherSide(); return; }

            _showingBack = !_showingBack;
            ShowPicture(back: _showingBack);
            ShowSide(_showingBack ? 1 : 0);
            BtnShowBackFace.Content = _showingBack ? CardDetailText.ShowFront : CardDetailText.ShowBack;
        }

        private void DetailImage_MouseDoubleClick(object sender,
            System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.ClickCount < 2 || _card == null) return;
            // The page opens its own card window (with Prev / Next through its list); a page that doesn't
            // (the Edit pages) gets the card window for this card from the panel itself (GitHub issue #4).
            if (ImageDoubleClicked != null) { ImageDoubleClicked.Invoke(this, EventArgs.Empty); return; }
            if (_ownWindow != null && _ownWindow.IsVisible) { _ownWindow.Close(); _ownWindow = null; return; }
            _ownWindow = new CardDetailWindow(_card, Window.GetWindow(this), new System.Collections.Generic.List<object> { _card }, 0);
            _ownWindow.Closed += (_, _) => _ownWindow = null;
            _ownWindow.Show();
        }

        /// <summary>The card window this panel opened itself (pages that don't open their own).</summary>
        private CardDetailWindow? _ownWindow;

        private void Clear()
        {
            _picVersion++;                          // a picture still on its way is no longer wanted
            DetailCardImage.Source = null;
            DetailName.Text = "";
            DetailType.Text = "";
            DetailSet.Text = "";
            DetailSetSymbol.Source = null;
            DetailCollectorNumber.Text = "";
            DetailRarity.Text = "";
            DetailPT.Text = "";
            DetailPTLabel.Visibility = Visibility.Collapsed;
            DetailPT.Visibility = Visibility.Collapsed;
            DetailOracle.Text = "";
            DetailFlavor.Text = "";
            DetailArtist.Text = "";
            DetailFinishes.Text = "";
            DetailPrices.Text = "";
            DetailInDecks.Text = "";
            ShowTags(null);
            CardDetailText.FillLinks(DetailLinks, null);
            DetailSalt.Text = "";
            DetailManaCost.Items.Clear();
            BtnShowBackFace.Visibility = Visibility.Collapsed;
            DetailScroll.Visibility = Visibility.Collapsed;
            EmptyHint.Visibility = Visibility.Visible;
        }
    }
}
