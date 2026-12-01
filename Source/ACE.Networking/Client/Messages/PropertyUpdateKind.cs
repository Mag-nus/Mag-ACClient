using System;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// What a <see cref="PropertyUpdate"/> changes, which says how to read its property number and where its value is.
    /// </summary>
    public enum PropertyUpdateKind
    {
        /// <summary>
        /// A <c>PropertyInt</c>.
        /// The value is in <see cref="PropertyUpdate.Integer"/>.
        /// </summary>
        Int,

        /// <summary>
        /// A <c>PropertyInt64</c>.
        /// The value is in <see cref="PropertyUpdate.Integer"/>.
        /// </summary>
        Int64,

        /// <summary>
        /// A <c>PropertyBool</c>.
        /// <see cref="PropertyUpdate.Integer"/> is 0 or 1.
        /// </summary>
        Bool,

        /// <summary>
        /// A <c>PropertyFloat</c>.
        /// The value is in <see cref="PropertyUpdate.Float"/>.
        /// </summary>
        Float,

        /// <summary>
        /// A <c>PropertyString</c>.
        /// The value is in <see cref="PropertyUpdate.Text"/>.
        /// </summary>
        String,

        /// <summary>
        /// A <c>PropertyDataId</c>.
        /// The value is in <see cref="PropertyUpdate.Integer"/>.
        /// </summary>
        DataId,

        /// <summary>
        /// A <c>PropertyInstanceId</c>.
        /// The object's ID is in <see cref="PropertyUpdate.Integer"/>.
        /// </summary>
        InstanceId,

        /// <summary>
        /// A <c>PositionType</c>.
        /// The value is in <see cref="PropertyUpdate.Position"/>.
        /// </summary>
        Position,

        /// <summary>
        /// A <c>Skill</c>, whole, in <see cref="PropertyUpdate.Skill"/>.
        /// </summary>
        Skill,

        /// <summary>
        /// A <c>Skill</c>'s free levels, in <see cref="PropertyUpdate.Integer"/>.
        /// </summary>
        SkillLevel,

        /// <summary>
        /// Whether a <c>Skill</c> is trained or specialized.
        /// <see cref="PropertyUpdate.Integer"/> is a <c>SkillAdvancementClass</c>.
        /// </summary>
        SkillAdvancementClass,

        /// <summary>
        /// A <c>PropertyAttribute</c>, whole, in <see cref="PropertyUpdate.Attribute"/>.
        /// </summary>
        Attribute,

        /// <summary>
        /// A <c>PropertyAttribute</c>'s starting value, in <see cref="PropertyUpdate.Integer"/>.
        /// </summary>
        AttributeLevel,

        /// <summary>
        /// Health, stamina or mana, whole, in <see cref="PropertyUpdate.Vital"/>.
        /// The property is a <c>PropertyAttribute2nd</c>.
        /// </summary>
        Vital,

        /// <summary>
        /// How much health, stamina or mana there is now, in <see cref="PropertyUpdate.Integer"/>.
        /// The property is a <c>PropertyAttribute2nd</c>.
        /// </summary>
        VitalLevel,
    }
}
