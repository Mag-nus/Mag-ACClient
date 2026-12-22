using System;
using System.IO;
using System.Text;
using System.Text.Json;

using Mag_ACClient.UI;

namespace Mag_ACClient.Mods
{
    internal sealed class ModStorage : IModStorage
    {
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            WriteIndented = true
        };

        private readonly string modDataRoot;
        private readonly Func<string> serverKeyProvider;
        private readonly Func<string> accountKeyProvider;
        private readonly Func<string> characterKeyProvider;

        public ModStorage(
            string modId,
            string modFolder,
            string modDataRootDir,
            Func<string> serverKeyProvider,
            Func<string> accountKeyProvider,
            Func<string> characterKeyProvider)
        {
            ModFolder = modFolder ?? string.Empty;
            modDataRoot = Path.Combine(modDataRootDir, SanitizePathSegment(modId));
            this.serverKeyProvider = serverKeyProvider;
            this.accountKeyProvider = accountKeyProvider;
            this.characterKeyProvider = characterKeyProvider;
        }

        public string ModFolder { get; }

        public string GetAssetPath(string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath))
                return ModFolder;

            return Path.Combine(ModFolder, relativePath);
        }

        public string GetDataDirectory(ModStorageScope scope = ModStorageScope.Global, string customKey = null)
        {
            return scope switch
            {
                ModStorageScope.Server => Path.Combine(modDataRoot, "servers", SanitizePathSegment(serverKeyProvider?.Invoke(), "default")),
                ModStorageScope.Account => Path.Combine(modDataRoot, "accounts", SanitizePathSegment(accountKeyProvider?.Invoke(), "default")),
                ModStorageScope.Character => Path.Combine(
                    modDataRoot,
                    "characters",
                    SanitizePathSegment(serverKeyProvider?.Invoke(), "default"),
                    SanitizePathSegment(characterKeyProvider?.Invoke(), "default")),
                ModStorageScope.Custom => Path.Combine(modDataRoot, "custom", SanitizePathSegment(customKey, "default")),
                _ => Path.Combine(modDataRoot, "global")
            };
        }

        public T LoadJson<T>(string fileName = "Settings.json", ModStorageScope scope = ModStorageScope.Global, string customKey = null) where T : new()
        {
            var path = Path.Combine(GetDataDirectory(scope, customKey), string.IsNullOrWhiteSpace(fileName) ? "Settings.json" : fileName);
            if (!File.Exists(path))
                return new T();

            try
            {
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions) ?? new T();
            }
            catch
            {
                return new T();
            }
        }

        public void SaveJson<T>(T value, string fileName = "Settings.json", ModStorageScope scope = ModStorageScope.Global, string customKey = null)
        {
            if (value == null)
                return;

            var path = Path.Combine(GetDataDirectory(scope, customKey), string.IsNullOrWhiteSpace(fileName) ? "Settings.json" : fileName);
            ClientPaths.WriteAllTextAtomic(path, JsonSerializer.Serialize(value, JsonOptions));
        }

        internal static string SanitizePathSegment(string raw, string fallback = "mod")
        {
            if (string.IsNullOrWhiteSpace(raw))
                return fallback;

            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(raw.Length);
            for (var i = 0; i < raw.Length; i++)
            {
                var ch = raw[i];
                sb.Append(Array.IndexOf(invalid, ch) >= 0 || ch == '/' || ch == '\\' ? '_' : ch);
            }
            var result = sb.ToString().Trim().Trim('.');
            return string.IsNullOrEmpty(result) ? fallback : result;
        }
    }
}
