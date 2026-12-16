using System;
using System.Globalization;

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

        // One unit of the map's coordinates is 240 meters, and the map's middle is 101.95 units from its edge.
        // The numbers are those of ACE.Entity's Position, which reads coordinates back into a place.
        private const double MetersPerMapUnit = 240.0;
        private const double MapCenter = 101.95;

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
