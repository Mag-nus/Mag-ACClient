using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core;
using Mag_ACClient.UI;

namespace Mag_ACClient
{
    public sealed partial class LiveSessionController
    {
        /// <summary>
        /// Watches the object a window is about, as the retail client has its range looked at.
        /// </summary>
        private sealed class PanelRange
        {
            private readonly ObjectRangeWatch watch;
            private uint watched;
            private volatile uint left;

            public PanelRange(GameClient client) => watch = client.CreateRangeWatch(objectId => left = objectId);

            /// <summary>
            /// Whether the character is out of reach of the object, which is 0 while no window is open.
            /// </summary>
            /// <param name="range">In meters, or null for as far as the object can be used from.</param>
            public bool HasLeft(uint objectId, float? range = null)
            {
                if (objectId != watched)
                {
                    watched = objectId;
                    left = 0;
                    if (objectId == 0)
                        watch.Stop();
                    else
                        watch.Start(objectId, range);
                }

                return objectId != 0 && left == objectId;
            }
        }

        private PanelRange bookRange;
        private PanelRange slumlordRange;
        private PanelRange vendorRange;

        private void SyncHousePanelState()
        {
            if (hud == null || client == null)
                return;

            hud.CurrentUnixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var h = hud.House;
            h.PurchaseCooldownTimestamp = (uint)Math.Max(0, client.Character.GetInt(PropertyInt.HousePurchaseTimestamp) ?? 0);

            if (client.Housing.Own is HouseData data)
            {
                h.HasHouse = true;
                h.HouseTypeId = (int)data.Type;
                h.BuyTime = data.BuyTime;
                h.RentTime = data.RentTime;
                h.MaintenanceFree = data.MaintenanceFree;
                if (data.Type != HouseType.Apartment && data.Position.Cell != 0 && TryOutsideCoords(data.Position, out var hx, out var hy))
                {
                    h.HasCoordinates = true;
                    h.CoordX = hx;
                    h.CoordY = hy;
                }
                else
                    h.HasCoordinates = false;

                h.BuyCosts.Clear();
                if (data.Buy != null)
                    for (var i = 0; i < data.Buy.Count; i++)
                    {
                        var p = data.Buy[i];
                        h.BuyCosts.Add(new HudHousePaymentEntry(p.Amount, p.Paid, p.ClassId, p.Name ?? string.Empty, p.PluralName ?? string.Empty));
                    }

                h.RentCosts.Clear();
                if (data.Rent != null)
                    for (var i = 0; i < data.Rent.Count; i++)
                    {
                        var p = data.Rent[i];
                        h.RentCosts.Add(new HudHousePaymentEntry(p.Amount, p.Paid, p.ClassId, p.Name ?? string.Empty, p.PluralName ?? string.Empty));
                    }
            }
            else
                h.Clear();
        }

