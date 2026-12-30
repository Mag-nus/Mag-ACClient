using System;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// The order retail draws the land cells in.
    /// Rings of landblocks around the viewer's are drawn from the outside in, and the cells of each block the same way.
    /// Cells are given by their place on the map, 0 to 2039 from west to east and from south to north.
    /// </summary>
    public static class LandDrawOrder
    {
        public const int MapSide = 255 * TerrainBuilder.BlockSide;

        // more than the places in a block, which is at most 7 cells to each side of the one it is counted from
        private const int PlacesInBlock = 256;

        public static bool IsLandCell(uint cellId) => (cellId & 0xFFFFu) is >= 1 and <= TerrainBuilder.BlockSide * TerrainBuilder.BlockSide;

        public static uint GetCellId(int x, int y) =>
            (uint)(x / TerrainBuilder.BlockSide << 24 | y / TerrainBuilder.BlockSide << 16 | (x % TerrainBuilder.BlockSide * TerrainBuilder.BlockSide + y % TerrainBuilder.BlockSide + 1));

        public static (int X, int Y) GetPlace(uint cellId)
        {
            var index = (int)(cellId & 0xFFFFu) - 1;
            return ((int)(cellId >> 24) * TerrainBuilder.BlockSide + index / TerrainBuilder.BlockSide, (int)(cellId >> 16 & 0xFFu) * TerrainBuilder.BlockSide + index % TerrainBuilder.BlockSide);
        }

        /// <summary>
        /// When the cell at (<paramref name="x"/>, <paramref name="y"/>) is drawn
        /// for a viewer over (<paramref name="viewerX"/>, <paramref name="viewerY"/>).
        /// The lowest is drawn first, and the viewer's own cell last, at 0.
        /// </summary>
        public static int GetOrder(int viewerX, int viewerY, int x, int y)
        {
            var (viewerBlockX, viewerCellX) = Math.DivRem(viewerX, TerrainBuilder.BlockSide);
            var (viewerBlockY, viewerCellY) = Math.DivRem(viewerY, TerrainBuilder.BlockSide);
            var (blockX, cellX) = Math.DivRem(x, TerrainBuilder.BlockSide);
            var (blockY, cellY) = Math.DivRem(y, TerrainBuilder.BlockSide);
            var place = GetRingPlace(cellX - NearestCell(blockX - viewerBlockX, viewerCellX), cellY - NearestCell(blockY - viewerBlockY, viewerCellY));
            return -(GetRingPlace(blockX - viewerBlockX, blockY - viewerBlockY) * PlacesInBlock + place);
        }

        // retail: CLandBlock::get_dir, CLandBlock::calc_draw_order
        private static int NearestCell(int blockOffset, int viewerCell) => blockOffset > 0 ? 0 : blockOffset < 0 ? TerrainBuilder.BlockSide - 1 : viewerCell;

        /// <summary>
        /// The place of an offset in rings that grow from the centre, 0.
        /// The 8 half sides of a ring are walked together, each from the middle of its side to the corner.
        /// Retail: LScape::get_block_order, CLandBlock::calc_sq_draw_order.
        /// </summary>
        public static int GetRingPlace(int x, int y)
        {
            var ring = Math.Max(Math.Abs(x), Math.Abs(y));
            if (ring == 0)
                return 0;

            var (halfSide, step) = y == ring && x > -ring ? (x <= 0 ? (0, -x) : (4, x - 1))
                : x == -ring && y > -ring ? (y <= 0 ? (1, -y) : (5, y - 1))
                : y == -ring && x < ring ? (x >= 0 ? (2, x) : (6, -1 - x))
                : y >= 0 ? (3, y) : (7, -1 - y);
            return 1 + 4 * ring * (ring - 1) + 8 * step + halfSide;
        }
    }
}
