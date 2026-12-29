using System;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// A piece of a help page's line, drawn in one style.
    /// </summary>
    public sealed record HelpRun(int X, int Width, string Text, bool Bold, string Link);
}
