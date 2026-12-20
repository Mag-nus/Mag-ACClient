using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;

using HarmonyLib;

using Mag_ACClient.Core;
using Mag_ACClient.Render;
using Mag_ACClient.UI;

namespace Mag_ACClient.Mods
{
    /// <summary>
    /// Base class for client Harmony mods: creates a mod-scoped <see cref="Harmony"/> instance, applies/removes assembly patches,
    /// provides JSON settings load/save helpers, and automatically cleans up registered hooks on <see cref="Dispose"/>.
    /// </summary>
    public abstract class BasicMod : IHarmonyMod
    {
        private static readonly JsonSerializerOptions SettingsJsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            WriteIndented = true
        };

        protected BasicMod(string harmonyId = null)
        {
            HarmonyId = string.IsNullOrWhiteSpace(harmonyId) ? GetType().Assembly.GetName().Name ?? GetType().FullName : harmonyId;
            Harmony = new Harmony(HarmonyId);
        }

        public string HarmonyId { get; }
        public Harmony Harmony { get; }
        public string ModFolder { get; internal set; } = string.Empty;

        public void Initialize()
        {
            Harmony.PatchAll(GetType().Assembly);
            OnInitialize();
        }

        public void Dispose()
        {
            try
            {
                OnDispose();
            }
            finally
            {
                ModManager.UnregisterAll(this);
                UnpatchByOwner();
            }
        }

        // Unpatch by owner rather than Harmony.UnpatchAll(id), which resolves PatchMethod by MVID and misses across reloaded collectible ALCs.
        private void UnpatchByOwner()
        {
            var patched = new List<MethodBase>(Harmony.GetAllPatchedMethods());
            for (var i = 0; i < patched.Count; i++)
                Harmony.Unpatch(patched[i], HarmonyPatchType.All, HarmonyId);
        }

        protected virtual void OnInitialize()
        {
        }

        protected virtual void OnDispose()
        {
        }

        protected void RegisterCommand(string command, Func<string[], HudController, GameClient, bool> handler) =>
            ModManager.RegisterCommand(this, command, handler);

        protected void RegisterCustomGameEvent(uint eventId, Action<ReadOnlySpan<byte>, HudController, GameClient> handler) =>
            ModManager.RegisterCustomGameEvent(this, eventId, handler);

        protected void RegisterFrameUpdate(Action<double, GameWindowContext, HudController, GameClient> handler) =>
            ModManager.RegisterFrameUpdate(this, handler);

        protected void RegisterHudSync(Action<HudController> handler) =>
            ModManager.RegisterHudSync(this, handler);

        protected void RegisterHudOverlay(Action<UiDrawList, UiFont, UiRect> handler) =>
            ModManager.RegisterHudOverlay(this, handler);

        protected T LoadSettings<T>(string fileName = "Settings.json") where T : new()
        {
            if (string.IsNullOrEmpty(ModFolder))
                return new T();

            var path = Path.Combine(ModFolder, fileName);
            if (!File.Exists(path))
                return new T();

            try
            {
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path), SettingsJsonOptions) ?? new T();
            }
            catch
            {
                return new T();
            }
        }

        protected void SaveSettings<T>(T settings, string fileName = "Settings.json")
        {
            if (string.IsNullOrEmpty(ModFolder) || settings == null)
                return;

            var path = Path.Combine(ModFolder, fileName);
            File.WriteAllText(path, JsonSerializer.Serialize(settings, SettingsJsonOptions));
        }
    }
}
