using System;
using System.Collections.Generic;
using System.Linq;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Works out which of the things the character carries pay what a house costs.<para />
    /// Pyreals are also paid with trade notes, of which each has to be worth no more than what is still owed.
    /// retail: HousePaymentList::AttemptToPay, HousePayment::PayWithTradeNote
    /// </summary>
    internal static class RentPayment
    {
        // The dat files name it, and every retail server's rent asked for this one.
        // retail: WClassIDHelper::IsCoinstack
        private const uint Pyreal = 273;

        /// <summary>
        /// Chooses the stacks, and how many of each are needed.
        /// </summary>
        /// <param name="carried">What the character may pay with.</param>
        /// <param name="missing">What it hasn't got enough of, as text, or null when it can pay all that is owed.</param>
        public static List<(KnownObject Stack, int Amount)> Choose(IReadOnlyList<HousePayment> costs, IEnumerable<KnownObject> carried, out string missing)
        {
            var things = carried.ToList();
            var chosen = new List<(KnownObject, int)>();
            var lacking = new List<string>();

            foreach (var cost in costs)
            {
                var owed = cost.Amount - cost.Paid;
                if (owed <= 0)
                    continue;

                var stacks = things.Where(thing => thing.Weenie.ClassId == cost.ClassId).OrderBy(StackRules.GetSize).ToList();

                // With coins enough for it, the notes stay in the pack.
                if (cost.ClassId == Pyreal && stacks.Sum(stack => (long)StackRules.GetSize(stack)) < owed)
                {
                    foreach (var note in things.Where(IsTradeNote).OrderByDescending(Worth))
                    {
                        var amount = Math.Min(StackRules.GetSize(note), owed / Worth(note));

                        if (amount > 0)
                        {
                            chosen.Add((note, amount));
                            owed -= amount * Worth(note);
                        }
                    }
                }

                foreach (var stack in stacks)
                {
                    var amount = Math.Min(StackRules.GetSize(stack), owed);

                    if (amount > 0)
                    {
                        chosen.Add((stack, amount));
                        owed -= amount;
                    }
                }

                if (owed > 0)
                    lacking.Add($"{owed} {cost.Name}");
            }

            missing = lacking.Count == 0 ? null : string.Join(", ", lacking);
            return chosen;
        }

        private static bool IsTradeNote(KnownObject thing)
        {
            return thing.Weenie.Type == ItemType.PromissoryNote && Worth(thing) > 0;
        }

        private static int Worth(KnownObject note)
        {
            return (int)(note.Value / StackRules.GetSize(note));
        }
    }
}
