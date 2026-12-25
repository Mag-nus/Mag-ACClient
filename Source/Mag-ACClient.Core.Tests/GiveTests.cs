using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.Structures;
using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Giving things away, against the network tests' scripted server.
    /// The answers are the ones in the retail captures, and ACE's where they differ.
    /// </summary>
    [TestClass]
    public class GiveTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Notes = 0x80000020;
        private const uint Letter = 0x80000021;
        private const uint Mace = 0x80000022;
        private const uint Crier = 0x70000050;
        private const uint Olthoi = 0x70000040;
        private const uint Bob = 0x50000060;
        private const uint Shopkeeper = 0x70000052;
        private const uint Chest = 0x70000053;

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        private string directory;
        private uint stamp = 2;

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
        public async Task AScript_GivesThings()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(give('Trade Note', 'Town Crier'))
                    print(give('Trade Note', 'Bob', { amount = 4 }))
                    print(give(inventory.find('Letter'), world.find('Bob')))
                    print(give('Letter', 'Town Crier'))
                    print(give('Letter', 'Town Crier'))
                    print(give('Letter', 'Town Crier'))
                    print(give('Letter', 'Town Crier'))
                    print(give('Letter', 'Shopkeeper'))
                    print(give('Letter', 'Chest'))
                    print(give('Letter', world.find('Chest')))
                    print(give('Letter', character.id()))
                    print(give(world.find('Chest'), 'Bob'))
                    print(give('Trade Note', 'Bob', { amount = 10 }))
                    print(give('Hat', 'Bob'))
                    print(give('Letter', 0x12345678))
                    print(pcall(give, 'Letter', 'Bob', { amount = 1.5 }))
                    print(pcall(give, 'Letter', 'Bob', { amount = 0 }))
                    print(give('Letter', 'Bob', { timeout = 0.3 }))
                    print(give('Letter', 'Bob'))");

                // The whole stack is offered, and the crier takes one of it. A letter that doesn't stack counts as one.
                Assert.AreEqual("50000070" + "20000080" + "0A000000", await ReceiveGiveAsync(server));
                await server.SendAsync(TestMessages.StackSize(1, Notes, 9, 9), GameMessageGroup.UIQueue);

                Assert.AreEqual("60000050" + "20000080" + "04000000", await ReceiveGiveAsync(server));
                await server.SendAsync(TestMessages.StackSize(2, Notes, 5, 5), GameMessageGroup.UIQueue);

                // Bob gets it, and then this server has it back in the pack, for the rest of the test.
                Assert.AreEqual("60000050" + "21000080" + "01000000", await ReceiveGiveAsync(server));
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, Letter, Character));

                // A refusal with its reason, one whose reason only came before it, one with a reason that has only a name among those with text, and
                // one with none.
                Assert.AreEqual("50000070" + "21000080" + "01000000", await ReceiveGiveAsync(server));
                await RefuseAsync(server, WeenieError.TradeAiDoesntWant);

                await ReceiveGiveAsync(server);
                await SendEventAsync(server, GameEventType.WeenieErrorWithString, writer =>
                {
                    writer.Write((uint)WeenieError.TradeAiDoesntWant);
                    writer.WriteString16L("Town Crier");
                });
                await RefuseAsync(server, WeenieError.None);

                await ReceiveGiveAsync(server);
                await RefuseAsync(server, (WeenieError)WeenieErrorWithString.AiRefuseItemDuringEmote);

                await ReceiveGiveAsync(server);
                await RefuseAsync(server, WeenieError.None);

                // The one this server never answers. The next isn't sent, as the first is still in the way.
                Assert.AreEqual("60000050" + "21000080" + "01000000", await ReceiveGiveAsync(server));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                CollectionAssert.AreEqual(new[]
                {
                    "true",
                    "true",
                    "true",
                    "false\tTradeAiDoesntWant",
                    "false\tTradeAiDoesntWant",
                    "false\tAiRefuseItemDuringEmote",
                    "false\tthe server refused, and gave no reason",
                    "false\tThe retail client sells the Letter when it is given to a vendor: sell it there instead.",
                    "false\tnobody nearby is called 'Chest'",
                    "false\tCannot give Letter to Chest",
                    "false\tThe retail client puts the Letter in the main pack when it is given to the character itself: move it there instead.",
                    "false\tYou must first pick up the Chest",
                    "false\tThe character can't give 10 of the Trade Note: there are 5 in the stack.",
                    "false\tnothing carried is called 'Hat'",
                    "false\tThe client doesn't know of the target.",
                }, printed.Take(15).ToArray(), string.Join("\n", printed));

                StringAssert.Contains(printed[15], "amount as a whole number from 1 expected");
                StringAssert.Contains(printed[16], "amount as a whole number from 1 expected");
                Assert.AreEqual("false\ttimed out", printed[17]);
                Assert.AreEqual("false\tbusy: the server hasn't answered the last item request yet", printed[18]);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task NothingIsGiven_WhileAttacking_OrThatIsInATrade()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                // A trade with Bob, in which the letter is offered.
                await SendEventAsync(server, GameEventType.RegisterTrade, writer =>
                {
                    writer.Write(Character);
                    writer.Write(Bob);
                    writer.Write(1d);
                });
                await SendEventAsync(server, GameEventType.AddToTrade, writer =>
                {
                    writer.Write(Letter);
                    writer.Write((uint)TradeSide.Self);
                    writer.Write(0u);
                });
                await WorldScript.WaitForAsync(() => client.Trade.GetOwnItems().Length == 1, "the letter to be offered");
                Assert.AreEqual(EquipResult.Declined("You are trading the Letter, it cannot be dropped"), await client.Inventory.GiveAsync(Letter, Crier).WaitAsync(timeout));

                // An attack the server hasn't yet said is done.
                await server.SendAsync(TestMessages.ObjectCreate(Olthoi, TestWorld.Here, new Vector3(2, 1, 1), Quaternion.Identity, new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1),
                    "Olthoi Soldier", ItemType.Creature, ObjectDescriptionFlag.Attackable), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Olthoi), "the creature");
                Assert.IsNull(client.Combat.SetMode(CombatMode.Melee));
                var attacking = client.Combat.AttackAsync(Olthoi);
                await server.ReceiveActionAsync(GameActionType.TargetedMeleeAttack).WaitAsync(timeout);
                await SendEventAsync(server, GameEventType.CombatCommenceAttack, writer => { });
                await WorldScript.WaitForAsync(() => client.Combat.IsAttackInProgress, "the blow to begin");
                Assert.AreEqual(EquipResult.Declined("You cannot move or use an item while attacking"), await client.Inventory.GiveAsync(Notes, Crier).WaitAsync(timeout));

                client.Combat.AbandonAttack();
                await attacking.WaitAsync(timeout);
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task GivingToAPlayer_IsLeftToATrade_WhenTheOptionSaysSo()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                await server.SendAsync(TestMessages.PlayerDescription(Character, stamp++, CharacterOptions1.Default | CharacterOptions1.DragItemOnPlayerOpensSecureTrade,
                    (Notes, ContainerType.NonContainer)));
                await WorldScript.WaitForAsync(() => client.Character.HasOption(CharacterOptions1.DragItemOnPlayerOpensSecureTrade), "the option");

                var toBob = await client.Inventory.GiveAsync(Notes, Bob).WaitAsync(timeout);
                Assert.AreEqual(InventoryOutcome.Declined, toBob.Outcome);
                StringAssert.Contains(toBob.Message, "DragItemOnPlayerOpensSecureTrade");

                // It says nothing of anyone else.
                var toTheCrier = client.Inventory.GiveAsync(Notes, Crier);
                await ReceiveGiveAsync(server);
                await server.SendAsync(TestMessages.ItemRemoved(Notes));
                Assert.AreEqual(InventoryOutcome.Moved, (await toTheCrier.WaitAsync(timeout)).Outcome);

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// Enters the world with ten trade notes and a letter in the pack, and a crier, a player, a vendor and a chest nearby.
        /// </summary>
        private static async Task EnterAsync(ScriptedServer server, GameClient client)
        {
            await TestWorld.EnterAsync(server, client);

            await server.SendAsync(TestMessages.ItemCreate(Notes, "Trade Note", Character, stackSize: 10, maxStackSize: 100), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Letter, "Letter", Character), GameMessageGroup.SmartboxQueue);

            await SendNearbyAsync(server, Crier, "Town Crier", ItemType.Creature, ObjectDescriptionFlag.Stuck);
            await SendNearbyAsync(server, Bob, "Bob", ItemType.Creature, ObjectDescriptionFlag.Player | ObjectDescriptionFlag.Attackable);
            await SendNearbyAsync(server, Shopkeeper, "Shopkeeper", ItemType.Creature, ObjectDescriptionFlag.Stuck | ObjectDescriptionFlag.Vendor);
            await SendNearbyAsync(server, Chest, "Chest", ItemType.Container, ObjectDescriptionFlag.Stuck | ObjectDescriptionFlag.Openable);

            await WorldScript.WaitForAsync(() => client.Objects.Contains(Letter) && client.Objects.Contains(Chest), "the items and the others");
        }

        private static Task SendNearbyAsync(ScriptedServer server, uint id, string name, ItemType type, ObjectDescriptionFlag flags)
        {
            var sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1);
            return server.SendAsync(TestMessages.ObjectCreate(id, TestWorld.Here, new Vector3(3, 1, 1), Quaternion.Identity, sequences, name, type, flags), GameMessageGroup.SmartboxQueue);
        }

        private static async Task<string> ReceiveGiveAsync(ScriptedServer server)
        {
            return TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.GiveObjectRequest).WaitAsync(timeout));
        }

        private Task RefuseAsync(ScriptedServer server, WeenieError error)
        {
            return SendEventAsync(server, GameEventType.InventoryServerSaveFailed, writer =>
            {
                writer.Write(Letter);
                writer.Write((uint)error);
            });
        }

        /// <summary>
        /// Sends one of the character's events, the next in order.
        /// </summary>
        private Task SendEventAsync(ScriptedServer server, GameEventType type, Action<BinaryWriter> write)
        {
            return server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, type, write));
        }

        /// <summary>
        /// Starts a script, and gives it the server's messages as whoever runs a script does.
        /// </summary>
        private Script Start(GameClient client, NamedLog log, string source)
        {
            var path = Path.Combine(directory, "give.lua");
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

        /// <summary>
        /// What a script printed, without what the engine logs when it starts and ends.
        /// </summary>
        private static string[] Printed(NamedLog log)
        {
            return log.Entries.Where(entry => !entry.Contains(": Script ")).Select(entry => entry.Replace("[script] Information: ", string.Empty)).ToArray();
        }
    }
}
