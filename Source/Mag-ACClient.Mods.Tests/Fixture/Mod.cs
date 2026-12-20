using System;
using System.Numerics;

using HarmonyLib;

using Mag_ACClient;
using Mag_ACClient.Mods;
using Mag_ACClient.UI;

namespace SampleClientMod
{
    public sealed class SampleSettings
    {
        public string Tag { get; set; } = "[MOD]";
    }

    public sealed class Mod : BasicMod
    {
        internal static string ActiveTag = "[MOD]";
        internal static int CustomEventHits;
        internal static int HudSyncHits;
        internal static int HudOverlayHits;
        internal static int FrameUpdateHits;

        public Mod() : base("MagAC.SampleClientMod")
        {
        }

        protected override void OnInitialize()
        {
            var settings = LoadSettings<SampleSettings>();
            ActiveTag = settings.Tag;

            RegisterCommand("samplecmd", (parts, hud, _) =>
            {
                hud?.AddChatMessage($"{ActiveTag} cmd:{string.Join(',', parts)}");
                return true;
            });

            RegisterCustomGameEvent(0x7777u, (payload, hud, _) =>
            {
                CustomEventHits++;
                hud?.AddChatMessage($"{ActiveTag} event:{payload.Length}");
            });

            RegisterHudSync(hud =>
            {
                HudSyncHits++;
                if (hud != null)
                    hud.WorldHoverTooltip = ActiveTag;
            });

            RegisterHudOverlay((list, _, clip) =>
            {
                HudOverlayHits++;
                list?.AddSolid(new UiRect(0, 0, 4, 4), UiColor.White, clip);
            });

            RegisterFrameUpdate((_, _, _, _) => FrameUpdateHits++);
        }

        protected override void OnDispose()
        {
            ActiveTag = string.Empty;
        }
    }

    [HarmonyPatch(typeof(LiveSessionController), nameof(LiveSessionController.FormatCoordinates), typeof(Vector3))]
    internal static class FormatCoordinatesPatch
    {
        public static void Postfix(ref string __result)
        {
            __result = $"{Mod.ActiveTag} {__result}";
        }
    }
}
