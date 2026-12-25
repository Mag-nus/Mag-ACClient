using System;

using ACE.Entity.Enum;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What came of a request to move an item.
    /// </summary>
    /// <param name="Error">The server's reason, if it refused.</param>
    public readonly record struct InventoryResult(InventoryOutcome Outcome, WeenieError Error, string Message = null)
    {
        /// <summary>
        /// Whether the player has been told already, by the server's own error or line of text, which needs showing once.
        /// </summary>
        public bool Reported { get; init; }
    }
}
