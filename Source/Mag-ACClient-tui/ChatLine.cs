using System;

using Mag_ACClient.Tui.Drawing;

namespace Mag_ACClient.Tui
{
    /// <summary>
    /// One line of the chat window: something heard, something the server said, or a line of the client's log.
    /// </summary>
    internal sealed record ChatLine(string Text, Color Color, ChatLineKind Kind);
}
