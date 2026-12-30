using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// The character's trade with another player: opening one, what each side offers, and who has accepted.<para />
    /// The server says what is in it. The retail client keeps that twice: in its trade window, which is what is offered, and in the trade that it
    /// sends back when it accepts, for the server to check against its own. The two can differ, so both are kept here.<para />
    /// retail: gmSecureTradeUI, ClientTradeSystem, Trade
    /// </summary>
    public sealed class Trade
    {
        // What a trade's status is once the server has registered it. retail: Trade::Register
        private const uint RegisteredStatus = 2;

        // The most items one side's list takes. retail: Trade::AddItem
        private const int MaxItems = 0x1A0A;

        // How far the two may be apart, in meters. retail: gmSecureTradeUI::RecvNotice_RegisterTrade
        private const float Range = 5;

        /// <summary>
        /// Something asked of the server that it hasn't answered.
        /// </summary>
        private sealed class Request
        {
            public readonly TaskCompletionSource<UseResult> Answer = new TaskCompletionSource<UseResult>(TaskCreationOptions.RunContinuationsAsynchronously);

            /// <summary>
            /// What a change to the trade answers, or null when it is about something else.
            /// </summary>
            public Func<TradeUpdate, UseResult?> Read;

            public bool IsOpening;
        }

        private readonly ClientSession session;
        private readonly ObjectTable objects;
        private readonly ObjectRangeWatch range;
        private readonly Lock gate = new Lock();
        private readonly List<Request> pending = new List<Request>();

        private uint partnerId;

        // What is offered and accepted. retail: gmSecureTradeUI
        private readonly List<uint> ownItems = new List<uint>();
        private readonly List<uint> partnerItems = new List<uint>();
        private bool accepted;
        private bool partnerAccepted;

        // What goes out when the character accepts. retail: Trade
        private readonly List<uint> sentOwnItems = new List<uint>();
        private readonly List<uint> sentPartnerItems = new List<uint>();
        private bool sentAccepted;
        private bool sentPartnerAccepted;
        private double stamp;
        private bool isInitiator;

        // The line the server gave since something was offered, which is how it says what it won't take.
        private string line;

        private long version;

        /// <param name="world">The world with the client's physics, or null for a client without the dat files.</param>
        internal Trade(ClientSession session, ObjectTable objects, CharacterWorld world, TimeProvider timeProvider)
        {
            this.session = session;
            this.objects = objects;
            range = new ObjectRangeWatch(objects, world, timeProvider, OnOutOfReach);
        }

        /// <summary>
        /// Goes up whenever what is offered or accepted may have changed, for a view that draws it.
        /// </summary>
        public long Version => Interlocked.Read(ref version);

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
        /// Whether the character has accepted what is offered now. Any change to what either side offers takes both acceptances back.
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
        /// What the character offers, in the order of the trade's list. Something the server hasn't yet agreed to is in it.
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
        /// Offers something the character carries, and waits for the server's answer. A stack is offered whole.
        /// For a pack with things in it, those are offered and not the pack.
        /// retail: gmSecureTradeUI::DragItemAcceptable, gmSecureTradeUI::AddItem
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> OfferAsync(uint itemId, CancellationToken cancellationToken = default)
        {
            if (!IsOpen)
                return UseResult.Declined("no trade is open");

            if (!objects.TryGet(itemId, out var item))
                return UseResult.Declined("The client doesn't know of that object.");

            if (!PackRules.IsCarried(objects, item, session.CharacterId))
                return UseResult.Declined("You can only trade items you are carrying");

            var contents = objects.GetContents(itemId);
            var offered = contents.Count == 0 ? new List<KnownObject> { item } : contents.FindAll(inside => objects.GetContents(inside.Id).Count == 0);
            var answers = new List<(string Name, Task<UseResult> Answer)>();

            foreach (var one in offered)
            {
                lock (gate)
                {
                    if (ownItems.Contains(one.Id))
                        continue;

                    if (!pending.Exists(request => !request.IsOpening))
                        line = null;

                    // The retail client puts each at the top of its list, and shows it there before the server has answered.
                    ownItems.Insert(0, one.Id);
                }

                Interlocked.Increment(ref version);

                answers.Add((one.Name, AskAsync(new GameActionAddToTrade(one.Id, 0), new Request { Read = update => ReadOffer(update, one.Id) }, cancellationToken)));
            }

            if (answers.Count == 0)
                return UseResult.Declined(contents.Count == 0 ? $"The {item.Name} is offered already" : $"There is nothing in the {item.Name} to offer");

            await Task.WhenAll(answers.ConvertAll(one => one.Answer)).ConfigureAwait(false);

            foreach (var (name, answer) in answers)
            {
                var result = await answer.ConfigureAwait(false);

                if (!result.Succeeded)
                    return contents.Count == 0 || result.Message == null ? result : UseResult.Refused($"{name}: {result.Message}") with { Reported = result.Reported };
            }

            return UseResult.Done;
        }

        /// <summary>
        /// Accepts what the two sides offer. The trade goes through when both have accepted, and the server says so.
        /// Its button in the retail client's window is there once either side offers something.
        /// retail: gmSecureTradeUI::UpdateTradeButtonState, gmSecureTradeUI::AcceptTheTrade, ClientTradeSystem::AcceptTrade
        /// </summary>
        /// <returns>Why it wasn't accepted, or null.</returns>
        public string Accept()
        {
            TradeState trade;

            lock (gate)
            {
                if (partnerId == 0 || session.State != ClientSessionState.InWorld)
                    return "no trade is open";

                if (ownItems.Count + partnerItems.Count == 0)
                    return "nothing is offered";

                if (accepted)
                    return "the character has accepted already";

                // The client takes itself to have accepted before the server says so.
                accepted = true;

                if (ownItems.Count != sentOwnItems.Count || partnerItems.Count != sentPartnerItems.Count)
                {
                    // retail: ClientTradeSystem::NotifyServerThatTradeIsOutOfSync, Trade::Trade
                    trade = new TradeState(0, -1, 0, 0, false, false, [], []);
                }
                else
                {
                    sentAccepted = true;

                    // What the library calls the initiator's ID is whether the character is the initiator.
                    // Whether an item is a container is left at 0.
                    // retail: CM_Trade::Event_AcceptTrade, Trade::Pack, ContentProfile::ContentProfile
                    trade = new TradeState(partnerId, stamp, RegisteredStatus, isInitiator ? 1u : 0u, sentAccepted, sentPartnerAccepted, ToProfiles(sentOwnItems), ToProfiles(sentPartnerItems));
                }
            }

            session.SendAction(new GameActionAcceptTrade(trade));
            Interlocked.Increment(ref version);
            return null;
        }

        /// <summary>
        /// Takes the character's acceptance back, and waits for the server's answer.
        /// retail: gmSecureTradeUI::DeclineTheTrade, ClientTradeSystem::DeclineTrade
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> DeclineAsync(CancellationToken cancellationToken = default)
        {
            lock (gate)
            {
                if (partnerId == 0)
                    return UseResult.Declined("no trade is open");

                // The button that declines is the one that accepts, once it has been pressed.
                if (!accepted)
                    return UseResult.Declined("the character hasn't accepted the trade");

                accepted = false;
                sentAccepted = false;
            }

            Interlocked.Increment(ref version);
            var playerId = session.CharacterId;

            return await AskAsync(new GameActionDeclineTrade(), new Request { Read = update => update.Kind == TradeUpdateKind.Declined && update.SourceId == playerId ? UseResult.Done : null },
                cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Clears what both sides offer, and waits until the server has. The trade stays open.
        /// retail: ClientTradeSystem::ResetTrade
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> ClearAsync(CancellationToken cancellationToken = default)
        {
            if (!IsOpen)
                return UseResult.Declined("no trade is open");

            return await AskAsync(new GameActionResetTrade(), new Request { Read = update => update.Kind == TradeUpdateKind.Reset ? UseResult.Done : null },
                cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Closes the trade, and waits until the server has. When none is open nothing is sent.
        /// retail: gmSecureTradeUI::OnVisibilityChanged, ClientTradeSystem::CloseTradeNegotiations
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> CloseAsync(CancellationToken cancellationToken = default)
        {
            if (!IsOpen)
                return UseResult.Done;

            lock (gate)
            {
                range.Stop();
                ClearOffers();
            }

            Interlocked.Increment(ref version);

            return await AskAsync(new GameActionCloseTradeNegotiations(), new Request { Read = update => update.Kind == TradeUpdateKind.Closed ? UseResult.Done : null },
                cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Why the retail client wouldn't take an item dropped on a player, or null.
        /// Asking such a player for a trade, it asks the server.
        /// retail: ClientTradeSystem::AttemptToTradeItem
        /// </summary>
        public string WhyNotTradedTo(uint playerId)
        {
            var partner = PartnerId;
            return partner != 0 && partner != playerId ? "You are already trading with someone else." : null;
        }

        /// <summary>
        /// Asks to trade with a player, and waits until the trade is open. The server walks the character over if it isn't near.
        /// The other player isn't asked: the trade opens for both.
        /// <see cref="ItemUse.OpenTradeAsync"/> is what checks whether the character can, and calls this.
        /// retail: ClientTradeSystem::AttemptToOpenTradeNegotiations
        /// </summary>
        internal async Task<UseResult> OpenAsync(uint playerId, CancellationToken cancellationToken)
        {
            if (PartnerId == playerId)
                return UseResult.Done;

            var request = new Request
            {
                IsOpening = true,
                Read = update => update.Kind == TradeUpdateKind.Registered && update.PartnerId == playerId ? UseResult.Done : null,
            };

            return await AskAsync(new GameActionOpenTradeNegotiations(playerId), request, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Takes the server's word on the trade.
        /// </summary>
        internal void Process(ArrivedMessage message)
        {
            if (TradeUpdate.TryRead(message, out var update))
            {
                Take(update);
                Answer(request => request.Read(update));
            }
            else if (message.TryReadEvent(out GameEventWeenieError error))
            {
                // Why a trade doesn't open. ACE says TradeClosed after the word that the last trade closed, so it may come after the next is asked for.
                if (error.Error != WeenieError.TradeClosed)
                    Answer(request => request.IsOpening ? new UseResult(true, error.Error, null) { Reported = true } : null);
            }
            else if (message.TryReadEvent(out GameEventCommunicationTransientString said))
            {
                lock (gate)
                    line = said.Text;
            }
            else if ((GameMessageOpcode)message.Opcode == GameMessageOpcode.ObjectDelete && message.FirstField() is uint gone && gone != 0)
            {
                // retail: ACCWeenieObject::ObjectsInRange, which has something that isn't there out of range.
                OnOutOfReach(gone);
            }
        }

        /// <summary>
        /// Forgets the trade of a stay in the world that is over.
        /// retail: ClientTradeSystem::OnEndCharacterSession
        /// </summary>
        internal void Reset()
        {
            Request[] abandoned;

            lock (gate)
            {
                range.Stop();
                ClearOffers();
                ClearSent();
                partnerId = 0;
                stamp = 0;
                isInitiator = false;

                abandoned = pending.ToArray();
                pending.Clear();
            }

            Interlocked.Increment(ref version);

            foreach (var request in abandoned)
                request.Answer.TrySetCanceled();
        }

        private void Take(TradeUpdate update)
        {
            var playerId = session.CharacterId;

            lock (gate)
            {
                switch (update.Kind)
                {
                    // What was offered and accepted is left as it was: a trade that closed has already cleared it.
                    // retail: ClientTradeSystem::Handle_Trade__Recv_RegisterTrade, Trade::Register, gmSecureTradeUI::RecvNotice_RegisterTrade
                    case TradeUpdateKind.Registered:
                        partnerId = update.PartnerId;
                        isInitiator = update.InitiatorId == playerId;

                        if (partnerId != 0)
                        {
                            stamp = update.Stamp;
                            range.Start(partnerId, Range);
                        }

                        break;

                    // retail: ClientTradeSystem::Handle_Trade__Recv_CloseTrade, gmSecureTradeUI::RecvNotice_CloseTrade
                    case TradeUpdateKind.Closed:
                        range.Stop();
                        ClearOffers();
                        ClearSent();
                        partnerId = 0;
                        break;

                    // retail: ClientTradeSystem::Handle_Trade__Recv_AddToTrade, Trade::AddItem
                    // retail: gmSecureTradeUI::AddMyItem, gmSecureTradeUI::AddPartnerItem
                    case TradeUpdateKind.ItemAdded:
                        if (update.Side == TradeSide.Self)
                        {
                            AddSent(sentOwnItems, sentPartnerItems, update.ItemId, update.Position);
                            AddOffer(ownItems, update.ItemId, update.Position);
                        }
                        else if (update.Side == TradeSide.Partner)
                        {
                            AddSent(sentPartnerItems, sentOwnItems, update.ItemId, update.Position);
                            AddOffer(partnerItems, update.ItemId, update.Position);
                        }

                        break;

                    // retail: ClientTradeSystem::Handle_Trade__Recv_RemoveFromTrade
                    // retail: gmSecureTradeUI::RemoveAddedItem, gmSecureTradeUI::RemovePartnerItem
                    case TradeUpdateKind.ItemRemoved:
                        if (update.Side == TradeSide.Self)
                        {
                            sentOwnItems.Remove(update.ItemId);
                            RemoveOffer(ownItems, update.ItemId);
                        }
                        else if (update.Side == TradeSide.Partner)
                        {
                            sentPartnerItems.Remove(update.ItemId);
                            RemoveOffer(partnerItems, update.ItemId);
                        }

                        break;

                    // retail: ClientTradeSystem::Handle_Trade__Recv_TradeFailure, gmSecureTradeUI::RecvNotice_TradeFailure
                    case TradeUpdateKind.ItemFailed:
                        sentOwnItems.Remove(update.ItemId);
                        RemoveOffer(ownItems, update.ItemId);
                        break;

                    // retail: ClientTradeSystem::Handle_Trade__Recv_AcceptTrade, gmSecureTradeUI::RecvNotice_AcceptTrade
                    case TradeUpdateKind.Accepted:
                        if (update.SourceId == 0)
                            accepted = sentAccepted = false;
                        else if (update.SourceId == playerId)
                            accepted = sentAccepted = true;
                        else
                            partnerAccepted = sentPartnerAccepted = true;

                        break;

                    // retail: ClientTradeSystem::Handle_Trade__Recv_DeclineTrade, gmSecureTradeUI::RecvNotice_DeclineTrade
                    case TradeUpdateKind.Declined:
                        if (update.SourceId == playerId)
                            accepted = sentAccepted = false;
                        else
                            partnerAccepted = sentPartnerAccepted = false;

                        break;

                    // retail: ClientTradeSystem::Handle_Trade__Recv_ResetTrade, Trade::Reset, gmSecureTradeUI::RecvNotice_ResetTrade
                    case TradeUpdateKind.Reset:
                        ClearOffers();
                        ClearSent();
                        break;

                    // Only the window empties.
                    // retail: ClientTradeSystem::Handle_Trade__Recv_ClearTradeAcceptance, gmSecureTradeUI::RecvNotice_ClearTradeAcceptance
                    case TradeUpdateKind.AcceptanceCleared:
                        ClearOffers();
                        break;
                }
            }

            Interlocked.Increment(ref version);
        }

        /// <summary>
        /// What a change to the trade says about something the character has offered.
        /// </summary>
        private UseResult? ReadOffer(TradeUpdate update, uint itemId)
        {
            switch (update.Kind)
            {
                case TradeUpdateKind.ItemAdded when update.Side == TradeSide.Self && update.ItemId == itemId:
                    return UseResult.Done;

                case TradeUpdateKind.ItemFailed when update.ItemId == itemId:
                    lock (gate)
                    {
                        var said = line;
                        line = null;
                        var reported = said != null;

                        if (said == null && update.Reason == WeenieError.None)
                            said = "The server refused, and gave no reason";

                        return new UseResult(true, update.Reason, said) { Reported = reported };
                    }

                case TradeUpdateKind.Closed:
                    return UseResult.Refused("the trade was closed");

                default:
                    return null;
            }
        }

        /// <summary>
        /// Closes the trade when the two are too far apart.
        /// retail: gmSecureTradeUI::OnObjectRangeExit
        /// </summary>
        private void OnOutOfReach(uint playerId)
        {
            lock (gate)
            {
                if (partnerId != playerId || session.State != ClientSessionState.InWorld)
                    return;

                range.Stop();
                ClearOffers();
            }

            Interlocked.Increment(ref version);

            try
            {
                session.SendAction(new GameActionCloseTradeNegotiations());
            }
            catch (InvalidOperationException)
            {
                // The connection has closed.
            }
        }

        private async Task<UseResult> AskAsync<T>(T action, Request request, CancellationToken cancellationToken) where T : IGameAction<T>
        {
            lock (gate)
                pending.Add(request);

            try
            {
                session.SendAction(action);
                return await request.Answer.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                lock (gate)
                    pending.Remove(request);
            }
        }

        private void Answer(Func<Request, UseResult?> read)
        {
            Request[] waiting;

            lock (gate)
            {
                if (pending.Count == 0)
                    return;

                waiting = pending.ToArray();
            }

            foreach (var request in waiting)
            {
                if (read(request) is UseResult result)
                    request.Answer.TrySetResult(result);
            }
        }

        /// <summary>
        /// retail: gmSecureTradeUI::Reset
        /// </summary>
        private void ClearOffers()
        {
            ownItems.Clear();
            partnerItems.Clear();
            accepted = false;
            partnerAccepted = false;
        }

        private void AddOffer(List<uint> list, uint item, uint position)
        {
            accepted = false;
            partnerAccepted = false;

            if (item != 0 && !list.Contains(item))
                list.Insert((int)Math.Min(position, (uint)list.Count), item);
        }

        private void RemoveOffer(List<uint> list, uint item)
        {
            accepted = false;
            partnerAccepted = false;
            list.Remove(item);
        }

        /// <summary>
        /// retail: Trade::Reset
        /// </summary>
        private void ClearSent()
        {
            sentOwnItems.Clear();
            sentPartnerItems.Clear();
            sentAccepted = false;
            sentPartnerAccepted = false;
        }

        /// <summary>
        /// Puts an item in one side's list, unless it is in either list already.
        /// retail: Trade::AddItem, PackableList&lt;ContentProfile&gt;::InsertPos
        /// </summary>
        private static void AddSent(List<uint> list, List<uint> other, uint item, uint position)
        {
            if (item == 0 || other.Contains(item) || list.Contains(item) || list.Count >= MaxItems)
                return;

            // A position past the end is the end.
            list.Insert((int)Math.Min(position, (uint)list.Count), item);
        }

        private static ContentProfile[] ToProfiles(List<uint> items)
        {
            var profiles = new ContentProfile[items.Count];

            for (var i = 0; i < profiles.Length; i++)
                profiles[i] = new ContentProfile(items[i], ContainerType.NonContainer);

            return profiles;
        }
    }
}
