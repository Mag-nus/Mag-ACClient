using System;
using System.IO;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Mods;
using Mag_ACClient.UI;
using Mag_ACClient.UI.Tests;

namespace Mag_ACClient.Mods.Tests
{
    [TestClass]
    public sealed class BundledModManagerTests
    {
        private string tempRoot;

        [TestInitialize]
        public void Setup()
        {
            ModManager.Shutdown();
            tempRoot = Path.Combine(Path.GetTempPath(), "MagACClient_MgrModTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
        }

        [TestCleanup]
        public void Cleanup()
        {
            ModManager.Shutdown();
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }

        [TestMethod]
        public void BundledModManager_LoadsAsProtectedCoreUIRegistersBarAndRendersPregameAndInWorld()
        {
            var bundledDir = Path.Combine(AppContext.BaseDirectory, "Mods", "Mag-ACClient.ModManager");
            var dllPath = Path.Combine(bundledDir, "Mag-ACClient.ModManager.dll");
            var metaPath = Path.Combine(bundledDir, "Meta.json");
            Assert.IsTrue(File.Exists(dllPath), $"Expected bundled ModManager DLL at {dllPath}");
            Assert.IsTrue(File.Exists(metaPath), $"Expected bundled ModManager Meta.json at {metaPath}");

            var modsDir = Path.Combine(tempRoot, "Mods");
            var dst = Path.Combine(modsDir, "Mag-ACClient.ModManager");
            Directory.CreateDirectory(dst);
            File.Copy(dllPath, Path.Combine(dst, "Mag-ACClient.ModManager.dll"));
            File.Copy(metaPath, Path.Combine(dst, "Meta.json"));

            ModManager.Initialize(
                modsDirectory: modsDir,
                statePath: Path.Combine(tempRoot, "UserData", "mods-state.json"),
                modDataRoot: Path.Combine(tempRoot, "UserData", "ModData"),
                sentinelPath: Path.Combine(tempRoot, "UserData", ".mod-startup.lock"));

            var mod = ModManager.GetMod("magac.modmanager");
            Assert.IsNotNull(mod);
            Assert.AreEqual(ModStatus.Active, mod.Status);
            Assert.IsTrue(mod.IsProtected);
            Assert.IsFalse(ModManager.Host.DisableMod("magac.modmanager"));
            Assert.IsFalse(ModManager.UiHost.IsDormant);
            Assert.AreEqual(1, ModManager.UiHost.GetBarEntries().Count);

            // the mod interface is drawn with dat elements
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            // Clicking the pregame MODS button opens the Mod Manager window.
            var drawList = new UiDrawList();
            ModManager.UiHost.BuildDrawList(drawList, _ => (16, 16), null, 800, 600, ClientPhase.Pregame);
            Assert.IsTrue(drawList.Quads.Count > 0);
            Assert.IsTrue(ModManager.UiHost.HandleMouseDown(97, 61, ModMouseButton.Left, ModKeyModifiers.None));
            Assert.IsTrue(ModManager.UiHost.HandleMouseUp(97, 61, ModMouseButton.Left, ModKeyModifiers.None));

            // Re-render in-world with Mod Manager open -> renders full window + tabs + VVS bar with 0 faults.
            drawList.Clear();
            ModManager.UiHost.BuildDrawList(drawList, _ => (16, 16), null, 1280, 720, ClientPhase.InWorld);
            Assert.IsTrue(drawList.Quads.Count > 20);
            Assert.AreEqual(0, ModManager.Host.GetFaults("magac.modmanager").Count);

            // The Display Plugin Manager key does what the bar entry does.
            var entry = ModManager.UiHost.GetBarEntries()[0];
            var open = entry.IsActive;
            Assert.IsTrue(ModManager.UiHost.ClickBarEntry("magac.modmanager", "modmanager"));
            Assert.AreNotEqual(open, entry.IsActive);

            // Command toggles the window cleanly.
            Assert.IsTrue(ModManager.TryDispatchCommand("modmanager", new[] { "/modmanager" }, null, null));

            // Shutdown leaves ModUiHost dormant.
            ModManager.Shutdown();
            Assert.IsTrue(ModManager.UiHost.IsDormant);
        }

        [TestMethod]
        public void ExternalBenchmarkMods_GoArrowAndDungeonViewer_LoadRenderChatLinkAndUnloadCleanly()
        {
            var extRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "..", "Mag-ACClient-Mods"));
            var goDll = Path.Combine(extRoot, "GoArrow", "bin", "Debug", "net10.0", "GoArrow.Mod.dll");
            var goMeta = Path.Combine(extRoot, "GoArrow", "Meta.json");
            var dvDll = Path.Combine(extRoot, "DungeonViewer", "bin", "Debug", "net10.0", "DungeonViewer.Mod.dll");
            var dvMeta = Path.Combine(extRoot, "DungeonViewer", "Meta.json");
            var mgrDir = Path.Combine(AppContext.BaseDirectory, "Mods", "Mag-ACClient.ModManager");

