using System;
using System.Collections.Generic;
using System.Linq;
using BreakersOfE.Data;
using Microsoft.EntityFrameworkCore;

namespace BreakersOfE.Services
{
    /// <summary>
    /// Printings with a name of their own on the card (Scryfall "flavor_name"): Fatal Push printed as "Battle at the Big Bridge",
    /// Secret Lair and Godzilla cards. Kept per printing in the card pool (filled by Update Database); read here once and kept,
    /// for the card views ("Printed as …") and for finding a card by either name.
    /// </summary>
    public static class PrintedNames
    {
        private static Dictionary<string, string>? _bySid;
        private static Dictionary<string, string>? _realName;
        private static readonly object Gate = new();

        /// <summary>Forget what was read (after Update Database).</summary>
        public static void Reset()
        {
            lock (Gate) { _bySid = null; _realName = null; }
        }

        private static void Load()
        {
            if (_bySid != null) return;
            lock (Gate)
            {
                if (_bySid != null) return;
                var sids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    using var db = new AppDbContext();
                    foreach (var p in db.PoolCards.AsNoTracking().Where(p => p.FlavorName != "").Select(p => new { p.ScryfallId, p.FlavorName, p.Name }).ToList())
                    {
                        sids[p.ScryfallId] = p.FlavorName;
                        names.TryAdd(p.FlavorName, p.Name);
                        foreach (var side in p.FlavorName.Split(" // ", StringSplitOptions.RemoveEmptyEntries)) names.TryAdd(side.Trim(), p.Name);
                    }
                }
                catch
                {
                    // An older pool without the column (before the next Update Database): no printed names yet.
                }
                _realName = names;
                _bySid = sids;
            }
        }

        /// <summary>The name printed on this printing when it isn't the card's own; "" otherwise.</summary>
        public static string For(string? scryfallId)
        {
            if (string.IsNullOrEmpty(scryfallId)) return "";
            Load();
            return _bySid!.TryGetValue(scryfallId, out var n) ? n : "";
        }

        /// <summary>The card's own name for a printed name ("Battle at the Big Bridge" → "Fatal Push"); null when it isn't one.</summary>
        public static string? RealName(string? printed)
        {
            if (string.IsNullOrWhiteSpace(printed)) return null;
            Load();
            return _realName!.TryGetValue(printed.Trim(), out var n) ? n : null;
        }

        /// <summary>Every printed name and the card it is (for indexes that match names).</summary>
        public static IReadOnlyDictionary<string, string> All
        {
            get { Load(); return _realName!; }
        }
    }
}
