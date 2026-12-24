using System;
using System.Collections.Generic;

namespace Mag_ACClient.UI
{
    // Moves, sizes and stacks the floating windows under the root, and remembers where the dats put them.
    internal sealed class HudWindowManager
    {
        private readonly UiElement root;

        // Where the dats put each window that has been moved or sized since.
        private readonly Dictionary<UiElement, (int X, int Y, int Width, int Height, uint Left, uint Top, uint Right, uint Bottom)> datPlacements = new();

        private UiElement draggingElement;
        private UiElement draggingDragbar;
        private int dragOffsetX;
        private int dragOffsetY;
        private bool draggedThisGesture;

        private UiElement resizingHandle;
        private UiElement resizingPanel;
        private int resizeStartMouseX;
        private int resizeStartMouseY;
        private int resizeStartX;
        private int resizeStartY;
        private int resizeStartW;
        private int resizeStartH;
        private bool resizedThisGesture;

        private uint nextFloatyFrontOrder = 100u;

        public HudWindowManager(UiElement root)
        {
            this.root = root;
        }

        public bool IsMovingOrSizing => draggingElement != null || resizingPanel != null;

        public void BringToFront(UiElement hit)
        {
            if (hit == null)
                return;
            var panel = hit;
            while (panel.Parent != null && panel.Parent != root)
                panel = panel.Parent;
            if (panel.Parent != root || !panel.Draggable)
                return;

            // retail: UIRegion::BringToFront only reorders within the panel's own z-level
            panel.UiReadOrder = ++nextFloatyFrontOrder;
        }

        public void BeginDrag(UiElement hit, int x, int y)
        {
            // retail: only a drag bar moves a window (UIElement_Dragbar::StartMouseMoving)
            var dragbar = HudController.FindAncestorByType(hit, UiElement.DragbarElementType);
            UiElement dragTarget = null;
            for (var cur = dragbar?.Parent; cur != null && cur != root; cur = cur.Parent)
            {
                if (cur.Draggable || cur.Parent == root)
                {
                    dragTarget = cur;
                    break;
                }
            }

            if (dragTarget != null)
            {
                draggingElement = dragTarget;
                draggedThisGesture = false;
                dragOffsetX = x - dragTarget.Bounds.X;
                dragOffsetY = y - dragTarget.Bounds.Y;
                draggingDragbar = dragbar;
                if (draggingDragbar != null && draggingDragbar.HasState(UiElement.StatePressed))
                    draggingDragbar.SetState(UiElement.StatePressed);
            }
        }

        /// <summary>
        /// Moves the dragged window to follow the mouse. Returns whether there is one.
        /// </summary>
        public bool TryDrag(int x, int y, int viewportWidth, int viewportHeight, bool snapToGrid)
        {
            if (draggingElement == null)
                return false;

            var targetX = x - dragOffsetX;
            var targetY = y - dragOffsetY;
            var maxX = Math.Max(0, viewportWidth - draggingElement.Bounds.Width);
            var maxY = Math.Max(0, viewportHeight - draggingElement.Bounds.Height);
            targetX = Math.Clamp(targetX, 0, maxX);
            targetY = Math.Clamp(targetY, 0, maxY);
            // Retail UIElement::MouseMoveElement truncates Shift-snap to 10px multiples and skips Y snap at the bottom edge.
            if (snapToGrid)
            {
                targetX -= targetX % 10;
                if (targetY < maxY)
                    targetY -= targetY % 10;
            }

            RememberDatPlacement(draggingElement);
            draggingElement.LeftEdge = 1;
            draggingElement.RightEdge = 0;
            draggingElement.TopEdge = 1;
            draggingElement.BottomEdge = 0;
            draggingElement.AuthoredX = targetX;
            draggingElement.AuthoredY = targetY;
            draggedThisGesture = true;
            return true;
        }

        /// <summary>
        /// Lets go of the dragged window. Returns whether it was moved.
        /// </summary>
        public bool EndDrag()
        {
            var moved = draggingElement != null && draggedThisGesture;
            if (draggingDragbar != null && draggingDragbar.HasState(UiElement.StateNormal))
                draggingDragbar.SetState(UiElement.StateNormal);
            draggingDragbar = null;
            draggingElement = null;
            draggedThisGesture = false;
            return moved;
        }

        public bool TryBeginResize(UiElement hit, int x, int y)
        {
            var handle = HudController.FindAncestorByType(hit, UiElement.ResizeBarElementType);
            if (handle == null || handle.ResizeEdges == 0 || handle.Parent == null || handle.Parent == root)
                return false;

            resizingHandle = handle;
            resizingPanel = handle.Parent;
            resizeStartMouseX = x;
            resizeStartMouseY = y;
            resizeStartX = resizingPanel.Bounds.X;
            resizeStartY = resizingPanel.Bounds.Y;
            resizeStartW = resizingPanel.Bounds.Width;
            resizeStartH = resizingPanel.Bounds.Height;
            resizedThisGesture = false;
            if (handle.HasState(UiElement.StatePressed))
                handle.SetState(UiElement.StatePressed);
            return true;
        }

