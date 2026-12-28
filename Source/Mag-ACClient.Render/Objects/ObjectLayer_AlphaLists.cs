using System.Collections.Generic;
using System.Numerics;
using Silk.NET.OpenGL;

using Mag_ACClient.Assets;

namespace Mag_ACClient.Render
{
    public sealed unsafe partial class ObjectLayer
    {
        private readonly record struct QueuedDraw(Draw Draw, Matrix4x4 Model, Vector2 UvOffset, float? Alpha, float? Emissive, float? Diffuse, bool ForceWrap, ScreenRect? Scissor, float DistSq, int Sequence);

        // List.Sort is not stable, so surfaces of one part need the sequence to keep their order
        private static readonly IComparer<QueuedDraw> QueuedDrawComparer =
            Comparer<QueuedDraw>.Create((a, b) => a.DistSq != b.DistSq ? b.DistSq.CompareTo(a.DistSq) : a.Sequence.CompareTo(b.Sequence));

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
        /// Squared distance of the part being drawn. The surfaces of cells come before all else, as retail draws the cells first.
        /// </summary>
        private float currentDistSq = float.MaxValue;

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
        /// Draws what was put into the lists since they had the given lengths, the clip-mapped surfaces first and each list far to near.
        /// Retail has only the sun switched on at that point, for indoor surfaces too.
        /// </summary>
        private void FlushAlphaLists(int clipStart = 0, int alphaStart = 0)
        {
            var scissor = currentScissor;
            flushingAlphaLists = true;
            // retail draws surfaces with D3DCMP_LESS, so the second pass of a clip-mapped one leaves the core lit by the first
            gl.DepthFunc(DepthFunction.Less);
            FlushAlphaList(clipList, clipStart);
            FlushAlphaList(alphaList, alphaStart);
            gl.DepthFunc(DepthFunction.Lequal);
            flushingAlphaLists = false;
            if (currentScissor != scissor)
                SetScissor(scissor);
            ResetPart();
        }

        private void FlushAlphaList(List<QueuedDraw> list, int start)
        {
            list.Sort(start, list.Count - start, QueuedDrawComparer);
            for (var i = start; i < list.Count; i++)
            {
                var queued = list[i];
                if (currentScissor != queued.Scissor)
                    SetScissor(queued.Scissor);
                SetModel(queued.Model);
                SetUvOffset(queued.UvOffset);
                DrawOne(queued.Draw, null, queued.Alpha, queued.Emissive, queued.Diffuse, forceWrap: queued.ForceWrap);
            }
            list.RemoveRange(start, list.Count - start);
        }
    }
}
