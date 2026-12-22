using System;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// How a character that goes to an object looks for a way around what is in between.
    /// </summary>
    public enum PathFinding
    {
        /// <summary>
        /// It looks for none: it goes straight at the object, and is held up by whatever is in the way.
        /// </summary>
        Straight,

        /// <summary>
        /// Every step of a way is tried as the character's body would take it, through the physics that moves it.
        /// </summary>
        Walk,

        /// <summary>
        /// Every step is tried by sweeping the body over the ground in a straight line, which is not how it moves.
        /// What that finds, the body's own walk then checks, and looks for a way itself if it can't follow it.
        /// </summary>
        Sweep,
    }
}
