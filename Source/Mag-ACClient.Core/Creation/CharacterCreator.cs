using System;
using System.Collections.Generic;
using System.Linq;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Movement;

namespace Mag_ACClient.Core.Creation
{
    /// <summary>
    /// A character being made: the choices, the rules the retail client holds them to, and the request that creates it.
    /// The choices and their costs come from the dat file's character creation table, so nothing here names a heritage or a skill.
    /// It is not safe to use from more than one thread.
    /// retail: CharGenState
    /// </summary>
    public sealed class CharacterCreator
    {
        /// <summary>
        /// retail: CharGenState::SetHeritageGroup sets atrbMin and atrbMax.
        /// </summary>
        public const int MinAttribute = 10;
        public const int MaxAttribute = 100;

        // The dat file's map from a kind of player to its weenie class, and the kinds in it.
        // retail: CharGenState::GetCharGenResult asks DBObj::GetDIDByEnum, group 12; that this file is that group is read from its names.
        private const uint ClassMapper = 0x25000015;
        private const uint HumanClass = 0x10000003;
        private const uint OlthoiClass = 0x10000090;
        private const uint OlthoiAcidClass = 0x10000091;

        // Where a character's palette keeps the colors of its skin, its hair and its eyes: the first color and how many.
        private const int SkinColorsAt = 0;
        private const int SkinColorCount = 192;
        private const int HairColorsAt = 192;
        private const int EyeColorsAt = 256;
        private const int HairOrEyeColorCount = 64;

        /// <summary>
        /// The six attributes a new character's credits are spent on, in the order the creation request has them.
        /// retail: CharGenState::BalanceAttributes takes from the others in this order too.
        /// </summary>
        public static IReadOnlyList<PropertyAttribute> Attributes { get; } = new[]
        {
            PropertyAttribute.Strength, PropertyAttribute.Endurance, PropertyAttribute.Coordination,
            PropertyAttribute.Quickness, PropertyAttribute.Focus, PropertyAttribute.Self,
        };

        private readonly PortalDatDatabase portal;
        private readonly CharGen data;
        private readonly SkillTable skillTable;
        private readonly Random random;

        private readonly int[] attributes = new int[6];
        private readonly bool[] locked = new bool[6];
        private readonly SkillAdvancementClass[] levels;
        private readonly int[] features = new int[6];
        private readonly int[] gearStyles = new int[4];
        private readonly int[] gearColors = new int[4];
        private readonly double[] gearShades = new double[4];
        private readonly List<PaletteTemplate>[] gearColorChoices =
        {
            new List<PaletteTemplate>(), new List<PaletteTemplate>(), new List<PaletteTemplate>(), new List<PaletteTemplate>(),
        };

        private HeritageGroupCG heritage;
        private SexCG sex;
        private int balanceFrom;
        private int remainingSkillCredits;

        /// <param name="portal">The portal dat file.</param>
        /// <param name="random">What the looks are drawn with, for a test to fix.</param>
        public CharacterCreator(PortalDatDatabase portal, Random random = null)
        {
            this.portal = portal ?? throw new ArgumentNullException(nameof(portal));
            this.random = random ?? new Random();

            data = portal.CharGen;
            skillTable = portal.SkillTable;
            // retail: CharGenState's totalNumSkills is one more than the highest skill number.
            levels = new SkillAdvancementClass[skillTable.SkillBaseHash.Keys.Max() + 1];

            Heritages = data.HeritageGroups.OrderBy(pair => pair.Key).Select(pair => ((HeritageGroup)pair.Key, pair.Value.Name)).ToList();
            Name = "";

            // retail: the creation screens open on a character drawn at random. Here only its looks are.
            SetHeritage(Heritages[0].Id);
            RandomizeAppearance();
        }

        /// <summary>
        /// A creator on the dat files a client has open.
        /// </summary>
        public static CharacterCreator From(ClientPhysics physics, Random random = null)
        {
            return new CharacterCreator(physics.Data.PortalDat, random);
        }

        /// <summary>
        /// The heritages in the dat file, by number.
        /// </summary>
        public IReadOnlyList<(HeritageGroup Id, string Name)> Heritages { get; }

        public HeritageGroup Heritage { get; private set; }

