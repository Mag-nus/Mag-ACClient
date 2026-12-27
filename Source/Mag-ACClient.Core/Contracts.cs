using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using ACE.DatLoader.FileTypes;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <param name="Age">How long ago the server told of it: its times are what was left then.</param>
    public readonly record struct TrackedContract(ContractTracker Tracker, TimeSpan Age);

    /// <summary>
    /// The contracts the character has taken, which the retail client's quest panel shows.
    /// The server lists them when the character enters the world, and tells of each that changes.
    /// retail: CPlayerSystem::UpdateContractTracker, gmContractsUI
    /// </summary>
    public sealed class Contracts
    {
        private readonly ClientSession session;
        private readonly ContractTable table;
        private readonly TimeProvider timeProvider;
        private readonly Lock gate = new Lock();

        // Each as the server last told of it, and when that was: its times are what was left then.
        private readonly Dictionary<uint, (ContractTracker Tracker, long Timestamp)> trackers = new Dictionary<uint, (ContractTracker, long)>();

        private long version;

        private readonly Dictionary<uint, TaskCompletionSource<UseResult>> leaving = new Dictionary<uint, TaskCompletionSource<UseResult>>();

        /// <param name="table">The contracts of the dat files, or null without them.</param>
        internal Contracts(ClientSession session, ContractTable table, TimeProvider timeProvider)
        {
            this.session = session;
            this.table = table;
            this.timeProvider = timeProvider;
        }

        /// <summary>
        /// The character's contracts as they are now, by their number.
        /// </summary>
        public List<ContractState> GetAll()
        {
            var contracts = new List<ContractState>();

            lock (gate)
            {
                foreach (var (tracker, timestamp) in trackers.Values)
                    contracts.Add(GetState(tracker, timeProvider.GetElapsedTime(timestamp)));
            }

            contracts.Sort((a, b) => a.Id.CompareTo(b.Id));
            return contracts;
        }

        /// <summary>
        /// Goes up with each change to the contracts, so that whoever shows them knows when to look again.
        /// </summary>
        public long Version => Interlocked.Read(ref version);

        /// <summary>
        /// The character's contracts as the server last told of each.
        /// </summary>
        public TrackedContract[] GetTracked()
        {
            lock (gate)
            {
                var tracked = new List<TrackedContract>(trackers.Count);
                var now = timeProvider.GetTimestamp();

                foreach (var (tracker, timestamp) in trackers.Values)
                    tracked.Add(new TrackedContract(tracker, timeProvider.GetElapsedTime(timestamp, now)));

                return tracked.ToArray();
            }
        }

        /// <summary>
        /// Gives up a contract, and waits until the server has taken it away.
        /// retail: gmContractsUI::ListenToElementMessage
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> AbandonAsync(uint contractId, CancellationToken cancellationToken = default)
        {
            TaskCompletionSource<UseResult> answer;

            lock (gate)
            {
                if (!trackers.ContainsKey(contractId))
                    return UseResult.Declined("The character has no such contract");

                if (!leaving.TryGetValue(contractId, out answer))
                {
                    answer = new TaskCompletionSource<UseResult>(TaskCreationOptions.RunContinuationsAsynchronously);
                    leaving.Add(contractId, answer);
                }
            }

            session.SendAction(new GameActionAbandonContract(contractId));

            try
            {
                return await answer.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                lock (gate)
                    leaving.Remove(contractId);
            }
        }

        internal void Process(ArrivedMessage message)
        {
            if (message.TryReadEvent(out GameEventSendClientContractTrackerTable all))
            {
                lock (gate)
                {
                    trackers.Clear();
                    var now = timeProvider.GetTimestamp();

                    foreach (var entry in all.Contracts)
                        trackers[entry.ContractId] = (entry.Tracker, now);

                    version++;
                }
            }
            else if (message.TryReadEvent(out GameEventSendClientContractTracker one))
            {
                lock (gate)
                {
                    if (one.DeleteContract)
                    {
                        trackers.Remove(one.Tracker.ContractId);

                        if (leaving.TryGetValue(one.Tracker.ContractId, out var answer))
                            answer.TrySetResult(UseResult.Done);
                    }
                    else
                        trackers[one.Tracker.ContractId] = (one.Tracker, timeProvider.GetTimestamp());

                    version++;
                }
            }
        }

        /// <summary>
        /// Forgets the contracts of a stay in the world that is over.
        /// </summary>
        internal void Reset()
        {
            lock (gate)
            {
                trackers.Clear();
                version++;

                foreach (var answer in leaving.Values)
                    answer.TrySetCanceled();
            }
        }

        /// <summary>
        /// retail: gmContractsUI::FillProgressString
        /// </summary>
        private ContractState GetState(in ContractTracker tracker, TimeSpan since)
        {
            var contract = table != null && table.Contracts.TryGetValue(tracker.ContractId, out var known) ? known : null;
            var stage = tracker.Stage >= ContractStage.ProgressCounter ? ContractStage.ProgressCounter : tracker.Stage;
            var count = stage == ContractStage.ProgressCounter ? tracker.Stage - ContractStage.ProgressCounter : 0u;
            var repeatsIn = tracker.TimeWhenRepeats > 0 ? TimeSpan.FromSeconds(tracker.TimeWhenRepeats) - since : TimeSpan.Zero;
            var endsIn = tracker.TimeWhenDone > 0 ? TimeSpan.FromSeconds(tracker.TimeWhenDone) - since : TimeSpan.Zero;

            // One that is never to be done again is done, and any other is there for the taking once its time is up.
            if (stage == ContractStage.DoneOrPendingRepeat && repeatsIn <= TimeSpan.Zero && (tracker.TimeWhenRepeats > 0 || !string.IsNullOrEmpty(contract?.QuestflagRepeatTime)))
                stage = ContractStage.Available;

            return new ContractState(tracker.ContractId, contract, stage, count, endsIn > TimeSpan.Zero ? endsIn : null,
                stage == ContractStage.DoneOrPendingRepeat && repeatsIn > TimeSpan.Zero ? repeatsIn : null);
        }
    }
}
