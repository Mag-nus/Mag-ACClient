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
    /// Two pieces of a script that want the character to do different things at once: the first stands, and nothing is sent for the second.
    /// </summary>
    [TestClass]
    public class CompetingActionsTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Coin = 0x80000020;
        private const uint Letter = 0x80000021;
        private const uint Gem = 0x80000022;
        private const uint Olthoi = 0x70000040;

        // Every kind of thing that can compete, from a timer, once the main part of the script is at something.
        private const string Rivals = @"
            command_delay(0)
            local stop
            stop = every(0.05, function()
                stop()
                print('attack', combat.attack(world.find('Olthoi Soldier'), { power = 0 }))
                print('cast', cast(2))
                print('recall', travel.recall('lifestone'))
                print('use', use('Gem'))
                print('drop', inventory.drop('Letter'))
                print('rivals done')
            end)
            ";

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
        public async Task WhileAnItemIsPickedUp_NothingElseIsDone()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, Rivals + @"
                    print('pick up', inventory.pick_up('Coin'))
                    print('drop', inventory.drop('Letter'))");

                await server.ReceiveActionAsync(GameActionType.PutItemInContainer).WaitAsync(timeout);
                await WaitForAsync(log, "rivals done");
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, Coin, Character));

                // With the item in the pack the character is free again, and the server has heard of none of the others.
                Assert.AreEqual(GameActionType.DropItem, await ReceiveNextAsync(server));
                await server.SendAsync(TestMessages.ItemPutInWorld(Character, stamp++, Letter));
                await FinishAsync(script);

                CollectionAssert.AreEqual(new[]
                {
                    "attack\tfalse\tYoureTooBusy\t0\t0",
                    "cast\tfalse\tYoureTooBusy",
                    "recall\tfalse\tYoureTooBusy",
                    "use\tfalse\tYou can only move or use one item at a time",
                    "drop\tfalse\tYou can only move or use one item at a time",
                    "rivals done",
                    "pick up\ttrue",
                    "drop\ttrue",
                }, Printed(log), string.Join("\n", Printed(log)));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task WhileSomethingIsUsed_NothingElseIsDone()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, Rivals + @"
                    print('use', use('Gem'))
                    print('drop', inventory.drop('Letter'))");

                await server.ReceiveActionAsync(GameActionType.Use).WaitAsync(timeout);
                await WaitForAsync(log, "rivals done");
                await server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, GameEventType.UseDone, writer => writer.Write(0u)));

                Assert.AreEqual(GameActionType.DropItem, await ReceiveNextAsync(server));
                await server.SendAsync(TestMessages.ItemPutInWorld(Character, stamp++, Letter));
                await FinishAsync(script);

                CollectionAssert.AreEqual(new[]
                {
                    "attack\tfalse\tYoureTooBusy\t0\t0",
                    "cast\tfalse\tYoureTooBusy",
                    "recall\tfalse\tYoureTooBusy",
                    "use\tfalse\tYoureTooBusy",
                    "drop\tfalse\tYoureTooBusy",
                    "rivals done",
                    "use\ttrue",
                    "drop\ttrue",
                }, Printed(log), string.Join("\n", Printed(log)));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        [DataRow(1, DisplayName = "while the bar fills")]
        [DataRow(0, DisplayName = "once it is sent")]
        public async Task WhileAnAttackIsMade_NothingElseIsDone(int power)
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);
                Assert.IsNull(client.Combat.SetMode(CombatMode.Melee));

                // A cast in melee mode and a recall are left to what refuses them already.
                var log = new NamedLog();
                var script = Start(client, log, Rivals.Replace("print('cast', cast(2))", "").Replace("print('recall', travel.recall('lifestone'))", "")
                    + $"print('fight', combat.attack(world.find('Olthoi Soldier'), {{ power = {power} }}))");

                await WaitForAsync(log, "rivals done");
                Assert.AreEqual(power == 1, client.Combat.IsAttackCharging);
                Assert.AreEqual(GameActionType.TargetedMeleeAttack, await ReceiveNextAsync(server));
                await server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, GameEventType.AttackDone, writer => writer.Write((uint)WeenieError.ActionCancelled)));
                await FinishAsync(script);

                CollectionAssert.AreEqual(new[]
                {
                    "attack\tfalse\tYoureTooBusy\t0\t0",
                    "use\tfalse\tYou cannot move or use an item while attacking",
                    "drop\tfalse\tYou cannot move or use an item while attacking",
                    "rivals done",
                    "fight\tfalse\tActionCancelled\t0\t0",
                }, Printed(log), string.Join("\n", Printed(log)));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task WhatThePlayerDoes_CountsToo()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                var pickingUp = client.Inventory.PickUpAsync(Coin);
                await server.ReceiveActionAsync(GameActionType.PutItemInContainer).WaitAsync(timeout);

                var log = new NamedLog();
                await FinishAsync(Start(client, log, "print(combat.attack(world.find('Olthoi Soldier')))"));
                CollectionAssert.AreEqual(new[] { "false\tYoureTooBusy\t0\t0" }, Printed(log));

                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, Coin, Character));
                await pickingUp.WaitAsync(timeout);
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ARequestThatIsNeverAnswered_DoesNotKeepTheCharacterBusyForEver()
        {
            using (var server = new ScriptedServer())
            {
                var clock = new LeapingTimeProvider();
                var client = TestWorld.NewClient(server, timeProvider: clock);
                await EnterAsync(server, client);

                var pickingUp = client.Inventory.PickUpAsync(Coin);
                await server.ReceiveActionAsync(GameActionType.PutItemInContainer).WaitAsync(timeout);
                Assert.IsTrue(client.Inventory.IsBusy);

                clock.Leap(TimeSpan.FromSeconds(21));
                Assert.IsFalse(client.Inventory.IsBusy);

                // As in the retail client, it still stands in the way of the next item request.
                Assert.IsTrue(client.Inventory.IsRequestPending);

                var log = new NamedLog();
                await FinishAsync(Start(client, log, @"
                    print(combat.attack(world.find('Olthoi Soldier')))
                    print(inventory.drop('Letter'))"));
                CollectionAssert.AreEqual(new[]
                {
                    "false\tThe character isn't in melee or missile mode.\t0\t0",
                    "false\tYou can only move or use one item at a time",
                }, Printed(log), string.Join("\n", Printed(log)));

                await client.DisposeAsync();
                await Assert.ThrowsExactlyAsync<TaskCanceledException>(() => pickingUp.WaitAsync(timeout));
            }
        }

        /// <summary>
        /// A clock that can be put forward.
        /// </summary>
        private sealed class LeapingTimeProvider : TimeProvider
        {
            private long leapt;

            public override long GetTimestamp()
            {
                return base.GetTimestamp() + leapt;
            }

            public void Leap(TimeSpan time)
            {
                leapt += (long)(time.TotalSeconds * TimestampFrequency);
            }
        }

        /// <summary>
        /// Enters the world with a letter and a gem in the pack, and a coin and a creature nearby.
        /// </summary>
        private static async Task EnterAsync(ScriptedServer server, GameClient client)
        {
            await TestWorld.EnterAsync(server, client);
            await TestWorld.GiveRoomAsync(server, client);

            await server.SendAsync(TestMessages.ItemCreate(Letter, "Letter", Character), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Gem, "Gem", Character), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(Nearby(Coin, "Coin", ItemType.Money, ObjectDescriptionFlag.None), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(Nearby(Olthoi, "Olthoi Soldier", ItemType.Creature, ObjectDescriptionFlag.Attackable), GameMessageGroup.SmartboxQueue);

            await WorldScript.WaitForAsync(() => client.Objects.Contains(Gem) && client.Objects.Contains(Olthoi), "the items and the creature");
        }

        private static byte[] Nearby(uint id, string name, ItemType type, ObjectDescriptionFlag flags)
        {
            return TestMessages.ObjectCreate(id, TestWorld.Here, new Vector3(2, 1, 1), Quaternion.Identity, new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1), name, type, flags);
        }

        /// <summary>
        /// Waits for the client's next request that would keep the character busy, whichever it is.
        /// </summary>
        private static async Task<GameActionType> ReceiveNextAsync(ScriptedServer server)
        {
            while (true)
            {
                var message = await server.ReceiveAsync().WaitAsync(timeout);
                if (message.Data.Length < 12 || BitConverter.ToUInt32(message.Data, 0) != (uint)GameMessageOpcode.GameAction)
                    continue;

                var action = (GameActionType)BitConverter.ToUInt32(message.Data, 8);
                switch (action)
                {
                    case GameActionType.TargetedMeleeAttack:
                    case GameActionType.CastTargetedSpell:
                    case GameActionType.CastUntargetedSpell:
                    case GameActionType.TeleToLifestone:
                    case GameActionType.Use:
                    case GameActionType.DropItem:
                    case GameActionType.PutItemInContainer:
                        return action;
                }
            }
        }

        private static Task WaitForAsync(NamedLog log, string line)
        {
            return WorldScript.WaitForAsync(() => Printed(log).Contains(line), $"'{line}'");
        }

        private static async Task FinishAsync(Script script)
        {
            await script.Completion.WaitAsync(timeout);
            Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
        }

        /// <summary>
        /// Starts a script, and gives it the server's messages as whoever runs a script does.
        /// </summary>
        private Script Start(GameClient client, NamedLog log, string source)
        {
            var path = Path.Combine(directory, "competing.lua");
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
