using System;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.Core.Tests.Helpers
{
    /// <summary>
    /// A made-up world for the pictures of the clients on the site, so that they show no real server, account or player.
    /// </summary>
    internal static class PictureWorld
    {
        public const uint Alice = 0x50000001;
        public const uint Bob = 0x50000002;
        public const uint Drudge = 0x80000A31;

        private const uint Cell = 0xA9B40019;
        private const string FolderVariable = "MAG_ACCLIENT_PICTURES";

        private static readonly Vector3 here = new Vector3(84, 7, 94);

        /// <summary>
        /// Where the pictures go. The tests that make them run only when told where.
        /// </summary>
        public static string FindFolder()
        {
            var folder = Environment.GetEnvironmentVariable(FolderVariable);
            if (string.IsNullOrEmpty(folder))
                Assert.Inconclusive($"{FolderVariable} isn't set.");

            return folder;
        }

        /// <summary>
        /// Takes a login, and lets the character the client asks for into the world, among some creatures and things.
        /// The character's own events count from 2 after it.
        /// </summary>
        public static async Task ServeEntryAsync(ScriptedServer server, uint characterId, string name, int level, uint health, uint stamina, uint mana)
        {
            await server.AcceptAsync().WaitAsync(WorldScript.Timeout);
            await server.SendAsync(TestMessages.ServerName("Example", 12, 100));
            await server.SendAsync(ListCharacters(characterId, name));

            await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterEnterWorldRequest).WaitAsync(WorldScript.Timeout);
            await server.SendAsync(TestMessages.Opcode(GameMessageOpcode.CharacterEnterWorldServerReady));
            await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterEnterWorld).WaitAsync(WorldScript.Timeout);

            await server.SendAsync(TestMessages.PlayerCreate(characterId), GameMessageGroup.SmartboxQueue);
            await PlaceAsync(server, characterId, name, 0, 0, ItemType.Creature, ObjectDescriptionFlag.Player);

            await PlaceAsync(server, Drudge, "Drudge Skulker", 3, 2, ItemType.Creature, ObjectDescriptionFlag.Attackable);
            await PlaceAsync(server, 0x80000A32, "Corpse of Drudge Prowler", -4, 5, ItemType.Container, ObjectDescriptionFlag.Corpse | ObjectDescriptionFlag.Stuck);
            await PlaceAsync(server, 0x80000A33, "Pyreal", -4.5f, 5, ItemType.Money, ObjectDescriptionFlag.None);
            await PlaceAsync(server, 0x80000A34, "Drudge Prowler", 9, 8, ItemType.Creature, ObjectDescriptionFlag.Attackable);
            await PlaceAsync(server, 0x70000A35, "Door", -11, 9, ItemType.Misc, ObjectDescriptionFlag.Door | ObjectDescriptionFlag.Stuck);
            await PlaceAsync(server, 0x70000A36, "Shopkeeper", -14, 12, ItemType.Creature, ObjectDescriptionFlag.Vendor);
            await PlaceAsync(server, 0x70000A37, "Town Crier", 6, 24, ItemType.Creature, ObjectDescriptionFlag.None);
            await PlaceAsync(server, 0x70000A38, "Life Stone", 21, 26, ItemType.LifeStone, ObjectDescriptionFlag.LifeStone | ObjectDescriptionFlag.Stuck);
            await PlaceAsync(server, 0x70000A39, "Town Portal", -30, 34, ItemType.Portal, ObjectDescriptionFlag.Portal | ObjectDescriptionFlag.Stuck);

            if (characterId != Bob)
                await PlaceAsync(server, Bob, "Bob the Mule", -6, 6, ItemType.Creature, ObjectDescriptionFlag.Player);

            await server.SendAsync(Describe(characterId, name, level, health, stamina, mana));
            await server.ReceiveActionAsync(GameActionType.LoginComplete).WaitAsync(WorldScript.Timeout);
        }

        /// <summary>
        /// Answers the client's next examination, as of a drudge that has taken a blow.
        /// </summary>
        public static async Task ServeExaminationAsync(ScriptedServer server, uint characterId, uint stamp)
        {
            var asked = await server.ReceiveActionAsync(GameActionType.IdentifyObject).WaitAsync(WorldScript.Timeout);

            await server.SendAsync(TestMessages.CharacterEvent(characterId, stamp, GameEventType.IdentifyObjectResponse, writer =>
            {
                writer.Write(BitConverter.ToUInt32(asked.Data, 12));
                writer.Write((uint)(IdentifyResponseFlags.IntStatsTable | IdentifyResponseFlags.CreatureProfile));
                writer.Write(1u);

                writer.Write((ushort)1);
                writer.Write((ushort)16);
                writer.Write((uint)PropertyInt.Level);
                writer.Write(7);

                // Health, then the six attributes, then stamina and mana with the most of each.
                writer.Write(8u);
                foreach (var value in new uint[] { 26, 40, 45, 50, 40, 55, 20, 15, 70, 15, 80, 15 })
                    writer.Write(value);
            }));
        }

        /// <summary>
        /// Sees the character out of the world, back to the account's characters.
        /// </summary>
        public static async Task ServeLogoutAsync(ScriptedServer server, uint characterId, string name)
        {
            await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterLogOff).WaitAsync(WorldScript.Timeout);
            await server.SendAsync(TestMessages.Opcode(GameMessageOpcode.CharacterLogOff));
            await server.SendAsync(ListCharacters(characterId, name));
        }

        private static byte[] ListCharacters(uint characterId, string name)
        {
            return TestMessages.CharacterList(ScriptedServer.Account, 11, (characterId, name), (0x50000003, "Carol"));
        }

        private static Task PlaceAsync(ScriptedServer server, uint id, string name, float east, float north, ItemType type, ObjectDescriptionFlag flags)
        {
            var sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1);
            var facing = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -0.6f);

            return server.SendAsync(TestMessages.ObjectCreate(id, Cell, here + new Vector3(east, north, 0), facing, sequences, name, type, flags), GameMessageGroup.SmartboxQueue);
        }

        /// <summary>
        /// The character's first event: its level, its attributes and its vitals.
        /// </summary>
        private static byte[] Describe(uint characterId, string name, int level, uint health, uint stamina, uint mana)
        {
            return TestMessages.CharacterEvent(characterId, 1, GameEventType.PlayerDescription, writer =>
            {
                // Integers and strings, and a creature.
                writer.Write(0x0001u | 0x0010u);
                writer.Write((uint)WeenieType.Creature);

                writer.Write((ushort)1);
                writer.Write((ushort)64);
                writer.Write((uint)PropertyInt.Level);
                writer.Write(level);

                writer.Write((ushort)1);
                writer.Write((ushort)32);
                writer.Write((uint)PropertyString.Name);
                writer.WriteString16L(name);

                // Attributes, and that health is there: all six, then the three vitals with what is left of each.
                writer.Write(0x0001u);
                writer.Write(1u);
                writer.Write(0x01FFu);

                for (var i = 0; i < 6; i++)
                    WriteRanks(writer, 40, 100);

                foreach (var left in new[] { health, stamina, mana })
                {
                    WriteRanks(writer, 120, 0);
                    writer.Write(left);
                }

                // No options, one empty spell bar, nothing carried and nothing worn.
                for (var i = 0; i < 5; i++)
                    writer.Write(0u);
            });
        }

        private static void WriteRanks(BinaryWriter writer, uint ranks, uint start)
        {
            writer.Write(ranks);
            writer.Write(start);
            writer.Write(0u);
        }
    }
}
