using System;
using System.Collections.Generic;
using System.Globalization;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using Mag_ACClient.Assets;
using StringInfo = ACE.DatLoader.Entity.StringInfo;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// The texts of the dat's string tables, with their variables filled in by name.
    /// retail: StringInfo, StringTable::GetString and StringInfoDataHelper
    /// </summary>
    public static class StringTableText
    {
        // A text written out in the StringInfo itself, in place of a table's
        private const byte EnglishToken = 2;

        private const ushort LanguageBase = 0xFFFF;

        private sealed class Table
        {
            public StringTable Source;
            public readonly Dictionary<uint, StringTableData> Strings = new Dictionary<uint, StringTableData>();
            // Texts given no variables, which never change
            public readonly Dictionary<uint, string> Rendered = new Dictionary<uint, string>();
        }

        private static readonly Dictionary<uint, Table> Tables = new Dictionary<uint, Table>();

        private static LanguageInfo Language =>
            DatManager.LanguageDat != null && DatManager.LanguageDat.AllFiles.ContainsKey(DatIds.LanguageInfo)
                ? DatManager.LanguageDat.ReadFromDat<LanguageInfo>(DatIds.LanguageInfo)
                : null;

        /// <summary>
        /// A value is a whole number, a (double Value, int Decimals) pair, another StringInfo, or else a text.
        /// </summary>
        public static StringInfo Create(uint tableId, uint stringId, params (string Name, object Value)[] variables)
        {
            var info = new StringInfo { TableId = tableId, StringId = stringId };
            foreach (var (name, value) in variables)
            {
                var data = value switch
                {
                    int or long => new StringInfoData { Type = 4, IntValue = unchecked((ulong)Convert.ToInt64(value, CultureInfo.InvariantCulture)) },
                    uint or ulong => new StringInfoData { Type = 6, IntValue = Convert.ToUInt64(value, CultureInfo.InvariantCulture) },
                    ValueTuple<double, int> number => new StringInfoData { Type = 2, DoubleValue = number.Item1, Precision = (ushort)number.Item2 },
                    StringInfo inner => new StringInfoData { Type = 1, StringValue = inner },
                    _ => new StringInfoData
                    {
                        Type = 1,
                        StringValue = new StringInfo { m_strToken = StringInfo.LiteralToken, Text = StringTableMetaLanguage.Escape(value?.ToString() ?? string.Empty) }
                    }
                };
                data.VarId = SpellTable.ComputeHash(name);
                info.Variables[data.VarId] = data;
            }
            return info;
        }

        /// <summary>
        /// The text to show. When the string, or a value for one of its variables, is missing, that is an error text, as in retail.
        /// retail: StringInfo::GetString
        /// </summary>
        public static string Get(StringInfo info)
        {
            var isPlain = info.Variables.Count == 0 && info.m_strToken is not (StringInfo.LiteralToken or EnglishToken) && FindString(info.TableId, info.StringId) != null;
            if (isPlain && Tables[info.TableId].Rendered.TryGetValue(info.StringId, out var text))
                return text;

            if (TryRender(info, false, out text))
                text = StringTableMetaLanguage.Unescape(text);
            if (isPlain)
                Tables[info.TableId].Rendered[info.StringId] = text;
            return text;
        }

        // retail: StringInfo::IsValid
        public static bool IsValid(StringInfo info)
        {
            if (info.m_strToken == StringInfo.LiteralToken)
                return true;
            if (info.StringId == 0 || info.TableId == 0)
                return false;
            if (info.m_strToken == EnglishToken)
                return true;
            if (FindString(info.TableId, info.StringId) == null)
                return false;

            foreach (var variable in info.Variables.Values)
                if (variable.Type == 1 && !IsValid(variable.StringValue))
                    return false;
            return true;
        }

        // retail: StringInfo::InqStringInternal
        private static bool TryRender(StringInfo info, bool keepFlags, out string text)
        {
            bool rendered;
            if (info.m_strToken == StringInfo.LiteralToken)
            {
                text = info.Text ?? string.Empty;
                rendered = true;
            }
            else if (info.m_strToken == EnglishToken)
            {
                text = info.Strings?[1] ?? string.Empty;
                rendered = true;
            }
            else
            {
                text = $"<string table error; token: 0x{info.StringId:X8} tableDID: 0x{info.TableId:X8}>";
                rendered = TryRenderTableString(info, ref text);
            }

            if (!keepFlags)
                text = StringTableMetaLanguage.StripFlags(text);
            return rendered;
        }

        // retail: StringTable::GetString
        private static bool TryRenderTableString(StringInfo info, ref string text)
        {
            var data = FindString(info.TableId, info.StringId);
            if (data != null && data.TableId != 0)
                data = FindString(data.TableId, info.StringId);
            if (data == null)
                return false;

            var values = new List<string>(data.Variables.Count);
            foreach (var id in data.Variables)
            {
                if (!info.Variables.TryGetValue(id, out var variable))
                    return false;
                values.Add(ToText(variable));
            }
            return StringTableMetaLanguage.Render(data.Strings, values, data.VarNames, Language, ref text);
        }

        private static StringTableData FindString(uint tableId, uint stringId)
        {
            if (tableId == 0 || stringId == 0 || DatManager.LanguageDat == null || !DatManager.LanguageDat.AllFiles.ContainsKey(tableId))
                return null;

            // A patch replaces the table that was read
            var source = DatManager.LanguageDat.ReadFromDat<StringTable>(tableId);
            if (!Tables.TryGetValue(tableId, out var table) || table.Source != source)
            {
                table = new Table { Source = source };
                foreach (var data in source.StringTableData)
                    table.Strings[data.Id] = data;
                Tables[tableId] = table;
            }
            return table.Strings.GetValueOrDefault(stringId);
        }

        private static string ToText(StringInfoData variable)
        {
            switch (variable.Type)
            {
                case 1:
                    TryRender(variable.StringValue, true, out var text);
                    return text;
                case 2:
                    return NumberToText(variable.DoubleValue, variable.Precision, true, LanguageBase, Language);
                case 3:
                    return NumberToText(variable.DoubleValue, variable.Precision, variable.Grouping, variable.Base, Language);
                case 4:
                    return NumberToText(unchecked((long)variable.IntValue), 0, true, LanguageBase, Language);
                case 5:
                    return NumberToText(unchecked((long)variable.IntValue), 0, variable.Grouping, variable.Base, Language);
                case 6:
                    return NumberToText(variable.IntValue, 0, true, LanguageBase, Language);
                case 7:
                    return NumberToText(variable.IntValue, 0, variable.Grouping, variable.Base, Language);
                default:
                    return string.Empty;
            }
        }

        /// <summary>
        /// Writes a number by the language's rules: its digits, separators and negative form. Empty when they can't write it.
        /// retail: StringInfoDataHelper::NumToString
        /// </summary>
        public static string NumberToText(double value, int decimals, bool grouping, ushort numberBase, LanguageInfo language)
        {
            if (language == null)
                return value.ToString((grouping ? "N" : "F") + decimals, CultureInfo.InvariantCulture);

            if (numberBase == LanguageBase)
                numberBase = (ushort)language.Base;
            if (numberBase <= 1 || decimals > 20 || language.Numerals.Count < numberBase)
                return string.Empty;

            const int MaxLength = 62;

            var text = new List<char>(); // last character first
            var remaining = Math.Abs(value);
            var place = -decimals;
            var placeValue = Math.Pow(numberBase, place);
            // Retail leaves out what the last digit is rounded up by, and drops the leading digit: 9.6 comes out as 0
            var size = Math.Max(1.0, remaining + 0.5 * placeValue);
            var digits = 0;

            void AddSeparator(List<char> separator)
            {
                for (var i = separator.Count - 1; i >= 0; i--)
                    text.Add(separator[i]);
            }

            while (true)
            {
                var digit = (ulong)(Math.Pow(numberBase, -place) * remaining + 0.5) % numberBase;
                text.Add(language.Numerals[(int)digit]);
                place++;
                digits++;
                remaining -= digit * placeValue;
                placeValue *= numberBase;

                if (placeValue > size && (!language.LeadingZero || digits >= language.NumDecimalDigits))
                    break;
                if (text.Count >= MaxLength)
                    return string.Empty;

                if (place == 0)
                    AddSeparator(language.DecimalSeperator);
                else if (grouping && place > 0 && language.GroupingSize > 0 && place % language.GroupingSize == 0)
                    AddSeparator(language.GroupingSeperator);
            }

            text.Reverse();
            var written = string.Concat(text);
            if (value < 0)
                return string.Concat(language.NegativeNumberFormat).Replace("%s", written);
            return numberBase == 16 ? "0x" + written : written;
        }
    }
}
