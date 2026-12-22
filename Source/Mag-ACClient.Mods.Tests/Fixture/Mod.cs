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

    public sealed class Mod : HarmonyClientMod
    {
        internal static string ActiveTag = "[MOD]";
        internal static int CustomEventHits;
        internal static int HudSyncHits;
        internal static int HudOverlayHits;
        internal static int FrameUpdateHits;
        internal static ClientPhase LastPhase;

        public Mod() : base("MagAC.SampleClientMod")
        {
        }

        protected override void OnInitialize(IModContext context)
        {
            var settings = context.Storage.LoadJson<SampleSettings>();
            ActiveTag = settings.Tag;

            RegisterEngineCommand("samplecmd", (parts, hud, _) =>
            {
                hud?.AddChatMessage($"{ActiveTag} cmd:{string.Join(',', parts)}");
                return true;
            });

            RegisterEngineCustomGameEvent(0x7777u, (payload, hud, _) =>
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

            context.OnFrameUpdate((_, phase) =>
            {
                FrameUpdateHits++;
                LastPhase = phase;
            });
        }

        protected override void OnDispose()
        {
            ActiveTag = string.Empty;
        }
    }

    public sealed class FaultingMod : ClientMod
    {
        protected override void OnInitialize(IModContext context)
        {
            context.OnFrameUpdate((_, _) => throw new InvalidOperationException("Simulated frame failure"));
        }
    }

    public sealed class ServiceProviderMod : ClientMod
    {
        protected override void OnInitialize(IModContext context)
        {
            context.Services.Register<IFormatProvider>(System.Globalization.CultureInfo.InvariantCulture);
            context.Storage.SaveJson(new SampleSettings { Tag = "scoped-char" }, "Scoped.json", ModStorageScope.Character);
            context.Storage.SaveJson(new SampleSettings { Tag = "scoped-monarch" }, "Monarch.json", ModStorageScope.Custom, "monarch_42");
        }
    }

    public sealed class CoreUIMod : ClientMod
    {
        protected override void OnInitialize(IModContext context)
        {
            context.RegisterCommand("coreui", _ => true);
        }
    }

    [HarmonyPatch(typeof(LiveSessionController), nameof(LiveSessionController.FormatCoordinates), typeof(Vector3))]
    internal static class FormatCoordinatesPatch
    {
        public static void Postfix(ref string __result)
        {
            if (string.IsNullOrEmpty(Mod.ActiveTag))
                return;
            __result = $"{Mod.ActiveTag} {__result}";
        }
    }
}
