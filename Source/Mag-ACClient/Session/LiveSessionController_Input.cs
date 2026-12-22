using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.DatLoader;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages.GameActions;

using Mag_ACClient.Assets;
using Mag_ACClient.Core;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Physics;
using Mag_ACClient.Render;
using Mag_ACClient.UI;

namespace Mag_ACClient
{
    public sealed partial class LiveSessionController
    {
        private void ResetHostInputTracking()
        {
            lastHostInput = default;
            hadHostFocus = true;
            jumpCancelledWhileHeld = false;
            lastMouseTurnCmd = MotionCommand.Invalid;
            lastMouseTurnSpeed = 0f;
        }

        private bool OnViewerSweep(Vector3 pivotWorld, Vector3 soughtWorld, Quaternion soughtOrientation, float radius, out Vector3 realizedWorld, out uint realizedCellId)
        {
            if (phase == Phase.InWorld && client != null && client.Motion.IsAvailable)
                return client.Motion.SweepViewer(pivotWorld, soughtWorld, soughtOrientation, radius, out realizedWorld, out realizedCellId);

            realizedWorld = soughtWorld;
            realizedCellId = 0;
            return false;
        }

        private bool OnLocalViewerSweep(uint pivotCellId, Vector3 pivotLocal, Vector3 soughtLocal, Quaternion soughtOrientation, float radius, out Vector3 realizedLocal, out uint realizedCellId)
        {
            if (phase == Phase.InWorld && client != null && client.Motion.IsAvailable)
                return client.Motion.SweepViewerLocal(pivotCellId, pivotLocal, soughtLocal, soughtOrientation, radius, out realizedLocal, out realizedCellId);

            realizedLocal = soughtLocal;
            realizedCellId = 0;
            return false;
        }

        private void OnHostPlayerInput(HostPlayerInput input)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || client.Session.State != ClientSessionState.InWorld || client.Session.IsTeleporting || !client.Motion.IsAvailable)
            {
                if (hadHostFocus && client != null && client.Motion.IsAvailable)
                {
                    client.Motion.SetMouseLeft(false);
                    client.Motion.SetMouseLook(false, MotionCommand.Invalid, 0f, false);
                    client.Motion.LoseKeyboardFocus();
                    ResetHostInputTracking();
                    hadHostFocus = false;
                }
                return;
            }

            if (!input.HasKeyboardFocus)
            {
                if (hadHostFocus)
                {
                    client.Motion.SetMouseLeft(false);
                    client.Motion.SetMouseLook(false, MotionCommand.Invalid, 0f, false);
                    client.Motion.LoseKeyboardFocus();
                    ResetHostInputTracking();
                    hadHostFocus = false;
                }
                return;
            }

            hadHostFocus = true;

            if (input.CancelJumpPressed)
            {
                client.Motion.CancelJump();
                if (input.JumpHeld)
                    jumpCancelledWhileHeld = true;
            }

            if (input.HoldRun != lastHostInput.HoldRun)
                client.Motion.SetKey(MotionCommand.HoldRun, input.HoldRun);
            if (input.HoldSidestep != lastHostInput.HoldSidestep)
                client.Motion.SetKey(MotionCommand.HoldSidestep, input.HoldSidestep);

            if (input.WalkForward != lastHostInput.WalkForward)
                client.Motion.SetKey(MotionCommand.WalkForward, input.WalkForward);
            if (input.WalkBackwards != lastHostInput.WalkBackwards)
                client.Motion.SetKey(MotionCommand.WalkBackwards, input.WalkBackwards);
            if (input.TurnLeft != lastHostInput.TurnLeft)
                client.Motion.SetKey(MotionCommand.TurnLeft, input.TurnLeft);
            if (input.TurnRight != lastHostInput.TurnRight)
                client.Motion.SetKey(MotionCommand.TurnRight, input.TurnRight);
            if (input.SideStepLeft != lastHostInput.SideStepLeft)
                client.Motion.SetKey(MotionCommand.SideStepLeft, input.SideStepLeft);
            if (input.SideStepRight != lastHostInput.SideStepRight)
                client.Motion.SetKey(MotionCommand.SideStepRight, input.SideStepRight);

