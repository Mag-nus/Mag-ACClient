using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Breaks things the character carries down into bags of salvage, as the retail client's salvaging panel does.
    /// The things are gone afterwards. The client counts it neither as moving an item nor as a use.
    /// retail: gmSalvageUI
    /// </summary>
    public sealed class Salvaging
    {
        // A bag of salvage with this much in it is full, and nothing else has as much. retail: gmSalvageUI::IsItemSuitable
        private const int FullBag = 100;

        // How long the client goes on listening after the server's first word: there is one report for each skill, and the bags may come after them.
        private static readonly TimeSpan settling = TimeSpan.FromSeconds(0.5);

        private readonly ClientSession session;
        private readonly ObjectTable objects;
        private readonly CharacterState character;
        private readonly Trade trade;
        private readonly TimeProvider timeProvider;
        private readonly Lock gate = new Lock();

        // What waits for the server's word, and what it has said so far. Null when nothing was asked.
        private TaskCompletionSource<WeenieError> pending;
        private List<GameEventSalvageOperationsResult> reports;

        internal Salvaging(ClientSession session, ObjectTable objects, CharacterState character, Trade trade, TimeProvider timeProvider)
        {
            this.session = session;
            this.objects = objects;
            this.character = character;
            this.trade = trade;
            this.timeProvider = timeProvider;
        }

        /// <summary>
        /// Breaks things down with <paramref name="toolId"/>, or else with the salvaging tool the character carries.
        /// Things of different materials go together when the character's option SalvageMultiple is on, and otherwise one material after another,
        /// as the retail client's player would have to do it.
        /// ACE says nothing at all when it takes none of the things, so there should be an end to the wait.
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<SalvageOutcome> SalvageAsync(IReadOnlyList<uint> itemIds, CancellationToken cancellationToken = default, uint toolId = 0)
        {
            ArgumentNullException.ThrowIfNull(itemIds);

            var made = new List<GameEventSalvageOperationsResult>();
            var problem = Prepare(itemIds, ref toolId, out var loads);
            if (problem != null)
                return new SalvageOutcome(UseResult.Declined(problem), made);

            foreach (var load in loads)
            {
                var result = await SendAsync(toolId, load, made, cancellationToken).ConfigureAwait(false);
                if (!result.Succeeded)
                    return new SalvageOutcome(result, made);
            }

            return new SalvageOutcome(UseResult.Done, made);
        }

        /// <summary>
        /// Sends what a salvaging panel has on its list, as the retail client does: at once, all of it together, and unchecked, as each thing was
        /// checked when it was listed.
        /// It waits for no answer, so a <see cref="SalvageAsync"/> that is waiting takes this one's report too: a report doesn't say what it answers.
        /// retail: gmSalvageUI::Salvage
        /// </summary>
        public void SalvageListed(uint toolId, IReadOnlyList<uint> itemIds)
        {
            session.SendAction(new GameActionCreateTinkeringTool(toolId, [.. itemIds]));
        }

        /// <summary>
        /// Takes the server's answers.
        /// </summary>
        internal void Process(ArrivedMessage message)
        {
            if (message.TryReadEvent(out GameEventSalvageOperationsResult report))
            {
                lock (gate)
                {
                    reports?.Add(report);
                    pending?.TrySetResult(WeenieError.None);
                }
            }
            else if (message.TryReadEvent(out GameEventWeenieError refused) && refused.Error is WeenieError.NotASalvageTool or WeenieError.YouDoNotOwnThatSalvageTool)
            {
                lock (gate)
                    pending?.TrySetResult(refused.Error);
            }
        }

        /// <summary>
        /// Forgets what belongs to a world session that is over.
        /// </summary>
        internal void Reset()
        {
            lock (gate)
            {
                pending?.TrySetCanceled();
                pending = null;
                reports = null;
            }
        }

        private string Prepare(IReadOnlyList<uint> itemIds, ref uint toolId, out List<List<uint>> loads)
        {
            var playerId = session.CharacterId;
            var traded = trade.GetOwnItems();
            var takesAnyMaterial = character.HasOption(CharacterOptions2.SalvageMultiple);
            var materials = new List<MaterialType>();

            loads = new List<List<uint>>();
            if (toolId == 0)
                toolId = ObjectSearch.GetCarried(objects).Find(carried => (carried.Weenie.Type & ItemType.TinkeringTool) != 0)?.Id ?? 0;

            if (toolId == 0)
                return "The character carries no salvaging tool";

            foreach (var id in itemIds)
            {
                if (!objects.TryGet(id, out var item))
                    return "The client doesn't know of that object.";

                if (!PackRules.IsCarried(objects, item, playerId))
                    return "You can only salvage items that you own!";

                if (!IsSuitable(item))
                    return $"The {item.Name} is not suitable for salvaging";

                // The retail client sends it, and the server leaves it out.
                if (Array.IndexOf(traded, id) >= 0)
                    return $"You cannot salvage the {item.Name} because you are trading it";

                var material = takesAnyMaterial ? MaterialType.Unknown : item.Weenie.Material.GetValueOrDefault();
                var index = materials.IndexOf(material);

                if (index < 0)
                {
                    index = materials.Count;
                    materials.Add(material);
                    loads.Add(new List<uint>());
                }

                if (!loads[index].Contains(id))
                    loads[index].Add(id);
            }

            // retail: gmSalvageUI::Salvage goes through its list from the end.
            foreach (var load in loads)
                load.Reverse();

            return loads.Count == 0 ? "There is nothing to salvage" : null;
        }

        /// <summary>
        /// Whether the retail client's panel takes an item.
        /// retail: gmSalvageUI::IsItemSuitable
        /// </summary>
        internal static bool IsSuitable(KnownObject item)
        {
            return IsMaterial(item.Weenie.Material ?? MaterialType.Unknown) && (item.Weenie.Structure ?? 0) < FullBag
                && (item.Weenie.ObjectFlags & ObjectDescriptionFlag.Retained) == 0;
        }

        /// <summary>
        /// Whether it is a material and not a kind of them, such as cloth.
        /// retail: TinkeringSystem::IsValidMaterialType
        /// </summary>
        private static bool IsMaterial(MaterialType material)
        {
            return material is not (MaterialType.Unknown or MaterialType.Cloth or MaterialType.Gem or MaterialType.Metal or MaterialType.Stone or MaterialType.Wood)
                && material <= MaterialType.Teak;
        }

        private async Task<UseResult> SendAsync(uint toolId, List<uint> load, List<GameEventSalvageOperationsResult> made, CancellationToken cancellationToken)
        {
            var waiting = new TaskCompletionSource<WeenieError>(TaskCreationOptions.RunContinuationsAsynchronously);
            var told = new List<GameEventSalvageOperationsResult>();

            lock (gate)
            {
                if (pending != null)
                    return UseResult.Declined("The server hasn't answered the last salvaging yet");

                pending = waiting;
                reports = told;
            }

            try
            {
                session.SendAction(new GameActionCreateTinkeringTool(toolId, load));

                var error = await waiting.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                if (error != WeenieError.None)
                    return new UseResult(true, error, null);

                await Task.Delay(settling, timeProvider, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                lock (gate)
                {
                    if (ReferenceEquals(pending, waiting))
                    {
                        pending = null;
                        reports = null;
                    }

                    made.AddRange(told);
                }
            }

            return Judge(told);
        }

        /// <summary>
        /// retail: the salvage result's case in ClientUISystem, GenerateNonSuitablesString
        /// </summary>
        private UseResult Judge(List<GameEventSalvageOperationsResult> told)
        {
            var left = new List<string>();
            var hasResults = false;

            foreach (var report in told)
            {
                hasResults |= report.Results.Count > 0;

                foreach (var id in report.NotSalvageable)
                    left.Add(objects.TryGet(id, out var item) ? item.Name : id.ToString("X8"));
            }

            if (left.Count > 0)
                return UseResult.Refused($"The following were not suitable for salvaging: {string.Join(", ", left)}.");

            return hasResults ? UseResult.Done : UseResult.Refused("Salvaging Failed!");
        }
    }
}
