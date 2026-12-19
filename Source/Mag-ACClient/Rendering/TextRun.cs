using System;

namespace Mag_ACClient.Rendering
{
    /// <summary>
    /// A piece of text that was drawn, and where: what a test reads a screen by.
    /// </summary>
    internal readonly record struct TextRun(string Text, float X, float Y, Color Color);
}
