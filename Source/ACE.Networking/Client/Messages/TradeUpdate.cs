using System;

using ACE.Entity.Enum;
using ACE.Networking.Common.GameEvent;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// A change to the character's trade with another player.
    /// Nine game events say it.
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
        public uint Reason { get; private set; }

        /// <summary>
        /// Whether a game event of this type is one of the nine.
        /// </summary>
        public static bool IsTradeUpdate(GameEventType type)
        {
            switch (type)
            {
                case GameEventType.RegisterTrade:
                case GameEventType.CloseTrade:
                case GameEventType.AddToTrade:
                case GameEventType.RemoveFromTrade:
                case GameEventType.AcceptTrade:
                case GameEventType.DeclineTrade:
                case GameEventType.ResetTrade:
                case GameEventType.TradeFailure:
                case GameEventType.ClearTradeAcceptance:
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Reads a whole message: the game event's opcode, the character's ID, the event's stamp and type, and the change.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out TradeUpdate update)
        {
            return TryParse(message, out update, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out TradeUpdate update, out int length)
        {
            var reader = new MessageReader(message);
            reader.Skip(12);

            var type = (GameEventType)reader.ReadUInt32();
            reader = GameEventReader.Open(message, type);

            update = new TradeUpdate();

            switch (type)
            {
                case GameEventType.RegisterTrade:
                    update.Kind = TradeUpdateKind.Registered;
                    update.InitiatorId = reader.ReadUInt32();
                    update.PartnerId = reader.ReadUInt32();
                    update.Stamp = reader.ReadDouble();
                    break;

                case GameEventType.CloseTrade:
                    update.Kind = TradeUpdateKind.Closed;
                    update.Reason = reader.ReadUInt32();
                    break;

                case GameEventType.AddToTrade:
                    update.Kind = TradeUpdateKind.ItemAdded;
                    update.ItemId = reader.ReadUInt32();
                    update.Side = (TradeSide)reader.ReadUInt32();
                    update.Position = reader.ReadUInt32();
                    break;

                case GameEventType.RemoveFromTrade:
                    update.Kind = TradeUpdateKind.ItemRemoved;
                    update.ItemId = reader.ReadUInt32();
                    update.Side = (TradeSide)reader.ReadUInt32();
                    break;

                case GameEventType.AcceptTrade:
                    update.Kind = TradeUpdateKind.Accepted;
                    update.SourceId = reader.ReadUInt32();
                    break;

                case GameEventType.DeclineTrade:
                    update.Kind = TradeUpdateKind.Declined;
                    update.SourceId = reader.ReadUInt32();
                    break;

                case GameEventType.ResetTrade:
                    update.Kind = TradeUpdateKind.Reset;
                    update.SourceId = reader.ReadUInt32();
                    break;

                case GameEventType.TradeFailure:
                    update.Kind = TradeUpdateKind.ItemFailed;
                    update.ItemId = reader.ReadUInt32();
                    update.Reason = reader.ReadUInt32();
                    break;

                case GameEventType.ClearTradeAcceptance:
                    update.Kind = TradeUpdateKind.AcceptanceCleared;
                    break;

                default:
                    reader.Fail();
                    break;
            }

            length = reader.Position;
            return !reader.Failed;
        }
    }
}