        /// <summary>
        /// Sizes the held window to follow the mouse. Returns whether there is one.
        /// </summary>
        public bool TryResize(int x, int y, int viewportWidth, int viewportHeight, bool snapToGrid)
        {
            if (resizingPanel == null)
                return false;

            var panel = resizingPanel;
            var edges = resizingHandle.ResizeEdges;
            var dx = x - resizeStartMouseX;
            var dy = y - resizeStartMouseY;

            var minW = Math.Max(1, panel.MinWidth);
            var minH = Math.Max(1, panel.MinHeight);
            var maxW = panel.MaxWidth > 0 ? Math.Min(panel.MaxWidth, viewportWidth) : viewportWidth;
            var maxH = panel.MaxHeight > 0 ? Math.Min(panel.MaxHeight, viewportHeight) : viewportHeight;

            var newX = resizeStartX;
            var newY = resizeStartY;
            var newW = resizeStartW;
            var newH = resizeStartH;

            // retail: UIElement::MouseResizeElement, Shift snaps the dragged edge to a multiple of 10
            var snap = snapToGrid ? 10 : 1;

            if ((edges & UiElement.ResizeEdgeRight) != 0)
            {
                var right = resizeStartX + resizeStartW + dx;
                newW = Math.Clamp(right - right % snap - newX, minW, Math.Min(maxW, viewportWidth - newX));
            }
            else if ((edges & UiElement.ResizeEdgeLeft) != 0)
            {
                var rightEdge = resizeStartX + resizeStartW;
                var left = resizeStartX + dx;
                newW = Math.Clamp(rightEdge - (left - left % snap), minW, Math.Min(maxW, rightEdge));
                newX = rightEdge - newW;
            }

            if ((edges & UiElement.ResizeEdgeBottom) != 0)
            {
                var bottom = resizeStartY + resizeStartH + dy;
                newH = Math.Clamp(bottom - bottom % snap - newY, minH, Math.Min(maxH, viewportHeight - newY));
            }
            else if ((edges & UiElement.ResizeEdgeTop) != 0)
            {
                var bottomEdge = resizeStartY + resizeStartH;
                var top = resizeStartY + dy;
                newH = Math.Clamp(bottomEdge - (top - top % snap), minH, Math.Min(maxH, bottomEdge));
                newY = bottomEdge - newH;
            }

            RememberDatPlacement(panel);
            panel.LeftEdge = 1;
            panel.RightEdge = 0;
            panel.TopEdge = 1;
            panel.BottomEdge = 0;
            panel.AuthoredX = Math.Clamp(newX, 0, Math.Max(0, viewportWidth - newW));
            panel.AuthoredY = Math.Clamp(newY, 0, Math.Max(0, viewportHeight - newH));
            panel.ResizeAuthored(newW, newH);
            resizedThisGesture = true;
            return true;
        }

        /// <summary>
        /// Lets go of the resize bar, if one is held; <paramref name="resized"/> says whether the window changed.
        /// </summary>
        public bool TryEndResize(out bool resized)
        {
            resized = resizedThisGesture;
            if (resizingHandle == null)
                return false;

            if (resizingHandle.HasState(UiElement.StateNormal))
                resizingHandle.SetState(UiElement.StateNormal);
            resizingHandle = null;
            resizingPanel = null;
            resizedThisGesture = false;
            return true;
        }

        /// <summary>
        /// Puts a window at a saved rectangle, within its size limits and the screen.
        /// </summary>
        public void Place(UiElement panel, int x, int y, int width, int height, int viewportWidth, int viewportHeight)
        {
            RememberDatPlacement(panel);
            if (width > 0 && height > 0)
            {
                var clampedW = panel.MinWidth > 0 ? Math.Max(panel.MinWidth, width) : width;
                var clampedH = panel.MinHeight > 0 ? Math.Max(panel.MinHeight, height) : height;
                if (panel.MaxWidth > 0)
                    clampedW = Math.Min(panel.MaxWidth, clampedW);
                if (panel.MaxHeight > 0)
                    clampedH = Math.Min(panel.MaxHeight, clampedH);
                panel.ResizeAuthored(clampedW, clampedH);
            }

            var maxX = Math.Max(0, viewportWidth - Math.Max(1, panel.AuthoredWidth));
            var maxY = Math.Max(0, viewportHeight - Math.Max(1, panel.AuthoredHeight));
            panel.LeftEdge = 1;
            panel.TopEdge = 1;
            panel.RightEdge = 0;
            panel.BottomEdge = 0;
            panel.AuthoredX = Math.Clamp(x, 0, maxX);
            panel.AuthoredY = Math.Clamp(y, 0, maxY);
        }

        public void RestoreDatPlacements()
        {
            foreach (var (panel, dat) in datPlacements)
            {
                panel.ResizeAuthored(dat.Width, dat.Height);
                panel.AuthoredX = dat.X;
                panel.AuthoredY = dat.Y;
                (panel.LeftEdge, panel.TopEdge, panel.RightEdge, panel.BottomEdge) = (dat.Left, dat.Top, dat.Right, dat.Bottom);
            }

            datPlacements.Clear();
        }

        private void RememberDatPlacement(UiElement panel) =>
            datPlacements.TryAdd(panel, (panel.AuthoredX, panel.AuthoredY, panel.AuthoredWidth, panel.AuthoredHeight,
                panel.LeftEdge, panel.TopEdge, panel.RightEdge, panel.BottomEdge));
    }
}
