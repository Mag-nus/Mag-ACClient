using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading;

using Silk.NET.Input;

using ACE.Entity;

using Mag_ACClient.Core;
using Mag_ACClient.Render;
using Mag_ACClient.UI;

namespace Mag_ACClient
{
    /// <summary>
    /// Loopback newline-delimited JSON RPC bridge (<c>--live-bridge &lt;port&gt;</c>) allowing external scripts to inspect UI trees,
    /// camera/sky/lighting state, capture client-area screenshots, and dispatch input identically to the retail comparison harness.
    /// </summary>
    public sealed class LiveBridgeServer : IDisposable
    {
        private sealed class PendingCommand
        {
            public string RawLine { get; init; }
            public ManualResetEventSlim Done { get; } = new ManualResetEventSlim(false);
            public string Response { get; set; }
            // For a command that takes several frames: called each frame until it gives the response.
            public Func<GameWindowContext, object> Poll { get; set; }
        }

        private readonly int port;
        private readonly Func<string> getPhaseName;
        private readonly Func<LiveSessionController> getLive;
        private readonly ConcurrentQueue<PendingCommand> pending = new ConcurrentQueue<PendingCommand>();
        private readonly Dictionary<uint, UiFont> dumpFontCache = new Dictionary<uint, UiFont>();
        private TcpListener listener;
        private Thread acceptThread;
        private volatile bool running;
        private PendingCommand activeCommand;

        public LiveBridgeServer(int port, Func<string> getPhaseName = null, Func<LiveSessionController> getLive = null)
        {
            this.getLive = getLive;
            this.port = port;
            this.getPhaseName = getPhaseName ?? (() => "Offline");
        }

        public void Start()
        {
            if (running || port <= 0)
                return;

            listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            running = true;
            acceptThread = new Thread(AcceptLoop)
            {
                IsBackground = true,
                Name = "Mag-ACClient.LiveBridge"
            };
            acceptThread.Start();
            Console.WriteLine($"LiveBridge listening on 127.0.0.1:{port}");
        }

        public void Update(GameWindowContext ctx)
        {
            if (!running || ctx == null)
                return;

            if (activeCommand != null)
            {
                var result = activeCommand.Poll(ctx);
                if (result == null)
                    return;

                activeCommand.Response = JsonSerializer.Serialize(result);
                activeCommand.Done.Set();
                activeCommand = null;
                return;
            }

            var budget = 8;
            while (budget-- > 0 && pending.TryDequeue(out var cmd))
            {
                var asyncPending = ExecuteOnMainThread(cmd, ctx);
                if (asyncPending)
                {
                    activeCommand = cmd;
                    return;
                }

                cmd.Done.Set();
            }
        }

        public void Dispose()
        {
            running = false;
            try
            {
                listener?.Stop();
            }
            catch
            {
            }

            if (activeCommand != null)
            {
                activeCommand.Response ??= ErrorJson("bridge closed");
                activeCommand.Done.Set();
                activeCommand = null;
            }

            while (pending.TryDequeue(out var cmd))
            {
                cmd.Response = ErrorJson("bridge closed");
                cmd.Done.Set();
            }
        }

        private void AcceptLoop()
        {
            while (running)
            {
                TcpClient client;
                try
                {
                    client = listener.AcceptTcpClient();
                }
                catch
                {
                    if (!running)
                        break;
                    Thread.Sleep(50);
                    continue;
                }

                var worker = new Thread(HandleClient) { IsBackground = true };
                worker.Start(client);
            }
        }

        private void HandleClient(object state)
        {
            using var client = (TcpClient)state;
            client.NoDelay = true;
            try
            {
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream, new UTF8Encoding(false));
                using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
                string line;
                while (running && (line = reader.ReadLine()) != null)
                {
                    line = line.Trim();
                    if (line.Length == 0)
                        continue;

                    var cmd = new PendingCommand { RawLine = line };
                    pending.Enqueue(cmd);
                    if (!cmd.Done.Wait(15000))
                        writer.WriteLine(ErrorJson("command timed out"));
                    else
                        writer.WriteLine((cmd.Response ?? ErrorJson("empty response")).Replace("\r", string.Empty).Replace("\n", " "));
                }
            }
            catch
            {
            }
        }

