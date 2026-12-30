using System;
using System.Threading;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using ACE.DatLoader;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages.GameActions;

using Mag_ACClient.Assets;
using Mag_ACClient.Core;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Mods;
using Mag_ACClient.UI;
using Mag_ACClient.Render;

namespace Mag_ACClient
{
    public sealed partial class LiveSessionController
    {
        private void SyncInventoryAndSpells()
        {
            var playerId = client.Objects.PlayerId;
            if (playerId == 0)
                return;

            var mainItems = new List<HudItemEntry>();
            var mainContents = client.Objects.GetContainerItems(playerId);
            for (var i = 0; i < mainContents.Count; i++)
                mainItems.Add(ToHudItemEntry(mainContents[i], mainContents[i].Id == selectedTargetId, i));

            var packs = new List<HudItemEntry>();
            var packContents = new Dictionary<uint, IReadOnlyList<HudItemEntry>>();
            var subPacks = client.Objects.GetSubContainers(playerId);
            for (var i = 0; i < subPacks.Count; i++)
            {
                var pack = subPacks[i];
                var itemsInPack = client.Objects.GetContainerItems(pack.Id);
                var list = new List<HudItemEntry>(itemsInPack.Count);
                for (var j = 0; j < itemsInPack.Count; j++)
                    list.Add(ToHudItemEntry(itemsInPack[j], itemsInPack[j].Id == selectedTargetId, j));
                packContents[pack.Id] = list;
                packs.Add(ToHudItemEntry(pack, pack.Id == selectedTargetId, i, itemsInPack.Count));
            }
            hud.SetInventoryContents(playerId, mainItems, packs, packContents);
            if (client.Objects.TryGet(playerId, out var self))
            {
                hud.MainPackItemsCapacity = self.Weenie.ItemsCapacity ?? 0;
                hud.MainPackContainersCapacity = self.Weenie.ContainersCapacity ?? 0;
            }

            var equippedEntries = new List<HudItemEntry>();
            foreach (var item in client.Objects.GetWielded(playerId))
                equippedEntries.Add(ToHudItemEntry(item, item.Id == selectedTargetId));
            hud.SetEquippedItems(equippedEntries);

            if (openGroundContainerId != 0 && client.Objects.TryGet(openGroundContainerId, out var rootGc))
            {
                var gcSubs = client.Objects.GetSubContainers(openGroundContainerId);
                if (activeGroundContainerId != openGroundContainerId && !gcSubs.Exists(s => s.Id == activeGroundContainerId))
                    activeGroundContainerId = openGroundContainerId;
                var activeId = activeGroundContainerId != 0 ? activeGroundContainerId : openGroundContainerId;
                var subEntries = new List<HudItemEntry>(gcSubs.Count);
                for (var i = 0; i < gcSubs.Count; i++)
                {
                    var subItems = client.Objects.GetContainerItems(gcSubs[i].Id);
                    subEntries.Add(ToHudItemEntry(gcSubs[i], gcSubs[i].Id == selectedTargetId, i, subItems.Count));
                }

                var gcItems = client.Objects.GetContainerItems(activeId);
                var itemEntries = new List<HudItemEntry>(gcItems.Count);
                for (var i = 0; i < gcItems.Count; i++)
                    itemEntries.Add(ToHudItemEntry(gcItems[i], gcItems[i].Id == selectedTargetId, i));

                var rootEntry = ToHudItemEntry(rootGc, rootGc.Id == selectedTargetId, 0, client.Objects.GetContainerItems(openGroundContainerId).Count);
                hud.SetGroundContainer(openGroundContainerId, rootEntry, activeId, subEntries, itemEntries);
            }

            var spellTable = DatManager.PortalDat?.SpellTable;
            var shortcuts = client.Character.GetShortcuts();
            var hudShortcuts = new List<HudShortcutEntry>(shortcuts.Length);
            foreach (var sc in shortcuts)
            {
                if (sc.Index >= 18)
                    continue;
                if (sc.ObjectId != 0 && client.Objects.TryGet(sc.ObjectId, out var scObj))
                {
                    var w = scObj.Weenie;
                    var isSelfPack = sc.ObjectId == playerId;
                    var scItem = ToHudItemEntry(scObj, selected: false, containedItemCount:
                        ObjectTable.IsContainerObject(scObj) ? client.Objects.GetContainerItems(sc.ObjectId).Count : 0);
                    hudShortcuts.Add(new HudShortcutEntry
                    {
                        SlotIndex = (int)sc.Index,
                        ObjectId = sc.ObjectId,
                        Name = w.Name != null ? scObj.AppropriateName : $"Item 0x{sc.ObjectId:X8}",
                        Icon = isSelfPack
                            ? new ItemIconSpec(0, IsPlayer: true)
                            : new ItemIconSpec(w.IconId, OverlayId: w.IconOverlayId ?? 0, UnderlayId: w.IconUnderlayId ?? 0, w.Type, w.UiEffects ?? UiEffects.Undef),
                        StackCount = scItem.StackCount,
                        CapacityFraction = scItem.CapacityFraction,
                        StructureFraction = scItem.StructureFraction
                    });
                }
            }
            hud.SetToolbarShortcuts(hudShortcuts);

            if (selectedTargetId != 0 && client.Objects.TryGet(selectedTargetId, out var selectedObj))
            {
                hud.SetSelectedItemDetails(selectedObj.Id, Math.Max(1, (int)selectedObj.StackSize), updateManaFraction: false);
                hud.TargetName = SelectionName(selectedObj);
                hud.TargetAppropriateName = selectedObj.AppropriateName;
            }

            // Read before the list, which then holds it.
            var learnedSpellId = Interlocked.Exchange(ref newSpellId, 0u);
            var spellIds = client.Character.GetSpells();
            if (spellTable != null)
            {
                var spells = new List<SpellbookEntry>(spellIds.Length);
                foreach (var spellId in spellIds)
                {
                    if (spellTable.Spells.TryGetValue(spellId & 0xFFFFu, out var sb))
                    {
                        spells.Add(new SpellbookEntry
                        {
                            SpellId = spellId,
                            Name = sb.Name ?? $"Spell {spellId}",
                            Description = sb.Desc ?? string.Empty,
                            School = sb.School,
                            Level = SpellFormulaResolver.GetSpellLevel(sb),
                            IconId = sb.Icon,
                            ManaCost = sb.BaseMana,
                            DisplayOrder = sb.DisplayOrder,
                            Bitfield = sb.Bitfield,
                            TargetType = SpellFormulaResolver.GetSpellTargetType(sb)
                        });
                    }
                }
                // retail: gmSpellbookUI::GetSortedInsertionPlace, spells with the same order stay as the spell list has them
                hud.SetSpellbookEntries(spells.OrderBy(s => s.DisplayOrder).ToList(), learnedSpellId);
            }

            RemoveUnknownFavorites();

            hud.SpellbookFilterMask = client.Character.SpellbookFilters;
            hud.SetSpellBars(client.Character.GetSpellBars());
            SyncSpellComponentsAndEndowment(playerId, spellTable);
            ProcessPendingSplitStagings();
        }

