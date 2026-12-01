using System;

namespace Mag_ACClient.Tui.Layout
{
    /// <summary>
    /// The windows a layout can place, by the names the settings file uses.
    /// </summary>
    internal static class WindowNames
    {
        public const string Vitals = "vitals";
        public const string Status = "status";
        public const string Dashboard = "dashboard";
        public const string Chat = "chat";
        public const string Context = "context";
        public const string Target = "target";
        public const string Input = "input";
        public const string Network = "network";

        public static readonly string[] All = { Vitals, Status, Dashboard, Chat, Context, Target, Input, Network };

        public static bool IsKnown(string name)
        {
            return Array.IndexOf(All, name) >= 0;
        }
    }
}