            if (!File.Exists(goDll) || !File.Exists(dvDll))
                Assert.Inconclusive("External benchmark mods not built at Mag-ACClient-Mods.");

            var modsDir = Path.Combine(tempRoot, "Mods");
            void Stage(string folder, string dll, string meta)
            {
                var d = Path.Combine(modsDir, folder);
                Directory.CreateDirectory(d);
                File.Copy(dll, Path.Combine(d, Path.GetFileName(dll)));
                File.Copy(meta, Path.Combine(d, "Meta.json"));
            }

            Stage("Mag-ACClient.ModManager", Path.Combine(mgrDir, "Mag-ACClient.ModManager.dll"), Path.Combine(mgrDir, "Meta.json"));
            Stage("GoArrow", goDll, goMeta);
            Stage("DungeonViewer", dvDll, dvMeta);

            ModManager.Initialize(
                modsDirectory: modsDir,
                statePath: Path.Combine(tempRoot, "UserData", "mods-state.json"),
                modDataRoot: Path.Combine(tempRoot, "UserData", "ModData"),
                sentinelPath: Path.Combine(tempRoot, "UserData", ".mod-startup.lock"));

            Assert.AreEqual(3, ModManager.Mods.Count);
            Assert.AreEqual(ModStatus.Active, ModManager.GetMod("magac.modmanager").Status);
            Assert.AreEqual(ModStatus.Active, ModManager.GetMod("magac.goarrow").Status);
            Assert.AreEqual(ModStatus.Active, ModManager.GetMod("magac.dungeonviewer").Status);

            // Both utility mods use zero Harmony patches and expose settings + VVS bar entries.
            Assert.AreEqual(0, ModManager.Host.GetMod("magac.goarrow").HarmonyPatchCount);
            Assert.AreEqual(0, ModManager.Host.GetMod("magac.dungeonviewer").HarmonyPatchCount);
            Assert.AreEqual(2, ModManager.UiHost.GetRegisteredSettingsHosts().Count);
            Assert.AreEqual(5, ModManager.UiHost.GetBarEntries().Count); // ModManager(1) + GoArrow(3) + DungeonViewer(1)

            // GoArrow chat coordinate auto-linking & link click.
            var (eat, replaced, _) = ModRuntimeBridge.InterceptChatMessage("Portal at 42.1N, 33.6E!", ACE.Entity.Enum.ChatMessageType.Broadcast);
            Assert.IsFalse(eat);
            Assert.IsNotNull(replaced);
            StringAssert.Contains(replaced, "<Tell:IIDString:81401:42.1:33.6>");
            Assert.IsTrue(ModRuntimeBridge.DispatchChatLinkClick(81401u, "42.1:33.6", ModKeyModifiers.Shift));

            // Commands open/navigate both mods cleanly.
            Assert.IsTrue(ModManager.TryDispatchCommand("go", new[] { "/go", "Holtburg" }, null, null));
            Assert.IsTrue(ModManager.TryDispatchCommand("dmap", new[] { "/dmap", "0101" }, null, null));

            // Render all active windows, HUD overlays, canvases, and the VVS ModBar in-world with 0 faults.
            var drawList = new UiDrawList();
            ModManager.DispatchFrameUpdate(0.016, ClientPhase.InWorld, null, null, null);
            ModManager.UiHost.BuildDrawList(drawList, null, null, 1280, 720, ClientPhase.InWorld);
            Assert.IsTrue(drawList.Quads.Count > 40);
            Assert.AreEqual(0, ModManager.Host.GetFaults("magac.modmanager").Count);
            Assert.AreEqual(0, ModManager.Host.GetFaults("magac.goarrow").Count);
            Assert.AreEqual(0, ModManager.Host.GetFaults("magac.dungeonviewer").Count);

            // Disabling utility mods leaves only ModManager; Shutdown returns ModUiHost to dormant.
            Assert.IsTrue(ModManager.DisableMod("magac.goarrow"));
            Assert.IsTrue(ModManager.DisableMod("magac.dungeonviewer"));
            Assert.AreEqual(1, ModManager.UiHost.GetBarEntries().Count);
            Assert.AreEqual(0, ModManager.UiHost.GetRegisteredSettingsHosts().Count);

            ModManager.Shutdown();
            Assert.IsTrue(ModManager.UiHost.IsDormant);
        }
    }
}
