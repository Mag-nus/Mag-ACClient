using System;
using System.Collections.Generic;
using System.IO;

namespace Mag_ACClient.Mods
{
    /// <summary>
    /// Validates discovered mod manifests (assembly presence, duplicate IDs, API version, hard dependencies, conflicts)
    /// and computes a deterministic topological load order.
    /// </summary>
    internal static class ModDependencyResolver
    {
        public static List<ModContainer> Resolve(
            List<ModContainer> discovered,
            Func<ModContainer, uint> prioritySelector,
            Func<ModContainer, bool> desiredEnabledSelector)
        {
            discovered.Sort((a, b) => ComparePriority(a, b, prioritySelector));

            var byId = new Dictionary<string, ModContainer>(StringComparer.OrdinalIgnoreCase);
            var blocked = new HashSet<ModContainer>();

            // 1. Validate manifest basics, duplicate IDs, and API major version.
            for (var i = 0; i < discovered.Count; i++)
            {
                var c = discovered[i];
                var manifest = c.Manifest;
                var id = manifest?.EffectiveId;

                if (string.IsNullOrWhiteSpace(id))
                {
                    c.MarkDiagnostic(ModStatus.LoadFailure, "Meta.json is missing both Id and Name.");
                    blocked.Add(c);
                    continue;
                }

                if (!ValidateAssemblyField(c, out var asmError))
                {
                    c.MarkDiagnostic(ModStatus.LoadFailure, asmError);
                    blocked.Add(c);
                    continue;
                }

                if (!IsApiVersionCompatible(manifest.ApiVersion, ModManifest.CurrentApiVersion))
                {
                    c.MarkDiagnostic(ModStatus.VersionMismatch, $"Mod targets API v{manifest.ApiVersion}, host is v{ModManifest.CurrentApiVersion}.");
                    blocked.Add(c);
                    continue;
                }

                if (!byId.TryAdd(id, c))
                {
                    c.MarkDiagnostic(ModStatus.NameConflict, $"Duplicate mod id '{id}' (overridden by '{byId[id].FolderName}').");
                    blocked.Add(c);
                }
            }

            // 2. Determine desired-enabled set before dependency/conflict pruning.
            var willEnable = new HashSet<ModContainer>();
            for (var i = 0; i < discovered.Count; i++)
            {
                var c = discovered[i];
                if (!blocked.Contains(c) && desiredEnabledSelector(c))
                    willEnable.Add(c);
            }

            // 3. Resolve conflicts among enabled mods (higher priority wins).
            for (var i = 0; i < discovered.Count; i++)
            {
                var c = discovered[i];
                if (!willEnable.Contains(c))
                    continue;

                foreach (var conflictId in c.Manifest.Conflicts ?? new List<string>())
                {
                    if (string.IsNullOrWhiteSpace(conflictId) || !byId.TryGetValue(conflictId.Trim(), out var other))
                        continue;
                    if (ReferenceEquals(c, other) || !willEnable.Contains(other))
                        continue;

                    var loser = ComparePriority(c, other, prioritySelector) <= 0 ? other : c;
                    var winner = ReferenceEquals(loser, c) ? other : c;
                    loser.MarkDiagnostic(ModStatus.Conflict, $"Conflicts with '{winner.Manifest.EffectiveId}'.");
                    willEnable.Remove(loser);
                    blocked.Add(loser);
                }
            }

            // 4. Validate hard dependencies iteratively so missing/disabled dependencies cascade cleanly.
            var changed = true;
            while (changed)
            {
                changed = false;
                for (var i = 0; i < discovered.Count; i++)
                {
                    var c = discovered[i];
                    if (!willEnable.Contains(c))
                        continue;

                    var deps = c.Manifest.Dependencies;
                    if (deps == null || deps.Count == 0)
                        continue;

                    for (var d = 0; d < deps.Count; d++)
                    {
                        var dep = deps[d];
                        if (string.IsNullOrWhiteSpace(dep?.Id))
                            continue;

                        if (!byId.TryGetValue(dep.Id.Trim(), out var target) || !willEnable.Contains(target))
                        {
                            c.MarkDiagnostic(ModStatus.MissingDependency, $"Requires '{dep.Id}' (missing or disabled).");
                            willEnable.Remove(c);
                            blocked.Add(c);
                            changed = true;
                            break;
                        }

                        if (!IsVersionInRange(target.Manifest.Version, dep.MinVersion, dep.MaxVersion))
                        {
                            c.MarkDiagnostic(ModStatus.VersionMismatch, $"Requires '{dep.Id}' ({FormatRange(dep.MinVersion, dep.MaxVersion)}), found v{target.Manifest.Version}.");
                            willEnable.Remove(c);
                            blocked.Add(c);
                            changed = true;
                            break;
                        }
                    }
                }
            }

            // 5. Topological sort over active-eligible graph (Dependencies, OptionalDependencies, LoadAfter, LoadBefore).
            var eligible = new List<ModContainer>();
            var others = new List<ModContainer>();
            for (var i = 0; i < discovered.Count; i++)
            {
                if (willEnable.Contains(discovered[i]))
                    eligible.Add(discovered[i]);
                else
                    others.Add(discovered[i]);
            }

            var ordered = TopologicalSort(eligible, byId, willEnable, prioritySelector);
            ordered.AddRange(others);
            return ordered;
        }

