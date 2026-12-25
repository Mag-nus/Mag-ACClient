using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Unlocks doors and chests with the keys and lockpicks the character carries.<para />
    /// A key or a lockpick is used on the lock as anything is used on a target (<see cref="ItemUse"/>). Only the server knows which key fits: a wrong
    /// one is refused, and isn't used up by it. The answer to a lockpick that failed has no error in it. That a lock has opened is told by the door
    /// or the chest no longer being locked, which in the retail captures comes with that answer or right after it.
    /// </summary>
    public sealed class Locks
    {
        /// <summary>
        /// How often a lock is picked before it is given up, unless told otherwise.
        /// </summary>
        public const int UsualTries = 10;

        // How much later than its answer to the use the server may still say that the lock has opened.
        private static readonly TimeSpan afterAnswer = TimeSpan.FromSeconds(1);

        private readonly ObjectTable objects;
        private readonly ItemUse itemUse;
        private readonly Func<uint, CancellationToken, Task<GameEventIdentifyObjectResponse>> appraise;
        private readonly TimeProvider timeProvider;
        private readonly Lock gate = new Lock();

        // One lock is tried at a time.
        private readonly SemaphoreSlim turn = new SemaphoreSlim(1);

        // The lock that is being tried, and whether it opened, once the server has said so.
        private uint targetId;
        private TaskCompletionSource<bool> outcome;

        internal Locks(ObjectTable objects, ItemUse itemUse, Func<uint, CancellationToken, Task<GameEventIdentifyObjectResponse>> appraise, TimeProvider timeProvider)
        {
            this.objects = objects;
            this.itemUse = itemUse;
            this.appraise = appraise;
            this.timeProvider = timeProvider;
        }

        /// <summary>
        /// Whether something is of a kind that can be locked: a door or a container in the world.
        /// </summary>
        public static bool CanBeLocked(KnownObject known)
        {
            return (known.Weenie.ObjectFlags & ObjectDescriptionFlag.Door) != 0
                || known.IsContainer && known.Weenie.Type != ItemType.Creature && known.ContainerId == 0 && known.WielderId == 0;
        }

        /// <summary>
        /// Unlocks a door or a chest, if it is locked.
        /// The keys in the packs are tried first, each kind once, and then the lockpicks.
        /// A rare key that would be used up is left alone unless it is asked for: the retail client's player is asked before using one.
        /// </summary>
        /// <param name="toolId">The one key or lockpick to use, or 0 for whichever does it.</param>
        /// <param name="tries">How often a lock is picked before it is given up.</param>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> UnlockAsync(uint lockedId, uint toolId = 0, int tries = UsualTries, CancellationToken cancellationToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tries);

            if (!objects.TryGet(lockedId, out var locked))
                return UseResult.Declined("The client doesn't know of that object.");

            if (!CanBeLocked(locked))
                return UseResult.Declined($"The {locked.Name} isn't a door or a chest");

            // retail: ItemExamineUI::Appraisal_ShowLockAppraiseInfo. What has no lock has no such property, and ACE leaves it out of some that are open.
            var appraisal = await appraise(lockedId, cancellationToken).ConfigureAwait(false);
            if (appraisal.Success && new AppraisedItem(appraisal).GetBool(PropertyBool.Locked) != true)
                return UseResult.Done;

            var tools = GetTools(toolId);
            if (tools.Count == 0)
                return UseResult.Declined($"The {locked.Name} is locked, and the character has no key or lockpick");

            var wrong = new HashSet<uint>();
            var result = UseResult.Done;

            foreach (var tool in tools)
            {
                if (wrong.Contains(tool.Weenie.ClassId))
                    continue;

                result = await TryAsync(tool.Id, lockedId, cancellationToken).ConfigureAwait(false);

                // It was a lockpick, and did no good. It may the next time, while there is something left of it.
                while (HasFailed(result) && --tries > 0 && objects.Contains(tool.Id))
                    result = await TryAsync(tool.Id, lockedId, cancellationToken).ConfigureAwait(false);

                if (result.Succeeded || tries <= 0 || !HasFailed(result) && !IsAboutTheTool(result))
                    return result;

                wrong.Add(tool.Weenie.ClassId);
            }

            return result;
        }

        /// <summary>
        /// Takes the server's word on the lock that is being tried.
        /// </summary>
        internal void Process(ArrivedMessage message)
        {
            if (!TryReadOutcome(message, out var id, out var isOpen))
                return;

            lock (gate)
            {
                if (id == targetId)
                    outcome?.TrySetResult(isOpen);
            }
        }

        /// <summary>
        /// Reads from a message that a lock has opened, or that a lockpick has failed on it.
        /// </summary>
        internal static bool TryReadOutcome(ArrivedMessage message, out uint id, out bool isOpen)
        {
            if (message.TryRead(out GameMessagePublicUpdatePropertyBool change) && change.Property == PropertyBool.Locked && !change.Value)
            {
                id = change.ObjectId;
                isOpen = true;
                return true;
            }

            isOpen = false;

            if (message.TryRead(out GameMessageSound heard) && heard.Sound == Sound.PicklockFail)
            {
                id = heard.ObjectId;
                return true;
            }

            id = 0;
            return false;
        }

        /// <summary>
        /// Uses a key or a lockpick on a lock once, and waits until it is known whether that opened it.
        /// </summary>
        private async Task<UseResult> TryAsync(uint toolId, uint lockedId, CancellationToken cancellationToken)
        {
            await turn.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                var waiting = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

                lock (gate)
                {
                    targetId = lockedId;
                    outcome = waiting;
                }

                var result = await itemUse.UseAsync(toolId, lockedId, cancellationToken).ConfigureAwait(false);

                // Somebody else may have unlocked it, and have opened it too.
                if (result.Error == WeenieError.LockAlreadyUnlocked || result.Error == WeenieError.YouCannotLockWhatIsOpen)
                    return UseResult.Done;

                if (!result.Succeeded)
                    return result;

                try
                {
                    if (await waiting.Task.WaitAsync(afterAnswer, timeProvider, cancellationToken).ConfigureAwait(false))
                        return UseResult.Done;
                }
                catch (TimeoutException)
                {
                    // The server did as asked, and the lock is as it was.
                }

                return UseResult.Refused("The lock didn't open");
            }
            finally
            {
                lock (gate)
                {
                    targetId = 0;
                    outcome = null;
                }

                turn.Release();
            }
        }

        /// <summary>
        /// The keys and lockpicks in the packs, keys first: one that fits always opens the lock.
        /// </summary>
        private List<KnownObject> GetTools(uint toolId)
        {
            var packed = ObjectSearch.GetPacked(objects);

            if (toolId != 0)
                return packed.FindAll(item => item.Id == toolId);

            // Nothing but its name tells a lockpick from a key without examining it. A wrong guess only changes which is tried first.
            return packed
                .Where(item => item.Weenie.Type == ItemType.Key && (item.Weenie.ObjectFlags & ObjectDescriptionFlag.VolatileRare) == 0)
                .OrderBy(item => item.Name.Contains("lockpick", StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        /// <summary>
        /// Whether the server did as asked, and the lock is as it was.
        /// </summary>
        private static bool HasFailed(UseResult result)
        {
            return result.Sent && result.Error == WeenieError.None && result.Message != null;
        }

        /// <summary>
        /// Whether another key or lockpick might still do it.
        /// </summary>
        private static bool IsAboutTheTool(UseResult result)
        {
            return !result.Sent || result.Error == WeenieError.KeyDoesntFitThisLock || result.Error == WeenieError.YouCannotLockOrUnlockThat
                || result.Error == WeenieError.YouArentTrainedInLockpicking;
        }
    }
}
