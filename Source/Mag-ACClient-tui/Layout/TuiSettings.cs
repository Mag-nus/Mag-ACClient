using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;

using Mag_ACClient.Tui.Drawing;

namespace Mag_ACClient.Tui.Layout
{
    /// <summary>
    /// The settings file, tui.json: the arrangements of the windows, and how each window is framed.
    /// It is read once, when the client starts.
    /// </summary>
    internal sealed class TuiSettings
    {
        public const string FileName = "tui.json";

        public List<LayoutSettings> Layouts { get; set; }

        public Dictionary<string, WindowSettings> Windows { get; set; }

        /// <summary>
        /// The settings that ship with the client, which are also built into it.
        /// </summary>
        public static TuiSettings Default
        {
            get
            {
                using (var stream = typeof(TuiSettings).Assembly.GetManifestResourceStream(FileName))
                using (var reader = new StreamReader(stream))
                {
                    if (!TryParse(reader.ReadToEnd(), out var settings, out var problem))
                        throw new InvalidDataException($"The client's own {FileName} can't be used: {problem}");

                    return settings;
                }
            }
        }

        /// <summary>
        /// Reads the tui.json in the working directory, or else the one beside the client.
        /// With none, or with one that can't be used, the settings are the client's own.
        /// </summary>
        /// <param name="problem">Why the client's own settings are in use, if a file was found and couldn't be.</param>
        public static TuiSettings Load(string workingDirectory, string clientDirectory, out string problem)
        {
            problem = null;

            foreach (var directory in new[] { workingDirectory, clientDirectory })
            {
                var path = Path.Combine(directory, FileName);
                if (!File.Exists(path))
                    continue;

                try
                {
                    if (TryParse(File.ReadAllText(path), out var settings, out var reason))
                        return settings;

                    problem = $"{path} can't be used, so the windows are laid out the usual way: {reason}";
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    problem = $"{path} couldn't be read, so the windows are laid out the usual way: {e.Message}";
                }

                break;
            }

            return Default;
        }

        /// <param name="problem">What is wrong with the settings, when they can't be used.</param>
        public static bool TryParse(string json, out TuiSettings settings, out string problem)
        {
            settings = null;

            try
            {
                settings = JsonSerializer.Deserialize(json, TuiSettingsContext.Default.TuiSettings);
            }
            catch (JsonException e)
            {
                problem = e.Message;
                return false;
            }

            problem = settings == null ? "The file is empty." : settings.Check();
            if (problem != null)
                settings = null;

            return problem == null;
        }

        /// <summary>
        /// The arrangement for a screen of this size.
        /// </summary>
        public LayoutSettings Choose(int width, int height)
        {
            foreach (var layout in Layouts)
            {
                if (layout.Fits(width, height))
                    return layout;
            }

            return Layouts[Layouts.Count - 1];
        }

        /// <summary>
        /// The frame of a window: the settings file's, where it gives one, over the window's usual.
        /// </summary>
        public WindowFrame GetFrame(string window, WindowFrame usual)
        {
            if (Windows == null || !Windows.TryGetValue(window, out var settings) || settings == null)
                return usual;

            return usual with
            {
                Border = ParseBorder(settings.Border) ?? usual.Border,
                FocusedBorder = ParseBorder(settings.FocusedBorder) ?? ParseBorder(settings.Border) ?? usual.FocusedBorder,
                TopOnly = settings.BorderSides == null ? usual.TopOnly : string.Equals(settings.BorderSides, "top", StringComparison.OrdinalIgnoreCase),
                Margin = settings.Margin ?? usual.Margin,
                Padding = settings.Padding ?? usual.Padding,
                Title = settings.Title ?? usual.Title,
            };
        }

        private string Check()
        {
            if (Layouts == null || Layouts.Count == 0)
                return "It has no layouts.";

            foreach (var layout in Layouts)
            {
                if (layout?.Root == null)
                    return "A layout has no root.";

                var problem = Check(layout.Root, layout.Name ?? "unnamed");
                if (problem != null)
                    return problem;
            }

            if (Windows != null)
            {
                foreach (var pair in Windows)
                {
                    if (!WindowNames.IsKnown(pair.Key))
                        return $"'{pair.Key}' isn't a window. The windows are {string.Join(", ", WindowNames.All)}.";

                    var settings = pair.Value;
                    if (settings == null)
                        continue;

                    foreach (var border in new[] { settings.Border, settings.FocusedBorder })
                    {
                        if (border != null && ParseBorder(border) == null)
                            return $"'{border}' isn't a border. The borders are plain, rounded, double, thick and none.";
                    }

                    if (settings.BorderSides != null && !string.Equals(settings.BorderSides, "top", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(settings.BorderSides, "all", StringComparison.OrdinalIgnoreCase))
                        return $"'{settings.BorderSides}' isn't a choice of border sides. They are all and top.";
                }
            }

            return null;
        }

        private static string Check(LayoutNode node, string layout)
        {
            if (node == null)
                return $"The layout '{layout}' has an empty piece.";

            var hasChildren = node.Children != null && node.Children.Count > 0;

            if (node.Window != null)
            {
                if (hasChildren)
                    return $"In the layout '{layout}', the window '{node.Window}' has children. A piece is a window or a row or column, not both.";

                if (!WindowNames.IsKnown(node.Window))
                    return $"In the layout '{layout}', '{node.Window}' isn't a window. The windows are {string.Join(", ", WindowNames.All)}.";

                return null;
            }

            if (!hasChildren)
                return $"The layout '{layout}' has a piece that is neither a window nor a row or column of pieces.";

            if (!string.Equals(node.Direction, "row", StringComparison.OrdinalIgnoreCase) && !string.Equals(node.Direction, "column", StringComparison.OrdinalIgnoreCase))
                return $"In the layout '{layout}', a piece with children has the direction '{node.Direction}'. It has to be row or column.";

            foreach (var child in node.Children)
            {
                var problem = Check(child, layout);
                if (problem != null)
                    return problem;
            }

            return null;
        }

        private static BorderKind? ParseBorder(string name)
        {
            return name != null && Enum.TryParse<BorderKind>(name, true, out var kind) && Enum.IsDefined(kind) ? kind : null;
        }
    }
}
