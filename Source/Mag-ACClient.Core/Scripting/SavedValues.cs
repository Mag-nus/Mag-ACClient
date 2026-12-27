using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Mag_ACClient.Core.Scripting
{
    /// <summary>
    /// What the scripts of one character, or of one account, keep from one run to the next: values by name, in a file of its own.
    /// The file is read when a script first asks for a value, and written whenever one changes.
    /// It is plain JSON, for its owner to read and to change while no script runs.
    /// One script uses it, one piece of its code at a time.
    /// </summary>
    internal sealed class SavedValues
    {
        private static readonly JsonDocumentOptions reading = new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

        // The file is nobody's web page: a name such as Al'Arqas is written as it is.
        private static readonly JsonWriterOptions writing = new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        private SortedDictionary<string, JsonElement> values;
        private bool isUnsaved;

        private SavedValues(string path)
        {
            Path = path;
        }

        public string Path { get; }

        /// <param name="folder">Where the files of all characters are, in a folder for each server.</param>
        /// <param name="characterId">Tells the character from an earlier one of the same name.</param>
        public static SavedValues ForCharacter(string folder, string serverName, string characterName, uint characterId)
        {
            return new SavedValues(System.IO.Path.Combine(folder, FileName(serverName), $"{FileName(characterName)} {characterId:X8}.json"));
        }

        /// <summary>
        /// Those of the scripts that begin at the character list.
        /// </summary>
        public static SavedValues ForAccount(string folder, string serverName, string account)
        {
            return new SavedValues(System.IO.Path.Combine(folder, FileName(serverName), $"account {FileName(account)}.json"));
        }

        /// <summary>
        /// Every value by its name.
        /// </summary>
        /// <exception cref="InvalidDataException">The file isn't one of these.</exception>
        /// <exception cref="IOException">The file can't be read.</exception>
        /// <exception cref="UnauthorizedAccessException">The file can't be read.</exception>
        public IReadOnlyDictionary<string, JsonElement> All => values ??= Read();

        /// <summary>
        /// Keeps a value under a name, or with null forgets it. It fails as <see cref="All"/> does, or when the file can't be written.
        /// </summary>
        public void Set(string name, JsonElement? value)
        {
            values ??= Read();

            if (value is not JsonElement kept)
                isUnsaved |= values.Remove(name);
            else if (!values.TryGetValue(name, out var before) || !JsonElement.DeepEquals(before, kept))
            {
                values[name] = kept;
                isUnsaved = true;
            }

            if (!isUnsaved)
                return;

            Write();
            isUnsaved = false;
        }

        private SortedDictionary<string, JsonElement> Read()
        {
            var read = new SortedDictionary<string, JsonElement>(StringComparer.Ordinal);

            if (!File.Exists(Path))
                return read;

            try
            {
                using (var document = JsonDocument.Parse(File.ReadAllBytes(Path), reading))
                {
                    if (document.RootElement.ValueKind != JsonValueKind.Object)
                        throw new InvalidDataException("It has to be values by name, in { }.");

                    foreach (var property in document.RootElement.EnumerateObject())
                    {
                        if (property.Value.ValueKind != JsonValueKind.Null)
                            read[property.Name] = property.Value.Clone();
                    }
                }
            }
            catch (JsonException e)
            {
                throw new InvalidDataException(e.Message, e);
            }

            return read;
        }

        private void Write()
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));

            // Written beside the file and then put in its place, so that a program that is killed leaves the old one or the new one.
            var fresh = Path + ".new";

            using (var stream = File.Create(fresh))
            using (var writer = new Utf8JsonWriter(stream, writing))
            {
                writer.WriteStartObject();

                foreach (var (name, value) in values)
                {
                    writer.WritePropertyName(name);
                    value.WriteTo(writer);
                }

                writer.WriteEndObject();
            }

            File.Move(fresh, Path, overwrite: true);
        }

        /// <summary>
        /// A name as a file can have it on any system.
        /// </summary>
        private static string FileName(string name)
        {
            var characters = (string.IsNullOrWhiteSpace(name) ? "unnamed" : name.Trim()).ToCharArray();

            for (var i = 0; i < characters.Length; i++)
            {
                if (!char.IsLetterOrDigit(characters[i]) && !" '-_".Contains(characters[i]))
                    characters[i] = '_';
            }

            return new string(characters);
        }
    }
}
