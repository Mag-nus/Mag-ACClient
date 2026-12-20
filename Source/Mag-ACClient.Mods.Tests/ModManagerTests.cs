using System;
using System.IO;
using System.Numerics;
using System.Runtime.Loader;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Mods;
using Mag_ACClient.UI;

[assembly: DoNotParallelize]

namespace Mag_ACClient.Mods.Tests
{
    [TestClass]
    public sealed class ModManagerTests
    {
        private string tempModsRoot;

        [TestInitialize]
        public void Setup()
        {
            ModManager.Shutdown();
            tempModsRoot = Path.Combine(Path.GetTempPath(), "MagACClient_ModTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempModsRoot);
        }

        [TestCleanup]
        public void Cleanup()
        {
            ModManager.Shutdown();
            if (Directory.Exists(tempModsRoot))
                Directory.Delete(tempModsRoot, recursive: true);
        }

        private string StageSampleMod(string folderName = "SampleClientMod", string name = "SampleClientMod", bool enabled = true, uint priority = 10, string settingsTag = null)
        {
            var srcDll = Path.Combine(AppContext.BaseDirectory, "FixtureMods", "SampleClientMod", "SampleClientMod.dll");
            Assert.IsTrue(File.Exists(srcDll), $"Fixture DLL missing at {srcDll}");

            var modDir = Path.Combine(tempModsRoot, folderName);
            Directory.CreateDirectory(modDir);
            File.Copy(srcDll, Path.Combine(modDir, folderName + ".dll"), overwrite: true);

            var metaJson = $@"{{
  ""Name"": ""{name}"",
  ""Author"": ""Test"",
  ""Description"": ""Fixture mod"",
  ""Version"": ""1.2"",
  ""Priority"": {priority},
  ""Enabled"": {(enabled ? "true" : "false")},
  ""HotReload"": false
}}";
            File.WriteAllText(Path.Combine(modDir, ModMetadata.FileName), metaJson);

            if (settingsTag != null)
                File.WriteAllText(Path.Combine(modDir, "Settings.json"), $@"{{ ""Tag"": ""{settingsTag}"" }}");

            return modDir;
        }

        [TestMethod]
        public void LoadPatchInvokeHooksAndUnload_RestoresOriginalBehaviorAndCleansHooks()
        {
            var baseline = LiveSessionController.FormatCoordinates(Vector3.Zero);
            Assert.IsFalse(baseline.StartsWith("[CUSTOM]", StringComparison.Ordinal));

            StageSampleMod(settingsTag: "[CUSTOM]");
            ModManager.Initialize(tempModsRoot);

            Assert.AreEqual(1, ModManager.Mods.Count);
            var mod = ModManager.GetModByName("SampleClientMod");
            Assert.IsNotNull(mod);
            Assert.AreEqual(ModStatus.Active, mod.Status);
            Assert.IsNotNull(mod.ModAssembly);
            var loadContext = AssemblyLoadContext.GetLoadContext(mod.ModAssembly);
            Assert.IsNotNull(loadContext);
            Assert.AreNotSame(AssemblyLoadContext.Default, loadContext);
            Assert.IsTrue(loadContext.IsCollectible);

            // Harmony postfix must be live across the isolated AssemblyLoadContext boundary.
            var patched = LiveSessionController.FormatCoordinates(Vector3.Zero);
            Assert.AreEqual($"[CUSTOM] {baseline}", patched);

            // Verify all generic extension hooks dispatch and clean up on Disable().
            var hud = new HudController(loadRetailLayouts: false);
            hud.CustomSync = ModManager.DispatchHudSync;
            hud.CustomOverlayDraw = ModManager.DispatchHudOverlay;

            Assert.IsTrue(ModManager.TryDispatchCommand("samplecmd", new[] { "/samplecmd", "arg1" }, hud, null));
            Assert.IsTrue(ModManager.DispatchCustomGameEvent(0x7777u, new byte[] { 1, 2, 3, 4 }, hud, null));
            Assert.IsFalse(ModManager.DispatchCustomGameEvent(0x9999u, new byte[] { 1 }, hud, null));

            var drawList = new UiDrawList();
            hud.BuildDrawList(drawList, _ => (16, 16));
            Assert.AreEqual("[CUSTOM]", hud.WorldHoverTooltip);
            Assert.IsTrue(drawList.Quads.Count > 0);

            ModManager.DispatchFrameUpdate(0.016, null, hud, null);

            // Disable must cleanly unpatch Harmony and unregister every hook owned by the mod.
            Assert.IsTrue(ModManager.DisableMod("SampleClientMod"));
            Assert.AreEqual(ModStatus.Inactive, mod.Status);
            Assert.AreEqual(baseline, LiveSessionController.FormatCoordinates(Vector3.Zero));
            Assert.IsFalse(ModManager.TryDispatchCommand("samplecmd", new[] { "/samplecmd" }, hud, null));
            Assert.IsFalse(ModManager.DispatchCustomGameEvent(0x7777u, new byte[] { 1 }, hud, null));
        }

