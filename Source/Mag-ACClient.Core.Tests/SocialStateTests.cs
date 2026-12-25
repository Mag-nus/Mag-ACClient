using System;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    [TestClass]
    public class SocialStateTests
    {
        private const uint Character = TestWorld.Character;
        private static readonly TimeSpan Timeout = TestWorld.Timeout;

        [TestMethod]
        public async Task FellowshipEventsAndActions_TrackMembersAndSendWirePayloads()
        {
            using var server = new ScriptedServer();
            var client = TestWorld.NewClient(server);
            await TestWorld.EnterAsync(server, client);

            uint stamp = 2;
            var selfFellow = new Fellow(Character, 100, 0, 50, 200, 300, 150, 190, 290, 140, 1, "Aldric");
            var allyFellow = new Fellow(0x50000002u, 200, 0, 60, 250, 350, 200, 240, 340, 180, 0, "Bryn");
            await SendEventAsync(server, stamp++, new GameEventFellowshipFullUpdate(
                new[] { selfFellow, allyFellow },
                "Holtburg Runners",
                Character,
                ShareExperience: true,
                EvenShare: true,
                IsOpen: false,
                IsLocked: false,
                Array.Empty<DepartedFellow>(),
                Array.Empty<FellowshipLock>()));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);

            var snap = client.Social.GetFellowship();
            Assert.IsTrue(snap.InFellowship);
            Assert.AreEqual("Holtburg Runners", snap.Name);
            Assert.AreEqual(Character, snap.LeaderId);
            Assert.AreEqual(2, snap.Fellows.Length);

            var vitalsUpdate = allyFellow with { Health = 120, Stamina = 150, Mana = 90 };
            await SendEventAsync(server, stamp++, new GameEventFellowshipUpdateFellow(vitalsUpdate, FellowUpdateType.Vitals));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);

            snap = client.Social.GetFellowship();
            var bryn = Array.Find(snap.Fellows, f => f.CharacterId == 0x50000002u);
            Assert.AreEqual(120u, bryn.Health);
            Assert.AreEqual(60u, bryn.Level);

            await SendEventAsync(server, stamp++, new GameEventFellowshipDismiss(0x50000002u));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);
            Assert.AreEqual(1, client.Social.GetFellowship().Fellows.Length);

            await SendEventAsync(server, stamp++, new GameEventFellowshipDisband());
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);
            Assert.IsFalse(client.Social.GetFellowship().InFellowship);

            client.CreateFellowship("Test Fellow", true);
            var createAct = await server.ReceiveActionAsync(GameActionType.FellowshipCreate).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(createAct, out GameActionFellowshipCreate createMsg));
            Assert.AreEqual("Test Fellow", createMsg.Name);
            Assert.IsTrue(createMsg.ShareXp);

            client.RecruitFellow(0x50000002u);
            var recruitAct = await server.ReceiveActionAsync(GameActionType.FellowshipRecruit).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(recruitAct, out GameActionFellowshipRecruit recruitMsg));
            Assert.AreEqual(0x50000002u, recruitMsg.PlayerId);

            client.SetFellowshipOpen(true);
            var openAct = await server.ReceiveActionAsync(GameActionType.FellowshipChangeOpenness).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(openAct, out GameActionFellowshipChangeOpenness openMsg));
            Assert.IsTrue(openMsg.Open);

            client.SetFellowshipPanelOpen(true);
            var reqAct = await server.ReceiveActionAsync(GameActionType.FellowshipUpdateRequest).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(reqAct, out GameActionFellowshipUpdateRequest reqMsg));
            Assert.IsTrue(reqMsg.PanelOpen);
        }

        [TestMethod]
        public async Task QuittingTheFellowship_LeavesTheCharacterInNone()
        {
            using var server = new ScriptedServer();
            var client = TestWorld.NewClient(server);
            await TestWorld.EnterAsync(server, client);

            uint stamp = 2;
            var selfFellow = new Fellow(Character, 100, 0, 50, 200, 300, 150, 190, 290, 140, 1, "Aldric");
            var allyFellow = new Fellow(0x50000002u, 200, 0, 60, 250, 350, 200, 240, 340, 180, 0, "Bryn");
            await SendEventAsync(server, stamp++, new GameEventFellowshipFullUpdate(
                new[] { selfFellow, allyFellow },
                "Holtburg Runners",
                Character,
                ShareExperience: true,
                EvenShare: true,
                IsOpen: false,
                IsLocked: false,
                Array.Empty<DepartedFellow>(),
                Array.Empty<FellowshipLock>()));
            await SendEventAsync(server, stamp++, new GameEventFellowshipQuit(Character));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);

            Assert.IsFalse(client.Social.GetFellowship().InFellowship);
        }

        [TestMethod]
        public async Task AllegianceFriendsAndSquelch_TrackStateAndSendActions()
        {
            using var server = new ScriptedServer();
            var client = TestWorld.NewClient(server);
            await TestWorld.EnterAsync(server, client);

            uint stamp = 2;
            var monarch = new AllegianceData(0x50000010u, 0, 0, AllegianceIndex.LoggedIn, Gender.Male, HeritageGroup.Aluvian, 9, 275u, 100, 100, 0, null, "King Arthur");
            var selfRec = new AllegianceRecord(0x50000010u, new AllegianceData(Character, 0, 5000, AllegianceIndex.LoggedIn, Gender.Male, HeritageGroup.Aluvian, 3, 50u, 50, 50, 0, null, "Aldric"));
            var vassalRec = new AllegianceRecord(Character, new AllegianceData(0x50000020u, 0, 1200, AllegianceIndex.Undefined, Gender.Female, HeritageGroup.Sho, 1, 25u, 20, 20, 0, null, "Sora"));
            var profile = new AllegianceProfile(10, 1, new AllegianceHierarchy
            {
                Officers = Array.Empty<AllegianceOfficer>(),
                OfficerTitles = Array.Empty<string>(),
                Motd = "Welcome",
                MotdSetBy = "King Arthur",
                AllegianceName = "Order of Holtburg",
                Monarch = monarch,
                Records = new[] { selfRec, vassalRec }
            });
            await SendEventAsync(server, stamp++, new GameEventAllegianceUpdate(3u, profile));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);

            Assert.AreEqual(3u, client.Social.GetAllegiance().Rank);
            Assert.IsTrue(client.Social.TryGetAllegianceMemberName(0x50000020u, out var vassalName));
            Assert.AreEqual("Sora", vassalName);

            await SendEventAsync(server, stamp++, new GameEventAllegianceLoginNotification(0x50000020u, true));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);
            var updatedVassal = client.Social.GetAllegiance().Profile!.Value.Hierarchy.Records[1].Data;
            Assert.IsTrue(updatedVassal.Flags.HasFlag(AllegianceIndex.LoggedIn));

            var f1 = new FriendData(0x50000030u, true, false, "Kael", Array.Empty<uint>(), Array.Empty<uint>());
            await SendEventAsync(server, stamp++, new GameEventFriendsListUpdate(new[] { f1 }, FriendsUpdateType.FullList));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);
            Assert.AreEqual(1, client.Social.GetFriends().Length);
            Assert.AreEqual("Kael", client.Social.GetFriends()[0].Name);

            await SendEventAsync(server, stamp++, new GameEventFriendsListUpdate(new[] { f1 with { IsOnline = false } }, FriendsUpdateType.FriendStatusChanged));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);
            Assert.IsFalse(client.Social.GetFriends()[0].IsOnline);

            var sqChar = new SquelchedCharacter(0x50000040u, new SquelchInfo(new[] { 1u }, "Spammer", false));
            await SendEventAsync(server, stamp++, new GameEventSetSquelchDB(new SquelchList(Array.Empty<SquelchedAccount>(), new[] { sqChar }, new SquelchInfo(Array.Empty<uint>(), string.Empty, false))));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);
            Assert.AreEqual(1, client.Social.GetSquelchedCharacters().Length);
            Assert.AreEqual("Spammer", client.Social.GetSquelchedCharacters()[0].Info.Name);

            client.AddFriend("Lyra");
            var addFriendAct = await server.ReceiveActionAsync(GameActionType.AddFriend).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(addFriendAct, out GameActionAddFriend addFriendMsg));
            Assert.AreEqual("Lyra", addFriendMsg.FriendName);

            client.SetAccountSquelch(true, "Troll");
            var sqAct = await server.ReceiveActionAsync(GameActionType.ModifyAccountSquelch).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(sqAct, out GameActionModifyAccountSquelch sqMsg));
            Assert.IsTrue(sqMsg.Squelch);
            Assert.AreEqual("Troll", sqMsg.PlayerName);
        }

        private static Task SendEventAsync<T>(ScriptedServer server, uint stamp, T ev) where T : struct, IGameEvent<T> =>
            server.SendAsync(TestMessages.CharacterEvent(Character, stamp, T.EventType, w =>
            {
                var buf = new byte[4096];
                var mw = new MessageWriter(buf);
                ev.Write(ref mw);
                w.Write(buf, 0, mw.Length);
            }));

        private static bool TryReadAction<T>(ReceivedMessage message, out T action) where T : struct, IGameAction<T>
        {
            var reader = new MessageReader(message.Data.AsSpan(12));
            return T.TryRead(ref reader, out action);
        }
    }
}
