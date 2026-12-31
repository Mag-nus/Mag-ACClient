using System;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// The character's own values: from its description, then from the server's updates, by the retail client's rules.
    /// </summary>
    [TestClass]
    public class CharacterStateTests
    {
        private const uint Player = 0x50000001;
        private const uint Other = 0x50000002;

        private const uint PrivateInt = 0x02CD;
        private const uint PublicInt = 0x02CE;
        private const uint PrivateInt64 = 0x02CF;
        private const uint PrivateBool = 0x02D1;
        private const uint PrivateFloat = 0x02D3;
        private const uint PrivateString = 0x02D5;
        private const uint PrivateInstanceId = 0x02D9;
        private const uint PrivateSkill = 0x02DD;
        private const uint PrivateSkillLevel = 0x02DF;
        private const uint PrivateSkillAdvancementClass = 0x02E1;
        private const uint PrivateAttribute = 0x02E3;
        private const uint PrivateAttributeLevel = 0x02E5;
        private const uint PrivateVital = 0x02E7;
        private const uint PrivateVitalLevel = 0x02E9;
        private const uint PrivateRemoveInt = 0x01D1;
        private const uint PrivateRemoveString = 0x01D7;

        private readonly CharacterState character = new CharacterState();

        [TestInitialize]
        public void EnterWorld()
        {
            character.Reset(Player);
        }

        [TestMethod]
        public void TheDescription_GivesTheFirstValues()
        {
            Assert.IsNull(character.Description);
            Assert.IsNull(character.Health);
            Assert.IsNull(character.GetInt(PropertyInt.Level));

            var before = character.Version;
            Describe();

            Assert.IsTrue(character.Version > before);
            Assert.IsNotNull(character.Description);
            Assert.AreEqual(126, character.GetInt(PropertyInt.Level));
            Assert.AreEqual(1000, character.GetInt(PropertyInt.CoinValue));
            Assert.AreEqual("Tester", character.GetString(PropertyString.Name));
            Assert.AreEqual(new AttributeState(5, 290, 500), character.GetAttribute(PropertyAttribute.Strength));
            Assert.AreEqual(new AttributeState(0, 100, 0), character.GetAttribute(PropertyAttribute.Endurance));
            Assert.IsNull(character.GetAttribute(PropertyAttribute.Self));
            Assert.AreEqual(new VitalState(12, 0, 700, 85), character.Health);
            Assert.IsNull(character.Mana);
            Assert.AreEqual(new SkillState(Skill.Run, 20, SkillAdvancementClass.Trained, 9000, 5, 0, 0), character.GetSkill(Skill.Run));
            Assert.AreEqual(1, character.GetSkills().Count);
            Assert.IsNull(character.GetInt(PropertyInt.Age));
            Assert.IsNull(character.GetString(PropertyString.Title));
        }

        [TestMethod]
        public void ADescriptionForAnotherCharacter_IsIgnored()
        {
            character.Process(Event(TestMessages.PlayerDescriptionWithValues(Other, 5, 10, 10, 0)));
            Assert.IsNull(character.Description);
        }

        [TestMethod]
        public void UpdatesBeforeTheDescription_AreIgnored()
        {
            Send(TestMessages.PrivateUpdate(PrivateInt, 1, (uint)PropertyInt.Level, writer => writer.Write(200)));
            Assert.IsNull(character.GetInt(PropertyInt.Level));

            Describe();
            Assert.AreEqual(126, character.GetInt(PropertyInt.Level));
        }

        [TestMethod]
        public void Properties_FollowTheirUpdates()
        {
            Describe();
            var before = character.Version;

            Send(TestMessages.PrivateUpdate(PrivateInt, 4, (uint)PropertyInt.Level, writer => writer.Write(127)));
            Send(TestMessages.PrivateUpdate(PrivateInt64, 0, (uint)PropertyInt64.TotalExperience, writer => writer.Write(0x422C2C157L)));
            Send(TestMessages.PrivateUpdate(PrivateBool, 0, (uint)PropertyBool.IsPsr, writer => writer.Write(1u)));
            Send(TestMessages.PrivateUpdate(PrivateFloat, 0, (uint)PropertyFloat.GlobalXpMod, writer => writer.Write(1.5)));
            Send(TestMessages.PrivateUpdate(PrivateInstanceId, 0, (uint)PropertyInstanceId.Patron, writer => writer.Write(Other)));
            Send(TestMessages.PrivateUpdate(PrivateString, 0, (uint)PropertyString.Title, writer =>
            {
                // A string is padded before and after.
                writer.Write(new byte[3]);
                writer.Write((ushort)4);
                writer.Write(new byte[] { 0x53, 0x69, 0x72, 0x65, 0, 0 });
            }));

            Assert.AreEqual(127, character.GetInt(PropertyInt.Level));
            Assert.AreEqual(0x422C2C157L, character.GetInt64(PropertyInt64.TotalExperience));
            Assert.AreEqual(true, character.GetBool(PropertyBool.IsPsr));
            Assert.AreEqual(1.5, character.GetFloat(PropertyFloat.GlobalXpMod));
            Assert.AreEqual(Other, character.GetInstanceId(PropertyInstanceId.Patron));
            Assert.AreEqual("Sire", character.GetString(PropertyString.Title));
            Assert.AreEqual(before + 6, character.Version);

            // The description itself stays as it came.
            Assert.AreEqual(126, character.Description.Value.Ints.Single(one => one.Property == PropertyInt.Level).Value);
        }

        [TestMethod]
        public void AnOlderUpdate_IsIgnored_PerProperty()
        {
            Describe();

            Send(TestMessages.PrivateUpdate(PrivateInt, 4, (uint)PropertyInt.Level, writer => writer.Write(127)));
            Send(TestMessages.PrivateUpdate(PrivateInt, 3, (uint)PropertyInt.Level, writer => writer.Write(1)));
            Assert.AreEqual(127, character.GetInt(PropertyInt.Level));
            Assert.AreEqual(1, character.StaleUpdates);

            // The same sequence again is taken, as in the retail client, and another property counts for itself.
            Send(TestMessages.PrivateUpdate(PrivateInt, 4, (uint)PropertyInt.Level, writer => writer.Write(128)));
            Send(TestMessages.PrivateUpdate(PrivateInt, 0, (uint)PropertyInt.CoinValue, writer => writer.Write(5)));
            Assert.AreEqual(128, character.GetInt(PropertyInt.Level));
            Assert.AreEqual(5, character.GetInt(PropertyInt.CoinValue));

            // The sequence wraps.
            Send(TestMessages.PrivateUpdate(PrivateInt, 250, (uint)PropertyInt.CoinValue, writer => writer.Write(6)));
            Assert.AreEqual(5, character.GetInt(PropertyInt.CoinValue));
            Assert.AreEqual(2, character.StaleUpdates);
        }

        [TestMethod]
        public void ARemoval_TakesThePropertyAway()
        {
            Describe();

            Send(TestMessages.PrivateUpdate(PrivateRemoveInt, 1, (uint)PropertyInt.CoinValue));
            Send(TestMessages.PrivateUpdate(PrivateRemoveString, 1, (uint)PropertyString.Name));

            Assert.IsNull(character.GetInt(PropertyInt.CoinValue));
            Assert.IsNull(character.GetString(PropertyString.Name));
            Assert.AreEqual(126, character.GetInt(PropertyInt.Level));

            // An update older than the removal doesn't bring it back.
            Send(TestMessages.PrivateUpdate(PrivateInt, 0, (uint)PropertyInt.CoinValue, writer => writer.Write(5)));
            Assert.IsNull(character.GetInt(PropertyInt.CoinValue));
        }

        [TestMethod]
        public void APublicUpdate_CountsOnlyIfItIsForTheCharacter()
        {
            Describe();

            Send(TestMessages.PublicUpdate(PublicInt, 1, Other, (uint)PropertyInt.Level, writer => writer.Write(5)));
            Assert.AreEqual(126, character.GetInt(PropertyInt.Level));

            Send(TestMessages.PublicUpdate(PublicInt, 1, Player, (uint)PropertyInt.Level, writer => writer.Write(127)));
            Assert.AreEqual(127, character.GetInt(PropertyInt.Level));
        }

        [TestMethod]
        public void Vitals_FollowTheirUpdates()
        {
            Describe();

            // How much there is now is named by the vital's even number.
            Send(TestMessages.PrivateUpdate(PrivateVitalLevel, 1, (uint)PropertyAttribute2nd.Health, writer => writer.Write(60u)));
            Assert.AreEqual(new VitalState(12, 0, 700, 60), character.Health);

            // The whole vital is named by its odd number.
            Send(TestMessages.PrivateUpdate(PrivateVital, 1, (uint)PropertyAttribute2nd.MaxHealth, writer =>
            {
                writer.Write(13u);
                writer.Write(0u);
                writer.Write(800u);
                writer.Write(61u);
            }));
            Assert.AreEqual(new VitalState(13, 0, 800, 61), character.Health);

            // A vital the description didn't have.
            Send(TestMessages.PrivateUpdate(PrivateVitalLevel, 1, (uint)PropertyAttribute2nd.Mana, writer => writer.Write(33u)));
            Assert.AreEqual(33u, character.Mana.Value.Current);
            Assert.IsNull(character.Stamina);

            // Not a vital.
            Send(TestMessages.PrivateUpdate(PrivateVitalLevel, 1, 7, writer => writer.Write(33u)));
            Send(TestMessages.PrivateUpdate(PrivateVitalLevel, 1, 0, writer => writer.Write(33u)));
            Assert.IsNull(character.Stamina);
        }

        [TestMethod]
        public void AttributesAndSkills_FollowTheirUpdates()
        {
            Describe();

            Send(TestMessages.PrivateUpdate(PrivateAttribute, 1, (uint)PropertyAttribute.Strength, writer =>
            {
                writer.Write(6u);
                writer.Write(290u);
                writer.Write(650u);
            }));
            Assert.AreEqual(new AttributeState(6, 290, 650), character.GetAttribute(PropertyAttribute.Strength));

            // The level update sets the value the attribute starts from, and shares the whole update's sequence.
            Send(TestMessages.PrivateUpdate(PrivateAttributeLevel, 2, (uint)PropertyAttribute.Strength, writer => writer.Write(100u)));
            Assert.AreEqual(new AttributeState(6, 100, 650), character.GetAttribute(PropertyAttribute.Strength));

            Send(TestMessages.PrivateUpdate(PrivateAttributeLevel, 1, (uint)PropertyAttribute.Strength, writer => writer.Write(10u)));
            Assert.AreEqual(100u, character.GetAttribute(PropertyAttribute.Strength).Value.Initial);

            Send(TestMessages.PrivateUpdate(PrivateSkill, 1, (uint)Skill.Run, writer =>
            {
                writer.Write(0x00010000u | 21u);
                writer.Write((uint)SkillAdvancementClass.Trained);
                writer.Write(9500u);
                writer.Write(5u);
                writer.Write(0u);
                writer.Write(0.0);
            }));
            Assert.AreEqual(new SkillState(Skill.Run, 21, SkillAdvancementClass.Trained, 9500, 5, 0, 0), character.GetSkill(Skill.Run));

            Send(TestMessages.PrivateUpdate(PrivateSkillLevel, 2, (uint)Skill.Run, writer => writer.Write(10u)));
            Send(TestMessages.PrivateUpdate(PrivateSkillAdvancementClass, 3, (uint)Skill.Run, writer => writer.Write((uint)SkillAdvancementClass.Specialized)));
            Assert.AreEqual(new SkillState(Skill.Run, 21, SkillAdvancementClass.Specialized, 9500, 10, 0, 0), character.GetSkill(Skill.Run));
        }

        [TestMethod]
        public void ANewWorldSession_StartsOver()
        {
            Describe();
            Send(TestMessages.PrivateUpdate(PrivateInt, 200, (uint)PropertyInt.Level, writer => writer.Write(127)));

            character.Reset(Player);
            Assert.IsNull(character.Description);
            Assert.IsNull(character.GetInt(PropertyInt.Level));
            Assert.IsNull(character.Health);

            // The sequences start over too.
            Describe();
            Send(TestMessages.PrivateUpdate(PrivateInt, 1, (uint)PropertyInt.Level, writer => writer.Write(128)));
            Assert.AreEqual(128, character.GetInt(PropertyInt.Level));
        }

        private void Describe()
        {
            character.Process(Event(TestMessages.PlayerDescriptionWithValues(Player, level: 126, strength: 290, health: 85, maxHealthRanks: 12)));
        }

        private void Send(byte[] data)
        {
            character.Process(Event(data));
        }

        private static InboundMessage Event(byte[] data)
        {
            return new InboundMessage(GameMessageGroup.UIQueue, data);
        }

        [TestMethod]
        public void ASkillsRanks_FollowANewAdvancementClass()
        {
            var experience = new XpTable { TrainedSkillXpList = [0, 100, 300], SpecializedSkillXpList = [0, 50, 9000, 9001] };
            var raised = new CharacterState(experience: experience);
            raised.Reset(Player);
            raised.Process(Event(TestMessages.PlayerDescriptionWithValues(Player, level: 126, strength: 290, health: 85, maxHealthRanks: 12)));

            // 9000 experience is 2 ranks specialized.
            raised.Process(Event(TestMessages.PrivateUpdate(PrivateSkillAdvancementClass, 1, (uint)Skill.Run, writer => writer.Write(3u))));
            Assert.AreEqual((ushort)2, raised.GetSkill(Skill.Run)?.Ranks);

            raised.Process(Event(TestMessages.PrivateUpdate(PrivateSkillAdvancementClass, 2, (uint)Skill.Run, writer => writer.Write(1u))));
            Assert.AreEqual((ushort)0, raised.GetSkill(Skill.Run)?.Ranks);
        }

        [TestMethod]
        public void AVitalsOddNumber_IsItsStart_AndTheEvenOneNeverFallsBelowNothing()
        {
            Describe();

            Send(TestMessages.PrivateUpdate(PrivateVitalLevel, 1, (uint)PropertyAttribute2nd.MaxHealth, writer => writer.Write(10)));
            Assert.AreEqual(new VitalState(12, 10, 700, 85), character.Health);

            Send(TestMessages.PrivateUpdate(PrivateVitalLevel, 1, (uint)PropertyAttribute2nd.Health, writer => writer.Write(-5)));
            Assert.AreEqual(0u, character.Health?.Current);
        }

        [TestMethod]
        public void AnEnlightenment_CountsOnAnInactiveSkill_AndAFormulaWithoutAnAttributeGivesNothingForIt()
        {
            Describe();
            var skills = new SkillTable();
            skills.SkillBaseHash[(uint)Skill.Run] = new SkillBase { Formula = new SkillFormula { X = 1, Z = 1 } };
            Send(TestMessages.PrivateUpdate(PrivateSkillAdvancementClass, 1, (uint)Skill.Run, writer => writer.Write(0u)));
            Send(TestMessages.PrivateUpdate(PrivateInt, 1, (uint)PropertyInt.Enlightenment, writer => writer.Write(3)));

            // 5 it starts from, 20 raised and 3 for the enlightenments.
            Assert.AreEqual(28, SkillRules.GetSkill(character, skills, Skill.Run, null));
        }

        [TestMethod]
        public void TheOptionsSentBack_HoldATableOnlyOnceThereHasBeenSomethingForIt()
        {
            Describe();

            var options = character.BuildPlayerOptions();
            Assert.IsNull(options.Shortcuts);
            Assert.IsNull(options.DesiredComponents);
            Assert.IsNull(options.TimestampFormat);

            character.SetShortcut(new Shortcut(0, Other, 0));
            character.SetDesiredComponentLevel(691, 20);
            options = character.BuildPlayerOptions();
            Assert.AreEqual(1, options.Shortcuts.Count);
            Assert.AreEqual(1, options.DesiredComponents.Count);

            character.ClearDesiredComponents();
            Assert.IsNull(character.BuildPlayerOptions().DesiredComponents);
        }
    }
}
