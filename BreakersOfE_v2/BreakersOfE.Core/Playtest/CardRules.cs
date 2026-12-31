using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace BreakersOfE.Playtest
{
    /// <summary>
    /// What a permanent's own rules text says about itself that the table does by itself:
    /// enters tapped, enters with counters, doesn't untap, a cap on its counters, a counter off at
    /// end of combat, sacrificed with no counters left, evolve, counter replacement, emblem life floor.
    /// Read from the face that's up, with its name as "~".
    /// </summary>
    public static class CardRules
    {
        /// <summary>
        /// "You may have ~ enter as a copy of any creature on the battlefield" (Clone): the kind of permanent it can copy
        /// ("creature", "artifact", "enchantment", "permanent", "land"), or null when it doesn't say so.
        /// </summary>
        public static string? EntersAsCopy(GameCard c)
        {
            var m = System.Text.RegularExpressions.Regex.Match(c.ShownText ?? "",
                @"\bYou may have (?:~|this \w+|" + System.Text.RegularExpressions.Regex.Escape(c.ShownName) + @") enter(?: the battlefield)? as a copy of (?:any|a|an) (?:other )?((?:creature|artifact|enchantment|permanent|land|planeswalker)(?: or (?:creature|artifact|enchantment|land|planeswalker))?)(?: (you control))?",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            // "any artifact or creature", "a creature or planeswalker you control".
            return m.Success ? m.Groups[1].Value.ToLowerInvariant() + (m.Groups[2].Success ? " you control" : "") : null;
        }

        private const RegexOptions I = RegexOptions.IgnoreCase;
        private const string Num = @"(a|an|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|\d+|X)";

        /// <summary>The face that's up, one line per ability, with its own name as "~".</summary>
        public static IEnumerable<string> Lines(GameCard c) =>
            Abilities.Tilde(c.ShownText ?? "", c.ShownName).Replace("\r", "").Split('\n')
                     .Select(l => Regex.Replace(l.Trim(), @"\s*\([^)]*\)", ""))       // reminder text out
                     .Where(l => l.Length > 0);

        private static bool Says(GameCard c, string pattern) => Lines(c).Any(l => Regex.IsMatch(l, pattern, I));

        /// <summary>"~ enters tapped" (taplands, Grimgrin, Saprazzan Skerry), not "unless" or "if" ones.</summary>
        public static bool EntersTapped(GameCard c) =>
            Lines(c).Any(l => Regex.IsMatch(l, @"^~ enters (the battlefield )?tapped\b", I) && !Regex.IsMatch(l, @"\b(unless|if)\b", I));

        /// <summary>
        /// "~ enters with four +1/+0 counters on it" (Clockwork Avian), "enters tapped with two depletion counters on it"
        /// (Saprazzan Skerry), "enters with X +1/+1 counters on it" (Benevolent Hydra, with <paramref name="x"/>).
        /// </summary>
        public static List<(string Kind, int Count)> EntersCounters(GameCard c, int x)
        {
            var list = new List<(string, int)>();
            foreach (var l in Lines(c))
            {
                var m = Regex.Match(l, $@"^(?:~|This (?:artifact|creature|enchantment|land|permanent|Vehicle|Spacecraft)) enters (?:the battlefield )?(?:tapped )?(?:and [^.]*? )?with {Num} (\S+(?: \w+)?) counters? on it", I);
                if (!m.Success || Regex.IsMatch(l[..m.Index], @"\b(if|unless)\b", I)) continue;
                int n = Abilities.Number(m.Groups[1].Value) ?? 0;
                if (n < 0) n = x;
                string kind = Kind(m.Groups[2].Value);
                if (n > 0 && kind.Length > 0) list.Add((kind, n));
            }
            return list;
        }

        /// <summary>"+1/+1" stays; "depletion" → "Depletion"; "time" → "Time".</summary>
        public static string Kind(string word)
        {
            word = word.Trim();
            if (Regex.IsMatch(word, @"^[+-]\d+/[+-]\d+$")) return word;
            return word.Length == 0 ? "" : char.ToUpperInvariant(word[0]) + word[1..].ToLowerInvariant();
        }

        /// <summary>"~ doesn't untap during your untap step" (Grimgrin).</summary>
        public static bool DoesntUntap(GameCard c) => Says(c, @"~ (?:enters (?:the battlefield )?tapped and )?doesn't untap during (your|its controller's) untap step");

        /// <summary>"~ can't have more than four +1/+0 counters on it" (Clockwork Avian): the cap for that kind, or null.</summary>
        public static int? CounterCap(GameCard c, string kind)
        {
            foreach (var l in Lines(c))
            {
                var m = Regex.Match(l, $@"can't have more than {Num} (\S+(?: \w+)?) counters on it", I);
                if (m.Success && Kind(m.Groups[2].Value).Equals(kind, StringComparison.OrdinalIgnoreCase)) return Abilities.Number(m.Groups[1].Value);
            }
            return null;
        }

        /// <summary>
        /// "This ability can't cause the total number of +1/+0 counters on ~ to be greater than four" (Clockwork Avian):
        /// the kind and the most, for that ability only (counters put on any other way aren't limited).
        /// </summary>
        public static (string Kind, int Max)? AbilityCounterCap(string abilityText)
        {
            var m = Regex.Match(abilityText ?? "", $@"This ability can't cause the total number of (\S+(?: \w+)?) counters on (?:~|it) to be greater than {Num}", I);
            if (!m.Success || Abilities.Number(m.Groups[2].Value) is not int max || max < 0) return null;
            return (Kind(m.Groups[1].Value), max);
        }

        /// <summary>"At end of combat, if ~ attacked or blocked this combat, remove a +1/+0 counter from it": the kind, or "".</summary>
        public static string EndOfCombatRemove(GameCard c)
        {
            foreach (var l in Lines(c))
            {
                var m = Regex.Match(l, @"^At end of combat, if ~ attacked or blocked this combat, remove (?:a|an|one) (\S+(?: \w+)?) counter from (?:it|~)", I);
                if (m.Success) return Kind(m.Groups[1].Value);
            }
            return "";
        }

        /// <summary>"When there are no depletion counters on ~, sacrifice it" (Saprazzan Skerry): the kind, or "".</summary>
        public static string SacrificeWhenNo(GameCard c)
        {
            foreach (var l in Lines(c))
            {
                var m = Regex.Match(l, @"^When(?:ever)? there are no (\S+(?: \w+)?) counters on ~, sacrifice (?:it|~)", I);
                if (m.Success) return Kind(m.Groups[1].Value);
            }
            return "";
        }

        /// <summary>Evolve (the keyword line, as "Evolve" alone or with other keywords).</summary>
        /// <summary>"Rebound" (an instant or sorcery cast from the hand is exiled as it resolves, cast again next upkeep).</summary>
        public static bool HasRebound(GameCard c) => Lines(c).Any(l => Regex.IsMatch(l, @"^Rebound\b", I));

        public static bool HasEvolve(GameCard c) => Lines(c).Any(l => Regex.IsMatch(l, @"^(?:[\w ]+, )*Evolve\b", I));

        /// <summary>
        /// "If one or more +1/+1 counters would be put on another creature you control, that many plus one +1/+1 counters
        /// are put on it instead" (Benevolent Hydra): how many more, for "another" only (true) or any of yours.
        /// </summary>
        public static (int More, bool OthersOnly)? CounterBonus(GameCard c)
        {
            foreach (var l in Lines(c))
            {
                var m = Regex.Match(l, @"^If one or more \+1/\+1 counters would be put on (another|a) creature you control, that many plus (one|two|\d+) \+1/\+1 counters are put on it instead", I);
                if (m.Success) return (Abilities.Number(m.Groups[2].Value) ?? 1, m.Groups[1].Value.Equals("another", StringComparison.OrdinalIgnoreCase));
            }
            return null;
        }

        /// <summary>"Activate only during your upkeep" (Clockwork Avian) on an ability's text or timing.</summary>
        public static bool UpkeepOnly(string text) => Regex.IsMatch(text ?? "", @"Activate (?:this ability )?only during your upkeep", I);

        /// <summary>"Activate only if ~ is suspended" (Greater Gargadon): an ability used from exile.</summary>
        public static bool WhileSuspended(string text) => Regex.IsMatch(text ?? "", @"Activate (?:this ability )?only if ~ is suspended", I);

        /// <summary>"If you control a creature, damage that would reduce your life total to less than 1 reduces it to 1 instead" (Serra's emblem).</summary>
        public static bool LifeFloor(string emblem) =>
            Regex.IsMatch(emblem ?? "", @"damage that would reduce your life total to less than 1 reduces it to 1 instead", I);
    }
}
