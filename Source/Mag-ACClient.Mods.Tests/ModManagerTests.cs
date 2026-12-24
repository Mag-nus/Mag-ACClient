using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Runtime.Loader;
using System.Text.Json;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.UI;

[assembly: DoNotParallelize]

namespace Mag_ACClient.Mods.Tests
{
    [TestClass]
    public sealed class ModManagerTests
    {
        private string tempRoot;
        private string tempModsRoot;
        private string tempStatePath;
        private string tempDataRoot;
        private string tempSentinelPath;

        [TestInitialize]
        public void Setup()
        {
            ModManager.Shutdown();
            tempRoot = Path.Combine(Path.GetTempPath(), "MagACClient_ModTests_" + Guid.NewGuid().ToString("N"));
            tempModsRoot = Path.Combine(tempRoot, "Mods");
            tempStatePath = Path.Combine(tempRoot, "UserData", "mods-state.json");
            tempDataRoot = Path.Combine(tempRoot, "UserData", "ModData");
            tempSentinelPath = Path.Combine(tempRoot, "UserData", ".mod-startup.lock");
            Directory.CreateDirectory(tempModsRoot);
        }

        [TestCleanup]
        public void Cleanup()
        {
            ModManager.Shutdown();
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }

        private string StageMod(
            string folderName,
            ModManifest manifest,
            string dllFileName = "SampleClientMod.dll",
            string settingsTag = null)
        {
            var srcDll = Path.Combine(AppContext.BaseDirectory, "FixtureMods", "SampleClientMod", "SampleClientMod.dll");
            Assert.IsTrue(File.Exists(srcDll), $"Fixture DLL missing at {srcDll}");

            var modDir = Path.Combine(tempModsRoot, folderName);
            Directory.CreateDirectory(modDir);
            if (!string.IsNullOrEmpty(dllFileName))
                File.Copy(srcDll, Path.Combine(modDir, dllFileName), overwrite: true);

            File.WriteAllText(
                Path.Combine(modDir, ModManifest.FileName),
                JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));

            if (settingsTag != null)
            {
                var settingsDir = Path.Combine(tempDataRoot, ModStorage.SanitizePathSegment(manifest.EffectiveId), "global");
                Directory.CreateDirectory(settingsDir);
                File.WriteAllText(Path.Combine(settingsDir, "Settings.json"), $@"{{ ""Tag"": ""{settingsTag}"" }}");
            }

            return modDir;
        }

        private void InitManager(
            bool disabled = false,
            IEnumerable<string> enableMods = null,
            IEnumerable<string> disableMods = null,
            bool useStartupSentinel = false)
        {
            ModManager.Initialize(
                modsDirectory: tempModsRoot,
                disabled: disabled,
                enableMods: enableMods,
                disableMods: disableMods,
                useStartupSentinel: useStartupSentinel,
                statePath: tempStatePath,
                modDataRoot: tempDataRoot,
                sentinelPath: tempSentinelPath);
        }

        [TestMethod]
        public void ExplicitAssembly_SupportsRenamedFolderAndRejectsMissingAssemblyField()
        {
            StageMod("RenamedFolder", new ModManifest
            {
                Id = "test.renamed",
                Name = "Renamed",
                Assembly = "SampleClientMod.dll",
                EntryType = "SampleClientMod.CoreUIMod"
            });
            StageMod("MissingAsm", new ModManifest
            {
                Id = "test.missingasm",
                Name = "MissingAsm",
                Assembly = ""
            });

            InitManager();

            Assert.AreEqual(ModStatus.Active, ModManager.GetMod("test.renamed").Status);
            var missing = ModManager.GetMod("test.missingasm");
            Assert.AreEqual(ModStatus.LoadFailure, missing.Status);
            StringAssert.Contains(missing.StatusDetail, "Assembly");
        }

