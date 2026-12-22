using System;
using System.Numerics;

using ACE.Entity.Enum;
using ACE.Physics.Common;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// Tries a straight walk of the character's body without moving the body.
    /// </summary>
    internal abstract class PathProbe
    {
        protected PathProbe(PhysicsObj body)
        {
            Body = body;
        }

        protected PhysicsObj Body { get; }

        /// <summary>
        /// How many meters of walks it has been asked to try, which is what the looking has cost so far.
        /// </summary>
        public float Meters { get; protected set; }

        /// <summary>
        /// Tries the straight walk from a place.
        /// </summary>
        /// <param name="start">Where it starts.</param>
        /// <param name="offset">How far it goes and in which direction, on the map.</param>
        /// <param name="reached">Where the body is after it, or how far it got. It may be the variable that holds the start.</param>
        /// <returns>Whether the body gets there.</returns>
        public abstract bool TryWalk(in Footing start, Vector2 offset, out Footing reached);

        /// <summary>
        /// What a transition changes of the body it is made for, to be put back after it.
        /// retail: CTransition::validate_transition stops the object that runs into something (OBJECTINFO::StopVelocity).
        /// </summary>
        protected readonly struct Kept
        {
            private readonly PhysicsObj body;
            private readonly Vector3 velocity;
            private readonly bool jumped;
            private readonly TransientStateFlags transient;
            private readonly double updated;

            public Kept(PhysicsObj body)
            {
                this.body = body;

                velocity = body.Velocity;
                jumped = body.JumpedThisFrame;
                transient = body.TransientState;
                updated = body.UpdateTime;
            }

            public void PutBack()
            {
                body.Velocity = velocity;
                body.JumpedThisFrame = jumped;
                body.TransientState = transient;
                body.UpdateTime = updated;
            }
        }
    }
}
