using System;

namespace Mag_ACClient.Core.LootProfiles
{
    /// <summary>
    /// A color as loot profiles compare them: by its hue, and by how strong and how bright it is.
    /// </summary>
    /// <param name="Hue">From 0 to 360.</param>
    /// <param name="Saturation">From 0 to 1.</param>
    /// <param name="Brightness">From 0 to 1.</param>
    internal readonly record struct ItemColor(double Hue, double Saturation, double Brightness)
    {
        /// <param name="color">Red, green and blue from the third byte down.</param>
        public static ItemColor From(uint color)
        {
            var red = (double)(color >> 16 & 0xFF);
            var green = (double)(color >> 8 & 0xFF);
            var blue = (double)(color & 0xFF);
            var most = Math.Max(red, Math.Max(green, blue));
            var least = Math.Min(red, Math.Min(green, blue));
            var hue = 0.0;

            if (most > least)
            {
                if (most == red)
                    hue = (green - blue) / (most - least);
                else if (most == green)
                    hue = 2 + (blue - red) / (most - least);
                else
                    hue = 4 + (red - green) / (most - least);

                hue *= 60;

                if (hue < 0)
                    hue += 360;
            }

            return new ItemColor(hue, most == 0 ? 0 : 1 - least / most, most / 255);
        }

        public bool IsLike(ItemColor other, double mostHue, double mostRest)
        {
            var saturation = Saturation - other.Saturation;
            var brightness = Brightness - other.Brightness;

            return Math.Abs(Hue - other.Hue) <= mostHue && Math.Sqrt(saturation * saturation + brightness * brightness) <= mostRest;
        }
    }
}