        public Gender Gender { get; private set; }

        /// <summary>
        /// The genders the heritage has, by number.
        /// </summary>
        public IReadOnlyList<(Gender Id, string Name)> Genders => heritage.Genders.OrderBy(pair => pair.Key).Select(pair => ((Gender)pair.Key, pair.Value.Name)).ToList();

        /// <summary>
        /// Whether the heritage is one with no profession, skills or town to choose.
        /// retail: gmCharGenMainUI skips those pages for them.
        /// </summary>
        public bool IsOlthoi => Heritage == HeritageGroup.Olthoi || Heritage == HeritageGroup.OlthoiAcid;

        /// <summary>
        /// The professions the heritage has. The first is the one with nothing chosen yet.
        /// </summary>
        public IReadOnlyList<string> Templates => heritage.Templates.Select(template => template.Name).ToList();

        /// <summary>
        /// The profession last applied, which the attributes and skills may have left since.
        /// </summary>
        public int ChosenTemplate { get; private set; }

        public int AttributeCredits => (int)heritage.AttributeCredits;

        /// <summary>
        /// The attribute credits not spent. A character can be made with some left, and loses them.
        /// </summary>
        public int RemainingAttributeCredits => AttributeCredits - attributes.Sum();

        public int SkillCredits => (int)heritage.SkillCredits;

        public int RemainingSkillCredits => remainingSkillCredits;

        /// <summary>
        /// The towns the heritage can start in, as places in the dat file's list, its own first.
        /// </summary>
        public IReadOnlyList<(int Id, string Name)> StartAreas
        {
            get
            {
                return heritage.PrimaryStartAreas.Concat(heritage.SecondaryStartAreas)
                    .Where(area => area >= 0 && area < data.StarterAreas.Count)
                    .Select(area => (area, data.StarterAreas[area].Name)).ToList();
            }
        }

        public int StartArea { get; private set; }

        /// <summary>
        /// The name as it will be sent, which is empty until one is typed.
        /// </summary>
        public string Name { get; private set; }

        // retail: gmCharGenMainUI shows these beside the attributes.
        public int Health => (int)Math.Round(Get(PropertyAttribute.Endurance) / 2.0, MidpointRounding.AwayFromZero);

        public int Stamina => Get(PropertyAttribute.Endurance);

        public int Mana => Get(PropertyAttribute.Self);

        /// <summary>
        /// retail: CharGenState::SetHeritageGroup
        /// </summary>
        public void SetHeritage(HeritageGroup id)
        {
            if (!data.HeritageGroups.TryGetValue((uint)id, out var chosen))
                throw new ArgumentException($"The dat file has no heritage {id}.", nameof(id));

            heritage = chosen;
            Heritage = id;

            if (!heritage.Genders.ContainsKey((int)Gender))
                Gender = (Gender)heritage.Genders.Keys.Min();

            sex = heritage.Genders[(int)Gender];
            ConstrainAppearance();

            // The heritage's own town, until another is chosen.
            var areas = StartAreas;
            StartArea = areas.Count > 0 ? areas[0].Id : 0;

            ApplyTemplate(ChosenTemplate < heritage.Templates.Count ? ChosenTemplate : 0);
        }

        /// <summary>
        /// retail: CharGenState::SetGender
        /// </summary>
        public void SetGender(Gender id)
        {
            if (!heritage.Genders.TryGetValue((int)id, out var chosen))
                throw new ArgumentException($"The heritage has no gender {id}.", nameof(id));

            Gender = id;
            sex = chosen;
            ConstrainAppearance();
        }

        public void SetStartArea(int id)
        {
            if (!StartAreas.Any(area => area.Id == id))
                throw new ArgumentException($"The heritage can't start in area {id}.", nameof(id));

            StartArea = id;
        }

        /// <summary>
        /// Takes what was typed, and keeps the form of it that a name can have.
        /// retail: CharGenState::SetName
        /// </summary>
        public void SetName(string typed)
        {
            Name = CharacterName.Format(typed);
        }

        #region Looks

