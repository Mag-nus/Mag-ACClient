using System;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// Where the client's own character is and how it moves, and what the server is told of it.
    /// The session hands it every message and says when a stay in the world begins and ends.
    /// </summary>
    internal interface ICharacterMovement : IDisposable
    {
        /// <summary>
        /// A new world session begins: the character's object hasn't arrived yet.
        /// </summary>
        void EnterWorld(uint characterId);

        /// <summary>
        /// The client has told the server that it is in the world.
        /// </summary>
        void CompleteEntry();

        /// <summary>
        /// The world session is over, or never came to be.
        /// </summary>
        void LeaveWorld();

        /// <summary>
        /// Takes a message from the server, in the order the session delivers them.
        /// What it queues to send goes out once the messages that arrived together have been handled.
        /// </summary>
        /// <returns>Whether the message teleported the character.</returns>
        bool Process(ArrivedMessage message);
    }
}
