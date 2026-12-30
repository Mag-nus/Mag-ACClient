using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using ACE.DatLoader;
using ACE.DatLoader.FileTypes;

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

        // The costs with what is staged counted as paid; the texts show the profile's.
        private readonly List<HudHousePaymentEntry> buyDue = new List<HudHousePaymentEntry>();
        private readonly List<HudHousePaymentEntry> rentDue = new List<HudHousePaymentEntry>();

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

            ClearStagedItems();
        }

        // retail: gmSlumlordUI::CleanItemLists
        public void ClearStagedItems()
        {
            BuyStagedItems.Clear();
            RentStagedItems.Clear();
            buyDue.Clear();
            buyDue.AddRange(BuyPayments);
            rentDue.Clear();
            rentDue.AddRange(RentPayments);
        }

        public void Close()
        {
            IsOpen = false;
            SlumlordId = 0;
            ClearStagedItems();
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

        private const uint TradeNoteEnum = 10u;
        private const uint TradeNoteEnumGroup = 0x10000001u;
        private const uint CoinstackEnum = 0x10000002u;
        private const uint WeenieClassEnumGroup = 12u;
        private const uint EorCoinstackWcid = 273u;

        // retail: WClassIDHelper::IsCoinstack
        public static uint CoinstackWcid =>
            GetDidByEnum(CoinstackEnum, WeenieClassEnumGroup) is var wcid and not 0 ? wcid : EorCoinstackWcid;

        // retail: HouseSystem::IsTradeNote, the dat's table of which class is the note of which value
        public static bool TryGetTradeNoteValue(uint wcid, out int pyrealValue)
        {
            pyrealValue = 0;
            var tableId = GetDidByEnum(TradeNoteEnum, TradeNoteEnumGroup);
            if (wcid == 0 || tableId == 0 || !DatManager.PortalDat.AllFiles.ContainsKey(tableId))
                return false;

            foreach (var (value, classId) in DatManager.PortalDat.ReadFromDat<DualDidMapper>(tableId).ClientEnumToID)
                if (classId == wcid)
                    pyrealValue = (int)value;
            return pyrealValue > 0;
        }

        // retail: DBObj::GetDIDByEnum
        private static uint GetDidByEnum(uint enumId, uint group)
        {
            var portal = DatManager.PortalDat;
            if (portal == null || !portal.AllFiles.ContainsKey(MasterDidMapperId)
                || !portal.ReadFromDat<DidMapper>(MasterDidMapperId).ClientEnumToID.TryGetValue(group, out var mapperId)
                || !portal.AllFiles.ContainsKey(mapperId))
                return 0;
            return portal.ReadFromDat<DidMapper>(mapperId).ClientEnumToID.TryGetValue(enumId, out var did) ? did : 0;
        }

        private const uint MasterDidMapperId = 0x25000000u;

        // retail: gmSlumlordUI::IsPaymentAllowed and HousePaymentList::NeedsMore; a trade note pays for pyreals
        public bool NeedsMore(uint classId)
        {
            if (!IsOpen || (ActiveTab == 0 ? IsOwned : !IsOwned || MaintenanceFree))
                return false;

            var cost = FindCost(ActiveDue, classId, out var unitValue);
            return cost >= 0 && ActiveDue[cost].Remaining >= unitValue;
        }

        public bool TryStageItem(HudItemEntry item)
        {
            if (item == null || item.ObjectId == 0 || ContainsStaged(item.ObjectId) || !NeedsMore(item.WeenieClassId))
                return false;

            // retail: HousePaymentList::AttemptToPay; coins pay up to what is left, trade notes only as many whole ones as fit
            var due = ActiveDue;
            var cost = FindCost(due, item.WeenieClassId, out var unitValue);
            var count = Math.Min(Math.Max(1, item.StackCount), due[cost].Remaining / unitValue);
            due[cost] = due[cost] with { Paid = due[cost].Paid + count * unitValue };
            ActiveStagedItems.Add(item);
            return true;
        }

        public bool RemoveStagedItem(uint objectId) =>
            RemoveStagedItem(BuyStagedItems, buyDue, objectId) || RemoveStagedItem(RentStagedItems, rentDue, objectId);

        // retail: HousePaymentList::RemovePayment takes off the whole stack's worth, whatever part of it counted
        private static bool RemoveStagedItem(List<HudItemEntry> staged, List<HudHousePaymentEntry> due, uint objectId)
        {
            var index = staged.FindIndex(s => s.ObjectId == objectId);
            if (index < 0)
                return false;

            var item = staged[index];
            staged.RemoveAt(index);
            var cost = FindCost(due, item.WeenieClassId, out var unitValue);
            if (cost >= 0)
                due[cost] = due[cost] with { Paid = (int)Math.Max(0, due[cost].Paid - (long)unitValue * Math.Max(1, item.StackCount)) };
            return true;
        }

        private List<HudHousePaymentEntry> ActiveDue => ActiveTab == 0 ? buyDue : rentDue;

        // The cost that a class pays toward, and what one of it is worth there; -1 when it pays none.
        private static int FindCost(List<HudHousePaymentEntry> due, uint classId, out int unitValue)
        {
            var coins = CoinstackWcid;
            var isNote = TryGetTradeNoteValue(classId, out var noteValue);
            for (var i = 0; i < due.Count; i++)
            {
                if (isNote && due[i].ClassId == coins)
                {
                    unitValue = noteValue;
                    return i;
                }
                if (due[i].ClassId == classId)
                {
                    unitValue = 1;
                    return i;
                }
            }
            unitValue = 1;
            return -1;
        }

        // retail: HouseProfile::IsPaidInFull
        public bool IsBuyEnabled() => IsOpen && !IsOwned && buyDue.All(c => c.IsPaid);

        // retail: gmSlumlordUI::UpdateButtons
        public bool IsRentEnabled() => IsOpen && IsOwned && !MaintenanceFree && RentStagedItems.Count > 0;

        // retail: gmSlumlordUI::RefreshHouse, the texts of the profile, which staging does not change
        public string FormatOwnerText() => "Owner: " + (OwnerName.Length > 0 ? OwnerName : "None");

        public string FormatRequirementsText(bool buyTab) => buyTab
            ? string.Join(", ", BuyPayments.Select(p => p.FormatRequired()))
            : string.Join(", ", RentPayments.Select(p => p.FormatProgress()));
    }
}
