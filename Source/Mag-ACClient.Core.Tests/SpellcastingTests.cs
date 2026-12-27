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
    /// Casting spells, against the network tests' scripted server and with the retail client's dat files.
    /// The answers are the ones in the retail captures, and ACE's where they differ.
    /// </summary>
    [TestClass]
    public class SpellcastingTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Wand = 0x80000020;
        private const uint Shield = 0x80000021;
        private const uint Gem = 0x80000022;
        private const uint Olthoi = 0x70000050;

        // Spells, by their numbers in the dat file.
        private const uint StrengthSelf = 2;
        private const uint FlameBolt = 27;
        private const uint Impenetrability = 51;
        private const uint HaloOfFrost = 1787;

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
        public async Task AScript_CastsSpells()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(cast('Strength Self I'))
                    print(combat.mode('magic'))
                    print(cast('Strength Self I'))
                    print(cast('strength self i', 'Olthoi Soldier'))
                    print(cast('Halo of Frost'))
                    print(cast('Flame Bolt I', 'Olthoi Soldier'))
                    print(cast('Flame Bolt*', world.find('Olthoi Soldier')))
                    print(cast(51, 'Shield'))
                    print(cast('Flame Bolt I'))
                    print(cast('Flame Bolt I', character.id()))
                    print(cast('Flame Bolt I', 'Drudge'))
                    print(cast('Flame Bolt II', 'Olthoi Soldier'))
                    print(cast('Flaming Boot', 'Olthoi Soldier'))
                    print(cast('Flame Bolt I', 'Olthoi Soldier', { timeout = 0.3 }))
                    print(pcall(cast, nil))
                    print(pcall(cast, 27, nil, { timeout = 0 }))");

                await server.ReceiveActionAsync(GameActionType.ChangeCombatMode).WaitAsync(timeout);

                // Cast on the character itself, whatever the target. An answer without an error is a spell that came off.
                Assert.AreEqual("01000050" + "02000000", await ReceiveCastAsync(server));
                await FinishAsync(server);

                Assert.AreEqual("01000050" + "02000000", await ReceiveCastAsync(server));
                await FinishAsync(server);

                Assert.AreEqual("FB060000", await ReceiveCastAsync(server, GameActionType.CastUntargetedSpell));
                await FinishAsync(server);

                // As in the captures: what went wrong is reported first, and the answer itself has no error.
                Assert.AreEqual("50000070" + "1B000000", await ReceiveCastAsync(server));
                await ReportAsync(server, WeenieError.YourSpellFizzled);
                await FinishAsync(server);

                // As ACE does with most errors: in the answer.
                Assert.AreEqual("50000070" + "1B000000", await ReceiveCastAsync(server));
                await FinishAsync(server, WeenieError.YouDontHaveEnoughManaToCast);

                Assert.AreEqual("21000080" + "33000000", await ReceiveCastAsync(server));
                await FinishAsync(server);

                // The one this server never answers.
                Assert.AreEqual("50000070" + "1B000000", await ReceiveCastAsync(server));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                CollectionAssert.AreEqual(new[]
                {
                    "false\tThe character isn't in magic mode.",
                    "true",
                    "true",
                    "true",
                    "true",
                    "false\tYourSpellFizzled",
                    "false\tYouDontHaveEnoughManaToCast",
                    "true",
                    "false\tYou must select a suitable target before casting this spell",
                    "false\tYou cannot cast this spell upon yourself",
                    "false\tnothing carried or nearby is called 'Drudge'",
                    "false\tThe character doesn't know Flame Bolt II.",
                    "false\tno spell is called 'Flaming Boot'",
                    "false\ttimed out",
                }, printed.Take(14).ToArray(), string.Join("\n", printed));

                StringAssert.Contains(printed[14], "a spell's name or number expected");
                StringAssert.Contains(printed[15], "timeout as a number of seconds expected");

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ACreature_IsSelectedBeforeTheFirstCastOnIt()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await EnterAsync(server, client);

                var script = Start(client, new NamedLog(), @"
                    command_delay(0)
                    combat.mode('magic')
                    cast('Flame Bolt I', 'Olthoi Soldier')
                    cast('Flame Bolt I', 'Olthoi Soldier')
                    cast('Impenetrability I', 'Shield')");

                await server.ReceiveActionAsync(GameActionType.ChangeCombatMode).WaitAsync(timeout);

                Assert.AreEqual(GameActionType.QueryHealth, await ReceiveUntilCastAsync(server));
                await FinishAsync(server);

                // Neither a creature that is selected already nor an item.
                Assert.IsNull(await ReceiveUntilCastAsync(server));
                await FinishAsync(server);
                Assert.IsNull(await ReceiveUntilCastAsync(server));
                await FinishAsync(server);

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task TheCharacterStopsFirst_UnlessTheServerMovesIt()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await EnterAsync(server, client);
                Assert.IsNull(client.Combat.SetMode(CombatMode.Magic));
                await TestWorld.StandOnTheLandAsync(server, client);

                Assert.IsTrue(client.Motion.Start(MotionCommand.TurnRight));
                Assert.IsTrue(client.Motion.IsMoving);
                await server.ReceiveActionAsync(GameActionType.MoveToState).WaitAsync(timeout);

                // The movement state that says the character stands comes right before the cast.
                var casting = client.Spellcasting.CastAsync(StrengthSelf);
                Assert.AreEqual(GameActionType.MoveToState, await ReceiveUntilCastAsync(server));
                Assert.IsFalse(client.Motion.IsMoving);
                await FinishAsync(server);
                Assert.IsTrue((await casting.WaitAsync(timeout)).Succeeded);

                // The server has the character gesture, as it does for every cast, and until the player moves again the client leaves it to it.
                await server.SendAsync(TestMessages.Motion(Character, instance: 100, movement: 5, serverControl: 5, stance: 0x49, forwardCommand: 3), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Player.Motion?.CurrentStyle == MotionStance.Magic, "the server's motion");

                casting = client.Spellcasting.CastAsync(StrengthSelf);
                Assert.IsNull(await ReceiveUntilCastAsync(server));
                await FinishAsync(server);
                Assert.IsTrue((await casting.WaitAsync(timeout)).Succeeded);

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// The server answers that the character is too busy at once, ahead of its answer to what the character is busy with.
        /// </summary>
        [TestMethod]
        [DataRow(true, DisplayName = "Too busy as in the captures")]
        [DataRow(false, DisplayName = "Too busy as ACE says it")]
        public async Task TooBusy_IsTheAnswerToTheLastRequest(bool isReportedFirst)
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await EnterAsync(server, client);
                Assert.IsNull(client.Combat.SetMode(CombatMode.Magic));

                var first = client.Spellcasting.CastAsync(StrengthSelf);
                await ReceiveCastAsync(server);
                var second = client.Spellcasting.CastAsync(FlameBolt, Olthoi);
                await ReceiveCastAsync(server);

                if (isReportedFirst)
                    await ReportAsync(server, WeenieError.YoureTooBusy);

                await FinishAsync(server, isReportedFirst ? WeenieError.None : WeenieError.YoureTooBusy);
                Assert.AreEqual(new UseResult(true, WeenieError.YoureTooBusy, null) { Reported = isReportedFirst }, (await second.WaitAsync(timeout)).Answer);
                Assert.IsFalse(first.IsCompleted);

                // The same for something used in the middle of a cast.
                var use = client.ItemUse.UseAsync(Gem);
                await server.ReceiveActionAsync(GameActionType.Use).WaitAsync(timeout);
                if (isReportedFirst)
                    await ReportAsync(server, WeenieError.YoureTooBusy);

                await FinishAsync(server, isReportedFirst ? WeenieError.None : WeenieError.YoureTooBusy);
                Assert.AreEqual(new UseResult(true, WeenieError.YoureTooBusy, null) { Reported = isReportedFirst }, await use.WaitAsync(timeout));

                await FinishAsync(server);
                Assert.AreEqual(new UseResult(true, WeenieError.None, null), (await first.WaitAsync(timeout)).Answer);

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// A character without the skill for the magic of an item is told so just before an answer without an error, in the captures and by ACE.
        /// </summary>
        [TestMethod]
        public async Task AUse_IsRefused_WhenTheCharacterCannotUseTheMagicOfTheItem()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await EnterAsync(server, client);

                var use = client.ItemUse.UseAsync(Gem);
                await server.ReceiveActionAsync(GameActionType.Use).WaitAsync(timeout);
                await ReportAsync(server, WeenieErrorWithString.Your_IsTooLowToUseItemMagic, "Arcane Lore");
                await FinishAsync(server);
                Assert.AreEqual(new UseResult(true, (WeenieError)WeenieErrorWithString.Your_IsTooLowToUseItemMagic, null) { Reported = true }, await use.WaitAsync(timeout));

                // An error about something else isn't the answer to the use.
                use = client.ItemUse.UseAsync(Gem);
                await server.ReceiveActionAsync(GameActionType.Use).WaitAsync(timeout);
                await ReportAsync(server, WeenieErrorWithString.LockedFellowshipCannotRecruit_, "Bob");
                await FinishAsync(server);
                Assert.IsTrue((await use.WaitAsync(timeout)).Succeeded);

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// The spell that is in a wand is cast by using the wand, and the server answers it as it does a cast.
        /// It takes no dat files.
        /// </summary>
        [TestMethod]
        public async Task AScript_CastsTheSpellInTheWand()
        {
            const uint Stein = 0x80000030;
            const uint Orb = 0x80000031;

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                // As in the captures: a stein that works on whoever holds it, and an orb for creatures from afar.
                await server.SendAsync(TestMessages.ItemCreate(Stein, "Casting Stein", Character, type: ItemType.Caster, usable: (Usable)0xA0004, targetType: ItemType.Creature,
                    spellId: 1679), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(Orb, "Orb", Character, type: ItemType.Caster, usable: Usable.SourceWieldedTargetRemoteNeverWalk,
                    targetType: ItemType.Creature, spellId: 71), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Orb), "the stein and the orb");

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(cast_wand())
                    combat.mode('magic')
                    print(cast_wand())
                    print(inventory.find('Casting Stein').spell, inventory.find('Wand').spell)
                    print(use('Casting Stein', character.id()))
                    chat.say('the stein')
                    while inventory.find('Casting Stein').slot ~= 'Held' do sleep(0.02) end
                    print(cast_wand())
                    print(cast_wand(character.id()))
                    print(cast_wand('Olthoi Soldier'))
                    chat.say('the orb')
                    while inventory.find('Orb').slot ~= 'Held' do sleep(0.02) end
                    print(cast_wand())
                    print(cast_wand('Drudge'))
                    print(cast_wand('Shield'))
                    print(cast_wand('Olthoi Soldier'))
                    print(use('Orb', 'Olthoi Soldier'))
                    print(cast_wand('Olthoi Soldier', { timeout = 0.3 }))");

                await server.ReceiveActionAsync(GameActionType.Talk).WaitAsync(timeout);
                await SwapAsync(server, Wand, Stein);

                // Without a target it is for the character itself.
                Assert.AreEqual("30000080" + "01000050", await ReceiveCastAsync(server, GameActionType.UseWithTarget));
                await FinishAsync(server);

                Assert.AreEqual("30000080" + "01000050", await ReceiveCastAsync(server, GameActionType.UseWithTarget));
                await ReportAsync(server, WeenieError.YourSpellFizzled);
                await FinishAsync(server);

                await server.ReceiveActionAsync(GameActionType.Talk).WaitAsync(timeout);
                await SwapAsync(server, Stein, Orb);

                Assert.AreEqual("31000080" + "50000070", await ReceiveCastAsync(server, GameActionType.UseWithTarget));
                await ReportAsync(server, WeenieError.YourSpellCannotBeCastInside);
                await FinishAsync(server);

                // The one this server never answers.
                await ReceiveCastAsync(server, GameActionType.UseWithTarget);

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                CollectionAssert.AreEqual(new[]
                {
                    "false\tThe character isn't in magic mode.",
                    "false\tThe character holds nothing that has a spell in it.",
                    "1679\tnil",
                    "false\tThe retail client puts the Casting Stein on when it is used: equip it instead.",
                    "true",
                    "false\tYourSpellFizzled",
                    "false\tYou can't use the Casting Stein on what you don't own",
                    "false\tSelect your target before using the Orb",
                    "false\tnothing carried or nearby is called 'Drudge'",
                    "false\tCannot use the Orb with the Shield",
                    "false\tYourSpellCannotBeCastInside",
                    "false\tThe retail client puts the Orb in the pack when it is used: move it there instead.",
                    "false\ttimed out",
                }, Printed(log), string.Join("\n", log.Entries));

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// Puts what the character holds in its pack, and something else in its hand.
        /// </summary>
        private async Task SwapAsync(ScriptedServer server, uint held, uint item)
        {
            await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, held, Character));
            await server.SendAsync(TestMessages.ItemWielded(Character, stamp++, item, EquipMask.Held));
        }

        [TestMethod]
        public async Task WithoutTheDatFiles_NothingIsCast()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, "print(cast('Strength Self I')) print(cast(2))");
                await script.Completion.WaitAsync(timeout);

                CollectionAssert.AreEqual(new[]
                {
                    "false\tThe client has no dat files, and so doesn't know the spells.",
                    "false\tThe client has no dat files, and so doesn't know the spells.",
                }, Printed(log));

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// Enters the world with a wand in hand, what four spells need in the pack, a shield and a gem, and a creature nearby.
        /// </summary>
        private async Task EnterAsync(ScriptedServer server, GameClient client)
        {
            await TestWorld.EnterAsync(server, client);

            foreach (var spell in new[] { StrengthSelf, FlameBolt, Impenetrability, HaloOfFrost })
            {
                await SendEventAsync(server, GameEventType.MagicUpdateSpell, writer => writer.Write(spell));
            }

            await server.SendAsync(TestMessages.ItemCreate(Wand, "Wand", 0, Character, EquipMask.Held, type: ItemType.Caster), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Gem, "Gem", Character, type: ItemType.Gem, usable: Usable.Contained), GameMessageGroup.SmartboxQueue);

            // The foci of creature, item and war magic, then a lead and a diamond scarab and a prismatic taper.
            var id = 0x80000100u;
            foreach (var classId in new uint[] { 15268, 15269, 15271, 691, 7299, 20631 })
                await server.SendAsync(TestMessages.ItemCreate(id++, $"Class {classId}", Character, classId: classId), GameMessageGroup.SmartboxQueue);

            var sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1);
            await server.SendAsync(TestMessages.ObjectCreate(Shield, 0, default, default, sequences, "Shield", ItemType.Armor, ObjectDescriptionFlag.Attackable), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, Shield, Character));
            await server.SendAsync(TestMessages.ObjectCreate(Olthoi, TestWorld.Here, new Vector3(3, 1, 1), Quaternion.Identity, sequences, "Olthoi Soldier", ItemType.Creature,
                ObjectDescriptionFlag.Attackable), GameMessageGroup.SmartboxQueue);

            await WorldScript.WaitForAsync(() => client.Objects.Contains(Olthoi) && client.Character.KnowsSpell(HaloOfFrost) &&
                client.Objects.TryGet(Shield, out var shield) && shield.ContainerId == Character, "the items, the spells and the creature");
        }

        private static async Task<string> ReceiveCastAsync(ScriptedServer server, GameActionType action = GameActionType.CastTargetedSpell)
        {
            return TestWorld.Arguments(await server.ReceiveActionAsync(action).WaitAsync(timeout));
        }

        /// <summary>
        /// Receives the next cast, and returns the action right before it, or null if the cast came alone.
        /// The reports of the character's place don't count, as they go out by the clock.
        /// </summary>
        private static Task<GameActionType?> ReceiveUntilCastAsync(ScriptedServer server)
        {
            // One limit for all of it: the reports alone would keep a limit for each message from ever passing.
            return ReceiveAsync().WaitAsync(timeout);

            async Task<GameActionType?> ReceiveAsync()
            {
                GameActionType? before = null;

                while (true)
                {
                    var message = await server.ReceiveAsync();
                    if (message.Data.Length < 12 || BitConverter.ToUInt32(message.Data, 0) != (uint)GameMessageOpcode.GameAction)
                        continue;

                    var action = (GameActionType)BitConverter.ToUInt32(message.Data, 8);
                    if (action == GameActionType.CastTargetedSpell)
                        return before;

                    if (action != GameActionType.AutonomousPosition)
                        before = action;
                }
            }
        }

        private Task ReportAsync(ScriptedServer server, WeenieError error)
        {
            return SendEventAsync(server, GameEventType.WeenieError, writer => writer.Write((uint)error));
        }

        private Task ReportAsync(ScriptedServer server, WeenieErrorWithString error, string text)
        {
            return SendEventAsync(server, GameEventType.WeenieErrorWithString, writer =>
            {
                writer.Write((uint)error);
                writer.WriteString16L(text);
            });
        }

        private Task FinishAsync(ScriptedServer server, WeenieError error = WeenieError.None)
        {
            return SendEventAsync(server, GameEventType.UseDone, writer => writer.Write((uint)error));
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
            var path = Path.Combine(directory, "cast.lua");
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
