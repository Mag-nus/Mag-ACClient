using System;
using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;

using ACE.Entity;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Distances, headings and map coordinates from the positions the server sends.
    /// A position is a cell and a place within the cell's landblock; a landblock is 192 meters on a side.
    /// These are for showing to a player: nothing here is sent.
    /// </summary>
    public static class WorldGeometry
    {
        private const float LandblockLength = 192f;
        private const float CellLength = 24f;

        // One unit of the map's coordinates is 240 meters, and the map's middle is 101.95 units from its edge.
        // The numbers are those of ACE.Entity's Position, which reads coordinates back into a place.
        private const double MetersPerMapUnit = 240.0;
        private const double MapCenter = 101.95;

        // The map's coordinates as players write them: "42.1N, 33.5E", with or without the comma.
        private static readonly Regex writtenCoordinates =
            new Regex(@"^\s*(\d+(?:\.\d+)?)\s*([NS])\s*,?\s*(\d+(?:\.\d+)?)\s*([EW])\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly string[] compassPoints =
        {
            "N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE", "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW",
        };

        /// <summary>
        /// Whether the place is inside a building or a dungeon, where the map's coordinates don't apply.
        /// </summary>
        public static bool IsIndoors(WorldPosition position)
        {
            return (position.Cell & 0xFFFF) >= 0x100;
        }

        /// <summary>
        /// The distance between two places, in meters.
        /// Between two dungeons it means nothing: each has its own space.
        /// </summary>
        public static float GetDistance(WorldPosition from, WorldPosition to)
        {
            var dx = ((int)(to.Cell >> 24) - (int)(from.Cell >> 24)) * LandblockLength + to.Frame.Origin.X - from.Frame.Origin.X;
            var dy = ((int)((to.Cell >> 16) & 0xFF) - (int)((from.Cell >> 16) & 0xFF)) * LandblockLength + to.Frame.Origin.Y - from.Frame.Origin.Y;
            var dz = to.Frame.Origin.Z - from.Frame.Origin.Z;

            return MathF.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>
        /// The way a position faces, in degrees clockwise from north, from 0 up to 360.
        /// </summary>
        public static double GetHeading(WorldPosition position)
        {
            // The orientation turns about the vertical, counter-clockwise from north.
            var turned = 2 * Math.Atan2(position.Frame.Orientation.Z, position.Frame.Orientation.W) * 180 / Math.PI;
            var heading = (360 - turned) % 360;

            return heading < 0 ? heading + 360 : heading;
        }

        /// <summary>
        /// The nearest of the sixteen points of the compass to a heading.
        /// </summary>
        public static string GetCompassPoint(double heading)
        {
            return compassPoints[(int)Math.Round(heading / 22.5, MidpointRounding.AwayFromZero) % 16];
        }

        /// <summary>
        /// The place on the map: how far north (or south, if negative) and east (or west) of the middle.
        /// False for a place indoors.
        /// </summary>
        public static bool TryGetMapCoordinates(WorldPosition position, out double north, out double east)
        {
            north = 0;
            east = 0;

            if (position.Cell == 0 || IsIndoors(position))
                return false;

            east = ((position.Cell >> 24) * LandblockLength + position.Frame.Origin.X) / MetersPerMapUnit - MapCenter;
            north = (((position.Cell >> 16) & 0xFF) * LandblockLength + position.Frame.Origin.Y) / MetersPerMapUnit - MapCenter;
            return true;
        }

        /// <summary>
        /// The place that the map's coordinates name, which don't say how high it is. False when they aren't on the map.
        /// </summary>
        public static bool TryGetPlace(double north, double east, out WorldPosition place)
        {
            place = default;

            var x = (east + MapCenter) * MetersPerMapUnit;
            var y = (north + MapCenter) * MetersPerMapUnit;

            // The outermost landblocks have no land.
            const double edge = 255 * (double)LandblockLength;

            if (!(x >= 0 && x < edge && y >= 0 && y < edge))
                return false;

            var blockX = (uint)(x / LandblockLength);
            var blockY = (uint)(y / LandblockLength);
            var inBlock = new Vector3((float)(x - blockX * (double)LandblockLength), (float)(y - blockY * (double)LandblockLength), 0);

            // The land of a landblock is 8 by 8 cells, numbered from 1 northward and then eastward.
            var cell = 1 + (uint)(inBlock.X / CellLength) * 8 + (uint)(inBlock.Y / CellLength);

            place = new WorldPosition(blockX << 24 | blockY << 16 | cell, inBlock, Quaternion.Identity);
            return true;
        }

        /// <summary>
        /// Reads coordinates as players write them, such as "42.1N, 33.5E".
        /// </summary>
        public static bool TryParseMapCoordinates(string text, out double north, out double east)
        {
            north = 0;
            east = 0;

            var read = writtenCoordinates.Match(text ?? string.Empty);
            if (!read.Success)
                return false;

            north = double.Parse(read.Groups[1].ValueSpan, CultureInfo.InvariantCulture) * (read.Groups[2].Value is "S" or "s" ? -1 : 1);
            east = double.Parse(read.Groups[3].ValueSpan, CultureInfo.InvariantCulture) * (read.Groups[4].Value is "W" or "w" ? -1 : 1);
            return true;
        }

        /// <summary>
        /// The place on the map as players write it, such as "42.1N, 33.5E", or null for a place indoors.
        /// </summary>
        public static string FormatMapCoordinates(WorldPosition position)
        {
            if (!TryGetMapCoordinates(position, out var north, out var east))
                return null;

            return string.Create(CultureInfo.InvariantCulture, $"{Math.Abs(north):0.0}{(north < 0 ? 'S' : 'N')}, {Math.Abs(east):0.0}{(east < 0 ? 'W' : 'E')}");
        }
    }
}
