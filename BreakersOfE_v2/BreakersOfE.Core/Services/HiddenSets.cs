using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace BreakersOfE.Services
{
    /// <summary>
    /// Settings → Hidden sets: sets you'll never collect (Alpha, the Un-sets,
    /// World Championship decks …). Their cards stay in the database — decks,
    /// imports, prices and your collection still know them — but the Card
    /// Pool's tables, its searches and the Edit pages' card lists leave them
    /// out. The Sets page shows them greyed (or not at all). Kept in
    /// Settings.json as set codes (<see cref="AppSettings.HiddenSets"/>).
    /// </summary>
    public static class HiddenSets
    {
        private static HashSet<string>? _codes;

        /// <summary>Goes up on every change (lists cache what they left out by this).</summary>
        public static int Version { get; private set; }

        /// <summary>Raised after a change was saved.</summary>
        public static event Action? Changed;

        private static HashSet<string> Codes =>
            _codes ??= new HashSet<string>(AppSettingsService.Current.HiddenSets ?? new List<string>(), StringComparer.OrdinalIgnoreCase);

        /// <summary>Any set hidden?</summary>
        public static bool Any => Codes.Count > 0;

        /// <summary>How many set codes are hidden.</summary>
        public static int Count => Codes.Count;

        /// <summary>The hidden set codes (lower case).</summary>
        public static IReadOnlyCollection<string> All => Codes;

        public static bool IsHidden(string? setCode) =>
            !string.IsNullOrWhiteSpace(setCode) && Codes.Contains(setCode.Trim());

        /// <summary>Hide or show these sets (saved at once).</summary>
        public static void Set(IEnumerable<string> setCodes, bool hidden)
        {
            bool changed = false;
            foreach (var raw in setCodes)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string code = raw.Trim().ToLowerInvariant();
                changed |= hidden ? Codes.Add(code) : Codes.Remove(code);
            }
            if (changed) Save();
        }

        /// <summary>Exactly these sets hidden (the Hidden Sets window's Done).</summary>
        public static void Replace(IEnumerable<string> setCodes)
        {
            var next = new HashSet<string>(setCodes.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim().ToLowerInvariant()),
                                           StringComparer.OrdinalIgnoreCase);
            if (next.SetEquals(Codes)) return;
            _codes = next;
            Save();
        }

        private static void Save()
        {
            var s = AppSettingsService.Current;
            s.HiddenSets = Codes.OrderBy(c => c, StringComparer.Ordinal).ToList();
            Version++;
            AppSettingsService.Save(s);
            Changed?.Invoke();
        }

        // ── Rows: any card model with a SetCode ───────────────────────────
        private static readonly ConcurrentDictionary<Type, Func<object, string?>> _setCodeOf = new();

        /// <summary>A row's set code (any table's card model), or null when it has none.</summary>
        public static string? SetCodeOf(object? row)
        {
            if (row == null) return null;
            var get = _setCodeOf.GetOrAdd(row.GetType(), t =>
            {
                var p = t.GetProperty("SetCode", BindingFlags.Public | BindingFlags.Instance);
                if (p == null || p.PropertyType != typeof(string)) return _ => null;
                var d = (Func<object, string?>)(o => (string?)p.GetValue(o));
                try
                {
                    // Compiled getter: fast over 100,000 rows.
                    var arg = System.Linq.Expressions.Expression.Parameter(typeof(object));
                    var body = System.Linq.Expressions.Expression.Property(System.Linq.Expressions.Expression.Convert(arg, t), p);
                    d = System.Linq.Expressions.Expression.Lambda<Func<object, string?>>(body, arg).Compile();
                }
                catch { /* reflection getter above */ }
                return d;
            });
            return get(row);
        }

        /// <summary>Is this row's set hidden?</summary>
        public static bool RowHidden(object? row) => IsHidden(SetCodeOf(row));

        /// <summary>The rows not in hidden sets (the same list when nothing is hidden).</summary>
        public static List<object> Visible(IReadOnlyList<object> rows)
        {
            if (!Any) return rows as List<object> ?? rows.ToList();
            var list = new List<object>(rows.Count);
            foreach (var r in rows)
                if (!RowHidden(r)) list.Add(r);
            return list;
        }
    }
}
