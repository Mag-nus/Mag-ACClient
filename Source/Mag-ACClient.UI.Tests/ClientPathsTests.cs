using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class ClientPathsTests
    {
        private string tempRoot;

        [TestInitialize]
        public void SetUp()
        {
            tempRoot = Path.Combine(Path.GetTempPath(), $"mag-acclient-paths-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempRoot);
            ClientPaths.Reset();
        }

        [TestCleanup]
        public void TearDown()
        {
            ClientPaths.Reset();
            try
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
            catch
            {
            }
        }

        [TestMethod]
        public void Initialize_UsesPortableUserDataWhenAppDirIsWritable()
        {
            var appDir = Path.Combine(tempRoot, "App");
            Directory.CreateDirectory(appDir);

            ClientPaths.Initialize(appDirectoryOverride: appDir);

            Assert.IsTrue(ClientPaths.IsPortable);
            Assert.IsFalse(ClientPaths.UsedReadOnlyFallback);
            Assert.AreEqual(appDir, ClientPaths.AppDirectory);
            Assert.AreEqual(Path.Combine(appDir, "UserData"), ClientPaths.UserDataDirectory);
            Assert.AreEqual(Path.Combine(appDir, "UserData", ClientPreferencesStore.FileName), ClientPaths.PreferencesPath);
            Assert.AreEqual(Path.Combine(appDir, "UserData", "crash.log"), ClientPaths.CrashLogPath);
            Assert.AreEqual(Path.Combine(appDir, "UserData", "Screenshots"), ClientPaths.ScreenshotsDirectory);
            Assert.AreEqual(Path.Combine(appDir, "UserData", "mods-state.json"), ClientPaths.ModsStatePath);
            Assert.AreEqual(Path.Combine(appDir, "UserData", "ModData"), ClientPaths.ModDataDirectory);
            Assert.AreEqual(Path.Combine(appDir, "Mods"), ClientPaths.ModsDirectory);
            Assert.IsFalse(Directory.Exists(ClientPaths.UserDataDirectory), "Probing should not eagerly create UserData.");
        }

        [TestMethod]
        public void Initialize_FallsBackToAppDataWhenAppDirIsReadOnly()
        {
            var appDir = Path.Combine(tempRoot, "ReadOnlyApp");
            var fallbackDir = Path.Combine(tempRoot, "LocalAppData", "Mag-ACClient");
            Directory.CreateDirectory(appDir);

            ClientPaths.Initialize(
                appDirectoryOverride: appDir,
                writabilityProbe: _ => false,
                fallbackDirectoryOverride: fallbackDir);

            Assert.IsFalse(ClientPaths.IsPortable);
            Assert.IsTrue(ClientPaths.UsedReadOnlyFallback);
            Assert.AreEqual(fallbackDir, ClientPaths.UserDataDirectory);
            Assert.AreEqual(Path.Combine(fallbackDir, ClientPreferencesStore.FileName), ClientPaths.PreferencesPath);
            Assert.AreEqual(Path.Combine(appDir, "Mods"), ClientPaths.ModsDirectory);
        }

        [TestMethod]
        public void Initialize_HonorsExplicitDataDirectoryOverride()
        {
            var appDir = Path.Combine(tempRoot, "App");
            var overrideDir = Path.Combine(tempRoot, "CustomData");
            Directory.CreateDirectory(appDir);

            ClientPaths.Initialize(
                dataDirectoryOverride: overrideDir,
                appDirectoryOverride: appDir,
                writabilityProbe: _ => false);

            Assert.IsFalse(ClientPaths.IsPortable);
            Assert.IsFalse(ClientPaths.UsedReadOnlyFallback);
            Assert.AreEqual(overrideDir, ClientPaths.UserDataDirectory);
            Assert.AreEqual(Path.Combine(overrideDir, "mods-state.json"), ClientPaths.ModsStatePath);
        }

        [TestMethod]
        public void WriteAllTextAtomic_CreatesDirectoriesOverwritesAndCleansTempFiles()
        {
            var target = Path.Combine(tempRoot, "Nested", "UserPreferences.ini");

            ClientPaths.WriteAllTextAtomic(target, "first");
            Assert.AreEqual("first", File.ReadAllText(target));

            ClientPaths.WriteAllTextAtomic(target, "second");
            Assert.AreEqual("second", File.ReadAllText(target));

            var leftovers = Directory.GetFiles(Path.GetDirectoryName(target), "*.tmp");
            Assert.AreEqual(0, leftovers.Length);
        }

        [TestMethod]
        public void ClientPreferencesStore_SaveUsesAtomicWrite()
        {
            var target = Path.Combine(tempRoot, "UserData", ClientPreferencesStore.FileName);
            var store = new ClientPreferencesStore();
            store.SetString("Display", "Resolution", "1920x1080");
            store.Save(target);

            var reloaded = ClientPreferencesStore.LoadOrDefault(target);
            Assert.AreEqual("1920x1080", reloaded.GetString("Display", "Resolution"));
            Assert.AreEqual(0, Directory.GetFiles(Path.GetDirectoryName(target), "*.tmp").Length);
        }

        [TestMethod]
        public void ClientPreferencesStore_DoesNotWriteOverAFileItCouldNotRead()
        {
            var target = Path.Combine(tempRoot, ClientPreferencesStore.FileName);
            Directory.CreateDirectory(tempRoot);
            File.WriteAllText(target, "[Display]\nResolution=1920x1080\n");

            ClientPreferencesStore store;
            using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.None))
                store = ClientPreferencesStore.LoadOrDefault(target);

            Assert.ThrowsExactly<IOException>(() => store.Save(target));
            StringAssert.Contains(File.ReadAllText(target), "1920x1080");
        }
    }
}