        private bool ExecuteOnMainThread(PendingCommand cmd, GameWindowContext ctx)
        {
            try
            {
                using var doc = JsonDocument.Parse(cmd.RawLine);
                var root = doc.RootElement;
                var name = root.TryGetProperty("cmd", out var cmdProp) ? (cmdProp.GetString() ?? string.Empty).ToLowerInvariant() : string.Empty;
                switch (name)
                {
                    case "ping":
                    {
                        var (w, h) = ctx.ViewportSize;
                        var phase = getPhaseName();
                        cmd.Response = JsonSerializer.Serialize(new
                        {
                            ok = true,
                            client = "mag",
                            phase,
                            inWorld = phase == "InWorld",
                            width = w,
                            height = h,
                            frame = ctx.RenderFrameCount,
                            portal = ctx.InPortalSpace,
                            pendingLoad = ctx.HasPendingWorldLoad
                        });
                        return false;
                    }

                    case "screenshot":
                    {
                        var path = GetString(root, "path");
                        if (string.IsNullOrWhiteSpace(path))
                        {
                            cmd.Response = ErrorJson("missing path");
                            return false;
                        }
                        var dir = Path.GetDirectoryName(path);
                        if (!string.IsNullOrEmpty(dir))
                            Directory.CreateDirectory(dir);
                        ctx.RequestScreenshot(path);
                        cmd.Poll = window =>
                        {
                            if (window.HasPendingScreenshot)
                                return null;
                            var (w, h) = window.ViewportSize;
                            return new { ok = true, path, width = w, height = h };
                        };
                        return true;
                    }

                    case "dump_ui":
                    {
                        var visibleOnly = GetBool(root, "visibleOnly", true);
                        var uiObj = BuildUiDump(ctx, visibleOnly);
                        var path = GetString(root, "path");
                        if (!string.IsNullOrWhiteSpace(path))
                        {
                            var dir = Path.GetDirectoryName(path);
                            if (!string.IsNullOrEmpty(dir))
                                Directory.CreateDirectory(dir);
                            File.WriteAllText(path, JsonSerializer.Serialize(uiObj, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
                            cmd.Response = JsonSerializer.Serialize(new { ok = true, path });
                            return false;
                        }
                        cmd.Response = JsonSerializer.Serialize(new { ok = true, ui = uiObj });
                        return false;
                    }

                    case "dump_state":
                    {
                        cmd.Response = JsonSerializer.Serialize(BuildStateDump(ctx));
                        return false;
                    }

                    case "chat_log":
                    {
                        if (ctx.ActiveScreen is not HudController hud)
                        {
                            cmd.Response = ErrorJson("not in the world");
                            return false;
                        }
                        var count = GetInt(root, "count", 20);
                        cmd.Response = JsonSerializer.Serialize(new
                        {
                            ok = true,
                            windows = hud.Chat.Tabs.Select(tab => new
                            {
                                name = tab.Name,
                                lines = tab.Lines.TakeLast(count).Select(line => new { text = line.Text, type = line.Type.ToString(), color = $"{line.Color.R:X2}{line.Color.G:X2}{line.Color.B:X2}" })
                            })
                        });
                        return false;
                    }

                    case "click_xy":
                    {
                        var x = GetInt(root, "x", 0);
                        var y = GetInt(root, "y", 0);
                        var right = string.Equals(GetString(root, "button"), "right", StringComparison.OrdinalIgnoreCase);
                        var dbl = GetBool(root, "double", false);
                        DispatchClick(ctx, x, y, right, dbl);
                        cmd.Response = JsonSerializer.Serialize(new { ok = true, x, y });
                        return false;
                    }

                    case "click_id":
                    {
                        var idStr = GetString(root, "id");
                        if (!UiAutomation.TryParseElementId(idStr, out var id))
                        {
                            cmd.Response = ErrorJson("invalid element id");
                            return false;
                        }
                        var el = ctx.ActiveScreen?.FindElement(id);
                        if (el == null || el.Bounds.Width <= 0 || el.Bounds.Height <= 0)
                        {
                            cmd.Response = ErrorJson($"element 0x{id:X8} not found");
                            return false;
                        }
                        var cx = el.Bounds.X + el.Bounds.Width / 2 + GetInt(root, "dx", 0);
                        var cy = el.Bounds.Y + el.Bounds.Height / 2 + GetInt(root, "dy", 0);
                        var right = string.Equals(GetString(root, "button"), "right", StringComparison.OrdinalIgnoreCase);
                        var dbl = GetBool(root, "double", false);
                        DispatchClick(ctx, cx, cy, right, dbl);
                        cmd.Response = JsonSerializer.Serialize(new { ok = true, id = $"{id:X8}", x = cx, y = cy, w = el.Bounds.Width, h = el.Bounds.Height });
                        return false;
                    }

                    case "hover_xy":
                    {
                        var x = GetInt(root, "x", 0);
                        var y = GetInt(root, "y", 0);
                        ctx.ActiveScreen?.HandleMouseMove(x, y);
                        cmd.Response = JsonSerializer.Serialize(new { ok = true, x, y });
                        return false;
                    }

                    case "hover_id":
                    {
                        var idStr = GetString(root, "id");
                        if (!UiAutomation.TryParseElementId(idStr, out var id))
                        {
                            cmd.Response = ErrorJson("invalid element id");
                            return false;
                        }
                        var el = ctx.ActiveScreen?.FindElement(id);
                        if (el == null || el.Bounds.Width <= 0 || el.Bounds.Height <= 0)
                        {
                            cmd.Response = ErrorJson($"element 0x{id:X8} not found");
                            return false;
                        }
                        var cx = el.Bounds.X + el.Bounds.Width / 2 + GetInt(root, "dx", 0);
                        var cy = el.Bounds.Y + el.Bounds.Height / 2 + GetInt(root, "dy", 0);
                        ctx.ActiveScreen?.HandleMouseMove(cx, cy);
                        cmd.Response = JsonSerializer.Serialize(new { ok = true, id = $"{id:X8}", x = cx, y = cy, w = el.Bounds.Width, h = el.Bounds.Height });
                        return false;
                    }

                    case "hittest":
                    {
                        var x = GetInt(root, "x", 0);
                        var y = GetInt(root, "y", 0);
                        var hit = ctx.ActiveScreen?.RootElement?.HitTest(x, y);
                        cmd.Response = JsonSerializer.Serialize(new { ok = true, x, y, id = hit != null ? $"{hit.ElementId:X8}" : "00000000" });
                        return false;
                    }

                    case "key":
                    {
                        var key = GetString(root, "key");
                        if (string.IsNullOrEmpty(key) || !ctx.DispatchSpecialKey(key))
                            cmd.Response = ErrorJson($"unknown key '{key}'");
                        else
                            cmd.Response = JsonSerializer.Serialize(new { ok = true, key });
                        return false;
                    }

                    case "key_down":
                    case "key_up":
                    {
                        var key = GetString(root, "key");
                        if (string.IsNullOrEmpty(key) || !ctx.SetAutomationKey(key, name == "key_down"))
                            cmd.Response = ErrorJson($"unknown key '{key}'");
                        else
                            cmd.Response = JsonSerializer.Serialize(new { ok = true, key });
                        return false;
                    }

                    case "mouse_move":
                    case "mouse_down":
                    case "mouse_up":
                    {
                        var x = GetInt(root, "x", 0);
                        var y = GetInt(root, "y", 0);
                        ctx.MoveAutomationMouse(x, y);
                        if (name != "mouse_move")
                        {
                            var button = string.Equals(GetString(root, "button"), "right", StringComparison.OrdinalIgnoreCase) ? MouseButton.Right : MouseButton.Left;
                            ctx.SetAutomationButton(button, name == "mouse_down");
                        }
                        cmd.Response = JsonSerializer.Serialize(new { ok = true, x, y });
                        return false;
                    }

                    case "mouse_wheel":
                    {
                        var x = GetInt(root, "x", 0);
                        var y = GetInt(root, "y", 0);
                        var notches = GetInt(root, "notches", 0);
                        ctx.MoveAutomationMouse(x, y);
                        ctx.TurnAutomationWheel(notches);
                        cmd.Response = JsonSerializer.Serialize(new { ok = true, x, y, notches });
                        return false;
                    }

                    case "text":
                    {
                        var text = GetString(root, "text") ?? string.Empty;
                        var screen = ctx.ActiveScreen;
                        for (var i = 0; i < text.Length; i++)
                            screen?.HandleChar(text[i]);
                        cmd.Response = JsonSerializer.Serialize(new { ok = true, length = text.Length });
                        return false;
                    }

                    case "chat":
                    {
                        var text = GetString(root, "text");
                        if (string.IsNullOrEmpty(text))
                        {
                            cmd.Response = ErrorJson("missing chat text");
                            return false;
                        }
                        ctx.DispatchSpecialKey("Enter");
                        var screen = ctx.ActiveScreen;
                        for (var i = 0; i < text.Length; i++)
                            screen?.HandleChar(text[i]);
                        ctx.DispatchSpecialKey("Enter");
                        cmd.Response = JsonSerializer.Serialize(new { ok = true });
                        return false;
                    }

                    case "ui_hide":
                    {
                        var hidden = GetBool(root, "hidden", true);
                        ctx.UiHidden = hidden;
                        cmd.Response = JsonSerializer.Serialize(new { ok = true, hidden });
                        return false;
                    }

                    case "wait_frames":
                    {
                        var count = Math.Clamp(GetInt(root, "count", 3), 1, 120);
                        var until = ctx.RenderFrameCount + count;
                        cmd.Poll = window => window.RenderFrameCount < until ? null : new { ok = true, frame = window.RenderFrameCount };
                        return true;
                    }

                    case "turn":
                    {
                        // Positive is clockwise, to the right.
                        var degrees = GetFloat(root, "degrees", 0);
                        var sign = MathF.Sign(degrees);
                        return Drive(cmd, ctx, sign < 0 ? "A" : "D", Math.Abs(degrees),
                            (from, to) => sign * Math.IEEERemainder(WorldGeometry.GetHeading(to) - WorldGeometry.GetHeading(from), 360), coastSeconds: 0.03);
                    }

                    case "move":
                    {
                        // Negative goes backwards. The character slides on after its key is let go, so that is done early.
                        var metres = GetFloat(root, "metres", 0);
                        return Drive(cmd, ctx, metres < 0 ? "S" : "W", Math.Abs(metres), (from, to) => from.Distance(to), coastSeconds: 0.15);
                    }

                    case "nearby":
                    {
                        var nearby = getLive?.Invoke()?.DescribeNearby(ctx, GetFloat(root, "radius", 30), GetString(root, "filter"), GetFloat(root, "lift", 0.5f));
                        cmd.Response = nearby == null ? ErrorJson("not in the world") : JsonSerializer.Serialize(new { ok = true, objects = nearby });
                        return false;
                    }

                    case "close":
                    {
                        ctx.Close();
                        cmd.Response = JsonSerializer.Serialize(new { ok = true });
                        return false;
                    }

                    default:
                        cmd.Response = ErrorJson($"unknown command: {name}");
                        return false;
                }
            }
            catch (Exception ex)
            {
                cmd.Response = ErrorJson(ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Holds a movement key until the character has gone as far as asked, stops getting on, or has taken too long,
        /// and answers once the character has come to rest.
        /// </summary>
        private bool Drive(PendingCommand cmd, GameWindowContext ctx, string key, double goal, Func<WorldPosition, WorldPosition, double> progress,
            double coastSeconds = 0)
        {
            if (getLive?.Invoke()?.BodyPlace is not WorldPosition last)
            {
                cmd.Response = ErrorJson("not in the world");
                return false;
            }

            string stopped = null;
            var done = 0.0;
            var furthest = 0.0;
            var start = ctx.ElapsedSeconds;
            // Under the time a client is kept waiting for its answer.
            var deadline = ctx.ElapsedSeconds + 12;
            var stalled = ctx.ElapsedSeconds + 1;
            ctx.SetAutomationKey(key, true);

            cmd.Poll = window =>
            {
                var live = getLive();
                var place = window.InPortalSpace ? null : live?.BodyPlace;
                if (place is WorldPosition at)
                {
                    done += progress(last, at);
                    last = at;
                }

                if (done > furthest + 0.05)
                {
                    furthest = done;
                    stalled = window.ElapsedSeconds + (stopped == null ? 1 : 0.25);
                }

                if (stopped == null)
                {
                    var coast = done / (window.ElapsedSeconds - start) * coastSeconds;
                    stopped = done + coast >= goal ? "done" : place == null ? "left" : window.ElapsedSeconds >= stalled ? "blocked"
                        : window.ElapsedSeconds >= deadline ? "timeout" : null;
                    if (stopped != null)
                    {
                        window.SetAutomationKey(key, false);
                        stalled = window.ElapsedSeconds + 0.25;
                    }
                    return null;
                }

                if (place != null && window.ElapsedSeconds < stalled && window.ElapsedSeconds < deadline + 1)
                    return null;

                return new { ok = true, stopped, done = Math.Round(done, 2), game = live?.DescribeGame() };
            };
            return true;
        }

        private static void DispatchClick(GameWindowContext ctx, int x, int y, bool right, bool dbl)
        {
            var screen = ctx.ActiveScreen;
            if (screen == null)
                return;

            screen.HandleMouseMove(x, y);
            if (right)
            {
                ctx.DispatchRightClick(x, y);
                return;
            }

            screen.HandleMouseDown(x, y);
            screen.HandleMouseUp();
            if (dbl)
            {
                screen.HandleMouseDown(x, y);
                screen.HandleMouseUp();
            }
        }

        private object BuildUiDump(GameWindowContext ctx, bool visibleOnly)
        {
            var (w, h) = ctx.ViewportSize;
            var elements = new List<object>();
            var root = ctx.ActiveScreen?.RootElement;
            if (root != null)
                CollectElements(root, parentVisible: true, visibleOnly, elements);

            return new
            {
                clientWidth = w,
                clientHeight = h,
                phase = getPhaseName(),
                liveCount = elements.Count,
                elements
            };
        }

        private UiFont GetDumpFont(uint fontId)
        {
            if (fontId == 0)
                return null;
            if (dumpFontCache.TryGetValue(fontId, out var cached))
                return cached;

            var loaded = UiFont.LoadFromDat(fontId, _ => (256, 256));
            dumpFontCache[fontId] = loaded;
            return loaded;
        }

        private void CollectElements(UiElement el, bool parentVisible, bool visibleOnly, List<object> output)
        {
            var effectiveVisible = parentVisible && el.Visible;
            if (!visibleOnly || effectiveVisible)
            {
                var c = el.TextColor;
                var argb = ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
                var oc = el.TextOutlineColor ?? UiColor.Black;
                var outlineArgb = ((uint)oc.A << 24) | ((uint)oc.R << 16) | ((uint)oc.G << 8) | oc.B;
                var parentId = el.Parent != null ? el.Parent.ElementId : 0u;
                var blitMode = el.ImageDrawMode == 2u ? 1 : (el.ImageDrawMode == 3u ? 2 : 0);
                var mt = Math.Min(Math.Max(0, el.MarginTop), Math.Max(0, el.Bounds.Height));
                var mb = Math.Min(Math.Max(0, el.MarginBottom), Math.Max(0, el.Bounds.Height - mt));
                var ml = Math.Min(Math.Max(0, el.MarginLeft), Math.Max(0, el.Bounds.Width));
                var mr = Math.Min(Math.Max(0, el.MarginRight), Math.Max(0, el.Bounds.Width - ml));

                object[] linesObj = null;
                int? scrollableH = null;
                if (el.Type == 12u || !string.IsNullOrEmpty(el.Text))
                {
                    var font = GetDumpFont(el.FontId);
                    if (font != null && !string.IsNullOrEmpty(el.Text))
                    {
                        var availW = Math.Max(0, el.Bounds.Width - ml - mr);
                        var metrics = font.ComputeLineMetrics(el.Text, availW, el.TextOneLine);
                        linesObj = new object[metrics.Count];
                        var totalH = 0;
                        for (var i = 0; i < metrics.Count; i++)
                        {
                            linesObj[i] = new { idx = metrics[i].StartIndex, w = metrics[i].Width, h = metrics[i].Height };
                            totalH += metrics[i].Height;
                        }
                        scrollableH = totalH + mt + mb;
                    }
                    else
                    {
                        linesObj = Array.Empty<object>();
                        scrollableH = mt + mb;
                    }
                }

                output.Add(new
                {
                    id = $"{el.ElementId:X8}",
                    parentId = $"{parentId:X8}",
                    type = el.Type,
                    state = $"{el.StateId:X8}",
                    zLevel = el.ZLevel,
                    ownVisible = el.Visible,
                    visible = effectiveVisible,
                    x = el.Bounds.X,
                    y = el.Bounds.Y,
                    w = el.Bounds.Width,
                    h = el.Bounds.Height,
                    imageDid = $"{el.ImageTextureId:X8}",
                    blitMode,
                    alpha = MathF.Round(el.Alpha, 3),
                    drawAfterChildren = el.DrawAfterChildren,
                    tilingOffset = new[] { el.TilingOffsetX, el.TilingOffsetY },
                    maskDid = el.AlphaMaskTextureId != 0 ? $"{el.AlphaMaskTextureId:X8}" : null,
                    text = el.Text,
                    fontId = $"{el.FontId:X8}",
                    textColor = $"{argb:X8}",
                    hJust = el.HorizontalJustification,
                    vJust = el.VerticalJustification,
                    outlineEnabled = el.TextOutlineEnabled,
                    outlineColor = $"{outlineArgb:X8}",
                    oneLine = el.TextOneLine,
                    margins = new[] { ml, mr, mt, mb },
                    scrollX = 0,
                    scrollY = el.TextScroll.Offset,
                    scrollableH,
                    lines = linesObj
                });
            }

            for (var i = 0; i < el.Children.Count; i++)
                CollectElements(el.Children[i], effectiveVisible, visibleOnly, output);
        }

        private object BuildStateDump(GameWindowContext ctx)
        {
            var (w, h) = ctx.ViewportSize;
            var cell = ctx.CameraCell;
            var bx = (int)(cell >> 24);
            var by = (int)((cell >> 16) & 0xFF);
            var pos = ctx.CameraPosition;
            var local = new Vector3(pos.X - bx * 192f, pos.Y - by * 192f, pos.Z);
            var q = ctx.CameraOrientation;
            var sky = ctx.CurrentSky;
            var phase = getPhaseName();

            return new
            {
                ok = true,
                client = "mag",
                phase,
                inWorld = phase == "InWorld",
                game = getLive?.Invoke()?.DescribeGame(),
                camera = new
                {
                    cell = $"{cell:X8}",
                    quaternionWXYZ = new[] { q.W, q.X, q.Y, q.Z },
                    origin = new[] { local.X, local.Y, local.Z },
                    worldPosition = new[] { pos.X, pos.Y, pos.Z },
                    fovDeg = ctx.FieldOfViewDegrees,
                    dayGroup = ctx.SkyGroup ?? -1,
                    timeOfDay = ctx.SkyTime,
                    lighting = new
                    {
                        ambientLevel = sky.AmbientLevel,
                        ambientColor = ColorVecToHex(sky.AmbientColor),
                        sunVector = new[] { sky.SunVector.X, sky.SunVector.Y, sky.SunVector.Z },
                        sunColor = ColorVecToHex(sky.SunColor)
                    },
                    fog = new
                    {
                        enabled = sky.FogEnabled,
                        color = new[] { sky.FogColor.X, sky.FogColor.Y, sky.FogColor.Z, 1f },
                        start = sky.FogStart,
                        end = sky.FogEnd
                    },
                    clientWidth = w,
                    clientHeight = h
                }
            };
        }

        private static string GetString(JsonElement obj, string prop) =>
            obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

        private static int GetInt(JsonElement obj, string prop, int fallback)
        {
            if (!obj.TryGetProperty(prop, out var el))
                return fallback;
            if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var n))
                return n;
            if (el.ValueKind == JsonValueKind.String && int.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                return parsed;
            return fallback;
        }

        private static float GetFloat(JsonElement obj, string prop, float fallback) =>
            obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetSingle(out var n) ? n : fallback;

        private static bool GetBool(JsonElement obj, string prop, bool fallback)
        {
            if (!obj.TryGetProperty(prop, out var el))
                return fallback;
            if (el.ValueKind == JsonValueKind.True)
                return true;
            if (el.ValueKind == JsonValueKind.False)
                return false;
            return fallback;
        }

        private static string ColorVecToHex(Vector3 rgb)
        {
            var r = (uint)Math.Clamp((int)MathF.Round(rgb.X * 255f), 0, 255);
            var g = (uint)Math.Clamp((int)MathF.Round(rgb.Y * 255f), 0, 255);
            var b = (uint)Math.Clamp((int)MathF.Round(rgb.Z * 255f), 0, 255);
            return $"{(0xFF000000u | (r << 16) | (g << 8) | b):X8}";
        }

        private static string ErrorJson(string error) =>
            JsonSerializer.Serialize(new { ok = false, error = error ?? "error" });
    }
}
