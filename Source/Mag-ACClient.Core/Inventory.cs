using System;
using System.Buffers.Binary;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Networking.Client;
using ACE.Networking.Client.Messages;
using ACE.Networking.Common.GameAction;
using ACE.Networking.Common.GameEvent;
using ACE.Networking.Common.GameMessages;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Moves the character's items: into a pack, onto the character, onto the ground.
    /// Where the items are is in <see cref="GameClient.Objects"/>, which follows the server's word and not the request.<para />
    /// Like the retail client, it makes one request at a time, and waits for the server to say the item has moved or that it won't move it.
    /// The retail client never gives up on an answer, and neither does this: a request the server never answers stays in the way until the
    /// character leaves the world.
    /// retail: ACCWeenieObject::IsPlayerReadyToMakeInventoryRequest, ACCWeenieObject::RecordRequest
    /// </summary>
    public sealed class Inventory
    {
        private static readonly TaskCreationOptions async = TaskCreationOptions.RunContinuationsAsynchronously;

        private readonly ClientSession session;
        private readonly Lock gate = new Lock();

        private uint pendingItem;
        private TaskCompletionSource<InventoryResult> pending;

        internal Inventory(ClientSession session)
        {
            this.session = session;
        }

        /// <summary>
        /// Whether a request is waiting for the server's answer, so that another would be refused.
        /// </summary>
        public bool IsRequestPending
        {
            get
            {
                lock (gate)
                    return pending != null;
            }
        }

        /// <summary>
        /// Puts an item in a container: the character's main pack, by the character's ID, or a side pack.
        /// It is how an item on the ground is picked up, and how one that is worn or wielded is taken off.
        /// retail: ACCWeenieObject::UIAttemptPutInContainer
        /// </summary>
        /// <param name="slot">Where in the container, counting from 0.</param>
        public Task<InventoryResult> PutInContainerAsync(uint itemId, uint containerId, uint slot = 0)
        {
            return RequestAsync(itemId, GameActionType.PutItemInContainer, InventoryMessages.PutItemInContainer(itemId, containerId, slot));
        }

        /// <summary>
        /// Picks an item up into the character's main pack.
        /// </summary>
        public Task<InventoryResult> PickUpAsync(uint itemId)
        {
            return PutInContainerAsync(itemId, session.CharacterId);
        }

        /// <summary>
        /// Wears or wields an item.
        /// retail: ACCWeenieObject::UIAttemptWield
        /// </summary>
        /// <param name="location">Where on the character.</param>
        public Task<InventoryResult> WieldAsync(uint itemId, EquipMask location)
        {
            return RequestAsync(itemId, GameActionType.GetAndWieldItem, InventoryMessages.GetAndWieldItem(itemId, location));
        }

        /// <summary>
        /// Drops an item on the ground.
        /// retail: ACCWeenieObject::UIAttemptPutIn3D
        /// </summary>
        public Task<InventoryResult> DropAsync(uint itemId)
        {
            return RequestAsync(itemId, GameActionType.DropItem, InventoryMessages.DropItem(itemId));
        }

        /// <summary>
        /// Takes the server's answers.
        /// </summary>
        internal void Process(InboundMessage message)
        {
            var data = message.Data.Span;
            if (data.Length < 8)
                return;

            switch ((GameMessageOpcode)message.Opcode)
            {
                // retail: ACCWeenieObject::Remove
                case GameMessageOpcode.InventoryRemoveObject:
                    Complete(BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4)), new InventoryResult(InventoryOutcome.Moved, WeenieError.None));
                    break;

                // An item put on a stack of its kind isn't moved: the server changes the stacks' sizes.
                // retail: ACCWeenieObject::ServerSaysSetStackSize
                case GameMessageOpcode.SetStackSize:
                    if (StackSizeUpdate.TryParse(data, out var stack))
                        Complete(stack.ItemId, new InventoryResult(InventoryOutcome.Moved, WeenieError.None));

                    break;

                case GameMessageOpcode.GameEvent:
                    if (data.Length < 20)
                        return;

                    // The opcode, the character, the event's number, which event it is, then the item.
                    var type = (GameEventType)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(12));
                    var itemId = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(16));

                    // retail: ACCWeenieObject::ServerSaysMoveItem ends the request if it was for this item.
                    if (ItemMove.IsItemMove(type))
                        Complete(itemId, new InventoryResult(InventoryOutcome.Moved, WeenieError.None));
                    else if (type == GameEventType.InventoryServerSaveFailed && ItemMoveFailed.TryParse(data, out var failed))
                        Fail(failed.Error);

                    break;
            }
        }

        /// <summary>
        /// Completes when no request is waiting for the server's answer.
        /// </summary>
        internal async Task WhenIdleAsync(CancellationToken cancellationToken)
        {
            Task request;

            lock (gate)
                request = pending?.Task;

            if (request == null)
                return;

            await request.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            cancellationToken.ThrowIfCancellationRequested();
        }

        /// <summary>
        /// Forgets a request that belongs to a world session that is over.
        /// </summary>
        internal void Reset()
        {
            TaskCompletionSource<InventoryResult> abandoned;

            lock (gate)
            {
                abandoned = pending;
                pending = null;
                pendingItem = 0;
            }

            abandoned?.TrySetCanceled();
        }

        private Task<InventoryResult> RequestAsync(uint itemId, GameActionType action, byte[] arguments)
        {
            TaskCompletionSource<InventoryResult> request;

            lock (gate)
            {
                if (pending != null)
                    return Task.FromResult(new InventoryResult(InventoryOutcome.Busy, WeenieError.None));

                request = pending = new TaskCompletionSource<InventoryResult>(async);
                pendingItem = itemId;
            }

            try
            {
                session.SendGameAction(action, arguments);
            }
            catch
            {
                Reset();
                throw;
            }

            return request.Task;
        }

        private void Complete(uint itemId, InventoryResult result)
        {
            TaskCompletionSource<InventoryResult> answered;

            lock (gate)
            {
                if (pending == null || itemId != pendingItem)
                    return;

                answered = pending;
                pending = null;
                pendingItem = 0;
            }

            answered.TrySetResult(result);
        }

        /// <summary>
        /// The server's refusal is taken to be about the request in hand, whichever item it names.
        /// retail: the InventoryServerSaveFailed case in the event dispatch, ACCWeenieObject::ServerSaysAttemptFailed
        /// </summary>
        private void Fail(WeenieError error)
        {
            TaskCompletionSource<InventoryResult> answered;

            lock (gate)
            {
                answered = pending;
                pending = null;
                pendingItem = 0;
            }

            answered?.TrySetResult(new InventoryResult(InventoryOutcome.Refused, error));
        }
    }
}
