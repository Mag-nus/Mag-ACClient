using System;
using System.Collections.Generic;

namespace Mag_ACClient.Core.Networking
{
    /// <summary>
    /// The last sequence number applied to each property of one object, so that a change that arrives late isn't applied.
    /// It lasts as long as the object: one that is made anew starts over, and one that is only described again doesn't.
    /// retail: ACCWeenieObject's _stamper
    /// </summary>
    internal sealed class PropertySequences
    {
        private readonly Dictionary<(PropertyUpdateKind Group, uint Property), byte> last = new Dictionary<(PropertyUpdateKind, uint), byte>();

        /// <summary>
        /// Notes a change's number, unless a later change to the same property has been applied.
        /// retail: WTimeStamper::UpdateTS
        /// </summary>
        /// <returns>Whether the change is to be applied.</returns>
        public bool Accept(PropertyUpdateKind kind, uint property, byte sequence)
        {
            // The kinds that change parts of one thing share its sequence.
            var group = kind switch
            {
                PropertyUpdateKind.SkillLevel or PropertyUpdateKind.SkillAdvancementClass => PropertyUpdateKind.Skill,
                PropertyUpdateKind.AttributeLevel => PropertyUpdateKind.Attribute,
                PropertyUpdateKind.VitalLevel => PropertyUpdateKind.Vital,
                _ => kind,
            };

            if (last.TryGetValue((group, property), out var applied) && PropertyUpdate.IsStale(applied, sequence))
                return false;

            last[(group, property)] = sequence;
            return true;
        }

        public void Clear()
        {
            last.Clear();
        }
    }
}