        [TestMethod]
        public void LoadPatchInvokeHooksAndUnload_RestoresOriginalBehaviorAndCleansHooks()
        {
            var baseline = LiveSessionController.FormatCoordinates(Vector3.Zero);
            Assert.IsFalse(baseline.StartsWith("[CUSTOM]", StringComparison.Ordinal));

            StageMod("SampleClientMod", new ModManifest
            {
                Id = "test.sample",
                Name = "SampleClientMod",
                Assembly = "SampleClientMod.dll",
                Version = "1.2.0",
                Priority = 10,
                HotReload = false
            }, settingsTag: "[CUSTOM]");

            InitManager();

            Assert.AreEqual(1, ModManager.Mods.Count);
            var mod = ModManager.GetMod("test.sample");
            Assert.IsNotNull(mod);
            Assert.AreEqual(ModStatus.Active, mod.Status);
            Assert.IsNotNull(mod.ModAssembly);

            var loadContext = AssemblyLoadContext.GetLoadContext(mod.ModAssembly);
            Assert.IsNotNull(loadContext);
            Assert.AreNotSame(AssemblyLoadContext.Default, loadContext);
            Assert.IsTrue(loadContext.IsCollectible);

            var info = ModManager.Host.GetMod("test.sample");
            Assert.AreEqual(1, info.HarmonyPatchCount);

            var patched = LiveSessionController.FormatCoordinates(Vector3.Zero);
            Assert.AreEqual($"[CUSTOM] {baseline}", patched);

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

            ModManager.DispatchFrameUpdate(0.016, ClientPhase.Pregame, null, hud, null);
            Assert.AreEqual(ClientPhase.Pregame, ModManager.CurrentPhase);

            Assert.IsTrue(ModManager.DisableMod("test.sample"));
            Assert.AreEqual(ModStatus.Inactive, mod.Status);
            Assert.AreEqual(baseline, LiveSessionController.FormatCoordinates(Vector3.Zero));
            Assert.IsFalse(ModManager.TryDispatchCommand("samplecmd", new[] { "/samplecmd" }, hud, null));
            Assert.IsFalse(ModManager.DispatchCustomGameEvent(0x7777u, new byte[] { 1 }, hud, null));
        }

        [TestMethod]
        public void ProfilesAndCliOverrides_FollowPrecedenceAndLeaveMetaJsonReadOnly()
        {
            var modDir = StageMod("ProfiledMod", new ModManifest
            {
                Id = "test.profiled",
                Name = "ProfiledMod",
                Assembly = "SampleClientMod.dll",
                EntryType = "SampleClientMod.CoreUIMod",
                DefaultEnabled = false,
                HotReload = false
            });
            var metaBefore = File.ReadAllText(Path.Combine(modDir, ModManifest.FileName));

            InitManager();
            Assert.AreEqual(ModStatus.Unloaded, ModManager.GetMod("test.profiled").Status);

            // Global enable persists in mods-state.json without touching Meta.json.
            Assert.IsTrue(ModManager.Host.EnableMod("test.profiled", ModProfileScope.Global));
            Assert.AreEqual(ModStatus.Active, ModManager.GetMod("test.profiled").Status);
            Assert.IsTrue(File.Exists(tempStatePath));
            Assert.AreEqual(metaBefore, File.ReadAllText(Path.Combine(modDir, ModManifest.FileName)));

            // Server override disables on CustomDM while remaining enabled on EoR.
            ModManager.SetSessionIdentity("customdm:9000", "acct", "CharA");
            Assert.IsTrue(ModManager.Host.DisableMod("test.profiled", ModProfileScope.Server));
            Assert.AreEqual(ModStatus.Inactive, ModManager.GetMod("test.profiled").Status);

            // Character override re-enables for CharA even on CustomDM.
            Assert.IsTrue(ModManager.Host.EnableMod("test.profiled", ModProfileScope.Character));
            Assert.AreEqual(ModStatus.Active, ModManager.GetMod("test.profiled").Status);

            // Switching to CharB on same server falls back to Server override (disabled).
            ModManager.SetSessionIdentity("customdm:9000", "acct", "CharB");
            Assert.AreEqual(ModStatus.Inactive, ModManager.GetMod("test.profiled").Status);

            // Switching to EoR falls back to Global override (enabled).
            ModManager.SetSessionIdentity("eor:9010", "acct", "CharB");
            Assert.AreEqual(ModStatus.Active, ModManager.GetMod("test.profiled").Status);

            // CLI --disable-mod overrides everything; --no-mods disables host.
            InitManager(enableMods: new[] { "test.profiled" }, disableMods: new[] { "test.profiled" });
            Assert.AreEqual(ModStatus.Unloaded, ModManager.GetMod("test.profiled").Status);

            InitManager(disabled: true, enableMods: new[] { "test.profiled" });
            Assert.IsTrue(ModManager.ModsDisabled);
            Assert.AreEqual(0, ModManager.Mods.Count);
        }

