using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

using Mag_ACClient.Core.Scripting;

namespace Mag_ACClient.Core.LootProfiles
{
    /// <summary>
    /// The loot profiles that are in use, so that the many characters of one program that go by the same file have one copy of it.
    /// A file that has changed is read anew.
    /// </summary>
    internal static class LootProfileCache
    {
        private static readonly Lock gate = new Lock();
        private static readonly Dictionary<string, (DateTime Written, WeakReference<LootProfile> Profile)> loaded =
            new Dictionary<string, (DateTime Written, WeakReference<LootProfile> Profile)>(StringComparer.Ordinal);

        /// <exception cref="FormatException">The file isn't a loot profile. The message says why.</exception>
        /// <exception cref="IOException">The file can't be read.</exception>
        /// <exception cref="UnauthorizedAccessException">The file can't be read.</exception>
        public static LootProfile Load(string path)
        {
            lock (gate)
            {
                var written = File.GetLastWriteTimeUtc(path);

                if (loaded.TryGetValue(path, out var known) && known.Written == written && known.Profile.TryGetTarget(out var profile))
                    return profile;

                profile = LootProfile.Read(ScriptFiles.Read(path));
                loaded[path] = (written, new WeakReference<LootProfile>(profile));
                return profile;
            }
        }
    }
}