            if (input.ToggleAutoRunPressed)
                client.Motion.SetKey(MotionCommand.AutoRun, true);
            if (input.StopMovementPressed)
                client.Motion.SetKey(MotionCommand.Ready, true);

            var run = client.Character.HasOption(CharacterOptions1.ToggleRun) ^ input.HoldRun;
            var mouseTurnCmd = input.MouseLookActive && MathF.Abs(input.MouseTurnSpeed) >= 0.02f
                ? (input.MouseTurnSpeed > 0f ? MotionCommand.TurnRight : MotionCommand.TurnLeft)
                : MotionCommand.Invalid;
            var mouseTurnMag = mouseTurnCmd != MotionCommand.Invalid ? Math.Clamp(MathF.Abs(input.MouseTurnSpeed), 0.02f, 1.5f) : 0f;

            if (input.MouseLookActive != lastHostInput.MouseLookActive
                || mouseTurnCmd != lastMouseTurnCmd
                || MathF.Abs(mouseTurnMag - lastMouseTurnSpeed) > 1e-3f)
            {
                client.Motion.SetMouseLook(input.MouseLookActive, mouseTurnCmd, mouseTurnMag, run);
                lastMouseTurnCmd = mouseTurnCmd;
                lastMouseTurnSpeed = mouseTurnMag;
            }

            if (input.MouseLeftDown != lastHostInput.MouseLeftDown)
                client.Motion.SetMouseLeft(input.MouseLeftDown);

            if (input.JumpHeld && !lastHostInput.JumpHeld)
            {
                jumpCancelledWhileHeld = false;
                client.Motion.BeginJump();
            }
            else if (!input.JumpHeld && lastHostInput.JumpHeld)
            {
                if (!jumpCancelledWhileHeld)
                    client.Motion.CompleteJump();
                jumpCancelledWhileHeld = false;
            }