        private static List<ModContainer> TopologicalSort(
            List<ModContainer> nodes,
            Dictionary<string, ModContainer> byId,
            HashSet<ModContainer> activeSet,
            Func<ModContainer, uint> prioritySelector)
        {
            var outgoing = new Dictionary<ModContainer, HashSet<ModContainer>>();
            var inDegree = new Dictionary<ModContainer, int>();

            for (var i = 0; i < nodes.Count; i++)
            {
                outgoing[nodes[i]] = new HashSet<ModContainer>();
                inDegree[nodes[i]] = 0;
            }

            void AddEdge(ModContainer before, ModContainer after)
            {
                if (before == null || after == null || ReferenceEquals(before, after))
                    return;
                if (!activeSet.Contains(before) || !activeSet.Contains(after))
                    return;
                if (outgoing[before].Add(after))
                    inDegree[after]++;
            }

            for (var i = 0; i < nodes.Count; i++)
            {
                var c = nodes[i];
                var m = c.Manifest;

                if (m.Dependencies != null)
                    foreach (var dep in m.Dependencies)
                        if (!string.IsNullOrWhiteSpace(dep?.Id) && byId.TryGetValue(dep.Id.Trim(), out var target))
                            AddEdge(target, c);

                if (m.OptionalDependencies != null)
                    foreach (var dep in m.OptionalDependencies)
                        if (!string.IsNullOrWhiteSpace(dep?.Id) && byId.TryGetValue(dep.Id.Trim(), out var target))
                            AddEdge(target, c);

                if (m.LoadAfter != null)
                    foreach (var afterId in m.LoadAfter)
                        if (!string.IsNullOrWhiteSpace(afterId) && byId.TryGetValue(afterId.Trim(), out var target))
                            AddEdge(target, c);

                if (m.LoadBefore != null)
                    foreach (var beforeId in m.LoadBefore)
                        if (!string.IsNullOrWhiteSpace(beforeId) && byId.TryGetValue(beforeId.Trim(), out var target))
                            AddEdge(c, target);
            }

            var ready = new List<ModContainer>();
            for (var i = 0; i < nodes.Count; i++)
                if (inDegree[nodes[i]] == 0)
                    ready.Add(nodes[i]);

            var result = new List<ModContainer>(nodes.Count);
            while (ready.Count > 0)
            {
                ready.Sort((a, b) => ComparePriority(a, b, prioritySelector));
                var next = ready[0];
                ready.RemoveAt(0);
                result.Add(next);

                foreach (var dependent in outgoing[next])
                {
                    inDegree[dependent]--;
                    if (inDegree[dependent] == 0)
                        ready.Add(dependent);
                }
            }

            if (result.Count < nodes.Count)
            {
                for (var i = 0; i < nodes.Count; i++)
                {
                    var c = nodes[i];
                    if (inDegree[c] > 0)
                    {
                        c.MarkDiagnostic(ModStatus.LoadFailure, "Dependency cycle detected.");
                        result.Add(c);
                    }
                }
            }

            return result;
        }

        private static bool ValidateAssemblyField(ModContainer c, out string error)
        {
            var asm = c.Manifest?.Assembly?.Trim();
            if (string.IsNullOrWhiteSpace(asm))
            {
                error = "Meta.json must specify \"Assembly\" (e.g. \"MyMod.dll\").";
                return false;
            }

            if (Path.IsPathRooted(asm) || asm.Contains("..", StringComparison.Ordinal))
            {
                error = $"Invalid Assembly path '{asm}' in Meta.json.";
                return false;
            }

            error = null;
            return true;
        }

        private static int ComparePriority(ModContainer a, ModContainer b, Func<ModContainer, uint> prioritySelector)
        {
            var p = prioritySelector(b).CompareTo(prioritySelector(a));
            return p != 0 ? p : string.Compare(a.Manifest?.DisplayName, b.Manifest?.DisplayName, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsApiVersionCompatible(string modApiVersion, string hostApiVersion)
        {
            var modVer = ParseVersion(modApiVersion);
            var hostVer = ParseVersion(hostApiVersion);
            return modVer.Major == hostVer.Major && modVer.Minor <= hostVer.Minor;
        }

        internal static bool IsVersionInRange(string actual, string minVersion, string maxVersion)
        {
            var ver = ParseVersion(actual);
            if (!string.IsNullOrWhiteSpace(minVersion) && ver < ParseVersion(minVersion))
                return false;
            if (!string.IsNullOrWhiteSpace(maxVersion) && ver > ParseVersion(maxVersion))
                return false;
            return true;
        }

        internal static Version ParseVersion(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return new Version(1, 0, 0);

            var clean = text.Trim();
            var dash = clean.IndexOf('-');
            if (dash >= 0)
                clean = clean.Substring(0, dash);

            var parts = clean.Split('.');
            var major = parts.Length > 0 && int.TryParse(parts[0], out var mj) ? Math.Max(0, mj) : 0;
            var minor = parts.Length > 1 && int.TryParse(parts[1], out var mn) ? Math.Max(0, mn) : 0;
            var patch = parts.Length > 2 && int.TryParse(parts[2], out var pt) ? Math.Max(0, pt) : 0;
            return new Version(major, minor, patch);
        }

        private static string FormatRange(string minVersion, string maxVersion)
        {
            if (!string.IsNullOrWhiteSpace(minVersion) && !string.IsNullOrWhiteSpace(maxVersion))
                return $">= {minVersion}, <= {maxVersion}";
            if (!string.IsNullOrWhiteSpace(minVersion))
                return $">= {minVersion}";
            if (!string.IsNullOrWhiteSpace(maxVersion))
                return $"<= {maxVersion}";
            return "*";
        }
    }
}
