using System;
using System.Collections.Generic;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// The arguments of the game actions a client trades with.
    /// </summary>
    public static class TradeMessages
    {
        /// <summary>
        /// For <c>AcceptTrade</c>: the whole trade as the client has it, which is how the server can tell that the two agree on what is offered.
        /// retail: CM_Trade::Event_AcceptTrade, Trade::Pack
        /// </summary>
        /// <param name="stamp">The stamp the server gave the trade when it opened.</param>
        /// <param name="status">retail's Trade::_status: 2 once a trade has been registered.</param>
        /// <param name="ownItems">What the character offers, in the order of its list.</param>
        public static byte[] Accept(uint partnerId, double stamp, uint status, bool isInitiator, bool accepted, bool partnerAccepted,
            IReadOnlyList<uint> ownItems, IReadOnlyList<uint> partnerItems)
        {
            var arguments = new byte[28 + 4 + 8 * ownItems.Count + 4 + 8 * partnerItems.Count];
            var writer = new MessageWriter(arguments);
            writer.WriteUInt32(partnerId);
            writer.WriteDouble(stamp);
            writer.WriteUInt32(status);
            writer.WriteUInt32(isInitiator ? 1u : 0u);
            writer.WriteUInt32(accepted ? 1u : 0u);
            writer.WriteUInt32(partnerAccepted ? 1u : 0u);
            WriteItems(ref writer, ownItems);
            WriteItems(ref writer, partnerItems);

            return arguments;
        }

        /// <summary>
        /// retail: PackableList&lt;ContentProfile&gt;::Pack
        /// </summary>
        private static void WriteItems(ref MessageWriter writer, IReadOnlyList<uint> items)
        {
            writer.WriteUInt32((uint)items.Count);

            foreach (var item in items)
            {
                writer.WriteUInt32(item);

                // The item's container properties, which the client leaves at 0. retail: ContentProfile::ContentProfile
                writer.WriteUInt32(0);
            }
        }
    }
}