        /// <summary>
        /// How many choices the heritage and gender have for a feature.
        /// </summary>
        public int FeatureCount(AppearanceFeature feature)
        {
            switch (feature)
            {
                case AppearanceFeature.Eyes: return sex.EyeStripList.Count;
                case AppearanceFeature.Nose: return sex.NoseStripList.Count;
                case AppearanceFeature.Mouth: return sex.MouthStripList.Count;
                case AppearanceFeature.HairStyle: return sex.HairStyleList.Count;
                case AppearanceFeature.HairColor: return sex.HairColorList.Count;
                default: return sex.EyeColorList.Count;
            }
        }

        public int GetFeature(AppearanceFeature feature)
        {
            return features[(int)feature];
        }

        /// <summary>
        /// Sets a feature, going round to the other end of its list past either end.
        /// </summary>
        public void SetFeature(AppearanceFeature feature, int choice)
        {
            features[(int)feature] = Wrap(choice, 0, FeatureCount(feature));
        }

        public double SkinShade { get; private set; }

        public double HairShade { get; private set; }

        public void SetSkinShade(double shade)
        {
            SkinShade = Math.Clamp(shade, 0, 1);
        }

        public void SetHairShade(double shade)
        {
            HairShade = Math.Clamp(shade, 0, 1);
        }

        public int GearStyleCount(GearSlot slot)
        {
            return Gear(slot).Count;
        }

        /// <summary>
        /// The style's place in the dat file's list. For headgear -1 is none.
        /// </summary>
        public int GetGearStyle(GearSlot slot)
        {
            return gearStyles[(int)slot];
        }

        /// <summary>
        /// The style's name, or null for no headgear.
        /// </summary>
        public string GearStyleName(GearSlot slot)
        {
            var style = gearStyles[(int)slot];
            return style < 0 ? null : Gear(slot)[style].Name;
        }

        /// <summary>
        /// Sets a style, going round past either end of the list. Headgear has one more choice than its list, which is to wear none.
        /// retail: CharGenState::SetHeadgearStyle and its like, which list the style's colors anew.
        /// </summary>
        public void SetGearStyle(GearSlot slot, int style)
        {
            gearStyles[(int)slot] = Wrap(style, slot == GearSlot.Headgear ? -1 : 0, GearStyleCount(slot));
            ListGearColors(slot);
        }

        /// <summary>
        /// The colors the style comes in: palette templates, whose numbers are what the request carries.
        /// retail: CharGenState::StoreColorInformation keeps the clothing table's colors that the gender's list has too.
        /// </summary>
        public IReadOnlyList<PaletteTemplate> GearColors(GearSlot slot)
        {
            return gearColorChoices[(int)slot];
        }

        /// <summary>
        /// The chosen color's place in <see cref="GearColors"/>.
        /// </summary>
        public int GetGearColor(GearSlot slot)
        {
            return gearColors[(int)slot];
        }

        public void SetGearColor(GearSlot slot, int choice)
        {
            gearColors[(int)slot] = Wrap(choice, 0, gearColorChoices[(int)slot].Count);
        }

        public double GetGearShade(GearSlot slot)
        {
            return gearShades[(int)slot];
        }

        public void SetGearShade(GearSlot slot, double shade)
        {
            gearShades[(int)slot] = Math.Clamp(shade, 0, 1);
        }

        /// <summary>
        /// Draws the face, the hair, the clothes and their colors at random.
        /// retail: CharGenState::RandomizeAppearance
        /// </summary>
        public void RandomizeAppearance()
        {
            foreach (var feature in Enum.GetValues<AppearanceFeature>())
                features[(int)feature] = random.Next(Math.Max(1, FeatureCount(feature)));

            SkinShade = random.NextDouble();
            HairShade = random.NextDouble();

            foreach (var slot in Enum.GetValues<GearSlot>())
            {
                gearStyles[(int)slot] = random.Next(Math.Max(1, GearStyleCount(slot)));
                ListGearColors(slot);
                gearColors[(int)slot] = random.Next(Math.Max(1, gearColorChoices[(int)slot].Count));
                gearShades[(int)slot] = random.NextDouble();
            }
        }

        /// <summary>
        /// A color to show for the skin, the hair or the eyes as they are chosen now, as 0xRRGGBB.
        /// It is the average of the colors the choice gives that part, which is near enough for a swatch.
        /// </summary>
        public uint SkinColor => AverageColor(PaletteOf(sex.SkinPalSet, SkinShade), SkinColorsAt, SkinColorCount);

