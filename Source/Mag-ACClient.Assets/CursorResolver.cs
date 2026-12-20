using System;

using ACE.DatLoader;
using ACE.DatLoader.FileTypes;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// Retail ClientUISystem target cursor modes (0x00564630).
    /// </summary>
    public enum CursorTargetMode
    {
        None = 0,
        Use = 1,
        Examine = 2,
        UseWithTarget = 3
    }

    /// <summary>
    /// Combat cursor categories mapped in retail ClientUISystem::UpdateCursorState.
    /// </summary>
    public enum CursorCombatCategory
    {
        Peace = 0,
        MeleeOrMissile = 1,
        Magic = 2
    }

    /// <summary>
    /// Resolved retail cursor enum, DAT texture ID, and hotspot coordinates.
    /// </summary>
    public readonly record struct CursorVisualState(uint EnumId, uint TextureId, int HotspotX, int HotspotY);

    /// <summary>
    /// Resolves retail OS cursor DIDs from DidMapper 0x25000006 (ClientUISystem::UpdateCursorState, 0x00564630)
    /// and decodes cursor textures to RGBA for OS cursor upload.
    /// </summary>
    public static class CursorResolver
    {
        public const uint CursorDidMapperId = 0x25000006u;

        public static CursorVisualState ResolveState(
            bool hasHoverObject,
            bool busy,
            CursorTargetMode targetMode,
            bool useTargetCompatible,
            CursorCombatCategory combatCategory)
        {
            uint enumId;
            var hotspotX = 0;
            var hotspotY = 0;

            if (busy)
            {
                enumId = hasHoverObject ? 15u : 14u;
            }
            else if (targetMode != CursorTargetMode.None)
            {
                switch (targetMode)
                {
                    case CursorTargetMode.Use:
                        enumId = hasHoverObject ? 13u : 12u;
                        hotspotX = 14;
                        hotspotY = 14;
                        break;
                    case CursorTargetMode.Examine:
                        enumId = hasHoverObject ? 11u : 10u;
                        break;
                    case CursorTargetMode.UseWithTarget:
                        enumId = !hasHoverObject ? 39u : (useTargetCompatible ? 40u : 41u);
                        hotspotX = 14;
                        hotspotY = 14;
                        break;
                    default:
                        enumId = hasHoverObject ? 2u : 1u;
                        break;
                }
            }
            else
            {
                enumId = combatCategory switch
                {
                    CursorCombatCategory.MeleeOrMissile => hasHoverObject ? 4u : 3u,
                    CursorCombatCategory.Magic => hasHoverObject ? 6u : 5u,
                    _ => hasHoverObject ? 2u : 1u
                };
            }

            return new CursorVisualState(enumId, ResolveCursorTextureId(enumId), hotspotX, hotspotY);
        }

        public static uint ResolveCursorTextureId(uint enumId)
        {
            var portal = DatManager.PortalDat;
            if (portal == null || !portal.AllFiles.ContainsKey(CursorDidMapperId))
                return 0u;

            var mapper = portal.ReadFromDat<DidMapper>(CursorDidMapperId);
            if (mapper == null)
                return 0u;

            if (mapper.ClientEnumToID.TryGetValue(enumId, out var clientDid))
                return clientDid;
            if (mapper.ServerEnumToID.TryGetValue(enumId, out var serverDid))
                return serverDid;
            return 0u;
        }

        public static (byte[] Rgba, int Width, int Height) DecodeCursorRgba(uint textureId)
        {
            if (textureId == 0)
                return (null, 0, 0);

            var tex = TerrainBuilder.ReadTexture(textureId);
            if (tex == null || tex.SourceData == null || tex.Width <= 0 || tex.Height <= 0)
                return (null, 0, 0);

            var rgba = TextureDecoder.ToRgba(tex, out var width, out var height);
            if (rgba == null || width <= 0 || height <= 0)
                return (null, 0, 0);

            return (rgba, width, height);
        }
    }
}
