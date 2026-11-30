using System;

namespace ACE.Networking.Client.Protocol
{
    /// <summary>
    /// Which of the server's two ports a datagram goes to.
    /// </summary>
    internal enum ServerPort
    {
        /// <summary>
        /// The port the client logs in to.
        /// Nearly everything goes here.
        /// </summary>
        Primary,

        /// <summary>
        /// The primary port plus one.
        /// It takes the connect response and the keep-alive command.
        /// </summary>
        Secondary,
    }
}
