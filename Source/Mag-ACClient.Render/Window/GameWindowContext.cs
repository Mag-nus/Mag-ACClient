using System;
using System.Collections.Generic;
using System.Numerics;

using Silk.NET.Input;
using ACE.Entity.Enum;

using Mag_ACClient.Assets;
using Mag_ACClient.Mods;
using Mag_ACClient.Physics;
using Mag_ACClient.UI;

namespace Mag_ACClient.Render
{
    /// <summary>
    /// Network-free control handle passed to <see cref="GameWindowOptions"/> host callbacks.
    /// </summary>
    public sealed class GameWindowContext
    {
        private readonly GameWindow viewer;

        internal GameWindowContext(GameWindow viewer)
        {
            this.viewer = viewer;
        }

        public Vector3 CameraPosition => viewer.CameraPosition;
        public Vector3 CameraForward => viewer.CameraForward;
        public uint CameraCell => viewer.CurrentCameraCell;
        public float DegradeBias => viewer.DegradeBias;
        public Quaternion CameraOrientation => viewer.CurrentCameraOrientation;
        public float FieldOfViewDegrees => viewer.CurrentFieldOfViewDegrees;
        public SkyState CurrentSky => viewer.CurrentSkyState;
        public int? SkyGroup => viewer.CurrentSkyGroup;
        public float SkyTime => viewer.CurrentSkyTime;
        public bool UiHidden
        {
            get => viewer.UiHidden;
            set => viewer.UiHidden = value;
        }
        public double ElapsedSeconds => viewer.ElapsedSeconds;
        public double LastInputSeconds => viewer.LastInputSeconds;
        public bool IsFirstPerson => viewer.IsFirstPerson;
        public bool InPortalSpace => viewer.InPortalSpace;
        public bool IsWindowFocused => viewer.IsWindowFocused;
        public (int X, int Y) MousePosition => viewer.MousePosition;
        public ModKeyModifiers HeldModifiers => viewer.HeldModifiers;
        public void SetWindowTitle(string title) => viewer.SetWindowTitle(title);
        public float GameViewDistance => viewer.GetGameViewDistance();
        public uint PortalAnimFrame => viewer.PortalAnimFrame;
        public bool HasPendingTerrainMerges => viewer.HasPendingTerrainMerges;
        public bool HasPendingWorldLoad => viewer.HasPendingWorldLoad;
        public IUiScreen ActiveScreen => viewer.ActiveScreen;
        public (int Width, int Height) ViewportSize => viewer.ViewportSize;
        public (int Width, int Height) UiViewportSize => viewer.UiViewportSize;
        public UiRect WorldView => viewer.LastWorldView;
        public bool HasPendingScreenshot => viewer.HasPendingScreenshot;
        public long RenderFrameCount => viewer.RenderFrameCount;

        public (int Width, int Height) GetUiTextureSize(uint textureId) =>
            viewer.GetUiTextureSize(textureId);

        public uint UploadDynamicTexture(uint existingId, int width, int height, byte[] rgba) =>
            viewer.UploadDynamicTexture(existingId, width, height, rgba);

        public void ReleaseDynamicTexture(uint textureId) =>
            viewer.ReleaseDynamicTexture(textureId);

        public uint CreateRenderTarget(int width, int height) =>
            viewer.CreateRenderTarget(width, height);

        public void RenderToTarget(uint targetTextureId, UiDrawList drawList, UiColor? clearColor = null) =>
            viewer.RenderToTarget(targetTextureId, drawList, clearColor);

        public string GetClipboardText() => viewer.GetClipboardText();
        public void SetClipboardText(string text) => viewer.SetClipboardText(text);

        public Matrix4x4 ViewMatrix => viewer.LastViewMatrix;
        public Matrix4x4 ProjectionMatrix => viewer.LastProjectionMatrix;

        public bool TryProjectWorldToScreen(Vector3 worldPos, out Vector2 screenPos, out float ndcDepth) =>
            viewer.TryProjectWorldToScreen(worldPos, out screenPos, out ndcDepth);

        public bool DispatchRightClick(int x, int y) =>
            viewer.DispatchRightClick(x, y);

        public bool DispatchSpecialKey(string keyName) =>
            viewer.DispatchSpecialKey(keyName);

        public void TypeChar(char c) =>
            viewer.TypeChar(c);

        public bool SetAutomationKey(string keyName, bool down) =>
            viewer.SetAutomationKey(keyName, down);

        public void MoveAutomationMouse(int x, int y) =>
            viewer.MoveAutomationMouse(x, y);

        public void SetAutomationButton(MouseButton button, bool down) =>
            viewer.SetAutomationButton(button, down);

        public void TurnAutomationWheel(float notches) =>
            viewer.TurnAutomationWheel(notches);

        public void SetScreen(IUiScreen screen, bool renderWorld, HudController activeHud = null) =>
            viewer.SetActiveScreen(screen, renderWorld, activeHud);

        public void SetPortalSpace(bool active) =>
            viewer.SetPortalSpace(active);

        public void SetPortalTransition(bool portalSpaceVisible, float? viewDistanceOverride, float rollDegrees) =>
            viewer.SetPortalTransition(portalSpaceVisible, viewDistanceOverride, rollDegrees);

        public void StartPortalTunnelAnimation() =>
            viewer.StartPortalTunnelAnimation();

        public void ClearPortalTunnelAnimation() =>
            viewer.ClearPortalTunnelAnimation();

