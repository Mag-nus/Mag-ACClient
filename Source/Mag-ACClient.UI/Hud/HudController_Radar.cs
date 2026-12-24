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
        private const uint RadarRootId = 0x100006D3u;
        private const uint RadarDiscId = 0x1000003Fu;
        private const uint RadarRadiusPropertyId = 0x1000002Du;
        private const uint RadarCoordsId = 0x1000003Eu;
        private const uint RadarNorthId = 0x10000040u;
        private const uint RadarEastId = 0x10000041u;
        private const uint RadarSouthId = 0x10000042u;
        private const uint RadarWestId = 0x10000043u;
        private const uint RadarLockBtnId = 0x10000619u;
        private const uint RadarLockStateLocked = 0x10000063u;
        private const uint RadarLockStateUnlocked = 0x10000064u;
        private const uint RadarDragId = 0x100006A3u;

        private readonly List<RadarBlip> radarBlips = new List<RadarBlip>();

        private readonly List<(int ScreenX, int ScreenY, uint ObjectId, string Name)> visibleRadarBlips = new List<(int, int, uint, string)>();

        private UiElement radarPanel;
        private UiElement radarDiscEl;
        private UiElement radarCoords;
        private UiElement radarLockBtn;
        private UiElement radarNorthEl;
        private UiElement radarEastEl;
        private UiElement radarSouthEl;
        private UiElement radarWestEl;
        private float radarCompassRadius = 54.5f;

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
            if (radarCoords != null)
                radarCoords.Visible = !RadarIndoor && ShowRadarCoords;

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
            var cx = radarDiscEl != null ? radarDiscEl.AuthoredX + radarDiscEl.AuthoredWidth * 0.5f : 60f;
            var cy = radarDiscEl != null ? radarDiscEl.AuthoredY + radarDiscEl.AuthoredHeight * 0.5f : 60f;
            token.LeftEdge = 1;
            token.TopEdge = 1;
            token.RightEdge = 0;
            token.BottomEdge = 0;
            token.AuthoredX = (int)MathF.Round(cx + MathF.Sin(relRad) * radarCompassRadius - token.AuthoredWidth * 0.5f);
            token.AuthoredY = (int)MathF.Round(cy - MathF.Cos(relRad) * radarCompassRadius - token.AuthoredHeight * 0.5f);
        }

        private void DrawRadarBlips(UiElement el, UiDrawList list, UiRect clip)
        {
            visibleRadarBlips.Clear();
            var disc = radarDiscEl.Bounds;
            var cx = disc.X + disc.Width / 2;
            var cy = disc.Y + disc.Height / 2;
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
            // Radar 0x21000074 (120x140, top-right).
            if (radar != null)
            {
                radarPanel = radar;
                PlaceAsInMainHud(radar, 0x100006D2u);
                radar.LeftEdge = 2;
                radar.TopEdge = 1;
                radar.RightEdge = 1;
                radar.BottomEdge = 0;
                radar.ZLevel = 10;
                radar.Draggable = true;
                radar.ApplyFloatyLockState(LockUi);

                if (LockUi)
                    HideById(radar, RadarDragId);
                radarLockBtn = radar.FindById(RadarLockBtnId);
                if (radarLockBtn != null)
                {
                    radarLockBtn.SetState(LockUi ? RadarLockStateLocked : RadarLockStateUnlocked);
                    radarLockBtn.Clicked = _ => SetLockUi(!LockUi);
                }
                radarDiscEl = radar.FindById(RadarDiscId);
                // retail: gmRadarUI::DrawChildren draws the blips over the radar's own elements
                if (radarDiscEl != null)
                    radar.PostCustomDraw = DrawRadarBlips;
                radarCoords = radar.FindById(RadarCoordsId);
                radarNorthEl = radar.FindById(RadarNorthId);
                radarEastEl = radar.FindById(RadarEastId);
                radarSouthEl = radar.FindById(RadarSouthId);
                radarWestEl = radar.FindById(RadarWestId);
                if (radarNorthEl != null)
                {
                    var discCx = radarDiscEl != null ? radarDiscEl.AuthoredX + radarDiscEl.AuthoredWidth * 0.5f : 60f;
                    var discCy = radarDiscEl != null ? radarDiscEl.AuthoredY + radarDiscEl.AuthoredHeight * 0.5f : 60f;
                    var dx = (radarNorthEl.AuthoredX + radarNorthEl.AuthoredWidth * 0.5f) - discCx;
                    var dy = (radarNorthEl.AuthoredY + radarNorthEl.AuthoredHeight * 0.5f) - discCy;
                    var r = MathF.Sqrt(dx * dx + dy * dy);
                    if (r > 10f)
                        radarCompassRadius = r;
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
