using System;

namespace Mag_ACClient.Core.Creation
{
    /// <summary>
    /// The form the retail client gives a typed character name before it sends it.
    /// retail: ACCharGenData::FormatName
    /// </summary>
    public static class CharacterName
    {
        /// <summary>
        /// The most characters a name has.
        /// retail: CharGenState::SetName
        /// </summary>
        public const int MaxLength = 32;

        // The starts of a word after which the next letter keeps the case it was typed in, as in MacLeod.
        private static readonly string[] Prefixes = { "Mac", "Mc", "Fitz", "Von", "Van", "De", "Di", "Du", "Le", "La" };

        private enum LetterCase
        {
            Upper,
            Lower,
            AsTyped,
        }

        /// <summary>
        /// Whether the name field takes the character at all.
        /// </summary>
        public static bool IsTypeable(char c)
        {
            return IsLetter(c) || c == ' ' || c == '\'' || c == '-';
        }

        /// <summary>
        /// Tidies a name: only letters, spaces, apostrophes and hyphens, each where it can stand, and the letters' case set.
        /// </summary>
        /// <returns>The name to send, which is empty if nothing of what was typed can be in a name.</returns>
        public static string Format(string typed)
        {
            if (typed == null)
                return "";

            typed = typed.TrimEnd(' ');
            if (typed.Length > MaxLength)
                typed = typed.Substring(0, MaxLength);

            var kept = new char[typed.Length];
            var count = 0;

            for (var i = 0; i < typed.Length; i++)
            {
                var c = typed[i];
                // What was typed on either side, whether or not it is kept.
                var before = i > 0 ? typed[i - 1] : '\0';
                var after = i < typed.Length - 1 ? typed[i + 1] : '\0';

                bool keep;

                if (IsLetter(c))
                    keep = true;
                else if (c == ' ')
                    keep = before != ' ' && before != '\0' && after != '\0';
                else if (c == '\'')
                    keep = before != '\'' && before != '\0' && (IsLetterOrHigh(before) || IsLetterOrHigh(after));
                else if (c == '-')
                    keep = IsLetterOrHigh(before) && (IsLetterOrHigh(after) || after == '-');
                else
                    keep = false;

                if (keep)
                    kept[count++] = c;
            }

            // The first letter is a capital and the rest are small, but for the ones a rule below lets be.
            var cases = new LetterCase[count + 5];
            for (var i = 1; i < cases.Length; i++)
                cases[i] = LetterCase.Lower;

            for (var start = 0; start < count; start++)
            {
                if (start > 0)
                {
                    var separator = kept[start - 1];
                    if (separator != '-' && separator != '\'' && separator != ' ')
                        continue;

                    cases[start] = LetterCase.AsTyped;
                }

                foreach (var prefix in Prefixes)
                {
                    if (start + prefix.Length <= count && new string(kept, start, prefix.Length).Equals(prefix, StringComparison.OrdinalIgnoreCase))
                        cases[start + prefix.Length] = LetterCase.AsTyped;
                }
            }

            // A word typed all in I, V and X is a numeral, and stays in capitals.
            var wordStart = -1;
            var numeral = true;

            for (var i = 0; i <= count; i++)
            {
                if (i < count && IsLetter(kept[i]))
                {
                    if (wordStart < 0)
                        wordStart = i;
                    if (kept[i] != 'I' && kept[i] != 'V' && kept[i] != 'X')
                        numeral = false;

                    continue;
                }

                if (wordStart >= 0 && numeral)
                {
                    for (var j = wordStart; j < i; j++)
                        cases[j] = LetterCase.Upper;
                }

                wordStart = -1;
                numeral = true;
            }

            for (var i = 0; i < count; i++)
            {
                if (cases[i] == LetterCase.Lower)
                    kept[i] = char.ToLowerInvariant(kept[i]);
                else if (cases[i] == LetterCase.Upper)
                    kept[i] = char.ToUpperInvariant(kept[i]);
            }

            return new string(kept, 0, count);
        }

        private static bool IsLetter(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
        }

        // retail counts a byte past the ASCII ones as a letter when it stands beside a mark, though it then drops it.
        private static bool IsLetterOrHigh(char c)
        {
            return IsLetter(c) || c >= 0x80;
        }
    }
}
