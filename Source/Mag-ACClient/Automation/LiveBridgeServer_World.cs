using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

using ACE.Entity;

using Mag_ACClient.Core;
using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Render;
using Mag_ACClient.UI;

namespace Mag_ACClient
{
    /// <summary>
    /// The bridge's commands about the world: moving, acting on objects, waiting for something to happen and reading the client's state.
    /// </summary>
    public sealed partial class LiveBridgeServer
    {
        // Commands that only look. Any other one can cause chat, so lines are counted anew before it.
        private static readonly HashSet<string> looking = new HashSet<string>
        {
            "ping", "screenshot", "dump_ui", "dump_state", "chat_log", "hittest", "wait_frames", "wait_for", "status", "nearby", "net_log", "pick", "script_status", "describe"
        };

        private List<string> chatMark = new List<string>();
        private ScriptOutput scriptOutput;

        private void MarkChat(string name, GameWindowContext ctx)
        {
            if (!looking.Contains(name))
                chatMark = ChatLines(ctx);
        }

        private static List<string> ChatLines(GameWindowContext ctx) =>
            ctx.ActiveScreen is HudController hud ? hud.Chat.Tabs.SelectMany(tab => tab.Lines).Select(line => line.Text).Concat(hud.NoticeHistory).ToList() : new List<string>();

        private bool ExecuteWorldCommand(string name, JsonElement root, PendingCommand cmd, GameWindowContext ctx)
        {
            var live = getLive?.Invoke();
            if (live == null)
            {
                cmd.Response = ErrorJson($"unknown or offline command: {name}");
                return false;
            }

            switch (name)
            {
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
                    if (!GetBool(root, "force", false) && getLive?.Invoke()?.PortalInTheWay(metres) is string portal)
                    {
                        cmd.Response = ErrorJson($"'{portal}' is in the way; pass force to go anyway");
                        return false;
                    }
                    return Drive(cmd, ctx, metres < 0 ? "S" : "W", Math.Abs(metres), (from, to) => from.Distance(to), coastSeconds: 0.15);
                }

                case "nearby":
                {
                    var nearby = getLive?.Invoke()?.DescribeNearby(ctx, GetFloat(root, "radius", 30), GetString(root, "filter"), GetFloat(root, "lift", 0.5f));
                    cmd.Response = nearby == null ? ErrorJson("not in the world") : JsonSerializer.Serialize(new { ok = true, objects = nearby });
                    return false;
                }

                case "select":
                case "use":
                case "examine":
                case "face":
                case "goto":
                {
                    var known = live.FindObject(GetString(root, "object"));
                    if (known == null)
                    {
                        cmd.Response = ErrorJson($"no object '{GetString(root, "object")}'");
                        return false;
                    }

                    var found = new { id = $"{known.Id:X8}", name = known.Name };
                    if (name == "face")
                        return Face(cmd, ctx, live, known.Id, found);

                    if (name == "goto")
                    {
                        var walk = live.GoTo(known.Id, Math.Max(0, GetFloat(root, "within", 2)), Math.Clamp(GetFloat(root, "timeout", 20), 1, 60));
                        cmd.Poll = _ => walk.Outcome is string outcome
                            ? new { ok = outcome == "Done", outcome, target = found, game = live.DescribeGame() }
                            : null;
                        return true;
                    }

                    cmd.Response = live.ActOnObject(name, known) ? JsonSerializer.Serialize(new { ok = true, target = found }) : ErrorJson("not in the world");
                    return false;
                }

                case "script":
                    return RunScript(cmd, ctx, live, root);

                case "script_status":
                case "script_stop":
                    if (name == "script_stop")
                        live.StopScript();
                    cmd.Response = JsonSerializer.Serialize(DescribeScript(live.CurrentScript));
                    return false;

                case "wait_for":
                    return WaitFor(cmd, ctx, root);

                case "status":
                {
                    var status = live.DescribeStatus();
                    cmd.Response = status == null ? ErrorJson("not in the world") : JsonSerializer.Serialize(status);
                    return false;
                }

                case "net_log":
                {
                    var messages = live.DescribeTraffic(Math.Clamp(GetInt(root, "count", 30), 1, 500), GetString(root, "filter"), GetString(root, "exclude"), GetInt(root, "after", 0));
                    cmd.Response = JsonSerializer.Serialize(new { ok = true, messages });
                    return false;
                }

                case "pick":
                {
                    var picked = live.DescribePick(ctx, GetInt(root, "x", 0), GetInt(root, "y", 0));
                    cmd.Response = picked == null ? ErrorJson("not in the world") : JsonSerializer.Serialize(picked);
                    return false;
                }

                default:
                    cmd.Response = ErrorJson($"unknown command: {name}");
                    return false;
            }
        }

