using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using ACE.Common;
using ACE.DatLoader;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Client;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Assets;
using Mag_ACClient.Audio;
using Mag_ACClient.Core;
using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Physics;
using Mag_ACClient.Render;
using Mag_ACClient.UI;

namespace Mag_ACClient
{
    public sealed partial class LiveSessionController
    {
        private void SyncHousePanelState()
        {
            if (hud == null || client == null)
                return;

            hud.CurrentUnixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var h = hud.House;
            h.PurchaseCooldownTimestamp = (uint)Math.Max(0, client.Character.GetInt(PropertyInt.HousePurchaseTimestamp) ?? 0);

            if (client.Character.House is HouseData data)
            {
                h.HasHouse = true;
                h.HouseTypeId = (int)data.Type;
                h.BuyTime = data.BuyTime;
                h.RentTime = data.RentTime;
                h.MaintenanceFree = data.MaintenanceFree;
                if (data.Type != HouseType.Apartment && data.Position.Cell != 0 && HudMapState.TryCellIdToCoords(data.Position.Cell, out var hx, out var hy))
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

            var salvageVer = ch.SalvageResultVersion;
            if (salvageVer != lastSalvageResultVersion)
            {
                lastSalvageResultVersion = salvageVer;
                if (ch.LastSalvageResult is GameEventSalvageOperationsResult sr)
                {
                    var entries = new List<HudSalvageResultEntry>(sr.Results?.Count ?? 0);
                    if (sr.Results != null)
                        for (var i = 0; i < sr.Results.Count; i++)
                        {
                            var r = sr.Results[i];
                            entries.Add(new HudSalvageResultEntry(FormatEnumLabel(r.Material.ToString()), r.Workmanship, r.Units));
                        }

                    var notSalv = new List<string>(sr.NotSalvageable?.Count ?? 0);
                    if (sr.NotSalvageable != null)
                        for (var i = 0; i < sr.NotSalvageable.Count; i++)
                        {
                            var name = client.Objects.TryGet(sr.NotSalvageable[i], out var obj) && !string.IsNullOrWhiteSpace(obj.Name)
                                ? obj.Name
                                : "item";
                            notSalv.Add(name);
                        }

                    var lines = HudSalvageState.FormatResultMessages(FormatEnumLabel(sr.SkillUsed.ToString()), entries, notSalv, sr.AugmentationBonus);
                    var color = ChatManager.GetChannelColor(ChatMessageType.Salvaging);
                    for (var i = 0; i < lines.Count; i++)
                        hud.AddChatMessage(lines[i], color, ChatMessageType.Salvaging);
                }
            }

            var profileVer = ch.HouseProfileVersion;
            if (profileVer != lastHouseProfileVersion)
            {
                lastHouseProfileVersion = profileVer;
                if (ch.ActiveHouseProfile is GameEventHouseProfile hp)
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
                        hp.Profile.MinLevel,
                        hp.Profile.MaxLevel,
                        hp.Profile.MinAllegianceRank,
                        hp.Profile.MaxAllegianceRank,
                        hp.Profile.MaintenanceFree,
                        buy,
                        rent);
                }
            }

            var txVer = ch.HouseTransactionVersion;
            if (txVer != lastHouseTransactionVersion)
            {
                lastHouseTransactionVersion = txVer;
                if (hud.Slumlord.IsOpen && hud.Slumlord.SlumlordId != 0)
                    client.QuerySlumlord(hud.Slumlord.SlumlordId);
                client.QueryHouse();
            }

            // Retail gmSlumlordUI auto-closes once the player moves more than 9.0 meters from the slumlord.
            if (hud.Slumlord.IsOpen)
            {
                if (!client.Objects.TryGet(hud.Slumlord.SlumlordId, out var lordObj) || !lordObj.Position.IsInWorld)
                    hud.CloseSlumlordPanel();
                else if (Vector3.Distance(playerOrigin, KnownObjectBridge.ToWorldOrigin(lordObj.Position)) > 9.0f)
                    hud.CloseSlumlordPanel();
                else
                {
                    for (var i = hud.Slumlord.BuyStagedItems.Count - 1; i >= 0; i--)
                        if (!IsObjectOwnedByPlayer(hud.Slumlord.BuyStagedItems[i].ObjectId))
                            hud.Slumlord.BuyStagedItems.RemoveAt(i);
                    for (var i = hud.Slumlord.RentStagedItems.Count - 1; i >= 0; i--)
                        if (!IsObjectOwnedByPlayer(hud.Slumlord.RentStagedItems[i].ObjectId))
                            hud.Slumlord.RentStagedItems.RemoveAt(i);
                }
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
            if (!IsObjectOwnedByPlayer(objectId) || !client.Objects.TryGet(objectId, out var obj))
            {
                EnqueueFeedback("You must own that item to salvage it.");
                return;
            }

            if (ObjectTable.IsContainerObject(obj))
            {
                var added = StageSalvageContainerRecursive(objectId);
                if (added == 0)
                    EnqueueFeedback($"No salvageable items found in {obj.Name}.");
                return;
            }

            if (!TryStageSalvageObject(obj, out var reason) && !string.IsNullOrEmpty(reason))
                EnqueueFeedback(reason);
        }

        private int StageSalvageContainerRecursive(uint containerId)
        {
            var added = 0;
            foreach (var child in client.Objects.GetContainerItems(containerId))
                if (ObjectTable.IsContainerObject(child))
                    added += StageSalvageContainerRecursive(child.Id);
                else if (TryStageSalvageObject(child, out _))
                    added++;
            return added;
        }

