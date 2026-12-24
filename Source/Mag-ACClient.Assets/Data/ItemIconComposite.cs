using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.DatLoader;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.Assets
{
    public readonly record struct IconRgba(int Width, int Height, byte[] Data);

    public readonly record struct ItemIconSpec(
        uint IconId,
        uint OverlayId = 0,
        uint UnderlayId = 0,
        ItemType ItemType = ItemType.None,
        UiEffects Effects = UiEffects.Undef,
        bool IsPlayer = false,
        bool BlackKey = false,
        bool ForDrag = false,
        uint SpellId = 0,
        bool IsSpellComponent = false);

    public readonly record struct RenderedItemIcons(IconRgba Icon, IconRgba DragIcon);

    /// <summary>
    /// Retail item icon compositor (IconData::RenderIcons @ 0x0058D180): composites 32x32 slot icons and drag icons
    /// from ItemType background, underlay, base icon, overlay, and UiEffects white-pixel replacement.
    /// </summary>
    public static class ItemIconComposite
    {
        public const int IconSize = 32;
        public const uint MasterDidMapperId = 0x25000000u;
        public const uint BackgroundsMasterEnum = 0x10000004u;
        public const uint EffectsMasterEnum = 0x10000005u;
        public const uint SpellPowerBackgroundsMasterEnum = 0x10000006u;
        public const uint SpellOverlaysMasterEnum = 0x10000007u;
        public const uint UiAssetMasterEnum = 7u;
        public const uint PlayerIconAssetEnum = 0x10000004u;
        public const uint DefaultEnumKey = 0x21u;
        public const uint DefaultPlayerIconId = 0x0600127Eu;
        public const uint DefaultBackgroundId = 0x060011D4u;
        public const uint DefaultEffectId = 0x060011C5u;

        // Retail EoR fallback tables (used when DidMapper 0x25000000 is not loaded, e.g. unit tests).
        private static readonly Dictionary<uint, uint> FallbackBackgrounds = new Dictionary<uint, uint>
        {
            [1] = 0x060011CBu,  // MeleeWeapon
            [2] = 0x060011CFu,  // Armor
            [3] = 0x060011F3u,  // Clothing
            [4] = 0x060011D5u,  // Jewelry
            [5] = 0x060011D1u,  // Creature
            [6] = 0x060011CCu,  // Food
            [7] = 0x060011F4u,  // Money
            [9] = 0x060011D2u,  // MissileWeapon
            [10] = 0x060011CEu, // Container
            [11] = 0x060011D0u, // Useless
            [12] = 0x060011D3u, // Gem
            [13] = 0x060011CDu, // SpellComponents
            [21] = 0x060013F6u, // Caster
            [DefaultEnumKey] = DefaultBackgroundId
        };

        private static readonly Dictionary<uint, uint> FallbackEffects = new Dictionary<uint, uint>
        {
            [1] = 0x060011CAu,  // Magical
            [2] = 0x060011C6u,  // Poisoned
            [3] = 0x06001B05u,  // BoostHealth
            [4] = 0x060011CAu,  // BoostMana
            [5] = 0x06001B06u,  // BoostStamina
            [6] = 0x06001B2Eu,  // Fire
            [7] = 0x06001B2Du,  // Lightning
            [8] = 0x06001B2Fu,  // Frost
            [9] = 0x06001B2Cu,  // Acid
            [10] = 0x060033C3u, // Bludgeoning
            [11] = 0x060033C4u, // Slashing
            [12] = 0x060033C2u, // Piercing
            [DefaultEnumKey] = DefaultEffectId
        };

        private static Dictionary<uint, uint> cachedBackgrounds;
        private static Dictionary<uint, uint> cachedEffects;
        private static Dictionary<uint, uint> cachedSpellPowerBackgrounds;
        private static Dictionary<uint, uint> cachedSpellOverlays;
        private static Dictionary<uint, uint> cachedUiAssets;
        private static uint cachedPlayerIcon;
        private static object cachedPortalDat;

        public static uint ResolveUiAssetId(uint enumKey)
        {
            EnsureMapsLoaded();
            if (cachedUiAssets != null && cachedUiAssets.TryGetValue(enumKey, out var id))
                return id;
            return 0;
        }

        public static int LowestSetBit(uint value) => value == 0 ? -1 : BitOperations.TrailingZeroCount(value);

        public static (uint IconId, uint OverlayId, uint UnderlayId, uint BackgroundId, uint EffectsId) ResolveLayerIds(ItemIconSpec spec)
        {
            EnsureMapsLoaded();
            var iconId = spec.IsPlayer ? cachedPlayerIcon : spec.IconId;
            var itemType = spec.IsPlayer ? (uint)ItemType.Container : (uint)spec.ItemType;

            var bgKey = (uint)(LowestSetBit(itemType) + 1);
            if (bgKey == 0)
                bgKey = DefaultEnumKey;
            if (!cachedBackgrounds.TryGetValue(bgKey, out var bgId) || bgId == 0)
                cachedBackgrounds.TryGetValue(DefaultEnumKey, out bgId);
            if (bgId == 0)
                bgId = DefaultBackgroundId;

            var fxKey = (uint)(LowestSetBit((uint)spec.Effects) + 1);
            uint fxId = 0;
            if (fxKey != 0)
                cachedEffects.TryGetValue(fxKey, out fxId);
            if (fxId == 0)
                cachedEffects.TryGetValue(DefaultEnumKey, out fxId);
            if (fxId == 0)
                fxId = DefaultEffectId;

            return (iconId, spec.OverlayId, spec.UnderlayId, bgId, fxId);
        }

        public static RenderedItemIcons Render(IconRgba? icon, IconRgba? overlay, IconRgba? underlay, IconRgba? background, IconRgba? effects)
        {
            // Surface 1 (DragIcon): icon SrcCopy -> overlay 4-channel alpha -> replace opaque white with effects.
            var drag = new IconRgba(IconSize, IconSize, new byte[IconSize * IconSize * 4]);
            Blit(drag, icon, SrcCopy);
            Blit(drag, overlay, FourChannelAlpha);
            ReplaceWhite(drag, effects);

            // Surface 2 (Slot Icon): background SrcCopy -> underlay 3-channel alpha -> drag 3-channel alpha.
            var tile = new IconRgba(IconSize, IconSize, new byte[IconSize * IconSize * 4]);
            Blit(tile, background, SrcCopy);
            Blit(tile, underlay, ThreeChannelAlpha);
            Blit(tile, drag, ThreeChannelAlpha);
            return new RenderedItemIcons(tile, drag);
        }

        public static RenderedItemIcons RenderFromDat(ItemIconSpec spec)
        {
            var (iconId, overlayId, underlayId, bgId, fxId) = ResolveLayerIds(spec);
            var icon = LoadLayer(iconId, spec.BlackKey);
            var overlay = LoadLayer(overlayId, spec.BlackKey);
            var underlay = LoadLayer(underlayId, spec.BlackKey);
            var bg = LoadLayer(bgId, false);
            var fx = LoadLayer(fxId, false);
            return Render(icon, overlay, underlay, bg, fx);
        }

        /// <summary>
        /// Retail ClientMagicSystem::CompositeSpellIcon (MagicSystem.c:401-470): resolves power backdrop (0x10000006),
        /// base spell icon, reversal color (0x10000007 key 1/2), and Fellowship (4) or Self (3) overlay.
        /// </summary>
        public static (uint PowerBgId, uint BaseIconId, uint ReversalId, uint OverlayId) ResolveSpellLayerIds(uint spellId, uint fallbackIconId = 0)
        {
            EnsureMapsLoaded();
            var spellTable = DatManager.PortalDat?.SpellTable;
            if (spellTable == null || !spellTable.Spells.TryGetValue(spellId & 0xFFFFu, out var spellBase))
                return (0u, fallbackIconId, 0u, 0u);

            var powerLevel = spellBase.Formula != null && spellBase.Formula.Count > 0
                ? SpellFormulaResolver.GetScarabPowerLevel(spellBase.Formula[0])
                : 0u;
            uint powerBgId = 0u;
            if (cachedSpellPowerBackgrounds != null && powerLevel != 0u)
                cachedSpellPowerBackgrounds.TryGetValue(powerLevel, out powerBgId);

            var reversalKey = (spellBase.Bitfield & 0x10u) != 0 ? 1u : 2u;
            uint reversalId = 0u;
            if (cachedSpellOverlays != null)
                cachedSpellOverlays.TryGetValue(reversalKey, out reversalId);

            uint overlayKey = (spellBase.Bitfield & 0x2000u) != 0 ? 4u : ((spellBase.Bitfield & 0x08u) != 0 ? 3u : 0u);
            uint overlayId = 0u;
            if (overlayKey != 0u && cachedSpellOverlays != null)
                cachedSpellOverlays.TryGetValue(overlayKey, out overlayId);

            return (powerBgId, spellBase.Icon != 0u ? spellBase.Icon : fallbackIconId, reversalId, overlayId);
        }

        public static IconRgba RenderSpell(IconRgba? powerBg, IconRgba? baseIcon, IconRgba? reversal, IconRgba? overlay)
        {
            var dst = new IconRgba(IconSize, IconSize, new byte[IconSize * IconSize * 4]);
            Blit(dst, powerBg, SrcCopy);
            Blit(dst, baseIcon, FourChannelAlpha);
            ReplaceWhite(dst, reversal);
            Blit(dst, overlay, FourChannelAlpha);
            return dst;
        }

        public static IconRgba? RenderSpellFromDat(uint spellId, uint fallbackIconId = 0)
        {
            var (powerBgId, baseIconId, reversalId, overlayId) = ResolveSpellLayerIds(spellId, fallbackIconId);
            if (powerBgId == 0u && baseIconId == 0u)
                return null;

            var powerBg = LoadLayer(powerBgId, false);
            var baseIcon = LoadLayer(baseIconId, false);
            if (!powerBg.HasValue && !baseIcon.HasValue)
                return null;

            var reversal = LoadLayer(reversalId, false);
            var overlay = LoadLayer(overlayId, false);
            return RenderSpell(powerBg, baseIcon, reversal, overlay);
        }

        /// <summary>
        /// A spell component's icon as a spell formula shows it: its white outline turned black.
        /// retail: ClientMagicSystem::CompositeSpellComponentIcon
        /// </summary>
        public static IconRgba? RenderSpellComponentFromDat(uint iconId)
        {
            var icon = LoadLayer(iconId, false);
            if (icon.HasValue)
            {
                var black = new IconRgba(icon.Value.Width, icon.Value.Height, new byte[icon.Value.Data.Length]);
                for (var i = 3; i < black.Data.Length; i += 4)
                    black.Data[i] = 255;
                ReplaceWhite(icon.Value, black);
            }

            return icon;
        }

        public static IconRgba KeyBlackTransparent(IconRgba img)
        {
            var copy = (byte[])img.Data.Clone();
            for (var i = 0; i < copy.Length; i += 4)
                if (copy[i] == 0 && copy[i + 1] == 0 && copy[i + 2] == 0)
                    copy[i + 3] = 0;
            return new IconRgba(img.Width, img.Height, copy);
        }

        /// <summary>
        /// Retail SurfaceWindow::ReplaceColor(RGBAColor(1,1,1,1), effects): replaces every opaque white pixel with the effect texture pixel.
        /// </summary>
        public static void ReplaceWhite(IconRgba dst, IconRgba? replacement)
        {
            if (replacement == null)
                return;

            var repl = replacement.Value;
            if (repl.Width < dst.Width || repl.Height < dst.Height)
                return;

            var p = dst.Data;
            for (var y = 0; y < dst.Height; y++)
            {
                for (var x = 0; x < dst.Width; x++)
                {
                    var i = (y * dst.Width + x) * 4;
                    if (p[i] == 255 && p[i + 1] == 255 && p[i + 2] == 255 && p[i + 3] == 255)
                    {
                        var j = (y * repl.Width + x) * 4;
                        p[i] = repl.Data[j];
                        p[i + 1] = repl.Data[j + 1];
                        p[i + 2] = repl.Data[j + 2];
                        p[i + 3] = repl.Data[j + 3];
                    }
                }
            }
        }

        private delegate void BlitPixel(byte[] dst, int d, byte[] src, int s);

        private static void Blit(IconRgba dst, IconRgba? srcOpt, BlitPixel op)
        {
            if (srcOpt == null)
                return;

            var src = srcOpt.Value;
            var w = Math.Min(dst.Width, src.Width);
            var h = Math.Min(dst.Height, src.Height);
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                    op(dst.Data, (y * dst.Width + x) * 4, src.Data, (y * src.Width + x) * 4);
        }

        private static void SrcCopy(byte[] dst, int d, byte[] src, int s)
        {
            dst[d] = src[s];
            dst[d + 1] = src[s + 1];
            dst[d + 2] = src[s + 2];
            dst[d + 3] = src[s + 3];
        }

        // Retail SoftwareBlitAndColor BlitOp_ThreeChannelAlpha @ 0x006606C0 (preserves destination alpha).
        private static void ThreeChannelAlpha(byte[] dst, int d, byte[] src, int s)
        {
            var a = src[s + 3];
            if (a == 0)
                return;
            if (a == 255)
            {
                dst[d] = src[s];
                dst[d + 1] = src[s + 1];
                dst[d + 2] = src[s + 2];
                return;
            }

            var w = a + 1;
            for (var c = 0; c < 3; c++)
                dst[d + c] = (byte)Math.Clamp(dst[d + c] - ((dst[d + c] * w) >> 8) + ((src[s + c] * w) >> 8), 0, 255);
        }

        // Retail SoftwareBlitAndColor BlitOp_FourChannelAlpha @ 0x0066BD70 (non-premultiplied over).
        private static void FourChannelAlpha(byte[] dst, int d, byte[] src, int s)
        {
            var a = src[s + 3];
            if (a == 0)
                return;
            var da = dst[d + 3];
            if (a == 255 || da == 0)
            {
                SrcCopy(dst, d, src, s);
                return;
            }

            var w = a + 1;
            var outA = (da + 1) + w - (((da + 1) * w) >> 8);
            for (var c = 0; c < 3; c++)
                dst[d + c] = (byte)Math.Clamp((int)Math.Round(dst[d + c] - ((dst[d + c] - src[s + c]) * (double)w) / outA), 0, 255);
            dst[d + 3] = (byte)Math.Clamp(outA - 1, 0, 255);
        }

        private static IconRgba? LoadLayer(uint textureId, bool blackKey)
        {
            if (textureId == 0 || DatManager.PortalDat == null)
                return null;

            if (!TextureDecoder.TryReadRgba(textureId, out var rgba, out var width, out var height, out _))
                return null;

            var img = new IconRgba(width, height, rgba);
            return blackKey ? KeyBlackTransparent(img) : img;
        }

        private static void EnsureMapsLoaded()
        {
            var portal = DatManager.PortalDat;
            if (cachedBackgrounds != null && ReferenceEquals(cachedPortalDat, portal))
                return;

            cachedBackgrounds = new Dictionary<uint, uint>(FallbackBackgrounds);
            cachedEffects = new Dictionary<uint, uint>(FallbackEffects);
            cachedSpellPowerBackgrounds = new Dictionary<uint, uint>();
            cachedSpellOverlays = new Dictionary<uint, uint>();
            cachedUiAssets = new Dictionary<uint, uint>();
            cachedPlayerIcon = DefaultPlayerIconId;
            cachedPortalDat = portal;

            if (portal == null || !portal.AllFiles.ContainsKey(MasterDidMapperId))
                return;

            var master = portal.ReadFromDat<DidMapper>(MasterDidMapperId);
            if (master.ClientEnumToID.TryGetValue(BackgroundsMasterEnum, out var bgMapId) && portal.AllFiles.ContainsKey(bgMapId))
            {
                var bgMap = portal.ReadFromDat<DidMapper>(bgMapId);
                if (bgMap.ClientEnumToID.Count > 0)
                    cachedBackgrounds = new Dictionary<uint, uint>(bgMap.ClientEnumToID);
            }

            if (master.ClientEnumToID.TryGetValue(EffectsMasterEnum, out var fxMapId) && portal.AllFiles.ContainsKey(fxMapId))
            {
                var fxMap = portal.ReadFromDat<DidMapper>(fxMapId);
                if (fxMap.ClientEnumToID.Count > 0)
                    cachedEffects = new Dictionary<uint, uint>(fxMap.ClientEnumToID);
            }

            if (master.ClientEnumToID.TryGetValue(SpellPowerBackgroundsMasterEnum, out var spBgId) && portal.AllFiles.ContainsKey(spBgId))
            {
                var spBgMap = portal.ReadFromDat<DidMapper>(spBgId);
                if (spBgMap.ClientEnumToID.Count > 0)
                    cachedSpellPowerBackgrounds = new Dictionary<uint, uint>(spBgMap.ClientEnumToID);
            }

            if (master.ClientEnumToID.TryGetValue(SpellOverlaysMasterEnum, out var spOvId) && portal.AllFiles.ContainsKey(spOvId))
            {
                var spOvMap = portal.ReadFromDat<DidMapper>(spOvId);
                if (spOvMap.ClientEnumToID.Count > 0)
                    cachedSpellOverlays = new Dictionary<uint, uint>(spOvMap.ClientEnumToID);
            }

            if (master.ClientEnumToID.TryGetValue(UiAssetMasterEnum, out var uiAssetId) && portal.AllFiles.ContainsKey(uiAssetId))
            {
                var uiAsset = portal.ReadFromDat<DidMapper>(uiAssetId);
                if (uiAsset.ClientEnumToID.Count > 0)
                    cachedUiAssets = new Dictionary<uint, uint>(uiAsset.ClientEnumToID);
                if (uiAsset.ClientEnumToID.TryGetValue(PlayerIconAssetEnum, out var pIcon) && pIcon != 0)
                    cachedPlayerIcon = pIcon;
            }
        }
    }
}
