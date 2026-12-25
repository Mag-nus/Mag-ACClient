using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What a <see cref="TradeUpdate"/> says has happened in the character's trade with another player.
    /// </summary>
    public enum TradeUpdateKind
    {
        /// <summary>A trade is open between <see cref="TradeUpdate.InitiatorId"/>, who asked for it, and <see cref="TradeUpdate.PartnerId"/>.</summary>
        Registered,

        /// <summary>The trade is over, for the reason in <see cref="TradeUpdate.Reason"/>.</summary>
        Closed,

        /// <summary><see cref="TradeUpdate.ItemId"/> is offered, on <see cref="TradeUpdate.Side"/>, at <see cref="TradeUpdate.Position"/> in that side's list.</summary>
        ItemAdded,

        /// <summary><see cref="TradeUpdate.ItemId"/> is no longer offered on <see cref="TradeUpdate.Side"/>.</summary>
        ItemRemoved,

        /// <summary><see cref="TradeUpdate.SourceId"/> accepts what is offered. With no source, the character's own acceptance is withdrawn.</summary>
        Accepted,

        /// <summary><see cref="TradeUpdate.SourceId"/> takes back its acceptance.</summary>
        Declined,

        /// <summary>Both sides' offers and acceptances are cleared, as after a trade that went through.</summary>
        Reset,

        /// <summary>The character can't offer <see cref="TradeUpdate.ItemId"/>, for the reason in <see cref="TradeUpdate.Reason"/>.</summary>
        ItemFailed,

        /// <summary>The trade the two had accepted didn't go through, and nothing is offered any more.</summary>
        AcceptanceCleared,

        /// <summary>The trade went through. A <see cref="Reset"/> follows, and the trade stays open.</summary>
        Completed,
    }
}
