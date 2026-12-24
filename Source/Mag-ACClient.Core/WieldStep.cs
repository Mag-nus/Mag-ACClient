using System;

using ACE.Entity.Enum;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What the client does next to wield something: one of these, and the others are null or none.
    /// </summary>
    /// <param name="Location">Wield it here.</param>
    /// <param name="Stack">Add it to this stack, which the character wields already.</param>
    /// <param name="Blocker">Put this away first, and look again.</param>
    /// <param name="Problem">Don't: what the retail client tells its player.</param>
    internal readonly record struct WieldStep(EquipMask Location, KnownObject Stack, KnownObject Blocker, string Problem)
    {
        public static WieldStep Wield(EquipMask location)
        {
            return new WieldStep(location, null, null, null);
        }

        public static WieldStep AddTo(KnownObject stack)
        {
            return new WieldStep(EquipMask.None, stack, null, null);
        }

        public static WieldStep PutAway(KnownObject blocker)
        {
            return new WieldStep(EquipMask.None, null, blocker, null);
        }

        public static WieldStep Decline(string problem)
        {
            return new WieldStep(EquipMask.None, null, null, problem);
        }
    }
}
