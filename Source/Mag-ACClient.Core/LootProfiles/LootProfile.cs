using System;
using System.Collections.Generic;
using System.Globalization;

namespace Mag_ACClient.Core.LootProfiles
{
    /// <summary>
    /// A loot profile of Virindi Tank's: a .utl file, as its VTClassic plugin and Mag-Tools read it.
    /// It is a list of rules, and the first that an item fits decides what to do with it.
    /// </summary>
    internal sealed class LootProfile
    {
        private const string Header = "UTL";
        private const int NewestVersion = 1;

        // More than any profile has. A number past it is a sign that the file is something else.
        private const int MostRules = 100000;

        private LootProfile(List<LootProfileRule> rules, List<string> problems)
        {
            Rules = rules;
            Problems = problems;
        }

        public IReadOnlyList<LootProfileRule> Rules { get; }

        /// <summary>
        /// What in it does nothing in this client, a sentence for each.
        /// </summary>
        public IReadOnlyList<string> Problems { get; }

        /// <summary>
        /// How many of the rules can't be met without the dat files.
        /// </summary>
        public int CountRulesForDats()
        {
            var count = 0;

            foreach (var rule in Rules)
            {
                foreach (var requirement in rule.Requirements)
                {
                    if (requirement.NeedsDats)
                    {
                        count++;
                        break;
                    }
                }
            }

            return count;
        }

        /// <summary>
        /// Reads the text of a .utl file.
        /// </summary>
        /// <exception cref="FormatException">It isn't one. The message says why.</exception>
        public static LootProfile Read(string content)
        {
            var text = new ProfileText(content);
            var rules = new List<LootProfileRule>();
            var problems = new List<string>();

            try
            {
                // The first files had no header and began with how many rules there are.
                var first = text.ReadLine();
                var version = 0;
                int count;

                if (first == Header)
                {
                    version = text.ReadInt();
                    count = text.ReadInt();
                }
                else if (!int.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out count))
                {
                    throw new FormatException("a loot profile begins with UTL");
                }

                if (version > NewestVersion)
                    throw new FormatException($"it is of version {version}, and only versions up to {NewestVersion} are known");

                if (count < 0 || count > MostRules)
                    throw new FormatException($"it can't have {count} rules");

                for (var i = 0; i < count; i++)
                    rules.Add(ReadRule(text, version, problems));

                // Anything after the rules is for a program other than the looting, such as how to combine salvage.
            }
            catch (FormatException e)
            {
                throw new FormatException($"line {text.LineNumber}: {e.Message}", e);
            }

            return new LootProfile(rules, problems);
        }

        /// <summary>
        /// The number of the first rule that an item fits, from 0, or -1 when it fits none.
        /// It is null when the item has to be examined before that can be said.
        /// </summary>
        public int? Find(ProfiledItem item)
        {
            for (var i = 0; i < Rules.Count; i++)
            {
                switch (Rules[i].Fits(item))
                {
                    case true:
                        return i;

                    case null:
                        return null;
                }
            }

            return -1;
        }

        private static LootProfileRule ReadRule(ProfileText text, int version, List<string> problems)
        {
            var name = text.ReadLine();

            // An expression that no version of VTClassic uses.
            if (version >= 1)
                text.ReadLine();

            // The priority, which isn't used either, what to do, and the kinds of the requirements.
            var parts = text.ReadLine().Split(';');

            if (parts.Length < 2 || !TryRead(parts[1], out var action))
                throw new FormatException($"the rule '{name}' doesn't say what to do");

            var upTo = action == (int)LootProfileAction.KeepUpTo ? text.ReadInt() : 0;
            var requirements = new List<LootRequirement>();

            for (var i = 2; i < parts.Length; i++)
            {
                if (parts[i].Length == 0)
                    continue;

                if (!TryRead(parts[i], out var kind))
                    throw new FormatException($"the rule '{name}' has a requirement of the kind '{parts[i]}', which isn't a number");

                // How long what follows is, for a reader that doesn't know the kind.
                var length = version >= 1 ? text.ReadInt() : -1;
                LootRequirement requirement;

                if (Enum.IsDefined((LootRequirementKind)kind))
                {
                    requirement = LootRequirement.Read((LootRequirementKind)kind, text);
                }
                else
                {
                    if (length < 0)
                        throw new FormatException($"the rule '{name}' has a requirement of kind {kind}, which isn't known");

                    text.Skip(length);
                    requirement = LootRequirement.Unknown(kind);
                }

                requirements.Add(requirement);

                if (requirement.Problem != null)
                    problems.Add($"The rule '{name}' {requirement.Problem}.");
            }

            return new LootProfileRule(name, (LootProfileAction)action, upTo, requirements);
        }

        private static bool TryRead(string text, out int number)
        {
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out number);
        }
    }
}