        // retail: SpellCastSubMenu::UpdateFromPlayerModule takes off a bar what the character doesn't know.
        private void RemoveUnknownFavorites()
        {
            if (client.Session.State != ClientSessionState.InWorld)
                return;

            // The spells are read after the bars: both come in one message, so a bar can't be newer than what is known.
            var bars = client.Character.GetSpellBars();
            var known = new HashSet<uint>(client.Character.GetSpells().Select(id => id & 0xFFFFu));
            for (var bar = 0; bar < bars.Length; bar++)
                foreach (var spellId in bars[bar])
                    if (!known.Contains(spellId & 0xFFFFu))
                        client.RemoveSpellFavorite(spellId, (uint)bar);
        }

        private void RequestSplitAndStage(KnownObject known, int splitAmount, PendingSplitTarget target)
        {
            if (client == null || known == null || splitAmount < 1)
                return;
            var playerId = client.Objects.PlayerId;
            if (playerId == 0)
                return;

            var (splitting, cannotSplit) = target switch
            {
                PendingSplitTarget.VendorSell => ($"Splitting the {known.AppropriateName} before selling them", "Cannot split the stack to sell it"),
                PendingSplitTarget.SecureTrade => ($"Splitting the {known.AppropriateName} before trading them", "Cannot split the stack to trade it"),
                _ => ($"Splitting the {known.AppropriateName} before adding to housing panel", "Cannot split the stack for dwelling costs")
            };
            // retail: the panels' AcceptDragObject calls ItemHolder::AttemptToPlaceInContainer with the stack's own pack first
            var split = client.Inventory.SplitAsync(known.Id, splitAmount, preferredPack: known.ContainerId);

            // Only what the client refuses itself, being busy included, is answered at once.
            if (split.IsCompletedSuccessfully && split.Result.Result.Outcome != InventoryOutcome.Moved)
            {
                EnqueueFeedback(cannotSplit);
                return;
            }

            pendingSplitStagings.Add(new PendingSplitStaging(target, split));
            EnqueueFeedback(splitting);
            Watch(split, answered => ShowRefusal(answered.Result));
        }

        private void ProcessPendingSplitStagings()
        {
            if (pendingSplitStagings.Count == 0 || client == null || hud == null)
                return;

            for (var i = pendingSplitStagings.Count - 1; i >= 0; i--)
            {
                var (target, split) = pendingSplitStagings[i];
                if (!split.IsCompleted)
                    continue;

                pendingSplitStagings.RemoveAt(i);

                // A split that is refused names no new stack.
                if (!split.IsCompletedSuccessfully || !client.Objects.TryGet(split.Result.StackId, out var made))
                    continue;

                switch (target)
                {
                    case PendingSplitTarget.VendorSell:
                        if (hud.Vendor.IsOpen)
                            TryAddItemToVendorSellBasket(made);
                        break;
                    case PendingSplitTarget.SecureTrade:
                        if (client.Trade.IsOpen)
                            WatchUseTask(client.Trade.OfferAsync(made.Id, shutdownCts.Token));
                        break;
                    case PendingSplitTarget.Slumlord:
                        if (hud.Slumlord.IsOpen)
                            hud.Slumlord.TryStageItem(ToHudItemEntry(made, selected: false));
                        break;
                }
            }
        }

        private void OnItemDroppedOnVendor(HudItemDragPayload payload)
        {
            if (hud == null || client == null || !hud.Vendor.IsOpen || payload.Item == null)
                return;
            if (!client.Objects.TryGet(payload.Item.ObjectId, out var known))
                return;
            // retail: VendorSellUI::DragItemAcceptable
            if (!IsObjectOwnedByPlayer(known.Id))
            {
                EnqueueFeedback("You can only sell items you are carrying");
                return;
            }

            if (ObjectTable.IsContainerObject(known))
            {
                var children = client.Objects.GetContainerItems(known.Id);
                if (children.Count > 0)
                {
                    EnqueueFeedback($"Selling contents of {known.AppropriateName}");
                    foreach (var child in children)
                        if (!ObjectTable.IsContainerObject(child))
                            TryAddItemToVendorSellBasket(child);
                    return;
                }
            }

            var stack = Math.Max(1, (int)known.StackSize);
            if (payload.SplitAmount > 0 && payload.SplitAmount < stack)
            {
                // retail: VendorSellUI::AcceptDragObject splits nothing off for a shop that wouldn't take it
                if (WhyNotSoldHere(known) is { } refusal)
                    EnqueueFeedback(refusal);
                else
                    RequestSplitAndStage(known, payload.SplitAmount, PendingSplitTarget.VendorSell);
                return;
            }

            TryAddItemToVendorSellBasket(known);
        }

        // retail: VendorSellUI::DragItemAcceptable, a pack with things in it is taken for its contents
        private bool IsAcceptedForSale(uint objectId) =>
            client != null && client.Objects.TryGet(objectId, out var known) && IsObjectOwnedByPlayer(objectId)
            && (ObjectTable.IsContainerObject(known) && client.Objects.GetContainerItems(objectId).Count > 0 || WhyNotSoldHere(known) == null);

        private string WhyNotSoldHere(KnownObject known)
        {
            var stack = Math.Max(1, (int)known.StackSize);
            var totalVal = (int)known.Value;
            var unitVal = stack > 1 ? totalVal / stack : totalVal;
            return hud.Vendor.InqAcceptability(known.Weenie.Type, unitVal, (known.Weenie.ObjectFlags & ObjectDescriptionFlag.Retained) != 0) switch
            {
                VendorAcceptability.NotTraded => "That item cannot be sold here",
                VendorAcceptability.NoValue => "That item has no value and cannot be sold",
                VendorAcceptability.TooCheap => "That item is too cheap to sell here",
                VendorAcceptability.TooValuable => "That item is too valuable to sell here",
                _ => null
            };
        }

