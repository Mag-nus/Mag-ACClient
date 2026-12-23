using System;
using System.Runtime.InteropServices;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// The user's Windows settings for double clicks, the caret and held keys, as the retail client asks for them, and the Windows defaults elsewhere.
    /// </summary>
    public static class InputSettings
    {
        private const int WidthMetric = 36;
        private const int HeightMetric = 37;
        private const uint GetKeyboardSpeed = 0x0A;
        private const uint GetKeyboardDelay = 0x16;

        public static double DoubleClickSeconds { get; } = OperatingSystem.IsWindows() ? GetDoubleClickTime() / 1000.0 : 0.5;
        public static int DoubleClickWidth { get; } = OperatingSystem.IsWindows() ? GetSystemMetrics(WidthMetric) : 4;
        public static int DoubleClickHeight { get; } = OperatingSystem.IsWindows() ? GetSystemMetrics(HeightMetric) : 4;

        /// <summary>
        /// Zero or less when the caret doesn't blink.
        /// </summary>
        public static double CaretBlinkSeconds { get; } = OperatingSystem.IsWindows() ? (int)GetCaretBlinkTime() / 1000.0 : 0.53;

        // Windows: delay 0..3 is 250 ms to 1 s, speed 0..31 is about 2.5 to 30 repeats a second.
        public static double KeyRepeatDelaySeconds { get; } = 0.25 * (ReadKeyboardSetting(GetKeyboardDelay, 1) + 1);
        public static double KeyRepeatIntervalSeconds { get; } = 1.0 / (2.5 + 27.5 * ReadKeyboardSetting(GetKeyboardSpeed, 31) / 31.0);

        private static int ReadKeyboardSetting(uint action, int fallback) =>
            OperatingSystem.IsWindows() && SystemParametersInfo(action, 0, out var value, 0) ? value : fallback;

        [DllImport("user32.dll")]
        private static extern uint GetDoubleClickTime();

        [DllImport("user32.dll")]
        private static extern uint GetCaretBlinkTime();

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SystemParametersInfo(uint action, uint param, out int value, uint flags);
    }
}
