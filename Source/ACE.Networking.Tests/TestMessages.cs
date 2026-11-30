using System;
using System.IO;
using System.Numerics;

using ACE.Entity.Enum;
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
        /// A character's description with nothing in it but what the character carries.
        /// It is the character's first event.
        /// </summary>
        public static byte[] PlayerDescription(uint characterId, params (uint Id, ContainerType Kind)[] carried)
        {
            return Build(GameMessageOpcode.GameEvent, writer =>
            {
                writer.Write(characterId);
                writer.Write(1u);
                writer.Write((uint)GameEventType.PlayerDescription);

                // No properties, and a creature.
                writer.Write(0u);
                writer.Write((uint)WeenieType.Creature);

                // No attributes, skills, spells or enchantments.
                writer.Write(0u);
                writer.Write(1u);

                // No options, and one empty spell bar.
                writer.Write(0u);
                writer.Write(0u);
                writer.Write(0u);

                writer.Write(carried.Length);
                foreach (var entry in carried)
                {
                    writer.Write(entry.Id);
                    writer.Write((uint)entry.Kind);
                }

                // Nothing worn.
                writer.Write(0u);
            });
        }

        /// <summary>
        /// The list of what one of a character's packs holds.
        /// </summary>
        public static byte[] ViewContents(uint characterId, uint stamp, uint containerId, params uint[] items)
        {
            return Build(GameMessageOpcode.GameEvent, writer =>
            {
                writer.Write(characterId);
                writer.Write(stamp);
                writer.Write((uint)GameEventType.ViewContents);
                writer.Write(containerId);
                writer.Write(items.Length);
                foreach (var item in items)
                {
                    writer.Write(item);
                    writer.Write((uint)ContainerType.NonContainer);
                }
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
        /// A whole object create with a place in the world and the nine sequences, numbered up from <paramref name="firstSequence"/>.
        /// </summary>
        public static byte[] ObjectCreate(uint objectId, uint cell, Vector3 origin, Quaternion orientation, ushort firstSequence)
        {
            return Build(GameMessageOpcode.ObjectCreate, writer =>
            {
                writer.Write(objectId);
                writer.Write(new byte[] { 0x11, 0, 0, 0 });

                writer.Write((uint)PhysicsDescriptionFlag.Position);
                writer.Write(0u);
                writer.Write(cell);
                writer.Write(origin.X);
                writer.Write(origin.Y);
                writer.Write(origin.Z);
                writer.Write(orientation.W);
                writer.Write(orientation.X);
                writer.Write(orientation.Y);
                writer.Write(orientation.Z);
                for (var i = 0; i < 9; i++)
                    writer.Write((ushort)(firstSequence + i));
                writer.Align();

                writer.Write(0u);
                writer.WriteString16L("Tester");
                writer.WritePackedDword(1);
                writer.WritePackedDwordOfKnownType(0x06000001, 0x06000000);
                writer.Write((uint)ItemType.Creature);
                writer.Write((uint)ObjectDescriptionFlag.Player);
                writer.Align();
            });
        }

        /// <summary>
        /// Tells the client which object is its own character.
        /// </summary>
        public static byte[] PlayerCreate(uint characterId)
        {
            return Build(GameMessageOpcode.PlayerCreate, writer => writer.Write(characterId));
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

        public static byte[] Build(GameMessageOpcode opcode, Action<BinaryWriter> write)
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
