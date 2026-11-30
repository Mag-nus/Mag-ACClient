using System;

namespace ACE.Networking.Client
{
    /// <summary>
    /// How a connection ended.
    /// The error IDs are the server's NetError, a string ID and its string table, when it sent one.
    /// </summary>
    public readonly record struct ConnectionClosed(DisconnectReason Reason, uint ErrorStringId = 0, uint ErrorTableId = 0);
}
