using System;
using System.IO;

using Mag_ACClient.Assets;
using Mag_ACClient.UI;

namespace Mag_ACClient
{
    public sealed class LiveSessionOptions
    {
        public string Host { get; init; } = "127.0.0.1";
        public int Port { get; init; } = 9000;
        public string Account { get; init; } = string.Empty;
        public string Password { get; init; } = string.Empty;
        public string CharacterName { get; init; }
        public int? CharacterIndex { get; init; }
        public string DatsFolder { get; init; } = "Dats";
        public ClientFeatureFlags Features { get; init; } = ClientFeatureFlags.CreateRetail();
        public double? ScreenshotAfterSeconds { get; init; }
        public string ScreenshotAfterPath { get; init; }
        public double? BurstAfterSeconds { get; init; }
        public int BurstFrameCount { get; init; }
        public string BurstOutputDirectory { get; init; }
        public bool ExitAfterScreenshot { get; init; }
        public bool Verbose { get; init; }
        public UiAutomationRunner Automation { get; init; }
        public LiveBridgeServer LiveBridge { get; init; }
        public string PreferencesPath { get; init; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Mag-ACClient",
            ClientPreferencesStore.FileName);
    }
}