        private void TryAddItemToVendorSellBasket(KnownObject known)
        {
            var w = known.Weenie;
            var stack = Math.Max(1, (int)known.StackSize);
            var totalVal = (int)known.Value;
            var unitVal = stack > 1 ? totalVal / stack : totalVal;
            var refusal = WhyNotSoldHere(known);
            if (refusal != null)
            {
                EnqueueFeedback(refusal);
                return;
            }

            if (hud.Vendor.SellBasket.Exists(s => s.ObjectId == known.Id))
                return;

            hud.Vendor.SellBasket.Add(new VendorBasketEntry
            {
                ObjectId = known.Id,
                Name = known.Name,
                PluralName = known.PluralName,
                Icon = ToHudItemEntry(known, selected: false).Icon,
                UnitValue = unitVal,
                Count = stack,
                IsStackable = (w.MaxStackSize ?? 1) > 1,
                IsContainer = ObjectTable.IsContainerObject(known),
                IsTradeNote = (w.Type & ItemType.PromissoryNote) != 0
            });
            hud.SelectVendorTab(2);
        }

        /// <summary>
        /// Puts on the buy list what the character lacks of the spell components they asked to carry.
        /// retail: gmVendorUI::FillComponentList
        /// </summary>
        /// <param name="category">Which kind, or null for all.</param>
        /// <param name="maxToSpend">Where to stop, or 0 for no limit.</param>
        private void FillVendorComponents(uint? category = null, int maxToSpend = 0)
        {
            if (hud == null || client == null || !hud.Vendor.IsOpen)
            {
                EnqueueFeedback("You need an open vendor.");
                return;
            }

            var vendor = hud.Vendor;
            // retail: gmVendorUI::FillComponentList first shows the vendor's spell components
            var componentFilter = vendor.GetAvailableCategoryFilters().FindIndex(filter => filter.Mask == (uint)ItemType.SpellComponents);
            if (componentFilter >= 0)
                vendor.CategoryIndex = componentFilter;

            var missing = new List<string>();
            long totalCost = 0;
            // retail: PlayerModule keeps them in a hash table of 256 buckets, the newest first in each, and the limit cuts off the last ones
            foreach (var (wcid, desired) in client.Character.GetDesiredComponents().Reverse().OrderBy(component => component.Key % 256))
            {
                // retail: gmVendorUI::FillComponentList checks the price before each further component, and takes the last entry back off.
                if (maxToSpend != 0 && totalCost >= maxToSpend)
                {
                    if (vendor.BuyBasket.Count > 0)
                        vendor.BuyBasket.RemoveAt(vendor.BuyBasket.Count - 1);
                    ShowInfo("Buying aborted; max price reached.");
                    break;
                }

                var stock = vendor.StockItems.Find(s => s.WeenieClassId == wcid);
                var name = stock?.Name ?? ComponentName(wcid);
                var need = (int)desired - (hud.SpellComponents.FirstOrDefault(c => c.WeenieClassId == wcid)?.OwnedCount ?? 0);
                if (need <= 0 || (category is uint wanted && ClassifyComponentCategory(wcid) != wanted))
                    continue;

                if (stock == null)
                {
                    missing.Add(name);
                    continue;
                }

                var available = stock.StockAmount > 0 ? Math.Min(need, stock.StockAmount) : need;
                need -= vendor.AmountInBuyBasket(stock.ObjectId);
                if (available < need)
                {
                    missing.Add(name);
                    need = available;
                }

                if (need <= 0 || !hud.TryAddToBuyBasket(stock, need))
                    continue;

                totalCost += VendorState.ComputeVendorSellPrice(vendor.SellRate, stock.UnitValue, need, stock.IsTradeNote);
            }

            if (missing.Count > 0)
                ShowInfo($"There was not enough: {string.Join(", ", missing)}");
            vendor.LastSale = 0;
            hud.SelectVendorTab(1);
        }

        private static string ComponentName(uint wcid)
        {
            var scid = SpellFormulaResolver.WcidToScid(wcid);
            var table = DatManager.PortalDat?.SpellComponentsTable;
            return table != null && table.SpellComponents.TryGetValue(scid, out var component) ? component.Name : $"Component {wcid}";
        }

        private void SyncTradeState()
        {
            if (hud == null || client == null)
                return;

            var t = hud.Trade;
            if (!client.Trade.IsOpen)
            {
                if (t.Visible)
                {
                    t.Reset();
                    t.Visible = false;
                }
                return;
            }

            t.Visible = true;
            t.PartnerName = client.Objects.TryGet(client.Trade.PartnerId, out var partner) ? partner.Name : "Player";

            t.SelfAccepted = client.Trade.HasAccepted;
            t.PartnerAccepted = client.Trade.PartnerHasAccepted;

            t.SelfItems.Clear();
            foreach (var id in client.Trade.GetOwnItems())
                if (client.Objects.TryGet(id, out var ownObj))
                    t.SelfItems.Add(ToHudItemEntry(ownObj, selected: false));

            t.PartnerItems.Clear();
            foreach (var id in client.Trade.GetPartnerItems())
                if (client.Objects.TryGet(id, out var pObj))
                    t.PartnerItems.Add(ToHudItemEntry(pObj, selected: false));
        }

        // A failed action is logged here, and would otherwise only surface later as an unobserved task exception.
        private void Watch<T>(Task<T> task, Action<T> onResult)
        {
            _ = task.ContinueWith(t =>
            {
                inventorySyncDirty = true;
                if (t.IsFaulted)
                    log.LogError(t.Exception, "An item action failed");
                else if (t.IsCompletedSuccessfully)
                    onResult(t.Result);
            }, TaskScheduler.Default);
        }

        private void WatchEquipTask(Task<EquipResult> task) => Watch(task, ShowRefusal);

        // One in the packs is moved; anything else is picked up, or taken off.
        private Task<EquipResult> PutInPacksAsync(uint objectId, uint preferredPack, int? amount)
        {
            var playerId = client.Objects.PlayerId;

            if (IsObjectOwnedByPlayer(objectId) && client.Objects.TryGet(objectId, out var item) && item.WielderId != playerId)
            {
                return client.Inventory.MoveAsync(objectId, playerId, amount: amount, ontoStack: true, orSidePack: true,
                    preferredPack: preferredPack);
            }

            return client.Inventory.PickUpAsync(objectId, preferredPack, amount);
        }

        private void ShowRefusal(EquipResult result)
        {
            var (outcome, error, message) = result;

            if (!string.IsNullOrEmpty(message))
                EnqueueFeedback(message);

            if (outcome == InventoryOutcome.Busy)
                EnqueueFeedback("You can only move or use one item at a time");
            // retail: the InventoryServerSaveFailed case of the event dispatch leaves these without the general text.
            else if (outcome == InventoryOutcome.Refused && !result.Reported && error != WeenieError.None && (int)error is not (30 or 43 or 1007 or 1086 or 1130 or 1230 or 1231))
                pendingFailures.Enqueue((uint)error);
        }

