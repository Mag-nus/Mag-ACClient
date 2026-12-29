using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// The help files of the game folder: pages and window layouts (<c>.ksml</c>) and their images.
    /// </summary>
    public sealed class HelpFolder
    {
        private const string FolderName = "helpcontent";

        private readonly string gameFolder;

        private HelpFolder(string gameFolder) => this.gameFolder = gameFolder;

        public static HelpFolder TryOpen(string gameFolder)
        {
            if (string.IsNullOrEmpty(gameFolder))
                return null;
            var folder = new HelpFolder(gameFolder);
            return folder.Resolve("ac-help.ksml") != null ? folder : null;
        }

        /// <summary>
        /// The file a help file names, from the help folder or from the game folder, or null.
        /// The names don't match the case of the files.
        /// </summary>
        public string Resolve(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return null;
            var parts = name.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0 && !parts[0].Equals(FolderName, StringComparison.OrdinalIgnoreCase))
                parts = parts.Prepend(FolderName).ToArray();

            var path = gameFolder;
            foreach (var part in parts)
            {
                if (part == ".." || !Directory.Exists(path))
                    return null;
                path = Directory.EnumerateFileSystemEntries(path)
                    .FirstOrDefault(entry => Path.GetFileName(entry).Equals(part, StringComparison.OrdinalIgnoreCase));
                if (path == null)
                    return null;
            }
            return File.Exists(path) ? path : null;
        }

        /// <summary>
        /// Reads a <c>.ksml</c> file, or returns null when it is missing or can't be read.
        /// </summary>
        public XElement Load(string name)
        {
            var path = Resolve(name);
            if (path == null)
                return null;
            try
            {
                using var reader = new StreamReader(path, Encoding.Latin1, detectEncodingFromByteOrderMarks: true);
                return Parse(reader.ReadToEnd());
            }
            catch (Exception ex) when (ex is IOException or XmlException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        // Some pages have a bare & in an address, which is not valid XML.
        public static XElement Parse(string text)
        {
            text = text.Replace("&nbsp;", "&#160;").Replace("&tab;", "&#9;");
            text = Regex.Replace(text, @"&(?!(amp|lt|gt|quot|apos|#\d+|#x[0-9a-fA-F]+);)", "&amp;");
            return XElement.Parse(text, LoadOptions.PreserveWhitespace);
        }
    }
}
