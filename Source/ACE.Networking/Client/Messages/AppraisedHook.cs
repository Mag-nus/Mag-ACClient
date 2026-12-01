using System;

using ACE.Entity.Enum;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// What an appraisal tells about the item on a house's hook.
    /// retail: HookAppraisalProfile
    /// </summary>
    public readonly record struct AppraisedHook(uint Flags, EquipMask ValidLocations, AmmoType AmmoType)
    {
        internal static AppraisedHook Read(ref MessageReader reader)
        {
            var flags = reader.ReadUInt32();
            var locations = (EquipMask)reader.ReadUInt32();

            return new AppraisedHook(flags, locations, (AmmoType)reader.ReadUInt32());
        }
    }
}