        // A stack with its count, and the character's own coins with their total. retail: gmToolbarUI::HandleSelectionChanged
        private string SelectionName(KnownObject known)
        {
            if (known.Weenie.Name == null)
                return $"Object 0x{known.Id:X8}";

            var total = known.Weenie.ClassId == RentPayment.Pyreal && IsObjectOwnedByPlayer(known.Id)
                ? client.Character.GetInt(PropertyInt.CoinValue)
                : null;
            if (total.HasValue)
                return $"{Math.Max(1, known.StackSize)} {known.AppropriateName} (of {total})";

            return known.StackSize <= 1 ? known.Name : $"{known.StackSize} {known.PluralName}";
        }

        // retail: CPlayerSystem::PlaceInBackpack puts into the open pack, unless the main pack is preferred.
        private uint PreferredPack()
        {
            var open = hud?.ActiveInventoryContainerId ?? 0;
            return !client.Character.HasOption(CharacterOptions2.MainPackPreferred) && IsObjectOwnedByPlayer(open)
                ? open
                : client.Objects.PlayerId;
        }

        // The amount the split slider asks of the selected stack, or 0 for all. retail: ItemHolder::GetObjectSplitSize
        private int SplitFor(uint objectId)
        {
            return hud != null && objectId == selectedTargetId ? hud.SelectedStackSplitAmount : 0;
        }

        // retail: gmToolbarUI::RecvNotice_FullMergingItem and the SetSelectedObject of ItemHolder::AttemptMerge
        private void OnStackMerging(uint fromId, uint toId)
        {
            foreach (var shortcut in client.Character.GetShortcuts())
                if (shortcut.ObjectId == fromId)
                {
                    client.RemoveShortcut(shortcut.Index);
                    client.AddShortcut(shortcut.Index, toId);
                }

            if (hud != null && client.Objects.TryGet(toId, out var stack))
                SelectTarget(toId, stack);
        }

        // retail: gmToolbarUI::RecvNotice_ServerSaysMoveItem
        private void RemoveShortcutsNoLongerCarried(uint itemId)
        {
            if (IsObjectOwnedByPlayer(itemId))
                return;

            foreach (var shortcut in client.Character.GetShortcuts())
                if (shortcut.ObjectId == itemId)
                    client.RemoveShortcut(shortcut.Index);
        }

        private void WatchUseTask(Task<UseResult> task) => Watch(task, ShowUseResult);

        private void ShowUseResult(UseResult res)
        {
            if (res.Succeeded || res.Reported)
                return;

            if (!string.IsNullOrEmpty(res.Message))
                EnqueueFeedback(res.Message);
            else
                pendingFailures.Enqueue((uint)res.Error);
        }

        // For requests whose answer is shown as it arrives, so only what wasn't asked of the server is told here.
        private void WatchAskedTask(Task<UseResult> task) => Watch(task, ShowDeclined);

        private void ShowDeclined(UseResult result)
        {
            if (!result.Sent)
                EnqueueFeedback(result.Message);
        }

        // ACE says nothing to some requests, and the next one of the kind is declined while one is out.
        private static CancellationToken AnswerTimeout() => new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token;

        // Dropping an item on another player opens the trade when there is none, and offers it once the server has.
        private async Task<UseResult> OpenTradeAndOfferAsync(uint playerId, uint itemId)
        {
            if (client.Trade.WhyNotTradedTo(playerId) is { } refusal)
                return UseResult.Declined(refusal);

            var opened = await client.ItemUse.OpenTradeAsync(playerId, shutdownCts.Token).ConfigureAwait(false);
            return opened.Succeeded ? await OfferDraggedAsync(itemId).ConfigureAwait(false) : opened;
        }

        // retail: gmSecureTradeUI::AddItem names a pack whose contents it offers, and says nothing when there is nothing of them to offer
        private async Task<UseResult> OfferDraggedAsync(uint itemId)
        {
            var isFilled = client.Objects.TryGet(itemId, out var item) && client.Objects.GetContainerItems(itemId).Count > 0;
            if (isFilled)
                EnqueueFeedback($"Trading contents of {item.Name}");

            var offered = await client.Trade.OfferAsync(itemId, shutdownCts.Token).ConfigureAwait(false);
            return isFilled && !offered.Sent && client.Trade.IsOpen ? UseResult.Done : offered;
        }

        // The panels are asked as they are now: Core has their lists only as of the last frame.
        private bool IsItemInOwnTrade(uint objectId)
        {
            if (client == null || objectId == 0)
                return false;
            if (hud?.IsStagedForTrade(objectId) == true)
                return true;
            if (!client.Trade.IsOpen)
                return false;

            foreach (var id in client.Trade.GetOwnItems())
                if (id == objectId)
                    return true;

            return false;
        }

        // Core opens and closes the container; the panel and the mods follow it.
        private void SyncGroundContainer()
        {
            var openId = client.Container.OpenId;
            if (openId == seenGroundContainerId)
                return;

            seenGroundContainerId = openId;

            // Not one the player has closed the panel of already.
            if (openGroundContainerId != 0)
            {
                var closedId = openGroundContainerId;
                ClearSelectionInContainer(closedId, activeGroundContainerId);
                ForgetGroundContainer();
                ModRuntimeBridge.NotifyContainerClosed(closedId);
                hud.CloseGroundContainer(notify: false);
            }

            if (openId != 0)
            {
                openGroundContainerId = openId;
                activeGroundContainerId = openId;
                ModRuntimeBridge.SetOpenGroundContainer(openId);
                ModRuntimeBridge.NotifyContainerOpened(openId);
                openedCorpses.Add(openId);
            }

            inventorySyncDirty = true;
        }

        // Forgets the open ground container, and tells the mods. The panel is the caller's to close.
        private void ForgetGroundContainer()
        {
            openGroundContainerId = 0;
            activeGroundContainerId = 0;
            ModRuntimeBridge.SetOpenGroundContainer(0);
        }

        private void ExecuteWorldUse(uint objectId, KnownObject known)
        {
            if (client == null)
                return;

            WatchUseTask(client.ItemUse.UseAsync(objectId, shutdownCts.Token));
            if (known != null)
            {
                var notice = (known.Weenie.Type & ItemType.Creature) != 0
                    ? $"Approaching {known.AppropriateName}"
                    : $"Using the {known.AppropriateName}";
                EnqueueFeedback(notice);
            }
        }

