using System;

using Mag_ACClient.Tui.Drawing;

namespace Mag_ACClient.Tui
{
    /// <summary>
    /// One row of a dashboard list.
    /// </summary>
    /// <param name="Id">The object the row is for, or 0 for a row of plain text.</param>
    /// <param name="Symbol">A letter for the kind of object, or a space for none.</param>
    /// <param name="Distance">How far away it is, in meters, for an object out in the world.</param>
    /// <param name="Indent">How deep it is in what holds it: 1 for something in a side pack.</param>
    /// <param name="CanPickUp">Whether it is something lying in the world that a character can take.</param>
    internal readonly record struct ObjectRow(uint Id, string Text, char Symbol, Color Color, float? Distance = null, int Indent = 0, bool CanPickUp = false)
    {
        public static ObjectRow Plain(string text, Color color = Color.Default)
        {
            return new ObjectRow(0, text, ' ', color);
        }
    }
}
