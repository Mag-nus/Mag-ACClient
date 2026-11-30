using System;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// A run of colors in an object's palette that is taken from another palette.
    /// </summary>
    /// <param name="Offset">The first color replaced.</param>
    /// <param name="Length">How many colors are replaced.</param>
    public readonly record struct SubPaletteChange(uint PaletteId, int Offset, int Length);
}
