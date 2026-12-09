using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Threading;

using ACE.Entity.Enum;
using ACE.Networking.Client;
using ACE.Networking.Client.Messages;
using ACE.Networking.Common.GameAction;
using ACE.Networking.Common.GameEvent;
using ACE.Networking.Common.GameMessages;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// The character's trade with another player: who it is with, what each side offers, and who has accepted.
    /// The server says all of it, and the client keeps it because accepting sends the whole trade back for the server to check against its own.
    /// It is what the retail client's trade holds, which isn't always what its trade window shows.
    /// Opening a trade, offering items and declining aren't here yet.
    /// retail: ClientTradeSystem, Trade
    /// </summary>
    public sealed class Trade
    {
        // What a trade's status is once the server has registered it. retail: Trade::Register
        private const uint RegisteredStatus = 2;

        // The most items one side's list takes. retail: Trade::AddItem
        private const int MaxItems = 0x1A0A;

        private readonly ClientSession session;
        private readonly Lock gate = new Lock();
        private readonly List<uint> ownItems = new List<uint>();
        private readonly List<uint> partnerItems = new List<uint>();

        private uint partnerId;
        private double stamp;
        private bool isInitiator;
        private bool accepted;
        private bool partnerAccepted;

        internal Trade(ClientSession session)
        {
            this.session = session;
        }

        /// <summary>
        /// Who the character is trading with, or 0 when no trade is open.
        /// </summary>
        public uint PartnerId
        {
            get
            {
                lock (gate)
                    return partnerId;
            }
        }

        public bool IsOpen => PartnerId != 0;

        /// <summary>
        /// Whether the character has accepted what is offered.
        /// </summary>
        public bool HasAccepted
        {
            get
            {
                lock (gate)
                    return accepted;
            }
        }

        public bool PartnerHasAccepted
        {
            get
            {
                lock (gate)
                    return partnerAccepted;
            }
        }

        /// <summary>
        /// What the character offers, in the order of the trade's list.
        /// </summary>
        public uint[] GetOwnItems()
        {
            lock (gate)
                return ownItems.ToArray();
        }

        public uint[] GetPartnerItems()
        {
            lock (gate)
                return partnerItems.ToArray();
        }

        /// <summary>
        /// Accepts what the two sides offer, and returns whether there was a trade to accept.
        /// The trade goes through when both have accepted, and the server says so.
        /// The retail client's trade window first compares its own lists with the trade's, and tells the server when they differ.
        /// This client has the one pair of lists.
        /// retail: gmSecureTradeUI::AcceptTheTrade, ClientTradeSystem::AcceptTrade
        /// </summary>
        public bool Accept()
        {
            byte[] arguments;

            lock (gate)
            {
                if (partnerId == 0 || session.State != ClientSessionState.InWorld)
                    return false;

                // The client takes itself to have accepted before the server says so.
                accepted = true;
                arguments = TradeMessages.Accept(partnerId, stamp, RegisteredStatus, isInitiator, accepted, partnerAccepted, ownItems, partnerItems);
            }

            session.SendGameAction(GameActionType.AcceptTrade, arguments);
            return true;
        }

        /// <summary>
        /// Takes the server's word on the trade.
        /// </summary>
        internal void Process(InboundMessage message)
        {
            // The opcode, the character, the event's number, then which event it is.
            var data = message.Data.Span;
            if (message.Opcode != (uint)GameMessageOpcode.GameEvent || data.Length < 16 ||
                !TradeUpdate.IsTradeUpdate((GameEventType)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(12))) ||
                !TradeUpdate.TryParse(data, out var update))
                return;

            var playerId = session.CharacterId;

            lock (gate)
            {
                switch (update.Kind)
                {
                    // What was offered and accepted is left as it was: a trade that closed has already cleared it.
                    // retail: ClientTradeSystem::Handle_Trade__Recv_RegisterTrade, Trade::Register
                    case TradeUpdateKind.Registered:
                        partnerId = update.PartnerId;
                        isInitiator = update.InitiatorId == playerId;

                        if (partnerId != 0)
                            stamp = update.Stamp;

                        break;

                    // retail: ClientTradeSystem::Handle_Trade__Recv_CloseTrade
                    case TradeUpdateKind.Closed:
                        Clear();
                        partnerId = 0;
                        break;

                    // retail: ClientTradeSystem::Handle_Trade__Recv_AddToTrade, Trade::AddItem
                    case TradeUpdateKind.ItemAdded:
                        if (update.Side == TradeSide.Self)
                            Add(ownItems, partnerItems, update.ItemId, update.Position);
                        else if (update.Side == TradeSide.Partner)
                            Add(partnerItems, ownItems, update.ItemId, update.Position);

                        break;

                    // retail: ClientTradeSystem::Handle_Trade__Recv_RemoveFromTrade
                    case TradeUpdateKind.ItemRemoved:
                        if (update.Side == TradeSide.Self)
                            ownItems.Remove(update.ItemId);
                        else if (update.Side == TradeSide.Partner)
                            partnerItems.Remove(update.ItemId);

                        break;

                    // retail: ClientTradeSystem::Handle_Trade__Recv_AcceptTrade
                    case TradeUpdateKind.Accepted:
                        if (update.SourceId == 0)
                            accepted = false;
                        else if (update.SourceId == playerId)
                            accepted = true;
                        else
                            partnerAccepted = true;

                        break;

                    // retail: ClientTradeSystem::Handle_Trade__Recv_DeclineTrade
                    case TradeUpdateKind.Declined:
                        if (update.SourceId == playerId)
                            accepted = false;
                        else
                            partnerAccepted = false;

                        break;

                    // retail: ClientTradeSystem::Handle_Trade__Recv_ResetTrade, Trade::Reset
                    case TradeUpdateKind.Reset:
                        Clear();
                        break;

                    // retail: ClientTradeSystem::Handle_Trade__Recv_TradeFailure
                    case TradeUpdateKind.ItemFailed:
                        ownItems.Remove(update.ItemId);
                        break;

                    // Nothing the trade holds changes: in the retail client only the trade window empties.
                    // retail: ClientTradeSystem::Handle_Trade__Recv_ClearTradeAcceptance
                    case TradeUpdateKind.AcceptanceCleared:
                        break;
                }
            }
        }

        /// <summary>
        /// Forgets the trade of a stay in the world that is over.
        /// retail: ClientTradeSystem::OnEndCharacterSession
        /// </summary>
        internal void Reset()
        {
            lock (gate)
            {
                Clear();
                partnerId = 0;
                stamp = 0;
                isInitiator = false;
            }
        }

        /// <summary>
        /// retail: Trade::Reset
        /// </summary>
        private void Clear()
        {
            ownItems.Clear();
            partnerItems.Clear();
            accepted = false;
            partnerAccepted = false;
        }

        /// <summary>
        /// Puts an item in one side's list, unless it is in either list already.
        /// retail: Trade::AddItem, PackableList&lt;ContentProfile&gt;::InsertPos
        /// </summary>
        private static void Add(List<uint> list, List<uint> other, uint item, uint position)
        {
            if (item == 0 || other.Contains(item) || list.Contains(item) || list.Count >= MaxItems)
                return;

            // A position past the end is the end.
            list.Insert((int)Math.Min(position, (uint)list.Count), item);
        }
    }
}
