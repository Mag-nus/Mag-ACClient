using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Mag_ACClient.Render
{
    /// <summary>
    /// How close in time and place two clicks are to make a double click: what Windows is set to, as the retail client asks, and its defaults elsewhere.
    /// </summary>
    internal static class DoubleClickSettings
    {
        private const int WidthMetric = 36;
        private const int HeightMetric = 37;

        public static bool IsDouble(double seconds, Vector2 moved)
        {
            var time = 0.5;
            var width = 4;
            var height = 4;
            if (OperatingSystem.IsWindows())
            {
                time = GetDoubleClickTime() / 1000.0;
                width = GetSystemMetrics(WidthMetric);
                height = GetSystemMetrics(HeightMetric);
            }

            return seconds <= time && MathF.Abs(moved.X) <= width / 2f && MathF.Abs(moved.Y) <= height / 2f;
        }

        [DllImport("user32.dll")]
        private static extern uint GetDoubleClickTime();

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);
    }
}
