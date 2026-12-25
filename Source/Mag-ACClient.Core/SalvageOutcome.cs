using System;
using System.Collections.Generic;

using ACE.Networking.Common.Messages.GameEvents;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What came of breaking things down into salvage.
    /// </summary>
    /// <param name="Reports">What the server says was made, one for each skill it went by. There can be some without the whole being a success.</param>
    public readonly record struct SalvageOutcome(UseResult Result, IReadOnlyList<GameEventSalvageOperationsResult> Reports);
}
