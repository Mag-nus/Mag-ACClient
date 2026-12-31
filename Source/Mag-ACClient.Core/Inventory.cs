using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Moves the character's items: into a pack, onto the character, onto the ground, to someone else.
    /// Where the items are is in <see cref="GameClient.Objects"/>, which follows the server's word and not the request.<para />
    /// Like the retail client, it makes one request at a time, and waits for the server to say the item has moved or that it won't move it.
    /// The retail client never gives up on an answer, and neither does this: a request the server never answers stays in the way until the
    /// character leaves the world.
    /// retail: ACCWeenieObject::IsPlayerReadyToMakeInventoryRequest, ACCWeenieObject::RecordRequest
    /// </summary>
    public sealed class Inventory
    {
        private static readonly TaskCreationOptions async = TaskCreationOptions.RunContinuationsAsynchronously;

        // Clothing, armor and a cloak, which are worn in layers. retail: CPlayerSystem::AutoWearIsLegal
        private const EquipMask WornInLayers = (EquipMask)0x8007FFF;

        // How many things in the way the client will put in the pack for one item: a weapon, then a shield or the ammunition.
        private const int MostUnblocking = 3;

        private const EquipMask ArmorSlots = (EquipMask)0x00007E00;

        // How long after a split the retail client takes a stack it is told of for the new one. retail: ACCWeenieObject::splitTime
        private static readonly TimeSpan longestSplit = TimeSpan.FromSeconds(10);

        // How long a request can keep the character busy: ACE has it walk to an item for up to 15 s, and then it bends down.
        private static readonly TimeSpan longestRequest = TimeSpan.FromSeconds(20);

        private readonly ClientSession session;
        private readonly ObjectTable objects;
        private readonly CharacterState character;
        private readonly Combat combat;
        private readonly Trade trade;
        private readonly CharacterWorld world;
        private readonly TimeProvider timeProvider;
        private readonly Lock gate = new Lock();

        private uint pendingItem;
        private Request pendingRequest;
        private long pendingSince;
        private TaskCompletionSource<InventoryResult> pending;

        // The last error the server reported while the request was waiting for its answer.
        private WeenieError reportedError;

        // The new stack that a split is to make: its kind, its size or 0 for none, since when, and who waits to be told of it.
        private uint splitClassId;
        private uint splitSize;
        private long splitSince;
        private TaskCompletionSource<uint> splitStack;

        /// <param name="world">The character's place in the world, or null for a client without physics.</param>
        internal Inventory(ClientSession session, ObjectTable objects, CharacterState character, Combat combat, Trade trade, CharacterWorld world, TimeProvider timeProvider)
        {
            this.session = session;
            this.objects = objects;
            this.character = character;
            this.combat = combat;
            this.trade = trade;
            this.world = world;
            this.timeProvider = timeProvider;
        }

        // What the request in hand is, which a refusal is worded after. retail: InventoryRequest
        private enum Request
        {
            None,
            Merge,
            Split,
            Move,
            PickUp,
            PutInContainer,
            Drop,
            Wield,
            Give,
        }

        /// <summary>
        /// Raised when a stack is sent onto another, with both IDs: the destination takes the source's place in the selection and on the
        /// shortcut bar.
        /// retail: ItemHolder::AttemptMerge, CM_UI::SendNotice_FullMergingItem
        /// </summary>
        public event Action<uint, uint> Merging;

        /// <summary>
        /// Raised with the retail client's text when something worn is put in the pack to make way, or when there is no room to put it
        /// there.
        /// </summary>
        public event Action<string> Moving;

        /// <summary>
        /// Raised with the ID of the new stack that a split to a container or to the ground has made, which the retail client selects.
        /// retail: ACCWeenieObject::DeclareValid
        /// </summary>
        public event Action<uint> SplitMade;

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
        /// What a front end has on a list of its own besides a trade's, such as a salvage or housing panel's.
        /// retail: these panels hold an item back with the same state that a trade does.
        /// </summary>
        public uint[] ListedItems { get; set; } = [];

        /// <summary>
        /// The item of the request that is waiting for the server's answer, or 0.
        /// Read without the gate: the object table asks while it holds its own lock, which is taken here under the gate.
        /// </summary>
        public uint PendingItemId => pendingItem;

        /// <summary>
        /// Whether the character may still be busy with a request. One whose answer never came doesn't count for ever, though it still stands in the
        /// way of the next request.
        /// </summary>
        public bool IsBusy
        {
            get
            {
                lock (gate)
                    return pending != null && timeProvider.GetElapsedTime(pendingSince) < longestRequest;
            }
        }

        /// <summary>
        /// Puts an item in a container: the character's main pack, by the character's ID, or a side pack.
        /// retail: ACCWeenieObject::UIAttemptPutInContainer
        /// </summary>
        /// <param name="slot">Where in the container, counting from 0.</param>
        public Task<InventoryResult> PutInContainerAsync(uint itemId, uint containerId, uint slot = 0)
        {
            return RequestAsync(itemId, new GameActionPutItemInContainer(itemId, containerId, (int)slot));
        }

        /// <summary>
        /// Moves an item to a container, as the retail client does when its player drags it there.
        /// retail: ItemHolder::AttemptToPlaceInContainer
        /// </summary>
        /// <param name="containerId">The character's ID for its main pack, or a side pack.</param>
        /// <param name="slot">Where in the container, counting from 0.</param>
        /// <param name="amount">How many of a stack, or null for all of it.</param>
        /// <param name="ontoStack">Whether it goes onto a stack of its kind there, if one has room for it.</param>
        /// <param name="orSidePack">Whether it goes to a side pack when it is dropped on the character and the main pack is full.</param>
        /// <param name="preferredPack">With <paramref name="orSidePack"/>, the pack that is tried before the main pack.</param>
        public async Task<EquipResult> MoveAsync(uint itemId, uint containerId, uint slot = 0, int? amount = null, bool ontoStack = false,
            bool orSidePack = false, uint preferredPack = 0)
        {
            // retail: ACCWeenieObject::IsPlayerReadyToMakeInventoryRequest
            if (combat.IsAttackInProgress)
                return EquipResult.Declined("You cannot move or use an item while attacking");

            if (!objects.TryGet(itemId, out var item))
                return EquipResult.Declined("The client doesn't know of that object.");

            if (!objects.TryGet(containerId, out var container))
                return EquipResult.Declined("The destination container is not valid!");

            var playerId = session.CharacterId;
            var problem = PackRules.WhyNotPlaced(item, playerId);
            if (problem != null)
                return EquipResult.Declined(problem);

            var part = PartOf(item, amount);
            var moved = part ?? StackRules.GetSize(item);

            if (ontoStack && PackRules.FindStack(objects, container, item, GetTraded(), moved) is KnownObject stack)
                return EquipResult.From(await MergeStacksAsync(itemId, stack.Id, moved).ConfigureAwait(false));

            problem = PackRules.WhyNotPlacedIn(objects, container, item, playerId, GetTraded(), part != null);
            if (orSidePack && containerId == playerId && (problem != null || preferredPack != 0)
                && PackRules.FindPack(objects, container, item, GetTraded(), preferredPack) is KnownObject pack)
                containerId = pack.Id;
            else if (problem != null)
                return EquipResult.Declined(problem);

            return EquipResult.From(await PutAsync(itemId, containerId, slot, part).ConfigureAwait(false));
        }

        /// <summary>
        /// Takes some of a stack that the character carries for a new stack.
        /// retail: ItemHolder::AttemptToPlaceInContainer, ACCWeenieObject::UIAttemptSplitToContainer
        /// </summary>
        /// <param name="amount">How many go to the new stack, which has to leave some in the old one.</param>
        /// <param name="containerId">Where the new stack goes: the character's ID for its main pack, or a side pack. With none, it is the main pack,
        /// or the first side pack with room when that is full.</param>
        /// <param name="preferredPack">With no <paramref name="containerId"/>, the pack that is tried before the main pack.</param>
        public async Task<SplitResult> SplitAsync(uint itemId, int amount, uint? containerId = null, uint preferredPack = 0)
        {
            var result = Prepare(out var item, out var container);
            if (result != null)
                return new SplitResult(EquipResult.Declined(result), 0);

            var made = new TaskCompletionSource<uint>(async);
            ExpectSplit(item, amount, made);

            var split = EquipResult.From(await RequestAsync(itemId, new GameActionStackableSplitToContainer(itemId, container.Id, 0, amount)).ConfigureAwait(false));
            if (split.Outcome != InventoryOutcome.Moved)
                return new SplitResult(split, 0);

            // The server tells of the new stack before it says that the old one is smaller, or just after.
            Task told = made.Task;
            await told.WaitAsync(longestSplit).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            return new SplitResult(split, made.Task.IsCompletedSuccessfully ? made.Task.Result : 0);

            string Prepare(out KnownObject stack, out KnownObject pack)
            {
                pack = null;

                if (!objects.TryGet(itemId, out stack))
                    return "The client doesn't know of that object.";

                if (combat.IsAttackInProgress)
                    return "You cannot move or use an item while attacking";

                var player = objects.Player;
                if (player == null)
                    return "The character isn't in the world yet.";

                if (!PackRules.IsCarried(objects, stack, player.Id))
                    return $"You must first pick up the {stack.AppropriateName}";

                var most = StackRules.GetSize(stack);
                if (amount < 1 || amount >= most)
                    return $"The character can't split {amount} from the {stack.Name}: there are {most} in the stack.";

                if (containerId == null)
                {
                    pack = PackRules.FindPack(objects, player, stack, GetTraded(), preferredPack);
                    return pack == null ? PackRules.WhyNoRoom(player, stack) : null;
                }

                if (!objects.TryGet(containerId.GetValueOrDefault(), out pack))
                    return "The destination container is not valid!";

                return PackRules.WhyNotPlacedIn(objects, pack, stack, player.Id, GetTraded(), true);
            }
        }

        /// <summary>
        /// Puts a stack that the character carries, or some of it, on another of its kind: as many as there is room for.
        /// retail: ItemHolder::AttemptMerge, ACCWeenieObject::UIAttemptMerge
        /// </summary>
        /// <param name="amount">How many, or null for all of it.</param>
        /// <param name="carriedOnly">False for a drop by hand, which may be from or onto a stack that lies in the world or a chest.</param>
        public async Task<EquipResult> MergeAsync(uint itemId, uint stackId, int? amount = null, bool carriedOnly = true)
        {
            // retail: ACCWeenieObject::IsPlayerReadyToMakeInventoryRequest
            if (combat.IsAttackInProgress)
                return EquipResult.Declined("You cannot move or use an item while attacking");

            if (!objects.TryGet(itemId, out var item) || !objects.TryGet(stackId, out var stack))
                return EquipResult.Declined("The client doesn't know of that object.");

            foreach (var one in new[] { item, stack })
            {
                if (carriedOnly && !PackRules.IsCarried(objects, one, session.CharacterId))
                    return EquipResult.Declined($"You must first pick up the {one.AppropriateName}");
            }

            var problem = StackRules.WhyNotMerged(stack, item, GetTraded()) ?? WhyNotSoMany(item, amount, "move");
            if (problem != null)
                return EquipResult.Declined(problem);

            var added = StackRules.GetAmountToAdd(stack, item, amount);

            return EquipResult.From(await MergeStacksAsync(itemId, stackId, added).ConfigureAwait(false));
        }

        /// <summary>
        /// Whether the retail client would put one stack on another.
        /// </summary>
        public bool CanMerge(uint itemId, uint stackId)
        {
            return objects.TryGet(itemId, out var item) && objects.TryGet(stackId, out var stack)
                && StackRules.WhyNotMerged(stack, item, GetTraded()) == null;
        }

        /// <summary>
        /// Takes an item that isn't in the character's packs into them, as the retail client does when its player double-clicks it: one on the
        /// ground, or in the container that is open (<see cref="GroundContainer"/>).
        /// It goes on a stack of its kind that has room for all of it, and otherwise in the main pack, or in a side pack when that is full.
        /// retail: CPlayerSystem::PlaceInBackpack, ItemHolder::AttemptToPlaceInContainer
        /// </summary>
        /// <param name="preferredContainerId">The pack that is open, which is tried first, or 0.</param>
        /// <param name="amount">How many of a stack, or null for all of it.</param>
        public async Task<EquipResult> PickUpAsync(uint itemId, uint preferredContainerId = 0, int? amount = null)
        {
            // retail: ACCWeenieObject::IsPlayerReadyToMakeInventoryRequest
            if (combat.IsAttackInProgress)
                return EquipResult.Declined("You cannot move or use an item while attacking");

            if (!objects.TryGet(itemId, out var item))
                return EquipResult.Declined("The client doesn't know of that object.");

            var player = objects.Player;
            if (player == null)
                return EquipResult.Declined("The character isn't in the world yet.");

            if (item.WielderId != player.Id && PackRules.IsCarried(objects, item, player.Id))
                return EquipResult.Declined($"The {item.AppropriateName} is in the character's packs already.");

            var problem = PackRules.WhyNotPlaced(item, player.Id);
            if (problem != null)
                return EquipResult.Declined(problem);

            var part = PartOf(item, amount);
            var moved = part ?? StackRules.GetSize(item);

            if (PackRules.FindStack(objects, player, item, GetTraded(), moved) is KnownObject stack)
                return EquipResult.From(await MergeStacksAsync(itemId, stack.Id, moved).ConfigureAwait(false));

            if (PackRules.FindPack(objects, player, item, GetTraded(), preferredContainerId) is KnownObject pack)
                return EquipResult.From(await PutAsync(itemId, pack.Id, 0, part).ConfigureAwait(false));

            return EquipResult.Declined(PackRules.WhyNoRoom(player, item));
        }

        /// <summary>
        /// Wears or wields an item.
        /// retail: ACCWeenieObject::UIAttemptWield
        /// </summary>
        /// <param name="location">Where on the character.</param>
        public Task<InventoryResult> WieldAsync(uint itemId, EquipMask location)
        {
            return RequestAsync(itemId, new GameActionGetAndWieldItem(itemId, location));
        }

        /// <summary>
        /// Wears or wields an item the character carries, as the retail client does when its player uses the item.
        /// Clothing and armor go on wherever they fit, unless something worn is in the way.
        /// A weapon goes in the hand, and ammunition to its weapon: what is in the way is put in the packs first, one request at a time.
        /// More of what is there already is added to that stack, as much as there is room for.
        /// A shield goes on the arm in the same way, unless the weapon in the hand leaves no arm for it, and jewelry goes where nothing is.
        /// retail: ItemHolder::DetermineUseResult, CPlayerSystem::AutoSort, CPlayerSystem::AutoWear, CPlayerSystem::AutoWield
        /// </summary>
        /// <param name="inLeftHand">
        /// Whether to hold a weapon in the left hand or in the right one, also when it is in the other one now, or null for wherever using it puts it.
        /// </param>
        /// <param name="slot">The paper doll's slot it is dropped on, or null for a use.</param>
        /// <param name="amount">How many of a stack, or null for all of it.</param>
        /// <param name="picksUp">Whether one that lies in the world or a chest is picked up into its place.</param>
        public async Task<EquipResult> EquipAsync(uint itemId, bool? inLeftHand = null, EquipMask? slot = null, int? amount = null, bool picksUp = false)
        {
            var playerId = session.CharacterId;

            // retail: ACCWeenieObject::IsPlayerReadyToMakeInventoryRequest
            if (combat.IsAttackInProgress)
                return EquipResult.Declined("You cannot move or use an item while attacking");

            for (var round = 0; ; round++)
            {
                if (!objects.TryGet(itemId, out var item))
                    return EquipResult.Declined("The character doesn't carry that.");

                if (!PackRules.IsCarried(objects, item, playerId))
                {
                    if (!picksUp)
                        return EquipResult.Declined("The character doesn't carry that.");

                    // Looked at before anything is moved out of its way.
                    if (PackRules.WhyNotPlaced(item, playerId) is { } refusal)
                        return EquipResult.Declined(refusal);
                }

                if (item.WielderId == playerId && (slot == null || (item.WieldLocation & slot.Value) != 0)
                    && (inLeftHand == null || inLeftHand == ((item.WieldLocation & EquipMask.Shield) != 0)))
                    return EquipResult.Declined($"The {item.AppropriateName} is already being worn");

                var valid = item.Weenie.ValidLocations ?? EquipMask.None;
                var isMelee = (valid & EquipMask.MeleeWeapon) != 0;

                if (slot is EquipMask dropped && (valid & dropped) == 0 && !(dropped == EquipMask.Shield && isMelee))
                    return EquipResult.Declined(null);

                var wielded = objects.GetWielded(playerId);
                wielded.RemoveAll(worn => worn.Id == itemId);

                // retail: anything with a use in combat, a caster, or an item marked to be wielded when used goes to the hand.
                var isForTheHand = (item.Weenie.CombatUse ?? CombatUse.None) != CombatUse.None || (item.Weenie.Type & ItemType.Caster) != 0 ||
                    (item.Weenie.ObjectFlags & ObjectDescriptionFlag.WieldOnUse) != 0;

                WieldStep step;

                if (!isForTheHand && inLeftHand == null && (valid & WornInLayers) != 0)
                {
                    // retail: nothing may be worn over the same layer of the same part of the body.
                    var under = LayerInTheWay(wielded, item, valid);
                    if (under == null)
                        // The whole of where it may go: the server works out which parts it covers.
                        return EquipResult.From(await WieldAsync(itemId, valid).ConfigureAwait(false));

                    // Armor dropped on the paper doll takes the place of what is there.
                    if (slot == null || (slot.Value & ArmorSlots) == 0)
                        return EquipResult.Declined($"You must remove your {under.AppropriateName} to wear that");

                    step = WieldStep.PutAway(under);
                }
                else
                {
                    // A melee weapon dropped on a slot goes to that hand; otherwise it is what is asked for, or up to the weapon.
                    var toLeft = isMelee && slot != null ? slot == EquipMask.Shield : inLeftHand;

                    step = isForTheHand || inLeftHand != null
                        ? WieldRules.GetNextStep(item, wielded, trade.GetOwnItems(), combat.Mode != CombatMode.NonCombat, toLeft)
                        : WieldRules.GetJewelryStep(item, wielded, slot);
                }

                if (step.Problem != null)
                    return EquipResult.Declined(step.Problem);

                if (step.Stack != null)
                    return EquipResult.From(await MergeStacksAsync(itemId, step.Stack.Id, StackRules.GetAmountToAdd(step.Stack, item, PartOf(item, amount))).ConfigureAwait(false));

                if (step.Blocker == null)
                {
                    return EquipResult.From(await (PartOf(item, amount) is int part
                        ? RequestAsync(itemId, new GameActionStackableSplitToWield(itemId, step.Location, part))
                        : WieldAsync(itemId, step.Location)).ConfigureAwait(false));
                }

                if (round >= MostUnblocking)
                    return EquipResult.Declined($"The {step.Blocker.Name} is still in the way of the {item.AppropriateName}.");

                // retail: CPlayerSystem::AutoWield says why there is no room first, and then one line about the move, which the wielding is
                // tried again after. A pickup that is declined here has nothing sent, so it is done at once.
                var moving = $"Moving {step.Blocker.AppropriateName} to your backpack";
                var pickUp = PickUpAsync(step.Blocker.Id);
                if (pickUp.IsCompletedSuccessfully && pickUp.Result.Outcome == InventoryOutcome.Declined)
                {
                    Moving?.Invoke(pickUp.Result.Message);
                    return EquipResult.Declined($"{moving} - cannot unwield the {step.Blocker.AppropriateName}");
                }

                Moving?.Invoke(moving);
                var moved = await pickUp.ConfigureAwait(false);
                if (moved.Outcome != InventoryOutcome.Moved)
                    return moved;
            }
        }

        /// <summary>
        /// Whether the character may wear or wield an item as things stand. retail: CPlayerSystem::AutoWieldIsLegal
        /// </summary>
        public bool IsWieldLegal(uint itemId)
        {
            return objects.TryGet(itemId, out var item)
                && WieldRules.WhyNotWielded(item, objects.GetWielded(session.CharacterId), combat.Mode != CombatMode.NonCombat) == null;
        }

        /// <summary>
        /// Whether an item can be put on over what the character wears. retail: CPlayerSystem::AutoWearIsLegal
        /// </summary>
        public bool IsWearLegal(uint itemId)
        {
            if (!objects.TryGet(itemId, out var item))
                return false;

            var valid = item.Weenie.ValidLocations ?? EquipMask.None;
            return (valid & WornInLayers) != 0 && LayerInTheWay(objects.GetWielded(session.CharacterId), item, valid) == null;
        }

        // Nothing goes over the same layer of the same part of the body.
        private static KnownObject LayerInTheWay(List<KnownObject> wielded, KnownObject item, EquipMask valid)
        {
            return wielded.Find(worn => worn.Id != item.Id && (worn.WieldLocation & WornInLayers) != 0
                && (((worn.Weenie.Priority ?? 0) & (item.Weenie.Priority ?? 0)) != 0 || (worn.WieldLocation & valid & EquipMask.Cloak) != 0));
        }

        /// <summary>
        /// Takes off something the character wears or wields, into its packs, as the retail client does when its player uses the item.
        /// retail: CPlayerSystem::PlaceInBackpack
        /// </summary>
        public async Task<EquipResult> UnequipAsync(uint itemId, uint preferredContainerId = 0, int? amount = null)
        {
            var playerId = session.CharacterId;

            if (!objects.TryGet(itemId, out var item) || item.WielderId != playerId)
                return EquipResult.Declined("The character isn't wearing or wielding that.");

            return await PickUpAsync(itemId, preferredContainerId, amount).ConfigureAwait(false);
        }

        /// <summary>
        /// What the character wears and wields now. <see cref="WearAsync"/> changes back into it.
        /// </summary>
        public List<OutfitItem> GetOutfit()
        {
            var outfit = new List<OutfitItem>();

            foreach (var worn in objects.GetWielded(session.CharacterId))
                outfit.Add(new OutfitItem(worn.Id, WieldRules.IsInLeftHand(worn)));

            return outfit;
        }

        /// <summary>
        /// Changes into an outfit: takes off everything else, and then puts on what isn't on yet.
        /// The retail client has nothing like it. Its player would move each item as this does, and what goes out for each is the same.
        /// </summary>
        /// <param name="cancellationToken">Leaves the rest as it is.</param>
        /// <returns>What couldn't be moved, and why. The rest is done all the same.</returns>
        public async Task<List<(uint ItemId, EquipResult Result)>> WearAsync(IReadOnlyCollection<OutfitItem> outfit, CancellationToken cancellationToken = default)
        {
            var playerId = session.CharacterId;
            var problems = new List<(uint, EquipResult)>();

            foreach (var worn in objects.GetWielded(playerId))
            {
                // A weapon that belongs in the other hand comes off as well: the two may have to change places.
                if (!outfit.Contains(new OutfitItem(worn.Id, WieldRules.IsInLeftHand(worn))))
                    await MoveOneAsync(worn.Id, () => UnequipAsync(worn.Id)).ConfigureAwait(false);
            }

            // What the left hand may hold depends on what is in the right one.
            foreach (var item in outfit.OrderBy(item => item.InLeftHand))
            {
                if (!objects.TryGet(item.ItemId, out var known) || known.WielderId != playerId)
                    await MoveOneAsync(item.ItemId, () => EquipAsync(item.ItemId, item.InLeftHand ? true : null)).ConfigureAwait(false);
            }

            return problems;

            async Task MoveOneAsync(uint itemId, Func<Task<EquipResult>> move)
            {
                EquipResult result;

                do
                {
                    // Something else may be moving an item too, and there is one request at a time.
                    await WhenIdleAsync(cancellationToken).ConfigureAwait(false);
                    result = await move().WaitAsync(cancellationToken).ConfigureAwait(false);
                }
                while (result.Outcome == InventoryOutcome.Busy);

                if (result.Outcome != InventoryOutcome.Moved)
                    problems.Add((itemId, result));
            }
        }

        /// <summary>
        /// Drops an item that the character carries on the ground, or some of a stack.
        /// retail: ItemHolder::AttemptPlaceIn3D, ACCWeenieObject::UIAttemptPutIn3D, ACCWeenieObject::UIAttemptSplitTo3D
        /// </summary>
        /// <param name="amount">How many of a stack, or null for all of it.</param>
        public async Task<EquipResult> DropAsync(uint itemId, int? amount = null)
        {
            // retail: ACCWeenieObject::IsPlayerReadyToMakeInventoryRequest
            if (combat.IsAttackInProgress)
                return EquipResult.Declined("You cannot move or use an item while attacking");

            if (!objects.TryGet(itemId, out var item))
                return EquipResult.Declined("The client doesn't know of that object.");

            var problem = WhyNotLetGo(item) ?? WhyNotSoMany(item, amount, "drop");
            if (problem != null)
                return EquipResult.Declined(problem);

            if (world != null && world.Read(body => !CharacterWorld.IsOnGround(body)))
                return EquipResult.Declined("You cannot do that in mid air");

            if (amount is int part && part < StackRules.GetSize(item))
            {
                ExpectSplit(item, part);
                return EquipResult.From(await RequestAsync(itemId, new GameActionStackableSplitTo3D(itemId, part)).ConfigureAwait(false));
            }

            return EquipResult.From(await RequestAsync(itemId, new GameActionDropItem(itemId)).ConfigureAwait(false));
        }

        /// <summary>
        /// Why the retail client wouldn't drop an item or give it away, or null.
        /// retail: ItemHolder::AttemptPlaceIn3D
        /// </summary>
        private string WhyNotLetGo(KnownObject item)
        {
            if (!PackRules.IsCarried(objects, item, session.CharacterId))
                return $"You must first pick up the {item.AppropriateName}";

            if (Array.IndexOf(GetTraded(), item.Id) >= 0)
                return $"You are trading the {item.AppropriateName}, it cannot be dropped";

            return null;
        }

        private uint[] GetTraded()
        {
            var listed = ListedItems;
            return listed.Length == 0 ? trade.GetOwnItems() : [.. trade.GetOwnItems(), .. listed];
        }

        private static string WhyNotSoMany(KnownObject item, int? amount, string verb)
        {
            var most = StackRules.GetSize(item);

            return amount < 1 || amount > most ? $"The character can't {verb} {amount} of the {item.Name}: there are {most} in the stack." : null;
        }

        /// <summary>
        /// Gives an item the character carries to a creature or another player, as the retail client does when its player drops the item on them.
        /// Whoever gets a stack may take fewer than it is given: many of the game's own characters take one.
        /// Giving to a vendor isn't here, because the retail client sells to one instead.
        /// retail: ItemHolder::AttemptPlaceIn3D, ACCWeenieObject::UIAttemptGive
        /// </summary>
        /// <param name="amount">How many of a stack, or null for all of it.</param>
        public async Task<EquipResult> GiveAsync(uint itemId, uint targetId, int? amount = null)
        {
            var playerId = session.CharacterId;

            // retail: ACCWeenieObject::IsPlayerReadyToMakeInventoryRequest
            if (combat.IsAttackInProgress)
                return EquipResult.Declined("You cannot move or use an item while attacking");

            if (!objects.TryGet(itemId, out var item))
                return EquipResult.Declined("The client doesn't know of that object.");

            if (targetId == playerId)
                return EquipResult.Declined($"The retail client puts the {item.AppropriateName} in the main pack when it is given to the character itself: move it there instead.");

            var problem = WhyNotLetGo(item);
            if (problem != null)
                return EquipResult.Declined(problem);

            if (!objects.TryGet(targetId, out var target))
                return EquipResult.Declined("The client doesn't know of the target.");

            problem = WhyNotGivenTo(item, target) ?? WhyNotSoMany(item, amount, "give");
            if (problem != null)
                return EquipResult.Declined(problem);

            // retail: ItemHolder::GetObjectSplitSize
            return EquipResult.From(await RequestAsync(itemId, new GameActionGiveObjectRequest(targetId, itemId, amount ?? StackRules.GetSize(item))).ConfigureAwait(false));
        }

        /// <summary>
        /// Why the retail client wouldn't give an item to someone, or null.
        /// </summary>
        private string WhyNotGivenTo(KnownObject item, KnownObject target)
        {
            if ((target.Weenie.ObjectFlags & ObjectDescriptionFlag.Vendor) != 0)
                return $"The retail client sells the {item.AppropriateName} when it is given to a vendor: sell it there instead.";

            if ((target.Weenie.ObjectFlags & ObjectDescriptionFlag.Player) != 0 && character.HasOption(CharacterOptions1.DragItemOnPlayerOpensSecureTrade))
                return $"The retail client offers the {item.AppropriateName} in a trade while the option DragItemOnPlayerOpensSecureTrade is on: offer it there instead.";

            if (target.Weenie.Type != ItemType.Creature)
                return $"Cannot give {item.AppropriateName} to {target.AppropriateName}";

            return null;
        }

        // How many of a stack are meant when that isn't all of it, and otherwise null.
        private static int? PartOf(KnownObject item, int? amount)
        {
            return amount > 0 && amount < StackRules.GetSize(item) ? amount : null;
        }

        private Task<InventoryResult> PutAsync(uint itemId, uint containerId, uint slot, int? part)
        {
            if (part is not int some)
                return PutInContainerAsync(itemId, containerId, slot);

            if (objects.TryGet(itemId, out var item))
                ExpectSplit(item, some);

            return RequestAsync(itemId, new GameActionStackableSplitToContainer(itemId, containerId, (int)slot, some));
        }

        // Noted only while no request is out, so that a split that is refused as busy doesn't take the place of the one before it, and not over
        // one whose new stack is still waited for.
        private void ExpectSplit(KnownObject item, int amount, TaskCompletionSource<uint> made = null)
        {
            lock (gate)
            {
                if (pending != null || made == null && splitStack != null && timeProvider.GetElapsedTime(splitSince) <= longestSplit)
                    return;

                splitClassId = item.Weenie.ClassId;
                splitSize = (uint)amount;
                splitSince = timeProvider.GetTimestamp();
                splitStack = made;
            }
        }

        private void ForgetSplit()
        {
            splitSize = 0;
            splitStack = null;
        }

        private Task<InventoryResult> MergeStacksAsync(uint itemId, uint stackId, int amount)
        {
            var request = RequestAsync(itemId, new GameActionStackableMerge(itemId, stackId, amount));

            if (!request.IsCompletedSuccessfully || request.Result.Outcome != InventoryOutcome.Busy)
                Merging?.Invoke(itemId, stackId);

            return request;
        }

        /// <summary>
        /// Takes the server's answers.
        /// </summary>
        internal void Process(ArrivedMessage message)
        {
            switch ((GameMessageOpcode)message.Opcode)
            {
                // retail: ACCWeenieObject::Remove
                case GameMessageOpcode.InventoryRemoveObject:
                    if (message.TryRead(out GameMessageInventoryRemoveObject removed))
                        Complete(removed.ObjectId, new InventoryResult(InventoryOutcome.Moved, WeenieError.None));

                    break;

                // An item put on a stack of its kind isn't moved: the server changes the stacks' sizes.
                // retail: ACCWeenieObject::ServerSaysSetStackSize
                case GameMessageOpcode.SetStackSize:
                    if (message.TryRead(out GameMessageSetStackSize stack))
                        Complete(stack.ObjectId, new InventoryResult(InventoryOutcome.Moved, WeenieError.None));

                    break;

                case GameMessageOpcode.ObjectCreate:
                    if (message.Data.Length >= 8)
                        OnCreated(BinaryPrimitives.ReadUInt32LittleEndian(message.Data.Slice(4)));

                    break;

                // retail: ACCWeenieObject::ServerSaysMoveItem ends the request if it was for this item.
                case GameMessageOpcode.GameEvent:
                    if (ItemMove.TryRead(message, out var move))
                        Complete(move.ItemId, new InventoryResult(InventoryOutcome.Moved, WeenieError.None));
                    else if (message.TryReadEvent(out GameEventInventoryServerSaveFailed failed))
                        Fail(failed.Error);
                    else if (message.EventType() == GameEventType.ApproachVendor)
                        Complete(message.FirstEventField(), new InventoryResult(InventoryOutcome.Moved, WeenieError.None));
                    else if (message.TryReadEvent(out GameEventWeenieError reported))
                        Note(reported.Error);
                    else if (message.TryReadEvent(out GameEventWeenieErrorWithString reportedWithText))
                        Note((WeenieError)reportedWithText.Error);

                    break;
            }
        }

        /// <summary>
        /// Takes a thing the server tells of for the new stack of a split, when it is of that kind and size and not told of too late.
        /// retail: ACCWeenieObject::DeclareValid, which goes by the same two
        /// </summary>
        private void OnCreated(uint objectId)
        {
            TaskCompletionSource<uint> made;

            lock (gate)
            {
                if (splitSize == 0 || timeProvider.GetElapsedTime(splitSince) > longestSplit || !objects.TryGet(objectId, out var known)
                    || known.Weenie.ClassId != splitClassId || known.StackSize != splitSize || objectId == pendingItem)
                    return;

                made = splitStack;
                ForgetSplit();
            }

            made?.TrySetResult(objectId);
            SplitMade?.Invoke(objectId);
        }

        /// <summary>
        /// Counts a purchase or a sale as the one request there can be. The server answers it with what the vendor now has, or refuses it as it
        /// refuses to move an item.
        /// retail: ACCWeenieObject::RecordRequest with the vendor and IR_SHOP_EVENT, gmVendorUI::OpenVendor
        /// </summary>
        /// <param name="answer">Done when the server has answered.</param>
        /// <returns>False when another request is waiting for its answer.</returns>
        internal bool TryBeginShopRequest(uint vendorId, out Task<InventoryResult> answer)
        {
            var request = TryBegin(vendorId, Request.None);
            answer = request?.Task;
            return request != null;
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
                splitStack?.TrySetCanceled();
                ForgetSplit();
            }

            abandoned?.TrySetCanceled();
        }

        private Task<InventoryResult> RequestAsync<T>(uint itemId, in T action) where T : IGameAction<T>
        {
            var request = TryBegin(itemId, KindOf(itemId, action));
            if (request == null)
                return Task.FromResult(new InventoryResult(InventoryOutcome.Busy, WeenieError.None));

            try
            {
                session.SendAction(action);
            }
            catch
            {
                Reset();
                throw;
            }

            return request.Task;
        }

        private Request KindOf(uint itemId, object action)
        {
            // Loose in the world, which a refusal words as picking up or moving.
            var isInWorld = objects.TryGet(itemId, out var item) && item.ContainerId == 0 && item.WielderId == 0;

            return action switch
            {
                GameActionStackableMerge => Request.Merge,
                GameActionStackableSplitToContainer or GameActionStackableSplitTo3D => Request.Split,
                GameActionPutItemInContainer => isInWorld ? Request.PickUp : Request.PutInContainer,
                GameActionDropItem => isInWorld ? Request.Move : Request.Drop,
                GameActionGetAndWieldItem or GameActionStackableSplitToWield => Request.Wield,
                GameActionGiveObjectRequest => Request.Give,
                _ => Request.None,
            };
        }

        /// <summary>
        /// Begins a request, or returns null when one is waiting for its answer.
        /// </summary>
        private TaskCompletionSource<InventoryResult> TryBegin(uint objectId, Request kind)
        {
            lock (gate)
            {
                if (pending != null)
                    return null;

                pending = new TaskCompletionSource<InventoryResult>(async);
                pendingItem = objectId;
                pendingRequest = kind;
                pendingSince = timeProvider.GetTimestamp();
                reportedError = WeenieError.None;
                return pending;
            }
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

        private void Note(WeenieError error)
        {
            lock (gate)
                reportedError = error;
        }

        /// <summary>
        /// The server's refusal is taken to be about the request in hand, whichever item it names.
        /// ACE often gives no reason in the refusal, having reported it just before.
        /// retail: the InventoryServerSaveFailed case in the event dispatch, ACCWeenieObject::ServerSaysAttemptFailed
        /// </summary>
        private void Fail(WeenieError error)
        {
            TaskCompletionSource<InventoryResult> answered;
            uint itemId;
            Request request;

            lock (gate)
            {
                answered = pending;
                itemId = pendingItem;
                request = pendingRequest;
                pending = null;
                pendingItem = 0;

                // A split that is refused makes no stack, so one of its kind and size told of later isn't it.
                if (request == Request.Split)
                    ForgetSplit();
            }

            // The retail client words its line by the refusal's own code, whatever was reported before it.
            var message = FailureMessage(itemId, request, error);
            var reported = error == WeenieError.None && reportedError != WeenieError.None;
            if (reported)
                error = reportedError;

            answered?.TrySetResult(new InventoryResult(InventoryOutcome.Refused, error, message) { Reported = reported });
        }

        // retail: ACCWeenieObject::ServerSaysAttemptFailed
        private string FailureMessage(uint itemId, Request request, WeenieError error)
        {
            if (!objects.TryGet(itemId, out var item))
                return null;

            var refused = request switch
            {
                Request.Merge => $"The {item.PluralName} can't be merged",
                Request.Split => $"The {item.PluralName} can't be split",
                Request.Move => $"The {item.AppropriateName} can't be moved",
                Request.PickUp => $"The {item.AppropriateName} can't be picked up",
                Request.PutInContainer => $"The {item.AppropriateName} can't be put in the container",
                Request.Drop => $"The {item.AppropriateName} can't be dropped",
                Request.Wield => $"The {item.AppropriateName} can't be wielded",
                Request.Give => $"The {item.AppropriateName} can't be given",
                _ => null
            };

            if (refused == null)
                return null;

            return refused + (int)error switch
            {
                0x2A => " - you are too encumbered",
                0x1D => " - you're too busy",
                0x20 => " - you must control both objects",
                0x28 => " - the item is under someone else's control",
                0x36 => " - action cancelled",
                >= 0x37 and <= 0x39 => " - unable to move to object",
                1006 => " - the container is closed",
                _ => string.Empty
            };
        }
    }
}
