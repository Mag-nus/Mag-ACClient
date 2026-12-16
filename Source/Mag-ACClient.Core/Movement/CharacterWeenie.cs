using System;

using ACE.Networking.Common.Messages.Structures;
using ACE.Physics.Common;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// What the physics asks about the player's own character.
    /// </summary>
    internal sealed class CharacterWeenie : DescribedWeenie
    {
        // From a load of twice what it carries without penalty, a character can't jump.
        private const float LoadThatHoldsDown = 2.0f;

        private readonly CharacterAbilities abilities;

        public CharacterWeenie(uint objectId, in WeenieDescription description, CharacterAbilities abilities)
            : base(objectId, description)
        {
            this.abilities = abilities;
        }

        public override bool InqRunRate(ref float rate)
        {
            rate = abilities.RunRate;
            return true;
        }

        public override bool InqJumpVelocity(float extent, out float velocityZ)
        {
            velocityZ = abilities.GetJumpSpeed(extent);
            return true;
        }

        /// <summary>
        /// retail: CACQualities::CanJump
        /// </summary>
        public override bool CanJump(float extent)
        {
            return abilities.Load < LoadThatHoldsDown;
        }

        /// <summary>
        /// The server takes the stamina. Here the number only has to be more than none, so the dearer jump of a recent player killer isn't told apart.
        /// </summary>
        public override float JumpStaminaCost(float extent, int staminaCost)
        {
            return MovementSystem.JumpStaminaCost(extent, abilities.Load, pk: false);
        }
    }
}
