using System;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class TargetIndicatorTests
    {
        // the image ids come from the dats
        [ClassInitialize]
        public static void LoadDats(TestContext _) => RetailDats.TryLoad();

        [TestMethod]
        public void SelectArrowTexture_MatchesRetailEightSectorBoundaries()
        {
            Assert.AreEqual(TargetIndicator.ArrowNTextureId, TargetIndicator.SelectArrowTexture(0f));
            Assert.AreEqual(TargetIndicator.ArrowNTextureId, TargetIndicator.SelectArrowTexture(22.9f));
            Assert.AreEqual(TargetIndicator.ArrowNeTextureId, TargetIndicator.SelectArrowTexture(23f));
            Assert.AreEqual(TargetIndicator.ArrowETextureId, TargetIndicator.SelectArrowTexture(90f));
            Assert.AreEqual(TargetIndicator.ArrowSeTextureId, TargetIndicator.SelectArrowTexture(135f));
            Assert.AreEqual(TargetIndicator.ArrowSTextureId, TargetIndicator.SelectArrowTexture(180f));
            Assert.AreEqual(TargetIndicator.ArrowSwTextureId, TargetIndicator.SelectArrowTexture(225f));
            Assert.AreEqual(TargetIndicator.ArrowWTextureId, TargetIndicator.SelectArrowTexture(270f));
            Assert.AreEqual(TargetIndicator.ArrowNwTextureId, TargetIndicator.SelectArrowTexture(315f));
            Assert.AreEqual(TargetIndicator.ArrowNTextureId, TargetIndicator.SelectArrowTexture(338f));
        }

        [TestMethod]
        public void Project_ComputesOnscreenCornersAndOffscreenClampedArrow()
        {
            var view = Matrix4x4.CreateLookAt(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ);
            var proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3f, 16f / 9f, 0.1f, 4000f);
            var tint = new UiColor(255, 255, 128, 255);

            // Target directly in front at Y=10 -> onscreen brackets centered in 1280x720.
            var on = TargetIndicator.Project(new Vector3(0f, 10f, 0f), 1f, in view, in proj, 1280, 720, tint);
            Assert.IsTrue(on.Visible);
            Assert.IsTrue(on.OnScreen);
            Assert.IsTrue(on.MinX < 640 && on.MaxX > 640);
            Assert.IsTrue(on.MinY < 360 && on.MaxY > 360);

            var drawList = new UiDrawList();
            TargetIndicator.Emit(drawList, in on, new UiRect(0, 0, 1280, 720));
            Assert.AreEqual(4, drawList.Quads.Count);
            Assert.AreEqual(TargetIndicator.CornerNwTextureId, drawList.Quads[0].TextureId);

            // Target directly to the right (+X) -> offscreen East arrow clamped to right edge with 8 px inset.
            var off = TargetIndicator.Project(new Vector3(10f, 0f, 0f), 1f, in view, in proj, 1280, 720, tint);
            Assert.IsTrue(off.Visible);
            Assert.IsFalse(off.OnScreen);
            Assert.AreEqual(90f, off.OffscreenAngleDegrees, 1e-2f);

            var (ax, ay) = TargetIndicator.ComputeOffscreenArrowPosition(off.OffscreenAngleDegrees, 1280, 720);
            Assert.AreEqual(1280 - TargetIndicator.EdgeInset - TargetIndicator.ArrowSize, ax);
            Assert.IsTrue(ay >= 340 && ay <= 360);

            drawList.Clear();
            TargetIndicator.Emit(drawList, in off, new UiRect(0, 0, 1280, 720));
            Assert.AreEqual(1, drawList.Quads.Count);
            Assert.AreEqual(TargetIndicator.ArrowETextureId, drawList.Quads[0].TextureId);

            // Target behind camera and elevated: retail zeroes vertical offset -> strictly West (270 deg) for negative X.
            var behindLeft = TargetIndicator.Project(new Vector3(-5f, -10f, 8f), 1f, in view, in proj, 1280, 720, tint);
            Assert.IsTrue(behindLeft.Visible);
            Assert.IsFalse(behindLeft.OnScreen);
            Assert.AreEqual(270f, behindLeft.OffscreenAngleDegrees, 1e-2f);

            // Minimized viewport must return invisible state instead of throwing from Clamp.
            var tiny = TargetIndicator.Project(new Vector3(0f, 10f, 0f), 1f, in view, in proj, 4, 4, tint);
            Assert.IsFalse(tiny.Visible);
        }
    }
}
