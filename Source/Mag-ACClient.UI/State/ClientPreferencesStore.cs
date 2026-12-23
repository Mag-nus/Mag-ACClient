using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// Reads and writes retail-compatible <c>UserPreferences.ini</c> settings while preserving any unknown sections or keys untouched.
    /// </summary>
    public sealed class ClientPreferencesStore
    {
        public const string FileName = "UserPreferences.ini";

        // Set when the file was there and could not be read: saving would then write the defaults over the user's settings.
        private bool unread;

        private readonly Dictionary<string, Dictionary<string, string>> sections = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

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

        public string Resolution
        {
            get
            {
                var raw = GetString("Display", "Resolution", null);
                if (TryParseResolution(raw, out var w, out var h))
                    return string.Create(CultureInfo.InvariantCulture, $"{w}x{h}");
                return "1280x720";
            }
            set
            {
                if (TryParseResolution(value, out var w, out var h))
                    SetString("Display", "Resolution", string.Create(CultureInfo.InvariantCulture, $"{w}x{h}"));
            }
        }

        public bool HasExplicitResolution => TryParseResolution(GetString("Display", "Resolution", null), out _, out _);

        public static bool TryParseResolution(string raw, out int width, out int height)
        {
            width = 0;
            height = 0;
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            var trimmed = raw.Trim();
            var xIdx = trimmed.IndexOf('x', StringComparison.OrdinalIgnoreCase);
            if (xIdx > 0)
            {
                if (int.TryParse(trimmed.Substring(0, xIdx).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var w)
                    && int.TryParse(trimmed.Substring(xIdx + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var h)
                    && w >= 640 && h >= 480 && w <= 7680 && h <= 4320)
                {
                    width = w;
                    height = h;
                    return true;
                }
                return false;
            }

            // Retail Display.Resolution also packs (width << 16) | height as a 32-bit integer (e.g. 0x03200258 = 800x600).
            if (uint.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var packed))
            {
                var pw = (int)((packed >> 16) & 0xFFFFu);
                var ph = (int)(packed & 0xFFFFu);
                if (pw >= 640 && ph >= 480 && pw <= 7680 && ph <= 4320)
                {
                    width = pw;
                    height = ph;
                    return true;
                }
            }
            return false;
        }

        public bool FullScreen
        {
            get => GetBool("Display", "FullScreen", false);
            set => SetBool("Display", "FullScreen", value);
        }

        public bool SyncToRefresh
        {
            get => GetBool("Display", "SyncToRefresh", true);
            set => SetBool("Display", "SyncToRefresh", value);
        }

        public float ScreenBrightness
        {
            get => Math.Clamp(GetFloat("Render", "ScreenBrightness", 0f), -1f, 1f);
            set => SetFloat("Render", "ScreenBrightness", Math.Clamp(value, -1f, 1f));
        }

        public bool AutomaticDegrades
        {
            get => GetBool("Render", "AutomaticDegrades", false);
            set => SetBool("Render", "AutomaticDegrades", value);
        }

        public float GraphicsPerformance
        {
            get => Math.Clamp(GetFloat("Render", "GraphicsPerformance", 0f), -1f, 1f);
            set => SetFloat("Render", "GraphicsPerformance", Math.Clamp(value, -1f, 1f));
        }

        public float DegradeDistance
        {
            get => Math.Clamp(GetFloat("Render", "DegradeDistance", 50f), 0f, 100f);
            set => SetFloat("Render", "DegradeDistance", Math.Clamp(value, 0f, 100f));
        }

        public string LandscapeTextureDetail
        {
            get => NormalizeTextureDetailToken(GetString("Render", "LandscapeTextureDetail", "Medium"), "Medium");
            set => SetString("Render", "LandscapeTextureDetail", NormalizeTextureDetailToken(value, "Medium"));
        }

        public string LandscapeTextureDetailLabel
        {
            get => TextureDetailTokenToLabel(LandscapeTextureDetail);
            set => LandscapeTextureDetail = value;
        }

        public int LandscapeTextureDetailShift => TextureDetailTokenToMipShift(LandscapeTextureDetail);

        public string EnvironmentTextureDetail
        {
            get => NormalizeTextureDetailToken(GetString("Render", "EnvironmentTextureDetail", "High"), "High");
            set => SetString("Render", "EnvironmentTextureDetail", NormalizeTextureDetailToken(value, "High"));
        }

        public string EnvironmentTextureDetailLabel
        {
            get => TextureDetailTokenToLabel(EnvironmentTextureDetail);
            set => EnvironmentTextureDetail = value;
        }

        public int EnvironmentTextureDetailShift => TextureDetailTokenToMipShift(EnvironmentTextureDetail);

        public bool MultiPassAlpha
        {
            get => GetBool("Render", "MultiPassAlpha", false);
            set => SetBool("Render", "MultiPassAlpha", value);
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

        public float MouseLookSmoothingAmount
        {
            get => Math.Clamp(GetFloat("Input", "MouseLookSmoothingAmount", 0f), 0f, 1f);
            set => SetFloat("Input", "MouseLookSmoothingAmount", Math.Clamp(value, 0f, 1f));
        }

        public float MouseLookSensitivity
        {
            get => Math.Clamp(GetFloat("Input", "MouseLookSensitivity", 0.25f), 0.01f, 1f);
            set => SetFloat("Input", "MouseLookSensitivity", Math.Clamp(value, 0.01f, 1f));
        }

        public string KeymapFile
        {
            get => GetString("Input", "KeymapFile", "ac.keymap");
            set => SetString("Input", "KeymapFile", string.IsNullOrWhiteSpace(value) ? "ac.keymap" : value.Trim());
        }

        public bool StereoSound
        {
            get => !string.Equals(GetString("Sound", "SoundFeatures", "Stereo"), "Mono", StringComparison.OrdinalIgnoreCase);
            set => SetString("Sound", "SoundFeatures", value ? "Stereo" : "Mono");
        }

        // Retail SoundManager::InitPrefs binds SoundDisabled/AmbientSoundDisabled/InterfaceSoundDisabled directly to *_enabled (True = enabled).
        public bool EffectSoundEnabled
        {
            get => GetBool("Sound", "SoundDisabled", true);
            set => SetBool("Sound", "SoundDisabled", value);
        }

        public float EffectSoundVolume
        {
            get => Math.Clamp(GetFloat("Sound", "SoundVolume", 1.0f), 0f, 1f);
            set => SetFloat("Sound", "SoundVolume", Math.Clamp(value, 0f, 1f));
        }

        public bool AmbientSoundEnabled
        {
            get => GetBool("Sound", "AmbientSoundDisabled", true);
            set => SetBool("Sound", "AmbientSoundDisabled", value);
        }

        public float AmbientSoundVolume
        {
            get => Math.Clamp(GetFloat("Sound", "AmbientSoundVolume", 1.0f), 0f, 1f);
            set => SetFloat("Sound", "AmbientSoundVolume", Math.Clamp(value, 0f, 1f));
        }

        public bool InterfaceSoundEnabled
        {
            get => GetBool("Sound", "InterfaceSoundDisabled", true);
            set => SetBool("Sound", "InterfaceSoundDisabled", value);
        }

        public float InterfaceSoundVolume
        {
            get => Math.Clamp(GetFloat("Sound", "InterfaceSoundVolume", 1.0f), 0f, 1f);
            set => SetFloat("Sound", "InterfaceSoundVolume", Math.Clamp(value, 0f, 1f));
        }

        public bool PlaySoundOnlyWhenActive
        {
            get => GetBool("Sound", "PlaySoundOnlyWhenActive", true);
            set => SetBool("Sound", "PlaySoundOnlyWhenActive", value);
        }

        public float CameraStiffness
        {
            get => Math.Clamp(GetFloat("Camera", "Stiffness", 0.45f), 0.2857f, 1f);
            set => SetFloat("Camera", "Stiffness", Math.Clamp(value, 0.2857f, 1f));
        }

        public float CameraAdjustmentSpeed
        {
            get => Math.Clamp(GetFloat("Camera", "AdjustmentSpeed", 40f), 5f, 80f);
            set => SetFloat("Camera", "AdjustmentSpeed", Math.Clamp(value, 5f, 80f));
        }

        public bool AlignCameraToSlope
        {
            get => GetBool("Camera", "AlignToSlope", true);
            set => SetBool("Camera", "AlignToSlope", value);
        }

        public int LandscapeDrawDistance
        {
            get
            {
                var raw = GetString("Render", "LandscapeDrawDistance", null);
                if (string.IsNullOrWhiteSpace(raw))
                    return 8;
                if (float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && float.IsFinite(f))
                    return Math.Clamp((int)MathF.Round(f), 2, 25);
                return raw.Trim().Replace(" ", string.Empty).ToLowerInvariant() switch
                {
                    "verylow" => 3,
                    "low" => 5,
                    "medium" => 8,
                    "high" => 11,
                    "veryhigh" => 15,
                    "extreme" => 25,
                    _ => 8
                };
            }
            set
            {
                var clamped = Math.Clamp(value, 2, 25);
                // Retail GlobalRegistry writes the choice token for preset values and falls back to the integer for custom /render radius values.
                var serialized = clamped switch
                {
                    3 => "VeryLow",
                    5 => "Low",
                    8 => "Medium",
                    11 => "High",
                    15 => "VeryHigh",
                    25 => "Extreme",
                    _ => clamped.ToString(CultureInfo.InvariantCulture)
                };
                SetString("Render", "LandscapeDrawDistance", serialized);
            }
        }

        public string LandscapeDrawDistanceLabel
        {
            get => LandscapeDrawDistance switch
            {
                <= 3 => "Very Low",
                <= 5 => "Low",
                <= 8 => "Medium",
                <= 11 => "High",
                <= 15 => "Very High",
                _ => "Extreme"
            };
            set
            {
                if (string.IsNullOrWhiteSpace(value))
                    return;
                LandscapeDrawDistance = value.Trim().Replace(" ", string.Empty).ToLowerInvariant() switch
                {
                    "verylow" => 3,
                    "low" => 5,
                    "medium" => 8,
                    "high" => 11,
                    "veryhigh" => 15,
                    "extreme" => 25,
                    _ => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 8
                };
            }
        }

        public bool LandscapeDetailTextures
        {
            get => GetBool("Render", "LandscapeDetailTextures", true);
            set => SetBool("Render", "LandscapeDetailTextures", value);
        }

        public bool BuildingDetailTextures
        {
            get => GetBool("Render", "BuildingDetailTextures", true);
            set => SetBool("Render", "BuildingDetailTextures", value);
        }

        public string TextureFiltering
        {
            get => NormalizeTextureFiltering(GetString("Render", "TextureFiltering", "Trilinear"));
            set => SetString("Render", "TextureFiltering", NormalizeTextureFiltering(value));
        }

        public string ChatFontFace
        {
            get => NormalizeChatFontFaceToken(GetString("UI", "ChatFontFace", "PalatinoLinotype"));
            set => SetString("UI", "ChatFontFace", NormalizeChatFontFaceToken(value));
        }

        public string ChatFontFaceLabel
        {
            get => ChatFontFace switch
            {
                "Arial" => "Arial",
                "CourierNew" => "Courier New",
                "Tahoma" => "Tahoma",
                "TimesNewRoman" => "Times New Roman",
                _ => "Palatino Linotype"
            };
            set => ChatFontFace = value;
        }

        public bool SkipIntro
        {
            get => GetBool("UI", "SkipIntro", true);
            set => SetBool("UI", "SkipIntro", value);
        }

        public float ChatInactiveOpacity
        {
            get => Math.Clamp(GetFloat("Chat", "InactiveOpacity", 0.45f), 0f, 1f);
            set => SetFloat("Chat", "InactiveOpacity", Math.Clamp(value, 0f, 1f));
        }

        public float ChatActiveOpacity
        {
            get => Math.Clamp(GetFloat("Chat", "ActiveOpacity", 0.85f), 0f, 1f);
            set => SetFloat("Chat", "ActiveOpacity", Math.Clamp(value, 0f, 1f));
        }

        public int ChatFontSize
        {
            get
            {
                var raw = GetString("UI", "ChatFontSize", null) ?? GetString("Chat", "FontSize", null);
                if (string.IsNullOrWhiteSpace(raw))
                    return 1;
                if (float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && float.IsFinite(f))
                    return Math.Clamp((int)MathF.Round(f), 0, 4);
                return raw.Trim().Replace(" ", string.Empty).ToLowerInvariant() switch
                {
                    "tiny" => 0,
                    "small" => 1,
                    "medium" => 2,
                    "large" => 3,
                    "extralarge" or "xl" => 4,
                    _ => 1
                };
            }
            set
            {
                var clamped = Math.Clamp(value, 0, 4);
                SetString("UI", "ChatFontSize", ChatFontSizeToToken(clamped));
                RemoveKey("Chat", "FontSize");
            }
        }

        public string ChatFontSizeLabel
        {
            get => ChatFontSize switch
            {
                0 => "Tiny",
                1 => "Small",
                2 => "Medium",
                3 => "Large",
                _ => "Extra Large"
            };
            set
            {
                if (string.IsNullOrWhiteSpace(value))
                    return;
                ChatFontSize = value.Trim().Replace(" ", string.Empty).ToLowerInvariant() switch
                {
                    "tiny" => 0,
                    "small" => 1,
                    "medium" => 2,
                    "large" => 3,
                    "extralarge" or "xl" => 4,
                    _ => 1
                };
            }
        }

        public string BindInterface
        {
            get => GetString("Net", "BindInterface", string.Empty);
            set => SetString("Net", "BindInterface", value?.Trim() ?? string.Empty);
        }

        public bool ComputeUniquePort
        {
            get => GetBool("Net", "ComputeUniquePort", false);
            set => SetBool("Net", "ComputeUniquePort", value);
        }

        public int UserSpecifiedPort
        {
            get
            {
                var port = GetInt("Net", "UserSpecifiedPort", 0);
                return port >= 0 && port <= 65535 ? port : 0;
            }
            set => SetInt("Net", "UserSpecifiedPort", Math.Clamp(value, 0, 65535));
        }

        public static string ChatFontSizeToToken(int sizeIndex) => Math.Clamp(sizeIndex, 0, 4) switch
        {
            0 => "Tiny",
            1 => "Small",
            2 => "Medium",
            3 => "Large",
            _ => "XL"
        };

        private static string NormalizeTextureDetailToken(string raw, string fallback)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return fallback;
            return raw.Trim().Replace(" ", string.Empty).ToLowerInvariant() switch
            {
                "4" or "verylow" => "VeryLow",
                "3" or "low" => "Low",
                "2" or "medium" => "Medium",
                "1" or "high" => "High",
                "0" or "veryhigh" => "VeryHigh",
                _ => fallback
            };
        }

        private static string TextureDetailTokenToLabel(string token) => token switch
        {
            "VeryLow" => "Very Low",
            "Low" => "Low",
            "Medium" => "Medium",
            "High" => "High",
            "VeryHigh" => "Very High",
            _ => "Medium"
        };

        // Retail Render::UpdateFromPreferences maps values {VeryLow=4, Low=3, Medium=2, High=1, VeryHigh=0} via (val != 0 ? val - 1 : 0).
        private static int TextureDetailTokenToMipShift(string token) => token switch
        {
            "VeryLow" => 3,
            "Low" => 2,
            "Medium" => 1,
            _ => 0
        };

        private static string NormalizeTextureFiltering(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return "Trilinear";
            return raw.Trim().ToLowerInvariant() switch
            {
                "0" or "bilinear" => "Bilinear",
                "1" or "trilinear" => "Trilinear",
                "2" or "sharp" => "Sharp",
                "3" or "anisotropic" => "Anisotropic",
                _ => "Trilinear"
            };
        }

        private static string NormalizeChatFontFaceToken(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return "PalatinoLinotype";
            return raw.Trim().Replace(" ", string.Empty).ToLowerInvariant() switch
            {
                "0" or "arial" => "Arial",
                "1" or "couriernew" => "CourierNew",
                "2" or "palatinolinotype" => "PalatinoLinotype",
                "3" or "tahoma" => "Tahoma",
                "4" or "timesnewroman" => "TimesNewRoman",
                _ => "PalatinoLinotype"
            };
        }

        public ulong GetChatWindowFilter(int windowIndex, ulong defaultMask)
        {
            var raw = GetString("Chat", $"Window{windowIndex}Mask", null);
            if (!string.IsNullOrWhiteSpace(raw) && ulong.TryParse(raw, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var mask))
                return mask;
            return defaultMask;
        }

        public void SetChatWindowFilter(int windowIndex, ulong mask) =>
            SetString("Chat", $"Window{windowIndex}Mask", mask.ToString("X16", CultureInfo.InvariantCulture));

        public string GetKeyBinding(string actionKey, int slot, string defaultBinding) =>
            GetString("Keymap", $"{actionKey}_{slot}", defaultBinding);

        public void SetKeyBinding(string actionKey, int slot, string binding) =>
            SetString("Keymap", $"{actionKey}_{slot}", binding ?? string.Empty);

        /// <summary>
        /// Retail gmConfigUI::SetMouseTurningDefaults preset.
        /// </summary>
        public void ApplyMouseTurningDefaults()
        {
            CameraStiffness = 0.95f;
            CameraAdjustmentSpeed = 50f;
            MouseLookSensitivity = 0.7f;
            AlignCameraToSlope = false;
            InvertMouseY = true;
            TurnWithTheMouse = true;
        }

        public void ResetConfigDefaults()
        {
            StereoSound = true;
            EffectSoundEnabled = true;
            EffectSoundVolume = 1.0f;
            AmbientSoundEnabled = true;
            AmbientSoundVolume = 1.0f;
            InterfaceSoundEnabled = true;
            InterfaceSoundVolume = 1.0f;
            PlaySoundOnlyWhenActive = true;
            CameraStiffness = 0.45f;
            CameraAdjustmentSpeed = 40f;
            AlignCameraToSlope = true;
            FieldOfView = 90f;
            Resolution = "1280x720";
            FullScreen = false;
            SyncToRefresh = true;
            ScreenBrightness = 0f;
            AutomaticDegrades = false;
            GraphicsPerformance = 0f;
            DegradeDistance = 50f;
            LandscapeTextureDetail = "Medium";
            EnvironmentTextureDetail = "High";
            TextureFiltering = "Trilinear";
            LandscapeDrawDistance = 8;
            BuildingDetailTextures = true;
            MultiPassAlpha = false;
            MouseLookSensitivity = 0.55f;
            InvertMouseY = false;
            TurnWithTheMouse = false;
            ShowTooltips = true;
            TooltipDelay = 0.25f;
            ChatFontFace = "PalatinoLinotype";
            ChatFontSize = 1;
        }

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

        public bool RemoveKey(string section, string key) =>
            sections.TryGetValue(section, out var map) && map.Remove(key);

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

        public int GetInt(string section, string key, int defaultValue)
        {
            var raw = GetString(section, key, null);
            if (raw != null && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
                return v;
            return defaultValue;
        }

        public void SetInt(string section, string key, int value) =>
            SetString(section, key, value.ToString(CultureInfo.InvariantCulture));

        public float GetFloat(string section, string key, float defaultValue)
        {
            var raw = GetString(section, key, null);
            if (raw != null && float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && float.IsFinite(f))
                return f;
            return defaultValue;
        }

        public void SetFloat(string section, string key, float value) =>
            SetString(section, key, value.ToString("0.00", CultureInfo.InvariantCulture));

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

            // Another client saving the same file holds it for a moment.
            const int MaxAttempts = 4;
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return Parse(File.ReadLines(path));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (attempt >= MaxAttempts)
                        return new ClientPreferencesStore { unread = true };
                    Thread.Sleep(15 * attempt);
                }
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
            if (unread)
                throw new IOException("The settings file could not be read at start, so it is not written over.");

            ClientPaths.WriteAllTextAtomic(path, Serialize());
        }
    }
}
