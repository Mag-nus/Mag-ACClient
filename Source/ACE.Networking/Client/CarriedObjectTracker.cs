using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Networking.Client.Messages;
using ACE.Networking.Common.GameEvent;
using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client
{
    /// <summary>
    /// Knows whether everything the player's character carries has arrived.
    /// The retail client waits for that before it reports that it has entered the world.<para />
    /// The character's description lists what is in its main pack, and a list for each side pack says what that pack holds.
    /// The objects themselves come one by one.
    /// The rule is the retail client's: the character must exist, and so must everything in its main pack, its side packs, and each side pack
    /// whose list has come.
    /// What the character wears and wields isn't waited for.<para />
    /// The lists follow the server's word that an item has moved or is gone, as the retail client's do.
    /// An item that leaves the packs is no longer waited for, and one that is put in them is.<para />
    /// An object that has arrived stays counted, so a delete is never taken for a missing object.
    /// Retail servers send one for the player's own object during some logins, and the retail client ignores every such delete
    /// (SmartBox::HandleDeleteObject).
    /// retail: ACCWeenieObject::AllContainedObjectsExist, CPlayerSystem::AttemptSendLoginCompleteNotification, ACCWeenieObject::ServerSaysMoveItem
    /// </summary>
    internal sealed class CarriedObjectTracker
    {
        /// <summary>
        /// A pack holds no packs, so the lists nest two deep.
        /// A server that says otherwise can't make the check run away.
        /// </summary>
        private const int MaxDepth = 4;

        private sealed class Contents
        {
            public readonly List<uint> Items = new List<uint>();
            public readonly List<uint> Containers = new List<uint>();
        }

        private readonly Lock gate = new Lock();
        private readonly HashSet<uint> objects = new HashSet<uint>();
        private readonly Dictionary<uint, Contents> contents = new Dictionary<uint, Contents>();

        private volatile bool tracking;
        private uint playerId;
        private bool described;
        private Exception failure;
        private TaskCompletionSource<bool> waiter;

        /// <summary>
        /// Starts over for a new world session.
        /// </summary>
        public void Start(uint newPlayerId)
        {
            lock (gate)
            {
                Clear();
                playerId = newPlayerId;
                tracking = true;
            }
        }

        /// <summary>
        /// Stops following the server's messages, and forgets what was learned from them.
        /// </summary>
        public void Stop()
        {
            lock (gate)
            {
                Clear();
                tracking = false;
            }
        }

        /// <summary>
        /// Ends a wait that can no longer be met, because the connection is gone.
        /// </summary>
        public void Fail(Exception exception)
        {
            lock (gate)
            {
                failure = exception;

                if (waiter != null)
                {
                    waiter.TrySetException(exception);

                    // Nobody may be waiting, and an unobserved failure would be reported as an error later.
                    _ = waiter.Task.Exception;
                }
            }
        }

        /// <summary>
        /// Takes a message from the server, in the order the session delivers them.
        /// Returns false for a description or a list of contents that couldn't be read.
        /// After a description that couldn't be read, only the character itself is waited for.
        /// </summary>
        public bool Process(InboundMessage message)
        {
            if (!tracking)
                return true;

            var data = message.Data.Span;
            if (data.Length < 8)
                return true;

            var read = true;

            lock (gate)
            {
                if (!tracking)
                    return true;

                switch ((GameMessageOpcode)message.Opcode)
                {
                    case GameMessageOpcode.ObjectCreate:
                        objects.Add(BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4)));
                        break;

                    case GameMessageOpcode.InventoryRemoveObject:
                        RemoveFromLists(BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4)));
                        break;

                    case GameMessageOpcode.GameEvent:
                        if (data.Length < 16)
                            return true;

                        var type = (GameEventType)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(12));
                        if (type == GameEventType.PlayerDescription)
                            read = ReadDescription(data);
                        else if (type == GameEventType.ViewContents)
                            read = ReadContents(data);
                        else if (ItemMove.IsItemMove(type) && ItemMove.TryParse(data, out var move))
                            Move(move);
                        else
                            return true;
                        break;

                    default:
                        return true;
                }

                if (waiter != null && AllArrived())
                {
                    waiter.TrySetResult(true);
                    waiter = null;
                }
            }

            return read;
        }

        /// <summary>
        /// Completes once the character and everything it carries have arrived.
        /// If they already have, it is complete at once.
        /// </summary>
        public Task WhenAllArrivedAsync()
        {
            lock (gate)
            {
                if (failure != null)
                    return Task.FromException(failure);

                if (AllArrived())
                    return Task.CompletedTask;

                if (waiter == null)
                    waiter = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

                return waiter.Task;
            }
        }

        /// <summary>
        /// How many of the objects being waited for haven't arrived, the character itself among them.
        /// </summary>
        public int CountMissing()
        {
            lock (gate)
            {
                var missing = objects.Contains(playerId) ? 0 : 1;
                return missing + CountMissing(playerId, 0);
            }
        }

        private void Clear()
        {
            objects.Clear();
            contents.Clear();
            described = false;
            failure = null;

            if (waiter != null)
            {
                waiter.TrySetCanceled();
                waiter = null;
            }
        }

        private bool ReadDescription(ReadOnlySpan<byte> data)
        {
            described = true;

            if (!PlayerDescription.TryParse(data, out var description))
                return false;

            SetContents(playerId, description.Inventory);
            return true;
        }

        private bool ReadContents(ReadOnlySpan<byte> data)
        {
            if (!ContainerContents.TryParse(data, out var held))
                return false;

            SetContents(held.ContainerId, held.Items);
            return true;
        }

        /// <summary>
        /// retail: ACCObjectMaint::ViewObjectContents
        /// </summary>
        private void SetContents(uint containerId, IReadOnlyList<InventoryEntry> entries)
        {
            var held = new Contents();
            foreach (var entry in entries)
            {
                if (entry.Kind == ContainerType.NonContainer)
                    held.Items.Add(entry.ObjectId);
                else
                    held.Containers.Add(entry.ObjectId);
            }

            contents[containerId] = held;
        }

        /// <summary>
        /// Takes an item out of the list it is in, and puts it in the list of the container it has gone to, if that is one being followed.
        /// retail: ACCWeenieObject::ServerSaysMoveItem, ACCWeenieObject::ServerSaysContainID
        /// </summary>
        private void Move(ItemMove move)
        {
            RemoveFromLists(move.ItemId);

            if (move.ContainerId == 0 || !contents.TryGetValue(move.ContainerId, out var held))
                return;

            if (move.Kind == ContainerType.NonContainer)
                held.Items.Add(move.ItemId);
            else
                held.Containers.Add(move.ItemId);
        }

        /// <summary>
        /// retail: ACCWeenieObject::RemoveContent
        /// </summary>
        private void RemoveFromLists(uint itemId)
        {
            foreach (var held in contents.Values)
            {
                held.Items.Remove(itemId);
                held.Containers.Remove(itemId);
            }
        }

        /// <summary>
        /// retail: the test in CPlayerSystem::AttemptSendLoginCompleteNotification
        /// </summary>
        private bool AllArrived()
        {
            return described && objects.Contains(playerId) && AllContainedArrived(playerId, 0);
        }

        /// <summary>
        /// retail: ACCWeenieObject::AllContainedObjectsExist
        /// </summary>
        private bool AllContainedArrived(uint containerId, int depth)
        {
            if (depth >= MaxDepth || !contents.TryGetValue(containerId, out var held))
                return true;

            foreach (var container in held.Containers)
            {
                if (!objects.Contains(container) || !AllContainedArrived(container, depth + 1))
                    return false;
            }

            foreach (var item in held.Items)
            {
                if (!objects.Contains(item))
                    return false;
            }

            return true;
        }

        private int CountMissing(uint containerId, int depth)
        {
            if (depth >= MaxDepth || !contents.TryGetValue(containerId, out var held))
                return 0;

            var missing = 0;
            foreach (var container in held.Containers)
            {
                if (!objects.Contains(container))
                    missing++;

                missing += CountMissing(container, depth + 1);
            }

            foreach (var item in held.Items)
            {
                if (!objects.Contains(item))
                    missing++;
            }

            return missing;
        }
    }
}
