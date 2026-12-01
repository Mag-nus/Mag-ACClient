using System;
using System.Collections.Generic;

using ACE.Entity.Enum;
using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// A new character, as the retail client's creation screens describe it to the server.
    /// The appearance numbers pick from lists in the dat files, which differ by heritage and gender, and the server checks them.<para />
    /// Unset, it is an Aluvian man with the first of everything, no headgear, every attribute at 55 and no skill chosen.
    /// retail: ACCharGenResult
    /// </summary>
    public sealed class CharacterCreation
    {
        /// <summary>
        /// How many skills the retail client sends an advancement class for.
        /// </summary>
        public const int SkillCount = 55;

        /// <summary>
        /// A headgear style that means none.
        /// </summary>
        public const uint NoHeadgear = 0xFFFFFFFF;

        // The first number in the structure, which is its version.
        private const uint Version = 1;

        public string Name { get; set; }

        public HeritageGroup Heritage { get; set; } = HeritageGroup.Aluvian;

        /// <summary>
        /// 1 for a man and 2 for a woman.
        /// </summary>
        public uint Gender { get; set; } = 1;

        public uint EyesStrip { get; set; }

        public uint NoseStrip { get; set; }

        public uint MouthStrip { get; set; }

        public uint HairColor { get; set; }

        public uint EyeColor { get; set; }

        public uint HairStyle { get; set; }

        public uint HeadgearStyle { get; set; } = NoHeadgear;

        public uint HeadgearColor { get; set; }

        public uint ShirtStyle { get; set; }

        public uint ShirtColor { get; set; }

        public uint TrousersStyle { get; set; }

        public uint TrousersColor { get; set; }

        public uint FootwearStyle { get; set; }

        public uint FootwearColor { get; set; }

        /// <summary>
        /// The six shades run from 0 to 1.
        /// </summary>
        public double SkinShade { get; set; }

        public double HairShade { get; set; }

        public double HeadgearShade { get; set; }

        public double ShirtShade { get; set; }

        public double TrousersShade { get; set; }

        public double FootwearShade { get; set; }

        /// <summary>
        /// Which of the heritage's ready-made professions was chosen, or 0 for a character made by hand.
        /// </summary>
        public uint TemplateNumber { get; set; }

        /// <summary>
        /// Each attribute is from 10 to 100, and the retail client has the six add up to 330.
        /// </summary>
        public uint Strength { get; set; } = 55;

        public uint Endurance { get; set; } = 55;

        public uint Coordination { get; set; } = 55;

        public uint Quickness { get; set; } = 55;

        public uint Focus { get; set; } = 55;

        public uint Self { get; set; } = 55;

        /// <summary>
        /// 0 in every character a retail client created in the captures.
        /// </summary>
        public uint Slot { get; set; }

        /// <summary>
        /// The kind of object a player's character is: 1 in every capture.
        /// </summary>
        public uint ClassId { get; set; } = 1;

        /// <summary>
        /// What was chosen for each skill, by the skill's number.
        /// The retail client sends <see cref="SkillCount"/> of them, with <see cref="SkillAdvancementClass.Inactive"/> for a number that is no skill.
        /// </summary>
        public IReadOnlyList<SkillAdvancementClass> Skills { get; set; } = new SkillAdvancementClass[SkillCount];

        /// <summary>
        /// Which starting town, by its place in the dat files' list.
        /// </summary>
        public uint StartArea { get; set; }

        public bool IsAdmin { get; set; }

        public bool IsEnvoy { get; set; }

        /// <summary>
        /// The sum the retail client ends the structure with: the heritage, the gender, the three strips, the hair's color and style, the eyes'
        /// color, the four styles of clothing, the template and the six attributes.
        /// retail: ACCharGenResult::CG_Pack
        /// </summary>
        public uint Checksum => (uint)Heritage + Gender + EyesStrip + NoseStrip + MouthStrip + HairColor + EyeColor + HairStyle + HeadgearStyle
            + ShirtStyle + TrousersStyle + FootwearStyle + TemplateNumber + Strength + Endurance + Coordination + Quickness + Focus + Self;

        /// <summary>
        /// Writes the whole message that asks the server to create the character, for the login queue.
        /// retail: Proto_UI::SendCharGenResult, ACCharGenResult::CG_Pack
        /// </summary>
        /// <param name="accountName">The account's name as the character list spelled it.</param>
        public byte[] Write(string accountName)
        {
            ArgumentNullException.ThrowIfNull(accountName);

            if (Name == null)
                throw new InvalidOperationException("The character needs a name.");

            var skills = Skills ?? Array.Empty<SkillAdvancementClass>();

            var message = new byte[4 + MessageWriter.GetString16Size(accountName) + 156 + (skills.Count * 4) + MessageWriter.GetString16Size(Name) + 16];
            var writer = new MessageWriter(message);

            writer.WriteUInt32((uint)GameMessageOpcode.CharacterCreate);
            writer.WriteString16(accountName);

            writer.WriteUInt32(Version);
            writer.WriteUInt32((uint)Heritage);
            writer.WriteUInt32(Gender);
            writer.WriteUInt32(EyesStrip);
            writer.WriteUInt32(NoseStrip);
            writer.WriteUInt32(MouthStrip);
            writer.WriteUInt32(HairColor);
            writer.WriteUInt32(EyeColor);
            writer.WriteUInt32(HairStyle);
            writer.WriteUInt32(HeadgearStyle);
            writer.WriteUInt32(HeadgearColor);
            writer.WriteUInt32(ShirtStyle);
            writer.WriteUInt32(ShirtColor);
            writer.WriteUInt32(TrousersStyle);
            writer.WriteUInt32(TrousersColor);
            writer.WriteUInt32(FootwearStyle);
            writer.WriteUInt32(FootwearColor);

            writer.WriteDouble(SkinShade);
            writer.WriteDouble(HairShade);
            writer.WriteDouble(HeadgearShade);
            writer.WriteDouble(ShirtShade);
            writer.WriteDouble(TrousersShade);
            writer.WriteDouble(FootwearShade);

            writer.WriteUInt32(TemplateNumber);
            writer.WriteUInt32(Strength);
            writer.WriteUInt32(Endurance);
            writer.WriteUInt32(Coordination);
            writer.WriteUInt32(Quickness);
            writer.WriteUInt32(Focus);
            writer.WriteUInt32(Self);
            writer.WriteUInt32(Slot);
            writer.WriteUInt32(ClassId);

            writer.WriteUInt32((uint)skills.Count);
            foreach (var skill in skills)
                writer.WriteUInt32((uint)skill);

            writer.WriteString16(Name);
            writer.WriteUInt32(StartArea);
            writer.WriteUInt32(IsAdmin ? 1u : 0u);
            writer.WriteUInt32(IsEnvoy ? 1u : 0u);
            writer.WriteUInt32(Checksum);

            return message;
        }

        /// <summary>
        /// Reads the whole message a client sent, opcode included.
        /// retail: ACCharGenResult::UnPack
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out string accountName, out CharacterCreation creation)
        {
            return TryParse(message, out accountName, out creation, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out string accountName, out CharacterCreation creation, out int length)
        {
            var reader = new MessageReader(message);
            if (reader.ReadUInt32() != (uint)GameMessageOpcode.CharacterCreate)
                reader.Fail();

            accountName = reader.ReadString16();

            if (reader.ReadUInt32() != Version)
                reader.Fail();

            creation = new CharacterCreation
            {
                Heritage = (HeritageGroup)reader.ReadUInt32(),
                Gender = reader.ReadUInt32(),
                EyesStrip = reader.ReadUInt32(),
                NoseStrip = reader.ReadUInt32(),
                MouthStrip = reader.ReadUInt32(),
                HairColor = reader.ReadUInt32(),
                EyeColor = reader.ReadUInt32(),
                HairStyle = reader.ReadUInt32(),
                HeadgearStyle = reader.ReadUInt32(),
                HeadgearColor = reader.ReadUInt32(),
                ShirtStyle = reader.ReadUInt32(),
                ShirtColor = reader.ReadUInt32(),
                TrousersStyle = reader.ReadUInt32(),
                TrousersColor = reader.ReadUInt32(),
                FootwearStyle = reader.ReadUInt32(),
                FootwearColor = reader.ReadUInt32(),
                SkinShade = reader.ReadDouble(),
                HairShade = reader.ReadDouble(),
                HeadgearShade = reader.ReadDouble(),
                ShirtShade = reader.ReadDouble(),
                TrousersShade = reader.ReadDouble(),
                FootwearShade = reader.ReadDouble(),
                TemplateNumber = reader.ReadUInt32(),
                Strength = reader.ReadUInt32(),
                Endurance = reader.ReadUInt32(),
                Coordination = reader.ReadUInt32(),
                Quickness = reader.ReadUInt32(),
                Focus = reader.ReadUInt32(),
                Self = reader.ReadUInt32(),
                Slot = reader.ReadUInt32(),
                ClassId = reader.ReadUInt32(),
            };

            var skills = new SkillAdvancementClass[reader.ReadCount(4)];
            for (var i = 0; i < skills.Length; i++)
                skills[i] = (SkillAdvancementClass)reader.ReadUInt32();

            creation.Skills = skills;
            creation.Name = reader.ReadString16();
            creation.StartArea = reader.ReadUInt32();
            creation.IsAdmin = reader.ReadUInt32() != 0;
            creation.IsEnvoy = reader.ReadUInt32() != 0;

            // The sum, which says nothing the fields before it don't.
            reader.Skip(4);

            length = reader.Position;
            if (reader.Failed)
            {
                accountName = null;
                creation = null;
            }

            return !reader.Failed;
        }
    }
}