        private void RequestUse(uint objectId)
        {
            if (objectId == 0 || client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            client.Objects.TryGet(objectId, out var obj);
            if (obj != null && hud != null && hud.Vendor.IsOpen && obj.ContainerId == hud.Vendor.VendorId)
                return;

            if (!MayUseNow())
                return;

            if (objectId != client.Objects.PlayerId
                && obj != null
                && obj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Player))
            {
                WatchUseTask(client.ItemUse.OpenTradeAsync(objectId, shutdownCts.Token));
                return;
            }

            var plan = client.ItemUse.InspectUse(objectId, openGroundContainerId);
            // retail: ItemHolder::UseObject refuses a traded item only when the use doesn't move it, put it on or open a panel for it
            if (obj != null && IsItemInOwnTrade(objectId)
                && plan.Action is RetailUseAction.Use or RetailUseAction.UseWithTarget or RetailUseAction.WieldLeft or RetailUseAction.None)
            {
                EnqueueFeedback($"You cannot use the {obj.AppropriateName} because you are trading it");
                return;
            }

            if (obj != null && IsObjectOwnedByPlayer(objectId) && ObjectTable.IsContainerObject(obj))
            {
                if (hud != null)
                {
                    hud.SelectTab(HudPanelTab.Inventory);
                    hud.ShowPanelsDock = true;
                    hud.SelectInventoryContainer(objectId);
                }
                return;
            }

            switch (plan.Action)
            {
                case RetailUseAction.PickUp:
                    WatchEquipTask(client.Inventory.PickUpAsync(objectId, PreferredPack(), SplitFor(objectId)));
                    ShowPickupPending(objectId, PreferredPack());
                    break;

                case RetailUseAction.Unequip:
                    WatchEquipTask(client.Inventory.UnequipAsync(objectId, PreferredPack(), SplitFor(objectId)));
                    ShowPickupPending(objectId, PreferredPack());
                    break;

                case RetailUseAction.Wear:
                case RetailUseAction.Wield:
                case RetailUseAction.WieldLeft:
                    WatchEquipTask(client.Inventory.EquipAsync(
                        objectId,
                        inLeftHand: plan.Action == RetailUseAction.WieldLeft ? true : null,
                        amount: SplitFor(objectId),
                        picksUp: true));
                    if (client.Inventory.PendingItemId == objectId)
                        hud?.ShowWaiting(objectId);
                    break;

                case RetailUseAction.UseWithTarget:
                    if (obj != null && hud != null)
                    {
                        hud.BeginUseTargetMode(objectId);
                        EnqueueFeedback($"Choose a target for the {obj.AppropriateName}");
                    }
                    break;

                case RetailUseAction.Salvage:
                    if (obj != null && hud != null)
                        hud.OpenSalvagePanel(objectId, obj.Name);
                    break;

                case RetailUseAction.BeginGame:
                    if (hud != null && hud.BeginChessGame(objectId))
                        client.Session.SendAction(new GameActionChessJoin(objectId, -1));
                    break;

                case RetailUseAction.Use:
                    if (obj != null && hud != null && obj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.PkSwitch))
                    {
                        hud.ShowLocalConfirmation(
                            "Using this altar will make you a player killer, able to attack or be attacked by other player killers. Are you sure you want to do this?",
                            accepted => { if (accepted) ExecuteWorldUse(objectId, obj); });
                        break;
                    }
                    if (obj != null && hud != null && obj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.NpkSwitch))
                    {
                        hud.ShowLocalConfirmation(
                            "Using this altar will make you a non-player killer, unable to attack or be attacked by other player killers. Are you sure you want to do this?",
                            accepted => { if (accepted) ExecuteWorldUse(objectId, obj); });
                        break;
                    }
                    if (obj != null && hud != null
                        && obj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.VolatileRare)
                        && client.Character.HasOption(CharacterOptions2.ConfirmVolatileRareUse))
                    {
                        hud.ShowLocalConfirmation(
                            "Are you sure you want to use this rare item?",
                            accepted => { if (accepted) ExecuteWorldUse(objectId, obj); });
                        break;
                    }
                    ExecuteWorldUse(objectId, obj);
                    break;

