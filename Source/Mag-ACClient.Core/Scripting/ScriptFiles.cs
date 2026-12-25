using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace Mag_ACClient.Core.Scripting
{
    /// <summary>
    /// The text files that scripts read and write. They are all in one folder, and a script can name nothing outside it.
    /// Every script of the program has the same files, and they are used by one script at a time.
    /// </summary>
    internal sealed class ScriptFiles
    {
        // Names that Windows takes for devices, whatever comes after a dot in them.
        private static readonly HashSet<string> devices = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        };

        private static readonly UTF8Encoding encoding = new UTF8Encoding(false);

        // Of the whole program: its scripts each have an object of this class, and the files are the same.
        private static readonly Lock gate = new Lock();

        private readonly string folder;

        public ScriptFiles(string folder)
        {
            this.folder = Path.GetFullPath(folder);
        }

        /// <summary>
        /// Where the file or folder is that a script names. The name is one that is fine on every system, with / between folders.
        /// Returns false for a name that isn't, or that leads out of the folder.
        /// </summary>
        public bool TryGetPath(string name, out string path)
        {
            path = null;
            var parts = name.Split('/', '\\');

            foreach (var part in parts)
            {
                if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') || part.StartsWith(' ') || devices.Contains(part.Split('.')[0]))
                    return false;

                foreach (var character in part)
                {
                    if (character < ' ' || "<>:\"|?*".Contains(character))
                        return false;
                }
            }

            path = Path.Combine(folder, Path.Combine(parts));
            return true;
        }

        /// <exception cref="IOException">The file can't be read.</exception>
        /// <exception cref="UnauthorizedAccessException">The file can't be read.</exception>
        public static string Read(string path)
        {
            lock (gate)
                return File.ReadAllText(path);
        }

        /// <summary>
        /// Writes a file anew, with the folders it is in. A program that is killed meanwhile leaves the old file or the new one.
        /// It fails as <see cref="Read"/> does.
        /// </summary>
        public static void Write(string path, string text)
        {
            lock (gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));

                var fresh = path + ".new";
                File.WriteAllText(fresh, text, encoding);
                File.Move(fresh, path, true);
            }
        }

        public static void Append(string path, string text)
        {
            lock (gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.AppendAllText(path, text, encoding);
            }
        }

        /// <returns>Whether there was such a file.</returns>
        public static bool Delete(string path)
        {
            lock (gate)
            {
                if (!File.Exists(path))
                    return false;

                File.Delete(path);
                return true;
            }
        }

        /// <summary>
        /// The files in the folder, or in one inside it, by the names a script has for them, in order.
        /// </summary>
        /// <param name="inside">The folder's name, or null for the folder of all files.</param>
        public List<string> List(string inside, string path)
        {
            var names = new List<string>();
            var place = path ?? folder;

            if (!Directory.Exists(place))
                return names;

            foreach (var file in Directory.EnumerateFiles(place))
                names.Add(inside == null ? Path.GetFileName(file) : $"{inside.Replace('\\', '/')}/{Path.GetFileName(file)}");

            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }
    }
}
