using System;

using Mag_ACClient.Rendering;

namespace Mag_ACClient.Screens
{
    /// <summary>
    /// One line of the console's text.
    /// </summary>
    internal readonly record struct ConsoleLine(string Text, Color Color);
}
