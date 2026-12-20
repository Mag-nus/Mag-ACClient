using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public readonly record struct HudHousePaymentEntry(int Amount, int Paid, uint ClassId, string Name, string PluralName)
    {
        public int Remaining => Math.Max(0, Amount - Paid);
        public bool IsPaid => Paid >= Amount;

        public string DisplayName(int quantity) =>
            quantity == 1 ? Name : (string.IsNullOrEmpty(PluralName) ? Name : PluralName);

        public string FormatRequired() =>
            $"{Amount.ToString("N0", CultureInfo.InvariantCulture)} {DisplayName(Amount)}";

        public string FormatProgress() =>
            $"{Paid.ToString("N0", CultureInfo.InvariantCulture)} / {Amount.ToString("N0", CultureInfo.InvariantCulture)} {DisplayName(Amount)}";
    }

    public sealed class HudHouseState
    {
        public const uint HouseRentPeriodSeconds = 2_592_000u;     // 30 days (retail cottage/villa/mansion)
        public const uint ApartmentRentPeriodSeconds = 7_776_000u; // 90 days (retail apartment)
        public const uint HouseBuyCooldownSeconds = 2_592_000u;    // 30-day landscape purchase cooldown

        public bool HasHouse { get; set; }
        public int HouseTypeId { get; set; }
        public uint BuyTime { get; set; }
        public uint RentTime { get; set; }
        public bool MaintenanceFree { get; set; }
        public bool HasCoordinates { get; set; }
        public double CoordX { get; set; }
        public double CoordY { get; set; }
        public uint PurchaseCooldownTimestamp { get; set; }
        public List<HudHousePaymentEntry> BuyCosts { get; } = new List<HudHousePaymentEntry>();
        public List<HudHousePaymentEntry> RentCosts { get; } = new List<HudHousePaymentEntry>();

        public void Clear()
        {
            HasHouse = false;
            HouseTypeId = 0;
            BuyTime = 0;
            RentTime = 0;
            MaintenanceFree = false;
            HasCoordinates = false;
            CoordX = 0;
            CoordY = 0;
            BuyCosts.Clear();
            RentCosts.Clear();
        }

        public static string FormatHouseTypeName(int houseTypeId) => houseTypeId switch
        {
            1 => "Cottage",
            2 => "Villa",
            3 => "Mansion",
            4 => "Apartment",
            _ => "Dwelling"
        };

        public List<string> BuildSummaryLines(long nowUnixSeconds)
        {
            var lines = new List<string>();
            if (!HasHouse)
            {
                lines.Add("You do not currently own a house.");
                AppendCooldownLine(lines, nowUnixSeconds);
                lines.Add(string.Empty);
                lines.Add("Housing commands:");
                lines.Add("  /house recall  - Recall to your house");
                lines.Add("  /house mansion - Recall to allegiance mansion");
                lines.Add("  /house available <cottage|villa|mansion|apartment>");
                return lines;
            }

            lines.Add($"Dwelling Type: {FormatHouseTypeName(HouseTypeId)}");
            if (HouseTypeId == 4)
                lines.Add("Location: Apartment");
            else if (HasCoordinates)
                lines.Add($"Location: {HudMapState.FormatCoordinates(CoordX, CoordY)}");

            if (BuyTime > 0)
                lines.Add($"Purchased: {FormatUnixDate(BuyTime)}");

            var periodSeconds = HouseTypeId == 4 ? ApartmentRentPeriodSeconds : HouseRentPeriodSeconds;
            var allPaid = true;
            for (var i = 0; i < RentCosts.Count; i++)
                if (!RentCosts[i].IsPaid)
                    allPaid = false;

            if (MaintenanceFree)
                lines.Add("Maintenance: Free (no rent due this period)");
            else
                lines.Add(allPaid ? "Maintenance Status: Paid in full" : "Maintenance Status: Payment due");

            // retail: gmHouseUI::DisplayRentTimes treats RentTime as the start of the current rent period.
            if (RentTime > 0)
            {
                var currentPeriodEnd = (long)RentTime + periodSeconds;
                var nextDue = (MaintenanceFree || allPaid) ? (long)RentTime + periodSeconds * 2L : currentPeriodEnd;
                lines.Add($"Current Period Ends: {FormatUnixDate(currentPeriodEnd)}");
                lines.Add($"Maintenance Next Due: {FormatUnixDate(nextDue)}");
            }

            if (BuyCosts.Count > 0)
            {
                lines.Add(string.Empty);
                lines.Add("Purchase Cost:");
                for (var i = 0; i < BuyCosts.Count; i++)
                    lines.Add($"  {BuyCosts[i].FormatRequired()}");
            }

            if (RentCosts.Count > 0)
            {
                lines.Add(string.Empty);
                lines.Add("Maintenance Payment:");
                for (var i = 0; i < RentCosts.Count; i++)
                    lines.Add($"  {RentCosts[i].FormatProgress()}");
            }

            AppendCooldownLine(lines, nowUnixSeconds);
            return lines;
        }

        private void AppendCooldownLine(List<string> lines, long nowUnixSeconds)
        {
            if (PurchaseCooldownTimestamp == 0)
                return;

            var remaining = (long)PurchaseCooldownTimestamp + HouseBuyCooldownSeconds - nowUnixSeconds;
            if (remaining <= 0)
                return;

            var days = remaining / 86400;
            var hours = (remaining % 86400) / 3600;
            var mins = (remaining % 3600) / 60;
            lines.Add(string.Empty);
            lines.Add($"Landscape purchase cooldown: {days.ToString(CultureInfo.InvariantCulture)}d {hours.ToString(CultureInfo.InvariantCulture)}h {mins.ToString(CultureInfo.InvariantCulture)}m");
        }

        private static string FormatUnixDate(long unixSeconds) =>
            DateTimeOffset.FromUnixTimeSeconds(unixSeconds).ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    public sealed class HudSlumlordState
    {
        public bool IsOpen { get; private set; }
        public uint SlumlordId { get; private set; }
        public uint DwellingId { get; private set; }
        public uint OwnerId { get; private set; }
        public string OwnerName { get; private set; } = string.Empty;
        public int HouseTypeId { get; private set; }
        public int MinLevel { get; private set; } = -1;
        public int MaxLevel { get; private set; } = -1;
        public int MinAllegianceRank { get; private set; } = -1;
        public int MaxAllegianceRank { get; private set; } = -1;
        public bool MaintenanceFree { get; private set; }
        public int ActiveTab { get; set; } // 0 = Buy, 1 = Maintenance
        public int BuyScrollOffset { get; set; }
        public int RentScrollOffset { get; set; }

        public List<HudHousePaymentEntry> BuyPayments { get; } = new List<HudHousePaymentEntry>();
        public List<HudHousePaymentEntry> RentPayments { get; } = new List<HudHousePaymentEntry>();
        public List<HudItemEntry> BuyStagedItems { get; } = new List<HudItemEntry>();
        public List<HudItemEntry> RentStagedItems { get; } = new List<HudItemEntry>();

        public bool IsOwned => OwnerId != 0;
        public bool IsApartment => HouseTypeId == 4;

        public void Open(
            uint slumlordId,
            uint dwellingId,
            uint ownerId,
            string ownerName,
            int houseTypeId,
            int minLevel,
            int maxLevel,
            int minAllegianceRank,
            int maxAllegianceRank,
            bool maintenanceFree,
            IReadOnlyList<HudHousePaymentEntry> buyPayments,
            IReadOnlyList<HudHousePaymentEntry> rentPayments)
        {
            IsOpen = slumlordId != 0;
            SlumlordId = slumlordId;
            DwellingId = dwellingId;
            OwnerId = ownerId;
            OwnerName = ownerName ?? string.Empty;
            HouseTypeId = houseTypeId;
            MinLevel = minLevel;
            MaxLevel = maxLevel;
            MinAllegianceRank = minAllegianceRank;
            MaxAllegianceRank = maxAllegianceRank;
            MaintenanceFree = maintenanceFree;
            ActiveTab = ownerId == 0 ? 0 : 1;
            BuyScrollOffset = 0;
            RentScrollOffset = 0;

            BuyPayments.Clear();
            if (buyPayments != null)
                BuyPayments.AddRange(buyPayments);
            RentPayments.Clear();
            if (rentPayments != null)
                RentPayments.AddRange(rentPayments);

            BuyStagedItems.Clear();
            RentStagedItems.Clear();
        }

        public void Close()
        {
            IsOpen = false;
            SlumlordId = 0;
            BuyStagedItems.Clear();
            RentStagedItems.Clear();
            BuyScrollOffset = 0;
            RentScrollOffset = 0;
        }

        public List<HudItemEntry> ActiveStagedItems => ActiveTab == 0 ? BuyStagedItems : RentStagedItems;

        public bool ContainsStaged(uint objectId)
        {
            for (var i = 0; i < BuyStagedItems.Count; i++)
                if (BuyStagedItems[i].ObjectId == objectId)
                    return true;
            for (var i = 0; i < RentStagedItems.Count; i++)
                if (RentStagedItems[i].ObjectId == objectId)
                    return true;
            return false;
        }

        public const uint CoinstackWcid = 273u;

        /// <summary>
        /// Retail HouseSystem::IsTradeNote (0x5BB210): maps a Trade Note WCID to its pyreal face value via DualDidMapper (MasterDidMapper[10]),
        /// with retail EoR WCID fallbacks when PortalDat is unavailable.
        /// </summary>
        public static bool TryGetTradeNoteValue(uint wcid, out int pyrealValue)
        {
            pyrealValue = 0;
            if (wcid == 0)
                return false;

            var portalDat = ACE.DatLoader.DatManager.PortalDat;
            if (portalDat != null && portalDat.AllFiles.ContainsKey(0x25000000u))
            {
                var master = portalDat.ReadFromDat<ACE.DatLoader.FileTypes.DidMapper>(0x25000000u);
                if (master.ClientEnumToID.TryGetValue(10u, out var mapId) && portalDat.AllFiles.ContainsKey(mapId))
                {
                    var dual = portalDat.ReadFromDat<ACE.DatLoader.FileTypes.DualDidMapper>(mapId);
                    foreach (var kv in dual.ClientEnumToID)
                        if (kv.Value == wcid && kv.Key > 0)
                        {
                            pyrealValue = (int)kv.Key;
                            return true;
                        }
                }
            }

            pyrealValue = wcid switch
            {
                2621u => 100,
                2622u => 500,
                2623u => 1000,
                2624u => 5000,
                2625u => 10000,
                2626u => 50000,
                2627u => 100000,
                2628u => 250000,
                2629u => 500000,
                2630u => 1000000,
                20628u => 50000,
                20629u => 100000,
                20630u => 250000,
                _ => 0
            };
            return pyrealValue > 0;
        }

        public bool TryStageItem(HudItemEntry item)
        {
            if (!IsOpen || item == null || item.ObjectId == 0 || ContainsStaged(item.ObjectId))
                return false;

            var payments = ActiveTab == 0 ? BuyPayments : RentPayments;
            var staged = ActiveTab == 0 ? BuyStagedItems : RentStagedItems;
            if (ActiveTab == 0 && IsOwned)
                return false;
            if (ActiveTab == 1 && (!IsOwned || MaintenanceFree))
                return false;

            var needed = GetRemainingNeedForClass(payments, staged, item.WeenieClassId);
            if (needed <= 0)
            {
                // Retail HousePayment::PayWithTradeNote lets Trade Notes satisfy Coinstack (273) requirements when remaining >= faceValue.
                if (!TryGetTradeNoteValue(item.WeenieClassId, out var noteValue))
                    return false;
                var pyrealsNeeded = GetRemainingNeedForClass(payments, staged, CoinstackWcid);
                if (pyrealsNeeded < noteValue)
                    return false;
            }

            staged.Add(item);
            return true;
        }

        public bool RemoveStagedItem(uint objectId)
        {
            var staged = ActiveTab == 0 ? BuyStagedItems : RentStagedItems;
            for (var i = 0; i < staged.Count; i++)
                if (staged[i].ObjectId == objectId)
                {
                    staged.RemoveAt(i);
                    return true;
                }
            return false;
        }

        public bool IsBuyEnabled()
        {
            if (!IsOpen || IsOwned)
                return false;

            for (var i = 0; i < BuyPayments.Count; i++)
            {
                var p = BuyPayments[i];
                if (p.Remaining > 0 && GetStagedCountForClass(BuyStagedItems, p.ClassId) < p.Remaining)
                    return false;
            }
            return true;
        }

        public bool IsRentEnabled()
        {
            if (!IsOpen || !IsOwned || MaintenanceFree || RentStagedItems.Count == 0)
                return false;

            for (var i = 0; i < RentPayments.Count; i++)
            {
                var p = RentPayments[i];
                if (p.Remaining > 0 && GetStagedCountForClass(RentStagedItems, p.ClassId) > 0)
                    return true;
            }
            return false;
        }

        public string FormatOwnerText() => IsOwned
            ? $"Owner: {(string.IsNullOrWhiteSpace(OwnerName) ? "Unknown" : OwnerName)}"
            : $"Unowned {HudHouseState.FormatHouseTypeName(HouseTypeId)}";

        public string FormatRequirementsText(bool buyTab)
        {
            var payments = buyTab ? BuyPayments : RentPayments;
            var staged = buyTab ? BuyStagedItems : RentStagedItems;
            var parts = new List<string>();
            if (buyTab)
            {
                if (MinLevel > 0)
                    parts.Add($"Min Lvl {MinLevel.ToString(CultureInfo.InvariantCulture)}");
                if (MaxLevel > 0)
                    parts.Add($"Max Lvl {MaxLevel.ToString(CultureInfo.InvariantCulture)}");
                if (MinAllegianceRank > 0)
                    parts.Add($"Rank {MinAllegianceRank.ToString(CultureInfo.InvariantCulture)}+");
            }
            else if (MaintenanceFree)
                return "Maintenance Free";

            for (var i = 0; i < payments.Count; i++)
            {
                var p = payments[i];
                var effectivePaid = Math.Min(p.Amount, p.Paid + GetStagedCountForClass(staged, p.ClassId));
                parts.Add($"{effectivePaid.ToString("N0", CultureInfo.InvariantCulture)}/{p.Amount.ToString("N0", CultureInfo.InvariantCulture)} {p.DisplayName(p.Amount)}");
            }
            return parts.Count > 0 ? string.Join(" | ", parts) : (buyTab ? "No purchase cost" : "Paid in full");
        }

        private static int GetStagedCountForClass(List<HudItemEntry> staged, uint classId)
        {
            if (classId == 0)
                return 0;

            long total = 0;
            for (var i = 0; i < staged.Count; i++)
            {
                var stack = Math.Max(1, staged[i].StackCount);
                if (staged[i].WeenieClassId == classId)
                    total += stack;
                else if (classId == CoinstackWcid && TryGetTradeNoteValue(staged[i].WeenieClassId, out var noteValue))
                    total += (long)noteValue * stack;
            }
            return total > int.MaxValue ? int.MaxValue : (int)total;
        }

        private static int GetRemainingNeedForClass(List<HudHousePaymentEntry> payments, List<HudItemEntry> staged, uint classId)
        {
            if (classId == 0)
                return 0;

            var remaining = 0;
            for (var i = 0; i < payments.Count; i++)
                if (payments[i].ClassId == classId)
                    remaining += payments[i].Remaining;

            return Math.Max(0, remaining - GetStagedCountForClass(staged, classId));
        }
    }
}
