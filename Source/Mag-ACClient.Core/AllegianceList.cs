using System;
using System.Collections.Generic;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// A list that the server has written out in answer to a question about the allegiance.
    /// </summary>
    /// <param name="Lines">The lines below its heading. It is empty when the server refused.</param>
    public readonly record struct AllegianceList(UseResult Result, IReadOnlyList<string> Lines);
}
