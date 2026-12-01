using System;

namespace Mag_ACClient.Tui.Drawing
{
    /// <summary>
    /// The sixteen colors every terminal has, and the terminal's own default.
    /// The numbers after <see cref="Default"/> are the terminal's: 0 to 7 the plain ones, 8 to 15 the bright ones.
    /// </summary>
    internal enum Color
    {
        Default = -1,
        Black = 0,
        Red = 1,
        Green = 2,
        Yellow = 3,
        Blue = 4,
        Magenta = 5,
        Cyan = 6,
        Gray = 7,
        DarkGray = 8,
        LightRed = 9,
        LightGreen = 10,
        LightYellow = 11,
        LightBlue = 12,
        LightMagenta = 13,
        LightCyan = 14,
        White = 15,
    }
}
