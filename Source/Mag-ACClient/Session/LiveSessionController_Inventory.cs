using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using ACE.DatLoader;
using ACE.Entity.Enum;
using ACE.Networking.Common.Messages.GameActions;

using Mag_ACClient.Assets;
using Mag_ACClient.Core;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.UI;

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
                    hudShortcuts.Add(new HudShortcutEntry
                    {
                        SlotIndex = (int)sc.Index,
                        ObjectId = sc.ObjectId,
                        Name = w.Name ?? $"Item 0x{sc.ObjectId:X8}",
                        Icon = isSelfPack
                            ? new ItemIconSpec(0, IsPlayer: true)
                            : new ItemIconSpec(w.IconId, OverlayId: w.IconOverlayId ?? 0, UnderlayId: w.IconUnderlayId ?? 0, w.Type, w.UiEffects ?? UiEffects.Undef),
                        StackCount = Math.Max(1, (int)scObj.StackSize)
                    });
                }
                else if (sc.SpellId != 0 && spellTable != null && spellTable.Spells.TryGetValue(sc.SpellId & 0xFFFFu, out var sb))
                {
                    hudShortcuts.Add(new HudShortcutEntry
                    {
                        SlotIndex = (int)sc.Index,
                        SpellId = sc.SpellId,
                        Name = sb.Name ?? $"Spell {sc.SpellId}",
                        Icon = new ItemIconSpec(sb.Icon, SpellId: sc.SpellId)
                    });
                }
            }
            hud.SetToolbarShortcuts(hudShortcuts);

            if (selectedTargetId != 0 && client.Objects.TryGet(selectedTargetId, out var selectedObj))
                hud.SetSelectedItemDetails(selectedObj.Id, Math.Max(1, (int)selectedObj.StackSize), updateManaFraction: false);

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
                spells.Sort((a, b) =>
                {
                    var cmp = a.DisplayOrder.CompareTo(b.DisplayOrder);
                    return cmp != 0 ? cmp : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                });
                hud.SetSpellbookEntries(spells);
            }

            hud.SpellbookFilterMask = client.Character.SpellbookFilters;
            hud.SetSpellBars(client.Character.GetSpellBars());
            SyncSpellComponentsAndEndowment(playerId, spellTable);
            hud.Vendor.PlayerPyreals = CountCarriedPyreals(playerId);
            ProcessPendingSplitStagings(playerId);
        }

        private void RequestSplitAndStage(KnownObject known, int splitAmount, PendingSplitTarget target, uint tradeSlot = 0)
        {
            if (client == null || known == null || splitAmount < 1)
                return;
            var playerId = client.Objects.PlayerId;
            if (playerId == 0)
                return;

            var existingIds = new HashSet<uint>();
            foreach (var item in client.Objects.GetContainerItems(playerId))
                existingIds.Add(item.Id);
            foreach (var pack in client.Objects.GetSubContainers(playerId))
                foreach (var item in client.Objects.GetContainerItems(pack.Id))
                    existingIds.Add(item.Id);

            pendingSplitStagings.Add(new PendingSplitStaging(
                target,
                known.Id,
                known.Weenie.ClassId,
                splitAmount,
                tradeSlot,
                existingIds,
                inWorldSeconds));

            _ = client.Inventory.SplitToContainerAsync(known.Id, playerId, 0, splitAmount).ContinueWith(t =>
            {
                inventorySyncDirty = true;
                if (t.IsCompletedSuccessfully && t.Result.Outcome != InventoryOutcome.Moved)
                    EnqueueFeedback($"Could not split {known.Name}.");
            }, TaskScheduler.Default);
        }

        private void ProcessPendingSplitStagings(uint playerId)
        {
            if (pendingSplitStagings.Count == 0 || client == null || hud == null)
                return;

            for (var i = pendingSplitStagings.Count - 1; i >= 0; i--)
            {
                var pending = pendingSplitStagings[i];
                if (inWorldSeconds - pending.CreatedTime > 5.0)
                {
                    pendingSplitStagings.RemoveAt(i);
                    continue;
                }

                KnownObject match = null;
                void Scan(IReadOnlyList<KnownObject> list)
                {
                    if (match != null)
                        return;
                    foreach (var obj in list)
                        if (obj.Id != pending.SourceObjectId
                            && !pending.ExistingIds.Contains(obj.Id)
                            && (pending.WeenieClassId == 0 || obj.Weenie.ClassId == pending.WeenieClassId)
                            && Math.Max(1, (int)obj.StackSize) == pending.SplitAmount)
                        {
                            match = obj;
                            return;
                        }
                }
                Scan(client.Objects.GetContainerItems(playerId));
                if (match == null)
                    foreach (var pack in client.Objects.GetSubContainers(playerId))
                        Scan(client.Objects.GetContainerItems(pack.Id));

                if (match == null)
                    continue;

                pendingSplitStagings.RemoveAt(i);
                switch (pending.Target)
                {
                    case PendingSplitTarget.VendorSell:
                        if (hud.Vendor.IsOpen)
                            TryAddItemToVendorSellBasket(match, feedbackOnReject: true);
                        break;
                    case PendingSplitTarget.SecureTrade:
                        if (client.Trade.IsOpen)
                            client.Trade.AddItem(match.Id, pending.TradeSlot);
                        break;
                    case PendingSplitTarget.Slumlord:
                        if (hud.Slumlord.IsOpen && !hud.Slumlord.TryStageItem(ToHudItemEntry(match, selected: false)))
                            EnqueueFeedback($"The {match.Name} is not required for this payment.");
                        break;
                }
            }
        }

        private int CountCarriedPyreals(uint playerId)
        {
            long total = 0;
            void Scan(IReadOnlyList<KnownObject> items)
            {
                foreach (var obj in items)
                    if ((obj.Weenie.Type & ItemType.Money) != 0)
                        total += Math.Max(1, obj.StackSize);
            }
            Scan(client.Objects.GetContainerItems(playerId));
            foreach (var pack in client.Objects.GetSubContainers(playerId))
                Scan(client.Objects.GetContainerItems(pack.Id));
            return (int)Math.Min(total, int.MaxValue);
        }

        private void OnItemDroppedOnVendor(HudItemDragPayload payload)
        {
            if (hud == null || client == null || !hud.Vendor.IsOpen || payload.Item == null)
                return;
            if (!IsObjectOwnedByPlayer(payload.Item.ObjectId) || !client.Objects.TryGet(payload.Item.ObjectId, out var known))
                return;

            if (ObjectTable.IsContainerObject(known))
            {
                var children = client.Objects.GetContainerItems(known.Id);
                if (children.Count > 0)
                {
                    EnqueueFeedback($"Selling contents of {known.Name}", isError: false);
                    foreach (var child in children)
                        if (!ObjectTable.IsContainerObject(child))
                            TryAddItemToVendorSellBasket(child);
                    return;
                }
            }

            var stack = Math.Max(1, (int)known.StackSize);
            if (payload.SplitAmount > 0 && payload.SplitAmount < stack)
            {
                RequestSplitAndStage(known, payload.SplitAmount, PendingSplitTarget.VendorSell);
                return;
            }

            TryAddItemToVendorSellBasket(known, feedbackOnReject: true);
        }

        private void TryAddItemToVendorSellBasket(KnownObject known, bool feedbackOnReject = false)
        {
            var w = known.Weenie;
            var hasMagic = (w.UiEffects ?? UiEffects.Undef).HasFlag(UiEffects.Magical);
            var stack = Math.Max(1, (int)known.StackSize);
            var totalVal = (int)known.Value;
            var unitVal = stack > 1 ? totalVal / stack : totalVal;
            if (!hud.Vendor.AcceptsItemForSale(w.Type, unitVal, hasMagic))
            {
                if (feedbackOnReject)
                    EnqueueFeedback($"{hud.Vendor.VendorName} does not buy {known.Name}.");
                return;
            }

            if (hud.Vendor.SellBasket.Exists(s => s.ObjectId == known.Id))
                return;

            hud.Vendor.SellBasket.Add(new VendorBasketEntry
            {
                ObjectId = known.Id,
                Name = known.Name,
                Icon = ToHudItemEntry(known, selected: false).Icon,
                UnitValue = unitVal,
                Count = stack,
                MaxCount = stack,
                IsTradeNote = (w.Type & ItemType.PromissoryNote) != 0
            });
            hud.SelectVendorTab(2);
        }

        private void FillVendorComponents()
        {
            if (hud == null || client == null || !hud.Vendor.IsOpen)
                return;

            var added = 0;
            foreach (var comp in hud.SpellComponents)
            {
                var need = comp.DesiredCount - comp.OwnedCount;
                if (need <= 0)
                    continue;
                var stock = hud.Vendor.StockItems.Find(s => s.WeenieClassId == comp.WeenieClassId);
                if (stock == null)
                    continue;

                var cap = stock.StockAmount > 0 ? Math.Min(5000, stock.StockAmount) : 5000;
                var existing = hud.Vendor.BuyBasket.Find(b => b.ObjectId == stock.ObjectId);
                if (existing != null)
                    existing.Count = Math.Clamp(existing.Count + need, 1, cap);
                else
                    hud.Vendor.BuyBasket.Add(new VendorBasketEntry
                    {
                        ObjectId = stock.ObjectId,
                        Name = stock.Name,
                        Icon = stock.Icon,
                        UnitValue = stock.UnitValue,
                        Count = Math.Clamp(need, 1, cap),
                        MaxCount = cap,
                        IsTradeNote = stock.IsTradeNote
                    });
                added++;
            }

            if (added > 0)
            {
                hud.SelectVendorTab(1);
                EnqueueFeedback($"Added {added} component type(s) to buy list.", isError: false);
            }
            else
                EnqueueFeedback("No needed spell components found at this vendor.", isError: false);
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

            var clearedVer = client.Trade.AcceptanceClearedVersion;
            if (clearedVer != lastTradeAcceptanceClearedVersion)
            {
                lastTradeAcceptanceClearedVersion = clearedVer;
                t.Reset();
                return;
            }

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

        private void WatchInventoryTask(Task<InventoryResult> task)
        {
            _ = task.ContinueWith(t =>
            {
                inventorySyncDirty = true;
                if (t.IsCompletedSuccessfully)
                {
                    var res = t.Result;
                    if (res.Outcome == InventoryOutcome.Busy)
                        EnqueueFeedback("You can only move or use one item at a time");
                    else if (res.Outcome == InventoryOutcome.Refused && res.Error != WeenieError.None)
                        EnqueueFeedback(CombatMessageFormatter.FormatWeenieError(res.Error));
                }
            }, TaskScheduler.Default);
        }

        private void WatchEquipTask(Task<EquipResult> task)
        {
            _ = task.ContinueWith((Task<EquipResult> t) =>
            {
                inventorySyncDirty = true;
                if (t.IsCompletedSuccessfully)
                {
                    var res = t.Result;
                    if (res.Outcome != InventoryOutcome.Moved)
                    {
                        if (!string.IsNullOrEmpty(res.Message))
                            EnqueueFeedback(res.Message);
                        else if (res.Outcome == InventoryOutcome.Busy)
                            EnqueueFeedback("You can only move or use one item at a time");
                        else if (res.Error != WeenieError.None)
                            EnqueueFeedback(CombatMessageFormatter.FormatWeenieError(res.Error));
                    }
                }
            }, TaskScheduler.Default);
        }

        private void WatchUseTask(Task<UseResult> task)
        {
            _ = task.ContinueWith((Task<UseResult> t) =>
            {
                inventorySyncDirty = true;
                if (t.IsCompletedSuccessfully)
                {
                    var res = t.Result;
                    if (!res.Succeeded)
                    {
                        var text = !string.IsNullOrEmpty(res.Message)
                            ? res.Message
                            : CombatMessageFormatter.FormatWeenieError(res.Error);
                        if (!string.IsNullOrEmpty(text))
                            EnqueueFeedback(text);
                    }
                }
            }, TaskScheduler.Default);
        }

        private bool IsItemInOwnTrade(uint objectId)
        {
            if (client == null || !client.Trade.IsOpen || objectId == 0)
                return false;

            foreach (var id in client.Trade.GetOwnItems())
                if (id == objectId)
                    return true;

            return false;
        }

        private void ExecuteWorldUse(uint objectId, KnownObject known)
        {
            if (client == null)
                return;

            if (known != null && !IsObjectOwnedByPlayer(objectId) && known.Position.IsInWorld)
                client.Motion.YieldControlToServer();

            WatchUseTask(client.ItemUse.UseAsync(objectId, shutdownCts.Token));
            if (known != null)
            {
                var notice = (known.Weenie.Type & ItemType.Creature) != 0
                    ? $"Approaching {known.Name}"
                    : $"Using the {known.Name}";
                EnqueueFeedback(notice, isError: false, notice: true, chat: false);
            }
        }

        private void RequestUse(uint objectId)
        {
            if (objectId == 0 || client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            client.Objects.TryGet(objectId, out var obj);
            if (obj != null && hud != null && hud.Vendor.IsOpen && obj.ContainerId == hud.Vendor.VendorId)
                return;

            if (objectId != client.Objects.PlayerId
                && obj != null
                && obj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Player))
            {
                if (client.Combat.Mode != CombatMode.NonCombat)
                    EnqueueFeedback("You must be in peace mode to trade with another player.");
                else
                    client.Trade.Open(objectId);
                return;
            }

            if (obj != null && IsObjectOwnedByPlayer(objectId) && ObjectTable.IsContainerObject(obj))
            {
                if (hud != null)
                {
                    hud.ShowPanelsDock = true;
                    hud.SelectTab(HudPanelTab.Inventory);
                    hud.SelectInventoryContainer(objectId);
                }
                return;
            }

            if (obj != null && IsItemInOwnTrade(objectId))
            {
                EnqueueFeedback($"You cannot use the {obj.Name} because you are trading it");
                return;
            }

            var plan = client.ItemUse.InspectUse(objectId, openGroundContainerId);
            switch (plan.Action)
            {
                case RetailUseAction.PickUp:
                    if (obj != null && !IsObjectOwnedByPlayer(objectId) && obj.Position.IsInWorld)
                        client.Motion.YieldControlToServer();
                    WatchInventoryTask(client.Inventory.PickUpAsync(objectId));
                    break;

                case RetailUseAction.Unequip:
                    WatchEquipTask(client.Inventory.UnequipAsync(objectId));
                    break;

                case RetailUseAction.Wear:
                case RetailUseAction.Wield:
                case RetailUseAction.WieldLeft:
                    WatchEquipTask(client.Inventory.AutoEquipAsync(
                        objectId,
                        preferLeftHand: plan.Action == RetailUseAction.WieldLeft));
                    break;

                case RetailUseAction.UseWithTarget:
                    if (obj != null && hud != null)
                    {
                        var w = obj.Weenie;
                        var icon = new ItemIconSpec(w.IconId, OverlayId: w.IconOverlayId ?? 0, UnderlayId: w.IconUnderlayId ?? 0, w.Type, w.UiEffects ?? UiEffects.Undef);
                        hud.BeginUseTargetMode(objectId, obj.Name, icon);
                        EnqueueFeedback($"Select your target before using the {obj.Name}", isError: false);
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
                            EnqueueFeedback($"You can't open or close this {obj.Name} that way");
                            break;
                        }
                        if (ObjectTable.IsContainerObject(obj) && !IsObjectOwnedByPlayer(objectId) && !obj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Openable))
                        {
                            EnqueueFeedback($"The {obj.Name} is locked");
                            break;
                        }
                        if (client.Combat.IsAttackable(objectId) && client.Combat.Mode == CombatMode.NonCombat)
                        {
                            EnqueueFeedback($"To attack {obj.Name}, click on the dove icon first");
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

            if (target != null && !IsObjectOwnedByPlayer(targetObjectId) && target.Position.IsInWorld)
                client.Motion.YieldControlToServer();

            WatchUseTask(client.ItemUse.UseAsync(sourceObjectId, targetObjectId, shutdownCts.Token));
        }

        private void RequestUseWithTarget(uint sourceObjectId, uint targetObjectId)
        {
            if (sourceObjectId == 0 || targetObjectId == 0 || client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            client.Objects.TryGet(sourceObjectId, out var srcObj);
            client.Objects.TryGet(targetObjectId, out var tgtObj);
            if (srcObj != null && IsItemInOwnTrade(targetObjectId))
            {
                EnqueueFeedback($"You can't use the {srcObj.Name} on an item you are trading");
                return;
            }

            var refusal = client.ItemUse.ValidateTarget(sourceObjectId, targetObjectId);
            if (!string.IsNullOrEmpty(refusal))
            {
                EnqueueFeedback(refusal);
                return;
            }

            if (srcObj != null && tgtObj != null)
            {
                var useLine = tgtObj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Player)
                    ? $"Using the {srcObj.Name} on {tgtObj.Name}"
                    : $"Using the {srcObj.Name} with the {tgtObj.Name}";
                EnqueueFeedback(useLine, isError: false, notice: true, chat: false);

                // Retail ItemHolder::TargetAcquired (0x588EF0): empty Mana Stone Retained guard & drain confirmation.
                var isEmptyManaStone = (srcObj.Weenie.Type & ItemType.ManaStone) != 0
                    && ((srcObj.Weenie.UiEffects ?? UiEffects.Undef) & UiEffects.Magical) == 0;
                if (isEmptyManaStone)
                {
                    if (tgtObj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Retained))
                    {
                        EnqueueFeedback("You cannot drain the mana of this item because it is \"Retained\".");
                        return;
                    }
                    if (hud != null)
                    {
                        hud.ShowLocalConfirmation(
                            $"Are you sure you want to attempt to destroy your {tgtObj.Name} and drain its mana into this stone?",
                            accepted => { if (accepted) ExecuteUseWithTarget(sourceObjectId, targetObjectId, srcObj, tgtObj); });
                        return;
                    }
                }

                // Retail ItemHolder::TargetAcquired: salvage application warning when UseCraftSuccessDialog is off.
                if ((srcObj.Weenie.Type & ItemType.TinkeringMaterial) != 0
                    && !client.Character.HasOption(CharacterOptions1.UseCraftSuccessDialog)
                    && hud != null)
                {
                    var materialName = (srcObj.Name ?? "salvage").Replace(" (100)", string.Empty, StringComparison.Ordinal);
                    hud.ShowLocalConfirmation(
                        $"Are you sure you want to apply the {materialName} to the {tgtObj.Name}? The {tgtObj.Name} may be destroyed.",
                        accepted => { if (accepted) ExecuteUseWithTarget(sourceObjectId, targetObjectId, srcObj, tgtObj); });
                    return;
                }
            }

            ExecuteUseWithTarget(sourceObjectId, targetObjectId, srcObj, tgtObj);
        }

        private void OnShortcutActivated(int slotIndex)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            foreach (var sc in client.Character.GetShortcuts())
                if (sc.Index == (uint)slotIndex)
                {
                    if (sc.ObjectId != 0)
                    {
                        if (hud != null && hud.IsUseTargetMode)
                        {
                            var sourceId = hud.UseTarget.Value.SourceObjectId;
                            hud.CancelUseTargetMode();
                            RequestUseWithTarget(sourceId, sc.ObjectId);
                        }
                        else if (hud != null && (sc.ObjectId == client.Objects.PlayerId
                            || (client.Objects.TryGet(sc.ObjectId, out var scPack) && ObjectTable.IsContainerObject(scPack) && IsObjectOwnedByPlayer(sc.ObjectId))))
                        {
                            hud.ShowPanelsDock = true;
                            hud.SelectTab(HudPanelTab.Inventory);
                            hud.SelectInventoryContainer(sc.ObjectId);
                        }
                        else
                            RequestUse(sc.ObjectId);
                    }
                    else if (sc.SpellId != 0)
                        RequestCastSpell(sc.SpellId);
                    return;
                }
        }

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

        private void RequestPickup(uint objectId)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || client.Session.State != ClientSessionState.InWorld || objectId == 0)
                return;

            var playerId = client.Objects.PlayerId;
            if (playerId == 0 || objectId == playerId || !client.Objects.TryGet(objectId, out var obj))
                return;

            if (client.Combat.IsAttackInProgress)
            {
                EnqueueFeedback("You cannot move or use an item while attacking");
                return;
            }

            if (obj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Stuck) || (obj.Weenie.Type & ItemType.Creature) != 0)
            {
                EnqueueFeedback($"You cannot pick up the {obj.Name}");
                return;
            }

            var targetContainerId = hud != null && hud.ActiveInventoryContainerId != 0 && IsObjectOwnedByPlayer(hud.ActiveInventoryContainerId)
                ? hud.ActiveInventoryContainerId
                : playerId;
            if (targetContainerId == objectId)
                targetContainerId = playerId;

            WatchInventoryTask(client.Inventory.PutInContainerAsync(objectId, targetContainerId, 0));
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
            var adjustedSlot = Math.Max(0, targetSlotIndex);
            // Moving a whole stack downward within the same container shifts indices left by 1 once removed.
            if (!isSplit && payload.SourceContainerId == targetContainerId && payload.SourceSlotIndex >= 0 && payload.SourceSlotIndex < adjustedSlot)
                adjustedSlot--;

            var slot = (uint)adjustedSlot;
            if (isSplit)
                WatchInventoryTask(client.Inventory.SplitToContainerAsync(itemId, targetContainerId, slot, payload.SplitAmount));
            else
                WatchInventoryTask(client.Inventory.PutInContainerAsync(itemId, targetContainerId, slot));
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

            if (client.Objects.TryGet(payload.Item.ObjectId, out var srcObj)
                && client.Objects.TryGet(targetItem.ObjectId, out var dstObj)
                && Inventory.CanMergeStacks(srcObj, dstObj, out var mergeCount))
            {
                var amount = payload.SplitAmount > 0 ? Math.Min(payload.SplitAmount, mergeCount) : mergeCount;
                WatchInventoryTask(client.Inventory.MergeAsync(srcObj.Id, dstObj.Id, amount));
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
            WatchEquipTask(client.Inventory.AutoEquipAsync(
                payload.Item.ObjectId,
                targetSlot: requested,
                preferLeftHand: targetMask == EquipMask.Shield,
                splitAmount: payload.SplitAmount));
        }

        private void OnItemDroppedOnWorld(HudItemDragPayload payload, int screenX, int screenY)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld || payload.Item == null)
                return;
            if (client.Combat.IsAttackInProgress)
            {
                EnqueueFeedback("You cannot move or use an item while attacking");
                return;
            }

            var itemId = payload.Item.ObjectId;
            if (!IsObjectOwnedByPlayer(itemId))
            {
                EnqueueFeedback($"You must first pick up the {payload.Item.Name}");
                return;
            }
            if (IsItemInOwnTrade(itemId))
            {
                EnqueueFeedback($"You are trading the {payload.Item.Name}, it cannot be dropped");
                return;
            }

            var isSplit = payload.SplitAmount > 0 && payload.SplitAmount < payload.Item.StackCount;
            var amount = isSplit ? payload.SplitAmount : Math.Max(1, payload.Item.StackCount);

            if (currentContext != null)
            {
                var (rayOrigin, rayDir) = currentContext.ScreenPointToWorldRay(screenX, screenY);
                var excludeId = currentContext.IsFirstPerson ? client.Objects.PlayerId : 0u;
                var pickedId = WorldPicker.Pick(rayOrigin, rayDir, bridge.TrackedRootObjects, currentContext.IsObjectAdmittedInScene, excludeId);
                if (pickedId != 0 && client.Objects.TryGet(pickedId, out var target) && !target.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.UiHidden))
                {
                    if (pickedId == client.Objects.PlayerId)
                    {
                        OnItemDroppedOnContainer(payload, client.Objects.PlayerId, 0);
                        return;
                    }
                    if (client.Objects.TryGet(itemId, out var srcObj) && Inventory.CanMergeStacks(srcObj, target, out var mergeCount))
                    {
                        WatchInventoryTask(client.Inventory.MergeAsync(itemId, pickedId, Math.Min(amount, mergeCount)));
                        return;
                    }
                    if (target.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Vendor))
                    {
                        if (isSplit)
                        {
                            EnqueueFeedback("You must split the stack before selling it.");
                            return;
                        }
                        if (hud != null && hud.Vendor.IsOpen && hud.Vendor.VendorId == pickedId)
                        {
                            OnItemDroppedOnVendor(payload);
                            return;
                        }
                        pendingVendorSellVendorId = pickedId;
                        pendingVendorSellItemId = itemId;
                        ExecuteWorldUse(pickedId, target);
                        return;
                    }
                    if (target.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Player) && pickedId != client.Objects.PlayerId)
                    {
                        if (isSplit)
                        {
                            EnqueueFeedback("You must split the stack before trading it.");
                            return;
                        }
                        if (client.Trade.IsOpen && client.Trade.PartnerId == pickedId)
                        {
                            client.Trade.AddItem(itemId, (uint)client.Trade.GetOwnItems().Length);
                            return;
                        }
                        if (client.Trade.IsOpen && client.Trade.PartnerId != pickedId)
                        {
                            EnqueueFeedback("You are already trading with someone else.");
                            return;
                        }
                        if (client.Combat.Mode != CombatMode.NonCombat)
                        {
                            EnqueueFeedback("You need to be in peace mode to trade.");
                            return;
                        }
                        if (client.Character.HasOption(CharacterOptions1.DragItemOnPlayerOpensSecureTrade))
                        {
                            pendingTradeAddItemId = itemId;
                            pendingTradePartnerId = pickedId;
                            client.Trade.Open(pickedId);
                            return;
                        }
                    }
                    if ((target.Weenie.Type & ItemType.Creature) != 0)
                    {
                        client.Motion.YieldControlToServer();
                        WatchInventoryTask(client.Inventory.GiveAsync(pickedId, itemId, amount));
                        return;
                    }
                    if (ObjectTable.IsContainerObject(target))
                    {
                        if (!target.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Openable))
                        {
                            EnqueueFeedback($"The {target.Name} is locked");
                            return;
                        }
                        if (pickedId != openGroundContainerId)
                        {
                            EnqueueFeedback($"You must open the {target.Name} first");
                            return;
                        }
                        OnItemDroppedOnContainer(payload, openGroundContainerId, 0);
                        return;
                    }
                }
            }

            if (playerBodyInitialized && !playerBody.InContact)
            {
                EnqueueFeedback("You cannot do that in mid air");
                return;
            }

            if (isSplit)
                WatchInventoryTask(client.Inventory.SplitTo3DAsync(itemId, payload.SplitAmount));
            else
                WatchInventoryTask(client.Inventory.DropAsync(itemId));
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
                Name = w.Name ?? $"Item 0x{item.Id:X8}",
                Icon = new ItemIconSpec(w.IconId, OverlayId: w.IconOverlayId ?? 0, UnderlayId: w.IconUnderlayId ?? 0, w.Type, w.UiEffects ?? UiEffects.Undef),
                StackCount = Math.Max(1, (int)item.StackSize),
                MaxStackSize = w.MaxStackSize ?? 0,
                WeenieClassId = w.ClassId,
                Burden = w.Burden ?? 0,
                Value = (int)item.Value,
                EquipSlot = item.WieldLocation,
                ValidLocations = w.ValidLocations ?? EquipMask.None,
                IsContainer = isContainer,
                ItemsCapacity = w.ItemsCapacity ?? 0,
                ItemCount = containedItemCount,
                StructureFraction = structure,
                ContainerId = item.ContainerId,
                SlotIndex = slotIndex,
                Selected = selected
            };
        }
    }
}