        public uint HairColor
        {
            get
            {
                return sex.HairColorList.Count == 0 ? 0
                    : AverageColor(PaletteOf(sex.HairColorList[GetFeature(AppearanceFeature.HairColor)], HairShade), HairColorsAt, HairOrEyeColorCount);
            }
        }

        public uint EyeColor => sex.EyeColorList.Count == 0 ? 0 : AverageColor(sex.EyeColorList[GetFeature(AppearanceFeature.EyeColor)], EyeColorsAt, HairOrEyeColorCount);

        /// <summary>
        /// A color to show for one of a style's colors at the slot's shade, as 0xRRGGBB.
        /// </summary>
        public uint GearColorPreview(GearSlot slot, int choice)
        {
            var style = gearStyles[(int)slot];
            var choices = gearColorChoices[(int)slot];

            if (style < 0 || choice < 0 || choice >= choices.Count)
                return 0;

            var table = portal.ReadFromDat<ClothingTable>(Gear(slot)[style].ClothingTable);
            var part = table.ClothingSubPalEffects[(uint)choices[choice]].CloSubPalettes[0];
            var range = part.Ranges.Count > 0 ? part.Ranges[0] : null;

            return AverageColor(PaletteOf(part.PaletteSet, gearShades[(int)slot]), (int)(range?.Offset ?? 0), (int)(range?.NumColors ?? 0));
        }

        #endregion

        #region Attributes

        public int Get(PropertyAttribute attribute)
        {
            return attributes[IndexOf(attribute)];
        }

        /// <summary>
        /// Whether the attribute keeps its value when another is raised past what the credits allow.
        /// </summary>
        public bool IsLocked(PropertyAttribute attribute)
        {
            return locked[IndexOf(attribute)];
        }

        /// <summary>
        /// retail: CharGenState::LockAttribute
        /// </summary>
        public void SetLocked(PropertyAttribute attribute, bool isLocked)
        {
            locked[IndexOf(attribute)] = isLocked;
        }

        /// <summary>
        /// The most the attribute can be set to: what is left when the locked ones keep their values and the others fall to the least.
        /// retail: CharGenState::GetAbsRemainingCredits
        /// </summary>
        public int MaxFor(PropertyAttribute attribute)
        {
            var most = AttributeCredits;

            for (var i = 0; i < attributes.Length; i++)
            {
                if (i != IndexOf(attribute))
                    most -= locked[i] ? attributes[i] : MinAttribute;
            }

            return Math.Clamp(most, MinAttribute, MaxAttribute);
        }

        /// <summary>
        /// Sets an attribute, within its limits. If that spends more credits than there are, the others that aren't locked give way a point at a time.
        /// retail: gmCharGenMainUI::SetAttribValue, CharGenState::BalanceAttributes
        /// </summary>
        public void Set(PropertyAttribute attribute, int value)
        {
            var set = IndexOf(attribute);
            attributes[set] = Math.Clamp(value, MinAttribute, MaxFor(attribute));

            var excess = attributes.Sum() - AttributeCredits;

            while (excess > 0)
            {
                var taken = false;

                for (var step = 0; step < attributes.Length && excess > 0; step++)
                {
                    var other = (balanceFrom + step) % attributes.Length;

                    if (other == set || locked[other] || attributes[other] <= MinAttribute)
                        continue;

                    attributes[other]--;
                    excess--;
                    taken = true;

                    if (excess == 0)
                        balanceFrom = (balanceFrom + step + 1) % attributes.Length;
                }

                if (!taken)
                    break;
            }
        }

        #endregion

        #region Skills

        /// <summary>
        /// Every skill the dat file's table has, by name, with what it costs this heritage and how far it is trained.
        /// </summary>
        public IReadOnlyList<CreationSkill> Skills
        {
            get
            {
                return skillTable.SkillBaseHash
                    .Where(pair => pair.Key < levels.Length)
                    .Select(pair => new CreationSkill((Skill)pair.Key, pair.Value.Name, TrainedCost(pair.Key), SpecializedCost(pair.Key), levels[pair.Key]))
                    .OrderBy(skill => skill.Name, StringComparer.Ordinal).ToList();
            }
        }

