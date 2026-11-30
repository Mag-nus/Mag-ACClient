using System;
using System.Collections.Generic;

using ACE.Networking.Common;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// What one server packet should carry.
    /// </summary>
    internal sealed class ServerPacketSpec
    {
        public uint[] RetransmitRequest;
        public uint[] RetransmitReject;
        public uint? Ack;
        public uint[] NetError;
        public uint[] NetErrorDisconnect;
        public double? TimeSync;
        public float? EchoRequest;
        public float[] EchoResponse;
        public readonly List<ServerPacketFragment> Fragments = new List<ServerPacketFragment>();

        public ServerPacketSpec AddFragment(uint sequence, ushort count, ushort index, GameMessageGroup queue, byte[] data, uint id = 0x80000000)
        {
            var fragment = new ServerPacketFragment(data);
            fragment.Header.Sequence = sequence;
            fragment.Header.Id = id;
            fragment.Header.Count = count;
            fragment.Header.Index = index;
            fragment.Header.Queue = (ushort)queue;
            Fragments.Add(fragment);
            return this;
        }
    }
}
