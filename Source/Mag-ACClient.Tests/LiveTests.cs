using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Client;
using ACE.Networking.Common.Messages.Structures;
using Mag_ACClient.Core;
using Mag_ACClient.Core.Creation;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;
using Mag_ACClient.Ui;

namespace Mag_ACClient.Tests
{
    /// <summary>
    /// The graphical client's screens against a real server: it makes a character and then deletes that same character.
    /// It runs only when told where: MAG_ACCLIENT_LIVE_SERVER is the server as host:port, and MAG_ACCLIENT_LIVE_ACCOUNTS a file of accounts in the
    /// CLI's format. MAG_ACCLIENT_LIVE_ACCOUNT_LINE picks the account by its place among the file's account lines, from 0, which is the default.
    /// A deleted character holds its slot for a while, so a second run soon after may need another account.
    /// It never deletes a character that was on the account when it logged in: the test stops if the cursor is on any but the one it made.
    /// </summary>
    [TestClass]
    public class LiveTests
    {
        private static readonly TimeSpan patience = TimeSpan.FromSeconds(40);

        [TestMethod]
        public async Task TheScreens_MakeACharacter_AndDeleteIt()
        {
            var server = Environment.GetEnvironmentVariable("MAG_ACCLIENT_LIVE_SERVER");
            var accounts = Environment.GetEnvironmentVariable("MAG_ACCLIENT_LIVE_ACCOUNTS");

            if (string.IsNullOrEmpty(server) || string.IsNullOrEmpty(accounts))
                Assert.Inconclusive("MAG_ACCLIENT_LIVE_SERVER and MAG_ACCLIENT_LIVE_ACCOUNTS aren't set.");

            var physics = DatFiles.Physics;
            var host = server.Split(':')[0];
            var port = int.Parse(server.Split(':')[1]);
            var line = int.TryParse(Environment.GetEnvironmentVariable("MAG_ACCLIENT_LIVE_ACCOUNT_LINE"), out var chosen) ? chosen : 0;
            var fields = File.ReadLines(accounts).Select(text => text.Trim()).Where(text => text.Length > 0 && text[0] != '#').ElementAt(line).Split(',');

            var app = new ClientApp(new ClientAppOptions
            {
                Host = host,
                Port = port,
                Account = fields[0],
                Physics = physics,
                CreateClientOptions = () => new GameClientOptions
                {
                    Session = new ClientSessionOptions { Connection = new ClientConnectionOptions { Host = host, Port = port, Account = fields[0], Password = fields[1] } },
                },
            }, new UiContext(new FontSet()));

            app.Connect();
            var screen = new ScreenDriver(app);

            try
            {
                await screen.WaitForAsync("Characters", patience);

                var before = app.Characters.Characters.ToList();
                Console.WriteLine($"{fields[0]}: {before.Count} of {app.Characters.SlotCount} slots used: {Describe(before)}");

                if (before.Count >= app.Characters.SlotCount)
                    Assert.Inconclusive("The account has no free slot.");

                // A name that nothing else has: letters only, as a name must be.
                var random = new Random();
                var name = "Guitest " + new string(Enumerable.Range(0, 7).Select(_ => (char)('a' + random.Next(26))).ToArray());
                var expected = CharacterName.Format(name);

                screen.Click("New character");
                screen.Click("3   Profession");
                screen.Click(CharacterCreator.From(physics).Templates[1]);
                screen.Click("6   Name and review");
                screen.Type(name);
                screen.Click("Create");
                await screen.WaitForAsync(expected + " was created.", patience);

                var made = app.Characters.Characters.Where(character => before.All(old => old.Id != character.Id)).ToList();
                Console.WriteLine($"After creating: {Describe(app.Characters.Characters)}");

                Assert.AreEqual(1, made.Count, "Exactly one character is new.");
                Assert.AreEqual(expected, made[0].Name);
                Assert.AreEqual(made[0].Id, app.SelectedCharacterId, "The cursor is on the new character.");

                // Only the character that was just made is ever deleted.
                screen.Click(expected);
                Assert.AreEqual(made[0].Id, app.SelectedCharacterId, "The cursor is on the new character.");
                Assert.IsTrue(before.All(old => old.Id != app.SelectedCharacterId));

                screen.Click("Delete");
                Assert.IsTrue(screen.Shows($"Delete {expected}?"), screen.Text);
                screen.Type(expected);
                screen.Click("Delete character");
                await screen.WaitForAsync(expected + " was deleted.", patience);

                var after = app.Characters.Characters.ToList();
                Console.WriteLine($"After deleting: {Describe(after)}");

                // The characters that were there are all still there, and none of them is marked for deletion that wasn't.
                foreach (var old in before)
                {
                    var now = after.Where(character => character.Id == old.Id).ToList();
                    Assert.AreEqual(1, now.Count, $"{old.Name} is still on the account.");
                    Assert.AreEqual(old.SecondsGreyedOut != 0, now[0].SecondsGreyedOut != 0, $"{old.Name} is as it was.");
                }

                // The new one is gone, or waits to be.
                Assert.IsTrue(after.All(character => character.Id != made[0].Id || character.SecondsGreyedOut != 0), "The new character is deleted.");
            }
            finally
            {
                await app.DisposeAsync();
            }
        }

        private static string Describe(IEnumerable<CharacterIdentity> characters)
        {
            return string.Join(", ", characters.Select(character => $"{character.Name} ({character.Id:X8}{(character.SecondsGreyedOut != 0 ? ", deleted" : "")})"));
        }
    }
}