        [TestMethod]
        public void DependencyResolver_OrdersGraphDetectsMissingDepsConflictsCyclesAndApiMismatch()
        {
            StageMod("LibBase", new ModManifest
            {
                Id = "lib.base",
                Name = "LibBase",
                Assembly = "SampleClientMod.dll",
                EntryType = "SampleClientMod.CoreUIMod",
                Version = "1.5.0",
                Priority = 1
            });
            StageMod("Consumer", new ModManifest
            {
                Id = "app.consumer",
                Name = "Consumer",
                Assembly = "SampleClientMod.dll",
                EntryType = "SampleClientMod.CoreUIMod",
                Priority = 100,
                Dependencies = new List<ModDependency> { new ModDependency { Id = "lib.base", MinVersion = "1.2.0" } }
            });
            StageMod("MissingDep", new ModManifest
            {
                Id = "app.missing",
                Name = "MissingDep",
                Assembly = "SampleClientMod.dll",
                EntryType = "SampleClientMod.CoreUIMod",
                Dependencies = new List<ModDependency> { new ModDependency { Id = "does.not.exist" } }
            });
            StageMod("ConflictLow", new ModManifest
            {
                Id = "app.conflict",
                Name = "ConflictLow",
                Assembly = "SampleClientMod.dll",
                EntryType = "SampleClientMod.CoreUIMod",
                Priority = 5,
                Conflicts = new List<string> { "app.consumer" }
            });
            StageMod("ApiBad", new ModManifest
            {
                Id = "app.oldapi",
                Name = "ApiBad",
                Assembly = "SampleClientMod.dll",
                EntryType = "SampleClientMod.CoreUIMod",
                ApiVersion = "2.0"
            });
            StageMod("CycleA", new ModManifest
            {
                Id = "cycle.a",
                Name = "CycleA",
                Assembly = "SampleClientMod.dll",
                EntryType = "SampleClientMod.CoreUIMod",
                Dependencies = new List<ModDependency> { new ModDependency { Id = "cycle.b" } }
            });
            StageMod("CycleB", new ModManifest
            {
                Id = "cycle.b",
                Name = "CycleB",
                Assembly = "SampleClientMod.dll",
                EntryType = "SampleClientMod.CoreUIMod",
                Dependencies = new List<ModDependency> { new ModDependency { Id = "cycle.a" } }
            });

            InitManager();

            var libIdx = -1;
            var consumerIdx = -1;
            for (var i = 0; i < ModManager.Mods.Count; i++)
            {
                if (ModManager.Mods[i].Manifest.EffectiveId == "lib.base")
                    libIdx = i;
                if (ModManager.Mods[i].Manifest.EffectiveId == "app.consumer")
                    consumerIdx = i;
            }

            Assert.IsTrue(libIdx >= 0 && consumerIdx > libIdx, "Dependency lib.base must load before higher-priority app.consumer.");
            Assert.AreEqual(ModStatus.Active, ModManager.GetMod("lib.base").Status);
            Assert.AreEqual(ModStatus.Active, ModManager.GetMod("app.consumer").Status);
            Assert.AreEqual(ModStatus.MissingDependency, ModManager.GetMod("app.missing").Status);
            Assert.AreEqual(ModStatus.Conflict, ModManager.GetMod("app.conflict").Status);
            Assert.AreEqual(ModStatus.VersionMismatch, ModManager.GetMod("app.oldapi").Status);
            Assert.AreEqual(ModStatus.LoadFailure, ModManager.GetMod("cycle.a").Status);
            Assert.AreEqual(ModStatus.LoadFailure, ModManager.GetMod("cycle.b").Status);
        }

        [TestMethod]
        public void DependenciesAreResolvedAgainWhenAModIsDisabledOrEnabled()
        {
            StageMod("LibBase", new ModManifest
            {
                Id = "lib.base",
                Name = "LibBase",
                Assembly = "SampleClientMod.dll",
                EntryType = "SampleClientMod.CoreUIMod",
                HotReload = false
            });
            StageMod("Consumer", new ModManifest
            {
                Id = "app.consumer",
                Name = "Consumer",
                Assembly = "SampleClientMod.dll",
                EntryType = "SampleClientMod.CoreUIMod",
                Dependencies = new List<ModDependency> { new ModDependency { Id = "lib.base" } },
                HotReload = false
            });
            InitManager();
            var consumer = ModManager.GetMod("app.consumer");
            Assert.AreEqual(ModStatus.Active, consumer.Status);

            ModManager.DisableMod("lib.base");
            Assert.AreEqual(ModStatus.MissingDependency, consumer.Status);

            ModManager.EnableMod("lib.base");
            Assert.AreEqual(ModStatus.Active, consumer.Status);
        }

        [TestMethod]
        public void FaultGuard_AutoSuspendsModAfterConsecutiveFrameFaultsWithoutCrashing()
        {
            StageMod("Faulting", new ModManifest
            {
                Id = "test.faulting",
                Name = "Faulting",
                Assembly = "SampleClientMod.dll",
                EntryType = "SampleClientMod.FaultingMod",
                HotReload = false
            });

            InitManager();
            var mod = ModManager.GetMod("test.faulting");
            Assert.AreEqual(ModStatus.Active, mod.Status);

            for (var i = 0; i < ModFaultGuard.AutoSuspendConsecutiveFaults + 1; i++)
                ModManager.DispatchFrameUpdate(0.016, ClientPhase.InWorld, null, null, null);

            Assert.AreEqual(ModStatus.Faulted, mod.Status);
            var faults = ModManager.Host.GetFaults("test.faulting");
            Assert.AreEqual(ModFaultGuard.AutoSuspendConsecutiveFaults, faults.Count);
            StringAssert.Contains(faults[0].Message, "Simulated frame failure");
        }

