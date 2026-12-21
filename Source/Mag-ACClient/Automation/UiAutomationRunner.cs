using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

using ACE.Networking.Client;
using Mag_ACClient.Render;
using Mag_ACClient.UI;

namespace Mag_ACClient
{
    /// <summary>
    /// Executes declarative <c>--ui-script</c> automation scenarios inside a running live or offline graphical session,
    /// dispatching real mouse/keyboard/scroll events, asserting element state/reachability/overflow, and capturing PNGs.
    /// </summary>
    public sealed class UiAutomationRunner
    {
        private readonly List<UiAutomationStep> steps;
        private readonly string outputDir;
        private readonly Func<string> getPhaseName;
        private readonly Func<ClientConnectionStatistics?> getNetStats;
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> metricsCsvLines = new List<string>();
        private readonly Dictionary<uint, UiFont> fontCache = new Dictionary<uint, UiFont>();
        private readonly Stopwatch stepClock = new Stopwatch();

        private int stepIndex;
        private int failures;
        private bool finished;
        private bool waitingScreenshot;
        private long waitStartFrame = -1;
        private bool stepClockArmed;

        public bool IsFinished => finished;
        public int FailureCount => failures;
        public int ExitCode => failures == 0 && finished ? 0 : 1;

        public UiAutomationRunner(string scriptPath, string outputDir, Func<string> getPhaseName = null, Func<ClientConnectionStatistics?> getNetStats = null)
        {
            if (string.IsNullOrWhiteSpace(scriptPath))
                throw new ArgumentNullException(nameof(scriptPath));

            steps = UiAutomation.ParseScript(File.ReadAllText(scriptPath));
            this.outputDir = string.IsNullOrWhiteSpace(outputDir)
                ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(scriptPath)) ?? ".", "ui-test-out")
                : Path.GetFullPath(outputDir);
            this.getPhaseName = getPhaseName ?? (() => "Offline");
            this.getNetStats = getNetStats;
            Directory.CreateDirectory(this.outputDir);
        }

        public void Update(GameWindowContext ctx)
        {
            if (finished || ctx == null)
                return;

            // Wait until the first rendered frame so all layouts have real Bounds.
            if (ctx.RenderFrameCount < 2)
                return;

            if (waitingScreenshot)
            {
                if (ctx.HasPendingScreenshot)
                    return;
                waitingScreenshot = false;
                AdvanceStep();
                return;
            }

            while (!finished && stepIndex < steps.Count)
            {
                var step = steps[stepIndex];
                var status = ExecuteStep(step, ctx);
                if (status == StepOutcome.Waiting)
                    return;

                if (status == StepOutcome.WaitScreenshot)
                {
                    waitingScreenshot = true;
                    return;
                }

                if (status == StepOutcome.Exit)
                {
                    Finish(ctx);
                    return;
                }

                AdvanceStep();
                // Allow at least one render frame after input commands so UI state updates visibly before the next step.
                if (status == StepOutcome.YieldFrame)
                    return;
            }

            if (!finished && stepIndex >= steps.Count)
                Finish(ctx);
        }

        private enum StepOutcome
        {
            Done,
            YieldFrame,
            Waiting,
            WaitScreenshot,
            Exit
        }

        private void AdvanceStep()
        {
            stepIndex++;
            stepClockArmed = false;
            stepClock.Reset();
            waitStartFrame = -1;
        }

        private StepOutcome ExecuteStep(UiAutomationStep step, GameWindowContext ctx)
        {
            var screen = ctx.ActiveScreen;
            switch (step.Command)
            {
                case "wait_ms":
                {
                    var ms = 100;
                    if (step.Args.Length > 0 && !TryParseInt(step.Args[0], out ms))
                    {
                        Fail(step, $"invalid wait_ms value '{step.Args[0]}'");
                        return StepOutcome.Done;
                    }
                    if (!stepClockArmed)
                    {
                        stepClock.Restart();
                        stepClockArmed = true;
                        return StepOutcome.Waiting;
                    }
                    if (stepClock.ElapsedMilliseconds < ms)
                        return StepOutcome.Waiting;
                    Pass(step, $"waited {ms} ms");
                    return StepOutcome.Done;
                }

                case "wait_frames":
                {
                    var frames = 1;
                    if (step.Args.Length > 0 && !TryParseInt(step.Args[0], out frames))
                    {
                        Fail(step, $"invalid wait_frames value '{step.Args[0]}'");
                        return StepOutcome.Done;
                    }
                    if (waitStartFrame < 0)
                    {
                        waitStartFrame = ctx.RenderFrameCount;
                        return StepOutcome.Waiting;
                    }
                    if (ctx.RenderFrameCount - waitStartFrame < frames)
                        return StepOutcome.Waiting;
                    Pass(step, $"waited {frames} frame(s)");
                    return StepOutcome.Done;
                }

                case "wait_phase":
                {
                    var target = step.Args.Length > 0 ? step.Args[0] : "InWorld";
                    var timeoutMs = 30000;
                    if (step.Args.Length > 1 && !TryParseInt(step.Args[1], out timeoutMs))
                    {
                        Fail(step, $"invalid timeout '{step.Args[1]}'");
                        return StepOutcome.Done;
                    }
                    if (!stepClockArmed)
                    {
                        stepClock.Restart();
                        stepClockArmed = true;
                    }
                    var cur = getPhaseName();
                    var ready = cur.Equals(target, StringComparison.OrdinalIgnoreCase);
                    if (ready && target.Equals("InWorld", StringComparison.OrdinalIgnoreCase))
                        ready = !ctx.InPortalSpace && !ctx.HasPendingWorldLoad;
                    if (ready)
                    {
                        Pass(step, $"reached phase {cur} in {stepClock.ElapsedMilliseconds} ms");
                        return StepOutcome.YieldFrame;
                    }
                    if (stepClock.ElapsedMilliseconds >= timeoutMs)
                    {
                        Fail(step, $"timed out after {timeoutMs} ms waiting for phase {target} (current={cur}, portal={ctx.InPortalSpace}, pendingLoad={ctx.HasPendingWorldLoad})");
                        return StepOutcome.Exit;
                    }
                    return StepOutcome.Waiting;
                }

                case "wait_element":
                {
                    if (step.Args.Length == 0 || !UiAutomation.TryParseElementId(step.Args[0], out var id))
                    {
                        Fail(step, "invalid element id");
                        return StepOutcome.Done;
                    }
                    var wantVisible = step.Args.Length < 2 || !step.Args[1].Equals("hidden", StringComparison.OrdinalIgnoreCase);
                    var timeoutMs = 10000;
                    if (step.Args.Length > 2 && !TryParseInt(step.Args[2], out timeoutMs))
                    {
                        Fail(step, $"invalid timeout '{step.Args[2]}'");
                        return StepOutcome.Done;
                    }
                    if (!stepClockArmed)
                    {
                        stepClock.Restart();
                        stepClockArmed = true;
                    }
                    var el = screen?.FindElement(id);
                    var isVis = el != null && UiAutomation.IsEffectivelyVisible(el);
                    if (isVis == wantVisible)
                    {
                        Pass(step, $"0x{id:X8} is {(wantVisible ? "visible" : "hidden")}");
                        return StepOutcome.Done;
                    }
                    if (stepClock.ElapsedMilliseconds >= timeoutMs)
                    {
                        Fail(step, $"timed out waiting for 0x{id:X8} to be {(wantVisible ? "visible" : "hidden")}");
                        return StepOutcome.Done;
                    }
                    return StepOutcome.Waiting;
                }

                case "click_element":
                case "rclick_element":
                {
                    if (step.Args.Length == 0 || !UiAutomation.TryParseElementId(step.Args[0], out var id))
                    {
                        Fail(step, "invalid element id");
                        return StepOutcome.Done;
                    }
                    var el = screen?.FindElement(id);
                    if (el == null || !UiAutomation.IsEffectivelyVisible(el) || el.Bounds.Width <= 0 || el.Bounds.Height <= 0)
                    {
                        Fail(step, $"0x{id:X8} not clickable (found={el != null}, vis={el != null && UiAutomation.IsEffectivelyVisible(el)}, bounds={el?.Bounds})");
                        return StepOutcome.Done;
                    }
                    var cx = el.Bounds.X + el.Bounds.Width / 2;
                    var cy = el.Bounds.Y + el.Bounds.Height / 2;
                    if (step.Command == "rclick_element")
                    {
                        screen.HandleMouseMove(cx, cy);
                        ctx.DispatchRightClick(cx, cy);
                    }
                    else
                    {
                        screen.HandleMouseMove(cx, cy);
                        screen.HandleMouseDown(cx, cy);
                        screen.HandleMouseUp();
                    }
                    Pass(step, $"{step.Command} 0x{id:X8} at ({cx},{cy})");
                    return StepOutcome.YieldFrame;
                }

                case "click_xy":
                case "rclick_xy":
                case "move_xy":
                {
                    if (step.Args.Length < 2 || !TryParseInt(step.Args[0], out var x) || !TryParseInt(step.Args[1], out var y))
                    {
                        Fail(step, "expected integer x y");
                        return StepOutcome.Done;
                    }
                    screen?.HandleMouseMove(x, y);
                    if (step.Command == "click_xy")
                    {
                        screen?.HandleMouseDown(x, y);
                        screen?.HandleMouseUp();
                    }
                    else if (step.Command == "rclick_xy")
                        ctx.DispatchRightClick(x, y);
                    Pass(step, $"{step.Command} ({x},{y})");
                    return StepOutcome.YieldFrame;
                }

                case "drag_element":
                {
                    if (step.Args.Length < 2 || !UiAutomation.TryParseElementId(step.Args[0], out var fromId) || !UiAutomation.TryParseElementId(step.Args[1], out var toId))
                    {
                        Fail(step, "expected fromId toId");
                        return StepOutcome.Done;
                    }
                    var a = screen?.FindElement(fromId);
                    var b = screen?.FindElement(toId);
                    if (a == null || b == null || a.Bounds.IsEmpty || b.Bounds.IsEmpty)
                    {
                        Fail(step, $"drag endpoints missing (0x{fromId:X8}={a != null}, 0x{toId:X8}={b != null})");
                        return StepOutcome.Done;
                    }
                    var x0 = a.Bounds.X + a.Bounds.Width / 2;
                    var y0 = a.Bounds.Y + a.Bounds.Height / 2;
                    var x1 = b.Bounds.X + b.Bounds.Width / 2;
                    var y1 = b.Bounds.Y + b.Bounds.Height / 2;
                    screen.HandleMouseMove(x0, y0);
                    screen.HandleMouseDown(x0, y0);
                    screen.HandleMouseMove(x1, y1);
                    screen.HandleMouseUp();
                    Pass(step, $"dragged 0x{fromId:X8} -> 0x{toId:X8}");
                    return StepOutcome.YieldFrame;
                }

                case "drag_xy":
                {
                    if (step.Args.Length < 4 || !TryParseInt(step.Args[0], out var x0) || !TryParseInt(step.Args[1], out var y0) || !TryParseInt(step.Args[2], out var x1) || !TryParseInt(step.Args[3], out var y1))
                    {
                        Fail(step, "expected integer x0 y0 x1 y1");
                        return StepOutcome.Done;
                    }
                    screen?.HandleMouseMove(x0, y0);
                    screen?.HandleMouseDown(x0, y0);
                    screen?.HandleMouseMove(x1, y1);
                    screen?.HandleMouseUp();
                    Pass(step, $"dragged ({x0},{y0}) -> ({x1},{y1})");
                    return StepOutcome.YieldFrame;
                }

                case "scroll_element":
                {
                    if (step.Args.Length < 2 || !UiAutomation.TryParseElementId(step.Args[0], out var id) || !TryParseInt(step.Args[1], out var delta))
                    {
                        Fail(step, "expected elementId integer-delta");
                        return StepOutcome.Done;
                    }
                    var el = screen?.FindElement(id);
                    if (el == null || el.Bounds.IsEmpty)
                    {
                        Fail(step, $"0x{id:X8} missing or empty bounds");
                        return StepOutcome.Done;
                    }
                    var cx = el.Bounds.X + el.Bounds.Width / 2;
                    var cy = el.Bounds.Y + el.Bounds.Height / 2;
                    screen.HandleMouseMove(cx, cy);
                    screen.HandleScroll(cx, cy, delta);
                    Pass(step, $"scrolled 0x{id:X8} by {delta}");
                    return StepOutcome.YieldFrame;
                }

                case "type":
                {
                    var text = UnescapeTypeText(step.RawArg);
                    for (var i = 0; i < text.Length; i++)
                        screen?.HandleChar(text[i]);
                    Pass(step, $"typed {text.Length} char(s)");
                    return StepOutcome.YieldFrame;
                }

                case "key":
                {
                    if (step.Args.Length == 0)
                    {
                        Fail(step, "expected key name");
                        return StepOutcome.Done;
                    }
                    if (!ctx.DispatchSpecialKey(step.Args[0]))
                        Fail(step, $"unknown key '{step.Args[0]}'");
                    else
                        Pass(step, $"key {step.Args[0]}");
                    return StepOutcome.YieldFrame;
                }

                case "chat":
                {
                    ctx.DispatchSpecialKey("Enter");
                    var msg = UnescapeTypeText(step.RawArg);
                    for (var i = 0; i < msg.Length; i++)
                        screen?.HandleChar(msg[i]);
                    ctx.DispatchSpecialKey("Enter");
                    Pass(step, $"chat '{msg}'");
                    return StepOutcome.YieldFrame;
                }

                case "screenshot":
                {
                    var name = step.Args.Length > 0 ? step.Args[0] : $"shot_{stepIndex:D3}.png";
                    var path = Path.IsPathRooted(name) ? name : Path.Combine(outputDir, name);
                    Directory.CreateDirectory(Path.GetDirectoryName(path) ?? outputDir);
                    ctx.RequestScreenshot(path);
                    Pass(step, $"screenshot -> {Path.GetFileName(path)}");
                    return StepOutcome.WaitScreenshot;
                }

                case "dump_ui":
                {
                    var name = step.Args.Length > 0 ? step.Args[0] : $"ui_{stepIndex:D3}.json";
                    var path = Path.IsPathRooted(name) ? name : Path.Combine(outputDir, name);
                    Directory.CreateDirectory(Path.GetDirectoryName(path) ?? outputDir);
                    var json = UiAutomation.DumpVisibleTreeJson(screen?.RootElement, id => ResolveFont(id, ctx));
                    File.WriteAllText(path, json, new UTF8Encoding(false));
                    Pass(step, $"dump_ui -> {Path.GetFileName(path)}");
                    return StepOutcome.Done;
                }

                case "assert_phase":
                {
                    var expected = step.Args.Length > 0 ? step.Args[0] : string.Empty;
                    var cur = getPhaseName();
                    if (cur.Equals(expected, StringComparison.OrdinalIgnoreCase))
                        Pass(step, $"phase == {cur}");
                    else
                        Fail(step, $"expected phase {expected}, got {cur}");
                    return StepOutcome.Done;
                }

                case "assert_element":
                {
                    if (step.Args.Length < 2 || !UiAutomation.TryParseElementId(step.Args[0], out var id))
                    {
                        Fail(step, "expected elementId condition");
                        return StepOutcome.Done;
                    }
                    var el = screen?.FindElement(id);
                    var cond = step.Args[1];
                    EvaluateElementAssertion(step, id, el, cond);
                    return StepOutcome.Done;
                }

                case "check_reachable":
                {
                    var ids = ParseOptionalIds(step.Args);
                    var issues = UiAutomation.FindUnreachableElements(screen, ids);
                    if (issues.Count == 0)
                        Pass(step, ids.Count > 0 ? $"{ids.Count} element(s) reachable" : "all visible interactive elements reachable");
                    else
                    {
                        var summary = new StringBuilder($"{issues.Count} unreachable element(s):");
                        for (var i = 0; i < Math.Min(issues.Count, 8); i++)
                            summary.Append($" [0x{issues[i].ElementId:X8}: {issues[i].Reason}]");
                        Fail(step, summary.ToString());
                    }
                    return StepOutcome.Done;
                }

                case "check_overflow":
                {
                    var ids = ParseOptionalIds(step.Args);
                    var issues = UiAutomation.FindTextOverflows(screen, fid => ResolveFont(fid, ctx), ids);
                    if (issues.Count == 0)
                        Pass(step, ids.Count > 0 ? $"{ids.Count} element(s) within bounds" : "zero unclipped text overflows");
                    else
                    {
                        var summary = new StringBuilder($"{issues.Count} text overflow(s):");
                        for (var i = 0; i < Math.Min(issues.Count, 8); i++)
                            summary.Append($" [0x{issues[i].ElementId:X8}: textH={issues[i].MeasuredHeight} > availH={issues[i].AvailableHeight} '{issues[i].TextPreview}']");
                        Fail(step, summary.ToString());
                    }
                    return StepOutcome.Done;
                }

                case "reset_profile":
                    ctx.ResetFrameProfile();
                    Pass(step, "profile window reset");
                    return StepOutcome.Done;

                case "profile_dump":
                {
                    var label = step.Args.Length > 0 ? step.Args[0] : $"profile_{stepIndex}";
                    DumpProfileBreakdown(label, ctx);
                    Pass(step, $"profile dumped ({label})");
                    return StepOutcome.Done;
                }

                case "sample_metrics":
                case "gc_sample_metrics":
                {
                    var label = step.Args.Length > 0 ? step.Args[0] : $"step_{stepIndex}";
                    if (step.Command == "gc_sample_metrics")
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                        GC.Collect();
                    }
                    RecordMetricsSample(label, ctx);
                    Pass(step, $"metrics recorded ({label})");
                    return StepOutcome.Done;
                }

                case "exit":
                    Pass(step, "exit requested");
                    return StepOutcome.Exit;

                default:
                    Fail(step, $"unknown command '{step.Command}'");
                    return StepOutcome.Done;
            }
        }

        private void EvaluateElementAssertion(UiAutomationStep step, uint id, UiElement el, string cond)
        {
            var vis = el != null && UiAutomation.IsEffectivelyVisible(el);
            var en = el != null && UiAutomation.IsEffectivelyEnabled(el);
            if (cond.Equals("visible", StringComparison.OrdinalIgnoreCase))
            {
                if (vis)
                    Pass(step, $"0x{id:X8} visible");
                else
                    Fail(step, $"0x{id:X8} expected visible (found={el != null})");
            }
            else if (cond.Equals("hidden", StringComparison.OrdinalIgnoreCase))
            {
                if (!vis)
                    Pass(step, $"0x{id:X8} hidden");
                else
                    Fail(step, $"0x{id:X8} expected hidden");
            }
            else if (cond.Equals("enabled", StringComparison.OrdinalIgnoreCase))
            {
                if (en)
                    Pass(step, $"0x{id:X8} enabled");
                else
                    Fail(step, $"0x{id:X8} expected enabled");
            }
            else if (cond.Equals("disabled", StringComparison.OrdinalIgnoreCase))
            {
                if (el != null && !el.Enabled)
                    Pass(step, $"0x{id:X8} disabled");
                else
                    Fail(step, $"0x{id:X8} expected disabled");
            }
            else if (cond.StartsWith("state=", StringComparison.OrdinalIgnoreCase) && UiAutomation.TryParseElementId(cond.Substring(6), out var expectedState))
            {
                if (el != null && el.StateId == expectedState)
                    Pass(step, $"0x{id:X8} state == 0x{expectedState:X}");
                else
                    Fail(step, $"0x{id:X8} expected state 0x{expectedState:X}, got 0x{(el?.StateId ?? 0):X}");
            }
            else if (cond.StartsWith("tex=", StringComparison.OrdinalIgnoreCase) && UiAutomation.TryParseElementId(cond.Substring(4), out var expectedTex))
            {
                if (el != null && el.ImageTextureId == expectedTex)
                    Pass(step, $"0x{id:X8} tex == 0x{expectedTex:X8}");
                else
                    Fail(step, $"0x{id:X8} expected tex 0x{expectedTex:X8}, got 0x{(el?.ImageTextureId ?? 0):X8}");
            }
            else if (cond.StartsWith("text_contains=", StringComparison.OrdinalIgnoreCase))
            {
                var needle = cond.Substring("text_contains=".Length);
                if (el?.Text != null && el.Text.Contains(needle, StringComparison.Ordinal))
                    Pass(step, $"0x{id:X8} contains '{needle}'");
                else
                    Fail(step, $"0x{id:X8} text does not contain '{needle}' (actual='{el?.Text ?? "<null>"}')");
            }
            else if (cond.StartsWith("text_not_contains=", StringComparison.OrdinalIgnoreCase))
            {
                var needle = cond.Substring("text_not_contains=".Length);
                if (el?.Text == null || !el.Text.Contains(needle, StringComparison.Ordinal))
                    Pass(step, $"0x{id:X8} does not contain '{needle}'");
                else
                    Fail(step, $"0x{id:X8} text unexpectedly contains '{needle}'");
            }
            else
                Fail(step, $"unknown assert_element condition '{cond}'");
        }

        private static bool TryParseInt(string s, out int value) =>
            int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

        private static List<uint> ParseOptionalIds(string[] args)
        {
            var ids = new List<uint>();
            for (var i = 0; i < args.Length; i++)
                if (UiAutomation.TryParseElementId(args[i], out var id))
                    ids.Add(id);
            return ids;
        }

        private static string UnescapeTypeText(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return string.Empty;

            var s = raw;
            if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"')
                s = s.Substring(1, s.Length - 2);
            return s.Replace("\\r", "\r").Replace("\\n", "\n").Replace("\\b", "\b").Replace("\\e", "\x1B");
        }

        private UiFont ResolveFont(uint fontId, GameWindowContext ctx)
        {
            if (!fontCache.TryGetValue(fontId, out var font))
                fontCache[fontId] = font = UiFont.LoadFromDat(fontId, ctx.GetUiTextureSize);
            return font;
        }

        private void Pass(UiAutomationStep step, string detail)
        {
            var line = $"[PASS] L{step.LineNumber} {step.Command}: {detail}";
            logLines.Add(line);
            Console.WriteLine(line);
        }

        private void Fail(UiAutomationStep step, string detail)
        {
            failures++;
            var line = $"[FAIL] L{step.LineNumber} {step.Command}: {detail}";
            logLines.Add(line);
            Console.WriteLine(line);
        }

        private void Finish(GameWindowContext ctx)
        {
            finished = true;
            var summary = $"UI_SCRIPT_RESULT: {(failures == 0 ? "PASS" : "FAIL")} (steps={stepIndex}/{steps.Count}, failures={failures})";
            logLines.Add(summary);
            Console.WriteLine(summary);
            File.WriteAllLines(Path.Combine(outputDir, "report.txt"), logLines, new UTF8Encoding(false));
            if (metricsCsvLines.Count > 0)
                File.WriteAllLines(Path.Combine(outputDir, "metrics.csv"), metricsCsvLines);
            ctx.Close();
        }

        private void RecordMetricsSample(string label, GameWindowContext ctx)
        {
            if (metricsCsvLines.Count == 0)
                metricsCsvLines.Add("label,phase,elapsed_s,managed_mb,working_set_mb,private_mb,terrain_blocks,object_blocks,building_blocks,cached_indoor_cells,indoor_cell_cache,uploaded_indoor_cells,object_draws,sky_draws,shared_gfx,shared_gfx_draws,anim_cache,obj_textures,zero_ref_textures,ui_textures,ui_composite_icons,ui_replace_black,builder_gfx_meshes,builder_surfaces,builder_custom_surfaces,portal_dat_cache,cell_dat_cache,net_sent,net_recv,net_dropped,net_checksum_fail,net_resent,net_unacked,net_rtt_ms");

            var managedMb = GC.GetTotalMemory(forceFullCollection: false) / (1024.0 * 1024.0);
            using var proc = Process.GetCurrentProcess();
            var wsMb = proc.WorkingSet64 / (1024.0 * 1024.0);
            var privMb = proc.PrivateMemorySize64 / (1024.0 * 1024.0);
            var r = ctx.GetResourceSnapshot();
            var net = getNetStats?.Invoke();
            var rttMs = net?.RoundTripTime is float rtt ? rtt * 1000.0 : -1.0;
            var phase = getPhaseName();
            var safeLabel = label.Replace(',', '_');
            metricsCsvLines.Add(string.Format(
                CultureInfo.InvariantCulture,
                "{0},{1},{2:F2},{3:F2},{4:F2},{5:F2},{6},{7},{8},{9},{10},{11},{12},{13},{14},{15},{16},{17},{18},{19},{20},{21},{22},{23},{24},{25},{26},{27},{28},{29},{30},{31},{32},{33:F1}",
                safeLabel, phase, ctx.ElapsedSeconds, managedMb, wsMb, privMb,
                r.TerrainBlocks, r.ObjectBlocks, r.BuildingBlocks, r.CachedIndoorCells, r.IndoorCellCacheCount, r.UploadedIndoorCells,
                r.ObjectDraws, r.SkyDraws, r.SharedGfxCount, r.SharedGfxDraws, r.AnimatedCacheCount,
                r.ObjectTextures, r.ZeroRefObjectTextures, r.UiTextures, r.UiCompositeIcons, r.UiReplaceBlackTextures,
                r.BuilderGfxMeshes, r.BuilderSurfaces, r.BuilderCustomSurfaces, r.PortalDatCache, r.CellDatCache,
                net?.DatagramsSent ?? 0, net?.DatagramsReceived ?? 0, net?.DatagramsDropped ?? 0, net?.ChecksumFailures ?? 0,
                net?.PacketsResent ?? 0, net?.UnacknowledgedPackets ?? 0, rttMs));

            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "[METRICS] {0} ({1}): heap={2:F1}MB ws={3:F1}MB priv={4:F1}MB | blk=T{5}/O{6}/B{7} indoor={8}/{9} | tex={10}(0ref={11}) sharedGfx={12} anim={13} uiTex={14} | cache=mesh:{15}/customSurf:{16}/P:{17}/C:{18} | net={19}/{20} resent={21} rtt={22:F0}ms",
                safeLabel, phase, managedMb, wsMb, privMb,
                r.TerrainBlocks, r.ObjectBlocks, r.BuildingBlocks, r.IndoorCellCacheCount, r.UploadedIndoorCells,
                r.ObjectTextures, r.ZeroRefObjectTextures, r.SharedGfxCount, r.AnimatedCacheCount, r.UiTextures,
                r.BuilderGfxMeshes, r.BuilderCustomSurfaces, r.PortalDatCache, r.CellDatCache,
                net?.DatagramsSent ?? 0, net?.DatagramsReceived ?? 0, net?.PacketsResent ?? 0, rttMs));
        }

        private void DumpProfileBreakdown(string label, GameWindowContext ctx)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            var p = ctx.GetFrameProfileSnapshot();
            var r = ctx.GetResourceSnapshot();
            var gcInfo = GC.GetGCMemoryInfo();
            var managedMb = GC.GetTotalMemory(false) / (1024.0 * 1024.0);
            var heapSizeMb = gcInfo.HeapSizeBytes / (1024.0 * 1024.0);
            var fragMb = gcInfo.FragmentedBytes / (1024.0 * 1024.0);
            using var proc = Process.GetCurrentProcess();
            var wsMb = proc.WorkingSet64 / (1024.0 * 1024.0);
            var privMb = proc.PrivateMemorySize64 / (1024.0 * 1024.0);

            var fullVramMb = (long)p.FullCacheCapacity * p.FullCacheSize * p.FullCacheSize * 4 * 4 / 3 / (1024.0 * 1024.0);
            var coarseVramMb = (long)p.CoarseCacheCapacity * p.CoarseCacheSize * p.CoarseCacheSize * 4 * 4 / 3 / (1024.0 * 1024.0);

            var portalByType = SummarizeDatCache(ACE.DatLoader.DatManager.PortalDat);
            var highResByType = SummarizeDatCache(ACE.DatLoader.DatManager.HighResDat);
            var cellByType = SummarizeDatCache(ACE.DatLoader.DatManager.CellDat);

            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "[PROFILE:{0}] frames={1} | render avg={2:F2}ms p95={3:F2}ms max={4:F2}ms | upd={5:F2} stream={6:F2} sky={7:F2} ter={8:F2} static={9:F2} bld={10:F2} anim={11:F2} trans={12:F2} ind={13:F2} ui={14:F2} | alloc={15:F1}KB/f(u={16:F1},r={17:F1}) | draws T={18} Obj={19} UiB={20}({21}q)",
                label, p.SampleCount, p.TotalRenderAvgMs, p.TotalRenderP95Ms, p.TotalRenderMaxMs,
                p.UpdateAvgMs, p.StreamAvgMs, p.SkyAvgMs, p.TerrainAvgMs, p.OutdoorStaticAvgMs, p.BuildingsAvgMs,
                p.AnimatedAvgMs, p.TranslucentAvgMs, p.IndoorAvgMs, p.UiAvgMs, p.AllocKbPerFrame, p.UpdateAllocKbPerFrame, p.RenderAllocKbPerFrame,
                p.LastTerrainDraws, p.LastObjectDraws, p.LastUiBatches, p.LastUiQuads));
            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "[MEMORY:{0}] managed={1:F1}MB (heapSize={2:F1}MB frag={3:F1}MB gen={4}/{5}/{6}) ws={7:F1}MB priv={8:F1}MB | surfCache full={9}x{10}({11:F0}MB, used={12}) coarse={13}x{14}({15:F0}MB, used={16}) | cachedIndoor={17} objTex={18}(0ref={19}) sharedGfx={20}({21}d) anim={22}",
                label, managedMb, heapSizeMb, fragMb, GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2),
                wsMb, privMb, p.FullCacheCapacity, p.FullCacheSize, fullVramMb, p.FullSurfaceCount,
                p.CoarseCacheCapacity, p.CoarseCacheSize, coarseVramMb, p.CoarseSurfaceCount,
                r.CachedIndoorCells, r.ObjectTextures, r.ZeroRefObjectTextures, r.SharedGfxCount, r.SharedGfxDraws, r.AnimatedCacheCount));
            Console.WriteLine($"[DATCACHE:{label}] Portal({r.PortalDatCache}): {portalByType} | HighRes: {highResByType} | Cell({r.CellDatCache}): {cellByType}");
        }

        private static string SummarizeDatCache(ACE.DatLoader.DatDatabase db)
        {
            if (db == null || db.FileCache.Count == 0)
                return "empty";

            var counts = new Dictionary<string, (int Count, long Bytes)>();
            foreach (var kv in db.FileCache)
            {
                var name = kv.Value.GetType().Name;
                long bytes = 0;
                if (kv.Value is ACE.DatLoader.FileTypes.Texture tex && tex.SourceData != null)
                    bytes = tex.SourceData.Length;
                else if (db.AllFiles.TryGetValue(kv.Key, out var entry))
                    bytes = entry.FileSize;

                counts.TryGetValue(name, out var prev);
                counts[name] = (prev.Count + 1, prev.Bytes + bytes);
            }

            var top = new List<KeyValuePair<string, (int Count, long Bytes)>>(counts);
            top.Sort((a, b) => b.Value.Bytes.CompareTo(a.Value.Bytes));
            var sb = new StringBuilder();
            for (var i = 0; i < Math.Min(top.Count, 5); i++)
            {
                if (i > 0)
                    sb.Append(", ");
                sb.AppendFormat(CultureInfo.InvariantCulture, "{0}={1}({2:F1}MB)", top[i].Key, top[i].Value.Count, top[i].Value.Bytes / (1024.0 * 1024.0));
            }
            return sb.ToString();
        }
    }
}
