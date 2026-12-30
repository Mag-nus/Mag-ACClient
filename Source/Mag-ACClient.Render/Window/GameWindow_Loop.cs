using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;

using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;
using StbImageWriteSharp;

using ACE.Entity.Enum;
using Mag_ACClient.Assets;
using Mag_ACClient.Physics;
using Mag_ACClient.UI;

namespace Mag_ACClient.Render
{
    public sealed unsafe partial class GameWindow
    {
        internal bool IsObjectAdmittedInScene(AnimatedObject obj)
        {
            if (obj == null || inPortalSpace)
                return false;

            if (viewerIndoorScene == null)
                return true;

            var vis = lastIndoorVisibility;
            if (indoorOnly)
                return obj.Indoor && (obj.CellId == 0 || IsIndoorObjectVisibleWithShadows(obj, vis));

            if (obj.Indoor && (obj.CellId == 0 || viewerIndoorScene.Cells.ContainsKey(obj.CellId)))
                return obj.CellId == 0 || IsIndoorObjectVisibleWithShadows(obj, vis);

            return vis == null || vis.SeesOutside;
        }

        private bool IsIndoorObjectVisibleWithShadows(AnimatedObject obj, PortalVisibilityResult vis)
        {
            if (vis == null)
                return false;
            if (vis.ContainsCell(obj.CellId))
                return true;
            if (obj.ShadowCellIds != null)
                for (var i = 0; i < obj.ShadowCellIds.Length; i++)
                    if (vis.ContainsCell(obj.ShadowCellIds[i]))
                        return true;
            if (viewerIndoorScene == null || !viewerIndoorScene.Cells.TryGetValue(obj.CellId, out var cell))
                return false;

            var sceneBX = (int)(viewerIndoorScene.BlockPrefix >> 24);
            var sceneBY = (int)(viewerIndoorScene.BlockPrefix >> 16 & 0xFFu);
            var originInScene = obj.WorldOrigin - new Vector3(sceneBX * RenderOrigin.BlockLength, sceneBY * RenderOrigin.BlockLength, 0f);
            var (sphereCenter, sphereRadius) = obj.GetSelectionSphere(originInScene);
            PortalVisibility.CollectShadowCells(cell, viewerIndoorScene.Cells, sphereCenter, MathF.Max(0.5f, sphereRadius), sceneShadowCellScratch);
            for (var i = 0; i < sceneShadowCellScratch.Count; i++)
                if (vis.ContainsCell(sceneShadowCellScratch[i]))
                    return true;
            return false;
        }

        // retail: RenderDevice::ComputeAspectForViewport, with the display taken to be 4:3 (Normal), 16:9 (Wide) or what it is (Auto)
        private float ViewAspect(UiRect view, int screenWidth, int screenHeight)
        {
            var aspect = view.Width / (float)Math.Max(1, view.Height);
            if (string.Equals(options.AspectRatio, "Wide", StringComparison.OrdinalIgnoreCase))
                return aspect * (16f / 9f * 0.75f);
            if (string.Equals(options.AspectRatio, "Auto", StringComparison.OrdinalIgnoreCase))
                return aspect * (screenWidth / (float)Math.Max(1, screenHeight) * 0.75f);
            return aspect;
        }

        private float GetVerticalFovRadians(float aspect)
        {
            if (options.FovDegrees.HasValue)
                return Math.Clamp(options.FovDegrees.Value, 10f, 179f) * MathF.PI / 180f;

            // Retail SmartBox::RenderNormalMode (0x453B40): vfov = clamp(gameFov / (aspect - 0.1), 10 deg, 179 deg).
            var denom = MathF.Max(0.25f, aspect - 0.1f);
            var deg = Math.Clamp(options.GameFovDegrees / denom, 10f, 179f);
            return deg * MathF.PI / 180f;
        }

        private Vector3 Forward => followCamera != null ? followCamera.Forward
            : options.Orientation is Quaternion orientation ? Vector3.Transform(Vector3.UnitY, orientation)
            : new Vector3(MathF.Cos(pitch) * -MathF.Sin(yaw), MathF.Cos(pitch) * MathF.Cos(yaw), MathF.Sin(pitch));

        private Vector3 Up => followCamera != null ? followCamera.Up
            : options.Orientation is Quaternion orientation ? Vector3.Transform(Vector3.UnitZ, orientation)
            : Vector3.UnitZ;

        private void OnUpdate(double deltaTime)
        {
            var updAlloc0 = GC.GetAllocatedBytesForCurrentThread();
            var updTick0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                OnUpdateCore(deltaTime);
            }
            finally
            {
                lastUpdateMs = (System.Diagnostics.Stopwatch.GetTimestamp() - updTick0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                lastUpdateAllocBytes = Math.Max(0L, GC.GetAllocatedBytesForCurrentThread() - updAlloc0);
            }
        }