        public void SetCharacterPreview(CharacterPreviewState preview) =>
            viewer.SetCharacterPreview(preview);

        public void SetInlineCharacterPreview(uint elementId, CharacterPreviewState preview) =>
            viewer.SetInlineCharacterPreview(elementId, preview);

        public void ResetWorld() =>
            viewer.ResetWorld();

        public bool IsObjectAdmittedInScene(AnimatedObject obj) =>
            viewer.IsObjectAdmittedInScene(obj);

        public TargetIndicatorState ProjectTargetIndicator(Vector3 worldCenter, float worldRadius, UiColor tint) =>
            viewer.ProjectTargetIndicator(worldCenter, worldRadius, tint);

        public (Vector3 Origin, Vector3 Direction) ScreenPointToWorldRay(int x, int y) =>
            viewer.ScreenPointToWorldRay(x, y);

        public void TrackTarget(Vector3? point) =>
            viewer.TrackTarget(point);

        public void StreamWorldAround(uint cellId, Vector3 worldOrigin) =>
            viewer.StreamWorldAround(cellId, worldOrigin);

        public void SetPlayer(PhysicsBody body, AnimatedObject visual) =>
            viewer.SetPlayer(body, visual);

        public void UpdateMovementStats(uint runSkill, uint jumpSkill, int currentStamina, float burdenLoad, MotionStance stance, bool runByDefault) =>
            viewer.UpdateMovementStats(runSkill, jumpSkill, currentStamina, burdenLoad, stance, runByDefault);

        public void SyncPlayerPosition(PhysicsBody body) =>
            viewer.SyncPlayerPosition(body);

        public void ResetPlayerMovementAndCamera(PhysicsBody body) =>
            viewer.ResetPlayerMovementAndCamera(body);

        public void ReseedCameraIfFar(PhysicsBody body, Vector3 previousWorldOrigin, bool indoor) =>
            viewer.ReseedCameraIfFar(body, previousWorldOrigin, indoor);

        public void SyncAnimatedObjects(IEnumerable<AnimatedObject> liveObjects) =>
            viewer.SyncAnimatedObjects(liveObjects);

        public void UpdateSky(int dayGroup, float timeOfDay, float? lightingTimeOfDay = null) =>
            viewer.UpdateSky(dayGroup, timeOfDay, lightingTimeOfDay);

        public void SetSkyOverride(SkyOverrideState ov) =>
            viewer.SetSkyOverride(ov);

        public void SetDistanceFogDisabled(bool disabled) =>
            viewer.SetDistanceFogDisabled(disabled);

        public void SetWeatherEnabled(bool enabled) =>
            viewer.SetWeatherEnabled(enabled);

        public void PlaySoundWave(uint waveId, float volume = 1f, Vector3? position = null) =>
            viewer.PlaySoundWave(waveId, volume, position);

        public int PlayUiWaveHandle(uint waveId, float volume = 1f) =>
            viewer.PlayUiWaveHandle(waveId, volume);

        public int PlayRawAudio(byte[] pcmData, ushort formatTag, ushort channels, int sampleRate, ushort bitsPerSample, float volume = 1f) =>
            viewer.PlayRawAudio(pcmData, formatTag, channels, sampleRate, bitsPerSample, volume);

        public void StopAudioVoice(int voiceHandle) =>
            viewer.StopAudioVoice(voiceHandle);

        public void PlaySoundEvent(uint soundTableId, Sound soundType, Vector3? position, float volume) =>
            viewer.PlaySoundEvent(soundTableId, soundType, position, volume);

        public void PlaySoundTable(uint soundTableId, Sound soundType, Vector3? position = null) =>
            viewer.PlaySoundTable(soundTableId, soundType, position);

        public void PlayPortalEnter() =>
            viewer.PlayPortalEnter();

        public void PlayPortalExit() =>
            viewer.PlayPortalExit();

        public void PlayEnvironSound(int environId) =>
            viewer.PlayEnvironSound(environId);

        public void UpdateAmbientAudio(uint cellId, Vector3 playerPos, double dt) =>
            viewer.UpdateAmbientAudio(cellId, playerPos, dt);

        public void HoldAmbientAudio(double dt) =>
            viewer.HoldAmbientAudio(dt);

        public void WireObjectAudio(AnimatedObject anim) =>
            viewer.WireAnimatedAudio(anim);

        public void StopAmbientAudio() =>
            viewer.StopAmbientAudio();

        public void ApplyPreferences(ClientPreferencesStore prefs) =>
            viewer.ApplyPreferences(prefs);

        public uint CursorTextureId => viewer.CursorTextureId;

        public void SetCursor(uint textureId, int hotspotX, int hotspotY) =>
            viewer.SetCursor(textureId, hotspotX, hotspotY);

        public void PlayUiSound(uint tableOrWaveId, uint soundType) =>
            viewer.PlayUiSound(tableOrWaveId, soundType);

        public RenderResourceSnapshot GetResourceSnapshot() =>
            viewer.GetResourceSnapshot();

        public FrameProfileSnapshot GetFrameProfileSnapshot() =>
            viewer.GetFrameProfileSnapshot();

        public void ResetFrameProfile() =>
            viewer.ResetFrameProfile();

        public void RequestScreenshot(string path) =>
            viewer.RequestScreenshot(path);

        public void StartCaptureBurst(string directory, int frameCount, bool closeWhenDone = false) =>
            viewer.StartCaptureBurst(directory, frameCount, closeWhenDone);

        public void Close() =>
            viewer.RequestClose();
    }
}