        public SkillAdvancementClass GetSkillLevel(Skill skill)
        {
            return LevelOf((uint)skill);
        }

        /// <summary>
        /// Whether the skill can go to the level: there are the credits for it, and it doesn't go below what the heritage gives for nothing.
        /// retail: CharGenState::SetSkillLevel, and gmCharGenMainUI, which doesn't offer to lower a skill that cost nothing.
        /// </summary>
        public bool CanSetSkillLevel(Skill id, SkillAdvancementClass level)
        {
            var skill = (uint)id;

            if (skill >= levels.Length || levels[skill] == SkillAdvancementClass.Inactive || level < SkillAdvancementClass.Untrained || level > SkillAdvancementClass.Specialized)
                return false;

            return level >= FreeLevel(skill) && remainingSkillCredits + CostOf(skill, levels[skill]) - CostOf(skill, level) >= 0;
        }

        /// <summary>
        /// Trains, specializes or lowers a skill, giving back what its level cost and taking what the new one does.
        /// </summary>
        /// <returns>False if it can't go there, and then nothing changes.</returns>
        public bool SetSkillLevel(Skill id, SkillAdvancementClass level)
        {
            if (!CanSetSkillLevel(id, level))
                return false;

            var skill = (uint)id;
            remainingSkillCredits += CostOf(skill, levels[skill]) - CostOf(skill, level);
            levels[skill] = level;

            return true;
        }

        #endregion

        #region Professions

        /// <summary>
        /// Sets the attributes and skills to a profession's, and unlocks the attributes.
        /// retail: CharGenState::ApplyTemplate
        /// </summary>
        public void ApplyTemplate(int template)
        {
            if (template < 0 || template >= heritage.Templates.Count)
                throw new ArgumentOutOfRangeException(nameof(template));

            var chosen = heritage.Templates[template];
            ChosenTemplate = template;

            foreach (var attribute in Attributes)
                attributes[IndexOf(attribute)] = ValueIn(chosen, attribute);

            Array.Clear(locked);

            ResetSkills();

            foreach (var skill in chosen.NormalSkillsList)
            {
                if (LevelOf(skill) < SkillAdvancementClass.Trained)
                    SetSkillLevel((Skill)skill, SkillAdvancementClass.Trained);
            }

            foreach (var skill in chosen.PrimarySkillsList)
                SetSkillLevel((Skill)skill, SkillAdvancementClass.Specialized);
        }

        /// <summary>
        /// The profession the request names, which is the one the attributes and skills fit best and not the one last applied.
        /// It is 0, the one with nothing chosen, when none fits well.
        /// retail: CharGenState::FitTemplateToCharacter
        /// </summary>
        public int FittedTemplate()
        {
            var best = 0;
            var bestScore = 0.0;

            for (var i = 1; i < heritage.Templates.Count; i++)
            {
                var template = heritage.Templates[i];
                var total = 0;
                var shared = 0;

                foreach (var attribute in Attributes)
                {
                    var wanted = ValueIn(template, attribute);
                    total += wanted;
                    shared += Math.Min(Get(attribute), wanted);
                }

                var score = total > 0 ? Math.Pow((double)shared / total, 2.5) / 3 : 0.25;

                if (template.NormalSkillsList.Count > 0)
                    score += Math.Pow((double)template.NormalSkillsList.Count(skill => LevelOf(skill) >= SkillAdvancementClass.Trained) / template.NormalSkillsList.Count, 3.0) / 3;
                else
                    score += 0.3;

                if (template.PrimarySkillsList.Count > 0)
                {
                    // A skill that is only trained counts for half.
                    var points = template.PrimarySkillsList.Sum(skill => Math.Max(0, (int)LevelOf(skill) - 1));
                    score += Math.Pow((double)points / (2 * template.PrimarySkillsList.Count), 3.5) / 3;
                }
                else
                {
                    score += 0.45;
                }

                if (score > bestScore)
                {
                    best = i;
                    bestScore = score;
                }
            }

            return bestScore < 0.75 ? 0 : best;
        }

        #endregion