        private void OnUpdateCore(double deltaTime)
        {
            // Compensate for Windows Fixed/Resizable border-switch framebuffer size lag so client area matches targetSize.
            if (pendingClientSize.HasValue && !options.HeadlessWindow && window != null)
            {
                var target = pendingClientSize.Value;
                var fb = window.FramebufferSize;
                if (fb.X > 0 && fb.Y > 0)
                {
                    // a size the desktop refuses is given up on, or the size would never be recorded again
                    if (fb.X == target.X && fb.Y == target.Y || pendingResizeRetries >= 6)
                        pendingClientSize = null;
                    else
                    {
                        pendingResizeRetries++;
                        window.Size = new Vector2D<int>(window.Size.X + (target.X - fb.X), window.Size.Y + (target.Y - fb.Y));
                    }
                }
            }

            elapsedSeconds += deltaTime;
            if (automaticDegrades && objectLayer != null && !options.SkipWorldRender && deltaTime > 0.0)
            {
                degradeFpsAccumSeconds += deltaTime;
                degradeFpsAccumFrames++;
                if (degradeFpsAccumSeconds >= 0.5)
                {
                    measuredFps = (float)(degradeFpsAccumFrames / degradeFpsAccumSeconds);
                    degradeFpsAccumSeconds = 0.0;
                    degradeFpsAccumFrames = 0;
                }
                if (measuredFps > 0f)
                {
                    // retail: Render::CalcDegLevel drops a value close to one of the last 29 frames, so that the detail doesn't swing
                    var next = StepAutomaticDegradeBias(autoDegradeBias, measuredFps);
                    var recent = Array.Exists(degradeBiasHistory, bias => MathF.Abs(bias - next) < 0.01f);
                    degradeBiasHistory[degradeBiasHistoryIndex] = autoDegradeBias;
                    degradeBiasHistoryIndex = (degradeBiasHistoryIndex + 1) % degradeBiasHistory.Length;
                    if (!recent)
                        objectLayer.DegradeBias = autoDegradeBias = next;
                }
            }
            var keyboard = Keyboard;
            StepTextKeyRepeat(deltaTime, keyboard);
            StepMouseLook();
            StepWorldHover();
            var chatFocused = IsModTextInputFocused || (options.Hud != null && options.Hud.AnyTextInputFocused);

            if (options.OnHostPlayerInput != null && !options.SkipWorldRender && keyboard != null)
            {
                // retail lets go of the keys only when the window loses focus. While a text field has the input,
                // a held key stays held until it is let go, and no new one is taken. Portal space takes no keys away.
                var hasFocus = TakesInput;
                var typing = chatFocused;
                bool Held(bool down, bool wasDown) => hasFocus && down && (!typing || wasDown);

                if (!hasFocus || inPortalSpace)
                    mouseTurnSpeed = 0f;

                var jumpHeld = hasFocus && !typing && IsActionHeld(keyboard, "Jump", Key.Space);
                // retail: ClientUISystem::RecvNotice_ToggleChatEntry ends a jump being charged
                if (wasJumpHeld && typing)
                    cancelJumpPending = true;
                if (jumpHeld && !wasJumpHeld)
                    jumpChargeStartTime = elapsedSeconds;
                wasJumpHeld = jumpHeld;
                if (options.Hud != null)
                {
                    var jumpState = options.OnQueryJumpState?.Invoke();
                    var showJump = jumpHeld && !cancelJumpPending && (jumpState == null || jumpState.Value.Visible);
                    var chargeSecs = jumpState != null && jumpState.Value.ChargeSeconds > 0.0 ? jumpState.Value.ChargeSeconds : 1.0;
                    if (showJump)
                        options.Hud.SetJumpPowerBar(true, Math.Clamp((float)((elapsedSeconds - jumpChargeStartTime) / chargeSecs), 0f, 1f));
                    else
                        options.Hud.SetJumpPowerBar(false, 0f);
                }

                var isFirstPerson = followCamera != null && followCamera.FirstPerson;
                cameraArrows = IsActionHeld(keyboard, "CameraAlternate", Key.KeypadDivide, Key.F2);
                if (options.Hud != null)
                    options.Hud.Keyboard.AlternateCamera = cameraArrows;
                lastHostKeys = new HostPlayerInput
                {
                    HasKeyboardFocus = hasFocus,
                    WalkForward = Held(IsActionHeld(keyboard, "MoveForward", Key.W, Key.Up), lastHostKeys.WalkForward),
                    WalkBackwards = Held(IsActionHeld(keyboard, "MoveBackward", Key.S, Key.Down), lastHostKeys.WalkBackwards),
                    TurnLeft = Held(IsActionHeld(keyboard, "TurnLeft", Key.A, Key.Left), lastHostKeys.TurnLeft),
                    TurnRight = Held(IsActionHeld(keyboard, "TurnRight", Key.D, Key.Right), lastHostKeys.TurnRight),
                    CameraTurnLeft = Held(isFirstPerson && IsCameraHeld(keyboard, "CameraRight", Key.Keypad6, Key.Right), lastHostKeys.CameraTurnLeft),
                    CameraTurnRight = Held(isFirstPerson && IsCameraHeld(keyboard, "CameraLeft", Key.Keypad4, Key.Left), lastHostKeys.CameraTurnRight),
                    SideStepLeft = Held(IsActionHeld(keyboard, "SidestepLeft", Key.Z), lastHostKeys.SideStepLeft),
                    SideStepRight = Held(IsActionHeld(keyboard, "SidestepRight", Key.C), lastHostKeys.SideStepRight),
                    HoldRun = Held(IsActionHeld(keyboard, "ToggleRun", Key.ShiftLeft, Key.ShiftRight), lastHostKeys.HoldRun),
                    ToggleAutoRunPressed = hasFocus && !typing && toggleAutoRunPending,
                    StopMovementPressed = hasFocus && !typing && stopMovementPending,
                    JumpHeld = jumpHeld,
                    CancelJumpPressed = cancelJumpPending,
                    MouseLookActive = hasFocus && !inPortalSpace && (rightLookActive || mouseLookBinding != null),
                    MouseLeftDown = hasFocus && !inPortalSpace && leftMouseDown,
                    MouseTurnSpeed = hasFocus && !inPortalSpace && (rightLookActive || mouseLookBinding != null) ? mouseTurnSpeed : 0f,
                    MouseHeadStep = hasFocus && !inPortalSpace ? pendingHeadStep : 0
                };
                options.OnHostPlayerInput(lastHostKeys);
                toggleAutoRunPending = false;
                stopMovementPending = false;
                cancelJumpPending = false;
                pendingHeadStep = 0;
            }

            options.OnHostUpdate?.Invoke(deltaTime, hostContext);
            ApplyCursor();
            if (ActiveScreen is CharGenController activeCharGen)
                activeCharGen.Update(deltaTime);
            audioBackend?.SetListener(position, Forward, Up);
            if (inPortalSpace)
            {
                if (rightLookActive || mouseLookBinding != null)
                    EndMouseLook();
                rightMouseDown = false;
                rightLookActive = false;
                mouseLookBinding = null;
                portalTunnel?.Update(deltaTime);
            }
            // retail: CreatureMode::Render hears a preview's sounds from the preview's own view
            var hearingPreview = false;
            void HearFrom(in CharacterPreviewState state)
            {
                hearingPreview = true;
                audioBackend?.SetListener(state.CameraPosition, Vector3.UnitY, Vector3.UnitZ);
            }
            if (characterPreview.Visible)
            {
                HearFrom(characterPreview);
                if (characterPreview.AnimationId == 0 || characterPreview.AnimationFps > 0f)
                    previewCharacter?.Update(deltaTime);
                previewBackground?.Update(deltaTime);
            }
            foreach (var inline in inlinePreviews.Values)
                if (inline.State.Visible)
                {
                    HearFrom(inline.State);
                    if (inline.State.AnimationId == 0 || inline.State.AnimationFps > 0f)
                        inline.Character?.Update(deltaTime);
                    inline.Background?.Update(deltaTime);
                }
            if (hearingPreview)
                audioBackend?.SetListener(position, Forward, Up);
            objectLayer?.Update((float)deltaTime);
            TickSkyLighting();
            var drawParticles = !options.SkipWorldRender;
            Predicate<Vector3> landInView = IsLandCellInView;
            foreach (var animated in options.AnimatedObjects)
                animated.Update(deltaTime, position, drawParticles, landInView);
            for (var i = 0; i < combinedStaticAnimated.Count; i++)
                combinedStaticAnimated[i].Update(deltaTime, position, drawParticles, landInView);
            foreach (var (key, list) in blockScripts)
                foreach (var (runner, placement) in RunsBlockScripts(key) ? list : [])
                {
                    runner.Update(deltaTime, placement.Origin, placement.Orientation, placement.Indoor, placement.CellId, ResolveStaticPartPose(placement), position, drawParticles, landInView: landInView);
                    objectLayer?.ApplyTexVelocities(runner.Hooks, placement.PartGfxIds);
                }
            foreach (var (runner, placement) in indoorScripts)
            {
                runner.Update(deltaTime, placement.Origin, placement.Orientation, placement.Indoor, placement.CellId, ResolveStaticPartPose(placement), position, drawParticles, landInView: landInView);
                objectLayer?.ApplyTexVelocities(runner.Hooks, placement.PartGfxIds);
            }
            if (SkyActive && !inPortalSpace)
            {
                for (var i = 0; i < weatherScripts.Count; i++)
                {
                    var (runner, piece) = weatherScripts[i];
                    if (piece.IsWeather && !options.Weather)
                        continue;

                    var anchor = ResolveWeatherAnchorOrigin(piece);
                    runner.Update(deltaTime, anchor, piece.Rotation, indoor: false, cellId: 0u, ResolveWeatherPartPose(anchor, piece));
                }
            }
            for (var i = options.ScriptRunners.Count - 1; i >= 0; i--)
            {
                var (runner, getOrigin, getRot, indoor, getCellId) = options.ScriptRunners[i];
                var cellId = getCellId != null ? getCellId() : 0u;
                var isIndoor = cellId != 0 ? DatWorldCollision.IsIndoor(cellId) : indoor;
                runner.Update(deltaTime, getOrigin(), getRot(), isIndoor, cellId, viewerOrigin: position, drawParticles: drawParticles, landInView: landInView);
                if (options.OnHostUpdate != null && !runner.IsActive)
                    options.ScriptRunners.RemoveAt(i);
            }
            if (keyboard == null || options.SkipWorldRender)
                return;

            if (options.PlayerBody != null && playerController != null && followCamera != null)
            {
                if (options.OnHostPlayerInput != null)
                {
                    if (!chatFocused && TakesInput && !inPortalSpace)
                        ApplyCameraNumpadControls(keyboard, (float)deltaTime);

                    if (options.PlayerVisual != null)
                        options.PlayerVisual.SetCellPose(options.PlayerBody.CellId, options.PlayerBody.Origin, options.PlayerBody.Orientation);

                    followCamera.CustomViewerSweep = options.OnViewerSweep;
                    followCamera.LocalViewerSweep = options.OnLocalViewerSweep;
                    followCamera.Update(options.PlayerBody, worldCollision, (float)deltaTime);
                    var streamCell = followCamera.ViewerCellId != 0 ? followCamera.ViewerCellId : options.PlayerBody.CellId;
                    if (options.EnableDynamicStreaming || options.OnHostUpdate != null)
                        StreamWorldAround(streamCell, followCamera.Position, options.PlayerBody.CellId);

                    if (options.PlayerVisual != null)
                    {
                        options.PlayerVisual.NoDraw = followCamera.HideLocalRig;
                        options.PlayerVisual.LocalFadeAlpha = followCamera.LocalRigAlpha;
                    }
                    position = followCamera.Position;
                    return;
                }

                MovementInput moveInput;
                if (chatFocused || !TakesInput)
                {
                    moveInput = default;
                    mouseTurnSpeed = 0f;
                }
                else
                {
                    var ctrl = keyboard.IsKeyPressed(Key.ControlLeft) || keyboard.IsKeyPressed(Key.ControlRight);
                    var alt = keyboard.IsKeyPressed(Key.AltLeft) || keyboard.IsKeyPressed(Key.AltRight);
                    var fwdPos = !ctrl && (keyboard.IsKeyPressed(Key.W) || keyboard.IsKeyPressed(Key.Up));
                    var fwdNeg = !ctrl && (keyboard.IsKeyPressed(Key.S) || keyboard.IsKeyPressed(Key.Down) || (!alt && keyboard.IsKeyPressed(Key.X)));
                    var strafeLeft = !ctrl && ((!alt && keyboard.IsKeyPressed(Key.Z)) || (alt && (keyboard.IsKeyPressed(Key.A) || keyboard.IsKeyPressed(Key.Left))));
                    var strafeRight = !ctrl && ((!alt && keyboard.IsKeyPressed(Key.C)) || (alt && (keyboard.IsKeyPressed(Key.D) || keyboard.IsKeyPressed(Key.Right))));
                    var isFirstPersonOffline = followCamera.FirstPerson;
                    var turnLeft = !ctrl && !alt && (keyboard.IsKeyPressed(Key.A) || keyboard.IsKeyPressed(Key.Left) || (isFirstPersonOffline && IsCameraHeld(keyboard, "CameraRight", Key.Keypad6, Key.Right)));
                    var turnRight = !ctrl && !alt && (keyboard.IsKeyPressed(Key.D) || keyboard.IsKeyPressed(Key.Right) || (isFirstPersonOffline && IsCameraHeld(keyboard, "CameraLeft", Key.Keypad4, Key.Left)));

                    if (fwdPos || fwdNeg)
                        autoRun = false;

                    var fwdAxis = ResolveAxis(fwdPos, fwdNeg, ref wasFwdPos, ref wasFwdNeg, ref lastFwdDir);
                    if (fwdAxis == 0 && autoRun)
                        fwdAxis = 1;
                    var strafeAxis = ResolveAxis(strafeRight, strafeLeft, ref wasStrafePos, ref wasStrafeNeg, ref lastStrafeDir);
                    var turnAxis = ResolveAxis(turnRight, turnLeft, ref wasTurnPos, ref wasTurnNeg, ref lastTurnDir);

                    var shift = keyboard.IsKeyPressed(Key.ShiftLeft) || keyboard.IsKeyPressed(Key.ShiftRight);
                    var run = runByDefault ^ shift;

                    ApplyCameraNumpadControls(keyboard, (float)deltaTime);

                    moveInput = new MovementInput
                    {
                        Forward = fwdAxis,
                        Strafe = strafeAxis,
                        Turn = turnAxis,
                        Run = run,
                        JumpHeld = keyboard.IsKeyPressed(Key.Space),
                        CancelJump = cancelJumpPending,
                        MouseTurnSpeed = (rightLookActive || mouseLookBinding != null) ? mouseTurnSpeed : 0f
                    };
                    cancelJumpPending = false;
                }

                var sync = playerController.Update(options.PlayerBody, worldCollision, moveInput, (float)deltaTime, elapsedSeconds);
                options.OnMovementSync?.Invoke(sync, options.PlayerBody);
                if (options.PlayerVisual != null)
                {
                    options.PlayerVisual.SetCellPose(options.PlayerBody.CellId, options.PlayerBody.Origin, options.PlayerBody.Orientation);
                    var groundedChanged = options.PlayerBody.OnWalkable != offlineWasGrounded;
                    offlineWasGrounded = options.PlayerBody.OnWalkable;
                    if ((sync.SendMoveToState || groundedChanged) && options.PlayerVisual.Motion != null)
                    {
                        var forwardCmd = options.PlayerBody.OnWalkable ? sync.ForwardCommand : MotionCommand.Falling;
                        var forwardSpeed = options.PlayerBody.OnWalkable ? sync.ForwardSpeed : 1f;
                        options.PlayerVisual.Motion.ApplyInterpretedState(sync.Stance, forwardCmd, forwardSpeed, sync.SidestepCommand, sync.SidestepSpeed, sync.TurnCommand, sync.TurnSpeed);
                    }
                }

                followCamera.Update(options.PlayerBody, worldCollision, (float)deltaTime);
                var offlineStreamCell = followCamera.ViewerCellId != 0 ? followCamera.ViewerCellId : options.PlayerBody.CellId;
                if (options.EnableDynamicStreaming || options.OnHostUpdate != null)
                    StreamWorldAround(offlineStreamCell, followCamera.Position, options.PlayerBody.CellId);

                if (options.PlayerVisual != null)
                {
                    options.PlayerVisual.NoDraw = followCamera.HideLocalRig;
                    options.PlayerVisual.LocalFadeAlpha = followCamera.LocalRigAlpha;
                }
                position = followCamera.Position;
                return;
            }

            if (chatFocused)
                return;

            var forward = Forward;
            var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitZ));
            var speed = (keyboard.IsKeyPressed(Key.ShiftLeft) ? 400f : 60f) * (float)deltaTime;

