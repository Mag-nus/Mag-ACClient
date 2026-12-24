using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What came of a request to move an item.
    /// </summary>
    public enum InventoryOutcome
    {
        /// <summary>
        /// The server moved the item, took it away, or changed how many are in its stack.
        /// </summary>
        Moved,

        /// <summary>
        /// The server didn't move it, and <see cref="InventoryResult.Error"/> says why.
        /// </summary>
        Refused,

        /// <summary>
        /// Nothing was sent, because an earlier request hasn't been answered.
        /// The retail client says "You can only move or use one item at a time".
        /// </summary>
        Busy,

        /// <summary>
        /// Nothing was sent, because the retail client wouldn't ask the server for this, and <see cref="EquipResult.Message"/> says why where retail does.
        /// </summary>
        Declined,
    }
}
