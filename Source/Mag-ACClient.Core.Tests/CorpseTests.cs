using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// The way back to the character's own corpse, the permission to loot it, and the character's options, against the network tests' scripted
    /// server.
    /// The order of what the server sends at a death is ACE's, as it was seen live.
    /// </summary>
    [TestClass]
    public class CorpseTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Corpse = 0x80000050;
        private const uint SecondCorpse = 0x80000051;
        private const uint Helm = 0x80000060;
        private const uint Sword = 0x80000061;
        private const uint Coins = 0x80000062;
        private const uint Cap = 0x80000063;
        private const uint Ring = 0x80000064;

        private static readonly TimeSpan timeout = TestWorld.Timeout;
        private static readonly Vector3 near = new Vector3(2, 1, 1);

        private string directory;
        private uint stamp = 2;
        private ushort teleports = 0x100;

        [TestInitialize]
        public void MakeADirectory()
        {
            directory = Directory.CreateTempSubdirectory("mag-acclient-").FullName;
        }

        [TestCleanup]
        public void RemoveTheDirectory()
        {
            Directory.Delete(directory, true);
        }

        [TestMethod]
        public async Task AScript_GetsBackWhatItLost()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, teleportDelay: TimeSpan.Zero);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.GiveRoomAsync(server, client);
                await WearAsync(server, Helm, "Helm", EquipMask.HeadWear);
                await WearAsync(server, Sword, "Sword", EquipMask.MeleeWeapon);
                await WearAsync(server, Ring, "Ring", EquipMask.FingerWearLeft);
                await WorldScript.WaitForAsync(() => client.Objects.GetWielded(Character).Count == 3, "what the character wears");

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(corpse.last_outside(), #corpse.deaths(), corpse.recover())
                    wait_for('death')
                    local death = corpse.deaths()[1]
                    print(death.text, death.ago < 5, death.position ~= nil, #death.outfit)
                    print(corpse.recover())
                    print(#corpse.deaths(), corpse.last_outside().coordinates)
                    print(corpse.recover())");

                await WorldScript.WaitForAsync(() => Printed(log).Length == 1, "the script to start");

                // What the character wore stays with it, or goes on the corpse with some of what it carried.
                await SendEventAsync(server, GameEventType.VictimNotification, writer => writer.WriteString16L("The Drudge bashed your head in!"));
                await server.SendAsync(TestMessages.ItemRemoved(Helm));
                await server.SendAsync(TestMessages.ItemRemoved(Sword));
                await server.SendAsync(LastOutsideDeath(new Vector3(84, 7, 94)));
                await SendCorpseAsync(server, Corpse, near);

                // Nothing goes out until the character has been to its lifestone. On its way back it has put on a cap.
                await WorldScript.WaitForAsync(() => Printed(log).Length == 2, "the death");
                await WearAsync(server, Cap, "Cap", EquipMask.HeadWear);
                await TeleportAsync(server);

                Assert.AreEqual("50000080", await ReceiveAsync(server, GameActionType.Use));
                await server.SendAsync(TestMessages.ViewContents(Character, stamp++, Corpse, Helm, Sword, Coins));
                await SendItemAsync(server, Helm, "Helm", EquipMask.HeadWear);
                await SendItemAsync(server, Sword, "Sword", EquipMask.MeleeWeapon);
                await SendItemAsync(server, Coins, "Pyreal", EquipMask.None);
                await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write(0u));

                await TakeAsync(server, Helm);

                // ACE refuses while the character is still standing up.
                Assert.AreEqual("61000080" + "01000050" + "00000000", await ReceiveAsync(server, GameActionType.PutItemInContainer));
                await SendEventAsync(server, GameEventType.InventoryServerSaveFailed, writer =>
                {
                    writer.Write(Sword);
                    writer.Write((uint)WeenieError.YoureTooBusy);
                });

                await TakeAsync(server, Sword);
                await TakeAsync(server, Coins);

                Assert.AreEqual("50000080", await ReceiveAsync(server, GameActionType.Use));
                await SendEventAsync(server, GameEventType.CloseGroundContainer, writer => writer.Write(Corpse));
                await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write(0u));
                await server.SendAsync(TestMessages.ObjectDelete(Corpse, 1), GameMessageGroup.SmartboxQueue);

                // The cap is in the way of the helm. The ring was never lost, and stays on.
                Assert.AreEqual("63000080" + "01000050" + "00000000", await ReceiveAsync(server, GameActionType.PutItemInContainer));
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, Cap, Character));

                foreach (var (item, place) in new[] { (Helm, EquipMask.HeadWear), (Sword, EquipMask.MeleeWeapon) })
                {
                    var asked = await server.ReceiveActionAsync(GameActionType.GetAndWieldItem).WaitAsync(timeout);
                    Assert.AreEqual(item, BinaryPrimitives.ReadUInt32LittleEndian(asked.Data.AsSpan(12)));
                    await server.SendAsync(TestMessages.ItemWielded(Character, stamp++, item, place));
                }

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                Assert.AreEqual(string.Join("\n",
                    "nil\t0\tfalse\tThere is no corpse of the character's here, and it hasn't died since it entered the world\t0",
                    "The Drudge bashed your head in!\ttrue\ttrue\t3",
                    "true\t3",
                    $"0\t{WorldGeometry.FormatMapCoordinates(new WorldPosition(TestWorld.Here, new Vector3(84, 7, 94), Quaternion.Identity))}",
                    "false\tThere is no corpse of the character's here, and it hasn't died since it entered the world\t0"), string.Join("\n", Printed(log)));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AfterTwoDeaths_BothCorpsesAreEmptied_AndTheFirstOutfitComesBack()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, teleportDelay: TimeSpan.Zero);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.GiveRoomAsync(server, client);
                await WearAsync(server, Helm, "Helm", EquipMask.HeadWear);
                await WorldScript.WaitForAsync(() => client.Objects.GetWielded(Character).Count == 1, "the helm");

                await SendEventAsync(server, GameEventType.VictimNotification, writer => writer.WriteString16L("You died."));
                await server.SendAsync(TestMessages.ItemRemoved(Helm));
                await SendEventAsync(server, GameEventType.VictimNotification, writer => writer.WriteString16L("You died again."));
                await SendCorpseAsync(server, Corpse, near);
                await SendCorpseAsync(server, SecondCorpse, near + Vector3.UnitX);
                await WorldScript.WaitForAsync(() => client.Corpses.Deaths.Length == 2 && client.Objects.Contains(SecondCorpse), "the deaths");

                Assert.AreEqual("You died again.", client.Corpses.Deaths[0].Text);
                Assert.AreEqual(Helm, client.Corpses.Deaths[0].Outfit.Single().ItemId);

                var recovering = client.Corpses.RecoverAsync(timeout);
                await TeleportAsync(server);

                await ReceiveAsync(server, GameActionType.Use);
                await server.SendAsync(TestMessages.ViewContents(Character, stamp++, Corpse, Helm));
                await SendItemAsync(server, Helm, "Helm", EquipMask.HeadWear);
                await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write(0u));
                await TakeAsync(server, Helm);
                await ReceiveAsync(server, GameActionType.Use);
                await SendEventAsync(server, GameEventType.CloseGroundContainer, writer => writer.Write(Corpse));
                await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write(0u));

                // The server won't show the other one, which is told once the rest is done.
                Assert.AreEqual("51000080", await ReceiveAsync(server, GameActionType.Use));
                await SendEventAsync(server, GameEventType.UseDone, writer => writer.Write((uint)WeenieError.NoObject));

                await server.ReceiveActionAsync(GameActionType.GetAndWieldItem).WaitAsync(timeout);
                await server.SendAsync(TestMessages.ItemWielded(Character, stamp++, Helm, EquipMask.HeadWear));

                Assert.AreEqual(new RecoveryResult(1, "NoObject"), await recovering.WaitAsync(timeout));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_LetsAFriendLoot()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(corpse.permit('callaway'))
                    print(corpse.permit('Timthos'))
                    print(corpse.permit({ name = 'Timthos' }))
                    print(corpse.permit('Nobody'))
                    print(corpse.revoke('Callaway'))
                    print(corpse.revoke('Callaway', { timeout = 0.2 }))
                    print(character.option('AcceptLootPermits'))
                    print(character.option('AcceptLootPermits', true), character.option('AcceptLootPermits'))
                    print(character.option('AcceptLootPermits', true))
                    print(character.option('UseCraftSuccessDialog', true), character.option('UseCraftSuccessDialog'))
                    print(character.option('AutoAcceptFellowRequest', true), character.option('IgnoreFellowshipRequests'))
                    print(pcall(character.option, 'AcceptLootPermits', 'on'))");

                // The first two lines are retail's, from the captures. Somebody else's permission is no answer.
                Assert.AreEqual("080063616C6C617761790000", await ReceiveAsync(server, GameActionType.AddPlayerPermission));
                await SayAsync(server, "Bob has given you permission to loot one of his or her corpses. This permission will last one hour.");
                await SayAsync(server, "You have given permission to Callaway to loot one of your corpses. This permission will last one hour.");
                await ReceiveAsync(server, GameActionType.AddPlayerPermission);
                await SayAsync(server, "Timthos is not accepting permissions at this time.");
                await ReceiveAsync(server, GameActionType.AddPlayerPermission);
                await SayAsync(server, "Timthos is not accepting corpse looting permissions from other players.");
                await ReceiveAsync(server, GameActionType.AddPlayerPermission);
                await SayAsync(server, "Nobody is not online.");
                await ReceiveAsync(server, GameActionType.RemovePlayerPermission);
                await SayAsync(server, "Callaway's permission to loot your corpse has been revoked.");
                await ReceiveAsync(server, GameActionType.RemovePlayerPermission);

                // It goes out by itself, as in the captures, and once.
                Assert.AreEqual("1000000001000000", await ReceiveAsync(server, GameActionType.SetSingleCharacterOption));

                // This one goes with all the others, as when the retail client's player applies the options.
                var all = await server.ReceiveActionAsync(GameActionType.SetCharacterOptions).WaitAsync(timeout);
                Assert.AreEqual((uint)(CharacterOptions1.Default | CharacterOptions1.AcceptLootPermits | CharacterOptions1.UseCraftSuccessDialog),
                    BinaryPrimitives.ReadUInt32LittleEndian(all.Data.AsSpan(16)));

                // Joining every fellowship ends ignoring them, which was on.
                Assert.AreEqual("0200000000000000", await ReceiveAsync(server, GameActionType.SetSingleCharacterOption));
                Assert.AreEqual("1200000001000000", await ReceiveAsync(server, GameActionType.SetSingleCharacterOption));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                Assert.AreEqual(string.Join("\n",
                    "true",
                    "false\tTimthos is not accepting permissions at this time.",
                    "false\tTimthos is not accepting corpse looting permissions from other players.",
                    "false\tNobody is not online.",
                    "true",
                    "false\ttimed out",
                    "false",
                    "true\ttrue",
                    "true",
                    "true\ttrue",
                    "true\tfalse"), string.Join("\n", printed.Take(11)));
                StringAssert.Contains(printed[11], "true or false");

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public void EveryOption_CanBeChanged()
        {
            foreach (var name in CharacterOptionNames.All)
            {
                CharacterOptionNames.TryParse(name, out var first, out var second);

                Assert.IsTrue(Enum.GetValues<CharacterOption>().Any(option => first != 0
                    ? option.GetCharacterOptions1Attribute()?.Option == first
                    : option.GetCharacterOptions2Attribute()?.Option == second), name);
            }
        }

        private static byte[] LastOutsideDeath(Vector3 place)
        {
            return RecordingSender.Write(new GameMessagePrivateUpdatePosition(1, PositionType.LastOutsideDeath,
                new WorldPosition(TestWorld.Here, place, Quaternion.Identity)));
        }

        private static async Task SendCorpseAsync(ScriptedServer server, uint id, Vector3 place)
        {
            var corpse = TestWorld.Describe(id, "Corpse of First", place, ObjectDescriptionFlag.Stuck | ObjectDescriptionFlag.Openable | ObjectDescriptionFlag.Corpse, instance: 1);

            await server.SendAsync(RecordingSender.Write(corpse with
            {
                Weenie = corpse.Weenie with { Type = ItemType.Container, ItemsCapacity = 120, UseRadius = 2, Usable = Usable.Remote },
            }), GameMessageGroup.SmartboxQueue);
        }

        private static Task WearAsync(ScriptedServer server, uint id, string name, EquipMask place)
        {
            return server.SendAsync(TestMessages.ItemCreate(id, name, containerId: 0, Character, place, validLocations: place, combatUse: UseOf(place)), GameMessageGroup.SmartboxQueue);
        }

        private static Task SendItemAsync(ScriptedServer server, uint id, string name, EquipMask place)
        {
            return server.SendAsync(TestMessages.ItemCreate(id, name, Corpse, validLocations: place, combatUse: UseOf(place)), GameMessageGroup.SmartboxQueue);
        }

        private static CombatUse UseOf(EquipMask place)
        {
            return place == EquipMask.MeleeWeapon ? CombatUse.Melee : CombatUse.None;
        }

        private async Task TakeAsync(ScriptedServer server, uint item)
        {
            Assert.AreEqual(item, BinaryPrimitives.ReadUInt32LittleEndian((await server.ReceiveActionAsync(GameActionType.PutItemInContainer).WaitAsync(timeout)).Data.AsSpan(12)));
            await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, item, Character));
        }

        private async Task TeleportAsync(ScriptedServer server)
        {
            teleports++;
            await server.SendAsync(TestMessages.PlayerTeleport(teleports), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.PositionUpdate(Character, TestWorld.Here, Vector3.One, 9, teleports, teleports), GameMessageGroup.SmartboxQueue);
            await ReceiveAsync(server, GameActionType.LoginComplete);
        }

        private static async Task<string> ReceiveAsync(ScriptedServer server, GameActionType action)
        {
            return TestWorld.Arguments(await server.ReceiveActionAsync(action).WaitAsync(timeout));
        }

        private static Task SayAsync(ScriptedServer server, string text)
        {
            return server.SendAsync(RecordingSender.Write(new GameMessageServerMessage(text, ChatMessageType.Broadcast)));
        }

        private Task SendEventAsync(ScriptedServer server, GameEventType type, Action<BinaryWriter> write)
        {
            return server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, type, write));
        }

        private Script Start(GameClient client, NamedLog log, string source)
        {
            var path = Path.Combine(directory, "corpse.lua");
            File.WriteAllText(path, source);

            var script = new Script(client, path, log.Create("script"));

            _ = Task.Run(async () =>
            {
                await foreach (var message in client.Messages.ReadAllAsync())
                    script.OnMessage(message);
            });

            script.Start();
            return script;
        }

        private static string[] Printed(NamedLog log)
        {
            return log.Entries.Where(entry => !entry.Contains(": Script ")).Select(entry => entry.Replace("[script] Information: ", string.Empty)).ToArray();
        }
    }
}
