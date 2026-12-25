using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// How the retail client puts one stack on another.
    /// </summary>
    internal static class StackRules
    {
        /// <summary>
        /// How many there are of an item. Something that doesn't stack counts as one.
        /// </summary>
        public static int GetSize(KnownObject item)
        {
            return (int)Math.Max(1, item.StackSize);
        }

        /// <summary>
        /// How many of a stack go on another: what is asked for, or all of it, or as many as there is room for.
        /// retail: ItemHolder::AttemptMerge
        /// </summary>
        public static int GetAmountToAdd(KnownObject stack, KnownObject item, int? wanted = null)
        {
            return Math.Min(wanted ?? GetSize(item), (stack.Weenie.MaxStackSize ?? 0) - GetSize(stack));
        }

        /// <summary>
        /// Why the retail client wouldn't put a stack on another, or null.
        /// It says nothing about two that don't stack at all, and the words for that are this client's.
        /// retail: ItemHolder::IsMergeAttemptLegal
        /// </summary>
        /// <param name="traded">What the character offers in a trade.</param>
        public static string WhyNotMerged(KnownObject stack, KnownObject item, uint[] traded)
        {
            if (stack.Id == item.Id || (item.Weenie.MaxStackSize ?? 0) <= 1 || (stack.Weenie.MaxStackSize ?? 0) <= 1)
                return $"The {item.Name} can't be put on the {stack.Name}";

            if (Array.IndexOf(traded, stack.Id) >= 0 || Array.IndexOf(traded, item.Id) >= 0)
                return "You cannot merge items while they are being traded.";

            if (stack.Weenie.ClassId != item.Weenie.ClassId)
                return "You cannot merge different types of items.";

            if (GetAmountToAdd(stack, item) <= 0)
                return "The destination stack is already full.";

            return null;
        }
    }
}