            if (keyboard.IsKeyPressed(Key.W))
                position += forward * speed;
            if (keyboard.IsKeyPressed(Key.S))
                position -= forward * speed;
            if (keyboard.IsKeyPressed(Key.D))
                position += right * speed;
            if (keyboard.IsKeyPressed(Key.A))
                position -= right * speed;
            if (keyboard.IsKeyPressed(Key.E))
                position += Vector3.UnitZ * speed;
            if (keyboard.IsKeyPressed(Key.Q))
                position -= Vector3.UnitZ * speed;
        }

        private void EnsureOffscreenBuffer(int width, int height)
        {
            width = Math.Max(1, width);
            height = Math.Max(1, height);
            if (screenshotBuffer != 0 && offscreenWidth == width && offscreenHeight == height)
                return;

            if (screenshotBuffer == 0)
            {
                screenshotBuffer = gl.GenFramebuffer();
                screenshotColorBuffer = gl.GenRenderbuffer();
                screenshotDepthBuffer = gl.GenRenderbuffer();
            }

            gl.BindFramebuffer(FramebufferTarget.Framebuffer, screenshotBuffer);
            gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, screenshotColorBuffer);
            gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.Rgba8, (uint)width, (uint)height);
            gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, RenderbufferTarget.Renderbuffer, screenshotColorBuffer);
            gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, screenshotDepthBuffer);
            gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.Depth24Stencil8, (uint)width, (uint)height);
            gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthStencilAttachment, RenderbufferTarget.Renderbuffer, screenshotDepthBuffer);
            if (gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete)
                throw new InvalidOperationException("The offscreen framebuffer is incomplete.");

            offscreenWidth = width;
            offscreenHeight = height;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmFlush();

        // A driver waiting for the refresh itself can keep a core busy doing it, so a framed window waits on the desktop compositor instead.
        // A borderless one is left to the driver: the compositor may be bypassed there, and the frames would tear.
        private void WaitForRefresh()
        {
            var onCompositor = syncToRefresh && OperatingSystem.IsWindows() && window.WindowBorder != WindowBorder.Hidden;
            var driverSync = syncToRefresh && !onCompositor;
            if (window.VSync != driverSync)
                window.VSync = driverSync;
            if (onCompositor)
                DwmFlush();
        }

        private void OnRender(double deltaTime)
        {
            WaitForRefresh();

            var freqMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            var renderTick0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var renderAlloc0 = GC.GetAllocatedBytesForCurrentThread();
            double tStream = 0, tSky = 0, tTerrain = 0, tOutStatic = 0, tBuildings = 0, tAnim = 0, tTranslucent = 0, tIndoor = 0, tUi = 0;
            lastTerrainDrawCalls = 0;
            objectLayer?.ResetFrameDrawCalls();

            var size = UseOffscreenBuffer ? new Silk.NET.Maths.Vector2D<int>(offscreenWidth, offscreenHeight) : window.FramebufferSize;
            renderFrameCount++;
            // A minimised window has no framebuffer: there is nothing to draw, and the projection would be NaN, which passes every frustum test.
            if (size.X <= 0 || size.Y <= 0)
            {
                if (!options.SkipWorldRender)
                    DrainStreamingUploads(inPortalSpace ? PortalUploadBudgetMs : InWorldUploadBudgetMs);
                return;
            }

            gl.Viewport(0, 0, (uint)size.X, (uint)size.Y);
            // set every frame: a mod drawing to a render target clears with its own colour
            gl.ClearColor(0f, 0f, 0f, 1f);
            gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit | ClearBufferMask.StencilBufferBit);

            // before the world, which is drawn where the layout puts the 3D view
            var uiLayoutH = UiViewportSize.Height;
            if (ActiveScreen != null && (ActiveScreen is not HudController hudScreen || hudScreen.ViewportWidth != size.X || hudScreen.ViewportHeight != uiLayoutH))
                ActiveScreen.Layout(size.X, uiLayoutH);

            if (!options.SkipWorldRender)
            {
                var p0 = System.Diagnostics.Stopwatch.GetTimestamp();
                DrainStreamingUploads(inPortalSpace ? PortalUploadBudgetMs : InWorldUploadBudgetMs);
                tStream = (System.Diagnostics.Stopwatch.GetTimestamp() - p0) * freqMs;

                var worldView = WorldViewRect(size.X, size.Y);
                gl.Viewport(worldView.X, size.Y - worldView.Bottom, (uint)worldView.Width, (uint)worldView.Height);
                if (objectLayer != null)
                    objectLayer.ViewportOrigin = (worldView.X, size.Y - worldView.Bottom);
                var aspect = ViewAspect(worldView, size.X, size.Y);
                var vfov = GetVerticalFovRadians(aspect);
                var zNear = TeleportAnim.DefaultZNear;
                if (viewDistanceOverride is float vdist)
                    (vfov, zNear) = TeleportAnim.SetViewDistanceProjection(vdist);
                lastWorldView = worldView;
                // A borderless full screen's size is the desktop's, not one to come back to.
                if (!options.HeadlessWindow && !options.FullScreen && window.WindowBorder != WindowBorder.Hidden
                    && pendingClientSize == null && size.X > 0 && size.Y > 0)
                {
                    worldWidth = size.X;
                    worldHeight = size.Y;
                }

                if (inPortalSpace)
                {
                    lastIndoorVisibility = null;
                    if (worldStreamer == null)
                        PrewarmTerrain(PortalPrewarmMergesPerFrame);
                    objectLayer?.RenderPortalTunnel(portalTunnel, vfov, aspect, zNear, portalRollDegrees);
                }
                else
                {
                    var renderOrigin = followCamera != null && followCamera.ViewerCellId != 0
                        ? RenderOrigin.FromCell(followCamera.ViewerCellId, followCamera.LocalPosition)
                        : RenderOrigin.FromWorld(position);
                    lastRenderOrigin = renderOrigin;
                    var view = Matrix4x4.CreateLookAt(Vector3.Zero, Forward, Up);
                    var projection = ObjectLayer.CreateOpenGlPerspective(vfov, aspect, zNear, 4000f);
                    lastView = view;
                    lastProjection = projection;
                    var viewProjection = view * projection;
                    // Retail multiplies zfar by 4 for the sky pass so wide cloud decks (~16 km) are not clipped.
                    var skyViewProjection = view * ObjectLayer.CreateOpenGlPerspective(vfov, aspect, zNear, 16000f);

                    PortalVisibilityResult indoorVis = null;
                    if (viewerIndoorScene != null)
                    {
                        var sceneBX = (int)(viewerIndoorScene.BlockPrefix >> 24);
                        var sceneBY = (int)(viewerIndoorScene.BlockPrefix >> 16 & 0xFFu);
                        var viewerInScene = new Vector3((renderOrigin.BlockX - sceneBX) * RenderOrigin.BlockLength + renderOrigin.Local.X, (renderOrigin.BlockY - sceneBY) * RenderOrigin.BlockLength + renderOrigin.Local.Y, renderOrigin.Local.Z);
                        var sceneViewProj = Matrix4x4.CreateTranslation(renderOrigin.BlockOffset(sceneBX, sceneBY)) * viewProjection;
                        PortalVisibility.Compute(viewerIndoorScene, viewerInScene, sceneViewProj, viewerIndoorVisScratch);
                        indoorVis = viewerIndoorVisScratch;
                    }
                    lastIndoorVisibility = indoorVis;

                    Vector3? playerRelPos = options.PlayerBody != null
                        ? renderOrigin.ToRelative(options.PlayerBody.CellId, options.PlayerBody.Origin)
                        : null;
                    var isMapMode = followCamera != null && followCamera.Mode == CameraMode.MapMode;
                    if (objectLayer != null)
                    {
                        objectLayer.SuppressFog = isMapMode;
                        objectLayer.SuppressDegrades = isMapMode;
                    }
                    UpdateVisibleLights();
                    objectLayer?.UpdateFrameLights(renderOrigin, playerRelPos);
                    var allEmitters = CollectAllEmitters();
                    var renderOutdoor = !indoorOnly && (indoorVis == null || indoorVis.SeesOutside);
                    outdoorViews.Clear();
                    if (renderOutdoor)
                    {
                        if (indoorVis == null || indoorVis.VisibleOutsidePortals.Count == 0)
                            outdoorViews.Add(ScreenRect.Full);
                        else
                            foreach (var (_, _, doorway) in indoorVis.VisibleOutsidePortals)
                                outdoorViews.Add(doorway);
                    }
                    if (renderOutdoor)
                    {
                        var pSky0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        objectLayer?.RenderSky(skyViewProjection, Vector3.Zero, options.Sky, false, renderOrigin, CollectBeforeSkyEmitters(), fogOverride: skyOverride.Enabled);
                        tSky += (System.Diagnostics.Stopwatch.GetTimestamp() - pSky0) * freqMs;

                        var pTer0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        gl.UseProgram(program);
                        gl.UniformMatrix4(viewProjLocation, 1, false, (float*)&viewProjection);
                        var forward = Forward;
                        gl.Uniform3(forwardLocation, forward.X, forward.Y, forward.Z);
                        gl.Uniform1(brightnessScaleLocation, brightnessScale);
                        gl.Uniform1(lodBiasLocation, sharpFiltering ? ObjectLayer.SharpLodBias : 0f);
                        SetSkyUniforms();
                        gl.ActiveTexture(TextureUnit.Texture0);

                        // Merge or enqueue nearest-to-camera blocks first so the ground beneath the player never waits behind distant blocks.
                        var budget = options.ScreenshotPath != null ? int.MaxValue : MergesPerFrame;
                        FillFrustumPlanes(viewProjection, frustumPlanes);
                        PopulateSortedBlocks(renderOrigin);
                        visibleBlocks.Clear();
                        blocksInView.Clear();
                        var culled = 0;
                        var waiting = 0;
                        var clock = options.Verbose && !reported ? System.Diagnostics.Stopwatch.StartNew() : null;
                        for (var i = 0; i < sortedBlocks.Count; i++)
                        {
                            var block = sortedBlocks[i];
                            var inView = InFrustum(frustumPlanes, block, renderOrigin);
                            if (inView)
                                blocksInView.Add((block.BlockX, block.BlockY));

                            if (!inView)
                                culled++;
                            else if (worldStreamer != null)
                            {
                                var cache = block.Coarse ? coarseCache : fullCache;
                                missingSurfacesScratch.Clear();
                                if (cache.TouchOrCollectMissing(block.Surfaces, missingSurfacesScratch))
                                    visibleBlocks.Add(block);
                                else
                                {
                                    var priority = (block.Coarse ? 200 : 20) + i;
                                    for (var j = 0; j < missingSurfacesScratch.Count && cache.HasFreeLayer; j++)
                                        worldStreamer.EnqueueSurface(block.Coarse, missingSurfacesScratch[j], cache.Size, priority);
                                    waiting++;
                                }
                            }
                            else if (!(block.Coarse ? coarseCache : fullCache).Ensure(block.Surfaces, ref budget))
                                waiting++;
                            else
                                visibleBlocks.Add(block);
                        }

                        fullCache.Flush();
                        coarseCache.Flush();
                        gl.ActiveTexture(TextureUnit.Texture1);
                        gl.BindTexture(TextureTarget.Texture2D, detailTexture);
                        gl.ActiveTexture(TextureUnit.Texture0);

                        for (var i = 0; i < visibleBlocks.Count; i++)
                        {
                            var block = visibleBlocks[i];
                            var cache = block.Coarse ? coarseCache : fullCache;
                            var offset = renderOrigin.BlockOffset(block.BlockX, block.BlockY);
                            gl.Uniform3(blockOffsetLocation, offset.X, offset.Y, offset.Z);
                            gl.Uniform1(detailEnabledLocation, hasDetail && !block.Coarse ? 1 : 0);
                            gl.BindTexture(TextureTarget.Texture2DArray, cache.Array);
                            gl.ActiveTexture(TextureUnit.Texture2);
                            gl.BindTexture(TextureTarget.Texture1D, cache.SlotMap);
                            gl.ActiveTexture(TextureUnit.Texture3);
                            gl.BindTexture(TextureTarget.Texture2DArray, cache.Array);
                            gl.BindSampler(3, cache.WrapSampler);
                            gl.ActiveTexture(TextureUnit.Texture0);
                            gl.BindVertexArray(block.Vao);
                            gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)block.Count);
                        }
                        gl.BindSampler(3, 0);
                        lastTerrainDrawCalls = visibleBlocks.Count;
                        tTerrain = (System.Diagnostics.Stopwatch.GetTimestamp() - pTer0) * freqMs;

                        if (options.Verbose && !reported)
                        {
                            reported = true;
                            Console.WriteLine($"first frame: {visibleBlocks.Count} blocks drawn, {culled} outside the view, {waiting} waiting for textures; {fullCache.Merges} full and {coarseCache.Merges} coarse surfaces merged and uploaded in {clock?.ElapsedMilliseconds ?? 0} ms, {(fullCache.Merges * (long)builder.MergeSize * builder.MergeSize + coarseCache.Merges * (long)Math.Max(8, builder.MergeSize / 4) * Math.Max(8, builder.MergeSize / 4)) * 4 / 1048576} MB resident");
                        }

                        HashSet<uint> skipBuildingCells = null;
                        if (viewerIndoorScene != null)
                        {
                            skipBuildingCellsScratch.Clear();
                            foreach (var cellKey in viewerIndoorScene.Cells.Keys)
                                skipBuildingCellsScratch.Add(cellKey);
                            skipBuildingCells = skipBuildingCellsScratch;
                        }

                        // Draw outdoor static shells before building portal interiors, then dynamic objects, translucency, particles, and after-sky weather (only when the viewer is outside).
                        var pSt0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        objectLayer?.RenderOutdoorStatic(viewProjection, renderOrigin, options.Sky, outdoorAnimFilter, frustumPlanes);
                        tOutStatic = (System.Diagnostics.Stopwatch.GetTimestamp() - pSt0) * freqMs;

                        var pBld0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        var outdoorBuildingPortalsDrawn = objectLayer != null && objectLayer.RenderOutdoorBuildingInteriors(viewProjection, renderOrigin, options.Sky, retainedIndoorFog, worldView.Width, worldView.Height, skipBuildingCells, allEmitters, frustumPlanes);
                        tBuildings = (System.Diagnostics.Stopwatch.GetTimestamp() - pBld0) * freqMs;

                        var pAnim0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        objectLayer?.RenderOutdoorLive(viewProjection, renderOrigin, options.Sky, outdoorAnimFilter, frustumPlanes);
                        tAnim = (System.Diagnostics.Stopwatch.GetTimestamp() - pAnim0) * freqMs;

                        var pTr0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        objectLayer?.RenderOutdoorTranslucent(viewProjection, renderOrigin, options.Sky, allEmitters, outdoorParticleFilter);
                        tTranslucent = (System.Diagnostics.Stopwatch.GetTimestamp() - pTr0) * freqMs;

                        if (PlayerOutside)
                        {
                            var pSky1 = System.Diagnostics.Stopwatch.GetTimestamp();
                            objectLayer?.RenderSky(skyViewProjection, Vector3.Zero, options.Sky, true, renderOrigin, fogOverride: skyOverride.Enabled);
                            tSky += (System.Diagnostics.Stopwatch.GetTimestamp() - pSky1) * freqMs;
                        }

                        var pTr1 = System.Diagnostics.Stopwatch.GetTimestamp();
                        objectLayer?.RenderOutdoorLastTranslucent(viewProjection, renderOrigin, options.Sky);
                        tTranslucent += (System.Diagnostics.Stopwatch.GetTimestamp() - pTr1) * freqMs;

                        if (viewerIndoorScene != null)
                        {
                            var pInd0 = System.Diagnostics.Stopwatch.GetTimestamp();
                            // Clear Z only when an outdoor building portal drew or the interior has explicit non-dummy doorway/window outside portals, preserving foreground outdoor depth on open-air SeenOutside balconies/courtyards.
                            var hasNonDummyOutsidePortal = false;
                            if (indoorVis != null)
                                for (var i = 0; i < indoorVis.VisibleOutsidePortals.Count; i++)
                                    if (!indoorVis.VisibleOutsidePortals[i].Portal.IsCellBoundaryDummy)
                                    {
                                        hasNonDummyOutsidePortal = true;
                                        break;
                                    }

                            if (outdoorBuildingPortalsDrawn || hasNonDummyOutsidePortal)
                                gl.Clear(ClearBufferMask.DepthBufferBit);

                            objectLayer?.RenderViewerIndoorScene(viewProjection, renderOrigin, options.Sky, retainedIndoorFog, indoorOnly, worldView.Width, worldView.Height, indoorVis, allEmitters);
                            tIndoor = (System.Diagnostics.Stopwatch.GetTimestamp() - pInd0) * freqMs;
                        }
                    }
                    else if (viewerIndoorScene != null)
                    {
                        var pInd0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        objectLayer?.RenderViewerIndoorScene(viewProjection, renderOrigin, options.Sky, retainedIndoorFog, indoorOnly, worldView.Width, worldView.Height, indoorVis, allEmitters);
                        tIndoor = (System.Diagnostics.Stopwatch.GetTimestamp() - pInd0) * freqMs;
                    }

                    if (options.OnWorldOverlayRender != null)
                    {
                        worldOverlayLayer ??= new WorldOverlayLayer(gl);
                        worldOverlayLayer.Clear();
                        options.OnWorldOverlayRender(worldOverlayLayer, renderOrigin);
                        if (worldOverlayLayer.HasGeometry)
                            worldOverlayLayer.Render(in viewProjection);
                    }
                }

                gl.Viewport(0, 0, (uint)size.X, (uint)size.Y);
            }

            if (!uiHidden && ActiveScreen != null && uiLayer != null)
            {
                var pUi0 = System.Diagnostics.Stopwatch.GetTimestamp();
                ActiveScreen.BuildDrawList(uiDrawList, cachedUiGetTextureSize, null, cachedUiResolveIcon);
                if (ActiveScreen is CharGenController cg)
                    SetCharacterPreview(cg.GetPreviewState());
                options.OnModUiBuild?.Invoke(uiDrawList, cachedUiGetTextureSize, null, size.X, uiLayoutH);
                inlineViewportW = size.X;
                inlineViewportH = size.Y;
                uiLayer.Render(uiDrawList, size.X, size.Y, cachedRenderInlineViewport);
                tUi = (System.Diagnostics.Stopwatch.GetTimestamp() - pUi0) * freqMs;
            }

            if (!inPortalSpace && !options.SkipWorldRender)
            {
                var totalMs = (System.Diagnostics.Stopwatch.GetTimestamp() - renderTick0) * freqMs;
                var renderAlloc = Math.Max(0L, GC.GetAllocatedBytesForCurrentThread() - renderAlloc0);
                profUpdateMs[profCursor] = lastUpdateMs;
                profStreamMs[profCursor] = tStream;
                profSkyMs[profCursor] = tSky;
                profTerrainMs[profCursor] = tTerrain;
                profOutdoorStaticMs[profCursor] = tOutStatic;
                profBuildingsMs[profCursor] = tBuildings;
                profAnimatedMs[profCursor] = tAnim;
                profTranslucentMs[profCursor] = tTranslucent;
                profIndoorMs[profCursor] = tIndoor;
                profUiMs[profCursor] = tUi;
                profTotalRenderMs[profCursor] = totalMs;
                profAllocKb[profCursor] = (lastUpdateAllocBytes + renderAlloc) / 1024.0;
                profUpdateAllocKb[profCursor] = lastUpdateAllocBytes / 1024.0;
                profRenderAllocKb[profCursor] = renderAlloc / 1024.0;
                profCursor = (profCursor + 1) % ProfileWindowSize;
                if (profCount < ProfileWindowSize)
                    profCount++;
            }

            if (!uiHidden && characterPreview.Visible && characterPreview.InlineElementId == 0 && previewCharacter != null && objectLayer != null)
            {
                var vp = characterPreview.Viewport.Intersect(new UiRect(0, 0, size.X, size.Y));
                if (vp.Width > 0 && vp.Height > 0)
                    RenderCharacterPreviewRegion(previewCharacter, previewBackground, characterPreview, vp, vp, size.X, size.Y);
            }

            if (options.ScreenshotPath != null && !screenshotTaken)
            {
                screenshotTaken = true;
                SaveScreenshot(options.ScreenshotPath, size.X, size.Y);
                window.Close();
            }
            else if (pendingScreenshotPath != null)
            {
                var path = pendingScreenshotPath;
                pendingScreenshotPath = null;
                SaveScreenshot(path, size.X, size.Y);
                if (path == announcedScreenshotPath)
                {
                    announcedScreenshotPath = null;
                    // retail: ClientUISystem::OnAction
                    options.Hud?.AddChatMessage($"Screenshot saved to file '{path}'", type: (ChatMessageType)ChatManager.TransientNoticeChannel);
                }
            }

            if (burstRemaining > 0)
            {
                SaveScreenshot(Path.Combine(burstDirectory, $"frame_{burstIndex:D3}.png"), size.X, size.Y);
                WriteBurstTelemetryRow(deltaTime);
                burstIndex++;
                burstRemaining--;
                if (burstRemaining == 0)
                {
                    burstCsv?.Dispose();
                    burstCsv = null;
                    if (burstCloseOnComplete)
                        window.Close();
                }
            }
        }

        private void RenderInlineUiViewport(UiViewportSlot slot, int viewportW, int viewportH)
        {
            if (objectLayer == null || !inlinePreviews.TryGetValue(slot.ElementId, out var entry) || !entry.State.Visible || entry.Character == null)
                return;

            var clip = slot.Clip.Intersect(new UiRect(0, 0, viewportW, viewportH));
            if (clip.Width <= 0 || clip.Height <= 0 || slot.Bounds.Width <= 0 || slot.Bounds.Height <= 0)
                return;

            RenderCharacterPreviewRegion(entry.Character, entry.Background, entry.State, slot.Bounds, clip, viewportW, viewportH);
        }

        private void RenderCharacterPreviewRegion(AnimatedObject character, AnimatedObject background, CharacterPreviewState state, UiRect bounds, UiRect clip, int viewportW, int viewportH)
        {
            gl.Enable(EnableCap.ScissorTest);
            gl.Scissor(clip.X, viewportH - clip.Bottom, (uint)clip.Width, (uint)clip.Height);
            gl.Viewport(bounds.X, viewportH - bounds.Bottom, (uint)bounds.Width, (uint)bounds.Height);
            gl.Clear(ClearBufferMask.DepthBufferBit);

            var previewAspect = (float)bounds.Width / Math.Max(1, bounds.Height);
            if (character != null)
            {
                character.FlashedParts = state.FlashedParts;
                character.FlashedPartsBright = state.FlashedPartsBright;
            }
            objectLayer.RenderCharacterPreview(character, background, state.CameraPosition, state.HeadingDegrees, 45f * (MathF.PI / 180f), previewAspect, sharp: state.InlineElementId != HudController.ExamineCreatureViewportElementId);

            gl.Disable(EnableCap.ScissorTest);
            gl.Viewport(0, 0, (uint)viewportW, (uint)viewportH);
        }

        private void WriteBurstTelemetryRow(double deltaTime)
        {
            if (burstCsv == null)
                return;

            gl.GetFramebufferAttachmentParameter(GLEnum.Framebuffer, GLEnum.Depth, GLEnum.FramebufferAttachmentDepthSize, out var depthBits);
            var pb = options.PlayerBody;
            var pv = options.PlayerVisual;
            var pPos = pb != null ? pb.Origin : Vector3.Zero;
            var pRot = pb != null ? pb.Orientation : Quaternion.Identity;
            var cPos = followCamera != null ? followCamera.LocalPosition : position;
            var fwd = Forward;
            var dist = followCamera != null ? followCamera.DistanceToPivot : 0f;
            var animFrame = pv != null ? pv.Sequencer.CurrentFrameIndex : -1;
            var p0 = pv != null ? pv.GetPartWorldPose(0, pPos, pRot, pv.Scale).Origin : Vector3.Zero;
            var p9 = pv != null ? pv.GetPartWorldPose(9, pPos, pRot, pv.Scale).Origin : Vector3.Zero;
            burstCsv.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "{0},{1:F6},{2:F6},{3},{4:F6},{5:F6},{6:F6},{7:F6},{8:F6},{9:F6},{10:F6},{11:F6},{12:F6},{13:F6},{14:F6},{15:F6},{16:F6},{17:F6},{18},{19:F6},{20:F6},{21:F6},{22:F6},{23:F6},{24:F6}",
                burstIndex, elapsedSeconds, deltaTime, depthBits,
                pPos.X, pPos.Y, pPos.Z, pRot.X, pRot.Y, pRot.Z, pRot.W,
                cPos.X, cPos.Y, cPos.Z, fwd.X, fwd.Y, fwd.Z, dist, animFrame,
                p0.X, p0.Y, p0.Z, p9.X, p9.Y, p9.Z));
        }

        private static void CollectAnimatedEmitters(List<ParticleEmitter> list, AnimatedObject obj)
        {
            if (obj == null)
                return;

            AddEmitters(list, obj.ScriptRunner);
            foreach (var child in obj.Children)
                CollectAnimatedEmitters(list, child.Child);
        }

        private static void AddEmitters(List<ParticleEmitter> list, PhysicsScriptRunner runner)
        {
            if (runner == null)
                return;

            var emitters = runner.Emitters;
            for (var i = 0; i < emitters.Count; i++)
                list.Add(emitters[i]);
        }

        // Six normalized planes of the OpenGL NDC [-1, +1] view frustum (a, b, c, d with normal pointing in), from the row-vector view projection.
        private static void FillFrustumPlanes(Matrix4x4 m, Vector4[] planes) => FillFrustumPlanes(m, planes, ScreenRect.Full);

        // the same, through a part of the screen
        private static void FillFrustumPlanes(Matrix4x4 m, Vector4[] planes, in ScreenRect view)
        {
            var w = new Vector4(m.M14, m.M24, m.M34, m.M44);
            var x = new Vector4(m.M11, m.M21, m.M31, m.M41);
            var y = new Vector4(m.M12, m.M22, m.M32, m.M42);
            var z = new Vector4(m.M13, m.M23, m.M33, m.M43);
            planes[0] = NormalizePlane(x - view.MinX * w);
            planes[1] = NormalizePlane(view.MaxX * w - x);
            planes[2] = NormalizePlane(y - view.MinY * w);
            planes[3] = NormalizePlane(view.MaxY * w - y);
            planes[4] = NormalizePlane(w + z);
            planes[5] = NormalizePlane(w - z);
        }

        private static Vector4 NormalizePlane(Vector4 p)
        {
            var len = MathF.Sqrt(p.X * p.X + p.Y * p.Y + p.Z * p.Z);
            return len > 1e-6f ? p / len : p;
        }

        private static bool InFrustum(Vector4[] planes, DrawBlock block, RenderOrigin origin)
        {
            var offset = origin.BlockOffset(block.BlockX, block.BlockY);
            return InFrustum(planes, block.Min + offset, block.Max + offset);
        }

        // retail: CLandCell::IsInView, by the views last drawn, one for each way out seen from indoors. LScape::landcell_check takes the cell's
        // column from under the block's lowest ground to well above its highest, and the whole block where the ground is coarse.
        private bool IsLandCellInView(Vector3 world)
        {
            if (outdoorViews.Count == 0)
                return false;

            var at = RenderOrigin.FromWorld(world);
            if (!terrainBlocks.TryGetValue((at.BlockX, at.BlockY), out var block))
                return true;

            var min = block.Min;
            var max = block.Max;
            if (!block.Coarse)
            {
                min.X = MathF.Floor(at.Local.X / TerrainBuilder.CellLength) * TerrainBuilder.CellLength;
                min.Y = MathF.Floor(at.Local.Y / TerrainBuilder.CellLength) * TerrainBuilder.CellLength;
                max.X = min.X + TerrainBuilder.CellLength;
                max.Y = min.Y + TerrainBuilder.CellLength;
            }
            min.Z -= 1f;
            max.Z += 200f;

            var offset = lastRenderOrigin.BlockOffset(block.BlockX, block.BlockY);
            foreach (var view in outdoorViews)
            {
                FillFrustumPlanes(lastView * lastProjection, landViewPlanes, view);
                if (InFrustum(landViewPlanes, min + offset, max + offset))
                    return true;
            }

            return false;
        }

        private static bool InFrustum(Vector4[] planes, Vector3 min, Vector3 max)
        {
            for (var i = 0; i < planes.Length; i++)
            {
                var plane = planes[i];
                var x = plane.X >= 0 ? max.X : min.X;
                var y = plane.Y >= 0 ? max.Y : min.Y;
                var z = plane.Z >= 0 ? max.Z : min.Z;
                if (plane.X * x + plane.Y * y + plane.Z * z + plane.W < 0)
                    return false;
            }

            return true;
        }

        private void SetSkyUniforms()
        {
            var sky = options.Sky;
            var ambient = sky.AmbientColor * sky.AmbientLevel;
            var isMapMode = followCamera != null && followCamera.Mode == CameraMode.MapMode;
            gl.Uniform3(sunVectorLocation, sky.SunVector.X, sky.SunVector.Y, sky.SunVector.Z);
            gl.Uniform3(sunColorLocation, sky.SunColor.X, sky.SunColor.Y, sky.SunColor.Z);
            gl.Uniform3(ambientLocation, ambient.X, ambient.Y, ambient.Z);
            gl.Uniform2(fogRangeLocation, sky.FogStart, sky.FogEnabled && !userFogDisabled && !isMapMode ? sky.FogEnd : 0f);
            gl.Uniform3(fogColorLocation, sky.FogColor.X, sky.FogColor.Y, sky.FogColor.Z);
        }

        private void SaveScreenshot(string path, int width, int height)
        {
            if (width == 0 || height == 0)
                throw new InvalidOperationException("The framebuffer is empty, so there is no screenshot to take.");

            var pixels = new byte[width * height * 4];
            fixed (byte* p = pixels)
                gl.ReadPixels(0, 0, (uint)width, (uint)height, PixelFormat.Rgba, PixelType.UnsignedByte, p);

            var flipped = new byte[pixels.Length];
            for (var y = 0; y < height; y++)
            {
                var srcRow = (height - 1 - y) * width * 4;
                var dstRow = y * width * 4;
                Array.Copy(pixels, srcRow, flipped, dstRow, width * 4);
                for (var x = 3; x < width * 4; x += 4)
                    flipped[dstRow + x] = 255;
            }

            if (path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
            {
                using var stream = File.Create(path);
                new ImageWriter().WriteJpg(flipped, width, height, ColorComponents.RedGreenBlueAlpha, stream, 90);
            }
            else
                PngWriter.Save(path, width, height, flipped);
        }
    }
}
