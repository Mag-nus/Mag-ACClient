using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// The shop of the vendor that the character has open: what is for sale, and buying and selling.<para />
    /// Using a vendor opens its shop, and the server then sends all that the vendor has. It sends that again after each purchase and each sale.
    /// To close a shop nothing is sent. The client does it by itself when the character walks away, or opens a container.<para />
    /// retail: gmVendorUI
    /// </summary>
    public sealed class Shop
    {
        // How much later than its answer to the use the server may still show what the vendor has.
        // In 484 openings in the retail captures it did so before the answer or within 1 s after it.
        // ACE answers at once, and shows it when the vendor has turned to the character.
        private static readonly TimeSpan afterAnswer = TimeSpan.FromSeconds(5);

        // retail: VendorItemsUI::AddToBuyList
        private const int MostOfOne = 5000;

        private readonly ObjectTable objects;
        private readonly CharacterState character;
        private readonly Inventory inventory;
        private readonly ItemUse itemUse;
        private readonly TimeProvider timeProvider;
        private readonly ObjectRangeWatch range;
        private readonly Lock gate = new Lock();

        private uint vendorId;
        private VendorProfile profile;
        private ShopItem[] items = Array.Empty<ShopItem>();

        // What the last purchase cost in the vendor's own currency: the number the server sends after it was counted before it.
        // retail: gmVendorUI::m_last_sale
        private long spent;

        // The same for a purchase that the server hasn't answered.
        private long spending;

        // For whoever waits for a shop to open, and the vendor they wait for.
        private TaskCompletionSource<bool> opened;
        private uint openingId;

        // The line the server gave since the last request, which is how it says what it won't do.
        private string line;

        /// <param name="world">The world with the client's physics, or null for a client without the dat files.</param>
        internal Shop(ObjectTable objects, CharacterState character, Inventory inventory, ItemUse itemUse, CharacterWorld world, TimeProvider timeProvider)
        {
            this.objects = objects;
            this.character = character;
            this.inventory = inventory;
            this.itemUse = itemUse;
            this.timeProvider = timeProvider;
            range = new ObjectRangeWatch(objects, world, timeProvider, OnOutOfReach);
        }

        /// <summary>
        /// The vendor whose shop is open, or 0.
        /// </summary>
        public uint VendorId
        {
            get
            {
                lock (gate)
                    return vendorId;
            }
        }

        /// <summary>
        /// How the vendor trades, or null when no shop is open.
        /// </summary>
        public VendorProfile? Profile
        {
            get
            {
                lock (gate)
                    return vendorId != 0 ? profile : null;
            }
        }

        /// <summary>
        /// How much the character can spend in the shop that is open: its pyreals, or as many as it has of what the vendor takes in place of them.
        /// 0 when no shop is open.
        /// </summary>
        public long Money
        {
            get
            {
                lock (gate)
                {
                    if (vendorId == 0)
                        return 0;

                    // retail: gmVendorUI::UpdateTotalValue
                    return profile.CurrencyClassId == 0 ? character.GetInt(PropertyInt.CoinValue) ?? 0 : profile.CurrencyAmount - spent;
                }
            }
        }

        /// <summary>
        /// What is for sale in the shop that is open, in the vendor's order. Empty when none is open.
        /// </summary>
        public IReadOnlyList<ShopItem> Items
        {
            get
            {
                lock (gate)
                    return items;
            }
        }

        /// <summary>
        /// What the vendor would pay for something the character has, all of the stack.
        /// </summary>
        /// <param name="problem">Why it wouldn't buy it, or null.</param>
        public long GetPayment(KnownObject item, out string problem)
        {
            ArgumentNullException.ThrowIfNull(item);

            var vendor = Profile;
            problem = vendor == null ? "No shop is open" : WhyNotSold(vendor.GetValueOrDefault(), item);

            return problem == null ? ShopRules.GetPayment(vendor.GetValueOrDefault(), item) : 0;
        }

        /// <summary>
        /// Opens a vendor's shop, and waits until the server has shown what is for sale. The server walks the character over to the vendor if it
        /// is near. A shop that is open already stays so.
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> OpenAsync(uint vendorObjectId, CancellationToken cancellationToken = default)
        {
            if (!objects.TryGet(vendorObjectId, out var vendor))
                return UseResult.Declined("The client doesn't know of that object.");

            if ((vendor.Weenie.ObjectFlags & ObjectDescriptionFlag.Vendor) == 0)
                return UseResult.Declined($"The {vendor.Name} isn't a vendor");

            if (VendorId == vendorObjectId)
                return UseResult.Done;

            var waiting = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            lock (gate)
            {
                opened = waiting;
                openingId = vendorObjectId;
                line = null;
            }

            try
            {
                var result = await itemUse.UseAsync(vendorObjectId, cancellationToken).ConfigureAwait(false);
                if (!result.Succeeded)
                    return result;

                await waiting.Task.WaitAsync(afterAnswer, timeProvider, cancellationToken).ConfigureAwait(false);
                return UseResult.Done;
            }
            catch (TimeoutException)
            {
                lock (gate)
                    return UseResult.Refused(line ?? $"The {vendor.Name} didn't show what it sells");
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
        /// Buys from the vendor whose shop is open, all of it in one purchase.
        /// The server puts what was bought in the character's packs. It tells of the things themselves just after this ends.
        /// retail: gmVendorUI::BuySingleItem, gmVendorUI::HandleButtonClicks
        /// </summary>
        /// <param name="wanted">What to buy: an object of <see cref="Items"/>, and how many of it.</param>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> BuyAsync(IReadOnlyList<ItemProfile> wanted, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(wanted);

            uint seller;
            uint currency;
            ShopItem[] stock;

            lock (gate)
            {
                seller = vendorId;
                currency = profile.CurrencyClassId;
                stock = items;
            }

            if (seller == 0)
                return UseResult.Declined("No shop is open");

            var bought = new List<ItemProfile>();

            foreach (var item in wanted)
            {
                // The same thing twice is one line of the purchase. retail: gmVendorUI::RecordContents
                var index = bought.FindIndex(other => other.ObjectId == item.ObjectId);

                if (index >= 0)
                    bought[index] = new ItemProfile(bought[index].Amount + item.Amount, item.ObjectId);
                else
                    bought.Add(new ItemProfile(item.Amount, item.ObjectId));
            }

            var problem = WhyNotBought(bought, stock, out var cost);
            if (problem != null)
                return UseResult.Declined(problem);

            return await SendAsync(seller, new GameActionBuy(seller, bought, currency), currency != 0 ? cost : 0, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Sells things the character has to the vendor whose shop is open, all of them in one sale. A stack is sold whole: <see cref="SellPartAsync"/> sells some of one.
        /// It is sent as the retail client sends its player's list, which has a stack's size in it.
        /// A single thing sold by itself goes out as one there, whatever its stack, and is sold whole all the same.
        /// The server may take some of them and not the others: the result is then its line about those, and not a success.
        /// retail: gmVendorUI::SellSingleItem, gmVendorUI::HandleButtonClicks
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public Task<UseResult> SellAsync(IReadOnlyList<uint> itemIds, CancellationToken cancellationToken = default) =>
            SellAsync(itemIds, check: true, cancellationToken);

        /// <summary>
        /// <see cref="SellAsync(IReadOnlyList{uint}, CancellationToken)"/> for a player's shopping list, which is sent as it stands: the retail
        /// client looks at a thing when it is put on the list and not again, and the server leaves out what it won't take.
        /// retail: gmVendorUI::HandleButtonClicks
        /// </summary>
        public Task<UseResult> SellListedAsync(IReadOnlyList<uint> itemIds, CancellationToken cancellationToken = default) =>
            SellAsync(itemIds, check: false, cancellationToken);

        private async Task<UseResult> SellAsync(IReadOnlyList<uint> itemIds, bool check, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(itemIds);

            uint buyer;
            VendorProfile vendor;

            lock (gate)
            {
                buyer = vendorId;
                vendor = profile;
            }

            if (buyer == 0)
                return UseResult.Declined("No shop is open");

            var sold = new List<ItemProfile>();

            foreach (var id in itemIds)
            {
                if (!objects.TryGet(id, out var item))
                    return UseResult.Declined("The client doesn't know of that object.");

                var problem = check ? WhyNotSold(vendor, item) : null;
                if (problem != null)
                    return UseResult.Declined($"{item.Name}: {problem}");

                if (!sold.Exists(other => other.ObjectId == id))
                    sold.Add(new ItemProfile(ShopRules.GetAmount(item), id));
            }

            if (sold.Count == 0)
                return UseResult.Declined("There is nothing to sell");

            return await SendAsync(buyer, new GameActionSell(buyer, sold), 0, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Sells some of a stack to the vendor whose shop is open. The retail client has its player split the stack first, and so does this:
        /// the new stack needs a free slot in the character's packs.
        /// retail: ItemHolder::AttemptPlaceIn3D, "You must split the stack before selling it."
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> SellPartAsync(uint itemId, int amount, CancellationToken cancellationToken = default)
        {
            if (Profile is not VendorProfile vendor)
                return UseResult.Declined("No shop is open");

            if (!objects.TryGet(itemId, out var item))
                return UseResult.Declined("The client doesn't know of that object.");

            if (amount == ShopRules.GetAmount(item))
                return await SellAsync(new[] { itemId }, cancellationToken).ConfigureAwait(false);

            // Not after the stack is split.
            var problem = WhyNotSold(vendor, item);
            if (problem != null)
                return UseResult.Declined($"{item.Name}: {problem}");

            var split = await inventory.SplitAsync(itemId, amount).WaitAsync(cancellationToken).ConfigureAwait(false);

            switch (split.Result.Outcome)
            {
                case InventoryOutcome.Moved when split.StackId != 0:
                    return await SellAsync(new[] { split.StackId }, cancellationToken).ConfigureAwait(false);

                case InventoryOutcome.Moved:
                    return UseResult.Refused("The stack was split, but the server didn't tell of the new one, and nothing was sold");

                case InventoryOutcome.Refused:
                    return new UseResult(true, split.Result.Error, null);

                default:
                    return UseResult.Declined(split.Result.Message ?? "You can only move or use one item at a time");
            }
        }

        /// <summary>
        /// Raised with the vendor whose shop has opened, whether a script or the player opened it. A purchase shows the shop again, and isn't this.
        /// It is raised on the thread that takes the server's messages, with no lock of this class held.
        /// </summary>
        internal event Action<uint> Opened;

        /// <summary>
        /// Raised with the vendor whose shop was open and isn't any more.
        /// </summary>
        internal event Action<uint> Closed;

        /// <summary>
        /// Closes the shop. The server isn't told.
        /// retail: gmVendorUI::CloseVendor
        /// </summary>
        /// <returns>Whether one was open.</returns>
        public bool Close()
        {
            uint left;

            lock (gate)
            {
                left = vendorId;
                vendorId = 0;
                profile = default;
                items = Array.Empty<ShopItem>();
                spent = 0;
                range.Stop();
            }

            // What the character sold is still the vendor's here. retail: gmVendorUI::ResetShopState
            if (left != 0)
            {
                objects.CloseContents(left);
                Closed?.Invoke(left);
            }

            return left != 0;
        }

        /// <summary>
        /// Takes the server's word on the shop.
        /// </summary>
        internal void Process(ArrivedMessage message)
        {
            if (message.TryReadEvent(out GameEventApproachVendor shop))
            {
                OnShown(shop);
            }
            else if (message.TryReadEvent(out GameEventCommunicationTransientString said))
            {
                lock (gate)
                    line ??= said.Text;
            }
            else if ((GameMessageOpcode)message.Opcode == GameMessageOpcode.ObjectDelete && message.FirstField() is uint gone && gone != 0 && gone == VendorId)
            {
                // retail: ACCWeenieObject::ObjectsInRange, which has something that isn't there out of range.
                Close();
            }
        }

        /// <summary>
        /// Forgets the shop of a world session that is over.
        /// </summary>
        internal void Reset()
        {
            Close();

            lock (gate)
            {
                spending = 0;
                line = null;
            }
        }

        /// <summary>
        /// retail: ClientUISystem::Handle_VendorInfo, gmVendorUI::OpenVendor
        /// </summary>
        private void OnShown(in GameEventApproachVendor shop)
        {
            var shown = new ShopItem[shop.Items.Count];
            var count = 0;

            foreach (var item in shop.Items)
            {
                // The client can't show something it was told nothing of. retail: gmVendorUI::OpenVendor
                if (item.Description is not WeenieDescription description)
                    continue;

                var known = KnownObject.InShop(item.ObjectId, description, shop.VendorId);
                shown[count++] = new ShopItem(known, ShopRules.GetCost(shop.Profile, known, 1), item.Amount == -1 ? null : item.Amount);
            }

            Array.Resize(ref shown, count);
            uint before;

            lock (gate)
            {
                before = vendorId;
                vendorId = shop.VendorId;
                profile = shop.Profile;
                items = shown;
                spent = spending;
                spending = 0;

                range.Start(vendorId);

                if (openingId == vendorId)
                    opened?.TrySetResult(true);
            }

            if (before == shop.VendorId)
                return;

            if (before != 0)
                Closed?.Invoke(before);

            Opened?.Invoke(shop.VendorId);
        }

        private void OnOutOfReach(uint vendor)
        {
            if (VendorId == vendor)
                Close();
        }

        /// <summary>
        /// Why the retail client wouldn't ask the server for a purchase, or null.
        /// </summary>
        private string WhyNotBought(List<ItemProfile> bought, ShopItem[] stock, out long cost)
        {
            cost = 0;

            if (bought.Count == 0)
                return "There is nothing to buy";

            var player = objects.Player;
            if (player == null)
                return "The character isn't in the world yet.";

            var vendor = Profile.GetValueOrDefault();
            var slots = 0L;
            var containerSlots = 0L;

            foreach (var item in bought)
            {
                var index = Array.FindIndex(stock, other => other.Object.Id == item.ObjectId);
                if (index < 0)
                    return "The vendor doesn't have that";

                var known = stock[index].Object;

                if (item.Amount < 1)
                    return $"The character can't buy {item.Amount} of the {known.Name}";

                if (item.Amount > MostOfOne)
                    return "I can't possibly sell you that much! Please be a little more reasonable.";

                if (item.Amount > stock[index].Amount)
                    return $"The vendor has {stock[index].Amount} of the {known.Name}";

                // retail: VendorBuyUI::UpdateTransactionValue prices what doesn't stack a piece at a time
                cost += known.Weenie.MaxStackSize > 1 ? ShopRules.GetCost(vendor, known, item.Amount) : item.Amount * ShopRules.GetCost(vendor, known, 1);

                // retail: gmVendorUI::InqListSlotCount, where any number of what stacks takes one.
                var taken = known.Weenie.MaxStackSize > 1 ? 1 : item.Amount;

                if (known.IsContainer)
                    containerSlots += taken;
                else
                    slots += taken;
            }

            if (cost > Money)
                return "You don't have enough money";

            // Only the main pack counts, though the server also uses the others.
            if (slots > PackRules.GetFreeSlots(objects, player, forContainers: false) || containerSlots > PackRules.GetFreeSlots(objects, player, forContainers: true))
                return "You must empty some slots in your backpack first";

            return null;
        }

        /// <summary>
        /// Why the retail client wouldn't ask the server to take something, or null.
        /// retail: VendorSellUI::DragItemAcceptable, gmVendorUI::SellSingleItem
        /// </summary>
        private string WhyNotSold(in VendorProfile vendor, KnownObject item)
        {
            if (!PackRules.IsCarried(objects, item, objects.PlayerId))
                return "You can only sell items you are carrying";

            // Its player may drop a full container on the shop to sell what is in it. Here that is for whoever calls to list.
            if (item.IsContainer && objects.GetContents(item.Id).Count > 0)
                return "Cannot sell container that isn't empty";

            return ShopRules.WhyNotTaken(vendor, item);
        }

        /// <summary>
        /// Sends a purchase or a sale and waits until it is over. The server answers it as it answers a use, and also shows the shop anew, or
        /// refuses as it refuses to move an item. Either of the two may come first.
        /// retail: gmVendorUI::SendShopEvent
        /// </summary>
        /// <param name="cost">What it costs in the vendor's own currency, or 0.</param>
        private async Task<UseResult> SendAsync<T>(uint vendor, T action, long cost, CancellationToken cancellationToken) where T : IGameAction<T>
        {
            // The retail client has no such check here: its player could send a second before the first is answered, and it would then lose track.
            if (!inventory.TryBeginShopRequest(vendor, out var shown))
                return UseResult.Declined("You can only move or use one item at a time");

            lock (gate)
            {
                line = null;
                spending = cost;
            }

            UseResult answer;

            try
            {
                answer = await itemUse.SendShopRequestAsync(action, cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                // It wasn't sent, so nothing will answer it.
                inventory.Reset();
                throw;
            }

            if (!answer.Succeeded)
                return answer;

            var result = await shown.WaitAsync(cancellationToken).ConfigureAwait(false);

            lock (gate)
            {
                if (result.Outcome == InventoryOutcome.Moved)
                    return line == null ? UseResult.Done : UseResult.Refused(line);

                spending = 0;

                return line == null && result.Error != WeenieError.None ? new UseResult(true, result.Error, null) : UseResult.Refused(line ?? "The vendor refused, and gave no reason");
            }
        }
    }
}