        [TestMethod]
        public void StartupSafeMode_LoadsOnlyCoreUIAndClearsSentinelOnFirstFrame()
        {
            StageMod("CoreUI", new ModManifest
            {
                Id = "core.manager",
                Name = "ModManager",
                Assembly = "SampleClientMod.dll",
                EntryType = "SampleClientMod.CoreUIMod",
                Category = ModCategory.CoreUI,
                Protected = true
            });
            StageMod("RegularUtil", new ModManifest
            {
                Id = "util.regular",
                Name = "RegularUtil",
                Assembly = "SampleClientMod.dll",
                EntryType = "SampleClientMod.CoreUIMod",
                Category = ModCategory.Utility
            });

            // Simulate a previous crash leaving the startup sentinel behind.
            Directory.CreateDirectory(Path.GetDirectoryName(tempSentinelPath));
            File.WriteAllText(tempSentinelPath, "crashed");

            InitManager(useStartupSentinel: true);

            Assert.IsTrue(ModManager.SafeModeActive);
            Assert.AreEqual(ModStatus.Active, ModManager.GetMod("core.manager").Status);
            Assert.AreEqual(ModStatus.Unloaded, ModManager.GetMod("util.regular").Status);

            // Protected CoreUI mod cannot be disabled through IModHostApi.
            Assert.IsFalse(ModManager.Host.DisableMod("core.manager"));
            Assert.AreEqual(ModStatus.Active, ModManager.GetMod("core.manager").Status);

            // Reaching the first rendered frame clears the sentinel so the next startup boots normally.
            Assert.IsTrue(File.Exists(tempSentinelPath));
            ModManager.MarkFirstFrameRendered();
            Assert.IsFalse(File.Exists(tempSentinelPath));

            InitManager(useStartupSentinel: true);
            Assert.IsFalse(ModManager.SafeModeActive);
            Assert.AreEqual(ModStatus.Active, ModManager.GetMod("util.regular").Status);
        }

        [TestMethod]
        public void ScopedStorageAndServiceRegistry_SavePerScopeAndRevokeServicesOnUnload()
        {
            StageMod("Provider", new ModManifest
            {
                Id = "test.provider",
                Name = "Provider",
                Assembly = "SampleClientMod.dll",
                EntryType = "SampleClientMod.ServiceProviderMod",
                HotReload = false
            });

            InitManager();
            ModManager.SetSessionIdentity("customdm:9000", "acct1", "Hero");
            Assert.IsTrue(ModManager.ReloadMod("test.provider"));

            var charFile = Path.Combine(tempDataRoot, "test.provider", "characters", "customdm_9000", "Hero", "Scoped.json");
            var customFile = Path.Combine(tempDataRoot, "test.provider", "custom", "monarch_42", "Monarch.json");
            Assert.IsTrue(File.Exists(charFile), $"Expected character storage at {charFile}");
            Assert.IsTrue(File.Exists(customFile), $"Expected custom storage at {customFile}");
            StringAssert.Contains(File.ReadAllText(charFile), "scoped-char");
            StringAssert.Contains(File.ReadAllText(customFile), "scoped-monarch");

            var provider = ModManager.GetMod("test.provider");
            Assert.IsNotNull(provider.Context.Services.Get<IFormatProvider>());

            Assert.IsTrue(ModManager.DisableMod("test.provider"));
            // Re-enabling a fresh context checks that the unloaded mod's service was revoked.
            StageMod("ConsumerOnly", new ModManifest
            {
                Id = "test.consumer",
                Name = "ConsumerOnly",
                Assembly = "SampleClientMod.dll",
                EntryType = "SampleClientMod.CoreUIMod",
                HotReload = false
            });
            ModManager.ReloadAll();
            ModManager.DisableMod("test.provider");
            Assert.IsNull(ModManager.GetMod("test.consumer").Context.Services.Get<IFormatProvider>());
        }

        [TestMethod]
        public void RequiresRestartMod_MarksRestartRequiredInsteadOfLiveUnload()
        {
            StageMod("ServerMod", new ModManifest
            {
                Id = "server.rules",
                Name = "ServerMod",
                Assembly = "SampleClientMod.dll",
                EntryType = "SampleClientMod.CoreUIMod",
                Category = ModCategory.Server,
                RequiresRestart = true,
                DefaultEnabled = true
            });

            InitManager();
            Assert.AreEqual(ModStatus.Active, ModManager.GetMod("server.rules").Status);

            Assert.IsTrue(ModManager.Host.DisableMod("server.rules", ModProfileScope.Global));
            Assert.AreEqual(ModStatus.RestartRequired, ModManager.GetMod("server.rules").Status);
        }
    }
}
