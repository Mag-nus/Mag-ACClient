using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// Reads and writes retail-compatible <c>UserPreferences.ini</c> settings ([UI], [Render], [Input], [Chat])
    /// while preserving any unknown sections (such as [Net]) untouched.
    /// </summary>
    public sealed class ClientPreferencesStore
    {
        public const string FileName = "UserPreferences.ini";

        private readonly Dictionary<string, Dictionary<string, string>> sections = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        public bool LockUi
        {
            get => GetBool("UI", "LockUI", true);
            set => SetBool("UI", "LockUI", value);
        }

        public bool ShowTooltips
        {
            get => GetBool("Misc", "TooltipEnable", true);
            set => SetBool("Misc", "TooltipEnable", value);
        }

        public float TooltipDelay
        {
            get => Math.Clamp(GetFloat("Misc", "TooltipDelay", 0.25f), 0f, 5f);
            set => SetFloat("Misc", "TooltipDelay", Math.Clamp(value, 0f, 5f));
        }

        public float FieldOfView
        {
            get => Math.Clamp(GetFloat("Render", "FieldOfView", 90f), 10f, 160f);
            set => SetFloat("Render", "FieldOfView", Math.Clamp(value, 10f, 160f));
        }

        public bool BorderlessWindow
        {
            get => GetBool("Render", "BorderlessWindow", false);
            set => SetBool("Render", "BorderlessWindow", value);
        }

        public bool PersistentAtDay
        {
            get => GetBool("Render", "PersistentAtDay", false);
            set => SetBool("Render", "PersistentAtDay", value);
        }

        public bool TurnWithTheMouse
        {
            get => GetBool("Input", "UseMouseTurning", false);
            set => SetBool("Input", "UseMouseTurning", value);
        }

        public bool InvertMouseY
        {
            get => GetBool("Input", "InvertMouseLookYAxis", false);
            set => SetBool("Input", "InvertMouseLookYAxis", value);
        }

        public bool RunByDefault
        {
            get => GetBool("Input", "RunByDefault", true);
            set => SetBool("Input", "RunByDefault", value);
        }

        public bool ShowChatTimestamps
        {
            get => GetBool("Chat", "ShowTimestamps", false);
            set => SetBool("Chat", "ShowTimestamps", value);
        }

        public (int X, int Y)? GetPanelPosition(string panelKey)
        {
            var raw = GetString("UI", panelKey + "Pos", null);
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            var parts = raw.Split(',');
            if (parts.Length == 2
                && int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var x)
                && int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var y))
                return (x, y);
            return null;
        }

        public void SetPanelPosition(string panelKey, int x, int y) =>
            SetString("UI", panelKey + "Pos", $"{x.ToString(CultureInfo.InvariantCulture)},{y.ToString(CultureInfo.InvariantCulture)}");

        public string GetString(string section, string key, string defaultValue = null)
        {
            if (sections.TryGetValue(section, out var map) && map.TryGetValue(key, out var val))
                return val;
            return defaultValue;
        }

        public void SetString(string section, string key, string value)
        {
            if (!sections.TryGetValue(section, out var map))
            {
                map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                sections[section] = map;
            }
            map[key] = value ?? string.Empty;
        }

        public bool GetBool(string section, string key, bool defaultValue)
        {
            var raw = GetString(section, key, null);
            if (string.IsNullOrWhiteSpace(raw))
                return defaultValue;
            if (raw == "1" || raw.Equals("true", StringComparison.OrdinalIgnoreCase))
                return true;
            if (raw == "0" || raw.Equals("false", StringComparison.OrdinalIgnoreCase))
                return false;
            return defaultValue;
        }

        public void SetBool(string section, string key, bool value) =>
            SetString(section, key, value ? "True" : "False");

        public float GetFloat(string section, string key, float defaultValue)
        {
            var raw = GetString(section, key, null);
            if (raw != null && float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && float.IsFinite(f))
                return f;
            return defaultValue;
        }

        public void SetFloat(string section, string key, float value) =>
            SetString(section, key, value.ToString("0.###", CultureInfo.InvariantCulture));

        public static ClientPreferencesStore Parse(IEnumerable<string> lines)
        {
            var store = new ClientPreferencesStore();
            if (lines == null)
                return store;

            string currentSection = null;
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == ';')
                    continue;

                if (line[0] == '[')
                {
                    var end = line.IndexOf(']');
                    currentSection = end > 1 ? line.Substring(1, end - 1).Trim() : null;
                    continue;
                }

                var eq = line.IndexOf('=');
                if (currentSection == null || eq <= 0)
                    continue;

                var key = line.Substring(0, eq).Trim();
                var val = line.Substring(eq + 1).Trim();
                if (key.Length > 0)
                    store.SetString(currentSection, key, val);
            }
            return store;
        }

        public static ClientPreferencesStore LoadOrDefault(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return new ClientPreferencesStore();
            try
            {
                return Parse(File.ReadLines(path));
            }
            catch (IOException)
            {
                return new ClientPreferencesStore();
            }
        }

        public string Serialize()
        {
            var sb = new StringBuilder();
            var sectionNames = new List<string>(sections.Keys);
            sectionNames.Sort(StringComparer.OrdinalIgnoreCase);

            for (var s = 0; s < sectionNames.Count; s++)
            {
                var secName = sectionNames[s];
                var map = sections[secName];
                if (map.Count == 0)
                    continue;

                if (sb.Length > 0)
                    sb.AppendLine();
                sb.Append('[').Append(secName).AppendLine("]");

                var keys = new List<string>(map.Keys);
                keys.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (var k in keys)
                    sb.Append(k).Append('=').AppendLine(map[k]);
            }
            return sb.ToString();
        }

        public void Save(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;

            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(path, Serialize(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
    }
}
