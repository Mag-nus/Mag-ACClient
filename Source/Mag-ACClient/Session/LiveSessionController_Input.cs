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
        }

        // retail: the camera keeps colliding while the character logs in and out
        private bool OnViewerSweep(Vector3 pivotWorld, Vector3 soughtWorld, Quaternion soughtOrientation, float radius, out Vector3 realizedWorld, out uint realizedCellId)
        {
            if (client != null && client.Motion.IsAvailable)
                return client.Motion.SweepViewer(pivotWorld, soughtWorld, soughtOrientation, radius, out realizedWorld, out realizedCellId);

            realizedWorld = soughtWorld;
            realizedCellId = 0;
            return false;
        }

        private bool OnLocalViewerSweep(uint pivotCellId, Vector3 pivotLocal, Vector3 soughtLocal, Quaternion soughtOrientation, float radius, out Vector3 realizedLocal, out uint realizedCellId)
        {
            if (client != null && client.Motion.IsAvailable)
                return client.Motion.SweepViewerLocal(pivotCellId, pivotLocal, soughtLocal, soughtOrientation, radius, out realizedLocal, out realizedCellId);

            realizedLocal = soughtLocal;
            realizedCellId = 0;
            return false;
        }

        // retail: the movement, jump and emote keys work as soon as the player is there, in the login's portal space too
        private bool CanMoveCharacter => client != null && phase switch
        {
            Phase.InWorld => client.Session.State == ClientSessionState.InWorld,
            Phase.EnteringWorld => playerBodyInitialized,
            _ => false
        };

        private void OnHostPlayerInput(HostPlayerInput input)
        {
            if (!CanMoveCharacter || !client.Motion.IsAvailable)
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
                if (input.JumpHeld || lastHostInput.JumpHeld)
                    jumpCancelledWhileHeld = true;
            }

            if (input.HoldRun != lastHostInput.HoldRun)
                client.Motion.HoldRunKey(input.HoldRun);

            if (input.WalkForward != lastHostInput.WalkForward)
                client.Motion.SetKey(MotionCommand.WalkForward, input.WalkForward);
            if (input.WalkBackwards != lastHostInput.WalkBackwards)
                client.Motion.SetKey(MotionCommand.WalkBackwards, input.WalkBackwards);
            if (input.TurnLeft != lastHostInput.TurnLeft)
                client.Motion.SetKey(MotionCommand.TurnLeft, input.TurnLeft);
            if (input.TurnRight != lastHostInput.TurnRight)
                client.Motion.SetKey(MotionCommand.TurnRight, input.TurnRight);
            if (input.CameraTurnLeft != input.CameraTurnRight)
                client.Motion.TurnInHead(input.CameraTurnRight);
            if (input.MouseHeadStep != 0)
                client.Motion.TurnInHead(input.MouseHeadStep > 0);
            if (input.SideStepLeft != lastHostInput.SideStepLeft)
                client.Motion.SetKey(MotionCommand.SideStepLeft, input.SideStepLeft);
            if (input.SideStepRight != lastHostInput.SideStepRight)
                client.Motion.SetKey(MotionCommand.SideStepRight, input.SideStepRight);

            if (input.ToggleAutoRunPressed)
                client.Motion.SetKey(MotionCommand.AutoRun, true);
            if (input.StopMovementPressed)
                client.Motion.SetKey(MotionCommand.Ready, true);

            var mouseTurnCmd = input.MouseLookActive && MathF.Abs(input.MouseTurnSpeed) >= 0.02f
                ? (input.MouseTurnSpeed > 0f ? MotionCommand.TurnRight : MotionCommand.TurnLeft)
                : MotionCommand.Invalid;
            var mouseTurnMag = mouseTurnCmd != MotionCommand.Invalid ? Math.Clamp(MathF.Abs(input.MouseTurnSpeed), 0.02f, 1.5f) : 0f;

            if (input.MouseLookActive || lastHostInput.MouseLookActive)
                // retail: CameraSet::Rotate turns with the run key held, whatever the player's own
                client.Motion.SetMouseLook(input.MouseLookActive, mouseTurnCmd, mouseTurnMag, run: true);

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

            EndClickFlash(pickedId);
            if (bridge.TryGetVisual(pickedId, out var clickedVisual))
            {
                clickedVisual.ClickFlashRemaining = 0.8;
                flashingObjectId = pickedId;
            }

            if (hud.IsUseTargetMode && kind != WorldClickKind.RightExamine)
            {
                var targetState = hud.UseTarget.Value;
                hud.CancelUseTargetMode();
                ExecuteTargetMode(targetState, pickedId);
                return;
            }

            SelectTarget(pickedId, known);

            if (kind == WorldClickKind.Use)
                RequestUse(pickedId);
            else if (kind == WorldClickKind.RightExamine)
                RequestExamine(pickedId);
        }

        // retail: ClientUISystem::ExecuteTargetModeForItem
        private void ExecuteTargetMode(HudUseTargetState target, uint objectId)
        {
            switch (target.Mode)
            {
                case HudTargetCursorMode.UseObject:
                    RequestUse(objectId);
                    break;
                case HudTargetCursorMode.ExamineObject:
                    RequestExamine(objectId);
                    break;
                default:
                    RequestUseWithTarget(target.SourceObjectId, objectId);
                    break;
            }
        }

        private void OnWorldHover(Vector3 rayOrigin, Vector3 rayDir)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || hud == null)
            {
                ClearWorldHover();
                return;
            }

            var excludeId = currentContext != null && currentContext.IsFirstPerson ? client.Objects.PlayerId : 0u;
            var pickedId = WorldPicker.Pick(rayOrigin, rayDir, bridge.TrackedRootObjects, currentContext != null ? currentContext.IsObjectAdmittedInScene : null, excludeId);
            if (pickedId == 0
                || !client.Objects.TryGet(pickedId, out var known)
                || known.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.UiHidden))
            {
                ClearWorldHover();
                return;
            }

            EndClickFlash(pickedId);
            lastHoveredWorldObjectId = pickedId;
            hud.WorldHoverTooltip = hud.ShowTooltips && client.Character.HasOption(CharacterOption.Display3dTooltips)
                ? known.AppropriateName
                : null;
        }

        private void ClearWorldHover()
        {
            EndClickFlash(0);
            lastHoveredWorldObjectId = 0;
            if (hud != null)
                hud.WorldHoverTooltip = null;
        }

        // retail: UIElement_SmartBoxWrapper::RecvNotice_SmartBoxObjectFound ends a flash once the cursor finds anything else
        private void EndClickFlash(uint hoveredId)
        {
            if (flashingObjectId == 0 || flashingObjectId == hoveredId)
                return;

            if (bridge.TryGetVisual(flashingObjectId, out var visual))
                visual.ClickFlashRemaining = 0;
            flashingObjectId = 0;
        }

        private void UpdateLiveCursor(GameWindowContext ctx)
        {
            if (ctx == null || hud == null || client == null)
            {
                ctx?.SetCursor(0u, 0, 0);
                return;
            }

            var hoveredId = hud.ItemUnderPointer
                ?? (client.Objects.TryGet(lastHoveredWorldObjectId, out _) ? lastHoveredWorldObjectId : 0u);
            var hasHover = !inPortalSpace && hoveredId != 0;
            var targetMode = !hud.IsUseTargetMode ? CursorTargetMode.None : hud.UseTarget.Value.Mode switch
            {
                HudTargetCursorMode.UseObject => CursorTargetMode.Use,
                HudTargetCursorMode.ExamineObject => CursorTargetMode.Examine,
                _ => CursorTargetMode.UseWithTarget
            };
            var compatible = hasHover && targetMode == CursorTargetMode.UseWithTarget
                && string.IsNullOrEmpty(client.ItemUse.ValidateTarget(hud.UseTarget.Value.SourceObjectId, hoveredId));
            var combatCategory = client.Combat.Mode switch
            {
                CombatMode.Melee or CombatMode.Missile => CursorCombatCategory.MeleeOrMissile,
                CombatMode.Magic => CursorCombatCategory.Magic,
                _ => CursorCombatCategory.Peace
            };
            // retail: CPlayerSystem::SetTeleportInProgress counts a teleport as busy
            var state = CursorResolver.ResolveState(hasHover, teleportAnim.TeleportInProgress || client.Combat.IsAttackInProgress || client.ItemUse.IsBusy || appraisalTask != null && !appraisalIsRefresh, targetMode, compatible, combatCategory);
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
            }

            // retail: CPlayerSystem::OnAction opens the selected corpse, also when there is no unopened one to select.
            if (action is SelectionKeyAction.UseClosestUnopenedCorpse or SelectionKeyAction.UseNextUnopenedCorpse
                && client.Objects.TryGet(selectedTargetId, out var selected) && (selected.Weenie.ObjectFlags & ObjectDescriptionFlag.Corpse) != 0)
                RequestUse(selectedTargetId);
        }

        private Vector3 ResolveObjectOrigin(KnownObject obj)
        {
            if (physicsSnapshots.TryGetValue(obj.Id, out var snap))
                return KnownObjectBridge.ToWorldOrigin(snap.Position);
            return KnownObjectBridge.ToWorldOrigin(obj.Position);
        }

        // retail: SmartBox::GetObjectBoundingBox boxes something without a selection sphere as a small one at its feet
        private static (Vector3 Center, float Radius) SelectionSphere(AnimatedObject visual) =>
            visual.HasSelectionSphere ? visual.GetWorldSelectionSphere() : (visual.WorldOrigin + new Vector3(0f, 0f, 0.1f), 0.1f);

        // retail: SmartBox::is_selected_object_in_view, which drawing the object sets; here its sphere touching the view
        private bool IsSelectionInView(GameWindowContext ctx)
        {
            if (!bridge.TryGetVisual(selectedTargetId, out var visual) || visual.EffectiveNoDraw)
                return false;

            var (center, radius) = SelectionSphere(visual);
            return ctx.ProjectTargetIndicator(center, radius, default).OnScreen;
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
                || visual.EffectiveNoDraw)
            {
                hud.TargetIndicator = default;
                return;
            }

            var (center, radius) = SelectionSphere(visual);
            var selfFlags = client.Objects.Player?.Weenie.ObjectFlags ?? ObjectDescriptionFlag.None;
            var selfIsPk = (selfFlags & ObjectDescriptionFlag.PlayerKiller) != 0;
            var selfIsPkLite = (selfFlags & ObjectDescriptionFlag.PkLiteStatus) != 0;
            var (tint, _) = ResolveRadarBlipVisual(target, hud.Social, selfIsPk, selfIsPkLite, client.Objects.Player?.Weenie.MonarchId ?? 0u);
            hud.TargetIndicator = ctx.ProjectTargetIndicator(center, radius, tint);
        }

        private void SelectTarget(uint objectId, KnownObject known, bool examine = true)
        {
            if (selectedTargetId != objectId)
                CancelRepeatAttack();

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
            absentFellowId = 0;
            lastSelectionRangeCheck = inWorldSeconds;
            hud.TargetName = SelectionName(known);
            hud.TargetAppropriateName = known.AppropriateName;
            hud.SelectedItemWeenieClassId = known.Weenie.ClassId;
            hud.SetSelectedItemDetails(objectId, Math.Max(1, (int)known.StackSize), updateManaFraction: false);
            if (examine && targetChanged && hud.ShowExaminePanel)
                RequestExamine(objectId);

            // Retail gmToolbarUI.c:2128-2140: only players, pets and what can be attacked query health;
            // owned non-stackable items query item mana so the server returns the blue mana meter when the item holds mana.
            var isHealthTarget = objectId == client.Objects.PlayerId
                || known.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Player)
                || (known.Weenie.PetOwnerId ?? 0) != 0
                || IsValidCombatTarget(objectId);
            // retail: gmToolbarUI hides the health meter on a new selection until the server answers the query
            if (targetChanged || !isHealthTarget)
            {
                hud.TargetHasHealthBar = false;
                hud.TargetHealthFraction = 0f;
            }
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
                if (known.StackSize <= 1 && IsObjectOwnedByPlayer(objectId) && lastQueriedManaTargetId != objectId)
                {
                    lastQueriedManaTargetId = objectId;
                    client.Session.SendAction(new GameActionQueryItemMana(objectId));
                }
            }
        }

        // retail: ClientCombatSystem::RecvNotice_SelectionChanged
        private void CancelRepeatAttack()
        {
            if (client != null && client.Combat.IsRepeatAttackInProgress)
                client.Combat.CancelAttack();
        }

        private void ClearSelection(bool willinglyLost = true)
        {
            if (selectedTargetId != 0)
                CancelRepeatAttack();
            if (lastQueriedHealthTargetId != 0 && client != null && client.Session.State == ClientSessionState.InWorld)
                client.Session.SendAction(new GameActionQueryHealth(0));
            lastQueriedHealthTargetId = 0;
            if (lastQueriedManaTargetId != 0 && client != null && client.Session.State == ClientSessionState.InWorld)
                client.Session.SendAction(new GameActionQueryItemMana(0));
            lastQueriedManaTargetId = 0;
            // retail: gmExaminationUI::RecvNotice_SelectionChanged closes the panel when the selection is cleared.
            if (selectedTargetId != 0 && hud?.ShowExaminePanel == true)
            {
                appraisalTask = null;
                hud.CloseExaminePanel();
            }
            if (selectedTargetId != 0)
                previousSelectedTargetId = selectedTargetId;
            selectedTargetId = 0;
            if (hud != null)
            {
                hud.TargetName = string.Empty;
                hud.TargetAppropriateName = string.Empty;
                hud.SelectedItemWeenieClassId = 0;
                hud.TargetHasHealthBar = false;
                hud.TargetHealthFraction = 0f;
                hud.TargetItemManaFraction = null;
                hud.SetSelectedItemDetails(0, 0);
                hud.TargetIndicator = default;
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
            if (selfId == 0 || !client.Objects.TryGet(selfId, out var selfObj))
                return;

            // retail: CPlayerSystem::OnAction. An item waiting for its target takes the player and leaves the selection, and assessing takes both.
            if (hud?.UseTarget is { Mode: HudTargetCursorMode.ItemUse })
            {
                hud.DispatchUseTargetSelection(selfId);
                return;
            }

            SelectTarget(selfId, selfObj);
            if (hud?.UseTarget is { Mode: HudTargetCursorMode.ExamineObject })
                hud.DispatchUseTargetSelection(selfId);
        }

        private void SelectFellow(bool forward)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null)
                return;

            // retail: ClientFellowshipSystem::SelectNextFellow and SelectPreviousFellow, through all of the table, me included
            var fellows = client.Fellowship.GetFellowsInOrder();
            if (fellows.Length == 0)
                return;

            var current = -1;
            for (var i = 0; i < fellows.Length; i++)
                if (fellows[i].CharacterId == selectedTargetId)
                    current = i;
            var next = forward ? (current + 1) % fellows.Length : current > 0 ? current - 1 : fellows.Length - 1;
            SelectObjectOrFellow(fellows[next].CharacterId);
        }

        private bool IsFellow(uint id)
        {
            foreach (var fellow in client.Fellowship.GetFellowsInOrder())
                if (fellow.CharacterId == id)
                    return true;
            return false;
        }

        // retail: ACCWeenieObject::SetSelectedObject needs no object, so a fellow out of range can be the selection
        private void SelectObjectOrFellow(uint id)
        {
            if (client.Objects.TryGet(id, out var known))
                SelectTarget(id, known);
            else if (IsFellow(id))
            {
                ClearSelection();
                selectedTargetId = id;
                absentFellowId = id;
            }
        }

        // retail: ACCmdInterp::OnAction only sets the motion for an emote key, with no emote text.
        private void PerformEmoteKey(MotionCommand motion)
        {
            if (!CanMoveCharacter)
                return;

            client.Motion.SetKey(motion, true);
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

        private void ExecuteChatPose(HudController controller, ResolvedChatPose pose)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            // a refused motion says so itself, and the emote is sent either way
            if (pose.Motion != MotionCommand.Invalid)
                client.Motion.SetKey(pose.Motion, true);

            if (!string.IsNullOrEmpty(pose.OtherEmote))
            {
                var gender = client.Character.GetInt(PropertyInt.Gender) ?? 1;
                client.Chat.SoulEmote(ChatPoseResolver.FormatOtherEmote(pose.OtherEmote, gender));
            }

            if (!string.IsNullOrEmpty(pose.MyEmote))
                controller?.AddChatMessage(ChatLineFormatter.Format(ChatKind.Emote, pose.MyEmote, "You", 0, own: false).Line,
                    ChatManager.GetChannelColor(ChatMessageType.Emote), ChatMessageType.Emote);
        }

        private void TryAutoSelectCombatTarget()
        {
            // retail: GetAttackTarget gives nothing for oneself, though oneself passes ObjectIsAttackable
            var target = client == null ? 0 : GetAttackTarget();
            if (client == null || target != 0 && IsValidCombatTarget(target))
                return;

            // Retail AutoTarget prefers CurrentAttacker (IID 0x0B) within 15s, else closest compass item.
            if (inWorldSeconds - lastAttackerTime < 15.0)
            {
                var attackerId = client.Character.GetInstanceId(PropertyInstanceId.CurrentAttacker) ?? 0u;
                if (attackerId != 0 && client.Objects.TryGet(attackerId, out var attacker))
                {
                    SelectTarget(attackerId, attacker);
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
