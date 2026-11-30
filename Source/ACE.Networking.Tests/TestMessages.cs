using System;
using System.IO;

using ACE.Networking.Common;
using ACE.Networking.Common.GameEvent;
using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// Builds the server's side of the login messages, laid out as ACE.Server's message classes write them.
    /// The strings go through ACE's own <see cref="Extensions.WriteString16L"/>.
    /// </summary>
    internal static class TestMessages
    {
        public static byte[] CharacterList(string account, uint slotCount, params (uint Id, string Name)[] characters)
        {
            return Build(GameMessageOpcode.CharacterList, writer =>
            {
                writer.Write(0u);
                writer.Write(characters.Length);
                foreach (var character in characters)
                {
                    writer.Write(character.Id);
                    writer.WriteString16L(character.Name);
                    writer.Write(0u);
                }

                writer.Write(0u);
                writer.Write(slotCount);
                writer.WriteString16L(account);
                writer.Write(1u);
                writer.Write(1u);
            });
        }

        public static byte[] ServerName(string name, int connections, int maxConnections)
        {
            return Build(GameMessageOpcode.ServerName, writer =>
            {
                writer.Write(connections);
                writer.Write(maxConnections);
                writer.WriteString16L(name);
            });
        }

        /// <summary>
        /// The dat check, with the values ACE and the retail servers send.
        /// </summary>
        public static byte[] Interrogation()
        {
            return Build(GameMessageOpcode.DDD_Interrogation, writer =>
            {
                writer.Write(1u);
                writer.Write(1u);
                writer.Write(1u);
                writer.Write(2u);
                writer.Write(0u);
                writer.Write(1u);
            });
        }

        public static byte[] CharacterError(uint code)
        {
            return Build(GameMessageOpcode.CharacterError, writer => writer.Write(code));
        }

        public static byte[] Opcode(GameMessageOpcode opcode)
        {
            return Build(opcode, writer => { });
        }

        /// <summary>
        /// The start of a character's description: enough for a client to recognise the event.
        /// </summary>
        public static byte[] PlayerDescription(uint characterId)
        {
            return Build(GameMessageOpcode.GameEvent, writer =>
            {
                writer.Write(characterId);
                writer.Write(1u);
                writer.Write((uint)GameEventType.PlayerDescription);
                writer.Write(0u);
            });
        }

        /// <summary>
        /// The start of an object's creation: enough for a client to see which object it is.
        /// </summary>
        public static byte[] ObjectCreate(uint objectId)
        {
            return Build(GameMessageOpcode.ObjectCreate, writer => writer.Write(objectId));
        }

        /// <summary>
        /// A game event for an object, with the stamp the server numbers it by.
        /// </summary>
        public static byte[] GameEvent(uint objectId, uint stamp, uint eventType = 0x20, int padding = 0)
        {
            return Build(GameMessageOpcode.GameEvent, writer =>
            {
                writer.Write(objectId);
                writer.Write(stamp);
                writer.Write(eventType);
                writer.Write(new byte[padding]);
            });
        }

        private static byte[] Build(GameMessageOpcode opcode, Action<BinaryWriter> write)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write((uint)opcode);
                write(writer);
                writer.Flush();
                return stream.ToArray();
            }
        }
    }
}
