using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// CustomDM Treasure Map tab payload (GameEvent 0x400, ACE.ClientPatcher treasure-map-tab).
    /// </summary>
    public sealed class TreasureMapState
    {
        public const uint GameEventId = 0x400u;
        public const int TileSize = 256;

        public bool HasMap { get; init; }
        public uint[] TileTextureIds { get; init; } = Array.Empty<uint>();
        public int TilesX { get; init; }
        public int TilesY { get; init; }
        public int MarkX { get; init; }
        public int MarkY { get; init; }
        public string Name { get; init; } = string.Empty;

        public static TreasureMapState Empty => new TreasureMapState { HasMap = false };

        /// <summary>
        /// Decodes ClassicACE GameEventTreasureMap (0x400) payload: int32 hasMap, 4x uint32 tiles, int32 tilesX/Y, int32 markX/Y, null-terminated UTF-16 name.
        /// </summary>
        public static TreasureMapState ParseGameEventPayload(ReadOnlySpan<byte> payload)
        {
            if (payload.Length < 4)
                return Empty;

            var hasMap = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(0, 4)) != 0;
            if (!hasMap || payload.Length < 36)
                return Empty;

            var tiles = new uint[4];
            for (var i = 0; i < 4; i++)
                tiles[i] = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(4 + i * 4, 4));

            var tilesX = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(20, 4));
            var tilesY = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(24, 4));
            var markX = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(28, 4));
            var markY = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(32, 4));

            var name = string.Empty;
            if (payload.Length > 36)
            {
                var nameSpan = payload.Slice(36);
                var charBytes = nameSpan.Length & ~1;
                name = Encoding.Unicode.GetString(nameSpan.Slice(0, charBytes));
                var nul = name.IndexOf('\0');
                if (nul >= 0)
                    name = name.Substring(0, nul);
            }

            return new TreasureMapState
            {
                HasMap = true,
                TileTextureIds = tiles,
                TilesX = tilesX,
                TilesY = tilesY,
                MarkX = markX,
                MarkY = markY,
                Name = name
            };
        }
    }


    public readonly record struct HudMapLocation(int X, int Y, int Width, int Height, string Name);

    public sealed class HudMapState
    {
        public const int MapBoxX0 = 6;
        public const int MapBoxX1 = 247;
        public const int MapBoxY0 = 8;
        public const int MapBoxY1 = 258;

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
            coordX = ((int)lx - 1024) * 0.1 + 0.5;
            coordY = ((int)ly - 1024) * 0.1 + 0.5;
            return true;
        }

        public static string FormatCoordinates(double coordX, double coordY, bool spaceAfterComma = true)
        {
            var ns = coordY > 0.05 ? "N" : coordY < -0.05 ? "S" : string.Empty;
            var ew = coordX > 0.05 ? "E" : coordX < -0.05 ? "W" : string.Empty;
            var sep = spaceAfterComma ? ", " : ",";
            return string.Create(CultureInfo.InvariantCulture, $"{Math.Abs(coordY):0.0}{ns}{sep}{Math.Abs(coordX):0.0}{ew}");
        }

        public static (int X, int Y) ComputeMarkerPixel(double coordX, double coordY, int markerW, int markerH)
        {
            var px = MapBoxX0 - (markerW / 2) + (int)((MapBoxX1 - MapBoxX0 + 1) * (coordX * 10.0 + 1024.0) / 2048.0);
            var py = MapBoxY0 - (markerH / 2) + (int)((MapBoxY1 - MapBoxY0 + 1) * (2047.0 - (coordY * 10.0 + 1024.0)) / 2048.0);
            return (px, py);
        }

        public static string FindTownAt(int mapLocalX, int mapLocalY)
        {
            for (var i = 0; i < Locations.Length; i++)
            {
                var loc = Locations[i];
                if (mapLocalX >= loc.X && mapLocalX < loc.X + loc.Width && mapLocalY >= loc.Y && mapLocalY < loc.Y + loc.Height)
                    return loc.Name;
            }
            return null;
        }
    }
}
