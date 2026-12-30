using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;

using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// The container in the world that the character has open: a corpse, a chest.<para />
    /// There is one at a time. Using a container opens it, and the server then lists what it holds. Using it again closes it, and so does walking
    /// away from it. When the character opens another, or loses sight of this one, the client tells the server that it no longer views it.
    /// <see cref="Inventory.PickUpAsync"/> takes things out of it.<para />
    /// retail: ClientUISystem::SetGroundObject, gmExternalContainerUI
    /// </summary>
    public sealed class GroundContainer
    {
        // How much later than its answer to the use the server may still list or close a container.
        // In the retail captures it lists before it answers in all but 1 of 150, and most of the rest come within this.
        // ACE answers at once, and closes a chest when its lid is half down.
        private static readonly TimeSpan afterAnswer = TimeSpan.FromSeconds(1);

        // ACE refuses for up to some 2 s while the character still stands up from taking something.
        private static readonly TimeSpan beforeNextTry = TimeSpan.FromSeconds(0.5);
        private const int MostTries = 10;

        private readonly ClientSession session;
        private readonly ObjectTable objects;
        private readonly Inventory inventory;
        private readonly ObjectRangeWatch range;
        private readonly TimeProvider timeProvider;
        private readonly Lock gate = new Lock();

        // The container the character has used last, whether or not the server lets it see inside. retail: ClientUISystem::groundObject
        private uint groundId;

        // What the server has listed, or null until it does.
        private uint[] listed;

        // Whether everything listed has been described, and the listeners have been told that the container is open.
        private bool isShown;

        // For whoever waits for the container to open: set when it has, and everything listed has been described.
        private TaskCompletionSource<bool> opened;

        // For whoever waits for it to close.
        private TaskCompletionSource<bool> closed;

        // The line the server gave since the container was used, which is how it says that it won't open it.
        private string line;

        /// <param name="world">The world with the client's physics, or null for a client without the dat files.</param>
        internal GroundContainer(ClientSession session, ObjectTable objects, Inventory inventory, CharacterWorld world, TimeProvider timeProvider)
        {
            this.session = session;
            this.objects = objects;
            this.inventory = inventory;
            this.timeProvider = timeProvider;
            range = new ObjectRangeWatch(objects, world, timeProvider, OnOutOfReach);
        }

        /// <summary>
        /// Uses something: <see cref="ItemUse.UseAsync(uint, CancellationToken)"/>, which tells this of it in turn.
        /// </summary>
        internal Func<uint, CancellationToken, Task<UseResult>> Use { get; set; }

        /// <summary>
        /// Told when another container is the character's, or none is any more.
        /// </summary>
        internal Action Changed { get; set; }

        /// <summary>
        /// Raised with a container that has opened, once what is in it is known, whether a script or the player opened it.
        /// It is raised on the thread that takes the server's messages, with no lock of this class held.
        /// </summary>
        internal event Action<uint> Opened;

        /// <summary>
        /// Raised with a container that was open and isn't any more.
        /// </summary>
        internal event Action<uint> Closed;

        /// <summary>
        /// Raised with the retail client's text when a container that is used can't be looked into.
        /// </summary>
        public event Action<string> Refusing;

        /// <summary>
        /// Whether the open container would take an item, going by what a house's hook takes.
        /// True when none is open.
        /// retail: gmExternalContainerUI::DragItemAcceptable
        /// </summary>
        public bool TakesKind(uint itemId)
        {
            return !objects.TryGet(OpenId, out var container) || !objects.TryGet(itemId, out var item)
                || PackRules.WhyNotHooked(container, item) == null;
        }

        /// <summary>
        /// The container that is open, or 0.
        /// </summary>
        public uint OpenId
        {
            get
            {
                lock (gate)
                    return listed != null ? groundId : 0;
            }
        }

        /// <summary>
        /// What is in the container that is open, and in the packs in it. Empty when none is open.
        /// </summary>
        public List<KnownObject> GetItems()
        {
            var items = new List<KnownObject>();

            foreach (var item in objects.GetContents(OpenId))
            {
                items.Add(item);

                if (item.IsContainer)
                    items.AddRange(objects.GetContents(item.Id));
            }

            return items;
        }

        /// <summary>
        /// Opens a container, and waits until the server has shown what is in it. The server walks the character over to it if it is near.
        /// One that is open already stays so: the retail client's player would close it by using it again.
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> OpenAsync(uint containerId, CancellationToken cancellationToken = default)
        {
            if (!objects.TryGet(containerId, out var container))
                return UseResult.Declined("The client doesn't know of that object.");

            if (!container.IsContainer || container.Weenie.Type == ItemType.Creature || container.ContainerId != 0 || container.WielderId != 0)
                return UseResult.Declined($"The {container.Name} isn't a container in the world");

            if (OpenId == containerId)
                return UseResult.Done;

            var waiting = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            lock (gate)
            {
                opened = waiting;
                line = null;
            }

            try
            {
                var result = await Use(containerId, cancellationToken).ConfigureAwait(false);
                if (!result.Succeeded)
                    return result;

                string refusal;

                lock (gate)
                    refusal = groundId == containerId ? line : line ?? $"The {container.Name} is locked";

                if (refusal == null || OpenId == containerId)
                    await WaitAfterAnswerAsync(waiting, cancellationToken).ConfigureAwait(false);

                if (OpenId == containerId)
                    return UseResult.Done;

                lock (gate)
                    return UseResult.Refused(refusal ?? line ?? $"The server didn't show what is in the {container.Name}");
            }
            finally
            {
                lock (gate)
                {
                    if (ReferenceEquals(opened, waiting))
                        opened = null;
                }
            }
        }

        /// <summary>
        /// Takes everything out of the container that is open, one thing after the other. A pack in it is taken with what is in it.
        /// </summary>
        /// <param name="cancellationToken">Leaves the rest where it is.</param>
        public async Task<RecoveryResult> TakeAllAsync(CancellationToken cancellationToken = default)
        {
            var containerId = OpenId;
            if (containerId == 0)
                return new RecoveryResult(0, "No container is open");

            var taken = 0;
            var problems = new List<string>();

            foreach (var item in objects.GetContents(containerId))
            {
                var result = await TakeAsync(item.Id, cancellationToken).ConfigureAwait(false);

                if (result.Outcome == InventoryOutcome.Moved)
                    taken++;
                else if (OpenId != containerId)
                    return new RecoveryResult(taken, "It was closed before everything was taken");
                else
                    problems.Add($"{item.Name}: {result.Message ?? result.Error.ToString()}");
            }

            return new RecoveryResult(taken, problems.Count == 0 ? null : string.Join("; ", problems));
        }

        /// <summary>
        /// Takes one thing, and asks again while the character is busy with something else.
        /// </summary>
        private async Task<EquipResult> TakeAsync(uint itemId, CancellationToken cancellationToken)
        {
            for (var tries = 1; ; tries++)
            {
                await inventory.WhenIdleAsync(cancellationToken).ConfigureAwait(false);

                var result = await inventory.PickUpAsync(itemId).WaitAsync(cancellationToken).ConfigureAwait(false);

                if (result.Outcome != InventoryOutcome.Busy && result.Error != WeenieError.YoureTooBusy || tries == MostTries)
                    return result;

                await Task.Delay(beforeNextTry, timeProvider, cancellationToken).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Closes the container that is open, as the retail client does when its player closes the window: by using it again.
        /// retail: gmExternalContainerUI::CloseCurrentContainer
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> CloseAsync(CancellationToken cancellationToken = default)
        {
            var waiting = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            uint containerId;

            lock (gate)
            {
                if (listed == null)
                    return UseResult.Declined("No container is open");

                containerId = groundId;
                closed = waiting;

                // It isn't closed a second time if the character walks away meanwhile: that would open it again.
                range.Stop();
            }

            var result = await Use(containerId, cancellationToken).ConfigureAwait(false);

            if (result.Succeeded)
                await WaitAfterAnswerAsync(waiting, cancellationToken).ConfigureAwait(false);

            lock (gate)
            {
                if (listed == null || groundId != containerId)
                    return UseResult.Done;

                range.Start(groundId);
            }

            return result.Succeeded ? UseResult.Refused("The server didn't close it") : result;
        }

        /// <summary>
        /// Whether the character has this container open, or has asked to.
        /// </summary>
        internal bool IsGround(uint containerId)
        {
            lock (gate)
                return containerId != 0 && groundId == containerId;
        }

        /// <summary>
        /// The client has asked the server to use a container that isn't the character's own.
        /// retail: CPlayerSystem::UsingItem, ItemHolder::AttemptSetGroundObject
        /// </summary>
        internal void OnUsed(KnownObject container)
        {
            // The server has been asked by then.
            if ((container.Weenie.ObjectFlags & ObjectDescriptionFlag.Openable) != 0)
                SetGround(container.Id, askServer: true);
            else if ((container.Weenie.ObjectFlags & ObjectDescriptionFlag.Door) == 0 && container.Weenie.Type != ItemType.Creature)
                Refusing?.Invoke($"The {container.AppropriateName} is locked");
        }

        /// <summary>
        /// Takes the server's word on the container. <see cref="ObjectTable"/> has taken the message already.
        /// </summary>
        internal void Process(ArrivedMessage message)
        {
            switch ((GameMessageOpcode)message.Opcode)
            {
                case GameMessageOpcode.GameEvent:
                    OnEvent(message);
                    break;

                case GameMessageOpcode.ObjectCreate:
                    CheckDescribed();
                    break;

                // retail: CPlayerSystem::RecvNotice_ServerSaysMoveItem, for the container itself.
                // In the retail captures the client says so within 0.01 s of a corpse's end.
                case GameMessageOpcode.ObjectDelete:
                    if (message.Data.Length >= 8 && IsGround(message.FirstField()) && !objects.Contains(message.FirstField()))
                        SetGround(0, askServer: true);

                    break;
            }
        }

        /// <summary>
        /// The character has left the world. The retail client says that it no longer views the container once it is back at character selection.
        /// retail: ClientUISystem::CleanUpGameUI
        /// </summary>
        internal void LeaveWorld()
        {
            SetGround(0, askServer: true);
        }

        /// <summary>
        /// Forgets the container of a world session that is over.
        /// </summary>
        internal void Reset()
        {
            SetGround(0, askServer: false);
        }

        private void OnEvent(ArrivedMessage message)
        {
            switch (message.EventType())
            {
                // retail: ClientUISystem::OnViewContents
                case GameEventType.ViewContents:
                    if (message.TryReadEvent(out GameEventViewContents view))
                        OnContents(view);

                    break;

                // retail: the CloseGroundContainer case in the event dispatch
                case GameEventType.CloseGroundContainer:
                    if (message.TryReadEvent(out GameEventCloseGroundContainer close) && IsGround(close.ContainerId))
                        SetGround(0, askServer: false);

                    break;

                // retail: ClientUISystem::Handle_VendorInfo
                case GameEventType.ApproachVendor:
                    SetGround(0, askServer: true);
                    break;

                // "Unable to move to object!" retail: ClientUISystem::Handle_Item__UseDone, ClientCommunicationSystem::HandleFailureEvent
                case GameEventType.UseDone:
                    if (message.TryReadEvent(out GameEventUseDone done) && IsNeverReached(done.Error))
                        SetGround(0, askServer: true);

                    break;

                case GameEventType.WeenieError:
                    if (message.TryReadEvent(out GameEventWeenieError failed) && IsNeverReached(failed.Error))
                        SetGround(0, askServer: true);

                    break;

                case GameEventType.CommunicationTransientString:
                    if (message.TryReadEvent(out GameEventCommunicationTransientString said))
                    {
                        lock (gate)
                        {
                            if (opened != null)
                                line ??= said.Text;
                        }
                    }

                    break;

                // retail: CPlayerSystem::RecvNotice_ServerSaysMoveItem
                case GameEventType.InventoryPutObjInContainer:
                case GameEventType.WieldObject:
                case GameEventType.InventoryPutObjectIn3D:
                    if (ItemMove.TryRead(message, out var move) && IsGround(move.ItemId))
                        SetGround(0, askServer: true);

                    break;
            }
        }

        private void OnContents(in GameEventViewContents view)
        {
            var ids = new uint[view.Contents.Count];
            for (var i = 0; i < ids.Length; i++)
                ids[i] = view.Contents[i].ObjectId;

            lock (gate)
            {
                if (groundId == 0 || view.ContainerId != groundId)
                    return;

                listed = ids;
                range.Start(groundId);
            }

            CheckDescribed();
        }

        /// <summary>
        /// The server describes the things in a container after it has listed them, or before.
        /// </summary>
        private void CheckDescribed()
        {
            uint shown;

            lock (gate)
            {
                if (listed == null || (isShown && opened == null))
                    return;

                foreach (var id in listed)
                {
                    if (!objects.Contains(id))
                        return;
                }

                opened?.TrySetResult(true);

                if (isShown)
                    return;

                isShown = true;
                shown = groundId;
            }

            Opened?.Invoke(shown);
        }

        /// <summary>
        /// retail: ClientUISystem::SetGroundObject
        /// </summary>
        private void SetGround(uint containerId, bool askServer)
        {
            uint left;
            bool wasShown;

            lock (gate)
            {
                if (groundId == containerId)
                    return;

                left = groundId;
                wasShown = isShown;
                groundId = containerId;
                listed = null;
                isShown = false;
                range.Stop();

                closed?.TrySetResult(true);
                closed = null;
            }

            Changed?.Invoke();

            if (left == 0)
                return;

            objects.CloseContents(left);

            if (askServer)
                session.SendAction(new GameActionNoLongerViewingContents(left));

            if (wasShown)
                Closed?.Invoke(left);
        }

        /// <summary>
        /// Closes the container when the character has gone out of reach of it.
        /// retail: gmExternalContainerUI::OnObjectRangeExit
        /// </summary>
        private void OnOutOfReach(uint containerId)
        {
            if (OpenId == containerId)
                _ = CloseUnansweredAsync(containerId);
        }

        private static bool IsNeverReached(WeenieError error)
        {
            return error is WeenieError.MotionFailure or WeenieError.ObjectGone or WeenieError.NoObject or WeenieError.CantGetThere;
        }

        private async Task CloseUnansweredAsync(uint containerId)
        {
            try
            {
                var result = await CloseAsync().ConfigureAwait(false);

                // retail: gmExternalContainerUI::CloseCurrentContainer shuts the window whether or not the use goes out
                if (!result.Succeeded && IsGround(containerId))
                    SetGround(0, askServer: true);
            }
            catch (OperationCanceledException)
            {
                // The character left the world before the server answered.
            }
            catch (InvalidOperationException)
            {
                // The connection has closed.
            }
        }

        private async Task WaitAfterAnswerAsync(TaskCompletionSource<bool> waiting, CancellationToken cancellationToken)
        {
            try
            {
                await waiting.Task.WaitAsync(afterAnswer, timeProvider, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Whoever waits looks at what there is.
            }
        }
    }
}
