using System;
using System.Collections.Generic;

namespace Mag_ACClient.Mods
{
    public sealed class ModFaultRecord
    {
        public DateTime TimestampUtc { get; init; }
        public string Source { get; init; } = string.Empty;
        public string Message { get; init; } = string.Empty;
        public string StackTrace { get; init; } = string.Empty;
    }

    public sealed class ModInfo
    {
        public ModManifest Manifest { get; init; }
        public string FolderPath { get; init; } = string.Empty;
        public string FolderName { get; init; } = string.Empty;
        public string AssemblyPath { get; init; } = string.Empty;
        public ModStatus Status { get; init; }
        public string StatusDetail { get; init; } = string.Empty;
        public bool IsEnabledInProfile { get; init; }
        public bool IsProtected { get; init; }
        public int FaultCount { get; init; }
        public int HarmonyPatchCount { get; init; }
        public IReadOnlyList<ModFaultRecord> RecentFaults { get; init; } = Array.Empty<ModFaultRecord>();
    }
}
