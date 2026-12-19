using System;

using Mag_ACClient.Rendering;

namespace Mag_ACClient.Ui
{
    /// <summary>
    /// The sizes of type the screens are written in.
    /// </summary>
    internal sealed class FontSet
    {
        /// <param name="scale">How many pixels one of the screens' units is.</param>
        public FontSet(float scale = 1)
        {
            var file = Font.ReadBuiltIn();

            Small = new Font(file, 15, scale);
            Normal = new Font(file, 18, scale);
            Large = new Font(file, 24, scale);
            Title = new Font(file, 34, scale);
        }

        public Font Small { get; }

        public Font Normal { get; }

        public Font Large { get; }

        public Font Title { get; }
    }
}