        /// <summary>
        /// Runs a Lua script, given as a file's path or as code, and answers when it ends or the time is up.
        /// One that is still running then is stopped, unless the request says to keep it.
        /// </summary>
        private bool RunScript(PendingCommand cmd, GameWindowContext ctx, LiveSessionController live, JsonElement root)
        {
            var path = GetString(root, "path");
            if (path == null && GetString(root, "code") is string code)
            {
                path = Path.Combine(Path.GetTempPath(), $"mag-bridge-{Environment.ProcessId}.lua");
                File.WriteAllText(path, code);
            }

            var output = new ScriptOutput();
            var script = path == null ? null : live.StartScript(path, output);
            if (script == null)
            {
                cmd.Response = ErrorJson(path == null ? "script needs a path or code" : "not in the world");
                return false;
            }

            scriptOutput = output;
            var keep = GetBool(root, "keep", false);
            var deadline = ctx.ElapsedSeconds + Math.Clamp(GetFloat(root, "timeout", 30), 0, 60);
            cmd.Poll = window =>
            {
                if (!script.Completion.IsCompleted && window.ElapsedSeconds < deadline)
                    return null;

                if (!script.Completion.IsCompleted && !keep)
                    script.Stop();
                return DescribeScript(script);
            };
            return true;
        }

        private object DescribeScript(Script script) => new
        {
            ok = script != null && script.Status is ScriptStatus.Finished or ScriptStatus.Running,
            status = script?.Status.ToString(),
            error = script?.Error,
            output = scriptOutput?.ToArray()
        };

        private bool Face(PendingCommand cmd, GameWindowContext ctx, LiveSessionController live, uint objectId, object target)
        {
            if (!live.Face(objectId))
            {
                cmd.Response = ErrorJson("can't face it");
                return false;
            }

            var deadline = ctx.ElapsedSeconds + 5;
            cmd.Poll = window =>
            {
                var bearing = live.BearingTo(objectId);
                var faced = bearing is double off && Math.Abs(off) < 3;
                return faced || bearing == null || window.ElapsedSeconds >= deadline
                    ? new { ok = faced, target, bearing = bearing is double left ? Math.Round(left, 1) : (double?)null }
                    : null;
            };
            return true;
        }

        // the tunnel, and then the character materialising
        private bool InPortal(GameWindowContext ctx) => ctx.InPortalSpace || getLive?.Invoke()?.IsArriving == true;

        /// <summary>
        /// Answers once what is named has happened, or the time is up. The request has one of: chat (a new line with the text),
        /// text (an element shown with the text), object or gone (a name among what is nearby), selected, cell (the start of the
        /// character's cell, once out of portal space), phase and portal (in, out, or exit: seen in portal space and then out, for a
        /// teleport that hasn't begun yet).
        /// </summary>
        private bool WaitFor(PendingCommand cmd, GameWindowContext ctx, JsonElement root)
        {
            var kinds = new[] { "chat", "text", "object", "gone", "selected", "cell", "phase", "portal" };
            var kind = kinds.FirstOrDefault(candidate => GetString(root, candidate) != null);
            if (kind == null)
            {
                cmd.Response = ErrorJson($"wait_for needs one of: {string.Join(", ", kinds)}");
                return false;
            }

            var wanted = GetString(root, kind);
            if (kind == "portal" && wanted is not ("in" or "out" or "exit"))
            {
                cmd.Response = ErrorJson("portal is in, out or exit");
                return false;
            }

            var radius = GetFloat(root, "radius", 30);
            var start = ctx.ElapsedSeconds;
            var deadline = start + Math.Clamp(GetFloat(root, "timeout", 15), 0, 60);
            bool Has(string text) => text != null && text.Contains(wanted, StringComparison.OrdinalIgnoreCase);
            var chatBefore = kind == "chat" ? chatMark.Count(Has) : 0;

            var seenInPortal = false;

            cmd.Poll = window =>
            {
                var live = getLive();
                var inPortal = InPortal(window);
                seenInPortal |= inPortal;
                var met = kind switch
                {
                    "chat" => ChatLines(window).Count(Has) > chatBefore,
                    "text" => ShowsText(window.ActiveScreen?.RootElement, Has),
                    "object" or "gone" => live?.DescribeNearby(window, radius, wanted, 0) is List<object> found && (found.Count > 0) == (kind == "object"),
                    "selected" => Has(live?.SelectedName),
                    "cell" => !inPortal && !window.HasPendingWorldLoad && live?.BodyPlace is WorldPosition place
                        && place.Cell.ToString("X8").StartsWith(wanted, StringComparison.OrdinalIgnoreCase),
                    "portal" => wanted == "in" ? inPortal : !inPortal && !window.HasPendingWorldLoad
                        && (wanted == "exit" ? seenInPortal : getPhaseName() == "InWorld"),
                    _ => Has(getPhaseName())
                };

                return met || window.ElapsedSeconds >= deadline ? new { ok = met, waited = Math.Round(window.ElapsedSeconds - start, 2) } : null;
            };
            return true;
        }

        private static bool ShowsText(UiElement element, Func<string, bool> has) =>
            element != null && element.Visible && (has(element.Text) || element.Children.Any(child => ShowsText(child, has)));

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
    }
}
