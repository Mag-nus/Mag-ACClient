using System;
using System.Collections.Generic;
using System.Text;

using ACE.DatLoader;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What the characters' titles are called, from the retail client's dat files.
    /// </summary>
    internal sealed class TitleNames
    {
        // The titles by their numbers, with the key of each in the language file's table.
        private const uint TitleTextEnum = 0x10000007;
        private const uint StringTableGroup = 4;
        private const uint TitleEnum = 0x10000006;
        private const uint EnumMapperGroup = 1;

        private readonly Lazy<Dictionary<uint, string>> names;

        /// <param name="portal">Asked when the names are first read, as a patched portal dat takes the old one's place.</param>
        /// <param name="languagePath">The language dat file, or null without it.</param>
        public TitleNames(Func<PortalDatDatabase> portal, string languagePath)
        {
            names = new Lazy<Dictionary<uint, string>>(() => Read(portal(), languagePath));
        }

        /// <summary>
        /// A title's name. Without the language file it is ACE's name for it, taken apart into words.
        /// </summary>
        /// <param name="names">Null without the dat files.</param>
        public static string GetName(TitleNames names, uint titleId)
        {
            if (names?.Find(titleId) is string name)
                return name;

            var known = ((CharacterTitle)titleId).ToString();
            var words = new StringBuilder(known.Length + 8);

            for (var i = 0; i < known.Length; i++)
            {
                if (i > 0 && char.IsUpper(known[i]) && !char.IsUpper(known[i - 1]))
                    words.Append(' ');

                words.Append(known[i]);
            }

            return words.ToString();
        }

        /// <summary>
        /// A title's name in the dat files, or null for one that they don't name.
        /// </summary>
        public string Find(uint titleId)
        {
            return names.Value.GetValueOrDefault(titleId);
        }

        private static Dictionary<uint, string> Read(PortalDatDatabase portal, string languagePath)
        {
            var found = new Dictionary<uint, string>();

            if (languagePath == null)
                return found;

            var texts = new Dictionary<uint, string>();

            var titleTable = portal.GetDidByEnum(TitleTextEnum, StringTableGroup);

            foreach (var entry in new LanguageDatDatabase(languagePath).ReadFromDat<StringTable>(titleTable).StringTableData)
            {
                if (entry.Strings.Count > 0)
                    texts.TryAdd(entry.Id, entry.Strings[0]);
            }

            foreach (var (titleId, key) in portal.ReadFromDat<EnumMapper>(portal.GetDidByEnum(TitleEnum, EnumMapperGroup)).IdToStringMap)
            {
                if (texts.TryGetValue(SpellTable.ComputeHash(key), out var text))
                    found[titleId] = text;
            }

            return found;
        }
    }
}
