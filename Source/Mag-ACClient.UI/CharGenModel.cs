using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// Retail character-creation attribute enum order (Quickness = 3, Coordination = 4).
    /// </summary>
    public enum CharGenAttr
    {
        Strength = 1,
        Endurance = 2,
        Quickness = 3,
        Coordination = 4,
        Focus = 5,
        Self = 6
    }

    public enum CharGenPage
    {
        Heritage = 1,
        Profession = 2,
        Skills = 3,
        Appearance = 4,
        Town = 5,
        Summary = 6
    }

    /// <summary>
    /// Pure DAT-driven retail EoR character creation model: heritage, gender, templates, attribute balancing,
    /// skill credits, clothing/face appearance, starter town, name formatting, and wire result assembly.
    /// </summary>
    public sealed class CharGenModel
    {
        public const int DefaultTotalNumSkills = 55;
        public const int AttrMin = 10;
        public const int AttrMax = 100;
        public const int DefaultAttr = 50;
        public const int NameMaxChars = 32;
        public const uint HumanFallbackSetupId = 0x02000054u;
        public const uint HeritageGearKnight = 6u;
        public const uint HeritageTumerok = 7u;
        public const uint HeritageOlthoi = 12u;
        public const uint HeritageOlthoiAcid = 13u;

        private const uint MasterDidMapperId = 0x25000000u;
        private const uint WeenieClassMapperEnum = 12u;
        private const uint EnumClassHuman = 0x10000003u;
        private const uint EnumClassHumanAdmin = 0x10000004u;
        private const uint EnumClassOlthoiSoldier = 0x10000090u;
        private const uint EnumClassOlthoiSpitter = 0x10000091u;
        private const uint EnumClassOlthoiSoldierAdmin = 0x10000092u;
        private const uint EnumClassOlthoiSpitterAdmin = 0x10000093u;

        // Retail enum order used by absolute-remaining-credits calculations.
        public static readonly CharGenAttr[] AllAttributes =
        {
            CharGenAttr.Strength,
            CharGenAttr.Endurance,
            CharGenAttr.Quickness,
            CharGenAttr.Coordination,
            CharGenAttr.Focus,
            CharGenAttr.Self
        };

        // Retail display & round-robin balancing order (Coordination before Quickness).
        public static readonly CharGenAttr[] BalanceOrder =
        {
            CharGenAttr.Strength,
            CharGenAttr.Endurance,
            CharGenAttr.Coordination,
            CharGenAttr.Quickness,
            CharGenAttr.Focus,
            CharGenAttr.Self
        };

        private static readonly string[] NameCasePrefixes =
        {
            "de", "di", "du", "fitz", "le", "la", "mac", "mc", "von", "van"
        };

        private readonly CharGen charGen;
        private readonly SkillTable skillTable;
        private readonly Func<uint, ClothingTable> loadClothing;
        private readonly Func<uint, PaletteSet> loadPaletteSet;
        private readonly ClientFeatureFlags flags;

        private readonly int[] attributeValues = { AttrMin, AttrMin, AttrMin, AttrMin, AttrMin, AttrMin };
        private readonly bool[] attributeLocks = new bool[7];
        private readonly SkillAdvancementClass[] skillLevels;
        private uint balanceStart = (uint)CharGenAttr.Strength;

        private readonly List<uint> headgearPaletteTemplateIds = new List<uint>();
        private readonly List<uint> shirtPaletteTemplateIds = new List<uint>();
        private readonly List<uint> trousersPaletteTemplateIds = new List<uint>();
        private readonly List<uint> footwearPaletteTemplateIds = new List<uint>();
        private readonly List<uint> headgearPalSetIds = new List<uint>();
        private readonly List<uint> shirtPalSetIds = new List<uint>();
        private readonly List<uint> trousersPalSetIds = new List<uint>();
        private readonly List<uint> footwearPalSetIds = new List<uint>();

        public int TotalNumSkills { get; }
        public IReadOnlyList<uint> AvailableHeritages { get; }
        public uint HeritageGroup { get; private set; }
        public uint Gender { get; private set; }
        public int TemplateIndex { get; private set; } = -1;
        public int TotalAttributeCredits { get; private set; } = 330;
        public int RemainingAttributeCredits { get; private set; } = 270;
        public int TotalSkillCredits { get; private set; } = 52;
        public int RemainingSkillCredits { get; private set; } = 52;
        public uint StartArea { get; private set; }
        public string Name { get; private set; } = string.Empty;
        public int AppearanceVersion { get; private set; }

        public int EyesStrip { get; private set; }
        public int NoseStrip { get; private set; }
        public int MouthStrip { get; private set; }
        public int HairColor { get; private set; }
        public int EyeColor { get; private set; }
        public int HairStyle { get; private set; }
        public int HeadgearStyle { get; private set; } = -1;
        public int HeadgearColor { get; private set; }
        public int ShirtStyle { get; private set; }
        public int ShirtColor { get; private set; }
        public int TrousersStyle { get; private set; }
        public int TrousersColor { get; private set; }
        public int FootwearStyle { get; private set; }
        public int FootwearColor { get; private set; }

        public double SkinShade { get; private set; } = 0.5;
        public double HairShade { get; private set; } = 0.5;
        public double HeadgearShade { get; private set; } = 0.5;
        public double ShirtShade { get; private set; } = 0.5;
        public double TrousersShade { get; private set; } = 0.5;
        public double FootwearShade { get; private set; } = 0.5;

        public IReadOnlyList<uint> HeadgearPaletteTemplates => headgearPaletteTemplateIds;
        public IReadOnlyList<uint> ShirtPaletteTemplates => shirtPaletteTemplateIds;
        public IReadOnlyList<uint> TrousersPaletteTemplates => trousersPaletteTemplateIds;
        public IReadOnlyList<uint> FootwearPaletteTemplates => footwearPaletteTemplateIds;
        public IReadOnlyList<uint> HeadgearPalSetIds => headgearPalSetIds;
        public IReadOnlyList<uint> ShirtPalSetIds => shirtPalSetIds;
        public IReadOnlyList<uint> TrousersPalSetIds => trousersPalSetIds;
        public IReadOnlyList<uint> FootwearPalSetIds => footwearPalSetIds;

        public bool IsOlthoi => HeritageGroup == HeritageOlthoi || HeritageGroup == HeritageOlthoiAcid;
        public bool IsGearKnight => HeritageGroup == HeritageGearKnight;
        public CharGen CharGenTable => charGen;
        public SkillTable SkillTable => skillTable;

        public HeritageGroupCG CurrentHeritage =>
            charGen.HeritageGroups.TryGetValue(HeritageGroup, out var hg) ? hg : null;

        public SexCG CurrentSex =>
            CurrentHeritage != null && CurrentHeritage.Genders.TryGetValue((int)Gender, out var sx) ? sx : null;

        public CharGenModel(
            CharGen charGen,
            SkillTable skillTable,
            Func<uint, ClothingTable> loadClothing = null,
            Func<uint, PaletteSet> loadPaletteSet = null,
            ClientFeatureFlags flags = null)
        {
            this.charGen = charGen ?? throw new ArgumentNullException(nameof(charGen));
            this.skillTable = skillTable ?? throw new ArgumentNullException(nameof(skillTable));
            this.loadClothing = loadClothing ?? DefaultLoadClothing;
            this.loadPaletteSet = loadPaletteSet ?? DefaultLoadPaletteSet;
            this.flags = flags ?? ClientFeatureFlags.CreateRetail();

            // Retail CharGenState::CharGenState computes totalNumSkills = max(SkillTable key) + 1.
            var maxSkillId = 0u;
            foreach (var key in skillTable.SkillBaseHash.Keys)
                if (key > maxSkillId)
                    maxSkillId = key;
            TotalNumSkills = maxSkillId > 0 ? (int)maxSkillId + 1 : DefaultTotalNumSkills;
            skillLevels = new SkillAdvancementClass[TotalNumSkills];

            AvailableHeritages = charGen.HeritageGroups
                .Where(kv => kv.Value != null && kv.Value.Genders.Count > 0)
                .Select(kv => kv.Key)
                .OrderBy(k => k)
                .ToList();

            if (AvailableHeritages.Count > 0)
                SetHeritage(AvailableHeritages[0]);
        }

        public static CharGenModel FromDats(ClientFeatureFlags flags = null)
        {
            var portal = DatManager.PortalDat;
            if (portal == null || !portal.AllFiles.ContainsKey(CharGen.FILE_ID) || !portal.AllFiles.ContainsKey(SkillTable.FILE_ID))
                return null;

            var cg = portal.ReadFromDat<CharGen>(CharGen.FILE_ID);
            var skills = portal.ReadFromDat<SkillTable>(SkillTable.FILE_ID);
            return new CharGenModel(cg, skills, DefaultLoadClothing, DefaultLoadPaletteSet, flags);
        }

        private static ClothingTable DefaultLoadClothing(uint id)
        {
            if (id == 0 || DatManager.PortalDat == null || !DatManager.PortalDat.AllFiles.ContainsKey(id))
                return null;
            return DatManager.PortalDat.ReadFromDat<ClothingTable>(id);
        }

        private static PaletteSet DefaultLoadPaletteSet(uint id)
        {
            if (id == 0 || DatManager.PortalDat == null || !DatManager.PortalDat.AllFiles.ContainsKey(id))
                return null;
            return DatManager.PortalDat.ReadFromDat<PaletteSet>(id);
        }

        public void Reset()
        {
            Name = string.Empty;
            Array.Clear(attributeLocks, 0, attributeLocks.Length);
            balanceStart = (uint)CharGenAttr.Strength;
            TemplateIndex = -1;
            EyesStrip = 0;
            NoseStrip = 0;
            MouthStrip = 0;
            HairColor = 0;
            EyeColor = 0;
            HairStyle = 0;
            HeadgearStyle = -1;
            HeadgearColor = 0;
            ShirtStyle = 0;
            ShirtColor = 0;
            TrousersStyle = 0;
            TrousersColor = 0;
            FootwearStyle = 0;
            FootwearColor = 0;
            SkinShade = 0.5;
            HairShade = 0.5;
            HeadgearShade = 0.5;
            ShirtShade = 0.5;
            TrousersShade = 0.5;
            FootwearShade = 0.5;
            AppearanceVersion++;
        }

        public bool SetHeritage(uint heritageId, Random rng = null)
        {
            if (!charGen.HeritageGroups.TryGetValue(heritageId, out var hg) || hg.Genders.Count == 0)
                return false;

            HeritageGroup = heritageId;
            TotalAttributeCredits = (int)hg.AttributeCredits;
            TotalSkillCredits = (int)hg.SkillCredits;

            var desiredGender = (int)Gender;
            if (!hg.Genders.ContainsKey(desiredGender))
                desiredGender = hg.Genders.Keys.OrderBy(k => k).First();
            Gender = (uint)desiredGender;

            ConstrainAppearanceToSex();

            if (rng != null)
                RandomizeStartArea(rng);
            else
            {
                var towns = GetAvailableStartAreas();
                StartArea = towns.Count > 0 ? (uint)towns[0] : 0u;
            }

            // Retail CharGenState::SetHeritageGroup preserves the current template index across non-Olthoi heritages.
            if (IsOlthoi)
                ApplyTemplate(0);
            else if (TemplateIndex >= 0 && TemplateIndex < hg.Templates.Count)
                ApplyTemplate(TemplateIndex);
            else if (hg.Templates.Count > 1)
                ApplyTemplate(1);
            else
                ApplyTemplate(0);

            AppearanceVersion++;
            return true;
        }

        public bool SetGender(uint genderId)
        {
            var hg = CurrentHeritage;
            if (hg == null || !hg.Genders.ContainsKey((int)genderId))
                return false;

            Gender = genderId;
            ConstrainAppearanceToSex();
            AppearanceVersion++;
            return true;
        }

        public IReadOnlyList<int> GetGenderKeys()
        {
            var hg = CurrentHeritage;
            return hg == null ? Array.Empty<int>() : hg.Genders.Keys.OrderBy(k => k).ToList();
        }

        public int GetAttribute(CharGenAttr attr) => attributeValues[(int)attr - 1];

        public int GetAttributeByEnumId(uint enumId) => enumId switch
        {
            1 => GetAttribute(CharGenAttr.Strength),
            2 => GetAttribute(CharGenAttr.Endurance),
            3 => GetAttribute(CharGenAttr.Quickness),
            4 => GetAttribute(CharGenAttr.Coordination),
            5 => GetAttribute(CharGenAttr.Focus),
            6 => GetAttribute(CharGenAttr.Self),
            _ => 0
        };

        public bool IsLocked(CharGenAttr attr) => attributeLocks[(int)attr];

        public void SetLocked(CharGenAttr attr, bool locked) => attributeLocks[(int)attr] = locked;

        public void ToggleLock(CharGenAttr attr) => attributeLocks[(int)attr] = !attributeLocks[(int)attr];

        /// <summary>
        /// Budget remaining when locked attributes and <paramref name="exclude"/> are charged at their current values and all other unlocked attributes at <see cref="AttrMin"/>.
        /// </summary>
        public int GetAbsRemainingCredits(CharGenAttr? exclude)
        {
            var remaining = TotalAttributeCredits;
            foreach (var a in AllAttributes)
                remaining -= IsLocked(a) || exclude == a ? GetAttribute(a) : AttrMin;
            return remaining;
        }

        public int SetAttribute(CharGenAttr attr, int value, bool balance = true)
        {
            if (balance && IsLocked(attr))
                return GetAttribute(attr);

            value = Math.Clamp(value, AttrMin, AttrMax);
            var current = GetAttribute(attr);
            if (value > current)
            {
                var headroom = GetAbsRemainingCredits(attr);
                if (headroom <= 0)
                    return current;
                if (balance)
                    value = Math.Min(value, current + headroom);
            }

            attributeValues[(int)attr - 1] = value;
            if (balance)
                BalanceAttributes(attr);
            RecomputeRemainingAttributes();
            return GetAttribute(attr);
        }

        private void BalanceAttributes(CharGenAttr? exclude)
        {
            var over = SumAttributes() - TotalAttributeCredits;
            if (over <= 0)
                return;

            var start = 0;
            for (var k = 0; k < BalanceOrder.Length; k++)
                if ((uint)BalanceOrder[k] == balanceStart)
                {
                    start = k;
                    break;
                }

            var i = start;
            while (over > 0)
            {
                var moved = false;
                for (var step = 0; step < BalanceOrder.Length; step++)
                {
                    var a = BalanceOrder[i];
                    i = (i + 1) % BalanceOrder.Length;
                    if (a == exclude || IsLocked(a) || GetAttribute(a) <= AttrMin)
                        continue;

                    attributeValues[(int)a - 1]--;
                    moved = true;
                    over--;
                    if (over <= 0)
                    {
                        balanceStart = (uint)BalanceOrder[i];
                        RecomputeRemainingAttributes();
                        return;
                    }
                }
                if (!moved)
                    break;
            }
            RecomputeRemainingAttributes();
        }

        private int SumAttributes()
        {
            var sum = 0;
            for (var i = 0; i < attributeValues.Length; i++)
                sum += attributeValues[i];
            return sum;
        }

        private void RecomputeRemainingAttributes() =>
            RemainingAttributeCredits = TotalAttributeCredits - SumAttributes();

        public void ApplyDefaultTemplate()
        {
            Array.Clear(attributeLocks, 0, attributeLocks.Length);
            for (var i = 0; i < attributeValues.Length; i++)
                attributeValues[i] = AttrMin;
            RecomputeRemainingAttributes();

            foreach (var a in BalanceOrder)
            {
                var headroom = GetAbsRemainingCredits(a);
                if (headroom > 0)
                {
                    attributeValues[(int)a - 1] = Math.Min(DefaultAttr, AttrMin + headroom);
                    RecomputeRemainingAttributes();
                }
            }
            ResetSkillLevels();
        }

        public void ApplyTemplate(int templateIndex)
        {
            Array.Clear(attributeLocks, 0, attributeLocks.Length);
            if (IsOlthoi)
                templateIndex = 0;

            TemplateIndex = templateIndex;
            var hg = CurrentHeritage;
            if (hg == null || templateIndex < 0 || templateIndex >= hg.Templates.Count)
                return;

            var t = hg.Templates[templateIndex];
            var tmplSum = t.Strength + t.Endurance + t.Coordination + t.Quickness + t.Focus + t.Self;
            if (tmplSum == 0)
            {
                ApplyDefaultTemplate();
                return;
            }

            SetAttribute(CharGenAttr.Strength, (int)t.Strength, balance: false);
            SetAttribute(CharGenAttr.Endurance, (int)t.Endurance, balance: false);
            SetAttribute(CharGenAttr.Coordination, (int)t.Coordination, balance: false);
            SetAttribute(CharGenAttr.Quickness, (int)t.Quickness, balance: false);
            SetAttribute(CharGenAttr.Focus, (int)t.Focus, balance: false);
            SetAttribute(CharGenAttr.Self, (int)t.Self, balance: false);

            ResetSkillLevels();
            foreach (var s in t.NormalSkillsList)
                SetSkillLevel(s, SkillAdvancementClass.Trained);

            foreach (var s in t.PrimarySkillsList)
                SetSkillLevel(s, SkillAdvancementClass.Specialized);
        }

        /// <summary>
        /// Retail CharGenState::FitTemplateToCharacter scoring across templates 1..n-1; falls back to 0 (Custom) below 0.75.
        /// </summary>
        public int FitTemplateToCharacter()
        {
            var hg = CurrentHeritage;
            if (hg == null || Gender == 0 || hg.Templates.Count == 0)
                return 0;

            var best = 0;
            var bestScore = 0.0;
            for (var i = 1; i < hg.Templates.Count; i++)
            {
                var t = hg.Templates[i];
                var tmpl = new[]
                {
                    (int)t.Strength, (int)t.Endurance, (int)t.Coordination,
                    (int)t.Quickness, (int)t.Focus, (int)t.Self
                };
                var mine = new[]
                {
                    GetAttribute(CharGenAttr.Strength), GetAttribute(CharGenAttr.Endurance), GetAttribute(CharGenAttr.Coordination),
                    GetAttribute(CharGenAttr.Quickness), GetAttribute(CharGenAttr.Focus), GetAttribute(CharGenAttr.Self)
                };

                var total = tmpl.Sum();
                double score;
                if (total < 1)
                    score = 0.25;
                else
                {
                    var matched = 0;
                    for (var k = 0; k < 6; k++)
                        matched += Math.Min(tmpl[k], mine[k]);
                    score = Math.Pow((double)matched / total, 2.5) / 3.0;
                }

                if (t.NormalSkillsList.Count > 0)
                {
                    var hit = 0;
                    foreach (var s in t.NormalSkillsList)
                        if ((int)GetSkillLevel(s) >= (int)SkillAdvancementClass.Trained)
                            hit++;
                    score += Math.Pow((double)hit / t.NormalSkillsList.Count, 3.0) / 3.0;
                }
                else
                    score += 0.3;

                if (t.PrimarySkillsList.Count > 0)
                {
                    var hit = 0;
                    foreach (var s in t.PrimarySkillsList)
                    {
                        var lvl = GetSkillLevel(s);
                        if (lvl == SkillAdvancementClass.Trained)
                            hit += 1;
                        else if (lvl == SkillAdvancementClass.Specialized)
                            hit += 2;
                    }
                    score += Math.Pow((double)hit / (t.PrimarySkillsList.Count * 2), 3.5) / 3.0;
                }
                else
                    score += 0.45;

                if (bestScore < score)
                {
                    bestScore = score;
                    best = i;
                }
            }

            if (bestScore < 0.75)
                best = 0;
            TemplateIndex = best;
            return best;
        }

        public (int TrainedCost, int SpecializedCost) GetSkillCosts(uint skillId)
        {
            var trained = -1;
            var specialized = -1;
            if (skillTable.SkillBaseHash.TryGetValue(skillId, out var sb))
            {
                trained = sb.TrainedCost;
                specialized = sb.SpecializedCost;
            }

            var hg = CurrentHeritage;
            if (hg != null)
                foreach (var ov in hg.Skills)
                    if (ov.SkillNum == skillId)
                    {
                        trained = ov.NormalCost;
                        specialized = ov.PrimaryCost;
                        break;
                    }
            return (trained, specialized);
        }

        public SkillAdvancementClass GetDefaultSkillClass(uint skillId)
        {
            if (!skillTable.SkillBaseHash.TryGetValue(skillId, out var sb) || string.IsNullOrEmpty(sb.Name))
                return SkillAdvancementClass.Inactive;

            var (trained, specialized) = GetSkillCosts(skillId);
            if (trained < 0 || specialized < 0)
                return SkillAdvancementClass.Inactive;
            if (trained < 1)
                return specialized < 1 ? SkillAdvancementClass.Specialized : SkillAdvancementClass.Trained;
            return SkillAdvancementClass.Untrained;
        }

        public SkillAdvancementClass GetSkillLevel(uint skillId) =>
            skillId < TotalNumSkills ? skillLevels[skillId] : SkillAdvancementClass.Inactive;

        public void ResetSkillLevels()
        {
            skillLevels[0] = SkillAdvancementClass.Inactive;
            for (var i = 1u; i < TotalNumSkills; i++)
                skillLevels[i] = GetDefaultSkillClass(i);
            UpdateRemainingSkillCredits();
        }

        public bool SetSkillLevel(uint skillId, SkillAdvancementClass level)
        {
            if (skillId == 0 || skillId >= TotalNumSkills || level == SkillAdvancementClass.Inactive)
                return false;

            var def = GetDefaultSkillClass(skillId);
            if (def == SkillAdvancementClass.Inactive || level < def)
                return false;

            var (trained, specialized) = GetSkillCosts(skillId);
            var oldCost = SkillCost(skillLevels[skillId], trained, specialized);
            var newCost = SkillCost(level, trained, specialized);
            var nextRemaining = RemainingSkillCredits + oldCost - newCost;
            if (nextRemaining < 0)
                return false;

            skillLevels[skillId] = level;
            RemainingSkillCredits = nextRemaining;
            return true;
        }

        public bool UpgradeSkill(uint skillId)
        {
            var cur = GetSkillLevel(skillId);
            if (cur == SkillAdvancementClass.Untrained)
                return SetSkillLevel(skillId, SkillAdvancementClass.Trained);
            if (cur == SkillAdvancementClass.Trained)
                return SetSkillLevel(skillId, SkillAdvancementClass.Specialized);
            return false;
        }

        public bool DowngradeSkill(uint skillId)
        {
            var cur = GetSkillLevel(skillId);
            if (cur == SkillAdvancementClass.Specialized)
                return SetSkillLevel(skillId, SkillAdvancementClass.Trained);
            if (cur == SkillAdvancementClass.Trained)
                return SetSkillLevel(skillId, SkillAdvancementClass.Untrained);
            return false;
        }

        public void UpdateRemainingSkillCredits()
        {
            var used = 0;
            for (var i = 1u; i < TotalNumSkills; i++)
            {
                var (trained, specialized) = GetSkillCosts(i);
                used += SkillCost(skillLevels[i], trained, specialized);
            }
            RemainingSkillCredits = TotalSkillCredits - used;
        }

        private static int SkillCost(SkillAdvancementClass cls, int trained, int specialized) => cls switch
        {
            SkillAdvancementClass.Trained => trained,
            SkillAdvancementClass.Specialized => specialized,
            _ => 0
        };

        public IReadOnlyList<uint> GetAvailableSkills()
        {
            var list = new List<uint>();
            for (var i = 1u; i < TotalNumSkills; i++)
                if (GetDefaultSkillClass(i) != SkillAdvancementClass.Inactive)
                    list.Add(i);
            list.Sort((a, b) => string.Compare(GetSkillName(a), GetSkillName(b), StringComparison.OrdinalIgnoreCase));
            return list;
        }

        public string GetSkillName(uint skillId) =>
            skillTable.SkillBaseHash.TryGetValue(skillId, out var sb) && !string.IsNullOrEmpty(sb.Name)
                ? sb.Name
                : ((Skill)skillId).ToString();

        /// <summary>
        /// Retail summary skill score: floor((x*a1 + y*a2 + w) / z + 0.5) + training bonus (+5 trained, +10 specialized).
        /// </summary>
        public int ComputeSkillScore(uint skillId)
        {
            if (!skillTable.SkillBaseHash.TryGetValue(skillId, out var sb))
                return 0;

            var level = GetSkillLevel(skillId);
            if ((uint)level < sb.MinLevel)
                return 0;

            var f = sb.Formula;
            if (f == null || f.Z == 0)
                return 0;

            var a1 = GetAttributeByEnumId(f.Attr1);
            var a2 = GetAttributeByEnumId(f.Attr2);
            var raw = (int)Math.Floor((f.X * (double)a1 + f.Y * (double)a2 + f.W) / f.Z + 0.5);
            return level switch
            {
                SkillAdvancementClass.Trained => raw + 5,
                SkillAdvancementClass.Specialized => raw + 10,
                _ => raw
            };
        }

        public void SetHairStyle(int style)
        {
            var sx = CurrentSex;
            if (sx == null || sx.HairStyleList.Count == 0)
                return;
            HairStyle = WrapIndex(style, sx.HairStyleList.Count);
            AppearanceVersion++;
        }

        public void SetHairColor(int color)
        {
            var sx = CurrentSex;
            if (sx == null || sx.HairColorList.Count == 0)
                return;
            HairColor = WrapIndex(color, sx.HairColorList.Count);
            AppearanceVersion++;
        }

        public void SetEyesStrip(int strip)
        {
            var sx = CurrentSex;
            if (sx == null || sx.EyeStripList.Count == 0)
                return;
            EyesStrip = WrapIndex(strip, sx.EyeStripList.Count);
            AppearanceVersion++;
        }

        public void SetEyeColor(int color)
        {
            var sx = CurrentSex;
            if (sx == null || sx.EyeColorList.Count == 0)
                return;
            EyeColor = WrapIndex(color, sx.EyeColorList.Count);
            AppearanceVersion++;
        }

        public void SetNoseStrip(int strip)
        {
            var sx = CurrentSex;
            if (sx == null || sx.NoseStripList.Count == 0)
                return;
            NoseStrip = WrapIndex(strip, sx.NoseStripList.Count);
            AppearanceVersion++;
        }

        public void SetMouthStrip(int strip)
        {
            var sx = CurrentSex;
            if (sx == null || sx.MouthStripList.Count == 0)
                return;
            MouthStrip = WrapIndex(strip, sx.MouthStripList.Count);
            AppearanceVersion++;
        }

        public void SetSkinShade(double shade)
        {
            SkinShade = Math.Clamp(shade, 0.0, 1.0);
            AppearanceVersion++;
        }

        public void SetHairShade(double shade)
        {
            HairShade = Math.Clamp(shade, 0.0, 1.0);
            AppearanceVersion++;
        }

        public void SetHeadgearStyle(int style)
        {
            var sx = CurrentSex;
            if (sx == null || sx.HeadgearList.Count == 0)
            {
                HeadgearStyle = -1;
                headgearPaletteTemplateIds.Clear();
                return;
            }
            // -1 represents "no headgear" (sent as uint.MaxValue on the wire).
            if (style < -1)
                style = sx.HeadgearList.Count - 1;
            else if (style >= sx.HeadgearList.Count)
                style = -1;
            HeadgearStyle = style;
            RefreshClothingColors(sx.HeadgearList, HeadgearStyle, sx.ClothingColorsList, headgearPaletteTemplateIds, headgearPalSetIds, out var clampedColor, HeadgearColor);
            HeadgearColor = clampedColor;
            AppearanceVersion++;
        }

        public void SetHeadgearColor(int color)
        {
            if (headgearPaletteTemplateIds.Count == 0)
                return;
            HeadgearColor = WrapIndex(color, headgearPaletteTemplateIds.Count);
            AppearanceVersion++;
        }

        public void SetHeadgearShade(double shade)
        {
            HeadgearShade = Math.Clamp(shade, 0.0, 1.0);
            AppearanceVersion++;
        }

        public void SetShirtStyle(int style)
        {
            var sx = CurrentSex;
            if (sx == null || sx.ShirtList.Count == 0)
            {
                ShirtStyle = -1;
                shirtPaletteTemplateIds.Clear();
                shirtPalSetIds.Clear();
                return;
            }
            ShirtStyle = WrapIndex(style, sx.ShirtList.Count);
            RefreshClothingColors(sx.ShirtList, ShirtStyle, sx.ClothingColorsList, shirtPaletteTemplateIds, shirtPalSetIds, out var clampedColor, ShirtColor);
            ShirtColor = clampedColor;
            AppearanceVersion++;
        }

        public void SetShirtColor(int color)
        {
            if (shirtPaletteTemplateIds.Count == 0)
                return;
            ShirtColor = WrapIndex(color, shirtPaletteTemplateIds.Count);
            AppearanceVersion++;
        }

        public void SetShirtShade(double shade)
        {
            ShirtShade = Math.Clamp(shade, 0.0, 1.0);
            AppearanceVersion++;
        }

        public void SetTrousersStyle(int style)
        {
            var sx = CurrentSex;
            if (sx == null || sx.PantsList.Count == 0)
            {
                TrousersStyle = -1;
                trousersPaletteTemplateIds.Clear();
                trousersPalSetIds.Clear();
                return;
            }
            TrousersStyle = WrapIndex(style, sx.PantsList.Count);
            RefreshClothingColors(sx.PantsList, TrousersStyle, sx.ClothingColorsList, trousersPaletteTemplateIds, trousersPalSetIds, out var clampedColor, TrousersColor);
            TrousersColor = clampedColor;
            AppearanceVersion++;
        }

        public void SetTrousersColor(int color)
        {
            if (trousersPaletteTemplateIds.Count == 0)
                return;
            TrousersColor = WrapIndex(color, trousersPaletteTemplateIds.Count);
            AppearanceVersion++;
        }

        public void SetTrousersShade(double shade)
        {
            TrousersShade = Math.Clamp(shade, 0.0, 1.0);
            AppearanceVersion++;
        }

        public void SetFootwearStyle(int style)
        {
            var sx = CurrentSex;
            if (sx == null || sx.FootwearList.Count == 0)
            {
                FootwearStyle = -1;
                footwearPaletteTemplateIds.Clear();
                footwearPalSetIds.Clear();
                return;
            }
            FootwearStyle = WrapIndex(style, sx.FootwearList.Count);
            RefreshClothingColors(sx.FootwearList, FootwearStyle, sx.ClothingColorsList, footwearPaletteTemplateIds, footwearPalSetIds, out var clampedColor, FootwearColor);
            FootwearColor = clampedColor;
            AppearanceVersion++;
        }

        public void SetFootwearColor(int color)
        {
            if (footwearPaletteTemplateIds.Count == 0)
                return;
            FootwearColor = WrapIndex(color, footwearPaletteTemplateIds.Count);
            AppearanceVersion++;
        }

        public void SetFootwearShade(double shade)
        {
            FootwearShade = Math.Clamp(shade, 0.0, 1.0);
            AppearanceVersion++;
        }

        private void ConstrainAppearanceToSex()
        {
            var sx = CurrentSex;
            if (sx == null)
                return;

            HairStyle = ClampIndex(HairStyle, sx.HairStyleList.Count);
            HairColor = ClampIndex(HairColor, sx.HairColorList.Count);
            EyesStrip = ClampIndex(EyesStrip, sx.EyeStripList.Count);
            EyeColor = ClampIndex(EyeColor, sx.EyeColorList.Count);
            NoseStrip = ClampIndex(NoseStrip, sx.NoseStripList.Count);
            MouthStrip = ClampIndex(MouthStrip, sx.MouthStripList.Count);

            // Retail CharGenState::ConstrainAllByGender sets empty clothing lists to -1 (0xFFFFFFFF on wire).
            if (HeadgearStyle >= sx.HeadgearList.Count)
                HeadgearStyle = -1;
            ShirtStyle = ClampClothingStyle(ShirtStyle, sx.ShirtList.Count);
            TrousersStyle = ClampClothingStyle(TrousersStyle, sx.PantsList.Count);
            FootwearStyle = ClampClothingStyle(FootwearStyle, sx.FootwearList.Count);

            RefreshClothingColors(sx.HeadgearList, HeadgearStyle, sx.ClothingColorsList, headgearPaletteTemplateIds, headgearPalSetIds, out var hgCol, HeadgearColor);
            HeadgearColor = hgCol;
            RefreshClothingColors(sx.ShirtList, ShirtStyle, sx.ClothingColorsList, shirtPaletteTemplateIds, shirtPalSetIds, out var shCol, ShirtColor);
            ShirtColor = shCol;
            RefreshClothingColors(sx.PantsList, TrousersStyle, sx.ClothingColorsList, trousersPaletteTemplateIds, trousersPalSetIds, out var trCol, TrousersColor);
            TrousersColor = trCol;
            RefreshClothingColors(sx.FootwearList, FootwearStyle, sx.ClothingColorsList, footwearPaletteTemplateIds, footwearPalSetIds, out var fwCol, FootwearColor);
            FootwearColor = fwCol;
        }

        private void RefreshClothingColors(
            IReadOnlyList<GearCG> gearList,
            int style,
            IReadOnlyList<uint> allowedColors,
            List<uint> destIds,
            List<uint> destPalSets,
            out int clampedColor,
            int currentColor)
        {
            destIds.Clear();
            destPalSets.Clear();
            clampedColor = 0;
            if (style < 0 || style >= gearList.Count || allowedColors == null || allowedColors.Count == 0)
                return;

            var table = loadClothing(gearList[style].ClothingTable);
            if (table == null || table.ClothingSubPalEffects.Count == 0)
                return;

            // Walk in retail hash-bucket order (key % bucketSize) so color indices match the retail wire table.
            var buckets = Math.Max(1, (int)table.ClothingSubPalEffectsBucketSize);
            var byBucket = new List<uint>[buckets];
            foreach (var key in table.ClothingSubPalEffects.Keys)
            {
                var b = (int)(key % (uint)buckets);
                byBucket[b] ??= new List<uint>();
                byBucket[b].Add(key);
            }

            var allowed = new HashSet<uint>(allowedColors);
            for (var b = 0; b < buckets; b++)
            {
                if (byBucket[b] == null)
                    continue;
                foreach (var key in byBucket[b])
                    if (allowed.Contains(key) && table.ClothingSubPalEffects.TryGetValue(key, out var subEff) && subEff.CloSubPalettes.Count > 0)
                    {
                        destIds.Add(key);
                        destPalSets.Add(subEff.CloSubPalettes[0].PaletteSet);
                    }
            }

            if (destIds.Count > 0)
                clampedColor = Math.Clamp(currentColor, 0, destIds.Count - 1);
        }

        public IReadOnlyList<int> GetAvailableStartAreas()
        {
            var hg = CurrentHeritage;
            var result = new List<int>();
            if (hg != null)
            {
                foreach (var idx in hg.PrimaryStartAreas)
                    if (idx >= 0 && idx < charGen.StarterAreas.Count && !result.Contains(idx))
                        result.Add(idx);
                foreach (var idx in hg.SecondaryStartAreas)
                    if (idx >= 0 && idx < charGen.StarterAreas.Count && !result.Contains(idx))
                        result.Add(idx);
            }
            if (result.Count == 0)
                for (var i = 0; i < charGen.StarterAreas.Count; i++)
                    result.Add(i);
            return result;
        }

        public string GetStartAreaName(int index)
        {
            if (index < 0 || index >= charGen.StarterAreas.Count)
                return $"Town {index}";
            var raw = charGen.StarterAreas[index].Name;
            if (!string.IsNullOrEmpty(flags.StarterTownSanamarLabel) && string.Equals(raw, "Sanamar", StringComparison.Ordinal))
                return flags.StarterTownSanamarLabel;
            return raw;
        }

        public void SetStartArea(uint index)
        {
            if (index < charGen.StarterAreas.Count)
                StartArea = index;
        }

        public bool TrySetName(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                Name = string.Empty;
                return false;
            }
            if (raw.Length > NameMaxChars)
                return false;

            var formatted = FormatName(raw);
            if (string.IsNullOrEmpty(formatted))
                return false;

            Name = formatted;
            return true;
        }

        public void SetRawNameDraft(string raw) =>
            Name = raw == null ? string.Empty : raw.Length > NameMaxChars ? raw.Substring(0, NameMaxChars) : raw;

        /// <summary>
        /// Retail character-name sanitizer and casing rules (max 32 ASCII bytes, Mc/Mac/De/Di/Du/Fitz/Le/La/Von/Van + Roman I/V/X).
        /// </summary>
        public static string FormatName(string input)
        {
            if (string.IsNullOrEmpty(input))
                return string.Empty;

            var trimmed = input.TrimStart('[', ']', ' ').TrimEnd(' ');
            if (trimmed.Length > NameMaxChars)
                trimmed = trimmed.Substring(0, NameMaxChars);

            var filtered = new List<char>(trimmed.Length);
            for (var i = 0; i < trimmed.Length; i++)
            {
                var c = trimmed[i];
                var prev = i > 0 ? trimmed[i - 1] : '\0';
                var next = i + 1 < trimmed.Length ? trimmed[i + 1] : '\0';
                var valid = IsAsciiLetter(c)
                    || (c == ' ' && prev != ' ' && prev != '\0' && next != '\0')
                    || (c == '\'' && prev != '\'' && prev != '\0' && (IsAsciiLetter(prev) || IsAsciiLetter(next)))
                    || (c == '-' && prev != '-' && IsAsciiLetter(prev) && (IsAsciiLetter(next) || next == '-'));
                if (valid)
                    filtered.Add(c);
            }

            if (filtered.Count == 0)
                return string.Empty;

            // 0 = force upper, 1 = force lower, 2 = preserve user case.
            var flags = new byte[filtered.Count];
            Array.Fill(flags, (byte)1);
            flags[0] = 0;

            for (var i = 0; i < filtered.Count; i++)
                if (i == 0 || filtered[i - 1] == ' ' || filtered[i - 1] == '-' || filtered[i - 1] == '\'')
                {
                    if (i > 0)
                        flags[i] = 2;

                    foreach (var prefix in NameCasePrefixes)
                        if (i + prefix.Length < filtered.Count && MatchesAsciiPrefix(filtered, i, prefix))
                            flags[i + prefix.Length] = 2;
                }

            var start = 0;
            while (start < filtered.Count)
            {
                if (!IsAsciiLetter(filtered[start]))
                {
                    start++;
                    continue;
                }
                var end = start;
                while (end < filtered.Count && IsAsciiLetter(filtered[end]))
                    end++;

                var allRoman = true;
                for (var k = start; k < end; k++)
                    if (filtered[k] != 'I' && filtered[k] != 'V' && filtered[k] != 'X')
                    {
                        allRoman = false;
                        break;
                    }
                if (allRoman)
                    for (var k = start; k < end; k++)
                        flags[k] = 0;

                start = end;
            }

            var sb = new StringBuilder(filtered.Count);
            for (var i = 0; i < filtered.Count; i++)
            {
                var c = filtered[i];
                if (flags[i] == 0)
                    sb.Append(char.ToUpperInvariant(c));
                else if (flags[i] == 1)
                    sb.Append(char.ToLowerInvariant(c));
                else
                    sb.Append(c);
            }
            return sb.ToString();
        }

        public void RandomizeAll(Random rng)
        {
            rng ??= Random.Shared;
            Reset();
            RandomizeHeritageGroup(rng);
            var genders = GetGenderKeys();
            if (genders.Count > 0)
                SetGender((uint)genders[rng.Next(genders.Count)]);
            if (!IsOlthoi)
            {
                RandomizeTemplate(rng);
                RandomizeStartArea(rng);
            }
            RandomizeAppearance(rng);
            RandomizeClothing(rng);
        }

        public void RandomizeHeritageGroup(Random rng)
        {
            rng ??= Random.Shared;
            // Retail CharGenState::RandomizeHeritageGroup rolls 1..4 (with ToD) or 1..3 (pre-ToD) without changing gender.
            var maxId = flags.LimitRandomHeritageToOriginalThree ? 3u : 4u;
            var pool = AvailableHeritages.Where(h => h <= maxId).ToList();
            if (pool.Count == 0)
                pool = AvailableHeritages.ToList();
            if (pool.Count == 0)
                return;

            var curIdx = pool.IndexOf(HeritageGroup);
            var pick = pool[NextExcluding(rng, pool.Count, curIdx)];
            SetHeritage(pick, rng);
        }

        public void RandomizeTemplate(Random rng)
        {
            rng ??= Random.Shared;
            var hg = CurrentHeritage;
            if (hg == null || hg.Templates.Count == 0)
                return;
            if (IsOlthoi)
            {
                ApplyTemplate(0);
                return;
            }
            if (hg.Templates.Count <= 1)
                return;

            var curOffset = TemplateIndex >= 1 ? TemplateIndex - 1 : -1;
            ApplyTemplate(1 + NextExcluding(rng, hg.Templates.Count - 1, curOffset));
        }

        public void RandomizeSkills(Random rng)
        {
            rng ??= Random.Shared;
            if (IsOlthoi)
                return;

            // Retail CharGenState::RandomizeSkills: 100 random attempts + sequential greedy fill pass to 0 remaining credits.
            ResetSkillLevels();
            var avail = GetAvailableSkills();
            if (avail.Count == 0)
                return;

            for (var attempt = 0; attempt < 100 && RemainingSkillCredits > 0; attempt++)
            {
                var skill = avail[rng.Next(avail.Count)];
                var level = GetSkillLevel(skill);
                if (level == SkillAdvancementClass.Untrained && (attempt & 1) == 1)
                    SetSkillLevel(skill, SkillAdvancementClass.Trained);
                else if (level == SkillAdvancementClass.Trained)
                    SetSkillLevel(skill, SkillAdvancementClass.Specialized);
            }

            for (var skillId = 1u; skillId < TotalNumSkills && RemainingSkillCredits > 0; skillId++)
            {
                var level = GetSkillLevel(skillId);
                if (level == SkillAdvancementClass.Untrained)
                    SetSkillLevel(skillId, SkillAdvancementClass.Trained);
                else if (level == SkillAdvancementClass.Trained)
                    SetSkillLevel(skillId, SkillAdvancementClass.Specialized);
            }
        }

        public void RandomizeAppearance(Random rng)
        {
            rng ??= Random.Shared;
            var sx = CurrentSex;
            if (sx == null)
                return;

            if (sx.HairStyleList.Count > 0)
                HairStyle = NextExcluding(rng, sx.HairStyleList.Count, HairStyle);
            if (sx.HairColorList.Count > 0)
                HairColor = NextExcluding(rng, sx.HairColorList.Count, HairColor);
            if (sx.EyeStripList.Count > 0)
                EyesStrip = NextExcluding(rng, sx.EyeStripList.Count, EyesStrip);
            if (sx.EyeColorList.Count > 0)
                EyeColor = NextExcluding(rng, sx.EyeColorList.Count, EyeColor);
            if (sx.NoseStripList.Count > 0)
                NoseStrip = NextExcluding(rng, sx.NoseStripList.Count, NoseStrip);
            if (sx.MouthStripList.Count > 0)
                MouthStrip = NextExcluding(rng, sx.MouthStripList.Count, MouthStrip);
            SkinShade = rng.NextDouble();
            HairShade = rng.NextDouble();
            AppearanceVersion++;
        }

        public void RandomizeClothing(Random rng)
        {
            rng ??= Random.Shared;
            var sx = CurrentSex;
            if (sx == null || IsOlthoi || IsGearKnight)
                return;

            // Retail CharGenState::RandomizeHeadgear picks uniformly across (-1 .. Count - 1), excluding current.
            if (sx.HeadgearList.Count > 0)
            {
                var nextHg = NextExcluding(rng, sx.HeadgearList.Count + 1, HeadgearStyle + 1) - 1;
                SetHeadgearStyle(nextHg);
            }
            if (headgearPaletteTemplateIds.Count > 0)
                HeadgearColor = NextExcluding(rng, headgearPaletteTemplateIds.Count, HeadgearColor);

            if (sx.ShirtList.Count > 0)
                SetShirtStyle(NextExcluding(rng, sx.ShirtList.Count, ShirtStyle));
            if (shirtPaletteTemplateIds.Count > 0)
                ShirtColor = NextExcluding(rng, shirtPaletteTemplateIds.Count, ShirtColor);

            if (sx.PantsList.Count > 0)
                SetTrousersStyle(NextExcluding(rng, sx.PantsList.Count, TrousersStyle));
            if (trousersPaletteTemplateIds.Count > 0)
                TrousersColor = NextExcluding(rng, trousersPaletteTemplateIds.Count, TrousersColor);

            if (sx.FootwearList.Count > 0)
                SetFootwearStyle(NextExcluding(rng, sx.FootwearList.Count, FootwearStyle));
            if (footwearPaletteTemplateIds.Count > 0)
                FootwearColor = NextExcluding(rng, footwearPaletteTemplateIds.Count, FootwearColor);

            HeadgearShade = rng.NextDouble();
            ShirtShade = rng.NextDouble();
            TrousersShade = rng.NextDouble();
            FootwearShade = rng.NextDouble();
            AppearanceVersion++;
        }

        public void RandomizeStartArea(Random rng)
        {
            rng ??= Random.Shared;
            var hg = CurrentHeritage;
            var pool = new List<int>();
            if (hg != null)
                foreach (var idx in hg.PrimaryStartAreas)
                    if (idx >= 0 && idx < charGen.StarterAreas.Count && !pool.Contains(idx))
                        pool.Add(idx);
            if (pool.Count == 0)
                for (var i = 0; i < charGen.StarterAreas.Count; i++)
                    pool.Add(i);
            if (pool.Count > 0)
                StartArea = (uint)pool[NextExcluding(rng, pool.Count, pool.IndexOf((int)StartArea))];
        }

        public void RandomizePage(CharGenPage page, Random rng, bool clothesTab = false)
        {
            rng ??= Random.Shared;
            switch (page)
            {
                case CharGenPage.Heritage:
                    RandomizeHeritageGroup(rng);
                    break;
                case CharGenPage.Profession:
                    RandomizeTemplate(rng);
                    break;
                case CharGenPage.Skills:
                    RandomizeSkills(rng);
                    break;
                case CharGenPage.Appearance:
                    if (clothesTab)
                        RandomizeClothing(rng);
                    else
                        RandomizeAppearance(rng);
                    break;
                case CharGenPage.Town:
                {
                    var towns = GetAvailableStartAreas();
                    if (towns.Count > 0)
                    {
                        var curIdx = -1;
                        for (var i = 0; i < towns.Count; i++)
                            if (towns[i] == (int)StartArea)
                            {
                                curIdx = i;
                                break;
                            }
                        StartArea = (uint)towns[NextExcluding(rng, towns.Count, curIdx)];
                    }
                    break;
                }
                case CharGenPage.Summary:
                    RandomizeAll(rng);
                    break;
            }
        }

        /// <summary>
        /// Resolves the active character SetupModel, environment background SetupModel, and full ObjDesc AppearanceSpec matching retail CharGen preview composition.
        /// </summary>
        public (uint SetupId, uint BackgroundSetupId, AppearanceSpec Appearance) BuildAppearanceSpec(bool hideHeadgear = false)
        {
            var hg = CurrentHeritage;
            var sx = CurrentSex;
            if (hg == null || sx == null)
                return (HumanFallbackSetupId, 0u, AppearanceSpec.Empty);

            var setupId = sx.SetupID != 0 ? sx.SetupID : hg.SetupID != 0 ? hg.SetupID : HumanFallbackSetupId;
            var isBald = false;
            HairStyleCG chosenHair = null;
            if (HairStyle >= 0 && HairStyle < sx.HairStyleList.Count)
            {
                chosenHair = sx.HairStyleList[HairStyle];
                isBald = chosenHair.Bald;
                if (chosenHair.AlternateSetup != 0)
                    setupId = chosenHair.AlternateSetup;
            }

            var subPalettes = new List<SubPaletteSpec>();
            var textureSwaps = new List<TextureSwapSpec>();
            var partSwaps = new List<PartSwapSpec>();

            MergeObjDesc(sx.BaseObjDesc, subPalettes, textureSwaps, partSwaps);
            if (chosenHair != null)
                MergeObjDesc(chosenHair.ObjDesc, subPalettes, textureSwaps, partSwaps);

            // Retail update order: Headgear (hidden in Face zoom), Trousers, Shirt, Footwear (Olthoi and Gear Knights wear no starter garments).
            if (!IsOlthoi && !IsGearKnight)
            {
                if (!hideHeadgear)
                    ApplyGarment(sx.HeadgearList, HeadgearStyle, headgearPaletteTemplateIds, HeadgearColor, HeadgearShade, setupId, subPalettes, textureSwaps, partSwaps);
                ApplyGarment(sx.PantsList, TrousersStyle, trousersPaletteTemplateIds, TrousersColor, TrousersShade, setupId, subPalettes, textureSwaps, partSwaps);
                ApplyGarment(sx.ShirtList, ShirtStyle, shirtPaletteTemplateIds, ShirtColor, ShirtShade, setupId, subPalettes, textureSwaps, partSwaps);
                ApplyGarment(sx.FootwearList, FootwearStyle, footwearPaletteTemplateIds, FootwearColor, FootwearShade, setupId, subPalettes, textureSwaps, partSwaps);
            }

            if (EyesStrip >= 0 && EyesStrip < sx.EyeStripList.Count)
            {
                var strip = sx.EyeStripList[EyesStrip];
                MergeObjDesc(isBald ? strip.ObjDescBald : strip.ObjDesc, subPalettes, textureSwaps, partSwaps);
            }
            if (NoseStrip >= 0 && NoseStrip < sx.NoseStripList.Count)
                MergeObjDesc(sx.NoseStripList[NoseStrip].ObjDesc, subPalettes, textureSwaps, partSwaps);
            if (MouthStrip >= 0 && MouthStrip < sx.MouthStripList.Count)
                MergeObjDesc(sx.MouthStripList[MouthStrip].ObjDesc, subPalettes, textureSwaps, partSwaps);

            var skinPal = ResolvePaletteFromSet(sx.SkinPalSet, SkinShade);
            if (skinPal != 0)
                subPalettes.Add(new SubPaletteSpec(skinPal, 0x00, 0xC0));

            if (HairColor >= 0 && HairColor < sx.HairColorList.Count)
            {
                var hairPal = ResolvePaletteFromSet(sx.HairColorList[HairColor], HairShade);
                if (hairPal != 0)
                    subPalettes.Add(new SubPaletteSpec(hairPal, 0xC0, 0x40));
            }

            if (EyeColor >= 0 && EyeColor < sx.EyeColorList.Count && sx.EyeColorList[EyeColor] != 0)
                subPalettes.Add(new SubPaletteSpec(sx.EyeColorList[EyeColor], 0x100, 0x40));

            var spec = new AppearanceSpec
            {
                PaletteId = sx.BasePalette,
                SubPalettes = subPalettes,
                TextureSwaps = textureSwaps,
                PartSwaps = partSwaps
            };
            return (setupId, hg.EnvironmentSetupID, spec);
        }

        private void ApplyGarment(
            IReadOnlyList<GearCG> gearList,
            int style,
            IReadOnlyList<uint> templateIds,
            int colorIndex,
            double shade,
            uint setupId,
            List<SubPaletteSpec> subPalettes,
            List<TextureSwapSpec> textureSwaps,
            List<PartSwapSpec> partSwaps)
        {
            if (style < 0 || style >= gearList.Count)
                return;

            var table = loadClothing(gearList[style].ClothingTable);
            if (table == null)
                return;

            if (table.ClothingBaseEffects.TryGetValue(setupId, out var baseEffect))
                foreach (var objEffect in baseEffect.CloObjectEffects)
                {
                    if (objEffect.ModelId != 0)
                        partSwaps.Add(new PartSwapSpec((int)objEffect.Index, objEffect.ModelId));
                    foreach (var texEffect in objEffect.CloTextureEffects)
                        textureSwaps.Add(new TextureSwapSpec((int)objEffect.Index, texEffect.OldTexture, texEffect.NewTexture));
                }

            var templateId = ResolvePaletteTemplateId(colorIndex, templateIds);
            if (templateId != 0 && table.ClothingSubPalEffects.TryGetValue(templateId, out var subPalEffect))
                foreach (var subPal in subPalEffect.CloSubPalettes)
                {
                    var palId = ResolvePaletteFromSet(subPal.PaletteSet, shade);
                    if (palId == 0)
                        continue;

                    foreach (var range in subPal.Ranges)
                    {
                        var length = range.NumColors == 0 ? AppearanceSpec.PaletteEntries : (int)range.NumColors;
                        AddSubPalette(subPalettes, new SubPaletteSpec(palId, (int)range.Offset, length));
                    }
                }
        }

        private uint ResolvePaletteFromSet(uint paletteSetId, double shade)
        {
            var palSet = loadPaletteSet(paletteSetId);
            return palSet != null ? palSet.GetPaletteID(Math.Clamp(shade, 0.0, 1.0)) : 0u;
        }

        private static void AddSubPalette(List<SubPaletteSpec> subPalettes, SubPaletteSpec spec)
        {
            // A full-palette overwrite (0, 2048) supersedes all prior subpalettes (retail ObjDesc::AddSubpalette).
            if (spec.Offset == 0 && spec.Length >= AppearanceSpec.PaletteEntries)
                subPalettes.Clear();
            subPalettes.Add(spec);
        }

        internal static void MergeObjDesc(
            ObjDesc od,
            List<SubPaletteSpec> subPalettes,
            List<TextureSwapSpec> textureSwaps,
            List<PartSwapSpec> partSwaps)
        {
            if (od == null)
                return;

            foreach (var sp in od.SubPalettes)
                if (sp.SubID != 0)
                    AddSubPalette(subPalettes, new SubPaletteSpec(sp.SubID, (int)sp.Offset, (int)sp.NumColors));

            foreach (var tc in od.TextureChanges)
                textureSwaps.Add(new TextureSwapSpec(tc.PartIndex, tc.OldTexture, tc.NewTexture));

            foreach (var pc in od.AnimPartChanges)
                if (pc.PartID != 0)
                    partSwaps.Add(new PartSwapSpec(pc.PartIndex, pc.PartID));
        }

        /// <summary>
        /// Packs the current creation state into the retail 0xF656 wire structure (fitting template >= 0 and clamping all required indices).
        /// </summary>
        public CharacterGenerationResult BuildResult(uint slot)
        {
            var template = FitTemplateToCharacter();
            var formattedName = FormatName(Name);
            if (!string.IsNullOrEmpty(formattedName))
                Name = formattedName;

            var appearance = new CharacterAppearance(
                Eyes: (uint)Math.Max(0, EyesStrip),
                Nose: (uint)Math.Max(0, NoseStrip),
                Mouth: (uint)Math.Max(0, MouthStrip),
                HairColor: (uint)Math.Max(0, HairColor),
                EyeColor: (uint)Math.Max(0, EyeColor),
                HairStyle: (uint)Math.Max(0, HairStyle),
                HeadgearStyle: HeadgearStyle < 0 ? uint.MaxValue : (uint)HeadgearStyle,
                HeadgearColor: ResolvePaletteTemplateId(HeadgearColor, headgearPaletteTemplateIds),
                ShirtStyle: ShirtStyle < 0 ? uint.MaxValue : (uint)ShirtStyle,
                ShirtColor: ResolvePaletteTemplateId(ShirtColor, shirtPaletteTemplateIds),
                TrousersStyle: TrousersStyle < 0 ? uint.MaxValue : (uint)TrousersStyle,
                TrousersColor: ResolvePaletteTemplateId(TrousersColor, trousersPaletteTemplateIds),
                FootwearStyle: FootwearStyle < 0 ? uint.MaxValue : (uint)FootwearStyle,
                FootwearColor: ResolvePaletteTemplateId(FootwearColor, footwearPaletteTemplateIds),
                SkinShade: Math.Clamp(SkinShade, 0.0, 1.0),
                HairShade: Math.Clamp(HairShade, 0.0, 1.0),
                HeadgearShade: Math.Clamp(HeadgearShade, 0.0, 1.0),
                ShirtShade: Math.Clamp(ShirtShade, 0.0, 1.0),
                TrousersShade: Math.Clamp(TrousersShade, 0.0, 1.0),
                FootwearShade: Math.Clamp(FootwearShade, 0.0, 1.0));

            var skillsCopy = new SkillAdvancementClass[TotalNumSkills];
            Array.Copy(skillLevels, skillsCopy, TotalNumSkills);

            return new CharacterGenerationResult(
                Heritage: (HeritageGroup)HeritageGroup,
                Gender: Gender,
                Appearance: appearance,
                Template: Math.Max(0, template),
                Strength: (uint)GetAttribute(CharGenAttr.Strength),
                Endurance: (uint)GetAttribute(CharGenAttr.Endurance),
                Coordination: (uint)GetAttribute(CharGenAttr.Coordination),
                Quickness: (uint)GetAttribute(CharGenAttr.Quickness),
                Focus: (uint)GetAttribute(CharGenAttr.Focus),
                Self: (uint)GetAttribute(CharGenAttr.Self),
                Slot: slot,
                ClassId: ResolvePlayerClassId(HeritageGroup, isAdmin: false),
                Skills: skillsCopy,
                Name: Name,
                StartArea: StartArea,
                IsAdmin: false,
                IsEnvoy: false);
        }

        /// <summary>
        /// Retail ACCharGenResult::VerifyCharacterGenerationResult client-side preflight validation.
        /// </summary>
        public bool VerifyResult(CharacterGenerationResult result, out string error)
        {
            error = null;
            var hId = (uint)result.Heritage;
            if (!charGen.HeritageGroups.TryGetValue(hId, out var hg) || hg == null)
            {
                error = $"Invalid heritage group {hId}.";
                return false;
            }
            if (!hg.Genders.TryGetValue((int)result.Gender, out var sx) || sx == null)
            {
                error = $"Invalid gender {result.Gender} for heritage {hId}.";
                return false;
            }

            var ap = result.Appearance;
            if (!ValidShade(ap.SkinShade) || !ValidShade(ap.HairShade) || !ValidShade(ap.HeadgearShade)
                || !ValidShade(ap.ShirtShade) || !ValidShade(ap.TrousersShade) || !ValidShade(ap.FootwearShade))
            {
                error = "Appearance shade out of [0, 1] range.";
                return false;
            }

            if ((sx.EyeStripList.Count > 0 && ap.Eyes >= (uint)sx.EyeStripList.Count)
                || (sx.NoseStripList.Count > 0 && ap.Nose >= (uint)sx.NoseStripList.Count)
                || (sx.MouthStripList.Count > 0 && ap.Mouth >= (uint)sx.MouthStripList.Count)
                || (sx.HairColorList.Count > 0 && ap.HairColor >= (uint)sx.HairColorList.Count)
                || (sx.EyeColorList.Count > 0 && ap.EyeColor >= (uint)sx.EyeColorList.Count)
                || (sx.HairStyleList.Count > 0 && ap.HairStyle >= (uint)sx.HairStyleList.Count))
            {
                error = "Face/hair appearance index out of range.";
                return false;
            }

            if ((ap.HeadgearStyle != uint.MaxValue && ap.HeadgearStyle >= (uint)sx.HeadgearList.Count)
                || (ap.ShirtStyle != uint.MaxValue && ap.ShirtStyle >= (uint)sx.ShirtList.Count)
                || (ap.TrousersStyle != uint.MaxValue && ap.TrousersStyle >= (uint)sx.PantsList.Count)
                || (ap.FootwearStyle != uint.MaxValue && ap.FootwearStyle >= (uint)sx.FootwearList.Count))
            {
                error = "Clothing style index out of range.";
                return false;
            }

            var attrs = new[] { result.Strength, result.Endurance, result.Coordination, result.Quickness, result.Focus, result.Self };
            var attrSum = 0L;
            foreach (var a in attrs)
            {
                if (a < AttrMin || a > AttrMax)
                {
                    error = $"Attribute {a} outside [{AttrMin}, {AttrMax}].";
                    return false;
                }
                attrSum += a;
            }
            if (attrSum > hg.AttributeCredits)
            {
                error = $"Attribute sum {attrSum} exceeds budget {hg.AttributeCredits}.";
                return false;
            }

            if (result.Skills == null || result.Skills.Count != TotalNumSkills)
            {
                error = $"Skill count {result.Skills?.Count ?? 0} does not match expected {TotalNumSkills}.";
                return false;
            }
            var usedSkillCredits = 0;
            for (var i = 1; i < result.Skills.Count; i++)
            {
                var (tCost, sCost) = GetSkillCostsForHeritage(hg, (uint)i);
                usedSkillCredits += SkillCost(result.Skills[i], tCost, sCost);
            }
            if (usedSkillCredits > hg.SkillCredits)
            {
                error = $"Skill credit cost {usedSkillCredits} exceeds budget {hg.SkillCredits}.";
                return false;
            }

            if (string.IsNullOrEmpty(result.Name) || result.Name.Length > NameMaxChars || !string.Equals(FormatName(result.Name), result.Name, StringComparison.Ordinal))
            {
                error = "Character name failed formatting validation.";
                return false;
            }
            if (result.Template < 0 || result.Template >= hg.Templates.Count)
            {
                error = $"Template index {result.Template} out of range.";
                return false;
            }
            if (result.StartArea >= (uint)charGen.StarterAreas.Count)
            {
                error = $"Start area {result.StartArea} out of range.";
                return false;
            }
            return true;
        }

        private (int TrainedCost, int SpecializedCost) GetSkillCostsForHeritage(HeritageGroupCG hg, uint skillId)
        {
            var trained = -1;
            var specialized = -1;
            if (skillTable.SkillBaseHash.TryGetValue(skillId, out var sb))
            {
                trained = sb.TrainedCost;
                specialized = sb.SpecializedCost;
            }
            foreach (var ov in hg.Skills)
                if (ov.SkillNum == skillId)
                {
                    trained = ov.NormalCost;
                    specialized = ov.PrimaryCost;
                    break;
                }
            return (trained, specialized);
        }

        // Retail CharGenState::GetCharGenResult resolves player WCID via MasterDidMapper[12].
        private static uint ResolvePlayerClassId(uint heritageGroup, bool isAdmin)
        {
            var classEnum = heritageGroup switch
            {
                HeritageOlthoi => isAdmin ? EnumClassOlthoiSoldierAdmin : EnumClassOlthoiSoldier,
                HeritageOlthoiAcid => isAdmin ? EnumClassOlthoiSpitterAdmin : EnumClassOlthoiSpitter,
                _ => isAdmin ? EnumClassHumanAdmin : EnumClassHuman
            };

            if (DatManager.PortalDat != null && DatManager.PortalDat.AllFiles.ContainsKey(MasterDidMapperId))
            {
                var master = DatManager.PortalDat.ReadFromDat<DidMapper>(MasterDidMapperId);
                if (master != null && (master.ClientEnumToID.TryGetValue(WeenieClassMapperEnum, out var mapperId)
                    || master.ServerEnumToID.TryGetValue(WeenieClassMapperEnum, out mapperId))
                    && DatManager.PortalDat.AllFiles.ContainsKey(mapperId))
                {
                    var mapper = DatManager.PortalDat.ReadFromDat<DidMapper>(mapperId);
                    if (mapper != null && (mapper.ClientEnumToID.TryGetValue(classEnum, out var wcid)
                        || mapper.ServerEnumToID.TryGetValue(classEnum, out wcid)))
                        return wcid;
                }
            }
            return 1u;
        }

        private static bool ValidShade(double s) => !double.IsNaN(s) && s >= 0.0 && s <= 1.0;

        // Retail CharGenState::GetRandomInt(range, exclude): skips current index when range > 1.
        private static int NextExcluding(Random rng, int count, int exclude)
        {
            if (count <= 1)
                return 0;
            if (exclude < 0 || exclude >= count)
                return rng.Next(count);
            var pick = rng.Next(count - 1);
            return pick >= exclude ? pick + 1 : pick;
        }

        private static uint ResolvePaletteTemplateId(int colorIndex, IReadOnlyList<uint> ids) =>
            colorIndex >= 0 && colorIndex < ids.Count ? ids[colorIndex] : 0u;

        private static int ClampIndex(int index, int count) =>
            count <= 0 ? 0 : Math.Clamp(index, 0, count - 1);

        private static int ClampClothingStyle(int index, int count) =>
            count <= 0 ? -1 : Math.Clamp(index, 0, count - 1);

        private static int WrapIndex(int index, int count) =>
            count <= 0 ? 0 : ((index % count) + count) % count;

        private static bool IsAsciiLetter(char c) => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');

        private static bool MatchesAsciiPrefix(List<char> chars, int start, string prefix)
        {
            for (var i = 0; i < prefix.Length; i++)
                if (char.ToLowerInvariant(chars[start + i]) != prefix[i])
                    return false;
            return true;
        }
    }
}
