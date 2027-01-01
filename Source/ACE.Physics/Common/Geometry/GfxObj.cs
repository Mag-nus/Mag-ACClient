using System.Collections.Generic;
using System.Numerics;

using ACE.Entity.Enum;

namespace ACE.Physics.Common
{
    /// <summary>
    /// What physics needs of a graphics object, the model of one part of something: the tree to collide with, if the part is solid, and its extent.<para />
    /// It is made once from the portal dat and shared by every object that has the part. It does not change.
    /// </summary>
    public sealed class GfxObj
    {
        public readonly uint Id;

        /// <summary>
        /// Null when nothing can collide with the part.
        /// </summary>
        public readonly BspTree PhysicsBsp;

        /// <summary>
        /// Around the physics polygons. Null without a physics tree.
        /// </summary>
        public readonly Sphere? PhysicsSphere;

        /// <summary>
        /// Around the polygons that are drawn. Null when there are none.
        /// </summary>
        public readonly Sphere? DrawingSphere;

        /// <summary>
        /// Around the vertices.
        /// </summary>
        public readonly BBox GfxBoundBox;

        /// <summary>
        /// Whether the part is drawn flat and turned to the viewer.
        /// </summary>
        public readonly bool Always2D;

        /// <param name="degrades">The part's levels of detail, or null.</param>
        public GfxObj(DatLoader.FileTypes.GfxObj gfxObj, DatLoader.FileTypes.GfxObjDegradeInfo degrades = null)
        {
            Id = gfxObj.Id;

            // retail: CPhysicsPart::Always2D
            Always2D = degrades != null && degrades.Degrades.Count > 0 && degrades.Degrades[0].DegradeMode != 1;

            if ((gfxObj.Flags & GfxObjFlags.HasPhysics) != 0)
            {
                var polygons = new Dictionary<ushort, Polygon>(gfxObj.PhysicsPolygons.Count);

                foreach (var kvp in gfxObj.PhysicsPolygons)
                    polygons.Add(kvp.Key, new Polygon(kvp.Key, kvp.Value, gfxObj.VertexArray));

                PhysicsBsp = new BspTree(gfxObj.PhysicsBSP, polygons);
                PhysicsSphere = PhysicsBsp.GetSphere();
            }

            // the drawing tree is not built: of all of it, physics reads the sphere around it
            var drawingSphere = gfxObj.DrawingBSP?.RootNode?.Sphere;

            if (drawingSphere != null)
                DrawingSphere = new Sphere(drawingSphere);

            var first = true;

            foreach (var vertex in gfxObj.VertexArray.Vertices.Values)
            {
                if (first)
                {
                    GfxBoundBox = new BBox(vertex.Origin, vertex.Origin);
                    first = false;
                }
                else
                    GfxBoundBox.AdjustBBox(vertex.Origin);
            }
        }
    }
}
