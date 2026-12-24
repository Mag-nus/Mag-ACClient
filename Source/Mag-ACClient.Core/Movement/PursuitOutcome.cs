using System;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// How it went when the character was asked to face an object, to go to it or to follow it.
    /// </summary>
    public enum PursuitOutcome
    {
        /// <summary>
        /// It is done: the character turns to the object, follows it from now on, or has come to it.
        /// </summary>
        Done,

        /// <summary>
        /// There is no character to move: it isn't in the world, or the client has no dat files.
        /// </summary>
        NoCharacter,

        /// <summary>
        /// The object has no place in the world around the character: the client doesn't know it, somebody holds it, or it went away.
        /// </summary>
        NoObject,

        /// <summary>
        /// The place can't be walked to from where the character is: it isn't on the map, or one of the two is in a dungeon and the other isn't in it.
        /// </summary>
        OutOfReach,

        /// <summary>
        /// Something is in the way: no way around it was found, or the character was held up on every way it tried.
        /// A character that only goes straight ends so when it came no nearer for some seconds, as it also does when the object is the faster of
        /// the two.
        /// </summary>
        Blocked,

        /// <summary>
        /// The time allowed ran out on the way.
        /// </summary>
        TimedOut,

        /// <summary>
        /// The server moved the character itself, teleported it, or doesn't let it move, as when it is dead.
        /// </summary>
        Interrupted,

        /// <summary>
        /// Something else was asked of the character, or the caller stopped waiting.
        /// </summary>
        Stopped,
    }
}