        [TestMethod]
        public void CliOverrides_ControlModEnableDisableAndGlobalSwitch()
        {
            StageSampleMod(folderName: "SampleClientMod", name: "SampleClientMod", enabled: false);

            // Disabled in Meta.json -> stays unloaded unless --enable-mod overrides it.
            ModManager.Initialize(tempModsRoot);
            Assert.AreEqual(ModStatus.Unloaded, ModManager.GetModByName("SampleClientMod").Status);

            ModManager.Initialize(tempModsRoot, enableMods: new[] { "SampleClientMod" });
            Assert.AreEqual(ModStatus.Active, ModManager.GetModByName("SampleClientMod").Status);

            ModManager.Initialize(tempModsRoot, enableMods: new[] { "SampleClientMod" }, disableMods: new[] { "SampleClientMod" });
            Assert.AreEqual(ModStatus.Unloaded, ModManager.GetModByName("SampleClientMod").Status);

            ModManager.Initialize(tempModsRoot, disabled: true, enableMods: new[] { "SampleClientMod" });
            Assert.IsTrue(ModManager.ModsDisabled);
            Assert.AreEqual(0, ModManager.Mods.Count);
        }

        [TestMethod]
        public void DuplicateModNames_HigherPriorityWinsAndLowerMarkedConflict()
        {
            StageSampleMod(folderName: "ModLow", name: "SharedMod", enabled: true, priority: 5);
            StageSampleMod(folderName: "ModHigh", name: "SharedMod", enabled: true, priority: 50);

            ModManager.Initialize(tempModsRoot);

            Assert.AreEqual(2, ModManager.Mods.Count);
            Assert.AreEqual("ModHigh", ModManager.Mods[0].FolderName);
            Assert.AreEqual(ModStatus.Active, ModManager.Mods[0].Status);
            Assert.AreEqual("ModLow", ModManager.Mods[1].FolderName);
            Assert.AreEqual(ModStatus.NameConflict, ModManager.Mods[1].Status);
        }

        [TestMethod]
        public void ReloadAll_ReloadsUpdatedSettingsAndReappliesPatches()
        {
            var baseline = LiveSessionController.FormatCoordinates(Vector3.Zero);
            var modDir = StageSampleMod(settingsTag: "[V1]");

            ModManager.Initialize(tempModsRoot);
            Assert.AreEqual($"[V1] {baseline}", LiveSessionController.FormatCoordinates(Vector3.Zero));

            File.WriteAllText(Path.Combine(modDir, "Settings.json"), @"{ ""Tag"": ""[V2]"" }");
            ModManager.ReloadAll();

            Assert.AreEqual(1, ModManager.Mods.Count);
            Assert.AreEqual(ModStatus.Active, ModManager.Mods[0].Status);
            Assert.AreEqual($"[V2] {baseline}", LiveSessionController.FormatCoordinates(Vector3.Zero));
        }
    }
}
