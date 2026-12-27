using System;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// A change to the character's trade with another player.
    /// Nine game events say it, and one of the server's numbered errors says that a trade went through.
    /// A tenth, OpenTrade, only shows the retail client's trade window, and isn't read.
    /// retail: the CM_Trade::DispatchUI_Recv functions
    /// </summary>
    public sealed class TradeUpdate
    {
        private TradeUpdate()
        {
        }

        public TradeUpdateKind Kind { get; private set; }

        /// <summary>
        /// Who asked for the trade.
        /// </summary>
        public uint InitiatorId { get; private set; }

        /// <summary>
        /// Who the character trades with.
        /// </summary>
        public uint PartnerId { get; private set; }

        /// <summary>
        /// The server's stamp for the trade, which the client sends back when it accepts.
        /// </summary>
        public double Stamp { get; private set; }

        /// <summary>
        /// Who accepted, declined or reset, or 0.
        /// </summary>
        public uint SourceId { get; private set; }

        public uint ItemId { get; private set; }

        /// <summary>
        /// Whose offer the item is in: the character's own, or its partner's.
        /// </summary>
        public TradeSide Side { get; private set; }

        public uint Position { get; private set; }

        /// <summary>
        /// One of the server's numbered errors.
        /// </summary>
        public WeenieError Reason { get; private set; }

        /// <summary>
        /// Reads a message as any of the nine events, or as the word that a trade went through.
        /// False when it is none of them, or can't be read.
        /// </summary>
        public static bool TryRead(ArrivedMessage message, out TradeUpdate update)
        {
            update = null;

            switch (message.EventType())
            {
                // The stamp is a floating point number, which the library's definition has as a whole one of the same bits.
                // retail: CM_Trade::DispatchUI_Recv_RegisterTrade
                case GameEventType.RegisterTrade:
                    if (message.TryReadEvent(out GameEventRegisterTrade registered))
                    {
                        update = new TradeUpdate
                        {
                            Kind = TradeUpdateKind.Registered,
                            InitiatorId = registered.InitiatorId,
                            PartnerId = registered.PartnerId,
                            Stamp = BitConverter.Int64BitsToDouble(registered.Stamp),
                        };
                    }

                    break;

                // Why a trade closed has an enum of its own in ACE, with the numbers of the errors.
                case GameEventType.CloseTrade:
                    if (message.TryReadEvent(out GameEventCloseTrade closed))
                        update = new TradeUpdate { Kind = TradeUpdateKind.Closed, Reason = (WeenieError)closed.Reason };

                    break;

                case GameEventType.AddToTrade:
                    if (message.TryReadEvent(out GameEventAddToTrade added))
                        update = new TradeUpdate { Kind = TradeUpdateKind.ItemAdded, ItemId = added.ObjectId, Side = added.Side, Position = added.Slot };

                    break;

                case GameEventType.RemoveFromTrade:
                    if (message.TryReadEvent(out GameEventRemoveFromTrade removed))
                        update = new TradeUpdate { Kind = TradeUpdateKind.ItemRemoved, ItemId = removed.ObjectId, Side = removed.Side };

                    break;

                case GameEventType.AcceptTrade:
                    if (message.TryReadEvent(out GameEventAcceptTrade accepted))
                        update = new TradeUpdate { Kind = TradeUpdateKind.Accepted, SourceId = accepted.WhoId };

                    break;

                case GameEventType.DeclineTrade:
                    if (message.TryReadEvent(out GameEventDeclineTrade declined))
                        update = new TradeUpdate { Kind = TradeUpdateKind.Declined, SourceId = declined.WhoId };

                    break;

                case GameEventType.ResetTrade:
                    if (message.TryReadEvent(out GameEventResetTrade reset))
                        update = new TradeUpdate { Kind = TradeUpdateKind.Reset, SourceId = reset.WhoId };

                    break;

                case GameEventType.TradeFailure:
                    if (message.TryReadEvent(out GameEventTradeFailure failed))
                        update = new TradeUpdate { Kind = TradeUpdateKind.ItemFailed, ItemId = failed.ObjectId, Reason = failed.Reason };

                    break;

                case GameEventType.ClearTradeAcceptance:
                    update = new TradeUpdate { Kind = TradeUpdateKind.AcceptanceCleared };
                    break;

                case GameEventType.WeenieError:
                    if (message.TryReadEvent(out GameEventWeenieError error) && error.Error == WeenieError.TradeComplete)
                        update = new TradeUpdate { Kind = TradeUpdateKind.Completed };

                    break;
            }

            return update != null;
        }
    }
}