        private static bool IsValidSalvageMaterial(MaterialType mat)
        {
            var id = (int)mat;
            if (id <= 0 || id > 77)
                return false;
            // Retail TinkeringSystem::IsValidMaterialType rejects generic material categories (Cloth=3, Gem=9, Metal=56, Stone=65, Wood=72).
            return id is not (3 or 9 or 56 or 65 or 72);
        }

        private void DisplayHouseAccessRestrictions(HouseAccess access)
        {
            if (hud == null)
                return;

            var color = ChatManager.GetChannelColor(ChatMessageType.System);
            var openText = (access.Flags & HARBitfield.OpenHouse) != 0 ? "open to the public" : "closed to the public";
            hud.AddChatMessage($"Your house is currently {openText}.", color, ChatMessageType.System);
            if ((access.Flags & HARBitfield.AllegianceGuests) != 0)
                hud.AddChatMessage("Your allegiance has guest access.", color, ChatMessageType.System);
            if ((access.Flags & HARBitfield.AllegianceStorage) != 0)
                hud.AddChatMessage("Your allegiance has storage access.", color, ChatMessageType.System);

            if (access.Guests == null || access.Guests.Count == 0)
            {
                hud.AddChatMessage("Guest list is empty.", color, ChatMessageType.System);
                return;
            }

            var names = new List<string>(access.Guests.Count);
            foreach (var g in access.Guests)
            {
                var label = !string.IsNullOrWhiteSpace(g.Name) ? g.Name : $"0x{g.CharacterId:X8}";
                if (g.HasStorageAccess)
                    label += " (storage)";
                names.Add(label);
            }
            hud.AddChatMessage($"Guests ({names.Count}): {string.Join(", ", names)}", color, ChatMessageType.System);
        }

        private void DisplayAvailableHouses(GameEventAvailableHouses ev)
        {
            if (hud == null)
                return;

            var color = ChatManager.GetChannelColor(ChatMessageType.System);
            var typeName = HudHouseState.FormatHouseTypeName((int)ev.Type);
            if (ev.TotalAvailable <= 0)
            {
                hud.AddChatMessage($"There are no {typeName} dwellings currently available.", color, ChatMessageType.System);
                return;
            }

            hud.AddChatMessage($"Available {typeName} dwellings: {ev.TotalAvailable}", color, ChatMessageType.System);
            if (ev.Locations != null && ev.Locations.Count > 0)
            {
                var coords = new List<string>(ev.Locations.Count);
                foreach (var cellId in ev.Locations)
                    if (HudMapState.TryCellIdToCoords(cellId, out var cx, out var cy))
                        coords.Add(HudMapState.FormatCoordinates(cx, cy));
                if (coords.Count > 0)
                    hud.AddChatMessage($"Locations: {string.Join(", ", coords)}", color, ChatMessageType.System);
            }
        }

        private bool TryStageSalvageObject(KnownObject obj, out string refusal)
        {
            refusal = null;
            if (obj == null || hud == null || !hud.Salvage.IsOpen)
                return false;

            if (obj.Id == hud.Salvage.ToolId)
            {
                refusal = "You cannot salvage the salvaging tool itself.";
                return false;
            }
            if (hud.Salvage.Contains(obj.Id))
                return false;

            var w = obj.Weenie;
            if (w.ObjectFlags.HasFlag(ObjectDescriptionFlag.Retained))
            {
                refusal = $"The {obj.Name} is retained and cannot be salvaged.";
                return false;
            }
            if (!w.Material.HasValue || !IsValidSalvageMaterial(w.Material.Value))
            {
                refusal = $"The {obj.Name} has no salvageable material.";
                return false;
            }
            if (w.Structure.HasValue && w.Structure.Value >= 100)
            {
                refusal = $"The {obj.Name} is already full salvage.";
                return false;
            }

            var allowMultiple = client.Character.HasOption(CharacterOptions2.SalvageMultiple);
            if (!allowMultiple && hud.Salvage.Items.Count > 0
                && client.Objects.TryGet(hud.Salvage.Items[0].ObjectId, out var first)
                && first.Weenie.Material != w.Material)
            {
                refusal = "Enable Salvage Multiple Materials in Character Options to salvage mixed materials at once.";
                return false;
            }

            return hud.Salvage.AddItem(ToHudItemEntry(obj, selected: false));
        }

        private void OnItemDroppedOnSlumlord(HudItemDragPayload payload)
        {
            if (client == null || hud == null || !hud.Slumlord.IsOpen)
                return;

            var objectId = payload.Item.ObjectId;
            if (!IsObjectOwnedByPlayer(objectId) || !client.Objects.TryGet(objectId, out var obj))
            {
                EnqueueFeedback("You must own that item to pay for housing.");
                return;
            }

            if (ObjectTable.IsContainerObject(obj))
            {
                var added = StageSlumlordContainerRecursive(objectId);
                if (added == 0)
                    EnqueueFeedback($"No required payment items found in {obj.Name}.");
                return;
            }

            if (!hud.Slumlord.TryStageItem(ToHudItemEntry(obj, selected: false)))
                EnqueueFeedback($"The {obj.Name} is not required for this payment.");
        }

        private int StageSlumlordContainerRecursive(uint containerId)
        {
            var added = 0;
            foreach (var child in client.Objects.GetContainerItems(containerId))
                if (ObjectTable.IsContainerObject(child))
                    added += StageSlumlordContainerRecursive(child.Id);
                else if (hud.Slumlord.TryStageItem(ToHudItemEntry(child, selected: false)))
                    added++;
            return added;
        }
    }
}
