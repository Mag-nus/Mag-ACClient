using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

using Microsoft.Extensions.Logging;

using ACE.Common.Logging;

using Mag_ACClient.UI;

namespace Mag_ACClient.Mods
{
    /// <summary>
    /// Stores user-owned mod enable/disable overrides and Global/Server/Character profiles in <c>&lt;UserData&gt;/mods-state.json</c>
    /// so author-owned <c>Meta.json</c> files remain strictly read-only.
    /// </summary>
    internal sealed class ModStateStore
    {
        private static readonly ILogger Log = LogManager.GetLogger(typeof(ModStateStore));
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            WriteIndented = true
        };

        private sealed class StateDocument
        {
            public Dictionary<string, bool> GlobalEnabled { get; set; } = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, Dictionary<string, bool>> ServerOverrides { get; set; } = new Dictionary<string, Dictionary<string, bool>>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, Dictionary<string, bool>> CharacterOverrides { get; set; } = new Dictionary<string, Dictionary<string, bool>>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, uint> PriorityOverrides { get; set; } = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        }

        private readonly object syncLock = new object();
        private readonly string statePath;
        private StateDocument doc = new StateDocument();

        public ModStateStore(string statePath)
        {
            this.statePath = statePath;
            Load();
        }

        public void Load()
        {
            lock (syncLock)
            {
                doc = new StateDocument();
                if (string.IsNullOrWhiteSpace(statePath) || !File.Exists(statePath))
                    return;

                try
                {
                    var loaded = JsonSerializer.Deserialize<StateDocument>(File.ReadAllText(statePath), JsonOptions);
                    if (loaded == null)
                        return;

                    doc.GlobalEnabled = new Dictionary<string, bool>(loaded.GlobalEnabled ?? new Dictionary<string, bool>(), StringComparer.OrdinalIgnoreCase);
                    doc.PriorityOverrides = new Dictionary<string, uint>(loaded.PriorityOverrides ?? new Dictionary<string, uint>(), StringComparer.OrdinalIgnoreCase);

                    if (loaded.ServerOverrides != null)
                        foreach (var kv in loaded.ServerOverrides)
                            doc.ServerOverrides[kv.Key] = new Dictionary<string, bool>(kv.Value ?? new Dictionary<string, bool>(), StringComparer.OrdinalIgnoreCase);

                    if (loaded.CharacterOverrides != null)
                        foreach (var kv in loaded.CharacterOverrides)
                            doc.CharacterOverrides[kv.Key] = new Dictionary<string, bool>(kv.Value ?? new Dictionary<string, bool>(), StringComparer.OrdinalIgnoreCase);
                }
                catch (Exception ex)
                {
                    Log.LogWarning(ex, "Failed to read mod state store from {StatePath}; using defaults.", statePath);
                    KeepUnreadable();
                }
            }
        }

        // the next change saves the defaults over it, so a copy is kept
        private void KeepUnreadable()
        {
            try
            {
                File.Copy(statePath, statePath + ".bad", overwrite: true);
            }
            catch (Exception ex)
            {
                Log.LogWarning(ex, "Failed to keep a copy of the unreadable mod state store {StatePath}.", statePath);
            }
        }

        public void Save()
        {
            lock (syncLock)
            {
                if (string.IsNullOrWhiteSpace(statePath))
                    return;

                try
                {
                    ClientPaths.WriteAllTextAtomic(statePath, JsonSerializer.Serialize(doc, JsonOptions));
                }
                catch (Exception ex)
                {
                    Log.LogError(ex, "Failed to save mod state store to {StatePath}.", statePath);
                }
            }
        }

        public uint GetEffectivePriority(ModManifest manifest)
        {
            if (manifest == null)
                return 0;

            lock (syncLock)
            {
                if (doc.PriorityOverrides.TryGetValue(manifest.EffectiveId, out var prio))
                    return prio;
                return manifest.Priority;
            }
        }

        public bool ResolveEnabled(
            ModManifest manifest,
            string folderName,
            string serverKey,
            string characterKey,
            bool safeMode,
            HashSet<string> enableOverrides,
            HashSet<string> disableOverrides)
        {
            if (manifest == null)
                return false;

            var id = manifest.EffectiveId;
            var name = manifest.DisplayName;

            if (MatchesOverride(disableOverrides, id, name, folderName))
                return false;
            if (MatchesOverride(enableOverrides, id, name, folderName))
                return true;
            if (safeMode)
                return manifest.Category == ModCategory.CoreUI;

            lock (syncLock)
            {
                if (!string.IsNullOrWhiteSpace(characterKey)
                    && doc.CharacterOverrides.TryGetValue(characterKey, out var charMap)
                    && charMap.TryGetValue(id, out var charVal))
                    return charVal;

                if (!string.IsNullOrWhiteSpace(serverKey)
                    && doc.ServerOverrides.TryGetValue(serverKey, out var serverMap)
                    && serverMap.TryGetValue(id, out var serverVal))
                    return serverVal;

                if (doc.GlobalEnabled.TryGetValue(id, out var globalVal))
                    return globalVal;
            }

            return manifest.DefaultEnabled;
        }

        public void SetEnabled(string modId, bool enabled, ModProfileScope scope, string serverKey, string characterKey)
        {
            if (string.IsNullOrWhiteSpace(modId))
                return;

            lock (syncLock)
            {
                switch (scope)
                {
                    case ModProfileScope.Server when !string.IsNullOrWhiteSpace(serverKey):
                        GetOrCreateBucket(doc.ServerOverrides, serverKey)[modId] = enabled;
                        break;
                    case ModProfileScope.Character when !string.IsNullOrWhiteSpace(characterKey):
                        GetOrCreateBucket(doc.CharacterOverrides, characterKey)[modId] = enabled;
                        break;
                    default:
                        doc.GlobalEnabled[modId] = enabled;
                        break;
                }
            }

            Save();
        }

        public bool ClearOverride(string modId, ModProfileScope scope, string serverKey, string characterKey)
        {
            if (string.IsNullOrWhiteSpace(modId))
                return false;

            bool removed;
            lock (syncLock)
            {
                removed = scope switch
                {
                    ModProfileScope.Server => !string.IsNullOrWhiteSpace(serverKey)
                        && doc.ServerOverrides.TryGetValue(serverKey, out var sm)
                        && sm.Remove(modId),
                    ModProfileScope.Character => !string.IsNullOrWhiteSpace(characterKey)
                        && doc.CharacterOverrides.TryGetValue(characterKey, out var cm)
                        && cm.Remove(modId),
                    _ => doc.GlobalEnabled.Remove(modId)
                };
            }

            if (removed)
                Save();
            return removed;
        }

        private static Dictionary<string, bool> GetOrCreateBucket(Dictionary<string, Dictionary<string, bool>> buckets, string key)
        {
            if (!buckets.TryGetValue(key, out var map))
            {
                map = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                buckets[key] = map;
            }
            return map;
        }

        private static bool MatchesOverride(HashSet<string> set, string id, string name, string folderName)
        {
            if (set == null || set.Count == 0)
                return false;

            return (!string.IsNullOrWhiteSpace(id) && set.Contains(id))
                || (!string.IsNullOrWhiteSpace(name) && set.Contains(name))
                || (!string.IsNullOrWhiteSpace(folderName) && set.Contains(folderName));
        }
    }
}
