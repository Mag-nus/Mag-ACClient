using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// The character's house: what it costs to keep, paying that, and who may come in.<para />
    /// Its chests and hooks are containers like any other (<see cref="GroundContainer"/>, <see cref="Inventory"/>).<para />
    /// The server answers a change to the guest list with a line of text alone, and its wording is the server's own. So the list itself is asked for
    /// right after each change, as a player does with "@house guest list", and tells what came of it.
    /// </summary>
    public sealed partial class Housing
    {
        // The answers to a payment in the retail captures took 0.2 s at most.
        private static readonly TimeSpan longestPayment = TimeSpan.FromSeconds(5);

        // How much later than its answer to the use the server may still tell what a sign says.
        // In 9 of the retail captures' 35 it came after the answer, and right after it.
        private static readonly TimeSpan afterAnswer = TimeSpan.FromSeconds(1);

        private readonly ClientSession session;
        private readonly ObjectTable objects;
        private readonly Inventory inventory;
        private readonly ItemUse itemUse;
        private readonly Trade trade;
        private readonly TimeProvider timeProvider;
        private readonly Lock gate = new Lock();

        // One thing is asked for at a time: the answers don't say what they are for.
        private readonly SemaphoreSlim turn = new SemaphoreSlim(1);

        private HouseData? own;
        private GameEventHouseProfile? lastProfile;
        private long profileVersion;

        private uint signId;
        private TaskCompletionSource<HouseProfile> read;
        private TaskCompletionSource<(HouseAccess? Access, WeenieError Error)> listed;

        // The first line of text and the first error the server gave since the last request, which is how it says why it didn't do something.
        private string line;
        private WeenieError refusal;

        internal Housing(ClientSession session, ObjectTable objects, Inventory inventory, ItemUse itemUse, Trade trade, TimeProvider timeProvider)
        {
            this.session = session;
            this.objects = objects;
            this.inventory = inventory;
            this.itemUse = itemUse;
            this.trade = trade;
            this.timeProvider = timeProvider;
        }

        /// <summary>
        /// The character's house, or null without one. The server tells of it when the character enters the world.
        /// retail: gmHouseUI::Update
        /// </summary>
        public HouseData? Own
        {
            get
            {
                lock (gate)
                    return own;
            }
        }

        /// <summary>
        /// What the sign of a house said that the server last told of, or null.
        /// </summary>
        public GameEventHouseProfile? LastProfile
        {
            get
            {
                lock (gate)
                    return lastProfile;
            }
        }

        /// <summary>
        /// Goes up each time the server tells what a house's sign says.
        /// </summary>
        public long ProfileVersion => Interlocked.Read(ref profileVersion);

        /// <summary>
        /// How long the rent for a house lasts: 90 days for an apartment, and 30 for any other.
        /// retail: HouseSystem::GetRentPeriod
        /// </summary>
        public static TimeSpan GetRentPeriod(HouseType type)
        {
            return TimeSpan.FromDays(type == HouseType.Apartment ? 90 : 30);
        }

        /// <summary>
        /// When rent is next due: at the end of this period, or of the next one when this one is paid for.
        /// retail: gmHouseUI::DisplayRentTimes
        /// </summary>
        public static DateTimeOffset GetRentDue(in HouseData house)
        {
            var isPaid = house.MaintenanceFree || house.Rent.All(cost => cost.Paid >= cost.Amount);
            return DateTimeOffset.FromUnixTimeSeconds(house.RentTime) + GetRentPeriod(house.Type) * (isPaid ? 2 : 1);
        }

        /// <summary>
        /// Whether something that belongs to a house is its sign, going by what those of the retail captures are.
        /// A house's chests and hooks are containers, and its doors and portals have types of their own.
        /// </summary>
        internal static bool IsSign(KnownObject known)
        {
            return known.Weenie.Type == ItemType.None && known.Weenie.Usable == Usable.Remote;
        }

        /// <summary>
        /// The sign of the character's own house, when it is near, or null.
        /// </summary>
        public KnownObject FindOwnSign()
        {
            var playerId = session.CharacterId;

            foreach (var entry in ObjectSearch.GetNearby(objects))
            {
                if (entry.Object.Weenie.HouseOwnerId == playerId && playerId != 0 && IsSign(entry.Object))
                    return entry.Object;
            }

            return null;
        }

        /// <summary>
        /// The chests and hooks of the character's own house that are near, nearest first.
        /// </summary>
        public List<(KnownObject Object, float? Distance)> FindOwnContainers()
        {
            var playerId = session.CharacterId;

            return ObjectSearch.GetNearby(objects).FindAll(entry => playerId != 0 && entry.Object.IsContainer && entry.Object.Weenie.HouseOwnerId == playerId);
        }

        /// <summary>
        /// Reads the sign of a house. The server walks the character over to one that is near.
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        /// <returns>The server's answer, and what the sign says when it could be read.</returns>
        public async Task<(UseResult Answer, HouseProfile? Profile)> ReadSignAsync(uint objectId, CancellationToken cancellationToken = default)
        {
            await turn.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                return await ReadAsync(objectId, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                turn.Release();
            }
        }

        /// <summary>
        /// Pays all that is owed for this period of a house's rent, with what the character has in its packs.
        /// retail: gmSlumlordUI::MakePayment
        /// </summary>
        /// <param name="objectId">The sign of the house.</param>
        /// <param name="forOthers">Whether to pay for a house that is somebody else's. The retail client's player is asked before that.</param>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> PayRentAsync(uint objectId, bool forOthers = false, CancellationToken cancellationToken = default)
        {
            await turn.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                var (answer, profile) = await ReadAsync(objectId, cancellationToken).ConfigureAwait(false);
                if (profile is not HouseProfile house)
                    return answer;

                if (house.OwnerId == 0)
                    return UseResult.Declined("Nobody owns that house");

                if (house.OwnerId != session.CharacterId && !forOthers)
                    return UseResult.Declined($"That house is {house.OwnerName}'s");

                if (house.MaintenanceFree || house.Rent.All(cost => cost.Paid >= cost.Amount))
                    return UseResult.Declined("The rent for this period is paid already");

                var traded = trade.GetOwnItems();
                var payment = RentPayment.Choose(house.Rent, ObjectSearch.GetPacked(objects).Where(thing => Array.IndexOf(traded, thing.Id) < 0), out var missing);
                if (missing != null)
                    return UseResult.Declined($"The character is short of {missing}");

                var ids = new uint[payment.Count];

                for (var i = 0; i < ids.Length; i++)
                {
                    var (stack, amount) = payment[i];
                    ids[i] = stack.Id;

                    // The server takes what it needs of a stack, but it chooses the order, and rounds trade notes up.
                    // Of several things, each is sent as just what is owed.
                    // retail: gmSlumlordUI::AcceptDragObject, "Splitting the %s before adding to housing panel"
                    if (ids.Length == 1 || amount == StackRules.GetSize(stack))
                        continue;

                    var split = await inventory.SplitAsync(stack.Id, amount).WaitAsync(cancellationToken).ConfigureAwait(false);
                    if (split.StackId == 0)
                        return UseResult.Declined(split.Result.Message ?? $"The {stack.Name} couldn't be split");

                    ids[i] = split.StackId;
                }

                var paid = new TaskCompletionSource<HouseProfile>(TaskCreationOptions.RunContinuationsAsynchronously);

                lock (gate)
                {
                    signId = objectId;
                    read = paid;
                    line = null;
                    refusal = WeenieError.None;
                }

                session.SendAction(new GameActionRentHouse(objectId, ids));

                try
                {
                    house = await paid.Task.WaitAsync(longestPayment, timeProvider, cancellationToken).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    return GetRefusal("The server didn't take the payment");
                }

                return house.Rent.All(cost => cost.Paid >= cost.Amount) ? UseResult.Done : UseResult.Refused("The server took only a part of the payment");
            }
            finally
            {
                lock (gate)
                    read = null;

                turn.Release();
            }
        }

        /// <summary>
        /// Asks who may come into the character's house.
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public Task<(UseResult Answer, HouseAccess? Access)> GetAccessAsync(CancellationToken cancellationToken = default)
        {
            return ChangeAsync(null, null, cancellationToken);
        }

        /// <summary>
        /// Puts somebody on the guest list, or takes them off it.
        /// </summary>
        public Task<UseResult> SetGuestAsync(string name, bool isAllowed, CancellationToken cancellationToken = default)
        {
            return ConfirmAsync(() =>
            {
                if (isAllowed)
                    session.SendAction(new GameActionAddPermanentGuest(name));
                else
                    session.SendAction(new GameActionRemovePermanentGuest(name));
            }, access => FindGuest(access, name).HasValue == isAllowed, cancellationToken);
        }

        /// <summary>
        /// Lets somebody use the house's chests, or no longer. Whoever may is a guest too.
        /// </summary>
        public Task<UseResult> SetStorageAsync(string name, bool isAllowed, CancellationToken cancellationToken = default)
        {
            return ConfirmAsync(() => session.SendAction(new GameActionChangeStoragePermission(name, isAllowed)),
                access => (FindGuest(access, name)?.HasStorageAccess ?? false) == isAllowed, cancellationToken);
        }

        /// <summary>
        /// Puts the character's allegiance on the guest list, or takes it off.
        /// </summary>
        public Task<UseResult> SetAllegianceAsync(bool isAllowed, CancellationToken cancellationToken = default)
        {
            return ConfirmAsync(() => session.SendAction(new GameActionModifyAllegianceGuestPermission(isAllowed)),
                access => access.Flags.HasFlag(HARBitfield.AllegianceGuests) == isAllowed, cancellationToken);
        }

        /// <summary>
        /// Lets the character's allegiance use the house's chests, or no longer.
        /// </summary>
        public Task<UseResult> SetAllegianceStorageAsync(bool isAllowed, CancellationToken cancellationToken = default)
        {
            return ConfirmAsync(() => session.SendAction(new GameActionModifyAllegianceStoragePermission(isAllowed)),
                access => access.Flags.HasFlag(HARBitfield.AllegianceStorage) == isAllowed, cancellationToken);
        }

        /// <summary>
        /// Opens the house to everyone, or to its guests alone.
        /// </summary>
        public Task<UseResult> SetOpenAsync(bool isOpen, CancellationToken cancellationToken = default)
        {
            return ConfirmAsync(() => session.SendAction(new GameActionSetOpenHouseStatus(isOpen)),
                access => access.Flags.HasFlag(HARBitfield.OpenHouse) == isOpen, cancellationToken);
        }

        /// <summary>
        /// Shows the hooks that have nothing on them, or hides them. While they are shown a hook is opened by using it, and else what is on it is
        /// used.
        /// A retail server only changed the hooks, so nothing but the lack of a house is known to have gone wrong.
        /// </summary>
        public Task<UseResult> ShowHooksAsync(bool areShown, CancellationToken cancellationToken = default)
        {
            return ConfirmAsync(() => session.SendAction(new GameActionSetHooksVisibility(areShown)), _ => true, cancellationToken);
        }

        internal void Process(ArrivedMessage message)
        {
            switch (message.EventType())
            {
                case GameEventType.HouseData:
                    if (message.TryReadEvent(out GameEventHouseData data))
                    {
                        lock (gate)
                            own = data.Data;
                    }

                    break;

                // The character has no house, or no longer, whatever the reason given.
                // retail: CM_House::DispatchUI_Recv_HouseStatus, CM_House::DispatchUI_Recv_HouseTransaction, gmHouseUI::RecvNotice_FailedHouseTransaction
                case GameEventType.HouseStatus:
                case GameEventType.HouseTransaction:
                    lock (gate)
                        own = null;

                    break;

                case GameEventType.UpdateRentPayment:
                    if (message.TryReadEvent(out GameEventUpdateRentPayment payment))
                    {
                        lock (gate)
                            own = own is HouseData paid ? paid with { Rent = payment.Rent } : null;
                    }

                    break;

                // Nothing is paid yet of a new period's rent.
                // retail: gmHouseUI::RecvNotice_UpdateRentTime
                case GameEventType.UpdateRentTime:
                    if (message.TryReadEvent(out GameEventUpdateRentTime time))
                    {
                        lock (gate)
                            own = own is HouseData begun ? begun with { RentTime = time.RentTime, Rent = begun.Rent.Select(cost => cost with { Paid = 0 }).ToArray() } : null;
                    }

                    break;

                case GameEventType.HouseProfile:
                    if (message.TryReadEvent(out GameEventHouseProfile profile))
                    {
                        lock (gate)
                        {
                            lastProfile = profile;
                            profileVersion++;

                            if (profile.SlumlordId == signId)
                                read?.TrySetResult(profile.Profile);
                        }
                    }

                    break;

                case GameEventType.UpdateHAR:
                    if (message.TryReadEvent(out GameEventUpdateHAR update))
                    {
                        lock (gate)
                            listed?.TrySetResult((update.Access, WeenieError.None));
                    }

                    break;

                case GameEventType.WeenieError:
                    if (message.TryReadEvent(out GameEventWeenieError error))
                    {
                        lock (gate)
                        {
                            // With these the list doesn't come either.
                            if (error.Error is WeenieError.YouMustOwnHouseToUseCommand or WeenieError.OnlyHouseOwnerCanUseCommand)
                                listed?.TrySetResult((null, error.Error));
                            else if (refusal == WeenieError.None)
                                refusal = error.Error;
                        }
                    }

                    break;

                default:
                    if (message.TryRead(out GameMessageServerMessage said) && said.Type == ChatMessageType.Broadcast)
                    {
                        lock (gate)
                            line ??= said.Text;
                    }

                    break;
            }
        }

        /// <summary>
        /// Forgets the house of a stay in the world that is over.
        /// </summary>
        internal void Reset()
        {
            lock (gate)
            {
                own = null;
                lastProfile = null;
                read?.TrySetCanceled();
                listed?.TrySetCanceled();
            }
        }

        private async Task<(UseResult Answer, HouseProfile? Profile)> ReadAsync(uint objectId, CancellationToken cancellationToken)
        {
            if (!objects.TryGet(objectId, out var sign))
                return (UseResult.Declined("The client doesn't know of that object."), null);

            var reading = new TaskCompletionSource<HouseProfile>(TaskCreationOptions.RunContinuationsAsynchronously);

            lock (gate)
            {
                signId = objectId;
                read = reading;
            }

            var answer = await itemUse.UseAsync(objectId, cancellationToken).ConfigureAwait(false);
            if (!answer.Succeeded)
                return (answer, null);

            try
            {
                return (answer, await reading.Task.WaitAsync(afterAnswer, timeProvider, cancellationToken).ConfigureAwait(false));
            }
            catch (TimeoutException)
            {
                return (UseResult.Refused($"The server didn't tell what the {sign.Name} says about a house"), null);
            }
        }

        private async Task<UseResult> ConfirmAsync(Action change, Func<HouseAccess, bool> isDone, CancellationToken cancellationToken)
        {
            return (await ChangeAsync(change, isDone, cancellationToken).ConfigureAwait(false)).Answer;
        }

        /// <summary>
        /// Makes a change, or none, and has the server list who may come in.
        /// </summary>
        /// <param name="isDone">Whether the list is as it was to become.</param>
        private async Task<(UseResult Answer, HouseAccess? Access)> ChangeAsync(Action change, Func<HouseAccess, bool> isDone, CancellationToken cancellationToken)
        {
            await turn.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                var list = new TaskCompletionSource<(HouseAccess? Access, WeenieError Error)>(TaskCreationOptions.RunContinuationsAsynchronously);

                lock (gate)
                {
                    listed = list;
                    line = null;
                    refusal = WeenieError.None;
                }

                change?.Invoke();
                session.SendAction(new GameActionRequestFullGuestList());

                var (access, error) = await list.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                if (access is not HouseAccess now)
                    return (new UseResult(true, error, null), null);

                return (isDone == null || isDone(now) ? UseResult.Done : GetRefusal("The server didn't change it"), now);
            }
            finally
            {
                lock (gate)
                    listed = null;

                turn.Release();
            }
        }

        /// <summary>
        /// Why the server didn't do what was asked last, or the given text when it hasn't said.
        /// </summary>
        private UseResult GetRefusal(string otherwise)
        {
            lock (gate)
                return line == null && refusal != WeenieError.None ? new UseResult(true, refusal, null) : UseResult.Refused(line ?? otherwise);
        }

        private static HouseAccessGuest? FindGuest(in HouseAccess access, string name)
        {
            foreach (var guest in access.Guests)
            {
                // A server shows an administrator's name with a plus sign in front, and takes it without one.
                if (string.Equals(guest.Name.TrimStart('+'), name.TrimStart('+'), StringComparison.OrdinalIgnoreCase))
                    return guest;
            }

            return null;
        }
    }
}
