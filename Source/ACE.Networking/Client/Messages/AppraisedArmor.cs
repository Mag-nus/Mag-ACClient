using System;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// What an appraisal tells about a piece of armor: how its protection is scaled against each kind of damage.
    /// retail: ArmorProfile
    /// </summary>
    public readonly record struct AppraisedArmor(float Slash, float Pierce, float Bludgeon, float Cold, float Fire, float Acid, float Nether, float Electric)
    {
        /// <summary>
        /// retail: ArmorProfile::UnPack
        /// </summary>
        internal static AppraisedArmor Read(ref MessageReader reader)
        {
            return new AppraisedArmor(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(),
                reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        }
    }
}
