using System;
using System.Collections.Generic;
using System.Reflection;

using HarmonyLib;

using Mag_ACClient.Core;
using Mag_ACClient.Render;
using Mag_ACClient.UI;

namespace Mag_ACClient.Mods
{
    /// <summary>
    /// Base class for server/engine mods that apply Harmony patches and hook low-level client/HUD callbacks.
    /// Pure utility mods should inherit <see cref="ClientMod"/> from <c>Mag-ACClient.Mods.Abstractions</c> instead.
    /// </summary>
    public abstract class HarmonyClientMod : ClientMod
    {
        protected HarmonyClientMod(string harmonyId = null)
        {
            HarmonyId = string.IsNullOrWhiteSpace(harmonyId) ? GetType().Assembly.GetName().Name ?? GetType().FullName : harmonyId;
            Harmony = new Harmony(HarmonyId);
        }

        public string HarmonyId { get; }
        public Harmony Harmony { get; }

        public override void Initialize(IModContext context)
        {
            Harmony.PatchAll(GetType().Assembly);
            base.Initialize(context);
        }

        public override void Dispose()
        {
            try
            {
                base.Dispose();
            }
            finally
            {
                UnpatchByOwner();
            }
        }

        internal int CountAppliedPatches()
        {
            var count = 0;
            foreach (var method in Harmony.GetAllPatchedMethods())
            {
                var info = Harmony.GetPatchInfo(method);
                if (info == null || !info.Owners.Contains(HarmonyId))
                    continue;
                count++;
            }
            return count;
        }

        // Unpatch by owner rather than Harmony.UnpatchAll(id), which resolves PatchMethod by MVID and misses across reloaded collectible ALCs.
        private void UnpatchByOwner()
        {
            var patched = new List<MethodBase>(Harmony.GetAllPatchedMethods());
            for (var i = 0; i < patched.Count; i++)
                Harmony.Unpatch(patched[i], HarmonyPatchType.All, HarmonyId);
        }

        protected IDisposable RegisterEngineCommand(string command, Func<string[], HudController, GameClient, bool> handler)
        {
            var token = ModManager.RegisterEngineCommand(Context, command, handler);
            Context.TrackDisposable(token);
            return token;
        }

        protected IDisposable RegisterEngineCustomGameEvent(uint eventId, Action<ReadOnlySpan<byte>, HudController, GameClient> handler)
        {
            var token = ModManager.RegisterEngineCustomGameEvent(Context, eventId, handler);
            Context.TrackDisposable(token);
            return token;
        }

        protected IDisposable RegisterEngineFrameUpdate(Action<double, ClientPhase, GameWindowContext, HudController, GameClient> handler)
        {
            var token = ModManager.RegisterEngineFrameUpdate(Context, handler);
            Context.TrackDisposable(token);
            return token;
        }

        protected IDisposable RegisterHudSync(Action<HudController> handler)
        {
            var token = ModManager.RegisterHudSync(Context, handler);
            Context.TrackDisposable(token);
            return token;
        }

        protected IDisposable RegisterHudOverlay(Action<UiDrawList, UiFont, UiRect> handler)
        {
            var token = ModManager.RegisterHudOverlay(Context, handler);
            Context.TrackDisposable(token);
            return token;
        }
    }
}
