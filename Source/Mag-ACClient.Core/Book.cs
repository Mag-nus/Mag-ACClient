using System;
using System.Collections.Generic;

using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// A book, a note or a sign, with the text of all its pages.
    /// </summary>
    /// <param name="Inscription">What its scribe called it, or empty.</param>
    /// <param name="ScribeName">Who inscribed it, or empty.</param>
    /// <param name="MaxPages">How many pages it can have.</param>
    public sealed record Book(uint Id, string Name, string Inscription, string ScribeName, int MaxPages, IReadOnlyList<PageData> Pages);
}