        private void SyncSalvageHousingAndBarber(Vector3 playerOrigin)
        {
            if (hud == null || client == null)
                return;

            var ch = client.Character;

            // Remove salvaged or moved items no longer owned by the player.
            if (hud.Salvage.IsOpen)
            {
                if (!IsObjectOwnedByPlayer(hud.Salvage.ToolId))
                    hud.CloseSalvagePanel();
                else
                    for (var i = hud.Salvage.Items.Count - 1; i >= 0; i--)
                        if (!IsObjectOwnedByPlayer(hud.Salvage.Items[i].ObjectId))
                            hud.Salvage.RemoveItem(hud.Salvage.Items[i].ObjectId);
            }

            // retail: gmVendorUI::RecvNotice_ServerSaysMoveItem takes what is no longer carried off the sell list
            if (hud.Vendor.IsOpen)
                for (var i = hud.Vendor.SellBasket.Count - 1; i >= 0; i--)
                    if (!IsObjectOwnedByPlayer(hud.Vendor.SellBasket[i].ObjectId))
                        hud.Vendor.SellBasket.RemoveAt(i);

            var salvageVer = ch.SalvageResultVersion;
            if (salvageVer != lastSalvageResultVersion)
            {
                foreach (var sr in ch.SalvageResultsSince(lastSalvageResultVersion))
                {
                    // retail: ClientUISystem::Handle_Inventory__Recv_SalvageOperationsResultData
                    if (IsMessageTypeGloballySquelched(ChatMessageType.Salvaging))
                        continue;

                    var entries = new List<HudSalvageResultEntry>(sr.Results?.Count ?? 0);
                    if (sr.Results != null)
                        for (var i = 0; i < sr.Results.Count; i++)
                        {
                            var r = sr.Results[i];
                            entries.Add(new HudSalvageResultEntry(AppraisalSystem.MaterialName((int)r.Material) ?? FormatEnumLabel(r.Material.ToString()), r.Workmanship, r.Units));
                        }

                    var notSalv = new List<string>(sr.NotSalvageable?.Count ?? 0);
                    if (sr.NotSalvageable != null)
                        for (var i = 0; i < sr.NotSalvageable.Count; i++)
                        {
                            // retail: GenerateNonSuitablesString names each without its material, and leaves out what it doesn't know of
                            if (client.Objects.TryGet(sr.NotSalvageable[i], out var obj))
                                notSalv.Add(obj.Weenie.Name);
                        }

                    // retail: "Salvaging Failed!" goes by the report's list, so one of unknown things alone says nothing
                    if (entries.Count == 0 && notSalv.Count == 0 && sr.NotSalvageable?.Count > 0)
                        continue;

                    var lines = HudSalvageState.FormatResultMessages(AppraisalSystem.WeaponSkillName((Skill)sr.SkillUsed), entries, notSalv, sr.AugmentationBonus);
                    var color = ChatManager.GetChannelColor(ChatMessageType.Broadcast);
                    for (var i = 0; i < lines.Count; i++)
                        hud.AddChatMessage(lines[i], color, ChatMessageType.Broadcast);
                }
                lastSalvageResultVersion = salvageVer;
            }

            var profileVer = client.Housing.ProfileVersion;
            if (profileVer != lastHouseProfileVersion)
            {
                lastHouseProfileVersion = profileVer;
                if (client.Housing.LastProfile is GameEventHouseProfile hp)
                {
                    var buy = new List<HudHousePaymentEntry>(hp.Profile.Buy?.Count ?? 0);
                    if (hp.Profile.Buy != null)
                        for (var i = 0; i < hp.Profile.Buy.Count; i++)
                        {
                            var p = hp.Profile.Buy[i];
                            buy.Add(new HudHousePaymentEntry(p.Amount, p.Paid, p.ClassId, p.Name ?? string.Empty, p.PluralName ?? string.Empty));
                        }

                    var rent = new List<HudHousePaymentEntry>(hp.Profile.Rent?.Count ?? 0);
                    if (hp.Profile.Rent != null)
                        for (var i = 0; i < hp.Profile.Rent.Count; i++)
                        {
                            var p = hp.Profile.Rent[i];
                            rent.Add(new HudHousePaymentEntry(p.Amount, p.Paid, p.ClassId, p.Name ?? string.Empty, p.PluralName ?? string.Empty));
                        }

                    hud.CloseSalvagePanel();
                    hud.Slumlord.Open(
                        hp.SlumlordId,
                        hp.Profile.DwellingId,
                        hp.Profile.OwnerId,
                        hp.Profile.OwnerName,
                        (int)hp.Profile.Type,
                        hp.Profile.MaintenanceFree,
                        buy,
                        rent);
                }
            }

            if (houseTransactionPending)
            {
                houseTransactionPending = false;
                if (hud.Slumlord.IsOpen && hud.Slumlord.SlumlordId != 0)
                    client.Housing.QuerySign(hud.Slumlord.SlumlordId);
            }

            // retail: gmSlumlordUI closes once the slumlord is more than 9 m off
            slumlordRange ??= new PanelRange(client);
            if (slumlordRange.HasLeft(hud.Slumlord.IsOpen ? hud.Slumlord.SlumlordId : 0, 9f))
                hud.CloseSlumlordPanel();

            if (hud.Slumlord.IsOpen)
            {
                    // retail: gmSlumlordUI::RecvNotice_ServerSaysMoveItem and RecvNotice_BeingDeleted
                    foreach (var item in hud.Slumlord.BuyStagedItems.Concat(hud.Slumlord.RentStagedItems).ToList())
                        if (!IsObjectOwnedByPlayer(item.ObjectId))
                            hud.Slumlord.RemoveStagedItem(item.ObjectId);
            }

            var barberVer = ch.BarberVersion;
            if (barberVer != lastBarberVersion)
            {
                lastBarberVersion = barberVer;
                if (ch.ActiveBarber is GameEventStartBarber b)
                {
                    var heritage = (uint)Math.Max(1, ch.GetInt(PropertyInt.HeritageGroup) ?? 1);
                    var gender = (uint)Math.Max(1, ch.GetInt(PropertyInt.Gender) ?? 1);
                    var headObj = b.HeadObject;
                    if (headObj == 0 && bridge.TryGetVisual(client.Objects.PlayerId, out var playerVis) && playerVis.Appearance.PartSwaps != null)
                        for (var i = 0; i < playerVis.Appearance.PartSwaps.Count; i++)
                            if (playerVis.Appearance.PartSwaps[i].PartIndex == 0x10)
                            {
                                headObj = playerVis.Appearance.PartSwaps[i].PartId;
                                break;
                            }
                    hud.Barber.Open(
                        new HudBarberFinishData(
                            b.BasePalette,
                            headObj,
                            b.HairTexture,
                            b.DefaultHairTexture,
                            b.EyesTexture,
                            b.DefaultEyesTexture,
                            b.NoseTexture,
                            b.DefaultNoseTexture,
                            b.MouthTexture,
                            b.DefaultMouthTexture,
                            b.SkinPalette,
                            b.HairPalette,
                            b.EyesPalette,
                            b.SetupId,
                            (uint)Math.Max(0, b.Option1),
                            (uint)Math.Max(0, b.Option2)),
                        heritage,
                        gender);
                }
            }
        }

