using System;
using System.Collections.Generic;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// One sub-palette overwrite in an <see cref="AppearanceSpec"/>; <see cref="Offset"/> and <see cref="Length"/> are in expanded 2048-entry palette indices.
    /// </summary>
    public readonly record struct SubPaletteSpec(uint PaletteId, int Offset, int Length);

    /// <summary>
    /// Replaces <see cref="OldTextureId"/> (Surface.OrigTextureId, 0x05) with <see cref="NewTextureId"/> on <see cref="PartIndex"/>.
    /// </summary>
    public readonly record struct TextureSwapSpec(int PartIndex, uint OldTextureId, uint NewTextureId);

    /// <summary>
    /// Replaces SetupModel.Parts[<see cref="PartIndex"/>] with <see cref="PartId"/> (GfxObj, 0x01).
    /// </summary>
    public readonly record struct PartSwapSpec(int PartIndex, uint PartId);

    /// <summary>
    /// Retail ObjDesc appearance overrides (sub-palettes, per-part texture swaps, per-part GfxObj swaps) applied on top of a SetupModel.
    /// </summary>
    public sealed class AppearanceSpec
    {
        public const int PaletteEntries = 2048;
        public const int PaletteReplication = 8;

        public uint PaletteId { get; init; }
        public IReadOnlyList<SubPaletteSpec> SubPalettes { get; init; } = Array.Empty<SubPaletteSpec>();
        public IReadOnlyList<TextureSwapSpec> TextureSwaps { get; init; } = Array.Empty<TextureSwapSpec>();
        public IReadOnlyList<PartSwapSpec> PartSwaps { get; init; } = Array.Empty<PartSwapSpec>();

        public static AppearanceSpec Empty { get; } = new AppearanceSpec();

        /// <summary>
        /// Expands a 256-entry palette by replicating each entry 8 times into 2048 entries, or copies a 2048-entry palette verbatim (retail Palette::UnPack).
        /// </summary>
        public static uint[] ExpandPalette(IReadOnlyList<uint> colors)
        {
            if (colors == null)
                return null;

            if (colors.Count == PaletteEntries)
            {
                var copy = new uint[PaletteEntries];
                for (var i = 0; i < PaletteEntries; i++)
                    copy[i] = colors[i];
                return copy;
            }

            if (colors.Count == 256)
            {
                var expanded = new uint[PaletteEntries];
                for (var i = 0; i < 256; i++)
                    for (var k = 0; k < PaletteReplication; k++)
                        expanded[i * PaletteReplication + k] = colors[i];
                return expanded;
            }

            return null;
        }

        /// <summary>
        /// Applies a list of sub-palettes onto a base palette in-place, refusing any entry whose offset + length exceeds 2048 or the source palette length.
        /// </summary>
        public static uint[] CompositePalette(IReadOnlyList<uint> baseColors, IReadOnlyList<SubPaletteSpec> subPalettes, Func<uint, IReadOnlyList<uint>> resolvePalette)
        {
            var dst = ExpandPalette(baseColors);
            if (dst == null || subPalettes == null || subPalettes.Count == 0)
                return dst;

            var hasFullOverride = false;
            foreach (var sub in subPalettes)
            {
                var count = sub.Length <= 0 ? PaletteEntries : sub.Length;
                var isFull = sub.Offset == 0 && count == PaletteEntries;
                // Retail Subpalette::supercedes: an earlier full 2048-entry subpalette discards subsequent partial subpalettes.
                if (hasFullOverride && !isFull)
                    continue;

                var srcColors = ExpandPalette(resolvePalette(sub.PaletteId));
                if (srcColors == null)
                    continue;

                if (sub.Offset < 0 || sub.Offset + count > PaletteEntries || sub.Offset + count > srcColors.Length)
                    continue;

                Array.Copy(srcColors, sub.Offset, dst, sub.Offset, count);
                if (isFull)
                    hasFullOverride = true;
            }

            return dst;
        }

        /// <summary>
        /// Builds the composited 2048-entry ARGB palette from the portal dat, or null if <see cref="PaletteId"/> is 0 or missing.
        /// </summary>
        public uint[] BuildCompositePalette()
        {
            if (PaletteId == 0 || !DatManager.PortalDat.AllFiles.ContainsKey(PaletteId))
                return null;

            var basePal = DatManager.PortalDat.ReadFromDat<Palette>(PaletteId);
            return CompositePalette(basePal.Colors, SubPalettes, id => DatManager.PortalDat.AllFiles.ContainsKey(id) ? DatManager.PortalDat.ReadFromDat<Palette>(id).Colors : null);
        }

        /// <summary>
        /// What a piece of clothing holds for a body. One it holds nothing for adds nothing to it, not even its colors.
        /// retail: ClothingTable::BuildObjDesc, where the other shapes of a few races take their race's first
        /// </summary>
        public static bool TryGetClothingBase(ClothingTable table, uint setupId, out ClothingBaseEffect baseEffect)
        {
            if (table.ClothingBaseEffects.TryGetValue(setupId, out baseEffect))
                return true;

            SetupConst? standIn = (SetupConst)setupId switch
            {
                SetupConst.UmbraenMaleCrown or SetupConst.UmbraenMaleCrownGen or SetupConst.UmbraenMaleNoCrown or SetupConst.UmbraenMaleVoid => SetupConst.UmbraenMaleCrown,
                SetupConst.UmbraenFemaleCrown or SetupConst.UmbraenFemaleNoCrown or SetupConst.UmbraenFemaleVoid => SetupConst.UmbraenFemaleCrown,
                SetupConst.PenumbraenMaleCrown or SetupConst.PenumbraenMaleCrownGen or SetupConst.PenumbraenMaleNoCrown or SetupConst.PenumbraenMaleVoid => SetupConst.PenumbraenMaleCrown,
                SetupConst.PenumbraenFemaleCrown or SetupConst.PenumbraenFemaleNoCrown or SetupConst.PenumbraenFemaleVoid => SetupConst.PenumbraenFemaleCrown,
                SetupConst.UndeadMaleUndeadGen or SetupConst.UndeadMaleSkeleton or SetupConst.UndeadMaleSkeletonNoFlame or SetupConst.UndeadMaleZombie or SetupConst.UndeadMaleZombieNoFlame => SetupConst.UndeadMaleUndead,
                SetupConst.UndeadFemaleUndeadGen or SetupConst.UndeadFemaleSkeleton or SetupConst.UndeadFemaleSkeletonNoFlame or SetupConst.UndeadFemaleZombie or SetupConst.UndeadFemaleZombieNoFlame => SetupConst.UndeadFemaleUndead,
                SetupConst.AnakshayMale => SetupConst.HumanMale,
                SetupConst.AnakshayFemale => SetupConst.HumanFemale,
                _ => null
            };
            return standIn != null && table.ClothingBaseEffects.TryGetValue((uint)standIn, out baseEffect);
        }

        /// <summary>
        /// Builds an <see cref="AppearanceSpec"/> from a list of portal-dat <see cref="ClothingTable"/> items (for offline testing and previews).
        /// </summary>
        public static AppearanceSpec FromClothing(uint setupId, uint basePaletteId, IEnumerable<(uint clothingId, uint paletteTemplate, double shade)> items)
        {
            var subPalettes = new List<SubPaletteSpec>();
            var textureSwaps = new List<TextureSwapSpec>();
            var partSwaps = new List<PartSwapSpec>();

            foreach (var (clothingId, paletteTemplate, shade) in items)
            {
                if (!DatManager.PortalDat.AllFiles.ContainsKey(clothingId))
                    continue;

                var clothing = DatManager.PortalDat.ReadFromDat<ClothingTable>(clothingId);
                if (!TryGetClothingBase(clothing, setupId, out var baseEffect))
                    continue;

                foreach (var objEffect in baseEffect.CloObjectEffects)
                {
                    if (objEffect.ModelId != 0)
                        partSwaps.Add(new PartSwapSpec((int)objEffect.Index, objEffect.ModelId));

                    foreach (var texEffect in objEffect.CloTextureEffects)
                        textureSwaps.Add(new TextureSwapSpec((int)objEffect.Index, texEffect.OldTexture, texEffect.NewTexture));
                }

                if (clothing.ClothingSubPalEffects.TryGetValue(paletteTemplate, out var subPalEffect))
                {
                    foreach (var subPal in subPalEffect.CloSubPalettes)
                    {
                        if (!DatManager.PortalDat.AllFiles.ContainsKey(subPal.PaletteSet))
                            continue;

                        var palSet = DatManager.PortalDat.ReadFromDat<PaletteSet>(subPal.PaletteSet);
                        var palId = palSet.GetPaletteID(shade);
                        if (palId == 0)
                            continue;

                        foreach (var range in subPal.Ranges)
                        {
                            // ClothingTable ranges are already in 2048-entry palette indices (unlike wire Subpalette's 8-entry units).
                            var length = range.NumColors == 0 ? PaletteEntries : (int)range.NumColors;
                            subPalettes.Add(new SubPaletteSpec(palId, (int)range.Offset, length));
                        }
                    }
                }
            }

            return new AppearanceSpec
            {
                PaletteId = basePaletteId,
                SubPalettes = subPalettes,
                TextureSwaps = textureSwaps,
                PartSwaps = partSwaps
            };
        }
    }
}
