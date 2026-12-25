using System;
using System.Globalization;

namespace Mag_ACClient.Core.LootProfiles
{
    /// <summary>
    /// Reads a loot profile's text line by line.
    /// </summary>
    internal sealed class ProfileText
    {
        private readonly string text;
        private int position;

        public ProfileText(string text)
        {
            this.text = text;
        }

        /// <summary>
        /// The number of the line that was read last, from 1.
        /// </summary>
        public int LineNumber { get; private set; }

        public bool IsAtEnd => position >= text.Length;

        /// <exception cref="FormatException">The text is over.</exception>
        public string ReadLine()
        {
            if (IsAtEnd)
                throw new FormatException("the file ends too early");

            var end = text.IndexOf('\n', position);
            var line = end < 0 ? text.Substring(position) : text.Substring(position, end - position);

            position = end < 0 ? text.Length : end + 1;
            LineNumber++;
            return line.TrimEnd('\r');
        }

        public int ReadInt()
        {
            var line = ReadLine();
            return int.TryParse(line, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : throw new FormatException($"'{line}' isn't a whole number");
        }

        /// <summary>
        /// A number with a point or, from a computer that writes them so, a comma.
        /// </summary>
        public double ReadDouble()
        {
            var line = ReadLine();

            return double.TryParse(line.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                ? number
                : throw new FormatException($"'{line}' isn't a number");
        }

        /// <summary>
        /// Passes over so many characters, whole lines among them.
        /// </summary>
        public void Skip(int length)
        {
            var end = Math.Min(text.Length, position + Math.Max(0, length));

            for (; position < end; position++)
            {
                if (text[position] == '\n')
                    LineNumber++;
            }
        }
    }
}
