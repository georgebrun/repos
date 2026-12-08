using BreakersOfE.Services;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.IO;
using System.Windows.Media;

namespace BreakersOfE.Models
{
    public class TokenCard : IOwnedCard, System.ComponentModel.INotifyPropertyChanged
    {
        [Key]
        public int TokenId { get; set; }

        public string ScryfallId { get; set; } = string.Empty;
        public string OracleId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string TypeLine { get; set; } = string.Empty;
        public string OracleText { get; set; } = string.Empty;
        public string FlavorText { get; set; } = string.Empty;
        public string Power { get; set; } = string.Empty;
        public string Toughness { get; set; } = string.Empty;
        public string Colors { get; set; } = string.Empty;
        public string ColorIdentity { get; set; } = string.Empty;
        public string SetCode { get; set; } = string.Empty;
        public string SetName { get; set; } = string.Empty;
        public string SetType { get; set; } = string.Empty;
        public string CollectorNumber { get; set; } = string.Empty;
        public string Rarity { get; set; } = string.Empty;
        public string Artist { get; set; } = string.Empty;
        public string ImageSmallUrl { get; set; } = string.Empty;
        public string ImageNormalUrl { get; set; } = string.Empty;
        public string Layout { get; set; } = string.Empty;
        /// <summary>
        /// Scryfall's "image_status": "highres_scan", "lowres", "placeholder" or "missing". The last two mean Scryfall has no real
        /// picture of this printing yet (its "failed to upload" stand-in): the playtest table draws such a token as a slip.
        /// </summary>
        public string ImageStatus { get; set; } = string.Empty;
        /// <summary>The mana it can make (Scryfall "produced_mana"): "WUBRG" for a Treasure.</summary>
        public string ProducedMana { get; set; } = string.Empty;
        public bool IsFoil { get; set; }
        public bool IsNonFoil { get; set; }
        /// <summary>Exists as an etched foil (Scryfall "finishes" contains "etched").</summary>
        public bool IsEtched { get; set; }
        /// <summary>Gold pill when there is no non-foil version: "F" foil, "E" etched-only.</summary>
        [NotMapped] public string FinishPill => CardFinish.PoolPill(IsNonFoil, IsFoil, IsEtched);

        // ── Owned (from the matching collection table; filled when the pool loads) ──
        [NotMapped] public int OwnedNonFoil { get => _ownedNonFoil; set { if (_ownedNonFoil == value) return; _ownedNonFoil = value; OwnedChanged(); } }
        [NotMapped] public int OwnedFoil { get => _ownedFoil; set { if (_ownedFoil == value) return; _ownedFoil = value; OwnedChanged(); } }
        [NotMapped] public int OwnedEtched { get => _ownedEtched; set { if (_ownedEtched == value) return; _ownedEtched = value; OwnedChanged(); } }
        private int _ownedNonFoil, _ownedFoil, _ownedEtched;

        /// <summary>Owned counts change live while editing (Edit → Pool → Collection).</summary>
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
        private void OwnedChanged()
        {
            var h = PropertyChanged;
            if (h == null) return;
            h(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(OwnedTotal)));
            h(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(OwnedDisplay)));
        }
        /// <summary>Copies of this printing you own, any finish (sort / filter value).</summary>
        [NotMapped] public int OwnedTotal => OwnedNonFoil + OwnedFoil + OwnedEtched;
        /// <summary>"3", "3 (1F)" or blank when not owned.</summary>
        [NotMapped] public string OwnedDisplay =>
            CardFinish.OwnedText(OwnedTotal, OwnedFoil, OwnedEtched);
        public string ReleasedAt { get; set; } = string.Empty;
        public string LocalImagePath { get; set; } = string.Empty;
        public bool IsFavorite { get; set; }

        [NotMapped] public string ManaCost => string.Empty;
        [NotMapped] public double ManaValue => 0;
        [NotMapped] public string PriceUsdDisplay => string.Empty;
        [NotMapped] public string PriceUsdFoilDisplay => string.Empty;

        [NotMapped]
        public string PowerToughness => CardFaces.PowerToughness(Power, Toughness);

        [NotMapped]
        public string RarityCode => Rarity?.ToLower() switch
        {
            "common" => "C",
            "uncommon" => "U",
            "rare" => "R",
            "mythic" => "M",
            "special" => "S",
            "bonus" => "B",
            _ => "?"
        };

        [NotMapped]
        public string FavoriteGlyph => IsFavorite ? "★" : string.Empty;

        [NotMapped]
        public string SetSymbolPath => Services.AppFolderService.SetSymbolPath(SetCode);

        [NotMapped]
        public Brush RowForegroundBrush =>
            CardColorService.GetForeground(Colors, ColorIdentity, TypeLine);
    }
}