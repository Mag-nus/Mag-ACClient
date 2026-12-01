using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mag_ACClient.Tui.Layout
{
    /// <summary>
    /// The settings file's reader, generated at compile time so that it needs no reflection.
    /// Names are matched without regard to case, and the file may have comments and a comma after a last item.
    /// </summary>
    [JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true)]
    [JsonSerializable(typeof(TuiSettings))]
    internal sealed partial class TuiSettingsContext : JsonSerializerContext
    {
    }
}