                default:
                    if (obj != null && objectId != client.Objects.PlayerId)
                    {
                        if (obj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Door))
                        {
                            EnqueueFeedback($"You can't open or close this {obj.AppropriateName} that way");
                            break;
                        }
                        // retail: ItemHolder::UseObject says nothing about a monster once the character is ready to fight
                        if (client.Combat.IsAttackable(objectId))
                        {
                            if (client.Combat.Mode == CombatMode.NonCombat)
                                EnqueueFeedback($"To attack {obj.AppropriateName}, click on the dove icon first");
                            break;
                        }
                    }
                    if (!string.IsNullOrEmpty(plan.RefusalReason))
                        EnqueueFeedback(plan.RefusalReason);
                    break;
            }
        }

        private void ExecuteUseWithTarget(uint sourceObjectId, uint targetObjectId, KnownObject source, KnownObject target)
        {
            if (client == null)
                return;

            WatchUseTask(client.ItemUse.UseAsync(sourceObjectId, targetObjectId, shutdownCts.Token));
        }

        private void RequestUseWithTarget(uint sourceObjectId, uint targetObjectId)
        {
            if (sourceObjectId == 0 || targetObjectId == 0 || client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            client.Objects.TryGet(sourceObjectId, out var srcObj);
            client.Objects.TryGet(targetObjectId, out var tgtObj);
            var refusal = client.ItemUse.ValidateTarget(sourceObjectId, targetObjectId);
            // What has been put in the trade panel counts before the server has said so
            if (refusal == null && srcObj != null && IsItemInOwnTrade(targetObjectId))
                refusal = $"You can't use the {srcObj.AppropriateName} on an item you are trading";

            if (!string.IsNullOrEmpty(refusal))
            {
                EnqueueFeedback(refusal);
                return;
            }

            if (srcObj != null && tgtObj != null)
            {
                EnqueueUsingLine(srcObj, tgtObj);

                // Retail ItemHolder::TargetAcquired (0x588EF0): empty Mana Stone Retained guard & drain confirmation.
                var isEmptyManaStone = (srcObj.Weenie.Type & ItemType.ManaStone) != 0
                    && ((srcObj.Weenie.UiEffects ?? UiEffects.Undef) & UiEffects.Magical) == 0;
                if (isEmptyManaStone)
                {
                    if (tgtObj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Retained))
                    {
                        ShowInfo("You cannot drain the mana of this item because it is \"Retained\".");
                        return;
                    }
                    if (hud != null)
                    {
                        hud.ShowLocalConfirmation(
                            $"Are you sure you want to attempt to destroy your {tgtObj.Weenie.Name} and drain its mana into this stone?",
                            accepted => { if (accepted) ExecuteUseWithTarget(sourceObjectId, targetObjectId, srcObj, tgtObj); });
                        return;
                    }
                }

                // Retail ItemHolder::TargetAcquired: salvage application warning when UseCraftSuccessDialog is off.
                if ((srcObj.Weenie.Type & ItemType.TinkeringMaterial) != 0
                    && !client.Character.HasOption(CharacterOptions1.UseCraftSuccessDialog)
                    && hud != null)
                {
                    var materialName = (srcObj.Weenie.Name ?? "salvage").Replace(" (100)", string.Empty, StringComparison.Ordinal);
                    hud.ShowLocalConfirmation(
                        $"Are you sure you want to apply the {materialName} to the {tgtObj.Weenie.Name}? The {tgtObj.Weenie.Name} may be destroyed.",
                        accepted => { if (accepted) ExecuteUseWithTarget(sourceObjectId, targetObjectId, srcObj, tgtObj); });
                    return;
                }
            }

            ExecuteUseWithTarget(sourceObjectId, targetObjectId, srcObj, tgtObj);
        }

        // retail: ItemHolder::UseObject drops a use that comes too soon after the last, then asks whether the character is ready for one
        private bool MayUseNow()
        {
            if (!client.ItemUse.TryTakeUse())
                return false;

            var notReady = client.ItemUse.WhyNotReady();
            if (notReady == null)
                return true;

            EnqueueFeedback(notReady);
            return false;
        }

        // retail: ItemHolder::TargetCompatibleWithObject
        private void EnqueueUsingLine(KnownObject source, KnownObject target)
        {
            var onWhat = target.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Player) ? "on" : "with the";
            EnqueueFeedback($"Using the {source.AppropriateName} {onWhat} {target.AppropriateName}");
        }

        // retail: gmToolbarUI::UseShortcut
        private void OnShortcutActivated(int slotIndex, bool use)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            var objectId = Array.Find(client.Character.GetShortcuts(), s => s.Index == (uint)slotIndex).ObjectId;
            if (hud != null && hud.IsUseTargetMode)
            {
                var target = hud.UseTarget.Value;
                hud.CancelUseTargetMode();
                if (objectId != 0)
                    ExecuteTargetMode(target, objectId);
                return;
            }

            if (objectId == 0 || !client.Objects.TryGet(objectId, out var item))
                return;
            if (!use)
                SelectTarget(objectId, item);
            else
                RequestUse(objectId);
        }

        // retail: gmToolbarUI::IsShortcutEligible
        private bool IsShortcutEligible(KnownObject item) =>
            ((item.Weenie.ObjectFlags & ObjectDescriptionFlag.Stuck) == 0 || (item.Weenie.ObjectFlags & ObjectDescriptionFlag.Player) != 0)
            && ((item.Weenie.Type & ItemType.Creature) == 0 || (item.Weenie.ObjectFlags & ObjectDescriptionFlag.Player) != 0)
            && hud?.Vendor.FindStock(item.Id) == null;

        /// <summary>
        /// Puts an item on a quick slot, picking it up first if it isn't carried. retail: gmToolbarUI::CreateShortcutToItem
        /// </summary>
        /// <param name="slot">The slot, or -1 for the first free one.</param>
        private bool CreateShortcutToItem(uint itemId, int slot = -1)
        {
            if (!client.Objects.TryGet(itemId, out var item))
                return false;
            if (!IsShortcutEligible(item))
            {
                EnqueueFeedback($"You cannot make a shortcut to the {item.AppropriateName}");
                return false;
            }

            if (!IsObjectOwnedByPlayer(itemId))
            {
                // retail: no shortcut to what can't be picked up now
                var busy = client.Inventory.IsRequestPending;
                if (!RequestPickup(itemId) || busy)
                    return false;
            }

            var shortcuts = client.Character.GetShortcuts();
            if (slot < 0)
            {
                if (Array.Exists(shortcuts, s => s.ObjectId == itemId))
                {
                    EnqueueFeedback($"There is already a shortcut to the {item.AppropriateName}");
                    return false;
                }
                slot = Enumerable.Range(0, 18).FirstOrDefault(i => !Array.Exists(shortcuts, s => s.Index == (uint)i), -1);
                if (slot < 0)
                {
                    EnqueueFeedback("There are no free shortcut slots");
                    return false;
                }
            }

            foreach (var old in shortcuts)
                if (old.ObjectId == itemId)
                    client.RemoveShortcut(old.Index);
            client.AddShortcut((uint)slot, itemId, 0);
            inventorySyncDirty = true;
            return true;
        }

        private void OnItemDroppedOnShortcut(HudItemDragPayload payload, int slotIndex)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld || payload.Item == null || payload.Item.ObjectId == 0)
                return;
            var fromBar = payload.Source == HudItemDragSource.ToolbarShortcut && payload.SourceSlotIndex >= 0;
            var before = client.Character.GetShortcuts();
            var displaced = Array.Find(before, s => s.Index == (uint)slotIndex).ObjectId;
            if (fromBar)
            {
                // retail: gmToolbarUI::HandleDropRelease, the one dropped on takes the slot the drag left
                client.AddShortcut((uint)slotIndex, payload.Item.ObjectId, 0);
                if (displaced != 0 && displaced != payload.Item.ObjectId)
                    client.AddShortcut((uint)payload.SourceSlotIndex, displaced, 0);
                inventorySyncDirty = true;
                return;
            }

            if (!CreateShortcutToItem(payload.Item.ObjectId, slotIndex) || displaced == 0 || displaced == payload.Item.ObjectId)
                return;

            // retail: gmToolbarUI::GetFirstEmptyShortcutToTheRightOf, which wraps round both rows
            var shortcuts = client.Character.GetShortcuts();
            for (var offset = 1; offset < 18; offset++)
            {
                var candidate = (uint)((slotIndex + offset) % 18);
                if (!Array.Exists(shortcuts, s => s.Index == candidate))
                {
                    client.AddShortcut(candidate, displaced, 0);
                    break;
                }
            }
        }

        private void OnItemKey(ItemKeyAction action)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld || selectedTargetId == 0
                || !client.Objects.TryGet(selectedTargetId, out var item))
                return;

            switch (action)
            {
                // retail: ChatInterface::OnAction starts a tell to a selected player, by the range player IDs come from.
                case ItemKeyAction.TellSelected:
                    if (item.Id >= 0x50000001 && item.Id <= 0x6FFFFFFF)
                        hud?.BeginTellEntry(item.Name);
                    break;

                case ItemKeyAction.CreateShortcut:
                    CreateShortcutToItem(item.Id);
                    break;

                case ItemKeyAction.PutInMainPack:
                    RequestPickup(item.Id, mainPack: true);
                    break;

                // retail: CPlayerSystem, the give and drop selection actions
                case ItemKeyAction.GiveToPreviousSelection:
                    var targetId = previousSelectedTargetId;
                    if (targetId == 0 || targetId == item.Id || !client.Objects.TryGet(targetId, out var target))
                        break;
                    if ((target.Weenie.Type & ItemType.Creature) == 0)
                    {
                        EnqueueFeedback("You must select a creature or a character to give that to.");
                        break;
                    }
                    AttemptPlaceIn3D(PayloadFor(item), targetId, dropIfGiveFails: false);
                    SelectTarget(targetId, target);
                    break;

                case ItemKeyAction.Drop:
                    if (!IsObjectOwnedByPlayer(item.Id))
                        EnqueueFeedback("You must pick that up first");
                    else
                        AttemptPlaceIn3D(PayloadFor(item), 0, dropIfGiveFails: true);
                    break;
            }
        }

        // An item as a drag of it would bring it, with what the split slider has of it
        private HudItemDragPayload PayloadFor(KnownObject item) =>
            new(ToHudItemEntry(item, selected: false), HudItemDragSource.InventoryGrid, item.ContainerId, 0, EquipMask.None, SplitFor(item.Id));

        private bool IsObjectOwnedByPlayer(uint objectId)
        {
            var playerId = client?.Objects.PlayerId ?? 0u;
            if (playerId == 0 || objectId == 0)
                return false;
            if (objectId == playerId)
                return true;
            if (!client.Objects.TryGet(objectId, out var obj))
                return false;
            if (obj.ContainerId == playerId || obj.WielderId == playerId)
                return true;
            return obj.ContainerId != 0 && client.Objects.TryGet(obj.ContainerId, out var pack) && pack.ContainerId == playerId;
        }

        private bool RequestPickup(uint objectId, bool mainPack = false)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || client.Session.State != ClientSessionState.InWorld || objectId == 0)
                return false;

            var playerId = client.Objects.PlayerId;
            if (playerId == 0 || objectId == playerId || !client.Objects.TryGet(objectId, out var obj))
                return false;

            if (client.Combat.IsAttackInProgress)
            {
                EnqueueFeedback("You cannot move or use an item while attacking");
                return false;
            }

            var pack = mainPack ? playerId : PreferredPack();
            WatchEquipTask(PutInPacksAsync(objectId, pack, SplitFor(objectId)));
            ShowPickupPending(objectId, pack);
            return true;
        }

        private void OnItemDroppedOnContainer(HudItemDragPayload payload, uint targetContainerId, int targetSlotIndex)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld || payload.Item == null || targetContainerId == 0)
                return;
            if (client.Combat.IsAttackInProgress)
            {
                EnqueueFeedback("You cannot move or use an item while attacking");
                return;
            }

            var itemId = payload.Item.ObjectId;
            var isSplit = payload.SplitAmount > 0 && payload.SplitAmount < payload.Item.StackCount;
            if (isSplit && IsItemInOwnTrade(itemId))
                return;

            var ontoIcon = targetSlotIndex < 0;
            // retail: UIElement_ItemList::AcceptDragObject takes a drop past the last thing of a list as one at its end
            var listed = payload.Item.IsContainer ? client.Objects.GetSubContainers(targetContainerId) : client.Objects.GetContainerItems(targetContainerId);
            var placed = Math.Clamp(targetSlotIndex, 0, listed.Count);
            var slot = placed;
            if (!ontoIcon && payload.SourceContainerId == targetContainerId && payload.SourceSlotIndex >= 0)
            {
                // retail: UIElement_ItemList::AcceptDragObject sends nothing for a drop where the item already is.
                if (slot == payload.SourceSlotIndex || (!isSplit && slot == payload.SourceSlotIndex + 1))
                    return;

                // Moving a whole stack down the same container shifts the places after it up by one.
                if (!isSplit && payload.SourceSlotIndex < slot)
                    slot--;
            }

            WatchEquipTask(client.Inventory.MoveAsync(itemId, targetContainerId, (uint)slot, isSplit ? payload.SplitAmount : null, ontoStack: ontoIcon,
                orSidePack: true));
            // retail: the pending item takes the place it was dropped on, counted with the item still at its old one
            if (!ontoIcon)
                ShowPending(itemId, targetContainerId, placed);
        }

        // retail: CPlayerSystem::PlaceInBackpack shows the item first in the list on screen, packs excepted
        private void ShowPickupPending(uint itemId, uint packId)
        {
            if (hud != null && client.Objects.TryGet(itemId, out var item) && !ObjectTable.IsContainerObject(item))
                ShowPending(itemId, packId, 0);
        }

        // Nothing is shown when the request was declined, or another one is still waiting.
        private void ShowPending(uint itemId, uint listId, int index)
        {
            if (hud != null && client.Inventory.PendingItemId == itemId && client.Objects.TryGet(itemId, out var item))
                hud.ShowPendingItem(listId, index, ToHudItemEntry(item, item.Id == selectedTargetId), item.AppropriateName);
        }

        private void OnItemDroppedOnItem(HudItemDragPayload payload, HudItemEntry targetItem)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld || payload.Item == null || targetItem == null)
                return;
            if (client.Combat.IsAttackInProgress)
            {
                EnqueueFeedback("You cannot move or use an item while attacking");
                return;
            }

            if (client.Inventory.CanMerge(payload.Item.ObjectId, targetItem.ObjectId))
            {
                if (IsItemInOwnTrade(payload.Item.ObjectId) || IsItemInOwnTrade(targetItem.ObjectId))
                {
                    EnqueueFeedback("You cannot merge items while they are being traded.");
                    return;
                }

                WatchEquipTask(client.Inventory.MergeAsync(payload.Item.ObjectId, targetItem.ObjectId, payload.SplitAmount > 0 ? payload.SplitAmount : null,
                    carriedOnly: false));
                return;
            }

            if (targetItem.ContainerId != 0)
                OnItemDroppedOnContainer(payload, targetItem.ContainerId, targetItem.SlotIndex);
        }

        private const EquipMask PaperdollBodyWearMask = (EquipMask)0x08007FFFu;

        private void OnItemDroppedOnPaperdoll(HudItemDragPayload payload, EquipMask targetMask)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld || payload.Item == null)
                return;
            if (client.Combat.IsAttackInProgress)
            {
                EnqueueFeedback("You cannot move or use an item while attacking");
                return;
            }

            if (targetMask == EquipMask.None)
            {
                var valid = client.Objects.TryGet(payload.Item.ObjectId, out var obj)
                    ? obj.Weenie.ValidLocations ?? EquipMask.None
                    : payload.Item.ValidLocations;
                if ((valid & PaperdollBodyWearMask) == 0)
                {
                    hud?.AddChatMessage("You can't put that item there", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                    return;
                }
            }

            EquipMask? requested = targetMask != EquipMask.None ? targetMask : null;
            WatchEquipTask(client.Inventory.EquipAsync(
                payload.Item.ObjectId,
                slot: requested,
                amount: payload.SplitAmount,
                picksUp: true));
        }

        private void OnItemDroppedOnWorld(HudItemDragPayload payload, int screenX, int screenY)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld || payload.Item == null)
                return;

            var targetId = 0u;
            if (currentContext != null)
            {
                var (rayOrigin, rayDir) = currentContext.ScreenPointToWorldRay(screenX, screenY);
                var excludeId = currentContext.IsFirstPerson ? client.Objects.PlayerId : 0u;
                targetId = WorldPicker.Pick(rayOrigin, rayDir, bridge.TrackedRootObjects, currentContext.IsObjectAdmittedInScene, excludeId);
            }

            AttemptPlaceIn3D(payload, targetId, dropIfGiveFails: true);
        }

        /// <summary>
        /// Gives an item to what it is aimed at, or drops it.
        /// The drop and give keys go the same way as a drag onto the world.
        /// retail: ItemHolder::AttemptPlaceIn3D
        /// </summary>
        /// <param name="targetId">What it is dragged onto, or 0 for the ground.</param>
        /// <param name="dropIfGiveFails">Whether it is dropped when the target can take nothing.</param>
        private void AttemptPlaceIn3D(HudItemDragPayload payload, uint targetId, bool dropIfGiveFails)
        {
            if (client.ItemUse.WhyNotReady() is { } notReady)
            {
                EnqueueFeedback(notReady);
                return;
            }

            var itemId = payload.Item.ObjectId;
            var isSplit = payload.SplitAmount > 0 && payload.SplitAmount < payload.Item.StackCount;
            var amount = isSplit ? payload.SplitAmount : Math.Max(1, payload.Item.StackCount);

            // The character itself comes first: what isn't carried yet is picked up that way.
            if (targetId != 0 && targetId == client.Objects.PlayerId)
            {
                WatchEquipTask(PutInPacksAsync(itemId, PreferredPack(), isSplit ? payload.SplitAmount : null));
                ShowPickupPending(itemId, PreferredPack());
                return;
            }

            if (!IsObjectOwnedByPlayer(itemId))
            {
                EnqueueFeedback($"You must first pick up the {payload.Item.AppropriateName}");
                return;
            }
            if (IsItemInOwnTrade(itemId))
            {
                EnqueueFeedback($"You are trading the {payload.Item.AppropriateName}, it cannot be dropped");
                return;
            }

            if (targetId != 0 && client.Objects.TryGet(targetId, out var target) && !target.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.UiHidden))
            {
                if (client.Inventory.CanMerge(itemId, targetId))
                {
                    WatchEquipTask(client.Inventory.MergeAsync(itemId, targetId, amount, carriedOnly: false));
                    return;
                }
                if (target.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Vendor))
                {
                    if (isSplit)
                    {
                        EnqueueFeedback("You must split the stack before selling it.");
                        return;
                    }
                    if (hud != null && hud.Vendor.IsOpen && hud.Vendor.VendorId == targetId)
                    {
                        OnItemDroppedOnVendor(payload);
                        return;
                    }
                    pendingVendorSellVendorId = targetId;
                    pendingVendorSellItemId = itemId;
                    ExecuteWorldUse(targetId, target);
                    return;
                }
                if (target.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Player)
                    && client.Character.HasOption(CharacterOptions1.DragItemOnPlayerOpensSecureTrade))
                {
                    if (isSplit)
                        EnqueueFeedback("You must split the stack before trading it.");
                    else
                        WatchUseTask(OpenTradeAndOfferAsync(targetId, itemId));
                    return;
                }
                if ((target.Weenie.Type & ItemType.Creature) != 0)
                {
                    WatchEquipTask(client.Inventory.GiveAsync(itemId, targetId, amount));
                    return;
                }
                if (ObjectTable.IsContainerObject(target))
                {
                    if (!target.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Openable))
                        EnqueueFeedback($"The {target.AppropriateName} is locked");
                    else if (targetId != openGroundContainerId)
                        EnqueueFeedback($"You must open the {target.AppropriateName} first");
                    else
                        OnItemDroppedOnContainer(payload, targetId, -1);
                    return;
                }

                if (!dropIfGiveFails)
                {
                    EnqueueFeedback($"Cannot give {payload.Item.AppropriateName} to {target.AppropriateName}");
                    return;
                }
            }

            if (!dropIfGiveFails)
                return;

            if (playerBodyInitialized && !playerBody.InContact)
            {
                EnqueueFeedback("You cannot do that in mid air");
                return;
            }

            WatchEquipTask(client.Inventory.DropAsync(itemId, isSplit ? payload.SplitAmount : null));
        }

        private static HudItemEntry ToHudItemEntry(KnownObject item, bool selected, int slotIndex = 0, int containedItemCount = 0)
        {
            var w = item.Weenie;
            var isContainer = ObjectTable.IsContainerObject(item);
            var structure = w.MaxStructure is ushort maxS && maxS > 0 && w.Structure is ushort curS
                ? Math.Clamp(curS / (float)maxS, 0f, 1f)
                : 1f;
            return new HudItemEntry
            {
                ObjectId = item.Id,
                Name = w.Name != null ? item.Name : $"Item 0x{item.Id:X8}",
                PluralName = w.Name != null ? item.PluralName : null,
                Icon = new ItemIconSpec(w.IconId, OverlayId: w.IconOverlayId ?? 0, UnderlayId: w.IconUnderlayId ?? 0, w.Type, w.UiEffects ?? UiEffects.Undef),
                StackCount = Math.Max(1, (int)item.StackSize),
                MaxStackSize = w.MaxStackSize ?? 0,
                WeenieClassId = w.ClassId,
                Burden = w.Burden ?? 0,
                Value = (int)item.Value,
                EquipSlot = item.WieldLocation,
                Priority = (uint)(w.Priority ?? 0),
                ValidLocations = w.ValidLocations ?? EquipMask.None,
                IsContainer = isContainer,
                ItemsCapacity = w.ItemsCapacity ?? 0,
                ContainersCapacity = w.ContainersCapacity ?? 0,
                ItemCount = containedItemCount,
                StructureFraction = structure,
                ContainerId = item.ContainerId,
                SlotIndex = slotIndex,
                Selected = selected
            };
        }
    }
}
