using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

using ACE.DatLoader.FileTypes;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// The markup of the dat's string tables, which picks words by the variables around them: "&lt;count&gt; {time[1]|times}".
    /// retail: StringTableMetaLanguage
    /// </summary>
    public static class StringTableMetaLanguage
    {
        private const string EscapeChars = "[]!{}#\\|^$";
        private const char VariableMark = '\u0001';

        private static readonly char[] Whitespace = { ' ', '\t', '\n', '\r', '\f' };

        private enum NodeType
        {
            Text,
            Variable,
            ChoiceBlock,
            OutsideInfo
        }

        private sealed class Node
        {
            public NodeType Type;
            public string Text = string.Empty;
            public string Flags = string.Empty;
            public int Id;
            public bool ForceCapital;
            public List<Node> Choices;
        }

        /// <summary>
        /// Joins the parts of a string with its variables, and picks its choices. The result is still escaped.
        /// False when the markup is wrong: <paramref name="result"/> then stays as it was, or holds what came before a choice that has no variable.
        /// retail: StringTableMetaLanguage::RenderString
        /// </summary>
        public static bool Render(IReadOnlyList<string> textParts, IReadOnlyList<string> variables, IReadOnlyList<string> variableNames, LanguageInfo language, ref string result)
        {
            int prefixIndex = -1, middleIndex = -1, suffixIndex = -1;
            for (var i = 0; i < variableNames.Count; i++)
            {
                if (variableNames[i] == "PRE")
                    prefixIndex = i;
                else if (variableNames[i] is "MID" or "NAME")
                    middleIndex = i;
                else if (variableNames[i] == "POST")
                    suffixIndex = i;
            }
            var hasAffixes = middleIndex != -1 && (prefixIndex != -1 || suffixIndex != -1);

            var input = new StringBuilder();
            for (var i = 0; i < textParts.Count; i++)
            {
                input.Append(textParts[i]);
                if (i < variables.Count)
                {
                    var isAffix = hasAffixes && (i == prefixIndex || i == suffixIndex);
                    input.Append(VariableMark).Append(isAffix ? Unescape(variables[i]) : variables[i]).Append(VariableMark);
                }
            }

            var nodes = new Parser(input.ToString(), language).Parse();
            if (nodes == null)
                return false;

            var outsideInfo = new List<string>();
            if (!RenderNodes(nodes, language, prefixIndex, middleIndex, suffixIndex, outsideInfo, ref result))
                return false;

            if (!outsideInfo.Contains("keepspaces"))
                result = TrimExcessSpaces(result);
            return true;
        }

        private static bool RenderNodes(List<Node> nodes, LanguageInfo language, int prefixIndex, int middleIndex, int suffixIndex, List<string> outsideInfo, ref string result)
        {
            var variables = nodes.FindAll(node => node.Type == NodeType.Variable);
            foreach (var node in nodes)
                if (node.Type == NodeType.OutsideInfo)
                    outsideInfo.Add(node.Text);

            var hasDefaultChoice = nodes.Exists(node => node.Type == NodeType.ChoiceBlock && node.Id == 0);
            var ids = new HashSet<int>();
            foreach (var variable in variables)
                if (!ids.Add(variable.Id) && (variable.Id != 0 || hasDefaultChoice))
                    return false;

            var isItem = outsideInfo.Contains("item");
            string prefix = string.Empty, middle = string.Empty, suffix = string.Empty;
            var variableIndex = 0;

            var text = new StringBuilder();
            foreach (var node in nodes)
            {
                switch (node.Type)
                {
                    case NodeType.Text:
                        text.Append(node.Text);
                        break;

                    case NodeType.Variable:
                        // a variable of a negative number is not shown, and only picks choices
                        if (node.Id < 0)
                            break;
                        if (variableIndex == prefixIndex)
                            prefix = node.Flags;
                        else if (variableIndex == middleIndex)
                            middle = node.Flags;
                        else if (variableIndex == suffixIndex)
                            suffix = node.Flags;
                        variableIndex++;
                        text.Append(node.ForceCapital ? CapitalizeFirstLetter(node.Text) : node.Text);
                        break;

                    case NodeType.ChoiceBlock:
                        var chooser = variables.Find(variable => variable.Id == node.Id)
                            ?? (node.Id == 0 ? variables.Find(variable => variable.Id == -1) : null);
                        if (chooser == null)
                        {
                            result = text.ToString();
                            return false;
                        }
                        text.Append(Choose(chooser.Flags, node.Choices)?.Text);
                        break;
                }
            }

            if (isItem)
                text.Append('[')
                    .Append(TakeLetters(prefix, Letters(language?.TreasurePrefixLetters, "v")))
                    .Append(TakeLetters(middle, Letters(language?.TreasureMiddleLetters, "mfnp")))
                    .Append(TakeLetters(suffix, Letters(language?.TreasureSuffixLetters, "s")))
                    .Append(']');

            result = text.ToString();
            return true;
        }

        // The best score wins, the later one on a tie. retail: ChooseChoice
        private static Node Choose(string flags, List<Node> choices)
        {
            Node best = null;
            var bestScore = 1;
            foreach (var choice in choices)
            {
                var score = MatchScore(flags, choice.Flags);
                if (score >= bestScore)
                {
                    best = choice;
                    bestScore = score;
                }
            }
            return best;
        }

        // retail: GetMatchScore
        private static int MatchScore(string flags, string wanted)
        {
            if (wanted.Length == 0)
                return 1;

            var score = 0;
            for (var i = 0; i < wanted.Length; i++)
            {
                if (wanted[i] != '!')
                    score += flags.Contains(wanted[i]) ? 2 : 0;
                else if (++i < wanted.Length && !flags.Contains(wanted[i]))
                    score += 2;
            }
            return score;
        }

        private static string TakeLetters(string letters, string valid) => string.Concat(Array.FindAll(letters.ToCharArray(), c => valid.Contains(c)));

        private static string Letters(List<char> letters, string withoutLanguage) => letters != null ? string.Concat(letters) : withoutLanguage;

        private static bool IsNumberSingular(int number, LanguageInfo language)
        {
            if (language == null)
                return number == 1;

            return number switch
            {
                0 => language.IsZeroSingular,
                1 => language.IsOneSingular,
                -1 => language.IsNegativeOneSingular,
                > 1 => language.IsTwoOrMoreSingular,
                _ => language.IsNegativeTwoOrLessSingular
            };
        }

        // retail: CapitalizeFirstLetter
        private static string CapitalizeFirstLetter(string text)
        {
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (c is not ('\\' or '/' or '@') && (char.IsWhiteSpace(c) || char.IsPunctuation(c) || char.IsSymbol(c)))
                    continue;
                return text[..i] + char.ToUpperInvariant(c) + text[(i + 1)..];
            }
            return text;
        }

        // retail: StringTableMetaLanguage::TrimExcessSpaces
        private static string TrimExcessSpaces(string text)
        {
            text = text.TrimStart(Whitespace);
            var trimmed = new StringBuilder(text.Length);
            var afterSpace = false;
            foreach (var c in text)
            {
                var isSpace = c is ' ' or '\t';
                if (!isSpace || !afterSpace)
                    trimmed.Append(c);
                afterSpace = isSpace;
            }
            return trimmed.ToString();
        }

        /// <summary>
        /// Cuts the flags off a text: "Drudge[m]".
        /// </summary>
        public static string StripFlags(string text)
        {
            var start = IndexOfUnescaped(text, '[');
            return start < 0 ? text : text[..start].TrimEnd(Whitespace);
        }

        // Whatever follows a backslash is passed over, even when that one is escaped itself. retail: search_skipescapes
        private static int IndexOfUnescaped(string text, char wanted)
        {
            for (var i = 0; i < text.Length; i++)
                if (text[i] == wanted && (i == 0 || text[i - 1] != '\\'))
                    return i;
            return -1;
        }

        public static string Escape(string text)
        {
            var escaped = new StringBuilder(text.Length);
            foreach (var c in text)
            {
                var letter = c switch
                {
                    '"' => 'q',
                    '\n' => 'n',
                    '\r' => 'r',
                    '\t' => 't',
                    _ => EscapeChars.Contains(c) ? c : '\0'
                };
                if (letter != '\0')
                    escaped.Append('\\').Append(letter);
                else
                    escaped.Append(c);
            }
            return escaped.ToString();
        }

        public static string Unescape(string text)
        {
            var unescaped = new StringBuilder(text.Length);
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] == '\\' && i + 1 < text.Length)
                {
                    var next = text[i + 1];
                    var meant = next switch
                    {
                        'q' => '"',
                        'n' => '\n',
                        'r' => '\r',
                        't' => '\t',
                        _ => EscapeChars.Contains(next) ? next : '\0'
                    };
                    if (meant != '\0')
                    {
                        unescaped.Append(meant);
                        i++;
                        continue;
                    }
                }
                unescaped.Append(text[i]);
            }
            return unescaped.ToString();
        }

        // retail: _stringmeta_lex and stringmeta_parse
        private sealed class Parser
        {
            private readonly string input;
            private readonly LanguageInfo language;
            private int position;

            public Parser(string input, LanguageInfo language)
            {
                this.input = input;
                this.language = language;
            }

            private char At(int index) => index < input.Length ? input[index] : '\0';

            private int SkipBlanks(int index)
            {
                while (At(index) is ' ' or '\t')
                    index++;
                return index;
            }

            // Null when the markup is wrong
            public List<Node> Parse()
            {
                var nodes = new List<Node>();
                while (position < input.Length)
                {
                    var hasNumber = TryReadNumberLabel(out var id);
                    var forceCapital = At(position) == '^';
                    if (forceCapital)
                        position++;

                    Node node;
                    if (At(position) == VariableMark)
                        node = ReadVariable(id, forceCapital);
                    else if (forceCapital)
                        node = null;
                    else if (At(position) == '{' && At(position + 1) == '{')
                        node = hasNumber ? null : ReadOutsideInfo();
                    else if (At(position) == '{')
                        node = ReadChoiceBlock(id);
                    else
                        node = new Node { Type = NodeType.Text, Text = ReadText(inChoice: false) };

                    if (node == null)
                        return null;
                    nodes.Add(node);
                }
                return nodes;
            }

            private bool TryReadNumberLabel(out int id)
            {
                if (!IsNumberLabel(position, out id, out var end))
                    return false;
                position = end;
                return true;
            }

            // "#2:" before a variable or a choice block. retail: IsNumberLabel
            private bool IsNumberLabel(int start, out int id, out int end)
            {
                id = 0;
                end = start;
                if (At(start) != '#')
                    return false;

                var i = SkipBlanks(start + 1);
                var isNegative = At(i) == '-';
                if (isNegative)
                    i = SkipBlanks(i + 1);

                var digits = i;
                while (char.IsAsciiDigit(At(i)))
                    i++;
                if (i == digits)
                    return false;
                var number = ToInt((isNegative ? "-" : string.Empty) + input[digits..i]);

                i = SkipBlanks(i);
                if (At(i) != ':')
                    return false;
                i = SkipBlanks(i + 1);
                if (At(i) is not (VariableMark or '^' or '{'))
                    return false;

                id = number;
                end = i;
                return true;
            }

            // "[flags]" after a choice
            private bool IsFlagsBlock(int start, out int end)
            {
                end = At(start) == '[' ? input.IndexOf(']', start) + 1 : 0;
                return end > 0;
            }

            private string ReadText(bool inChoice)
            {
                var start = position;
                while (position < input.Length)
                {
                    var c = input[position];
                    if (c == VariableMark
                        || (inChoice ? c is '}' or '|' || IsFlagsBlock(position, out _) : c is '{' or '^' || IsNumberLabel(position, out _, out _)))
                        break;
                    position += c == '\\' && EscapeChars.Contains(At(position + 1)) ? 2 : 1;
                }
                return input[start..position];
            }

            // retail: r_OutsideInfoBlock
            private Node ReadOutsideInfo()
            {
                var start = position + 2;
                var end = input.IndexOf("}}", start, StringComparison.Ordinal);
                position = end < 0 ? input.Length : end + 2;
                return new Node { Type = NodeType.OutsideInfo, Text = input[start..(end < 0 ? input.Length : end)] };
            }

            // "{one[1]|many}". retail: r_ChoiceBlockBegin, r_Flags and r_ChoiceBlockEnd
            private Node ReadChoiceBlock(int id)
            {
                var choices = new List<Node>();
                do
                {
                    position++;
                    var choice = new Node { Type = NodeType.Text, Text = ReadText(inChoice: true) };
                    if (choice.Text.Length == 0)
                        return null;
                    if (IsFlagsBlock(position, out var end))
                    {
                        choice.Flags = input[(position + 1)..(end - 1)].Replace(" ", string.Empty);
                        position = SkipBlanks(end);
                    }
                    choices.Add(choice);
                }
                while (At(position) == '|');

                if (At(position) != '}' || choices.FindAll(choice => choice.Flags.Length == 0).Count > 1)
                    return null;
                position++;
                return new Node { Type = NodeType.ChoiceBlock, Id = id, Choices = choices };
            }

            // The value's own flags are cut off its text: "Drudge[m]". retail: r_Var
            private Node ReadVariable(int id, bool forceCapital)
            {
                var start = position + 1;
                var end = input.IndexOf(VariableMark, start);
                if (end < 0)
                    end = input.Length;
                position = Math.Min(end + 1, input.Length);

                var value = input[start..end];
                var node = new Node { Type = NodeType.Variable, Id = id, ForceCapital = forceCapital, Text = value };

                var flagsStart = IndexOfUnescaped(value, '[');
                if (flagsStart < 0)
                {
                    if (value.Length == 0)
                        node.Flags = "b";
                    if (IsInteger(value) && IsNumberSingular(ToInt(value), language))
                        node.Flags = "1" + node.Flags;
                    return node;
                }

                node.Text = value[..flagsStart].TrimEnd(Whitespace);
                var flagsEnd = IndexOfUnescaped(value, ']');
                if (flagsEnd < flagsStart || value.AsSpan(flagsEnd + 1).Trim(" \t").Length > 0)
                    return null;

                var flags = new StringBuilder();
                foreach (var c in value[(flagsStart + 1)..flagsEnd])
                {
                    if (c == 'M')
                        flags.Append(Letters(language?.MalePlayerLetters, "mn")).Append(c);
                    else if (c == 'F')
                        flags.Append(Letters(language?.FemalePlayerLetters, "fn")).Append(c);
                    else if (c != ' ')
                        flags.Append(c);
                }
                node.Flags = flags.ToString();
                return node;
            }

            // An empty value counts as zero, as it does for wcstol
            private static bool IsInteger(string value)
            {
                var digits = value.TrimStart(Whitespace);
                if (digits.Length > 0 && digits[0] is '-' or '+')
                    digits = digits[1..];
                return value.Length == 0 || (digits.Length > 0 && digits.AsSpan().IndexOfAnyExceptInRange('0', '9') < 0);
            }

            private static int ToInt(string value) =>
                value.Length == 0 ? 0 : (int)Math.Clamp(double.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture), int.MinValue, int.MaxValue);
        }
    }
}