        /// <summary>
        /// The request that creates the character.
        /// retail: CharGenState::GetCharGenResult
        /// </summary>
        /// <param name="slot">
        /// The place, in the list the server sent, of the character that was selected when creation began, or -1 with none selected.
        /// retail: gmCharacterManagementUI sets CharGenState's slot as the selection changes.
        /// </param>
        public CharacterGenerationResult ToResult(int slot)
        {
            var appearance = new CharacterAppearance(
                (uint)GetFeature(AppearanceFeature.Eyes),
                (uint)GetFeature(AppearanceFeature.Nose),
                (uint)GetFeature(AppearanceFeature.Mouth),
                (uint)GetFeature(AppearanceFeature.HairColor),
                (uint)GetFeature(AppearanceFeature.EyeColor),
                (uint)GetFeature(AppearanceFeature.HairStyle),
                (uint)gearStyles[(int)GearSlot.Headgear], ColorTemplate(GearSlot.Headgear),
                (uint)gearStyles[(int)GearSlot.Shirt], ColorTemplate(GearSlot.Shirt),
                (uint)gearStyles[(int)GearSlot.Trousers], ColorTemplate(GearSlot.Trousers),
                (uint)gearStyles[(int)GearSlot.Footwear], ColorTemplate(GearSlot.Footwear),
                SkinShade, HairShade,
                gearShades[(int)GearSlot.Headgear], gearShades[(int)GearSlot.Shirt], gearShades[(int)GearSlot.Trousers], gearShades[(int)GearSlot.Footwear]);

            return new CharacterGenerationResult(
                Heritage, (uint)Gender, appearance, FittedTemplate(),
                (uint)Get(PropertyAttribute.Strength), (uint)Get(PropertyAttribute.Endurance), (uint)Get(PropertyAttribute.Coordination),
                (uint)Get(PropertyAttribute.Quickness), (uint)Get(PropertyAttribute.Focus), (uint)Get(PropertyAttribute.Self),
                (uint)slot, ClassId(), (SkillAdvancementClass[])levels.Clone(), Name, (uint)StartArea, IsAdmin: false, IsEnvoy: false);
        }

        private List<GearCG> Gear(GearSlot slot)
        {
            switch (slot)
            {
                case GearSlot.Headgear: return sex.HeadgearList;
                case GearSlot.Shirt: return sex.ShirtList;
                case GearSlot.Trousers: return sex.PantsList;
                default: return sex.FootwearList;
            }
        }

        // retail: CharGenState::GetCharGenResult sends 0 for a color that isn't in the style's list.
        private uint ColorTemplate(GearSlot slot)
        {
            var choices = gearColorChoices[(int)slot];
            var choice = gearColors[(int)slot];

            return choice >= 0 && choice < choices.Count ? (uint)choices[choice] : 0;
        }

        private uint ClassId()
        {
            var kind = Heritage == HeritageGroup.Olthoi ? OlthoiClass : Heritage == HeritageGroup.OlthoiAcid ? OlthoiAcidClass : HumanClass;
            return portal.ReadFromDat<DidMapper>(ClassMapper).ClientEnumToID[kind];
        }

        // retail: CharGenState::ConstrainAllByGender keeps each choice within the new gender's lists.
        private void ConstrainAppearance()
        {
            foreach (var feature in Enum.GetValues<AppearanceFeature>())
                features[(int)feature] = Math.Clamp(features[(int)feature], 0, Math.Max(0, FeatureCount(feature) - 1));

            foreach (var slot in Enum.GetValues<GearSlot>())
            {
                var least = slot == GearSlot.Headgear ? -1 : 0;
                gearStyles[(int)slot] = Math.Clamp(gearStyles[(int)slot], least, Math.Max(least, GearStyleCount(slot) - 1));
                ListGearColors(slot);
            }
        }

        private void ListGearColors(GearSlot slot)
        {
            var choices = gearColorChoices[(int)slot];
            var style = gearStyles[(int)slot];
            choices.Clear();

            if (style >= 0 && style < GearStyleCount(slot))
            {
                var table = portal.ReadFromDat<ClothingTable>(Gear(slot)[style].ClothingTable);

                foreach (var color in sex.ClothingColorsList)
                {
                    if (table.ClothingSubPalEffects.TryGetValue(color, out var effect) && effect.CloSubPalettes.Count > 0)
                        choices.Add((PaletteTemplate)color);
                }
            }

            gearColors[(int)slot] = Math.Clamp(gearColors[(int)slot], 0, Math.Max(0, choices.Count - 1));
        }

