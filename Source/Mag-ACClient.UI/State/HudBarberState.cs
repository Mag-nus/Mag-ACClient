using System;
using System.Collections.Generic;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public readonly record struct HudBarberFinishData(
        uint BasePaletteId,
        uint HeadObjectId,
        uint HairTextureId,
        uint DefaultHairTextureId,
        uint EyesTextureId,
        uint DefaultEyesTextureId,
        uint NoseTextureId,
        uint DefaultNoseTextureId,
        uint MouthTextureId,
        uint DefaultMouthTextureId,
        uint SkinPaletteId,
        uint HairPaletteId,
        uint EyesPaletteId,
        uint SetupId,
        uint Option1,
        uint Option2);

    public sealed class HudBarberState
    {
        public const int CategoryHair = 0;
        public const int CategoryEyes = 1;
        public const int CategoryNose = 2;
        public const int CategoryMouth = 3;
        public const int CategorySkin = 4;

        private const uint BaldTextureId = 0x050010B7u;
        private const uint EmpyreanMaleFloatMotionId = 0x0900020Bu;
        private const uint EmpyreanFemaleFloatMotionId = 0x0900020Au;
        private const uint EmpyreanMaleMotionId = 0x0900020Eu;
        private const uint EmpyreanFemaleMotionId = 0x0900020Du;
        private const uint UndeadMaleSkeletonPesId = 0x330012D4u;
        private const uint UndeadMaleZombiePesId = 0x330012D3u;
        private const uint UndeadFemaleSkeletonPesId = 0x330012D5u;
        private const uint UndeadFemaleZombiePesId = 0x330012D6u;
        private const uint UmbraenMaleCrownPesId = 0x33001256u;
        private const uint UmbraenMaleNoCrownPesId = 0x330012BBu;
        private const uint UmbraenFemaleCrownPesId = 0x33001257u;
        private const uint UmbraenFemaleNoCrownPesId = 0x330012BAu;
        private const uint PenumbraenMaleCrownPesId = 0x33001255u;
        private const uint PenumbraenFemaleCrownPesId = 0x33001254u;

        private const uint UndeadMaleSkeleton = 0x02001A9Cu;
        private const uint UndeadMaleSkeletonNoFlame = 0x02001A9Eu;
        private const uint UndeadMaleZombie = 0x02001A9Du;
        private const uint UndeadMaleZombieNoFlame = 0x02001A96u;
        private const uint UndeadFemaleSkeleton = 0x02001AA0u;
        private const uint UndeadFemaleSkeletonNoFlame = 0x02001A9Fu;
        private const uint UndeadFemaleZombie = 0x02001AA1u;
        private const uint UndeadFemaleZombieNoFlame = 0x02001AA2u;
        private const uint UmbraenMaleCrown = 0x0200196Fu;
        private const uint UmbraenMaleNoCrown = 0x02001A5Fu;
        private const uint UmbraenFemaleCrown = 0x02001970u;
        private const uint UmbraenFemaleNoCrown = 0x02001A5Eu;
        private const uint PenumbraenMaleCrown = 0x0200196Eu;
        private const uint PenumbraenMaleNoCrown = 0x02001A5Du;
        private const uint PenumbraenFemaleCrown = 0x0200196Du;
        private const uint PenumbraenFemaleNoCrown = 0x02001A5Cu;

        private HudBarberFinishData initial;
        private SexCG sexData;
        private Func<uint, PaletteSet> loadPaletteSet;

        public bool IsOpen { get; private set; }
        public uint HeritageGroup { get; private set; }
        public uint Gender { get; private set; }
        public int ActiveCategory { get; set; } = CategoryHair;
        public int HairIndex { get; private set; }
        public int EyesIndex { get; private set; }
        public int NoseIndex { get; private set; }
        public int MouthIndex { get; private set; }
        public int HairColorIndex { get; private set; }
        public int EyeColorIndex { get; private set; }
        public double HairShade { get; private set; } = 0.5;
        public double SkinShade { get; private set; } = 0.5;
        public bool Option1 { get; private set; }
        public float HeadingDegrees { get; set; } = 180f;
        public int AppearanceVersion { get; private set; }

        public bool IsGearKnight => HeritageGroup == 6u;
        public bool IsOlthoi => HeritageGroup == 12u || HeritageGroup == 13u;
        public bool ShowNoseAndMouth => !IsGearKnight && !IsOlthoi;
        public bool ShowEyesArrows => !IsGearKnight && !IsOlthoi;

        public bool SupportsOption1 => HeritageGroup == 9u || HeritageGroup == 11u || HeritageGroup == 5u || HeritageGroup == 10u;

        public string Option1Label => HeritageGroup switch
        {
            9u => "Earthbound",
            11u => "Suppress Flame",
            5u or 10u => "Suppress Crown",
            _ => string.Empty
        };

        public string HairLabel => IsGearKnight
            ? PregameController.GetRetailString(CharGenController.ComputeRetailStringHash("ID_CharGen_GearText_HairButton"), "Head")
            : IsOlthoi
                ? PregameController.GetRetailString(CharGenController.ComputeRetailStringHash("ID_CharGen_OlthoiText_HairButton"), "Head")
                : PregameController.GetRetailString(CharGenController.ComputeRetailStringHash("ID_CharGen_HairStyle"), "Hair Style");

        public string EyesLabel => IsGearKnight
            ? PregameController.GetRetailString(CharGenController.ComputeRetailStringHash("ID_CharGen_GearText_EyesButton"), "Core")
            : IsOlthoi
                ? PregameController.GetRetailString(CharGenController.ComputeRetailStringHash("ID_CharGen_OlthoiText_EyesButton"), "Eyes")
                : PregameController.GetRetailString(CharGenController.ComputeRetailStringHash("ID_CharGen_Eyes"), "Eyes");

        public string SkinLabel => IsGearKnight
            ? PregameController.GetRetailString(CharGenController.ComputeRetailStringHash("ID_CharGen_GearText_SkinButton"), "Armor")
            : IsOlthoi
                ? PregameController.GetRetailString(CharGenController.ComputeRetailStringHash("ID_CharGen_OlthoiText_SkinButton"), "Carapace")
                : PregameController.GetRetailString(CharGenController.ComputeRetailStringHash("ID_CharGen_Skin"), "Skin");

        /// <summary>
        /// Retail gmBarberUI (0x100005A6): Empyreans immediately switch between floating and earthbound motion tables on FinishBarber.
        /// </summary>
        public uint ResolveAppliedMotionTableId()
        {
            if (HeritageGroup != 9u)
                return 0u;
            var female = Gender == 2u;
            if (Option1)
                return female ? EmpyreanFemaleMotionId : EmpyreanMaleMotionId;
            return female ? EmpyreanFemaleFloatMotionId : EmpyreanMaleFloatMotionId;
        }

        /// <summary>
        /// Retail gmBarberUI (0x100005A6): Undead, Umbraen, and Penumbraen clear existing particles and play the setup's PES script on FinishBarber.
        /// </summary>
        public (bool DestroyParticles, uint ScriptId) ResolveAppliedParticleScript(uint appliedSetupId)
        {
            var female = Gender == 2u;
            if (HeritageGroup == 11u)
            {
                var isZombie = appliedSetupId == UndeadMaleZombie
                    || appliedSetupId == UndeadMaleZombieNoFlame
                    || appliedSetupId == UndeadFemaleZombie
                    || appliedSetupId == UndeadFemaleZombieNoFlame;
                if (Option1)
                    return (true, 0u);
                return (true, isZombie
                    ? (female ? UndeadFemaleZombiePesId : UndeadMaleZombiePesId)
                    : (female ? UndeadFemaleSkeletonPesId : UndeadMaleSkeletonPesId));
            }
            if (HeritageGroup == 5u)
                return (true, Option1
                    ? (female ? UmbraenFemaleNoCrownPesId : UmbraenMaleNoCrownPesId)
                    : (female ? UmbraenFemaleCrownPesId : UmbraenMaleCrownPesId));
            if (HeritageGroup == 10u)
                return (true, Option1
                    ? 0u
                    : (female ? PenumbraenFemaleCrownPesId : PenumbraenMaleCrownPesId));
            return (false, 0u);
        }

        public int ActiveColorCount => ActiveCategory switch
        {
            CategoryHair => Math.Min(9, sexData?.HairColorList.Count ?? 0),
            CategoryEyes => Math.Min(9, sexData?.EyeColorList.Count ?? 0),
            CategorySkin or CategoryNose or CategoryMouth => (sexData?.SkinPalSet ?? 0u) != 0 ? 1 : 0,
            _ => 0
        };

        public int ActiveColorIndex => ActiveCategory switch
        {
            CategoryHair => HairColorIndex,
            CategoryEyes => EyeColorIndex,
            CategorySkin or CategoryNose or CategoryMouth => (sexData?.SkinPalSet ?? 0u) != 0 ? 0 : -1,
            _ => -1
        };

        public bool ShowShadeSlider => ActiveCategory == CategoryHair || ActiveCategory == CategoryNose || ActiveCategory == CategoryMouth || ActiveCategory == CategorySkin;

        public double ActiveShade => ActiveCategory == CategoryHair ? HairShade : SkinShade;

        public UiColor GetSwatchColor(int spotIndex)
        {
            if (sexData == null || spotIndex < 0)
                return UiColor.Transparent;

            var paletteId = 0u;
            if (ActiveCategory == CategoryHair && spotIndex < sexData.HairColorList.Count)
                paletteId = sexData.HairColorList[spotIndex];
            else if (ActiveCategory == CategoryEyes && spotIndex < sexData.EyeColorList.Count)
                paletteId = sexData.EyeColorList[spotIndex];
            else if ((ActiveCategory == CategorySkin || ActiveCategory == CategoryNose || ActiveCategory == CategoryMouth) && spotIndex == 0)
                paletteId = sexData.SkinPalSet;

            if (paletteId == 0 || DatManager.PortalDat == null || !DatManager.PortalDat.AllFiles.ContainsKey(paletteId))
                return UiColor.Transparent;

            if ((paletteId >> 24) == 0x0Fu)
            {
                var set = loadPaletteSet(paletteId);
                if (set?.PaletteList == null || set.PaletteList.Count == 0)
                    return UiColor.Transparent;
                var palIdx = ActiveCategory is CategorySkin or CategoryNose or CategoryMouth
                    ? Math.Clamp((int)Math.Round(SkinShade * (set.PaletteList.Count - 1)), 0, set.PaletteList.Count - 1)
                    : set.PaletteList.Count / 2;
                paletteId = set.PaletteList[palIdx];
            }

            if ((paletteId >> 24) != 0x04u || !DatManager.PortalDat.AllFiles.ContainsKey(paletteId))
                return UiColor.Transparent;

            var pal = DatManager.PortalDat.ReadFromDat<Palette>(paletteId);
            if (pal?.Colors == null || pal.Colors.Count == 0)
                return UiColor.Transparent;

            // Hair subpalettes occupy 0xC0..0xFF, eye subpalettes 0x100..0x13F (iris 0x108), skin 0x00..0x3F.
            var sampleIdx = ActiveCategory == CategoryHair
                ? (pal.Colors.Count > 0xE0 ? 0xE0 : pal.Colors.Count / 2)
                : ActiveCategory == CategoryEyes
                    ? (pal.Colors.Count > 0x108 ? 0x108 : pal.Colors.Count / 2)
                    : (pal.Colors.Count > 0x18 ? 0x18 : pal.Colors.Count / 2);
            var sample = pal.Colors[sampleIdx];
            return new UiColor((byte)(sample >> 16), (byte)(sample >> 8), (byte)sample, 255);
        }

        public void Open(
            HudBarberFinishData startData,
            uint heritageGroup,
            uint gender,
            CharGen charGen = null,
            Func<uint, PaletteSet> paletteSetLoader = null)
        {
            initial = startData;
            HeritageGroup = heritageGroup;
            Gender = gender;
            ActiveCategory = CategoryHair;
            HeadingDegrees = 180f;
            loadPaletteSet = paletteSetLoader ?? DefaultLoadPaletteSet;

            sexData = null;
            var cg = charGen ?? DatManager.PortalDat?.CharGen;
            if (cg != null && cg.HeritageGroups.TryGetValue(heritageGroup, out var hg))
            {
                if (!hg.Genders.TryGetValue((int)gender, out sexData))
                    foreach (var kv in hg.Genders)
                    {
                        sexData = kv.Value;
                        break;
                    }
            }

            Option1 = InferInitialOption1(startData, heritageGroup);
            HairIndex = FindHairIndex(startData);
            var isBald = startData.HairTextureId == BaldTextureId
                || (sexData != null && HairIndex >= 0 && HairIndex < sexData.HairStyleList.Count && sexData.HairStyleList[HairIndex].Bald);
            EyesIndex = FindEyesIndex(startData, isBald);
            NoseIndex = FindFaceIndex(sexData?.NoseStripList, startData.NoseTextureId);
            MouthIndex = FindFaceIndex(sexData?.MouthStripList, startData.MouthTextureId);
            (HairColorIndex, HairShade) = FindPaletteInSetList(sexData?.HairColorList, startData.HairPaletteId);
            EyeColorIndex = FindDirectPaletteIndex(sexData?.EyeColorList, startData.EyesPaletteId);
            SkinShade = sexData != null ? FindShadeInPaletteSet(sexData.SkinPalSet, startData.SkinPaletteId) : 0.5;

            IsOpen = true;
            AppearanceVersion++;
        }

        public void Close()
        {
            IsOpen = false;
        }

        public void CycleCategory(int category, int delta)
        {
            if (!IsOpen || sexData == null || delta == 0)
                return;

            ActiveCategory = category;
            switch (category)
            {
                case CategoryHair:
                    if (sexData.HairStyleList.Count > 0)
                        HairIndex = WrapIndex(HairIndex + delta, sexData.HairStyleList.Count);
                    break;
                case CategoryEyes:
                    if (ShowEyesArrows && sexData.EyeStripList.Count > 0)
                        EyesIndex = WrapIndex(EyesIndex + delta, sexData.EyeStripList.Count);
                    break;
                case CategoryNose:
                    if (ShowNoseAndMouth && sexData.NoseStripList.Count > 0)
                        NoseIndex = WrapIndex(NoseIndex + delta, sexData.NoseStripList.Count);
                    break;
                case CategoryMouth:
                    if (ShowNoseAndMouth && sexData.MouthStripList.Count > 0)
                        MouthIndex = WrapIndex(MouthIndex + delta, sexData.MouthStripList.Count);
                    break;
                case CategorySkin:
                    return;
            }
            AppearanceVersion++;
        }

        public void SelectColorSpot(int spotIndex)
        {
            if (!IsOpen || sexData == null || spotIndex < 0)
                return;

            if (ActiveCategory == CategoryHair && spotIndex < sexData.HairColorList.Count)
            {
                HairColorIndex = spotIndex;
                AppearanceVersion++;
            }
            else if (ActiveCategory == CategoryEyes && spotIndex < sexData.EyeColorList.Count)
            {
                EyeColorIndex = spotIndex;
                AppearanceVersion++;
            }
        }

        public void SetShade(double shade)
        {
            if (!IsOpen)
                return;

            var clamped = Math.Clamp(shade, 0.0, 1.0);
            if (ActiveCategory == CategoryHair)
            {
                HairShade = clamped;
                AppearanceVersion++;
            }
            else if (ActiveCategory == CategorySkin || ActiveCategory == CategoryNose || ActiveCategory == CategoryMouth)
            {
                SkinShade = clamped;
                AppearanceVersion++;
            }
        }

        public void ToggleOption1()
        {
            if (!IsOpen || !SupportsOption1)
                return;

            Option1 = !Option1;
            AppearanceVersion++;
        }

        public HudBarberFinishData BuildFinishData()
        {
            if (sexData == null)
                return initial with { Option1 = Option1 ? 1u : 0u, Option2 = 0u };

            var hairIdx = (uint)Math.Clamp(HairIndex, 0, Math.Max(0, sexData.HairStyleList.Count - 1));
            var chosenHair = HairIndex >= 0 && HairIndex < sexData.HairStyleList.Count ? sexData.HairStyleList[HairIndex] : null;
            var isBald = chosenHair?.Bald ?? false;
            var setupId = ResolveSetupId(chosenHair);
            var useSkeletonStrip = IsUndeadSkeletonSetup(setupId);

            var basePalette = sexData.BasePalette != 0 ? sexData.BasePalette : initial.BasePaletteId;
            uint headObj;
            uint hairTex;
            uint defHairTex;
            if (IsGearKnight)
            {
                headObj = 0u;
                hairTex = 0u;
                defHairTex = 0u;
            }
            else if (IsOlthoi)
            {
                headObj = chosenHair != null && chosenHair.ObjDesc.AnimPartChanges.Count > 0
                    ? chosenHair.ObjDesc.AnimPartChanges[0].PartID
                    : initial.HeadObjectId;
                hairTex = 0u;
                defHairTex = 0u;
            }
            else
            {
                headObj = sexData.GetHeadObject(hairIdx) ?? initial.HeadObjectId;
                hairTex = sexData.GetHairTexture(hairIdx) ?? 0u;
                defHairTex = sexData.GetDefaultHairTexture(hairIdx) ?? 0u;
            }

            var eyeOd = EyesIndex >= 0 && EyesIndex < sexData.EyeStripList.Count
                ? (isBald ? sexData.EyeStripList[EyesIndex].ObjDescBald : sexData.EyeStripList[EyesIndex].ObjDesc)
                : null;
            var eyesTex = GetStripTexture(eyeOd, useSkeletonStrip, oldTexture: false, initial.EyesTextureId);
            var defEyesTex = GetStripTexture(eyeOd, useSkeletonStrip, oldTexture: true, initial.DefaultEyesTextureId);

            var noseIdx = ShowNoseAndMouth ? NoseIndex : 0;
            var noseOd = noseIdx >= 0 && noseIdx < sexData.NoseStripList.Count ? sexData.NoseStripList[noseIdx].ObjDesc : null;
            var noseTex = GetStripTexture(noseOd, useSkeletonStrip, oldTexture: false, initial.NoseTextureId);
            var defNoseTex = GetStripTexture(noseOd, useSkeletonStrip, oldTexture: true, initial.DefaultNoseTextureId);

            var mouthIdx = ShowNoseAndMouth ? MouthIndex : 0;
            var mouthOd = mouthIdx >= 0 && mouthIdx < sexData.MouthStripList.Count ? sexData.MouthStripList[mouthIdx].ObjDesc : null;
            var mouthTex = GetStripTexture(mouthOd, useSkeletonStrip, oldTexture: false, initial.MouthTextureId);
            var defMouthTex = GetStripTexture(mouthOd, useSkeletonStrip, oldTexture: true, initial.DefaultMouthTextureId);

            var skinPal = ResolvePaletteFromSet(sexData.SkinPalSet, SkinShade);
            if (skinPal == 0)
                skinPal = initial.SkinPaletteId;

            var hairPal = HairColorIndex >= 0 && HairColorIndex < sexData.HairColorList.Count
                ? ResolvePaletteFromSet(sexData.HairColorList[HairColorIndex], HairShade)
                : initial.HairPaletteId;
            if (hairPal == 0)
                hairPal = initial.HairPaletteId;

            var eyesPal = EyeColorIndex >= 0 && EyeColorIndex < sexData.EyeColorList.Count && sexData.EyeColorList[EyeColorIndex] != 0
                ? sexData.EyeColorList[EyeColorIndex]
                : initial.EyesPaletteId;

            var option1Wire = HeritageGroup == 9u && Option1 ? 1u : 0u;

            return new HudBarberFinishData(
                basePalette,
                headObj,
                hairTex,
                defHairTex,
                eyesTex,
                defEyesTex,
                noseTex,
                defNoseTex,
                mouthTex,
                defMouthTex,
                skinPal,
                hairPal,
                eyesPal,
                setupId,
                option1Wire,
                0u);
        }

        public (uint SetupId, AppearanceSpec Appearance) BuildPreviewSpec()
        {
            var finish = BuildFinishData();
            if (sexData == null)
                return (finish.SetupId, AppearanceSpec.Empty);

            var subPalettes = new List<SubPaletteSpec>();
            var textureSwaps = new List<TextureSwapSpec>();
            var partSwaps = new List<PartSwapSpec>();

            CharGenModel.MergeObjDesc(sexData.BaseObjDesc, subPalettes, textureSwaps, partSwaps);
            var chosenHair = HairIndex >= 0 && HairIndex < sexData.HairStyleList.Count ? sexData.HairStyleList[HairIndex] : null;
            var isBald = chosenHair?.Bald ?? false;
            if (chosenHair != null)
                CharGenModel.MergeObjDesc(chosenHair.ObjDesc, subPalettes, textureSwaps, partSwaps);

            if (EyesIndex >= 0 && EyesIndex < sexData.EyeStripList.Count)
                CharGenModel.MergeObjDesc(isBald ? sexData.EyeStripList[EyesIndex].ObjDescBald : sexData.EyeStripList[EyesIndex].ObjDesc, subPalettes, textureSwaps, partSwaps);
            if (ShowNoseAndMouth && NoseIndex >= 0 && NoseIndex < sexData.NoseStripList.Count)
                CharGenModel.MergeObjDesc(sexData.NoseStripList[NoseIndex].ObjDesc, subPalettes, textureSwaps, partSwaps);
            if (ShowNoseAndMouth && MouthIndex >= 0 && MouthIndex < sexData.MouthStripList.Count)
                CharGenModel.MergeObjDesc(sexData.MouthStripList[MouthIndex].ObjDesc, subPalettes, textureSwaps, partSwaps);

            if (finish.SkinPaletteId != 0)
                subPalettes.Add(new SubPaletteSpec(finish.SkinPaletteId, 0x00, 0xC0));
            if (finish.HairPaletteId != 0)
                subPalettes.Add(new SubPaletteSpec(finish.HairPaletteId, 0xC0, 0x40));
            if (finish.EyesPaletteId != 0)
                subPalettes.Add(new SubPaletteSpec(finish.EyesPaletteId, 0x100, 0x40));

            var spec = new AppearanceSpec
            {
                PaletteId = finish.BasePaletteId,
                SubPalettes = subPalettes,
                TextureSwaps = textureSwaps,
                PartSwaps = partSwaps
            };
            return (finish.SetupId, spec);
        }

        private uint ResolveSetupId(HairStyleCG chosenHair)
        {
            var baseSetup = chosenHair != null && chosenHair.AlternateSetup != 0
                ? chosenHair.AlternateSetup
                : (sexData.SetupID != 0 ? sexData.SetupID : initial.SetupId);

            if (HeritageGroup == 11u) // Undead NoFlame toggle (non-zombie setups map to Skeleton/SkeletonNoFlame)
            {
                if (baseSetup == UndeadMaleZombie || baseSetup == UndeadMaleZombieNoFlame)
                    return Option1 ? UndeadMaleZombieNoFlame : UndeadMaleZombie;
                if (baseSetup == UndeadFemaleZombie || baseSetup == UndeadFemaleZombieNoFlame)
                    return Option1 ? UndeadFemaleZombieNoFlame : UndeadFemaleZombie;
                if (Gender == 1u)
                    return Option1 ? UndeadMaleSkeletonNoFlame : UndeadMaleSkeleton;
                return Option1 ? UndeadFemaleSkeletonNoFlame : UndeadFemaleSkeleton;
            }
            else if (HeritageGroup == 5u) // Umbraen NoCrown toggle
            {
                if (Gender == 1u)
                    return Option1 ? UmbraenMaleNoCrown : UmbraenMaleCrown;
                return Option1 ? UmbraenFemaleNoCrown : UmbraenFemaleCrown;
            }
            else if (HeritageGroup == 10u) // Penumbraen NoCrown toggle
            {
                if (Gender == 1u)
                    return Option1 ? PenumbraenMaleNoCrown : PenumbraenMaleCrown;
                return Option1 ? PenumbraenFemaleNoCrown : PenumbraenFemaleCrown;
            }

            return baseSetup;
        }

        private static bool InferInitialOption1(HudBarberFinishData startData, uint heritageGroup)
        {
            if (heritageGroup == 9u)
                return startData.Option1 != 0;
            if (heritageGroup == 11u)
                return startData.SetupId == UndeadMaleSkeletonNoFlame
                    || startData.SetupId == UndeadMaleZombieNoFlame
                    || startData.SetupId == UndeadFemaleSkeletonNoFlame
                    || startData.SetupId == UndeadFemaleZombieNoFlame;
            if (heritageGroup == 5u)
                return startData.SetupId == UmbraenMaleNoCrown || startData.SetupId == UmbraenFemaleNoCrown;
            if (heritageGroup == 10u)
                return startData.SetupId == PenumbraenMaleNoCrown || startData.SetupId == PenumbraenFemaleNoCrown;
            return false;
        }

        private int FindHairIndex(HudBarberFinishData startData)
        {
            if (sexData == null || sexData.HairStyleList.Count == 0)
                return 0;

            var wantBald = startData.HairTextureId == BaldTextureId;
            if (startData.HeadObjectId != 0)
            {
                for (var i = 0; i < sexData.HairStyleList.Count; i++)
                {
                    var hs = sexData.HairStyleList[i];
                    if (wantBald && !hs.Bald)
                        continue;
                    var hasHead = false;
                    for (var p = 0; p < hs.ObjDesc.AnimPartChanges.Count; p++)
                        if (hs.ObjDesc.AnimPartChanges[p].PartID == startData.HeadObjectId)
                            hasHead = true;
                    var tex = sexData.GetHairTexture((uint)i) ?? 0u;
                    if (hasHead && (tex == startData.HairTextureId || startData.HairTextureId == 0 || wantBald))
                        return i;
                }
                for (var i = 0; i < sexData.HairStyleList.Count; i++)
                {
                    var hs = sexData.HairStyleList[i];
                    for (var p = 0; p < hs.ObjDesc.AnimPartChanges.Count; p++)
                        if (hs.ObjDesc.AnimPartChanges[p].PartID == startData.HeadObjectId)
                            return i;
                }
            }

            if (startData.HairTextureId != 0)
                for (var i = 0; i < sexData.HairStyleList.Count; i++)
                    if ((sexData.GetHairTexture((uint)i) ?? 0u) == startData.HairTextureId)
                        return i;

            for (var i = 0; i < sexData.HairStyleList.Count; i++)
                if (!sexData.HairStyleList[i].Bald)
                    return i;

            return 0;
        }

        private bool IsUndeadSkeletonSetup(uint setupId) =>
            HeritageGroup == 11u
            && setupId != UndeadMaleZombie
            && setupId != UndeadMaleZombieNoFlame
            && setupId != UndeadFemaleZombie
            && setupId != UndeadFemaleZombieNoFlame;

        private static uint GetStripTexture(ObjDesc od, bool useSkeletonIndex, bool oldTexture, uint fallback)
        {
            if (od == null || od.TextureChanges.Count == 0)
                return fallback;

            var idx = useSkeletonIndex && od.TextureChanges.Count > 1 ? 1 : 0;
            return oldTexture ? od.TextureChanges[idx].OldTexture : od.TextureChanges[idx].NewTexture;
        }

        private int FindEyesIndex(HudBarberFinishData startData, bool isBald)
        {
            if (sexData == null || sexData.EyeStripList.Count == 0)
                return 0;

            var useSkeleton = IsUndeadSkeletonSetup(startData.SetupId);
            for (var i = 0; i < sexData.EyeStripList.Count; i++)
            {
                var od = isBald ? sexData.EyeStripList[i].ObjDescBald : sexData.EyeStripList[i].ObjDesc;
                if (GetStripTexture(od, useSkeleton, oldTexture: false, 0u) == startData.EyesTextureId)
                    return i;
            }
            for (var i = 0; i < sexData.EyeStripList.Count; i++)
            {
                var od = isBald ? sexData.EyeStripList[i].ObjDescBald : sexData.EyeStripList[i].ObjDesc;
                foreach (var tc in od.TextureChanges)
                    if (tc.NewTexture == startData.EyesTextureId)
                        return i;
            }
            return 0;
        }

        private static int FindFaceIndex(List<FaceStripCG> strips, uint textureId)
        {
            if (strips == null || strips.Count == 0)
                return 0;

            for (var i = 0; i < strips.Count; i++)
                foreach (var tc in strips[i].ObjDesc.TextureChanges)
                    if (tc.NewTexture == textureId)
                        return i;
            return 0;
        }

        private (int Index, double Shade) FindPaletteInSetList(List<uint> palSetIds, uint paletteId)
        {
            if (palSetIds == null || palSetIds.Count == 0 || paletteId == 0)
                return (0, 0.5);

            for (var i = 0; i < palSetIds.Count; i++)
            {
                var set = loadPaletteSet(palSetIds[i]);
                if (set == null || set.PaletteList.Count == 0)
                    continue;
                var idx = set.PaletteList.IndexOf(paletteId);
                if (idx >= 0)
                {
                    var shade = set.PaletteList.Count > 1 ? idx / (double)(set.PaletteList.Count - 1) : 0.5;
                    return (i, shade);
                }
            }
            return (0, 0.5);
        }

        private static int FindDirectPaletteIndex(List<uint> paletteIds, uint paletteId)
        {
            if (paletteIds == null || paletteIds.Count == 0 || paletteId == 0)
                return 0;

            var idx = paletteIds.IndexOf(paletteId);
            return idx >= 0 ? idx : 0;
        }

        private double FindShadeInPaletteSet(uint palSetId, uint paletteId)
        {
            if (palSetId == 0 || paletteId == 0)
                return 0.5;

            var set = loadPaletteSet(palSetId);
            if (set == null || set.PaletteList.Count == 0)
                return 0.5;

            var idx = set.PaletteList.IndexOf(paletteId);
            if (idx < 0)
                return 0.5;

            return set.PaletteList.Count > 1 ? idx / (double)(set.PaletteList.Count - 1) : 0.5;
        }

        private uint ResolvePaletteFromSet(uint paletteSetId, double shade)
        {
            if (paletteSetId == 0)
                return 0u;
            var set = loadPaletteSet(paletteSetId);
            return set != null ? set.GetPaletteID(Math.Clamp(shade, 0.0, 1.0)) : 0u;
        }

        private static PaletteSet DefaultLoadPaletteSet(uint id) =>
            id != 0 ? DatManager.PortalDat?.ReadFromDat<PaletteSet>(id) : null;

        private static int WrapIndex(int value, int count) => ((value % count) + count) % count;
    }
}
