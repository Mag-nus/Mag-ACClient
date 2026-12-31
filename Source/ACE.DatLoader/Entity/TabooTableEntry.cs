using System.Collections.Generic;
using System.IO;

namespace ACE.DatLoader.Entity
{
    /// <summary>
    /// The banned patterns of one audience, by category.
    /// </summary>
    public class TabooTableEntry : IUnpackable, IPackable
    {
        public byte BucketSizeIndex { get; set; }

        /// <summary>
        /// All patterns are lower case<para />
        /// Patterns are expected in the following format: [*]word[*]<para />
        /// The asterisk is optional. They can be used to forbid strings that contain a pattern, require the pattern to be the whole word, or require the word to either start/end with the pattern.
        /// </summary>
        public Dictionary<uint, List<string>> BannedPatterns { get; set; } = new Dictionary<uint, List<string>>();

        public void Unpack(BinaryReader reader)
        {
            BucketSizeIndex = reader.ReadByte();

            var categories = reader.ReadCompressedUInt32();
            for (var i = 0; i < categories; i++)
            {
                var category = reader.ReadUInt32();
                var patterns = new List<string>();

                var count = reader.ReadUInt32();
                for (var j = 0; j < count; j++)
                    patterns.Add(reader.ReadPString(1));

                BannedPatterns.Add(category, patterns);
            }
        }

        public void Pack(BinaryWriter writer)
        {
            writer.Write(BucketSizeIndex);

            writer.WriteCompressedUInt32((uint)BannedPatterns.Count);
            foreach (var category in BannedPatterns)
            {
                writer.Write(category.Key);

                writer.Write((uint)category.Value.Count);
                foreach (var pattern in category.Value)
                    writer.WritePString(pattern, 1);
            }
        }

        /// <summary>
        /// Whether one of the input's words is banned. The first category with a matching pattern decides; category 0 decides nothing,
        /// and only categories 1 to 4 ban.
        /// retail: TabooTable::CheckCensors
        /// </summary>
        public bool ContainsBadWord(string input)
        {
            foreach (var word in input.ToLower().Split(' '))
            {
                foreach (var category in BannedPatterns)
                {
                    if (category.Key == 0 || !category.Value.Exists(pattern => Matches(word, pattern)))
                        continue;

                    if (category.Key <= 4)
                        return true;

                    break;
                }
            }

            return false;
        }

        /// <summary>
        /// Whether a word matches a pattern in which * stands for any run of characters. After a mismatch, the search goes on behind the last *
        /// from the character reached, not from where that * began to match.
        /// retail: TabooTable::StringMatchesFilter
        /// </summary>
        private static bool Matches(string word, string pattern)
        {
            static char At(string s, int i) => i < s.Length ? s[i] : '\0';

            var f = At(pattern, 0);
            var c = At(word, 0);
            var patternIndex = 0;
            var wordIndex = 0;
            var star = -1;

            while (true)
            {
                if (f == '*')
                {
                    star = patternIndex;
                    f = At(pattern, ++patternIndex);

                    while (c != '\0' && c != f)
                        c = At(word, ++wordIndex);

                    if (c == '\0')
                        return f == '\0';

                    continue;
                }

                if (f == c)
                {
                    while (c != '\0')
                    {
                        f = At(pattern, ++patternIndex);
                        c = At(word, ++wordIndex);

                        if (f == '*' || f != c)
                            break;
                    }

                    if (f == '*')
                        continue;

                    if (f == c)
                        return true;
                }

                if (star == -1)
                    return false;

                patternIndex = star;
                f = '*';
            }
        }
    }
}
