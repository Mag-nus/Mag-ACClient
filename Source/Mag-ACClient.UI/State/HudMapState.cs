using System;
using System.Globalization;

namespace Mag_ACClient.UI
{
    public readonly record struct HudMapLocation(int X, int Y, int Width, int Height, string Name);

    public sealed class HudMapState
    {
        // The part of the map image that the markers are in, from the map element's properties.
        public static int MapBoxX0 { get; private set; } = 6;
        public static int MapBoxX1 { get; private set; } = 247;
        public static int MapBoxY0 { get; private set; } = 8;
        public static int MapBoxY1 { get; private set; } = 258;

        // retail: gmMapUI::PostInit
        public static void ReadMapBox(UiElement map)
        {
            MapBoxX0 = map.GameInteger(0x1000004Eu, MapBoxX0);
            MapBoxX1 = map.GameInteger(0x1000004Fu, MapBoxX1);
            MapBoxY0 = map.GameInteger(0x10000050u, MapBoxY0);
            MapBoxY1 = map.GameInteger(0x10000051u, MapBoxY1);
        }

        public static readonly HudMapLocation[] Locations =
        {
            new(178, 20, 11, 12, "Aerlinthe Island"),
            new(18, 74, 5, 5, "Ahurenga"),
            new(141, 166, 7, 6, "Al-Arqas"),
            new(129, 121, 7, 6, "Al-Jalima"),
            new(190, 88, 9, 8, "Arwic"),
            new(19, 201, 7, 6, "Ayan Baqur"),
            new(200, 190, 7, 6, "Baishi"),
            new(184, 53, 5, 5, "Bandit Castle"),
            new(34, 84, 5, 5, "Bluespire"),
            new(44, 235, 5, 5, "Candeth Keep"),
            new(180, 97, 9, 8, "Cragstone"),
            new(91, 102, 5, 5, "Danby's Outpost"),
            new(211, 138, 9, 8, "Dryreach"),
            new(199, 106, 9, 8, "Eastham"),
            new(56, 13, 5, 5, "Fiun Outpost"),
            new(37, 127, 9, 8, "Fort Tethana"),
            new(156, 94, 9, 8, "Glenden Wood"),
            new(43, 79, 5, 5, "Greenspire"),
            new(224, 177, 7, 6, "Hebian-to"),
            new(164, 77, 9, 8, "Holtburg"),
            new(182, 230, 7, 6, "Kara"),
            new(155, 185, 7, 6, "Khayyaban"),
            new(224, 218, 7, 6, "Kryst"),
            new(212, 195, 7, 6, "Lin"),
            new(159, 224, 5, 5, "Linvak Tukal"),
            new(185, 126, 9, 8, "Lytelthorpe"),
            new(235, 220, 7, 6, "MacNiall's Freehold"),
            new(223, 203, 7, 6, "Mayoi"),
            new(141, 53, 5, 5, "Mt Esper-Crater Village"),
            new(224, 191, 7, 6, "Nanto"),
            new(142, 46, 5, 5, "Neydisa"),
            new(240, 128, 5, 5, "Oolutanga's Refuge"),
            new(74, 79, 5, 5, "Plateau Village"),
            new(148, 218, 7, 6, "Qalaba'r"),
            new(26, 83, 5, 5, "Redspire"),
            new(193, 114, 9, 8, "Rithwic"),
            new(146, 133, 7, 6, "Samsur"),
            new(50, 42, 5, 5, "Sanamar"),
            new(195, 163, 7, 6, "Sawato"),
            new(213, 171, 7, 6, "Shoushi"),
            new(41, 25, 5, 5, "Silyun"),
            new(6, 239, 15, 16, "Singularity Caul Island"),
            new(100, 48, 5, 5, "Stonehold"),
            new(32, 76, 5, 5, "Timaru"),
            new(239, 163, 7, 6, "Tou-Tou"),
            new(131, 148, 7, 6, "Tufa"),
            new(112, 244, 5, 5, "Ulgrim's Island"),
            new(159, 160, 7, 6, "Uziz"),
            new(63, 203, 7, 6, "Wai Jhou"),
            new(144, 181, 7, 6, "Xarabydun"),
            new(175, 145, 7, 6, "Yanshi"),
            new(121, 156, 7, 6, "Yaraq"),
            new(123, 112, 7, 6, "Zaikhal")
        };

        public string DateTimeText { get; set; } = string.Empty;
        public bool IsIndoors { get; set; }
        public bool HasPlayerPosition { get; set; }
        public double PlayerCoordX { get; set; }
        public double PlayerCoordY { get; set; }
        public bool HasHousePosition { get; set; }
        public double HouseCoordX { get; set; }
        public double HouseCoordY { get; set; }

        // retail: CPlayerSystem::InqPlayerCoords, a whole land cell has one coordinate
        private static double CellToCoord(int cell) => (cell - 1024) * 0.1 + 0.5;

        /// <summary>The coordinate of a distance in meters from the world's south-west corner.</summary>
        public static double CoordOfMeters(float meters) => CellToCoord((int)MathF.Floor(meters / 24f));

        public static bool TryCellIdToCoords(uint cellId, out double coordX, out double coordY)
        {
            var localCell = cellId & 0xFFFFu;
            if (localCell < 1u || localCell > 64u)
            {
                coordX = 0.0;
                coordY = 0.0;
                return false;
            }

            var lx = ((cellId >> 24) & 0xFFu) * 8u + ((localCell - 1u) >> 3);
            var ly = ((cellId >> 16) & 0xFFu) * 8u + ((localCell - 1u) & 7u);
            coordX = CellToCoord((int)lx);
            coordY = CellToCoord((int)ly);
            return true;
        }

        public static string FormatCoordinates(double coordX, double coordY, bool spaceAfterComma = true)
        {
            var ns = coordY > 0 ? "N" : coordY < 0 ? "S" : string.Empty;
            var ew = coordX > 0 ? "E" : coordX < 0 ? "W" : string.Empty;
            var sep = spaceAfterComma ? ", " : ",";
            return string.Create(CultureInfo.InvariantCulture, $"{Math.Abs(coordY):0.0}{ns}{sep}{Math.Abs(coordX):0.0}{ew}");
        }

        /// <summary>
        /// The land coordinate under a point of the map image, false outside the area that the markers are in.
        /// retail: gmMapUI::ListenToElementMessage
        /// </summary>
        public static bool TryGetLandCoordAt(int mapLocalX, int mapLocalY, out int landX, out int landY)
        {
            landX = 2047 * (mapLocalX - MapBoxX0) / (MapBoxX1 - MapBoxX0);
            landY = 2047 * (MapBoxY0 - mapLocalY) / (MapBoxY1 - MapBoxY0) + 2047;
            return mapLocalX >= MapBoxX0 && mapLocalX < MapBoxX1 && mapLocalY >= MapBoxY0 && mapLocalY < MapBoxY1;
        }

        public static (int X, int Y) ComputeMarkerPixel(double coordX, double coordY, int markerW, int markerH)
        {
            var px = MapBoxX0 - (markerW / 2) + (int)((MapBoxX1 - MapBoxX0 + 1) * (coordX * 10.0 + 1024.0) / 2048.0);
            var py = MapBoxY0 - (markerH / 2) + (int)((MapBoxY1 - MapBoxY0 + 1) * (2047.0 - (coordY * 10.0 + 1024.0)) / 2048.0);
            return (px, py);
        }
    }
}
