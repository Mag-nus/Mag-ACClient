using System;
using ACE.Entity.Enum.Properties;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages.Structures;
using ACE.Physics.Common;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// What the physics asks about an object, answered from the server's description of it.
    /// retail: ACCWeenieObject.
    /// Its IsStorage isn't answered: it only matters for putting a house's storage chest somewhere, which the server does.
    /// </summary>
    internal class DescribedWeenie : WeenieObject
    {
        private WeenieDescription description;

        public DescribedWeenie(uint objectId, in WeenieDescription description)
        {
            ObjectId = objectId;
            this.description = description;
        }

        public uint ObjectId { get; }

        private byte restrictionSequence;

        /// <summary>
        /// Told the mover and the house's script each time the house keeps another out.
        /// </summary>
        public Action<uint, PlayScript> Refused;

        public override string Name => description.Name;

        public override bool IsPlayer => Has(ObjectDescriptionFlag.Player);

        public override bool IsCreature => (description.Type & ItemType.Creature) != 0;

        public override bool IsCorpse => Has(ObjectDescriptionFlag.Corpse);

        public override bool IsImpenetrable => Has(ObjectDescriptionFlag.FreePkStatus);

        public override bool IsPK => Has(ObjectDescriptionFlag.PlayerKiller);

        public override bool IsPKLite => Has(ObjectDescriptionFlag.PkLiteStatus);

        public override bool CanBypassMoveRestrictions => Has(ObjectDescriptionFlag.Admin) && Has(ObjectDescriptionFlag.ImmuneCellRestrictions);

        public bool IsDoor => Has(ObjectDescriptionFlag.Door);

        public bool IsPortal => Has(ObjectDescriptionFlag.Portal);

        /// <summary>
        /// Whether the server lets a player use it. A door that a lever opens is one it doesn't.
        /// </summary>
        public bool CanBeUsed => ((description.Usable ?? Usable.Undef) & Usable.No) == 0;

        /// <summary>
        /// The server has described the object again.
        /// </summary>
        public void Update(in WeenieDescription newDescription)
        {
            description = newDescription;
        }

        /// <summary>
        /// The server has said anew whether it is a player killer, which decides whom it runs into.
        /// </summary>
        public void SetKillerStatus(PlayerKillerStatus status)
        {
            description = description with { ObjectFlags = CombatRules.WithKillerStatus(description.ObjectFlags, status) };
        }

        /// <summary>
        /// The server has said anew whose house this is, or who the player's monarch is.
        /// </summary>
        public void SetInstanceId(PropertyInstanceId property, uint value)
        {
            if (property == PropertyInstanceId.HouseOwner)
                description = description with { HouseOwnerId = value };
            else if (property == PropertyInstanceId.Monarch)
                description = description with { MonarchId = value };
        }

        /// <summary>
        /// The server has said anew who may come into the house. One that comes after a later one is dropped.
        /// retail: WTimeStamper::UpdateHouseRestrictionTS
        /// </summary>
        public void SetHouseRestrictions(HouseRestrictions restrictions, byte sequence)
        {
            var older = Math.Abs(sequence - restrictionSequence) > 127 ? restrictionSequence < sequence : sequence < restrictionSequence;
            if (older)
                return;

            restrictionSequence = sequence;
            description = description with { HouseRestrictions = restrictions };
        }

        /// <summary>
        /// The server has said anew whether a player walks through house barriers.
        /// </summary>
        public void SetIgnoresHouseBarriers(bool ignores)
        {
            description = description with
            {
                ObjectFlags = ignores ? description.ObjectFlags | ObjectDescriptionFlag.ImmuneCellRestrictions : description.ObjectFlags & ~ObjectDescriptionFlag.ImmuneCellRestrictions
            };
        }

        /// <summary>
        /// The server has said anew what a house shows one it keeps out.
        /// </summary>
        public void SetRestrictionEffect(uint script)
        {
            description = description with { Script = (ushort)script };
        }

        /// <summary>
        /// The server says how fast an object runs with each move it gives it, and the physics keeps that.
        /// </summary>
        public override bool InqRunRate(ref float rate)
        {
            return false;
        }

        /// <summary>
        /// Asked of a house: whether another may come in.
        /// retail: ACCWeenieObject::CanMoveInto, RestrictionDB::IsAllowedIn
        /// </summary>
        public override bool CanMoveInto(WeenieObject mover)
        {
            if (mover is not DescribedWeenie guest)
                return false;

            var ownerId = description.HouseOwnerId ?? 0;
            if (ownerId == 0 || ownerId == guest.ObjectId || description.HouseRestrictions is not HouseRestrictions restrictions || restrictions.IsOpen)
                return true;

            if (restrictions.MonarchId != 0 && restrictions.MonarchId == (guest.description.MonarchId ?? 0))
                return true;

            foreach (var allowed in restrictions.Guests)
            {
                if (allowed.CharacterId == guest.ObjectId)
                    return true;
            }

            if (description.Script is ushort script)
                Refused?.Invoke(guest.ObjectId, (PlayScript)script);

            return false;
        }

        private bool Has(ObjectDescriptionFlag flag)
        {
            return (description.ObjectFlags & flag) != 0;
        }
    }
}