        private void OnItemDroppedOnSalvage(HudItemDragPayload payload)
        {
            if (client == null || hud == null || !hud.Salvage.IsOpen)
                return;

            var objectId = payload.Item.ObjectId;
            // retail: gmSalvageUI::DragItemAcceptable; an unsuitable item is refused without a text
            if (!IsObjectOwnedByPlayer(objectId) || !client.Objects.TryGet(objectId, out var obj))
            {
                EnqueueFeedback("You can only salvage items that you own!");
                return;
            }

            if (ObjectTable.IsContainerObject(obj) && client.Objects.GetContainerItems(objectId).Count > 0)
            {
                EnqueueFeedback($"Adding contents of {obj.AppropriateName}");
                StageSalvageContainerRecursive(objectId);
                return;
            }

            TryStageSalvageObject(obj);
        }

        private void StageSalvageContainerRecursive(uint containerId)
        {
            foreach (var child in client.Objects.GetContainerItems(containerId))
                if (ObjectTable.IsContainerObject(child))
                    StageSalvageContainerRecursive(child.Id);
                else
                    TryStageSalvageObject(child);
        }

        private bool IsAcceptedForSalvage(uint objectId)
        {
            if (client == null || hud == null || !IsObjectOwnedByPlayer(objectId) || !client.Objects.TryGet(objectId, out var obj)
                || hud.Salvage.Contains(objectId))
                return false;
            return client.Objects.GetContainerItems(objectId).Count > 0 || IsSuitableForSalvage(obj);
        }

        private static bool IsValidSalvageMaterial(MaterialType mat)
        {
            var id = (int)mat;
            if (id <= 0 || id > 77)
                return false;
            // Retail TinkeringSystem::IsValidMaterialType rejects generic material categories (Cloth=3, Gem=9, Metal=56, Stone=65, Wood=72).
            return id is not (3 or 9 or 56 or 65 or 72);
        }

        // retail: HAR::Dump
        private void DisplayHouseAccessRestrictions(HouseAccess access)
        {
            if (hud == null)
                return;

            var text = new StringBuilder("Guests:\n");
            if (access.Guests == null || access.Guests.Count == 0)
                text.Append("  None\n");
            else
                foreach (var guest in access.Guests)
                    text.Append("  ").Append(guest.Name).Append(guest.HasStorageAccess ? " *" : string.Empty).Append('\n');

            if ((access.Flags & (HARBitfield.AllegianceGuests | HARBitfield.AllegianceStorage)) != 0)
            {
                text.Append("Allegiance Permissions: ");
                if ((access.Flags & HARBitfield.AllegianceGuests) != 0)
                    text.Append("guest access");
                if ((access.Flags & HARBitfield.AllegianceStorage) != 0)
                    text.Append("storage access");
                text.Append('\n');
            }
            if ((access.Flags & HARBitfield.OpenHouse) != 0)
                text.Append("[ open house ]");

            AddHousingText(text.ToString().TrimEnd('\n'));
        }

