using System;
using System.Buffers;
using System.Text.Json;

using Lua;

namespace Mag_ACClient.Core.Scripting
{
    /// <summary>
    /// A script's value on its way out of that script: into a file, or to another script, which can't be given the value itself.
    /// It may be text, a number, true or false, or a table of those: a list, or values by name, with further tables in it.
    /// </summary>
    internal static class ScriptData
    {
        // Deeper than any table that somebody writes by hand, and it ends a table that has itself in it.
        private const int MaxDepth = 20;

        // The largest whole number up to which a script's numbers have every whole number.
        private const double MaxWhole = 9007199254740992;

        /// <summary>
        /// Takes a copy of a value.
        /// </summary>
        /// <param name="problem">Why it can't be, or null.</param>
        public static bool TryTake(LuaValue value, out JsonElement data, out string problem)
        {
            var buffer = new ArrayBufferWriter<byte>();
            data = default;

            using (var writer = new Utf8JsonWriter(buffer))
                problem = Write(writer, value, 0);

            if (problem != null)
                return false;

            using (var document = JsonDocument.Parse(buffer.WrittenMemory))
                data = document.RootElement.Clone();

            return true;
        }

        /// <summary>
        /// The value as a script has it. Each call makes tables of its own.
        /// </summary>
        public static LuaValue ToLua(JsonElement data)
        {
            switch (data.ValueKind)
            {
                case JsonValueKind.String:
                    return data.GetString();

                case JsonValueKind.Number:
                    return data.GetDouble();

                case JsonValueKind.True:
                    return true;

                case JsonValueKind.False:
                    return false;

                case JsonValueKind.Array:
                    var list = new LuaTable();
                    var index = 0;

                    foreach (var item in data.EnumerateArray())
                        list[++index] = ToLua(item);

                    return list;

                case JsonValueKind.Object:
                    var table = new LuaTable();

                    foreach (var property in data.EnumerateObject())
                        table[property.Name] = ToLua(property.Value);

                    return table;

                default:
                    return LuaValue.Nil;
            }
        }

        private static string Write(Utf8JsonWriter writer, LuaValue value, int depth)
        {
            switch (value.Type)
            {
                case LuaValueType.String:
                    writer.WriteStringValue(value.Read<string>());
                    return null;

                case LuaValueType.Boolean:
                    writer.WriteBooleanValue(value.Read<bool>());
                    return null;

                case LuaValueType.Number:
                    var number = value.Read<double>();

                    if (!double.IsFinite(number))
                        return "a number that is infinite, or isn't one";

                    if (number == Math.Floor(number) && Math.Abs(number) <= MaxWhole)
                        writer.WriteNumberValue((long)number);
                    else
                        writer.WriteNumberValue(number);

                    return null;

                case LuaValueType.Table:
                    return depth >= MaxDepth ? $"a table with itself in it, or with tables {MaxDepth} deep" : WriteTable(writer, value.Read<LuaTable>(), depth);

                default:
                    return $"a {value.TypeToString()}";
            }
        }

        private static string WriteTable(Utf8JsonWriter writer, LuaTable table, int depth)
        {
            var items = 0;
            var names = 0;

            foreach (var pair in table)
            {
                if (pair.Value.Type == LuaValueType.Nil)
                    continue;

                items++;

                if (pair.Key.Type == LuaValueType.String)
                    names++;
            }

            if (names == items)
            {
                writer.WriteStartObject();

                foreach (var pair in table)
                {
                    if (pair.Value.Type == LuaValueType.Nil)
                        continue;

                    writer.WritePropertyName(pair.Key.Read<string>());

                    if (Write(writer, pair.Value, depth + 1) is string problem)
                        return problem;
                }

                writer.WriteEndObject();
                return null;
            }

            writer.WriteStartArray();

            for (var i = 1; i <= items; i++)
            {
                // One that is missing means that a key is something else: a name, or a number past a gap.
                if (table[i].Type == LuaValueType.Nil)
                    return "a table that is neither a list without gaps nor has only names";

                if (Write(writer, table[i], depth + 1) is string problem)
                    return problem;
            }

            writer.WriteEndArray();
            return null;
        }
    }
}
