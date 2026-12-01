using System;

using ACE.Entity.Enum;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// What an appraisal tells about a weapon.
    /// retail: WeaponProfile
    /// </summary>
    public readonly record struct AppraisedWeapon(DamageType DamageType, uint Time, Skill Skill, uint Damage, double DamageVariance, double DamageModifier,
        double Length, double MaxVelocity, double Offense, uint MaxVelocityEstimated)
    {
        /// <summary>
        /// retail: WeaponProfile::UnPack
        /// </summary>
        internal static AppraisedWeapon Read(ref MessageReader reader)
        {
            var damageType = (DamageType)reader.ReadUInt32();
            var time = reader.ReadUInt32();
            var skill = (Skill)reader.ReadUInt32();
            var damage = reader.ReadUInt32();
            var variance = reader.ReadDouble();
            var modifier = reader.ReadDouble();
            var length = reader.ReadDouble();
            var maxVelocity = reader.ReadDouble();
            var offense = reader.ReadDouble();

            return new AppraisedWeapon(damageType, time, skill, damage, variance, modifier, length, maxVelocity, offense, reader.ReadUInt32());
        }
    }
}
