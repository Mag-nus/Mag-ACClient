using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Lua scripts, run for a character in the world of the network tests' scripted server.
    /// </summary>
    [TestClass]
    public class ScriptTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Sword = 0x80000010;
        private const uint Arrows = 0x80000030;
        private const uint Crier = 0x70000040;
        private const uint Portal = 0x70000050;

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        private string directory;

        [TestInitialize]
        public void MakeADirectory()
        {
            directory = Path.Combine(Path.GetTempPath(), "Mag-ACClient.Core.Tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
        }

        [TestCleanup]
        public void RemoveTheDirectory()
        {
            Directory.Delete(directory, true);
        }

        [TestMethod]
        public async Task AScript_RunsFromTheTop_AndPrintsToItsLog()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                Write("common.lua", "local m = {}\nfunction m.double(x) return x * 2 end\nreturn m");
                Write("lib/quiet.lua", "loaded = (loaded or 0) + 1");

                var log = new NamedLog();
                var script = Start(client, log, "main.lua", @"
                    print('hello', 1 + 1, true, nil)
                    log.warn('careful')
                    print(character.id(), character.name())
                    sleep(0.05)
                    local common = require('common')
                    print(common.double(21), require('common') == common)
                    print(require('lib.quiet'), require('lib.quiet'), loaded)
                    print(dofile, loadfile, io, os.execute, os.exit, os.getenv)");

                await script.Completion.WaitAsync(timeout);

                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
                Assert.IsFalse(script.HasLoggedOut);
                CollectionAssert.AreEqual(new[]
                {
                    "[script] Information: Script main.lua started",
                    "[script] Information: hello\t2\ttrue\tnil",
                    "[script] Warning: careful",
                    "[script] Information: 1342177281\tTester",
                    "[script] Information: 42\ttrue",
                    "[script] Information: true\ttrue\t1",
                    "[script] Information: nil\tnil\tnil\tnil\tnil\tnil",
                    "[script] Information: Script main.lua finished",
                }, log.Entries);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_Talks()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, "talk.lua", @"
                    chat.say('hi')
                    chat.tell('Bob', 'psst')
                    print(chat.send('/e waves'))
                    print(chat.send('   '))");

                // What goes out is what the retail client sends for the same line typed.
                Assert.AreEqual("02006869", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.Talk).WaitAsync(timeout)));
                await server.ReceiveActionAsync(GameActionType.Tell).WaitAsync(timeout);
                await server.ReceiveActionAsync(GameActionType.Emote).WaitAsync(timeout);

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
                Assert.AreEqual(2, log.Entries.Count(entry => entry == "[script] Information: true"));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task WhatTheCharacterHears_ReachesTheScript_WhileItWaits()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, "listen.lua", @"
                    heard = 0
                    on('chat', function(m)
                        heard = heard + 1
                        print('handler', m.kind, m.sender, m.sender_id, m.text)
                    end)
                    print('ready')
                    local m = wait_for('chat', 5)
                    print('waited', m.text)
                    print('nothing', wait_for('chat', 0.05))
                    print('heard', heard)
                    on('chat', nil)");

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: ready"), "the script to be listening");
                await server.SendAsync(TestMessages.Speech("Under attack", "Malar Zhavik", 0x5018D506));

                // Its handler was the last thing keeping it going.
                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                Assert.IsTrue(log.Has("[script] Information: handler\tspeech\tMalar Zhavik\t1343804678\tUnder attack"), string.Join("\n", log.Entries));
                Assert.IsTrue(log.Has("[script] Information: waited\tUnder attack"));
                Assert.IsTrue(log.Has("[script] Information: nothing\tnil"));
                Assert.IsTrue(log.Has("[script] Information: heard\t1"));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_AnswersTheServersQuestions()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var taken = 0;
                var script = Start(client, log, "answer.lua", @"
                    on('confirmation', function(q)
                        print(q.kind, q.text)
                        sleep(0.02)
                        return q.kind == 'Fellowship'
                    end)
                    print('ready')", () => Interlocked.Increment(ref taken));

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: ready"), "the script to be listening");

                // One it accepts and one it declines, each answered with the question's own type and number.
                await server.SendAsync(TestMessages.ConfirmationRequest(Character, 2, ConfirmationType.Fellowship, 7, "Asheron"));
                await server.SendAsync(TestMessages.ConfirmationRequest(Character, 3, ConfirmationType.Yes_No, 8, "Really?"));

                Assert.AreEqual("04000000" + "07000000" + "01000000", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.ConfirmationResponse).WaitAsync(timeout)));
                Assert.AreEqual("07000000" + "08000000" + "00000000", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.ConfirmationResponse).WaitAsync(timeout)));

                // Both were the script's to answer, and it goes on listening after its last line.
                Assert.AreEqual(2, Volatile.Read(ref taken));
                Assert.AreEqual(ScriptStatus.Running, script.Status);
                Assert.IsTrue(log.Has("[script] Information: Fellowship\tAsheron"));
                Assert.IsTrue(log.Has("[script] Information: Script answer.lua answered yes to the server's question (Fellowship): Asheron"), string.Join("\n", log.Entries));

                await script.DisposeAsync();
                Assert.AreEqual(ScriptStatus.Stopped, script.Status);
                Assert.IsTrue(log.Has("[script] Information: Script answer.lua stopped"));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AQuestionTheHandlerLeaves_GoesToWhoeverRunsTheScript()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var left = new ConcurrentQueue<GameEventCharacterConfirmationRequest>();
                var script = Start(client, log, "leave.lua", @"
                    on('confirmation', function(q)
                        if q.kind == 'Augmentation' then return true end
                        if q.kind == 'Yes_No' then return false end
                    end)
                    print('ready')");
                script.QuestionLeft = left.Enqueue;

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: ready"), "the script to be listening");

                // The handler returns nothing for an invitation, so the script sends no answer to it.
                await server.SendAsync(TestMessages.ConfirmationRequest(Character, 2, ConfirmationType.Fellowship, 7, "Asheron"));
                await server.SendAsync(TestMessages.ConfirmationRequest(Character, 3, ConfirmationType.Augmentation, 8, "Sure?"));
                await server.SendAsync(TestMessages.ConfirmationRequest(Character, 4, ConfirmationType.Yes_No, 9, "Really?"));

                Assert.AreEqual("06000000" + "08000000" + "01000000", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.ConfirmationResponse).WaitAsync(timeout)));
                Assert.AreEqual("07000000" + "09000000" + "00000000", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.ConfirmationResponse).WaitAsync(timeout)));
                CollectionAssert.AreEqual(new[] { new GameEventCharacterConfirmationRequest(ConfirmationType.Fellowship, 7, "Asheron") }, left.ToArray());

                // With nobody to leave it to, the answer is no.
                script.QuestionLeft = null;
                await server.SendAsync(TestMessages.ConfirmationRequest(Character, 5, ConfirmationType.Fellowship, 10, "Asheron"));
                Assert.AreEqual("04000000" + "0A000000" + "00000000", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.ConfirmationResponse).WaitAsync(timeout)));

                await script.DisposeAsync();
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_HearsOfATrade_AndAcceptsIt()
        {
            const uint Trader = 0x50000060;
            const uint Unknown = 0x80000070;

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1);
                await server.SendAsync(TestMessages.ObjectCreate(Trader, TestWorld.Here, new Vector3(2, 1, 1), Quaternion.Identity, sequences, "Bob the Trader"),
                    GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(Sword, "Iron Sword", Character), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Trader) && client.Objects.Contains(Sword), "the objects");

                var log = new NamedLog();
                var script = Start(client, log, "trade.lua", @"
                    print(trade.accept())
                    on('trade', function(e)
                        print(e.kind, e.player, e.player_id, e.item, e.item_id, e.side, e.reason)
                        if e.kind == 'accepted' and e.player_id ~= character.id() then print('accept', trade.accept()) end
                    end)
                    print('ready')");

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: ready"), "the script to be listening");

                await server.SendAsync(TestMessages.CharacterEvent(Character, 2, GameEventType.RegisterTrade, writer =>
                {
                    writer.Write(Trader);
                    writer.Write(Trader);
                    writer.Write(2.5);
                }));
                await server.SendAsync(TradeItem(3, GameEventType.AddToTrade, Sword, TradeSide.Self, 0));
                await server.SendAsync(TradeItem(4, GameEventType.AddToTrade, Unknown, TradeSide.Partner, 0));
                await server.SendAsync(TestMessages.CharacterEvent(Character, 5, GameEventType.AcceptTrade, writer => writer.Write(Trader)));

                // The script accepts once the other player has, and what goes out is the trade as the client has it by then.
                Assert.AreEqual("60000050" + "0000000000000440" + "02000000" + "00000000" + "01000000" + "01000000" +
                    "01000000" + "1000008000000000" + "01000000" + "7000008000000000",
                    TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.AcceptTrade).WaitAsync(timeout)));

                await server.SendAsync(TestMessages.CharacterEvent(Character, 6, GameEventType.AcceptTrade, writer => writer.Write(Character)));
                await server.SendAsync(TradeItem(7, GameEventType.RemoveFromTrade, Unknown, TradeSide.Partner));
                await server.SendAsync(TestMessages.CharacterEvent(Character, 8, GameEventType.DeclineTrade, writer => writer.Write(Trader)));
                await server.SendAsync(TestMessages.CharacterEvent(Character, 9, GameEventType.TradeFailure, writer =>
                {
                    writer.Write(Sword);
                    writer.Write((uint)WeenieError.TradeItemBeingTraded);
                }));
                await server.SendAsync(TestMessages.CharacterEvent(Character, 10, GameEventType.ClearTradeAcceptance));
                await server.SendAsync(TestMessages.CharacterEvent(Character, 11, GameEventType.ResetTrade, writer => writer.Write(0u)));
                await server.SendAsync(TestMessages.CharacterEvent(Character, 12, GameEventType.CloseTrade, writer => writer.Write((uint)WeenieError.TradeClosed)));

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: closed\tnil\tnil\tnil\tnil\tnil\tTradeClosed"), "the trade to close");

                CollectionAssert.AreEqual(new[]
                {
                    "[script] Information: Script trade.lua started",
                    "[script] Information: false\tno trade is open",
                    "[script] Information: ready",
                    "[script] Information: opened\tBob the Trader\t1342177376\tnil\tnil\tnil\tnil",
                    "[script] Information: added\tnil\tnil\tIron Sword\t2147483664\town\tnil",
                    "[script] Information: added\tnil\tnil\tnil\t2147483760\tpartner\tnil",
                    "[script] Information: accepted\tBob the Trader\t1342177376\tnil\tnil\tnil\tnil",
                    "[script] Information: accept\ttrue",
                    "[script] Information: accepted\tTester\t1342177281\tnil\tnil\tnil\tnil",
                    "[script] Information: removed\tnil\tnil\tnil\t2147483760\tpartner\tnil",
                    "[script] Information: declined\tBob the Trader\t1342177376\tnil\tnil\tnil\tnil",
                    "[script] Information: failed\tnil\tnil\tIron Sword\t2147483664\tnil\tTradeItemBeingTraded",
                    "[script] Information: cleared\tnil\tnil\tnil\tnil\tnil\tnil",
                    "[script] Information: reset\tnil\tnil\tnil\tnil\tnil\tnil",
                    "[script] Information: closed\tnil\tnil\tnil\tnil\tnil\tTradeClosed",
                }, log.Entries);

                await script.DisposeAsync();
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_HearsThatItsCharacterDied()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, "die.lua", @"
                    on('death', function(e)
                        print('died', e.text)
                        logout()
                    end)
                    print('ready')");

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: ready"), "the script to be listening");

                // The killer's notice has the same layout, and isn't a death.
                await server.SendAsync(TestMessages.CharacterEvent(Character, 2, GameEventType.KillerNotification, writer => writer.WriteString16L("You killed a Drudge!")));
                await server.SendAsync(TestMessages.CharacterEvent(Character, 3, GameEventType.VictimNotification,
                    writer => writer.WriteString16L("Frozen Wight Sorcerer's attack stops you cold!")));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
                Assert.IsTrue(script.HasLoggedOut);
                Assert.IsTrue(log.Has("[script] Information: died\tFrozen Wight Sorcerer's attack stops you cold!"), string.Join("\n", log.Entries));
                Assert.AreEqual(1, log.Entries.Count(entry => entry.StartsWith("[script] Information: died")));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_FindsThings_AndMovesThem()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.GiveRoomAsync(server, client);

                // The character is at (1, 1, 1): a town crier 5 m off, a portal 30 m off, and two things in its pack.
                var sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1);
                await server.SendAsync(TestMessages.ObjectCreate(Portal, TestWorld.Here, new Vector3(31, 1, 1), Quaternion.Identity, sequences, "Portal to Town",
                    ItemType.Portal, ObjectDescriptionFlag.Portal), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ObjectCreate(Crier, TestWorld.Here, new Vector3(4, 5, 1), Quaternion.Identity, sequences, "Town Crier",
                    ItemType.Creature, ObjectDescriptionFlag.None), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(Sword, "Iron Sword", Character), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(Arrows, "Arrow", Character, stackSize: 40, maxStackSize: 100, classId: 300), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Arrows) && client.Objects.Contains(Crier) && client.Objects.Contains(Portal), "the objects");

                var log = new NamedLog();
                var script = Start(client, log, "things.lua", @"
                    local sword = inventory.find('sword', { partial = true })
                    print(sword.name, sword.kind, sword.container == character.id(), inventory.find('sword'))
                    print(#inventory.items(), #inventory.equipped(), inventory.find('ARROW').stack, inventory.find('ARROW').wcid, sword.wcid)

                    local crier = world.nearest('npc')
                    print(crier.name, crier.distance, world.nearest('monster'))
                    for _, o in ipairs(world.objects()) do print(o.kind, o.name, o.distance) end
                    print(#world.objects({ within = 10 }), #world.objects({ kind = 'portal' }), world.find('portal'), world.find('portal', { partial = true }).name)
                    print(world.get(crier.id).name, world.get(12345))

                    print(inventory.drop('nosuch'))
                    print(inventory.drop('*bow*'), inventory.pick_up('Iron Sword'))
                    print(inventory.drop('iron*'))
                    print(inventory.pick_up(sword.id))");

                // It drops the sword, and the server says the sword is on the ground.
                Assert.AreEqual("10000080", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.DropItem).WaitAsync(timeout)));
                await server.SendAsync(TestMessages.ItemPutInWorld(Character, 2, Sword));

                // It picks the sword up again, and the server refuses.
                Assert.AreEqual("10000080" + "01000050" + "00000000", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.PutItemInContainer).WaitAsync(timeout)));
                await server.SendAsync(TestMessages.CharacterEvent(Character, 3, GameEventType.InventoryServerSaveFailed, writer =>
                {
                    writer.Write(Sword);
                    writer.Write((uint)WeenieError.YoureTooBusy);
                }));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                CollectionAssert.AreEqual(new[]
                {
                    "[script] Information: Script things.lua started",
                    "[script] Information: Iron Sword\titem\ttrue\tnil",
                    "[script] Information: 2\t0\t40\t300\t1",
                    "[script] Information: Town Crier\t5\tnil",
                    "[script] Information: npc\tTown Crier\t5",
                    "[script] Information: portal\tPortal to Town\t30",
                    "[script] Information: 1\t1\tnil\tPortal to Town",
                    "[script] Information: Town Crier\tnil",
                    "[script] Information: false\tnothing carried is called 'nosuch'",
                    "[script] Information: false\tfalse\tnothing nearby is called 'Iron Sword'",
                    "[script] Information: true",
                    "[script] Information: false\tYoureTooBusy",
                    "[script] Information: Script things.lua finished",
                }, log.Entries);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task WhatAScriptSends_GoesOutACommandDelayApart()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                // Three lines at once take two delays, and with no delay none. The clock counts from the script's start.
                var log = new NamedLog();
                var script = Start(client, log, "pace.lua", @"
                    print(command_delay(), now() < 5, character.in_portal_space())
                    local t = now()
                    chat.say('a') chat.say('b') chat.send('c')
                    local took = now() - t
                    print(took >= 0.19, took < 2)

                    print(command_delay(0))
                    t = now()
                    chat.say('d') chat.say('e')
                    print(now() - t < 0.09)");

                for (var i = 0; i < 5; i++)
                    await server.ReceiveActionAsync(GameActionType.Talk).WaitAsync(timeout);

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
                CollectionAssert.AreEqual(new[]
                {
                    "[script] Information: Script pace.lua started",
                    "[script] Information: 0.1\ttrue\tfalse",
                    "[script] Information: true\ttrue",
                    "[script] Information: 0",
                    "[script] Information: true",
                    "[script] Information: Script pace.lua finished",
                }, log.Entries);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ATimer_CallsItsFunction_UntilItIsStopped()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);

                // The timer keeps the script going after its last line, and stopping the last timer ends it.
                var log = new NamedLog();
                var script = Start(client, log, "timer.lua", @"
                    local count = 0
                    local stop
                    stop = every(0.03, function()
                        count = count + 1
                        print('tick', count)
                        sleep(0.01)
                        if count == 3 then stop() stop() end
                    end)
                    print('end of the file')");

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
                CollectionAssert.AreEqual(new[]
                {
                    "[script] Information: Script timer.lua started",
                    "[script] Information: end of the file",
                    "[script] Information: tick\t1",
                    "[script] Information: tick\t2",
                    "[script] Information: tick\t3",
                    "[script] Information: Script timer.lua finished",
                }, log.Entries);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public void ANameWithAStar_IsAPattern()
        {
            Assert.IsTrue(ObjectSearch.FitsPattern("Relic Alduressa Sollerets", "Relic*"));
            Assert.IsTrue(ObjectSearch.FitsPattern("Leather Boots", "*boots*"));
            Assert.IsTrue(ObjectSearch.FitsPattern("Acid Great Star Mace", "*Mace*"));
            Assert.IsTrue(ObjectSearch.FitsPattern("Acid Great Star Mace", "acid*star*mace"));
            Assert.IsTrue(ObjectSearch.FitsPattern("Mace", "*Mace*"));
            Assert.IsTrue(ObjectSearch.FitsPattern("", "*"));
            Assert.IsTrue(ObjectSearch.FitsPattern("anything", "**"));

            Assert.IsFalse(ObjectSearch.FitsPattern("A Relic", "Relic*"));
            Assert.IsFalse(ObjectSearch.FitsPattern("Leather Boot", "*Boots*"));
            Assert.IsFalse(ObjectSearch.FitsPattern("Acid Great Star Mace", "*Star"));
            Assert.IsFalse(ObjectSearch.FitsPattern("Mace", "Mace?"));
        }

        [TestMethod]
        public async Task AScriptThatGoesWrong_SaysWhere()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);

                Assert.AreEqual("broken.lua:2: ')' expected (to close '(' at line 1) near '\nprint'", await FailAsync(client, "broken.lua", "print('a'\nprint('b')"));
                Assert.AreEqual("nil.lua:2: attempt to index a nil value (local 'x')", await FailAsync(client, "nil.lua", "local x = nil\nprint(x.y)"));
                Assert.AreEqual("own.lua:1: no arrows left", await FailAsync(client, "own.lua", "error('no arrows left')"));
                Assert.AreEqual("sleep.lua:3: bad argument #1 to 'sleep' (a number expected, got string)", await FailAsync(client, "sleep.lua", "\n\nsleep('soon')"));
                Assert.AreEqual("find.lua:1: bad argument #1 to 'world.find' (text expected, got nothing)", await FailAsync(client, "find.lua", "world.find()"));
                Assert.AreEqual("drop.lua:1: bad argument #1 to 'inventory.drop' (an object, or an object's ID expected, got boolean)",
                    await FailAsync(client, "drop.lua", "inventory.drop(true)"));
                Assert.AreEqual("every.lua:1: bad argument #1 to 'every' (a number of seconds, more than 0 expected, got number)",
                    await FailAsync(client, "every.lua", "every(0, print)"));
                Assert.AreEqual("delay.lua:1: bad argument #1 to 'command_delay' (a number of seconds, from 0 to 3600 expected, got number)",
                    await FailAsync(client, "delay.lua", "command_delay(-1)"));
                Assert.AreEqual("event.lua:1: bad argument #1 to 'on' (an event's name, one of 'allegiance', 'appear', 'appraise', 'avoid', 'change', 'chat', 'close', " +
                    "'confirmation', 'death', 'fellowship', 'friend', 'hit', 'hurt', 'kill', 'leave', 'login', 'logout', 'miss', 'move', 'open', 'portal', " +
                    "'property', 'select', 'team', 'teleport', 'title', 'trade', 'update'; 'tell' isn't, and expected, got string)",
                    await FailAsync(client, "event.lua", "on('tell', print)"));
                Assert.AreEqual("kind.lua:1: bad argument #1 to 'world.nearest' (a kind of object, such as 'npc' or 'portal'; 'dog' isn't one, and expected, got string)",
                    await FailAsync(client, "kind.lua", "world.nearest('dog')"));
                Assert.AreEqual("option.lua:1: bad argument #1 to 'character.option' (an option's name as /config takes it, such as 'AutoRepeatAttack' expected, got string)",
                    await FailAsync(client, "option.lua", "character.option('NotUsed1')"));
                StringAssert.StartsWith(await FailAsync(client, "module.lua", "require('nosuch')"), "module.lua:1: module 'nosuch' not found: ");
                StringAssert.StartsWith(await FailAsync(client, "outside.lua", "require('../outside')"), "outside.lua:1: bad argument #1 to 'require' (a module's name");

                // A script can keep an error to itself.
                var log = new NamedLog();
                var careful = Start(client, log, "careful.lua", "print(pcall(function() error('caught') end))");
                await careful.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, careful.Status, careful.Error);
                Assert.IsTrue(log.Has("[script] Information: false\tcareful.lua:1: caught"), string.Join("\n", log.Entries));

                // A file that isn't there.
                log = new NamedLog();
                var missing = new Script(client, Path.Combine(directory, "missing.lua"), log.Create("script"));
                missing.Start();
                await missing.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Failed, missing.Status);
                StringAssert.StartsWith(missing.Error, "The file couldn't be read: ");
                StringAssert.StartsWith(log.Entries.Single(), "[script] Error: Script missing.lua failed: The file couldn't be read: ");

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task SeveralHandlers_HearTheSame_InTurn()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, "listen.lua", @"
                    local stop_first = on('chat', function(m) print('first', m.text) end)
                    local stop_third
                    on('chat', function(m)
                        print('second', m.text)
                        if m.text == 'one' then stop_third() stop_third() end
                        if m.text == 'two' then stop_first() end
                        if m.text == 'three' then on('chat', nil) end
                    end)
                    stop_third = on('chat', function(m) print('third', m.text) end)
                    print('ready')
                    while true do sleep(1) end");

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: ready"), "the script to be listening");

                // One that is taken away while the same line goes around doesn't hear it any more.
                foreach (var text in new[] { "one", "two", "three", "four" })
                    await server.SendAsync(TestMessages.Speech(text, "Someone", 0x50000002));

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: second\tthree"), "the third line");
                await Task.Delay(100);
                await script.DisposeAsync();

                CollectionAssert.AreEqual(new[] { "ready", "first\tone", "second\tone", "first\ttwo", "second\ttwo", "second\tthree" },
                    log.Entries.Where(entry => !entry.Contains(": Script ")).Select(entry => entry.Replace("[script] Information: ", string.Empty)).ToArray(),
                    string.Join("\n", log.Entries));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task TheFirstHandlerWithAnAnswer_AnswersTheQuestion()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, "answer.lua", @"
                    on('confirmation', function(q) print('first', q.text) end)
                    on('confirmation', function(q) return q.text == 'Asheron' end)
                    on('confirmation', function(q) print('third', q.text) return true end)
                    print('ready')");

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: ready"), "the script to be listening");
                await server.SendAsync(TestMessages.ConfirmationRequest(Character, 2, ConfirmationType.Fellowship, 7, "Asheron"));
                await server.SendAsync(TestMessages.ConfirmationRequest(Character, 3, ConfirmationType.Fellowship, 8, "Bael'Zharon"));

                Assert.AreEqual("04000000" + "07000000" + "01000000", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.ConfirmationResponse).WaitAsync(timeout)));
                Assert.AreEqual("04000000" + "08000000" + "00000000", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.ConfirmationResponse).WaitAsync(timeout)));

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: third\tBael'Zharon"), "the last handler");
                Assert.IsTrue(log.Has("[script] Information: first\tAsheron") && log.Has("[script] Information: third\tAsheron"));

                await script.DisposeAsync();
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AHandlerThatGoesWrong_EndsTheScript()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, "handler.lua", "on('chat', function(m)\n  local n = m.text + 1\nend)\nprint('ready')\nwhile true do sleep(1) end");

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: ready"), "the script to be listening");
                await server.SendAsync(TestMessages.Speech("hello", "Someone", 0x50000002));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Failed, script.Status);
                StringAssert.StartsWith(script.Error, "handler.lua:2: attempt to add a string value (field 'text')");
                Assert.IsTrue(log.Entries.Last().StartsWith("[script] Error: Script handler.lua failed: handler.lua:2: "), string.Join("\n", log.Entries));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_IsStoppedWhereverItIs()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);

                // Waiting, and in a loop that never waits.
                foreach (var source in new[] { "print('ready')\nwhile true do sleep(60) end", "print('ready')\nwhile true do end", "print('ready')\nwait_for('chat')" })
                {
                    var log = new NamedLog();
                    var script = Start(client, log, "forever.lua", source);
                    await WorldScript.WaitForAsync(() => log.Has("[script] Information: ready"), "the script to be running");

                    script.Stop();
                    await script.Completion.WaitAsync(timeout);
                    Assert.AreEqual(ScriptStatus.Stopped, script.Status, source);
                    Assert.IsNull(script.Error);
                }

                // One that asks for its character to leave the world ends there: whoever runs it does the leaving.
                var leaving = new NamedLog();
                var last = Start(client, leaving, "leave.lua", "print('before')\nlogout()\nprint('after')");
                await last.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, last.Status, last.Error);
                Assert.IsTrue(last.HasLoggedOut);
                Assert.IsTrue(leaving.Has("[script] Information: before"));
                Assert.IsFalse(leaving.Has("[script] Information: after"));

                // One that was never started.
                var idle = new Script(client, Path.Combine(directory, "leave.lua"));
                await idle.DisposeAsync();
                Assert.AreEqual(ScriptStatus.Stopped, idle.Status);

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// One of the events that names an item in a trade, with its place in the list where the event has one.
        /// </summary>
        private static byte[] TradeItem(uint stamp, GameEventType type, uint item, TradeSide side, uint? position = null)
        {
            return TestMessages.CharacterEvent(Character, stamp, type, writer =>
            {
                writer.Write(item);
                writer.Write((uint)side);

                if (position is uint place)
                    writer.Write(place);
            });
        }

        private string Write(string name, string source)
        {
            var path = Path.Combine(directory, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, source);
            return path;
        }

        /// <summary>
        /// Starts a script, and gives it the server's messages as whoever runs a script does.
        /// </summary>
        private Script Start(GameClient client, NamedLog log, string name, string source, Action taken = null)
        {
            var script = new Script(client, Write(name, source), log.Create("script"));

            _ = Task.Run(async () =>
            {
                await foreach (var message in client.Messages.ReadAllAsync())
                {
                    if (script.OnMessage(message))
                        taken?.Invoke();
                }
            });

            script.Start();
            return script;
        }

        private async Task<string> FailAsync(GameClient client, string name, string source)
        {
            var script = new Script(client, Write(name, source));
            script.Start();
            await script.Completion.WaitAsync(timeout);

            Assert.AreEqual(ScriptStatus.Failed, script.Status, name);
            return script.Error;
        }
    }
}
