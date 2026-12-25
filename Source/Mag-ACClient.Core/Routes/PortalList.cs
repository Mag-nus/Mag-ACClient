using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;

using ACE.Entity;
using ACE.Entity.Enum;

namespace Mag_ACClient.Core.Routes
{
    /// <summary>
    /// Where the world's portals stand and lead, and where its towns are.
    /// Neither the dat files nor the server's messages say it. It is in portals.txt, which tools/portals.py makes from ACE's world database, and a
    /// server with a world of its own can differ from it.<para /> It is read once, when it is first asked for, and doesn't change.
    /// </summary>
    internal static class PortalList
    {
        private static readonly Lazy<(List<MappedPortal> Portals, List<(string Name, WorldPosition Position)> Places)> read =
            new Lazy<(List<MappedPortal> Portals, List<(string Name, WorldPosition Position)> Places)>(Read);

        public static IReadOnlyList<MappedPortal> Portals => read.Value.Portals;

        /// <summary>
        /// The towns and a few other places, by name. Some have several.
        /// </summary>
        public static IReadOnlyList<(string Name, WorldPosition Position)> Places => read.Value.Places;

        private static (List<MappedPortal> Portals, List<(string Name, WorldPosition Position)> Places) Read()
        {
            var portals = new List<MappedPortal>();
            var places = new List<(string Name, WorldPosition Position)>();
            var section = string.Empty;

            using (var reader = new StreamReader(typeof(PortalList).Assembly.GetManifestResourceStream("Mag_ACClient.Core.Routes.portals.txt")))
            {
                while (reader.ReadLine() is string line)
                {
                    if (line.StartsWith('#') || line.Length == 0)
                        continue;

                    if (line.StartsWith('['))
                    {
                        section = line;
                        continue;
                    }

                    var fields = line.Split('|');

                    if (section == "[places]")
                        places.Add((fields[0], ReadPosition(fields[1])));
                    else
                    {
                        portals.Add(new MappedPortal
                        {
                            Name = fields[0],
                            Position = ReadPosition(fields[1]),
                            Destination = ReadPosition(fields[2]),
                            MinLevel = int.Parse(fields[3], CultureInfo.InvariantCulture),
                            MaxLevel = int.Parse(fields[4], CultureInfo.InvariantCulture),
                            Restrictions = (PortalBitmask)int.Parse(fields[5], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                            Quest = fields[6],
                        });
                    }
                }
            }

            return (portals, places);
        }

        private static WorldPosition ReadPosition(string text)
        {
            var parts = text.Split(' ');
            var cell = uint.Parse(parts[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var place = new Vector3(ReadNumber(parts[1]), ReadNumber(parts[2]), ReadNumber(parts[3]));

            // Outdoors the database mostly names the landblock alone.
            if ((cell & 0xFFFF) == 0)
                cell = LandMap.FromMap(LandMap.ToMap(new WorldPosition(cell, place, Quaternion.Identity))).Cell;

            return new WorldPosition(cell, place, Quaternion.Identity);
        }

        private static float ReadNumber(string text)
        {
            return float.Parse(text, CultureInfo.InvariantCulture);
        }
    }
}
