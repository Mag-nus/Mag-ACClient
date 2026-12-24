using System;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    [TestClass]
    public class RetailCharacterActionsTests
    {
        private const uint Character = TestWorld.Character;
        private static readonly TimeSpan Timeout = TestWorld.Timeout;

        [TestMethod]
        public async Task RaiseAndTrainActions_SendExactRetailWirePayloads()
        {
            using var server = new ScriptedServer();
            var client = TestWorld.NewClient(server);
            await TestWorld.EnterAsync(server, client);

            client.RaiseAttribute(PropertyAttribute.Strength, 1000u);
            var attrAct = await server.ReceiveActionAsync(GameActionType.RaiseAttribute).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(attrAct, out GameActionRaiseAttribute attrMsg));
            Assert.AreEqual(PropertyAttribute.Strength, attrMsg.Attribute);
            Assert.AreEqual(1000u, attrMsg.Experience);

            client.RaiseVital(PropertyAttribute2nd.MaxHealth, 2500u);
            var vitalAct = await server.ReceiveActionAsync(GameActionType.RaiseVital).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(vitalAct, out GameActionRaiseVital vitalMsg));
            Assert.AreEqual(PropertyAttribute2nd.MaxHealth, vitalMsg.Vital);
            Assert.AreEqual(2500u, vitalMsg.Experience);

            client.RaiseSkill(Skill.MissileWeapons, 5000u);
            var skillAct = await server.ReceiveActionAsync(GameActionType.RaiseSkill).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(skillAct, out GameActionRaiseSkill skillMsg));
            Assert.AreEqual(Skill.MissileWeapons, skillMsg.Skill);
            Assert.AreEqual(5000u, skillMsg.Experience);

            client.TrainSkill(Skill.MeleeDefense, 10);
            var trainAct = await server.ReceiveActionAsync(GameActionType.TrainSkill).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(trainAct, out GameActionTrainSkill trainMsg));
            Assert.AreEqual(Skill.MeleeDefense, trainMsg.Skill);
            Assert.AreEqual(10, trainMsg.Credits);
        }

        [TestMethod]
        public async Task CharacterTitles_TrackInitialListUpdatesAndSetDisplayTitle()
        {
            using var server = new ScriptedServer();
            var client = TestWorld.NewClient(server);
            await TestWorld.EnterAsync(server, client);

            uint stamp = 2;
            await server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, GameEventType.CharacterTitle, w =>
            {
                w.Write(1u);  // Version
                w.Write(42u); // DisplayTitle
                w.Write(2u);  // Count
                w.Write(42u);
                w.Write(99u);
            }));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);

            Assert.AreEqual(42u, client.Character.DisplayTitle);
            CollectionAssert.AreEquivalent(new[] { 42u, 99u }, client.Character.GetTitles());

            await server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, GameEventType.UpdateTitle, w =>
            {
                w.Write(123u); // TitleId
                w.Write(1u);   // SetAsDisplayTitle = true
            }));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);

            Assert.AreEqual(123u, client.Character.DisplayTitle);
            CollectionAssert.AreEquivalent(new[] { 42u, 99u, 123u }, client.Character.GetTitles());

            client.SetDisplayTitle(99u);
            var titleAct = await server.ReceiveActionAsync(GameActionType.TitleSet).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(titleAct, out GameActionTitleSet titleMsg));
            Assert.AreEqual(99u, titleMsg.TitleId);
            // The title is shown once the server answers.
            Assert.AreEqual(123u, client.Character.DisplayTitle);

            await server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, GameEventType.UpdateTitle, w =>
            {
                w.Write(99u);
                w.Write(1u);
            }));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);
            Assert.AreEqual(99u, client.Character.DisplayTitle);
        }

        private static bool TryReadAction<T>(ReceivedMessage message, out T action) where T : struct, IGameAction<T>
        {
            var reader = new MessageReader(message.Data.AsSpan(12));
            return T.TryRead(ref reader, out action);
        }

        [TestMethod]
        public async Task CharacterOptions_SomeAreSentAtOnceAndTheRestWhenSaved()
        {
            using var server = new ScriptedServer();
            var client = TestWorld.NewClient(server);
            await TestWorld.EnterAsync(server, client);

            // Turning one of the two fellowship options on turns the other off, and each is sent at once.
            client.SetCharacterOption(CharacterOption.IgnoreFellowshipRequests, false);
            client.SetCharacterOption(CharacterOption.AutomaticallyAcceptFellowshipRequests, true);
            client.SetCharacterOption(CharacterOption.IgnoreFellowshipRequests, true);
            Assert.IsTrue(client.Character.HasOption(CharacterOption.IgnoreFellowshipRequests));
            Assert.IsFalse(client.Character.HasOption(CharacterOption.AutomaticallyAcceptFellowshipRequests));
            var single = await server.ReceiveActionAsync(GameActionType.SetSingleCharacterOption).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(single, out GameActionSetSingleCharacterOption _));

            client.SetCharacterOption(CharacterOption.ShowCoordinatesByTheRadar, !client.Character.HasOption(CharacterOption.ShowCoordinatesByTheRadar));
            client.SaveChangedCharacterOptions();

            var act = await server.ReceiveActionAsync(GameActionType.SetCharacterOptions).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(act, out GameActionSetCharacterOptions msg));
            Assert.AreEqual(client.Character.Options1, msg.Options.Options1);
            Assert.AreEqual(client.Character.Options2, msg.Options.Options2);
            Assert.AreEqual(CharacterState.SpellBarCount, msg.Options.SpellBars.Count);
        }
    }
}
