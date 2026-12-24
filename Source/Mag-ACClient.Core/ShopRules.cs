using System;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What a vendor buys, and for how much it buys and sells.
    /// The server has the last word on both, and in 727 purchases and sales in the retail captures these prices were the ones it used.
    /// </summary>
    internal static class ShopRules
    {
        // retail: ShopSystem::SellPrice, ShopSystem::BuyPrice. A trade note's prices are the same at every vendor.
        private const double TradeNoteCost = 1.15;
        private const double TradeNotePayment = 1.0;

        /// <summary>
        /// What a vendor asks for something.
        /// retail: VendorProfile::VendorSellPrice, ShopSystem::SellPrice
        /// </summary>
        /// <param name="amount">How many of it.</param>
        public static long GetCost(in VendorProfile vendor, KnownObject item, int amount)
        {
            var rate = item.Weenie.Type == ItemType.PromissoryNote ? TradeNoteCost : vendor.SellPrice;

            return Math.Max(1, (long)Math.Ceiling(rate * GetUnitValue(item) * amount - 0.1));
        }

        /// <summary>
        /// What a vendor pays for something, all of the stack.
        /// retail: VendorProfile::VendorBuyPrice, ShopSystem::BuyPrice
        /// </summary>
        public static long GetPayment(in VendorProfile vendor, KnownObject item)
        {
            var rate = item.Weenie.Type == ItemType.PromissoryNote ? TradeNotePayment : vendor.BuyPrice;

            return Math.Max(1, (long)Math.Floor(rate * GetUnitValue(item) * GetAmount(item) + 0.1));
        }

        /// <summary>
        /// Why a vendor doesn't buy something, as the retail client tells its player, or null when it does.
        /// retail: VendorProfile::InqAcceptability, VendorSellUI::DragItemAcceptable
        /// </summary>
        public static string WhyNotTaken(in VendorProfile vendor, KnownObject item)
        {
            if ((vendor.Categories & item.Weenie.Type) == 0 || (item.Weenie.ObjectFlags & ObjectDescriptionFlag.Retained) != 0)
                return "That item cannot be sold here";

            var value = GetUnitValue(item);

            if (value == 0)
                return "That item has no value and cannot be sold";

            // -1 is no limit.
            var most = (int)vendor.MaxValue;
            if (most != -1 && value > most)
                return (item.Weenie.Type & ItemType.PromissoryNote) != 0 ? null : "That item is too valuable to sell here";

            var least = (int)vendor.MinValue;
            if (least != -1 && value < least)
                return "That item is too cheap to sell here";

            return null;
        }

        /// <summary>
        /// How many there are of something: the stack, or one of what doesn't stack.
        /// </summary>
        public static int GetAmount(KnownObject item)
        {
            return (int)Math.Max(1, item.StackSize);
        }

        /// <summary>
        /// What one of a stack is worth, in whole pyreals.
        /// </summary>
        private static int GetUnitValue(KnownObject item)
        {
            return (int)item.Value / GetAmount(item);
        }
    }
}
