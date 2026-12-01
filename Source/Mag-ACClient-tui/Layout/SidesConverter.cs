using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mag_ACClient.Tui.Layout
{
    /// <summary>
    /// Reads a <see cref="Sides"/> from one number or from an object naming each side.
    /// </summary>
    internal sealed class SidesConverter : JsonConverter<Sides>
    {
        public override Sides Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number)
                return Sides.All(Cells(ref reader));

            if (reader.TokenType != JsonTokenType.StartObject)
                throw new JsonException("A margin or padding is one number, or an object with top, right, bottom and left.");

            int top = 0, right = 0, bottom = 0, left = 0;

            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                var side = reader.GetString();
                reader.Read();

                if (reader.TokenType != JsonTokenType.Number)
                    throw new JsonException($"The {side} of a margin or padding is a number of cells.");

                var cells = Cells(ref reader);

                if (string.Equals(side, "top", StringComparison.OrdinalIgnoreCase))
                    top = cells;
                else if (string.Equals(side, "right", StringComparison.OrdinalIgnoreCase))
                    right = cells;
                else if (string.Equals(side, "bottom", StringComparison.OrdinalIgnoreCase))
                    bottom = cells;
                else if (string.Equals(side, "left", StringComparison.OrdinalIgnoreCase))
                    left = cells;
                else
                    throw new JsonException($"'{side}' isn't a side. The sides are top, right, bottom and left.");
            }

            return new Sides(top, right, bottom, left);
        }

        public override void Write(Utf8JsonWriter writer, Sides value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteNumber("top", value.Top);
            writer.WriteNumber("right", value.Right);
            writer.WriteNumber("bottom", value.Bottom);
            writer.WriteNumber("left", value.Left);
            writer.WriteEndObject();
        }

        private static int Cells(ref Utf8JsonReader reader)
        {
            if (!reader.TryGetInt32(out var cells) || cells < 0)
                throw new JsonException("A margin or padding is a whole number of cells, 0 or more.");

            return cells;
        }
    }
}
