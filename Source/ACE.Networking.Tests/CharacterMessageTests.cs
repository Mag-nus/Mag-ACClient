using System;
using System.IO;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Common.Extensions;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Networking.Client.Messages;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// The messages a client manages its characters with: create, delete and log off.
    /// The captures test rebuilds every one a retail client sent; these check the layouts by hand and against ACE's own reader.
    /// </summary>
    [TestClass]
    public class CharacterMessageTests
    {
        [TestMethod]
        public void ACreateRequest_HasTheRetailLayout()
        {
            var creation = new CharacterCreation
            {
                Name = "Newcomer",
                Heritage = HeritageGroup.Sho,
                Gender = 2,
                EyesStrip = 12,
                NoseStrip = 17,
                MouthStrip = 13,
                HairColor = 3,
                EyeColor = 6,
                HairStyle = 9,
                HeadgearStyle = 0,
                HeadgearColor = 2,
                ShirtStyle = 2,
                ShirtColor = 2,
                TrousersStyle = 1,
                TrousersColor = 2,
                FootwearStyle = 0,
                FootwearColor = 2,
                SkinShade = 0.25,
                HairShade = 0.5,
                TemplateNumber = 1,
                Strength = 40,
                Endurance = 30,
                Coordination = 100,
                Quickness = 100,
                Focus = 50,
                Self = 10,
                StartArea = 3,
            };

            var message = creation.Write("testaccount");

            // The opcode, the account, 156 bytes up to the skills, 55 skills, the name, and four numbers after it.
            Assert.AreEqual(4 + 16 + 156 + 220 + 12 + 16, message.Length);
            Assert.AreEqual("56F60000" + "0B00746573746163636F756E74000000" + "01000000" + "03000000" + "02000000" + "0C000000", Convert.ToHexString(message, 0, 36));

            // The sum of the heritage, the gender, the strips, the hair and eyes, the four styles, the template and the attributes.
            var sum = 3u + 2 + 12 + 17 + 13 + 3 + 6 + 9 + 0 + 2 + 1 + 0 + 1 + 40 + 30 + 100 + 100 + 50 + 10;
            Assert.AreEqual(sum, creation.Checksum);
            Assert.AreEqual(sum, BitConverter.ToUInt32(message, message.Length - 4));
            Assert.AreEqual(3u, BitConverter.ToUInt32(message, message.Length - 16));

            Assert.IsTrue(CharacterCreation.TryParse(message, out var account, out var read, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.AreEqual("testaccount", account);
            Assert.AreEqual("Newcomer", read.Name);
            Assert.AreEqual(HeritageGroup.Sho, read.Heritage);
            Assert.AreEqual(0.25, read.SkinShade);
            Assert.AreEqual(100u, read.Quickness);
            Assert.AreEqual(creation.Checksum, read.Checksum);
            Assert.AreEqual(Convert.ToHexString(message), Convert.ToHexString(read.Write(account)));

            for (var cut = 0; cut < message.Length; cut++)
                Assert.IsFalse(CharacterCreation.TryParse(message.AsSpan(0, cut), out _, out _), $"{cut} bytes");
        }

        [TestMethod]
        public void ACreateRequest_IsWhatAceReads()
        {
            var skills = Enumerable.Repeat(SkillAdvancementClass.Inactive, CharacterCreation.SkillCount).ToArray();
            skills[6] = SkillAdvancementClass.Trained;
            skills[24] = SkillAdvancementClass.Specialized;

            var creation = new CharacterCreation { Name = "Newcomer", Gender = 2, HairStyle = 4, FootwearShade = 0.75, Self = 100, Skills = skills, StartArea = 2 };
            var message = creation.Write("testaccount");

            // ACE.Server reads the account, and then hands the rest to this class.
            using (var reader = new BinaryReader(new MemoryStream(message)))
            {
                Assert.AreEqual(0xF656u, reader.ReadUInt32());
                Assert.AreEqual("testaccount", reader.ReadString16L());

                var read = new CharacterCreateInfo();
                read.Unpack(reader);

                Assert.AreEqual(HeritageGroup.Aluvian, read.Heritage);
                Assert.AreEqual(2u, read.Gender);
                Assert.AreEqual(4u, read.Appearance.HairStyle);
                Assert.AreEqual(CharacterCreation.NoHeadgear, read.Appearance.HeadgearStyle);
                Assert.AreEqual(0.75, read.Appearance.FootwearHue);
                Assert.AreEqual(55u, read.StrengthAbility);
                Assert.AreEqual(100u, read.SelfAbility);
                Assert.AreEqual(1u, read.ClassId);
                Assert.AreEqual(55, read.SkillAdvancementClasses.Count);
                Assert.AreEqual(SkillAdvancementClass.Trained, read.SkillAdvancementClasses[6]);
                Assert.AreEqual(SkillAdvancementClass.Specialized, read.SkillAdvancementClasses[24]);
                Assert.AreEqual("Newcomer", read.Name);
                Assert.AreEqual(2u, read.StartArea);
                Assert.IsFalse(read.IsAdmin);

                // ACE leaves the sum at the end unread.
                Assert.AreEqual(message.Length - 4, reader.BaseStream.Position);
            }
        }

        [TestMethod]
        public void ACreateResponse_Reads()
        {
            // Laid out as a retail server's: the code, the new character, its name, and how long it has been marked for deletion.
            var created = Convert.FromHexString("43F60000" + "01000000" + "03000050" + "08004E6577636F6D65720000" + "00000000");
            Assert.IsTrue(CharacterCreateResponse.TryParse(created, out var response, out var length));
            Assert.AreEqual(created.Length, length);
            Assert.IsTrue(response.IsCreated);
            Assert.AreEqual(new CharacterIdentity(0x50000003, "Newcomer", 0), response.Character);

            var refused = Convert.FromHexString("43F60000" + "03000000");
            Assert.IsTrue(CharacterCreateResponse.TryParse(refused, out response, out length));
            Assert.AreEqual(refused.Length, length);
            Assert.IsFalse(response.IsCreated);
            Assert.AreEqual(CharacterCreateResponse.NameInUse, response.Code);

            Assert.IsFalse(CharacterCreateResponse.TryParse(created.AsSpan(0, created.Length - 1), out _));
            Assert.IsFalse(CharacterCreateResponse.TryParse(Convert.FromHexString("55F60000"), out _));
        }

        [TestMethod]
        public void LogOffAndDelete_HaveTheRetailLayouts()
        {
            var buffer = new byte[LoginMessages.MaxLength];

            var length = LoginMessages.WriteLogOff(buffer, 0x50000001);
            Assert.AreEqual("53F60000" + "01000050", Convert.ToHexString(buffer, 0, length));

            length = LoginMessages.WriteDeleteCharacter(buffer, "testaccount", 6);
            Assert.AreEqual("55F60000" + "0B00746573746163636F756E74000000" + "06000000", Convert.ToHexString(buffer, 0, length));
        }
    }
}