            lastHostInput = input;
        }

        private void OnWorldClick(Vector3 rayOrigin, Vector3 rayDir, WorldClickKind kind)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || hud == null)
                return;

            var excludeId = currentContext != null && currentContext.IsFirstPerson ? client.Objects.PlayerId : 0u;
            var pickedId = WorldPicker.Pick(rayOrigin, rayDir, bridge.TrackedRootObjects, currentContext != null ? currentContext.IsObjectAdmittedInScene : null, excludeId);
            if (pickedId == 0 || !client.Objects.TryGet(pickedId, out var known) || known.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.UiHidden))
            {
                // Retail UIElement_SmartBoxWrapper cancels UseTargetMode when left-clicking empty space or a UI-hidden object.
                if (hud.IsUseTargetMode && kind != WorldClickKind.RightExamine)
                    hud.CancelUseTargetMode();
                return;
            }

            // Retail ClientCombatSystem::GetAttackTarget / SmartBox pick resolves wielded child objects up to their parent creature.
            if (known.WielderId != 0 && client.Objects.TryGet(known.WielderId, out var wielder) && !wielder.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.UiHidden))
            {
                pickedId = known.WielderId;
                known = wielder;
            }

            if (hud.IsUseTargetMode && kind != WorldClickKind.RightExamine)
            {
                var targetState = hud.UseTarget.Value;
                hud.CancelUseTargetMode();
                switch (targetState.Mode)
                {
                    case HudTargetCursorMode.UseObject:
                        SelectTarget(pickedId, known);
                        RequestUse(pickedId);
                        break;
                    case HudTargetCursorMode.ExamineObject:
                        SelectTarget(pickedId, known);
                        RequestExamine(pickedId);
                        break;
                    default:
                        RequestUseWithTarget(targetState.SourceObjectId, pickedId);
                        break;
                }
                return;
            }

            SelectTarget(pickedId, known);
            if (bridge.TryGetVisual(pickedId, out var clickedVisual))
                clickedVisual.ClickFlashRemaining = 0.30;

            if (kind == WorldClickKind.Use)
                RequestUse(pickedId);
            else if (kind == WorldClickKind.RightExamine)
                RequestExamine(pickedId);
        }

        private void OnWorldHover(Vector3 rayOrigin, Vector3 rayDir)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || hud == null)
            {
                lastHoveredWorldObjectId = 0;
                if (hud != null)
                    hud.WorldHoverTooltip = null;
                return;
            }

            var excludeId = currentContext != null && currentContext.IsFirstPerson ? client.Objects.PlayerId : 0u;
            var pickedId = WorldPicker.Pick(rayOrigin, rayDir, bridge.TrackedRootObjects, currentContext != null ? currentContext.IsObjectAdmittedInScene : null, excludeId);
            if (pickedId == 0
                || !client.Objects.TryGet(pickedId, out var known)
                || known.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.UiHidden))
            {
                lastHoveredWorldObjectId = 0;
                hud.WorldHoverTooltip = null;
                return;
            }

            if (known.WielderId != 0 && client.Objects.TryGet(known.WielderId, out var hoverWielder) && !hoverWielder.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.UiHidden))
            {
                pickedId = known.WielderId;
                known = hoverWielder;
            }

            lastHoveredWorldObjectId = pickedId;
            hud.WorldHoverTooltip = hud.ShowTooltips
                ? (known.StackSize > 1 ? $"{known.StackSize} {known.Name}" : known.Name)
                : null;
        }

        private void UpdateLiveCursor(GameWindowContext ctx)
        {
            if (ctx == null || hud == null || client == null || inPortalSpace)
            {
                ctx?.SetCursor(0u, 0, 0);
                return;
            }

            KnownObject hoveredObj = null;
            var hasHover = lastHoveredWorldObjectId != 0 && client.Objects.TryGet(lastHoveredWorldObjectId, out hoveredObj);
            var targetMode = hud.IsUseTargetMode ? CursorTargetMode.UseWithTarget : CursorTargetMode.None;
            var compatible = hasHover && targetMode == CursorTargetMode.UseWithTarget
                && hoveredObj != null
                && !hoveredObj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.UiHidden);
            var combatCategory = client.Combat.Mode switch
            {
                CombatMode.Melee or CombatMode.Missile => CursorCombatCategory.MeleeOrMissile,
                CombatMode.Magic => CursorCombatCategory.Magic,
                _ => CursorCombatCategory.Peace
            };
            var state = CursorResolver.ResolveState(hasHover, hud.IsChargingAttack, targetMode, compatible, combatCategory);
            ctx.SetCursor(state.TextureId, state.HotspotX, state.HotspotY);
        }

        private void OnWorldDragStart(Vector3 rayOrigin, Vector3 rayDir, int screenX, int screenY)
        {
            // Retail UIElement_SmartBoxWrapper::RecvNotice_SmartBoxObjectFound (SearchReason == 6): Peace-mode world item drag.
            if (phase != Phase.InWorld || inPortalSpace || client == null || hud == null || client.Combat.Mode != CombatMode.NonCombat)
                return;

            var excludeId = currentContext != null && currentContext.IsFirstPerson ? client.Objects.PlayerId : 0u;
            var pickedId = WorldPicker.Pick(rayOrigin, rayDir, bridge.TrackedRootObjects, currentContext != null ? currentContext.IsObjectAdmittedInScene : null, excludeId);
            if (pickedId == 0 || !client.Objects.TryGet(pickedId, out var known))
                return;

            var flags = known.Weenie.ObjectFlags;
            if (flags.HasFlag(ObjectDescriptionFlag.UiHidden) || known.ContainerId != 0)
                return;

            var isSelf = pickedId == client.Objects.PlayerId;
            if (!isSelf && (flags.HasFlag(ObjectDescriptionFlag.Stuck) || (known.Weenie.Type & ItemType.Creature) != 0 || known.WielderId != 0))
                return;

            hud.BeginWorldItemDrag(ToHudItemEntry(known, selected: pickedId == selectedTargetId));
        }

        private void OnSelectionKey(SelectionKeyAction action)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || hud == null || !playerBodyInitialized)
                return;

            var playerIndoor = DatWorldCollision.IsIndoor(playerBody.CellId);
            var combatStance = client.Combat.Mode is CombatMode.Melee or CombatMode.Missile;

            var playerFlags = client.Objects.Player?.Weenie.ObjectFlags ?? ObjectDescriptionFlag.None;
            var foundId = SelectionController.ExecuteAction(
                action,
                client.Objects.ToArray(),
                client.Objects.PlayerId,
                playerBody.WorldOrigin,
                playerIndoor,
                combatStance,
                selectedTargetId,
                previousSelectedTargetId,
                ResolveObjectOrigin,
                openedCorpses,
                playerFlags,
                isFellow: id => hud?.Social.Fellows.Exists(f => f.CharacterId == id) == true);

            if (foundId != 0 && client.Objects.TryGet(foundId, out var known))
            {
                SelectTarget(foundId, known);
                if (action is SelectionKeyAction.UseClosestUnopenedCorpse or SelectionKeyAction.UseNextUnopenedCorpse)
                    RequestUse(foundId);
            }
        }

        private Vector3 ResolveObjectOrigin(KnownObject obj)
        {
            if (physicsSnapshots.TryGetValue(obj.Id, out var snap))
                return KnownObjectBridge.ToWorldOrigin(snap.Position);
            return KnownObjectBridge.ToWorldOrigin(obj.Position);
        }

        private void UpdateTargetIndicator(GameWindowContext ctx)
        {
            if (hud == null)
                return;

            if (inPortalSpace
                || selectedTargetId == 0
                || client == null
                || selectedTargetId == client.Objects.PlayerId
                || !client.Character.HasOption(CharacterOptions1.VividTargetingIndicator)
                || !client.Objects.TryGet(selectedTargetId, out var target)
                || target.ContainerId != 0
                || target.WielderId == client.Objects.PlayerId
                || !bridge.TryGetVisual(selectedTargetId, out var visual)
                || visual.NoDraw)
            {
                hud.TargetIndicator = default;
                return;
            }

            var (center, radius) = visual.GetWorldSelectionSphere();
            var selfFlags = client.Objects.Player?.Weenie.ObjectFlags ?? ObjectDescriptionFlag.None;
            var selfIsPk = (selfFlags & ObjectDescriptionFlag.PlayerKiller) != 0;
            var selfIsPkLite = (selfFlags & ObjectDescriptionFlag.PkLiteStatus) != 0;
            var (tint, _) = ResolveRadarBlipVisual(target, hud.Social, selfIsPk, selfIsPkLite, client.Objects.Player?.Weenie.MonarchId ?? 0u);
            hud.TargetIndicator = ctx.ProjectTargetIndicator(center, radius, tint);
        }

        private void SelectTarget(uint objectId, KnownObject known)
        {
            // Retail RecvNotice_SelectionChanged cancels auto-repeat when switching target.
            if (selectedTargetId != objectId && client != null && client.Combat.IsRepeating)
            {
                queuedAttack = null;
                client.Combat.CancelAttack();
                hud?.CancelAttackCharge();
            }

            if (lastQueriedHealthTargetId != 0 && lastQueriedHealthTargetId != objectId)
            {
                client.Session.SendAction(new GameActionQueryHealth(0));
                lastQueriedHealthTargetId = 0;
            }
            if (lastQueriedManaTargetId != 0 && lastQueriedManaTargetId != objectId)
            {
                client.Session.SendAction(new GameActionQueryItemMana(0));
                lastQueriedManaTargetId = 0;
            }

            var targetChanged = selectedTargetId != objectId;
            if (targetChanged)
                previousSelectedTargetId = selectedTargetId;
            selectedTargetId = objectId;
            lastSelectionRangeCheck = inWorldSeconds;
            hud.TargetName = known.Name ?? $"Object 0x{objectId:X8}";
            hud.SelectedItemWeenieClassId = known.Weenie.ClassId;
            hud.SetSelectedItemDetails(objectId, Math.Max(1, (int)known.StackSize), updateManaFraction: false);
            if (targetChanged && hud.ShowExaminePanel)
                RequestExamine(objectId);

            // Retail gmToolbarUI.c:2128-2140: only players/creatures query health (ObjectIsAttackable requires ItemType.Creature);
            // owned non-stackable items query item mana so the server returns the blue mana meter when the item holds mana.
            var isHealthTarget = objectId == client.Objects.PlayerId
                || (known.Weenie.Type & ItemType.Creature) != 0
                || known.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Player);
            hud.TargetHasHealthBar = isHealthTarget;
            if (isHealthTarget)
            {
                hud.TargetItemManaFraction = null;
                if (lastQueriedHealthTargetId != objectId)
                {
                    lastQueriedHealthTargetId = objectId;
                    client.Session.SendAction(new GameActionQueryHealth(objectId));
                }
            }
            else
            {
                hud.TargetHealthFraction = 0f;
                if (known.StackSize <= 1 && IsObjectOwnedByPlayer(objectId) && lastQueriedManaTargetId != objectId)
                {
                    lastQueriedManaTargetId = objectId;
                    client.Session.SendAction(new GameActionQueryItemMana(objectId));
                }
            }
        }

        private void ClearSelection(bool willinglyLost = true)
        {
            queuedAttack = null;
            client?.Combat.CancelAttack();
            hud?.CancelAttackCharge();
            if (lastQueriedHealthTargetId != 0 && client != null && client.Session.State == ClientSessionState.InWorld)
                client.Session.SendAction(new GameActionQueryHealth(0));
            lastQueriedHealthTargetId = 0;
            if (lastQueriedManaTargetId != 0 && client != null && client.Session.State == ClientSessionState.InWorld)
                client.Session.SendAction(new GameActionQueryItemMana(0));
            lastQueriedManaTargetId = 0;
            if (selectedTargetId != 0)
                previousSelectedTargetId = selectedTargetId;
            selectedTargetId = 0;
            if (hud != null)
            {
                hud.TargetName = string.Empty;
                hud.SelectedItemWeenieClassId = 0;
                hud.TargetHasHealthBar = false;
                hud.TargetHealthFraction = 0f;
                hud.TargetItemManaFraction = null;
                hud.SetSelectedItemDetails(0, 0);
                hud.TargetIndicator = default;
                if (hud.ActiveTalkFocus == HudChatTalkFocus.TellSelected)
                    hud.SetTalkFocus(HudChatTalkFocus.Say);
            }

            // Retail RecvNotice_SelectionChanged auto-targets when a target dies or leaves range unexpectedly.
            if (!willinglyLost
                && client != null
                && (client.Combat.Mode == CombatMode.Melee || client.Combat.Mode == CombatMode.Missile)
                && client.Character.HasOption(CharacterOptions1.AutoTarget))
                TryAutoSelectCombatTarget();
        }

        private void SelectLastAttacker()
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null)
                return;

            var found = ResolveLastAttackerObject();
            if (found != null)
                SelectTarget(found.Id, found);
        }

        private void SelectSelf()
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null)
                return;

            var selfId = client.Objects.PlayerId;
            if (selfId != 0 && client.Objects.TryGet(selfId, out var selfObj))
                SelectTarget(selfId, selfObj);
        }

        private void SelectFellow(bool forward)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null)
                return;

            var fellowSnap = client.Social.GetFellowship();
            if (!fellowSnap.InFellowship || fellowSnap.Fellows.Length == 0)
                return;

            var selfId = client.Objects.PlayerId;
            var candidates = new List<KnownObject>(fellowSnap.Fellows.Length);
            for (var i = 0; i < fellowSnap.Fellows.Length; i++)
            {
                var id = fellowSnap.Fellows[i].CharacterId;
                if (id != 0 && id != selfId && client.Objects.TryGet(id, out var known))
                    candidates.Add(known);
            }
            if (candidates.Count == 0)
                return;

            var curIdx = candidates.FindIndex(c => c.Id == selectedTargetId);
            var nextIdx = curIdx < 0
                ? (forward ? 0 : candidates.Count - 1)
                : (curIdx + (forward ? 1 : candidates.Count - 1)) % candidates.Count;
            var chosen = candidates[nextIdx];
            SelectTarget(chosen.Id, chosen);
        }

        private void PerformBoundEmote(string emoteCmd)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || string.IsNullOrWhiteSpace(emoteCmd))
                return;

            TryPerformChatPose(hud, emoteCmd);
        }

        private bool TryProcessSpeechPoses(HudController controller, string input, out string remainingSpeech)
        {
            remainingSpeech = input;
            if (client == null || string.IsNullOrEmpty(input) || (input.IndexOf('*') < 0 && input.IndexOf('<') < 0))
                return false;

            var table = DatManager.PortalDat?.ChatPoseTable;
            var (remaining, poses) = ChatPoseResolver.ExtractSpeechPoses(table, input);
            if (poses.Count == 0)
                return false;

            for (var i = 0; i < poses.Count; i++)
                ExecuteChatPose(controller, poses[i]);
            remainingSpeech = remaining;
            return true;
        }

        private bool TryPerformChatPose(HudController controller, string keyword)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld || string.IsNullOrWhiteSpace(keyword))
                return false;

            var table = DatManager.PortalDat?.ChatPoseTable;
            if (!ChatPoseResolver.TryResolvePose(table, keyword, out var pose))
                return false;

            ExecuteChatPose(controller, pose);
            return true;
        }

        private void ExecuteChatPose(HudController controller, ResolvedChatPose pose)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            if (pose.Motion != MotionCommand.Invalid)
            {
                if (pose.Motion != MotionCommand.Ready && client.Combat.Mode != CombatMode.NonCombat)
                {
                    controller?.AddChatMessage("You can't do that in combat.", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                    return;
                }
                client.Motion.SetKey(pose.Motion, true);
            }

            if (!string.IsNullOrEmpty(pose.OtherEmote))
            {
                var gender = client.Character.GetInt(PropertyInt.Gender) ?? 1;
                client.Chat.SoulEmote(ChatPoseResolver.FormatOtherEmote(pose.OtherEmote, gender));
            }

            if (!string.IsNullOrEmpty(pose.MyEmote))
                controller?.AddChatMessage("You " + pose.MyEmote, ChatManager.GetChannelColor(ChatMessageType.Emote), ChatMessageType.Emote);
        }

        private void TryAutoSelectCombatTarget()
        {
            if (client == null || IsValidCombatTarget(selectedTargetId))
                return;

            // Retail AutoTarget prefers CurrentAttacker (IID 0x0B) within 15s, else closest compass item.
            if (inWorldSeconds - lastAttackerTime < 15.0)
            {
                var attacker = ResolveLastAttackerObject();
                if (attacker != null && IsValidCombatTarget(attacker.Id))
                {
                    SelectTarget(attacker.Id, attacker);
                    return;
                }
            }

            OnSelectionKey(SelectionKeyAction.ClosestCompassItem);
        }

        private KnownObject FindObjectByName(string name)
        {
            KnownObject best = null;
            var bestDistSq = float.MaxValue;
            var origin = playerBodyInitialized ? playerBody.WorldOrigin : Vector3.Zero;
            foreach (var obj in client.Objects.ToArray())
            {
                if (obj.Id == client.Objects.PlayerId || !obj.Position.IsInWorld)
                    continue;
                if (!string.Equals(obj.Name, name, StringComparison.OrdinalIgnoreCase))
                    continue;
                var dSq = Vector3.DistanceSquared(origin, ResolveObjectOrigin(obj));
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = obj;
                }
            }
            return best;
        }
    }
}
