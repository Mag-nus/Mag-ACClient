using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Crafting and tinkering, against the network tests' scripted server.
    /// The server's messages come in the retail captures' order and in ACE's, with the wordings of the captures.
    /// </summary>
    [TestClass]
    public class CraftingTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Salvage = 0x80000020;
        private const uint Helm = 0x80000021;
        private const uint Heads = 0x80000022;
        private const uint Shafts = 0x80000023;

        private const string Used = "20000080" + "21000080";
        private const string Applied = "First successfully applies the Steel Salvage (100) (workmanship 7.00) to the Iron Helm.";
        private const string Spoiled = "First fails to apply the Steel Salvage (100) (workmanship 7.00) to the Iron Helm. The target is destroyed.";

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        private string directory;
        private uint stamp;

        [TestInitialize]
        public void MakeADirectory()
        {
            directory = Path.Combine(Path.GetTempPath(), "Mag-ACClient.Core.Tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            stamp = 1;
        }

        [TestCleanup]
        public void RemoveTheDirectory()
        {
            Directory.Delete(directory, true);
        }

        [TestMethod]
        public async Task AScript_CraftsInRetailsOrder()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    on('confirmation', function(question) print('asked', question.text) return false end)
                    print(craft('Steel Salvage', 'Iron Helm'))
                    print(craft('Steel Salvage', 'Iron Helm'))
                    print(craft('Steel Salvage', 'Iron Helm', { chance = 30 }))
                    print(craft('Arrowheads', 'Arrowshafts'))
                    print(craft('Arrowheads', 'Arrowshafts', { chance = 90 }))
                    print(craft('Arrowheads', 'Arrowshafts'))
                    print(craft('Arrowheads', 'Arrowshafts'))");

                // A tinker: the server says what came of it after its answer. Somebody else tinkers nearby.
                await ReceiveUseAsync(server, Used);
                await AskAsync(server, 0x10, 100);
                await AssertAnsweredAsync(server, 0x10, true);
                await SayAsync(server, ChatMessageType.Craft, "Bob fails to apply the Gold Salvage (100) (workmanship 6.00) to the Bow. The target is destroyed.");
                await UseDoneAsync(server);
                await SayAsync(server, ChatMessageType.Craft, Applied);

                // One that isn't likely enough.
                await ReceiveUseAsync(server, Used);
                await AskAsync(server, 0x11, 38, " 5 percent is due to your augmentation.");
                await AssertAnsweredAsync(server, 0x11, false);
                await SendErrorAsync(server, WeenieError.YouChickenOut);
                await UseDoneAsync(server, WeenieError.YouChickenOut);

                // The same, for a script that takes the risk.
                await ReceiveUseAsync(server, Used);
                await AskAsync(server, 0x12, 38, " 5 percent is due to your augmentation.");
                await AssertAnsweredAsync(server, 0x12, true);
                await UseDoneAsync(server);
                await SayAsync(server, ChatMessageType.Craft, Spoiled);

                // Recipes: the server says what came of one before its answer. The last of these has no chance, and so no question.
                await ReceiveUseAsync(server);
                await AskAsync(server, 0x13, 100);
                await AssertAnsweredAsync(server, 0x13, true);
                await SayAsync(server, ChatMessageType.Broadcast, "You make a big bundle of deadly fire arrows.");
                await UseDoneAsync(server);

                await ReceiveUseAsync(server);
                await SayAsync(server, ChatMessageType.Broadcast, "Bob may now loot your kills.");
                await AskAsync(server, 0x14, 96);
                await AssertAnsweredAsync(server, 0x14, true);
                await SayAsync(server, ChatMessageType.Broadcast, "You fail to make the arrows.");
                await UseDoneAsync(server);

                await ReceiveUseAsync(server);
                await AskAsync(server, 0x15, 100);
                await AssertAnsweredAsync(server, 0x15, true);
                await SendErrorAsync(server, WeenieError.YouAreTooEncumbered);
                await SendErrorAsync(server, WeenieError.CraftGeneralErrorUiMsg);
                await UseDoneAsync(server, WeenieError.CraftGeneralErrorUiMsg);

                await ReceiveUseAsync(server);
                await SayAsync(server, ChatMessageType.Broadcast, "You roasted the Barley!");
                await UseDoneAsync(server);

                // A script with a handler goes on by itself.
                await WorldScript.WaitForAsync(() => Printed(log).Length >= 7, "the crafts");

                // The handler has heard none of the questions.
                CollectionAssert.AreEqual(new[]
                {
                    $"true\t{Applied}\t100",
                    "false\tThe chance is only 38 percent\t38",
                    $"false\t{Spoiled}\t38",
                    "true\tYou make a big bundle of deadly fire arrows.\t100",
                    "false\tYou fail to make the arrows.\t96",
                    "false\tYouAreTooEncumbered\t100",
                    "true\tYou roasted the Barley!",
                }, Printed(log), string.Join(Environment.NewLine, Printed(log)));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_CraftsInAcesOrder()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(craft('Steel Salvage', 'Iron Helm'))
                    print(craft('Steel Salvage', 'Iron Helm'))
                    print(craft('Steel Salvage', 'Iron Helm', { chance = 98.5 }))
                    print(craft('Arrowheads', 'Arrowshafts'))
                    print(craft('Arrowheads', 'Arrowshafts'))
                    print(craft('Arrowheads', 'Arrowshafts'))
                    print(craft('Steel Salvage', 'Iron Helm', { timeout = 1 }))");

                // ACE answers the use as it asks, and has only the line when the craft is done.
                await ReceiveUseAsync(server, Used);
                await AskAsync(server, 0x10, 100);
                await SayAsync(server, ChatMessageType.Craft, "You have a 99.6 percent chance of using Steel Salvage on Iron Helm.");
                await UseDoneAsync(server);
                await AssertAnsweredAsync(server, 0x10, true);
                await SayAsync(server, ChatMessageType.Craft, Applied);

                // Its error for a no comes later too, and isn't the next craft's.
                await ReceiveUseAsync(server, Used);
                await AskAsync(server, 0x11, 99);
                await UseDoneAsync(server);
                await AssertAnsweredAsync(server, 0x11, false);
                await SendErrorAsync(server, WeenieError.YouChickenOut);

                await ReceiveUseAsync(server, Used);
                await AskAsync(server, 0x12, 99);
                await UseDoneAsync(server);
                await AssertAnsweredAsync(server, 0x12, true);
                await SayAsync(server, ChatMessageType.Craft, Spoiled);

                // A recipe with a line for what it uses up, one the server refuses with a line, and one that doesn't exist.
                await ReceiveUseAsync(server);
                await SayAsync(server, ChatMessageType.Craft, "The shafts are used up.");
                await SayAsync(server, ChatMessageType.Craft, "You make some arrows.");
                await UseDoneAsync(server);

                await ReceiveUseAsync(server);
                await SayAsync(server, ChatMessageType.Craft, "The shafts are too wet.");
                await UseDoneAsync(server, WeenieError.YouDoNotPassCraftingRequirements);

                await ReceiveUseAsync(server);
                await SayAsync(server, ChatMessageType.Craft, "The Arrowheads cannot be used on the Arrowshafts.");
                await UseDoneAsync(server);

                // The server says no more after the yes.
                await ReceiveUseAsync(server, Used);
                await AskAsync(server, 0x13, 100);
                await UseDoneAsync(server);
                await AssertAnsweredAsync(server, 0x13, true);

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                CollectionAssert.AreEqual(new[]
                {
                    $"true\t{Applied}\t100",
                    "false\tThe chance is only 99 percent\t99",
                    $"false\t{Spoiled}\t99",
                    "true\tThe shafts are used up. You make some arrows.",
                    "false\tThe shafts are too wet.",
                    "false\tThe Arrowheads cannot be used on the Arrowshafts.",
                    "false\ttimed out",
                }, Printed(log), string.Join(Environment.NewLine, Printed(log)));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_IsNotLetCraftBlindly()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client, CharacterOptions1.Default);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(craft('Steel Salvage', 'Iron Helm'))
                    print(craft('Steel Salvage', 'Gold Helm'))
                    print(pcall(craft, 'Steel Salvage', 'Iron Helm', { chance = 'any' }))
                    print(craft('Arrowshafts', 'Steel Salvage', { chance = 0 }))
                    print(craft('Steel Salvage', 'Iron Helm', { chance = 0 }))");

                // With the option off the server would craft at once. A character that isn't trained is told so, and that is all.
                await ReceiveUseAsync(server, Used);
                await SayAsync(server, ChatMessageType.Broadcast, "You are not trained in Armor Tinkering.");
                await UseDoneAsync(server);

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                Assert.AreEqual("false\tThe server doesn't say the chance, because the character's option UseCraftSuccessDialog is off", printed[0]);
                StringAssert.StartsWith(printed[1], "false\tnothing carried or nearby");
                StringAssert.Contains(printed[2], "chance as a number from 0 to 100");
                Assert.AreEqual("false\tThe Arrowshafts isn't used on a target.", printed[3]);
                Assert.AreEqual("false\tYou are not trained in Armor Tinkering.", printed[4]);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        [DataRow("You determine that you have a 100 percent chance to succeed.", 100)]
        [DataRow("You determine that you have a 38 percent chance to succeed. 5 percent is due to your augmentation.", 38)]
        [DataRow("You determine that you have a 38 percent chance to succeed.\n5 percent is due to your augmentation.", 38)]
        [DataRow("You determine that you have a 0 percent chance to succeed.", 0)]
        [DataRow("Do you want to?", null)]
        [DataRow(null, null)]
        public void TheChance_IsReadFromTheQuestion(string question, int? chance)
        {
            Assert.AreEqual(chance, CraftAttempt.ReadChance(question));
        }

        /// <summary>
        /// Enters the world with a bag of salvage, a helm, and what arrows are made of.
        /// </summary>
        private async Task EnterAsync(ScriptedServer server, GameClient client, CharacterOptions1 options = CharacterOptions1.Default | CharacterOptions1.UseCraftSuccessDialog)
        {
            await TestWorld.EnterAsync(server, client);
            await server.SendAsync(TestMessages.PlayerDescription(Character, ++stamp, options));
            await TestWorld.GiveRoomAsync(server, client);

            await server.SendAsync(TestMessages.ItemCreate(Salvage, "Steel Salvage", Character, type: ItemType.TinkeringMaterial,
                usable: Usable.SourceContainedTargetContained, targetType: ItemType.Vestements), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Helm, "Iron Helm", Character, type: ItemType.Armor, validLocations: EquipMask.HeadWear), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Heads, "Arrowheads", Character, type: ItemType.CraftFletchingBase,
                usable: Usable.SourceContainedTargetContained, targetType: ItemType.CraftFletchingBase), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Shafts, "Arrowshafts", Character, type: ItemType.CraftFletchingBase), GameMessageGroup.SmartboxQueue);
            await WorldScript.WaitForAsync(() => client.Objects.Contains(Shafts) && client.Character.HasOption(CharacterOptions1.UseCraftSuccessDialog)
                == options.HasFlag(CharacterOptions1.UseCraftSuccessDialog), "the items and the option");
        }

        private static async Task ReceiveUseAsync(ScriptedServer server, string expected = "22000080" + "23000080")
        {
            Assert.AreEqual(expected, TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.UseWithTarget).WaitAsync(timeout)));
        }

        private Task AskAsync(ScriptedServer server, uint contextId, int chance, string more = "")
        {
            return server.SendAsync(TestMessages.ConfirmationRequest(Character, ++stamp, ConfirmationType.CraftInteraction, contextId,
                $"You determine that you have a {chance} percent chance to succeed.{more}"));
        }

        private static async Task AssertAnsweredAsync(ScriptedServer server, uint contextId, bool accepted)
        {
            Assert.AreEqual($"05000000{contextId:X2}000000{(accepted ? "01" : "00")}000000",
                TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.ConfirmationResponse).WaitAsync(timeout)));
        }

        private static Task SayAsync(ScriptedServer server, ChatMessageType type, string text)
        {
            return server.SendAsync(RecordingSender.Write(new GameMessageServerMessage(text, type)));
        }

        private Task UseDoneAsync(ScriptedServer server, WeenieError error = WeenieError.None)
        {
            return server.SendAsync(TestMessages.CharacterEvent(Character, ++stamp, GameEventType.UseDone, writer => writer.Write((uint)error)));
        }

        private Task SendErrorAsync(ScriptedServer server, WeenieError error)
        {
            return server.SendAsync(TestMessages.CharacterEvent(Character, ++stamp, GameEventType.WeenieError, writer => writer.Write((uint)error)));
        }

        private static string[] Printed(NamedLog log)
        {
            return log.Entries.Where(entry => !entry.Contains(": Script ")).Select(entry => entry.Replace("[script] Information: ", string.Empty)).ToArray();
        }

        private Script Start(GameClient client, NamedLog log, string source)
        {
            var path = Path.Combine(directory, "craft.lua");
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
    }
}