        // retail: ClientHousingSystem::Handle_House__Recv_AvailableHouses
        private void DisplayAvailableHouses(GameEventAvailableHouses ev)
        {
            if (hud == null)
                return;

            var kind = ev.Type switch
            {
                HouseType.Cottage => "cottages",
                HouseType.Villa => "villas",
                HouseType.Mansion => "mansions",
                _ => "apartments"
            };
            AddHousingText(string.Create(CultureInfo.InvariantCulture, $"There are {ev.TotalAvailable} {kind} available."));
            if (ev.Type == HouseType.Apartment)
                return;

            if (ev.Locations != null)
                foreach (var cellId in ev.Locations)
                    if (HudMapState.TryCellIdToCoords(cellId, out var x, out var y))
                        AddHousingText("     " + HudHouseState.FormatLocation(x, y));
            if (ev.TotalAvailable > 400)
                AddHousingText("There were too many houses to display all the locations. Only the first 400 locations are displayed here.");
        }

        private void AddHousingText(string text) =>
            hud.AddChatMessage(text, ChatManager.GetChannelColor(ChatMessageType.Broadcast), ChatMessageType.Broadcast);

        private void TryStageSalvageObject(KnownObject obj)
        {
            if (hud.Salvage.IsOpen && !hud.Salvage.Contains(obj.Id) && IsSuitableForSalvage(obj))
                hud.Salvage.AddItem(ToHudItemEntry(obj, selected: false));
        }

        // retail: gmSalvageUI::IsItemSuitable
        private bool IsSuitableForSalvage(KnownObject obj)
        {
            var w = obj.Weenie;
            if (obj.Id == hud.Salvage.ToolId || w.ObjectFlags.HasFlag(ObjectDescriptionFlag.Retained))
                return false;
            if (!w.Material.HasValue || !IsValidSalvageMaterial(w.Material.Value))
                return false;
            if (w.Structure.HasValue && w.Structure.Value >= 100)
                return false;

            return client.Character.HasOption(CharacterOptions2.SalvageMultiple) || hud.Salvage.Items.Count == 0
                || !client.Objects.TryGet(hud.Salvage.Items[0].ObjectId, out var first)
                || first.Weenie.Material == w.Material;
        }

        private void OnItemDroppedOnSlumlord(HudItemDragPayload payload)
        {
            if (client == null || hud == null || !hud.Slumlord.IsOpen)
                return;

            // retail: gmSlumlordUI::DragItemAcceptable and AcceptDragObject; an unsuitable item is refused without a text
            var objectId = payload.Item.ObjectId;
            if (!IsObjectOwnedByPlayer(objectId) || !client.Objects.TryGet(objectId, out var obj))
            {
                EnqueueFeedback("You can only trade items you are carrying");
                return;
            }

            if (ObjectTable.IsContainerObject(obj) && client.Objects.GetContainerItems(objectId).Count > 0)
            {
                StageSlumlordContainerRecursive(objectId);
                return;
            }

            var stack = Math.Max(1, (int)obj.StackSize);
            if (payload.SplitAmount > 0 && payload.SplitAmount < stack)
            {
                if (hud.Slumlord.NeedsMore(obj.Weenie.ClassId))
                    RequestSplitAndStage(obj, payload.SplitAmount, PendingSplitTarget.Slumlord);
                return;
            }

            hud.Slumlord.TryStageItem(ToHudItemEntry(obj, selected: false));
        }

        private void StageSlumlordContainerRecursive(uint containerId)
        {
            foreach (var child in client.Objects.GetContainerItems(containerId))
                if (ObjectTable.IsContainerObject(child))
                    StageSlumlordContainerRecursive(child.Id);
                else
                    hud.Slumlord.TryStageItem(ToHudItemEntry(child, selected: false));
        }

        private bool IsAcceptedForSlumlord(uint objectId) =>
            client != null && hud != null && IsObjectOwnedByPlayer(objectId) && client.Objects.TryGet(objectId, out var obj)
            && !hud.Slumlord.ContainsStaged(objectId)
            && (client.Objects.GetContainerItems(objectId).Count > 0 || hud.Slumlord.NeedsMore(obj.Weenie.ClassId));
    }
}
