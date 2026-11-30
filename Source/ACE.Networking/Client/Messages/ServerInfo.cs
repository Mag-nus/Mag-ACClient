using System;

using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// The server's name and how full it is, which it sends with the character list.
    /// </summary>
    /// <param name="MaxConnections">The most connections the server allows, or -1 if it doesn't say.</param>
    public readonly record struct ServerInfo(string Name, int Connections, int MaxConnections)
    {
        /// <summary>
        /// Reads a whole message, opcode included.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out ServerInfo info)
        {
            info = default;

            var reader = new MessageReader(message);
            if (!reader.TryReadUInt32(out var opcode) || opcode != (uint)GameMessageOpcode.ServerName)
                return false;

            if (!reader.TryReadInt32(out var connections) || !reader.TryReadInt32(out var maxConnections) || !reader.TryReadString16(out var name))
                return false;

            info = new ServerInfo(name, connections, maxConnections);
            return true;
        }
    }
}
