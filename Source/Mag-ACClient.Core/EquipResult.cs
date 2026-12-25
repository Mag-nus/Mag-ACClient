using System;

using ACE.Entity.Enum;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What came of asking to wear or wield an item, to take one off, or to give one away.
    /// </summary>
    /// <param name="Error">The server's reason, if it refused.</param>
    /// <param name="Message">What the retail client tells the player when it won't ask the server, and otherwise null.</param>
    public readonly record struct EquipResult(InventoryOutcome Outcome, WeenieError Error, string Message)
    {
        /// <summary>
        /// Whether the player has been told already, by the server's own error or line of text, which needs showing once.
        /// </summary>
        public bool Reported { get; init; }

        internal static EquipResult Declined(string message)
        {
            return new EquipResult(InventoryOutcome.Declined, WeenieError.None, message);
        }

        internal static EquipResult From(InventoryResult result)
        {
            return new EquipResult(result.Outcome, result.Error, result.Message) { Reported = result.Reported };
        }
    }
}
