using System;

namespace Mag_ACClient.Tui.Drawing
{
    /// <summary>
    /// One character of the screen.
    /// </summary>
    internal readonly record struct Cell(char Symbol, Style Style)
    {
        public static Cell Blank => new Cell(' ', Style.Plain);
    }
}
