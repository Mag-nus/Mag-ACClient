using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mag_ACClient.Mods
{
    [JsonConverter(typeof(ModDependencyJsonConverter))]
    public sealed class ModDependency
    {
        public string Id { get; set; } = string.Empty;
        public string MinVersion { get; set; }
        public string MaxVersion { get; set; }
    }

    internal sealed class ModDependencyJsonConverter : JsonConverter<ModDependency>
    {
        public override ModDependency Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String)
                return ParseShorthand(reader.GetString());

            if (reader.TokenType != JsonTokenType.StartObject)
                throw new JsonException($"Unexpected token {reader.TokenType} when reading ModDependency.");

            var dep = new ModDependency();
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                    return dep;

                if (reader.TokenType != JsonTokenType.PropertyName)
                    continue;

                var prop = reader.GetString();
                reader.Read();
                if (string.Equals(prop, nameof(ModDependency.Id), StringComparison.OrdinalIgnoreCase))
                    dep.Id = reader.GetString() ?? string.Empty;
                else if (string.Equals(prop, nameof(ModDependency.MinVersion), StringComparison.OrdinalIgnoreCase))
                    dep.MinVersion = reader.GetString();
                else if (string.Equals(prop, nameof(ModDependency.MaxVersion), StringComparison.OrdinalIgnoreCase))
                    dep.MaxVersion = reader.GetString();
                else
                    reader.Skip();
            }
            return dep;
        }

        public override void Write(Utf8JsonWriter writer, ModDependency value, JsonSerializerOptions options)
        {
            if (value == null)
            {
                writer.WriteNullValue();
                return;
            }

            if (string.IsNullOrWhiteSpace(value.MinVersion) && string.IsNullOrWhiteSpace(value.MaxVersion))
            {
                writer.WriteStringValue(value.Id ?? string.Empty);
                return;
            }

            writer.WriteStartObject();
            writer.WriteString("Id", value.Id ?? string.Empty);
            if (!string.IsNullOrWhiteSpace(value.MinVersion))
                writer.WriteString("MinVersion", value.MinVersion);
            if (!string.IsNullOrWhiteSpace(value.MaxVersion))
                writer.WriteString("MaxVersion", value.MaxVersion);
            writer.WriteEndObject();
        }

        private static ModDependency ParseShorthand(string text)
        {
            var trimmed = (text ?? string.Empty).Trim();
            var idx = trimmed.IndexOf(">=", StringComparison.Ordinal);
            if (idx > 0)
            {
                return new ModDependency
                {
                    Id = trimmed.Substring(0, idx).Trim(),
                    MinVersion = trimmed.Substring(idx + 2).Trim()
                };
            }
            return new ModDependency { Id = trimmed };
        }
    }

    public sealed class ModManifest
    {
        [JsonIgnore]
        public const string FileName = "Meta.json";

        [JsonIgnore]
        public const string CurrentApiVersion = "1.0";

        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Author { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Version { get; set; } = "1.0.0";
        public string ApiVersion { get; set; } = CurrentApiVersion;
        public string Assembly { get; set; } = string.Empty;
        public string EntryType { get; set; }
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public ModCategory Category { get; set; } = ModCategory.Utility;
        public uint Priority { get; set; }
        public bool DefaultEnabled { get; set; } = true;
        public bool HotReload { get; set; } = true;
        public bool RequiresRestart { get; set; }
        public bool Protected { get; set; }
        public List<ModDependency> Dependencies { get; set; } = new List<ModDependency>();
        public List<ModDependency> OptionalDependencies { get; set; } = new List<ModDependency>();
        public List<string> Conflicts { get; set; } = new List<string>();
        public List<string> LoadAfter { get; set; } = new List<string>();
        public List<string> LoadBefore { get; set; } = new List<string>();

        [JsonIgnore]
        public string EffectiveId => !string.IsNullOrWhiteSpace(Id) ? Id.Trim() : (Name ?? string.Empty).Trim();

        [JsonIgnore]
        public string DisplayName => !string.IsNullOrWhiteSpace(Name) ? Name.Trim() : EffectiveId;
    }
}
