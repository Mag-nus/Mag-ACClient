using System.Text.Json.Serialization;

namespace Mag_ACClient.Mods
{
    public sealed class ModMetadata
    {
        [JsonIgnore]
        public const string FileName = "Meta.json";

        [JsonIgnore]
        public const string TypeName = "Mod";

        public string Name { get; set; } = "SomeMod";
        public string Author { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Version { get; set; } = "1.0";
        public uint Priority { get; set; }
        public bool Enabled { get; set; } = true;
        public bool HotReload { get; set; } = true;
        public bool RegisterCommands { get; set; } = true;
    }
}
