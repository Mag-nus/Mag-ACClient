using System;
using System.Collections.Generic;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using Mag_ACClient.Assets;
using Mag_ACClient.Mods;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        private const uint RadarRootId = 0x100006D2u;
        private const uint RadarDiscId = 0x1000003Fu;
        private const uint RadarRadiusPropertyId = 0x1000002Du;
        // retail: gmRadarUI::PostInit, the layout names each part
        private const uint RadarNorthAttribute = 0x10000031u;
        private const uint RadarSouthAttribute = 0x10000032u;
        private const uint RadarEastAttribute = 0x10000033u;
        private const uint RadarWestAttribute = 0x10000034u;
        private const uint RadarCoordsContainerAttribute = 0x10000035u;
        private const uint RadarCoordsAttribute = 0x10000036u;
        private const uint RadarCoordsXAttribute = 0x10000037u;
        private const uint RadarCoordsYAttribute = 0x10000038u;
        private const uint RadarCenterXProperty = 0x1000002Fu;
        private const uint RadarCenterYProperty = 0x10000030u;
        private const uint RadarLockBtnId = 0x10000619u;
        private const uint RadarLockStateLocked = 0x10000063u;
        private const uint RadarLockStateUnlocked = 0x10000064u;
        private const uint RadarDragId = 0x100006A3u;

        private readonly List<RadarBlip> radarBlips = new List<RadarBlip>();

        private readonly List<(int ScreenX, int ScreenY, uint ObjectId, string Name)> visibleRadarBlips = new List<(int, int, uint, string)>();

        private UiElement radarPanel;
        private UiElement radarDiscEl;
        private UiElement radarCoords;
        private UiElement radarCoordsContainer;
        private UiElement radarCoordsX;
        private UiElement radarCoordsY;
        private UiElement radarLockBtn;
        private UiElement radarNorthEl;
        private UiElement radarEastEl;
        private UiElement radarSouthEl;
        private UiElement radarWestEl;
        // within the radar's panel, which the blips and compass letters go round
        private float radarCenterX = 60f;
        private float radarCenterY = 60f;
        private readonly Dictionary<UiElement, float> radarTokenRadii = new Dictionary<UiElement, float>();

        public float RadarRangeMeters { get; set; } = 75f;
        public bool RadarIndoor { get; set; }
        public bool RadarBlank { get; set; }
        public bool ShowRadarCoords { get; set; } = true;

        public void SetRadarBlips(IEnumerable<RadarBlip> blips)
        {
            radarBlips.Clear();
            if (blips is IReadOnlyList<RadarBlip> list)
                for (var i = 0; i < list.Count; i++)
                    radarBlips.Add(list[i]);
            else if (blips != null)
                radarBlips.AddRange(blips);
        }

        private bool TryFindRadarBlipAt(int x, int y, out uint objectId, out string name)
        {
            objectId = 0;
            name = null;
            // retail: gmRadarUI::DrawObjects finds the blip under the mouse anywhere on the radar; its buttons keep their clicks
            var hit = root.HitTest(x, y);
            if (radarPanel == null || hit == null || hit == radarLockBtn || hit.Type == UiElement.DragbarElementType
                || !UiAutomation.IsDescendantOrSelf(hit, radarPanel))
                return false;

            var bestDistSq = 37;
            for (var i = 0; i < visibleRadarBlips.Count; i++)
            {
                var b = visibleRadarBlips[i];
                var dx = x - b.ScreenX;
                var dy = y - b.ScreenY;
                var d2 = dx * dx + dy * dy;
                if (d2 < bestDistSq)
                {
                    bestDistSq = d2;
                    objectId = b.ObjectId;
                    name = b.Name;
                }
            }
            return objectId != 0;
        }

        private void SyncRadarOverlay()
        {
            var showCoords = !RadarIndoor && ShowRadarCoords;
            foreach (var element in new[] { radarCoordsContainer, radarCoords, radarCoordsX, radarCoordsY })
                if (element != null)
                    element.Visible = showCoords;

            if (radarNorthEl != null)
                PositionRadarCompassToken(radarNorthEl, 0f);
            if (radarEastEl != null)
                PositionRadarCompassToken(radarEastEl, 90f);
            if (radarSouthEl != null)
                PositionRadarCompassToken(radarSouthEl, 180f);
            if (radarWestEl != null)
                PositionRadarCompassToken(radarWestEl, 270f);
        }

        private void PositionRadarCompassToken(UiElement token, float cardinalAzimuthDeg)
        {
            var relRad = (cardinalAzimuthDeg - PlayerHeadingDegrees) * (MathF.PI / 180f);
            var radius = radarTokenRadii.GetValueOrDefault(token);
            token.LeftEdge = 1;
            token.TopEdge = 1;
            token.RightEdge = 0;
            token.BottomEdge = 0;
            token.AuthoredX = (int)MathF.Round(radarCenterX + MathF.Sin(relRad) * radius - token.AuthoredWidth * 0.5f);
            token.AuthoredY = (int)MathF.Round(radarCenterY - MathF.Cos(relRad) * radius - token.AuthoredHeight * 0.5f);
        }

        private void DrawRadarBlips(UiElement el, UiDrawList list, UiRect clip)
        {
            visibleRadarBlips.Clear();
            var disc = radarDiscEl.Bounds;
            var cx = radarPanel.Bounds.X + (int)radarCenterX;
            var cy = radarPanel.Bounds.Y + (int)radarCenterY;
            var range = MathF.Max(1f, RadarRangeMeters);
            // retail: gmRadarUI::PostInit
            var radius = (float)radarPanel.GameInteger(RadarRadiusPropertyId, Math.Min(disc.Width, disc.Height) / 2 - 10);
            var scale = radius / range;
            var maxDistSq = (range - 1f) * (range - 1f);

            for (var i = 0; i < radarBlips.Count; i++)
            {
                var blip = radarBlips[i];
                var distSq = blip.DeltaX * blip.DeltaX + blip.DeltaY * blip.DeltaY;
                if (distSq >= maxDistSq)
                    continue;

                var sx = (int)(cx + blip.DeltaX * scale);
                var sy = (int)(cy - blip.DeltaY * scale);
                if (blip.ObjectId != 0)
                    visibleRadarBlips.Add((sx, sy, blip.ObjectId, blip.Name ?? string.Empty));

                // A blank radar draws no blips, but they can still be pointed at.
                if (RadarBlank)
                    continue;

                var col = MathF.Abs(blip.DeltaZ) >= 5f
                    ? new UiColor((byte)(blip.Color.R * 65 / 100), (byte)(blip.Color.G * 65 / 100), (byte)(blip.Color.B * 65 / 100), blip.Color.A)
                    : blip.Color;

                switch (blip.Shape)
                {
                    case RadarBlipShape.Point:
                        list.AddSolid(new UiRect(sx, sy, 1, 1), col, clip);
                        break;
                    case RadarBlipShape.Hollow:
                        list.AddSolid(new UiRect(sx - 1, sy - 1, 3, 1), col, clip);
                        list.AddSolid(new UiRect(sx - 1, sy + 1, 3, 1), col, clip);
                        list.AddSolid(new UiRect(sx - 1, sy, 1, 1), col, clip);
                        list.AddSolid(new UiRect(sx + 1, sy, 1, 1), col, clip);
                        break;
                    case RadarBlipShape.X:
                        list.AddSolid(new UiRect(sx - 1, sy - 1, 1, 1), col, clip);
                        list.AddSolid(new UiRect(sx + 1, sy - 1, 1, 1), col, clip);
                        list.AddSolid(new UiRect(sx, sy, 1, 1), col, clip);
                        list.AddSolid(new UiRect(sx - 1, sy + 1, 1, 1), col, clip);
                        list.AddSolid(new UiRect(sx + 1, sy + 1, 1, 1), col, clip);
                        break;
                    case RadarBlipShape.Triangle:
                        list.AddSolid(new UiRect(sx, sy, 1, 1), col, clip);
                        list.AddSolid(new UiRect(sx - 1, sy + 1, 3, 1), col, clip);
                        break;
                    case RadarBlipShape.InvertedTriangle:
                        list.AddSolid(new UiRect(sx - 1, sy - 1, 3, 1), col, clip);
                        list.AddSolid(new UiRect(sx, sy, 1, 1), col, clip);
                        break;
                    default:
                        list.AddSolid(new UiRect(sx - 1, sy, 3, 1), col, clip);
                        list.AddSolid(new UiRect(sx, sy - 1, 1, 3), col, clip);
                        break;
                }

                if (blip.Selected)
                {
                    // Retail gmRadarUI draws a 7x7 open square (5px edges at +/-3) in the blip's own color.
                    list.AddSolid(new UiRect(sx - 2, sy - 3, 5, 1), col, clip);
                    list.AddSolid(new UiRect(sx - 2, sy + 3, 5, 1), col, clip);
                    list.AddSolid(new UiRect(sx - 3, sy - 2, 1, 5), col, clip);
                    list.AddSolid(new UiRect(sx + 3, sy - 2, 1, 5), col, clip);
                }
            }

            // Retail gmRadarUI::Draw always draws the player 5x5 bright-green '+' on top (even when RadarBlank is set).
            var playerGreen = new UiColor(0, 255, 0, 255);
            list.AddSolid(new UiRect(cx - 2, cy, 5, 1), playerGreen, clip);
            list.AddSolid(new UiRect(cx, cy - 2, 1, 5), playerGreen, clip);
        }

        public float PlayerHeadingDegrees { get; set; }

        private void MountRadar(UiElement radar)
        {
            if (radar != null)
            {
                radarPanel = radar;
                radar.Draggable = true;
                radar.ApplyFloatyLockState(LockUi);

                if (LockUi)
                    HideById(radar, RadarDragId);
                radarLockBtn = radar.FindById(RadarLockBtnId);
                if (radarLockBtn != null)
                {
                    SyncButtonState(radarLockBtn, LockUi ? RadarLockStateLocked : RadarLockStateUnlocked);
                    radarLockBtn.Clicked = _ => SetLockUi(!LockUi);
                }
                radarDiscEl = radar.FindById(RadarDiscId);
                // retail: gmRadarUI::DrawChildren draws the blips over the radar's own elements
                if (radarDiscEl != null)
                    radar.PostCustomDraw = DrawRadarBlips;
                radarCoordsContainer = radar.FindByGameAttribute(RadarCoordsContainerAttribute);
                radarCoords = radar.FindByGameAttribute(RadarCoordsAttribute);
                radarCoordsX = radar.FindByGameAttribute(RadarCoordsXAttribute);
                radarCoordsY = radar.FindByGameAttribute(RadarCoordsYAttribute);
                radarNorthEl = radar.FindByGameAttribute(RadarNorthAttribute);
                radarEastEl = radar.FindByGameAttribute(RadarEastAttribute);
                radarSouthEl = radar.FindByGameAttribute(RadarSouthAttribute);
                radarWestEl = radar.FindByGameAttribute(RadarWestAttribute);
                // retail: gmRadarUI::PostInit, the centre from the layout and each letter as far from it as it was authored
                radarCenterX = radar.GameInteger(RadarCenterXProperty, radarDiscEl != null ? radarDiscEl.AuthoredX + radarDiscEl.AuthoredWidth / 2 : 60);
                radarCenterY = radar.GameInteger(RadarCenterYProperty, radarDiscEl != null ? radarDiscEl.AuthoredY + radarDiscEl.AuthoredHeight / 2 : 60);
                foreach (var token in new[] { radarNorthEl, radarEastEl, radarSouthEl, radarWestEl })
                {
                    if (token == null)
                        continue;

                    var dx = token.AuthoredX + token.AuthoredWidth * 0.5f - radarCenterX;
                    var dy = token.AuthoredY + token.AuthoredHeight * 0.5f - radarCenterY;
                    radarTokenRadii[token] = MathF.Sqrt(dx * dx + dy * dy);
                }
                root.AddChild(radar);
            }
        }

        private bool HandleRadarMouseDown(int x, int y)
        {
            if (TryFindRadarBlipAt(x, y, out var radarHitId, out _))
            {
                BlurTextInputs();
                SelectWorldObjectRequested?.Invoke(radarHitId);
                return true;
            }
            return false;
        }
    }
}
