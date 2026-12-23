using System.Net;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Render;
using Mag_ACClient.UI;

namespace Mag_ACClient.Mods.Tests
{
    [TestClass]
    public class PreferencesRuntimeTests
    {
        [TestMethod]
        public void GameWindow_ComputeBrightnessScale_MatchesRetailSetGammaClampAndSlope()
        {
            Assert.AreEqual(1.0f, GameWindow.ComputeBrightnessScale(0f), 1e-5f);
            Assert.AreEqual(0.6f, GameWindow.ComputeBrightnessScale(-0.2f), 1e-5f);
            Assert.AreEqual(0.6f, GameWindow.ComputeBrightnessScale(-1.0f), 1e-5f);
            Assert.AreEqual(2.0f, GameWindow.ComputeBrightnessScale(0.5f), 1e-5f);
            Assert.AreEqual(3.0f, GameWindow.ComputeBrightnessScale(1.0f), 1e-5f);
            Assert.AreEqual(3.0f, GameWindow.ComputeBrightnessScale(2.0f), 1e-5f);
        }

        [TestMethod]
        public void GameWindow_StepAutomaticDegradeBias_AdaptsToLowIdealAndHighFps()
        {
            var low = GameWindow.StepAutomaticDegradeBias(0f, 5f);
            Assert.IsTrue(low < -0.05f, $"Low FPS should reduce degrade bias toward speed, got {low}.");

            var steady = GameWindow.StepAutomaticDegradeBias(0.25f, 12f);
            Assert.AreEqual(0.25f, steady, 1e-3f, "Ideal FPS should hold degrade bias steady.");

            var high = GameWindow.StepAutomaticDegradeBias(0f, 60f);
            Assert.IsTrue(high > 0.05f, $"High FPS should raise degrade bias toward detail, got {high}.");
        }

        [TestMethod]
        public void LiveSessionController_ResolveNetworkBinding_HonorsBindInterfacePortAndUniquePort()
        {
            var available = new[] { IPAddress.Parse("192.168.1.42"), IPAddress.Parse("10.1.2.3") };

            var explicitPrefs = new ClientPreferencesStore
            {
                BindInterface = "10.1.0.0/16",
                UserSpecifiedPort = 9005,
                ComputeUniquePort = false
            };
            var (addr1, port1) = LiveSessionController.ResolveNetworkBinding(explicitPrefs, available);
            Assert.AreEqual(IPAddress.Parse("10.1.2.3"), addr1);
            Assert.AreEqual(9005, port1);

            var uniquePrefs = new ClientPreferencesStore
            {
                BindInterface = "192.168.1.0/24",
                UserSpecifiedPort = 9005,
                ComputeUniquePort = true
            };
            var (addr2, port2) = LiveSessionController.ResolveNetworkBinding(uniquePrefs, available);
            Assert.AreEqual(IPAddress.Parse("192.168.1.42"), addr2);
            Assert.IsTrue(port2 >= 0x400 && port2 <= 65535, $"Computed unique port must be >= 1024, got {port2}.");
            Assert.AreEqual(LiveSessionController.ComputeRetailUniquePort(IPAddress.Parse("192.168.1.42")), port2);
        }
    }
}
