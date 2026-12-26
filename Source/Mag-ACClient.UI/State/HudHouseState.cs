using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Mag_ACClient.UI
{
    public readonly record struct HudHousePaymentEntry(int Amount, int Paid, uint ClassId, string Name, string PluralName)
    {
        public int Remaining => Math.Max(0, Amount - Paid);
        public bool IsPaid => Paid >= Amount;

        // retail: HousePayment::GetName
        public string DisplayName(int quantity) =>
            quantity == 1 ? Name
            : !string.IsNullOrEmpty(PluralName) ? PluralName
            : Name + (Name.EndsWith('s') || Name.EndsWith('x') ? "es" : "s");

        public string FormatRequired() =>
            string.Create(CultureInfo.InvariantCulture, $"{Amount:N0} {DisplayName(Amount)}");

        public string FormatProgress() =>
            string.Create(CultureInfo.InvariantCulture, $"{Paid:N0}/{Amount:N0} {DisplayName(Amount)}");
    }

    public readonly record struct HudHouseLine(string Text, int ColorIndex = 0)
    {
        // Positions in the colour list of the row template.
        public const int PaidColor = 1;
        public const int UnpaidColor = 2;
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

        // retail: gmHouseUI::DisplayLocation, ClientHousingSystem::DisplayListOfCoords; the letters go by which half of the map the land cell is in
        public static string FormatLocation(double coordX, double coordY) =>
            string.Create(CultureInfo.InvariantCulture,
                $"{Math.Abs(coordY):0.0}{(coordY < 0.45 ? "S" : "N")}, {Math.Abs(coordX):0.0}{(coordX < 0.45 ? "W" : "E")}");

        // retail: gmHouseUI::DisplayHouseData, one paragraph per row of the list
        public List<HudHouseLine> BuildSummaryLines(long nowUnixSeconds)
        {
            var lines = new List<HudHouseLine>();
            if (!HasHouse)
                lines.Add(new HudHouseLine("You do not currently own a house."));
            else
            {
                lines.Add(new HudHouseLine($"The purchase price for this dwelling is:\n{string.Join(", ", BuyCosts.Select(c => c.FormatRequired()))}"));
                lines.Add(new HudHouseLine($"Rent:\n{string.Join(", ", RentCosts.Select(c => c.FormatProgress()))}"));
                lines.Add(new HudHouseLine($"Bought: {FormatTime(BuyTime)}"));

                var period = HouseTypeId == 4 ? ApartmentRentPeriodSeconds : HouseRentPeriodSeconds;
                var paid = MaintenanceFree || RentCosts.All(c => c.IsPaid);
                lines.Add(new HudHouseLine($"This maintenance period ends: {FormatTime((long)RentTime + period)}"));
                lines.Add(new HudHouseLine($"Maintenance is next due: {FormatTime((long)RentTime + (paid ? 2L * period : period))}"));

                if (HouseTypeId != 4 && HasCoordinates)
                    lines.Add(new HudHouseLine($"Location: {FormatLocation(CoordX, CoordY)}"));

                if (paid)
                    lines.Add(new HudHouseLine("The maintenance has already been paid for this period. You may not prepay next period's maintenance.", HudHouseLine.PaidColor));
                else
                    lines.Add(new HudHouseLine(
                        $"Warning!  You have not paid your maintenance costs for the last {period / 86400} day maintenance period.  " +
                        "Please pay these costs by this deadline or you will lose your house, and all your items within it.", HudHouseLine.UnpaidColor));
            }

            if (nowUnixSeconds - PurchaseCooldownTimestamp > HouseBuyCooldownSeconds)
                lines.Add(new HudHouseLine(HasHouse
                    ? "You may buy another house immediately after you abandon this one."
                    : "You may buy another house immediately."));
            else
                lines.Add(new HudHouseLine(
                    $"You may buy another landscape house at {FormatTime((long)PurchaseCooldownTimestamp + HouseBuyCooldownSeconds)}. This restriction does not apply to apartments."));
            return lines;
        }

        // retail: HouseSystem::ConvertTime, strftime "%c" with the English locale that gmClient sets
        private static string FormatTime(long unixSeconds) =>
            unixSeconds == 0 ? "N/A" : DateTimeOffset.FromUnixTimeSeconds(unixSeconds).ToLocalTime().ToString("M/d/yyyy h:mm:ss tt", CultureInfo.InvariantCulture);
    }

    public sealed class HudSlumlordState
    {
        public bool IsOpen { get; private set; }
        public uint SlumlordId { get; private set; }
        public uint DwellingId { get; private set; }
        public uint OwnerId { get; private set; }
        public string OwnerName { get; private set; } = string.Empty;
        public int HouseTypeId { get; private set; }
        public bool MaintenanceFree { get; private set; }
        public int ActiveTab { get; set; } // 0 = Buy, 1 = Maintenance; kept from one slumlord to the next
        public ScrollState BuyScroll { get; } = new ScrollState();
        public ScrollState RentScroll { get; } = new ScrollState();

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
            MaintenanceFree = maintenanceFree;
            BuyScroll.Offset = 0;
            RentScroll.Offset = 0;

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
            BuyScroll.Offset = 0;
            RentScroll.Offset = 0;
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

        // retail: gmSlumlordUI::IsPaymentAllowed and NeedsMore; a trade note pays for pyreals
        public bool NeedsMore(uint classId)
        {
            if (!IsOpen || (ActiveTab == 0 ? IsOwned : !IsOwned || MaintenanceFree))
                return false;

            var payments = ActiveTab == 0 ? BuyPayments : RentPayments;
            var staged = ActiveStagedItems;
            if (GetRemainingNeedForClass(payments, staged, classId) > 0)
                return true;

            // retail: HousePayment::PayWithTradeNote
            return TryGetTradeNoteValue(classId, out var noteValue) && GetRemainingNeedForClass(payments, staged, CoinstackWcid) >= noteValue;
        }

        public bool TryStageItem(HudItemEntry item)
        {
            if (item == null || item.ObjectId == 0 || ContainsStaged(item.ObjectId) || !NeedsMore(item.WeenieClassId))
                return false;

            ActiveStagedItems.Add(item);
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

        // retail: gmSlumlordUI::RefreshHouse, the texts of the profile, which staging does not change
        public string FormatOwnerText() => "Owner: " + (OwnerName.Length > 0 ? OwnerName : "None");

        public string FormatRequirementsText(bool buyTab) => buyTab
            ? string.Join(", ", BuyPayments.Select(p => p.FormatRequired()))
            : string.Join(", ", RentPayments.Select(p => p.FormatProgress()));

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