        // An attribute's place in the arrays here, which are in the order of <see cref="Attributes"/>.
        private static int IndexOf(PropertyAttribute attribute)
        {
            for (var i = 0; i < Attributes.Count; i++)
            {
                if (Attributes[i] == attribute)
                    return i;
            }

            throw new ArgumentOutOfRangeException(nameof(attribute));
        }

        private static int ValueIn(TemplateCG template, PropertyAttribute attribute)
        {
            switch (attribute)
            {
                case PropertyAttribute.Strength: return (int)template.Strength;
                case PropertyAttribute.Endurance: return (int)template.Endurance;
                case PropertyAttribute.Coordination: return (int)template.Coordination;
                case PropertyAttribute.Quickness: return (int)template.Quickness;
                case PropertyAttribute.Focus: return (int)template.Focus;
                default: return (int)template.Self;
            }
        }

        private SkillAdvancementClass LevelOf(uint skill)
        {
            return skill < levels.Length ? levels[skill] : SkillAdvancementClass.Inactive;
        }

        // retail: ACCharGenData::GetSkillTrainedCost and GetSkillSpecializedCost take the heritage's own cost for a skill before the skill table's.
        private int TrainedCost(uint skill)
        {
            foreach (var own in heritage.Skills)
            {
                if (own.SkillNum == skill)
                    return own.NormalCost;
            }

            return skillTable.SkillBaseHash[skill].TrainedCost;
        }

        private int SpecializedCost(uint skill)
        {
            foreach (var own in heritage.Skills)
            {
                if (own.SkillNum == skill)
                    return own.PrimaryCost;
            }

            return skillTable.SkillBaseHash[skill].SpecializedCost;
        }

        private int CostOf(uint skill, SkillAdvancementClass level)
        {
            return level == SkillAdvancementClass.Trained ? TrainedCost(skill) : level == SkillAdvancementClass.Specialized ? SpecializedCost(skill) : 0;
        }

        // The level a skill has before any credit is spent: one that costs nothing to train starts trained.
        private SkillAdvancementClass FreeLevel(uint skill)
        {
            if (TrainedCost(skill) > 0)
                return SkillAdvancementClass.Untrained;

            return SpecializedCost(skill) > 0 ? SkillAdvancementClass.Trained : SkillAdvancementClass.Specialized;
        }

        // retail: CharGenState::ResetSkillLevels
        private void ResetSkills()
        {
            remainingSkillCredits = SkillCredits;
            Array.Clear(levels);

            foreach (var skill in skillTable.SkillBaseHash.Keys)
            {
                if (skill > 0 && skill < levels.Length && TrainedCost(skill) >= 0 && SpecializedCost(skill) >= 0)
                    levels[skill] = FreeLevel(skill);
            }
        }

        private uint PaletteOf(uint paletteSet, double shade)
        {
            return portal.ReadFromDat<PaletteSet>(paletteSet).GetPaletteID(shade);
        }

        private uint AverageColor(uint paletteId, int offset, int count)
        {
            var colors = portal.ReadFromDat<Palette>(paletteId).Colors;

            if (offset >= colors.Count)
                offset = 0;
            if (count <= 0 || offset + count > colors.Count)
                count = colors.Count - offset;
            if (count <= 0)
                return 0;

            long red = 0, green = 0, blue = 0;

            for (var i = offset; i < offset + count; i++)
            {
                red += (colors[i] >> 16) & 0xFF;
                green += (colors[i] >> 8) & 0xFF;
                blue += colors[i] & 0xFF;
            }

            return (uint)((red / count) << 16 | (green / count) << 8 | (blue / count));
        }

        private static int Wrap(int value, int least, int count)
        {
            if (count <= 0)
                return least < 0 ? least : 0;

            var size = count - least;
            return least + (((value - least) % size) + size) % size;
        }
    }
}
