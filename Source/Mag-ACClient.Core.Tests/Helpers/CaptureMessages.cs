using System;
using System.Collections.Generic;
using System.IO;

using ACE.Networking.Common;
using ACE.Networking.Common.Connection;
using ACE.Networking.Common.Packets;

namespace Mag_ACClient.Core.Tests.Helpers
{
    /// <summary>
    /// Reads the messages out of a capture, both directions, without checking the packets' checksums.
    /// It works on a capture that starts in the middle of a session too.
    /// </summary>
    internal static class CaptureMessages
    {
        private sealed class Stream
        {
            public readonly FragmentAssembler Assembler = new FragmentAssembler(ushort.MaxValue, int.MaxValue);
            public readonly HashSet<uint> Sequences = new HashSet<uint>();
        }

        public static IEnumerable<CapturedMessage> Read(string path)
        {
            var streams = new Dictionary<long, Stream>();
            var packets = 0;

            foreach (var datagram in PcapReader.Read(path))
            {
                var fromServer = IsServerPort(datagram.SourcePort);
                if (fromServer == IsServerPort(datagram.DestinationPort))
                    continue;

                packets++;

                // One stream for each direction of each pair of a client's port and a server's two ports.
                var serverPort = (fromServer ? datagram.SourcePort : datagram.DestinationPort) & ~1;
                var clientPort = fromServer ? datagram.DestinationPort : datagram.SourcePort;
                var key = ((long)serverPort << 32) | ((long)clientPort << 1) | (fromServer ? 1L : 0L);

                var completed = new List<CapturedMessage>();
                if (!TryAdd(streams, key, datagram, packets, fromServer, completed))
                    continue;

                foreach (var message in completed)
                    yield return message;
            }
        }

        public static bool IsServerPort(ushort port)
        {
            return port >= 9000 && port <= 9100;
        }

        /// <summary>
        /// Looks for a capture in a "resources" folder beside the repository.
        /// </summary>
        public static string Find(string relativePath)
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            {
                var path = Path.Combine(directory.FullName, "resources", "Logs Unpacked", relativePath);
                if (File.Exists(path) || Directory.Exists(path))
                    return path;
            }

            return null;
        }

        private static bool TryAdd(Dictionary<long, Stream> streams, long key, CapturedDatagram datagram, int number, bool fromServer, List<CapturedMessage> completed)
        {
            if (!InboundPacket.TryParse(datagram.Payload, out var packet))
                return false;

            // A new connection numbers its packets from the start again, in both directions.
            if (packet.Has(PacketHeaderFlags.ConnectRequest))
            {
                streams.Remove(key);
                streams.Remove(key & ~1L);
                return false;
            }

            if (packet.Fragments.IsEmpty)
                return false;

            if (!streams.TryGetValue(key, out var stream))
            {
                stream = new Stream();
                streams.Add(key, stream);
            }

            // A packet that was sent again.
            if (!stream.Sequences.Add(packet.Sequence))
                return false;

            foreach (var fragment in packet.GetFragments())
            {
                if (stream.Assembler.Add(fragment, datagram.Time, out var message) == FragmentResult.Complete && message.Length >= 4)
                {
                    completed.Add(new CapturedMessage
                    {
                        Time = datagram.Time,
                        Packet = number,
                        FromServer = fromServer,
                        Queue = (GameMessageGroup)fragment.Queue,
                        Data = message.ToArray(),
                    });
                }
            }

            return completed.Count > 0;
        }
    }
}
