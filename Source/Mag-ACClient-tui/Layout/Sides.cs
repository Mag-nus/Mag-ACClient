using System;
using System.Text.Json.Serialization;

namespace Mag_ACClient.Tui.Layout
{
    /// <summary>
    /// A number of cells for each side of a window: its margin, or its padding.
    /// In the settings file it is one number for every side, or an object with top, right, bottom and left.
    /// </summary>
    [JsonConverter(typeof(SidesConverter))]
    internal readonly record struct Sides(int Top, int Right, int Bottom, int Left)
    {
        public static Sides All(int cells)
        {
            return new Sides(cells, cells, cells, cells);
        }
    }
}
