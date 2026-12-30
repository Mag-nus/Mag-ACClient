using System;
using System.Collections.Generic;
using System.Numerics;
using Silk.NET.OpenGL;

using Mag_ACClient.Assets;

namespace Mag_ACClient.Render
{
    public sealed unsafe partial class ObjectLayer
    {
        private readonly record struct QueuedDraw(Draw Draw, Matrix4x4 Model, Vector2 UvOffset, float? Alpha, float? Emissive, float? Diffuse, bool ForceWrap, ScreenRect? Scissor, int Order, float DistSq, int Sequence);

        // List.Sort is not stable, so surfaces of one part need the sequence to keep their order
        private static readonly IComparer<QueuedDraw> QueuedDrawComparer =
            Comparer<QueuedDraw>.Create((a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : a.DistSq != b.DistSq ? b.DistSq.CompareTo(a.DistSq) : a.Sequence.CompareTo(b.Sequence));

        // retail: RenderDeviceD3D::DrawBlock, 0.75 of the 3000 surfaces a list has room for
        private const int FullListCount = 2250;

        // retail: D3DPolyRender keeps clip-mapped and translucent surfaces in two lists until FlushAlphaList
        private readonly List<QueuedDraw> clipList = new List<QueuedDraw>();
        private readonly List<QueuedDraw> alphaList = new List<QueuedDraw>();
        private bool flushingAlphaLists;

        private Matrix4x4 currentModel;
        private Vector2 currentUvOffset;
        private ScreenRect? currentScissor;
        private int viewportWidth;
        private int viewportHeight;

        // where the 3D view starts in the window, from its bottom left, for the scissor boxes
        internal (int X, int Y) ViewportOrigin { get; set; }

        /// <summary>
        /// When the cell of the object being drawn has its turn, and in it the squared distance of the part.
        /// The walls of rooms come before all else, as retail draws them first.
        /// </summary>
        private int currentOrder = int.MinValue;
        private float currentDistSq = float.MaxValue;

        /// <summary>
        /// The landblocks in view.
        /// An object that reaches into others is drawn with its cells in these.
        /// Null for all.
        /// </summary>
        public IReadOnlySet<(int X, int Y)> BlocksInView { get; set; }

        // the turns of the rooms being drawn, or null outdoors
        private Dictionary<uint, int> roomOrders;
        private readonly Dictionary<uint, int> roomOrdersScratch = new Dictionary<uint, int>();
        private readonly List<int> buildingOrders = new List<int>();
        private int viewerCellX;
        private int viewerCellY;

        /// <summary>
        /// The turn of an object: with the first of its cells to be drawn.
        /// The player's is with the last, since retail draws it again with each and the last one shows (RETAIL-BUGS 19).
        /// </summary>
        private int GetDrawOrder(uint cellId, uint[] shadowCellIds, Vector3 position, bool isLocalPlayer = false)
        {
            if (!cameraRelative)
                return 0;

            var found = TryGetCellOrder(cellId, out var order);
            if (shadowCellIds != null)
                foreach (var shadowCellId in shadowCellIds)
                    if (TryGetCellOrder(shadowCellId, out var other))
                    {
                        order = !found ? other : isLocalPlayer ? Math.Max(order, other) : Math.Min(order, other);
                        found = true;
                    }

            if (found)
                return order;

            // in a room not in view: drawn before those that are
            if (roomOrders != null)
                return int.MinValue;

            return LandDrawOrder.GetOrder(viewerCellX, viewerCellY, LandCell(renderOrigin.BlockX, renderOrigin.Local.X + position.X), LandCell(renderOrigin.BlockY, renderOrigin.Local.Y + position.Y));
        }

        private bool TryGetCellOrder(uint cellId, out int order)
        {
            if (roomOrders != null)
                return roomOrders.TryGetValue(cellId, out order);

            order = 0;
            if (!LandDrawOrder.IsLandCell(cellId) || (BlocksInView != null && !BlocksInView.Contains(((int)(cellId >> 24), (int)(cellId >> 16 & 0xFFu)))))
                return false;

            var (x, y) = LandDrawOrder.GetPlace(cellId);
            order = LandDrawOrder.GetOrder(viewerCellX, viewerCellY, x, y);
            return true;
        }

        private static int LandCell(int block, float local) =>
            Math.Clamp(block * TerrainBuilder.BlockSide + (int)MathF.Floor(local / TerrainBuilder.CellLength), 0, LandDrawOrder.MapSide - 1);

        // retail: PView::DrawCells, from the last room found to the first
        private void SetRoomOrder(uint cellId, int index) => roomOrders[cellId] = -index;

        private void ResetRoomOrders()
        {
            roomOrders = roomOrdersScratch;
            roomOrders.Clear();
        }

        private void SetModel(Matrix4x4 model)
        {
            currentModel = model;
            gl.UniformMatrix4(uModelLoc, 1, false, (float*)&model);
        }

        private void SetUvOffset(Vector2 offset)
        {
            currentUvOffset = offset;
            gl.Uniform2(uUvOffsetLoc, offset.X, offset.Y);
        }

        private void ResetPart()
        {
            SetModel(Matrix4x4.Identity);
            SetUvOffset(Vector2.Zero);
            currentOrder = int.MinValue;
            currentDistSq = float.MaxValue;
        }

        private void SetScissor(ScreenRect? rect)
        {
            currentScissor = rect;
            if (!rect.HasValue)
            {
                gl.Disable(EnableCap.ScissorTest);
                return;
            }

            gl.Enable(EnableCap.ScissorTest);
            ApplyScissor(rect.Value);
        }

        /// <summary>
        /// Draws what was put into the lists since they had the given lengths.
        /// The clip-mapped surfaces come first, and each list goes cell by cell, far to near.
        /// </summary>
        private void FlushAlphaLists(int clipStart = 0, int alphaStart = 0)
        {
            clipList.Sort(clipStart, clipList.Count - clipStart, QueuedDrawComparer);
            alphaList.Sort(alphaStart, alphaList.Count - alphaStart, QueuedDrawComparer);
            DrawAlphaLists(clipStart, clipList.Count, alphaStart, alphaList.Count);
            clipList.RemoveRange(clipStart, clipList.Count - clipStart);
            alphaList.RemoveRange(alphaStart, alphaList.Count - alphaStart);
        }

        /// <summary>
        /// Draws the lists of the land in retail's groups, which end before each building and after a cell that leaves a list full.
        /// The last group stays in the lists.
        /// Retail: RenderDeviceD3D::DrawBlock, RenderDeviceD3D::DrawBuilding.
        /// </summary>
        private void FlushLandGroups()
        {
            clipList.Sort(QueuedDrawComparer);
            alphaList.Sort(QueuedDrawComparer);
            buildingOrders.Sort();
            var (clipStart, clipEnd, alphaStart, alphaEnd, building) = (0, 0, 0, 0, 0);
            while (true)
            {
                var order = Math.Min(clipEnd < clipList.Count ? clipList[clipEnd].Order : int.MaxValue, alphaEnd < alphaList.Count ? alphaList[alphaEnd].Order : int.MaxValue);
                var ends = Math.Max(clipEnd - clipStart, alphaEnd - alphaStart) >= FullListCount;
                for (; building < buildingOrders.Count && buildingOrders[building] <= order; building++)
                    ends = true;
                if (ends)
                {
                    DrawAlphaLists(clipStart, clipEnd, alphaStart, alphaEnd);
                    (clipStart, alphaStart) = (clipEnd, alphaEnd);
                }
                if (order == int.MaxValue)
                    break;

                while (clipEnd < clipList.Count && clipList[clipEnd].Order == order)
                    clipEnd++;
                while (alphaEnd < alphaList.Count && alphaList[alphaEnd].Order == order)
                    alphaEnd++;
            }
            clipList.RemoveRange(0, clipStart);
            alphaList.RemoveRange(0, alphaStart);
        }

        // Retail has only the sun switched on at that point, for indoor surfaces too.
        private void DrawAlphaLists(int clipStart, int clipEnd, int alphaStart, int alphaEnd)
        {
            var scissor = currentScissor;
            flushingAlphaLists = true;
            DrawAlphaList(clipList, clipStart, clipEnd);
            DrawAlphaList(alphaList, alphaStart, alphaEnd);
            flushingAlphaLists = false;
            if (currentScissor != scissor)
                SetScissor(scissor);
            ResetPart();
        }

        private void DrawAlphaList(List<QueuedDraw> list, int start, int end)
        {
            for (var i = start; i < end; i++)
            {
                var queued = list[i];
                if (currentScissor != queued.Scissor)
                    SetScissor(queued.Scissor);
                SetModel(queued.Model);
                SetUvOffset(queued.UvOffset);
                DrawOne(queued.Draw, null, queued.Alpha, queued.Emissive, queued.Diffuse, forceWrap: queued.ForceWrap);
            }
        }
    }
}
