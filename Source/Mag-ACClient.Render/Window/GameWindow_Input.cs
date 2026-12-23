using System;
using System.Globalization;
using System.IO;
using System.Numerics;

using Silk.NET.Input;

using ACE.Entity.Enum;
using Mag_ACClient.Mods;
using Mag_ACClient.Physics;
using Mag_ACClient.UI;

namespace Mag_ACClient.Render
{
    public sealed unsafe partial class GameWindow
    {
        private static bool IsRepeatableEditKey(Key key) => key is
            Key.Backspace or Key.Delete or Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End;

        private void BeginEditKeyRepeat(Key key)
        {
            if (!IsRepeatableEditKey(key))
                return;

            heldEditKey = key;
            heldEditKeyElapsed = 0.0;
            heldEditKeyNextRepeat = 0.45;
        }

        private bool IsModTextInputFocused => options.IsModTextInputFocused != null && options.IsModTextInputFocused();

        private void StepTextKeyRepeat(double deltaTime, IKeyboard keyboard)
        {
            if (!heldEditKey.HasValue)
                return;

            var key = heldEditKey.Value;
            var inTextMode = IsModTextInputFocused || options.SkipWorldRender || (options.Hud != null && (options.Hud.AnyTextInputFocused || options.Hud.HasActiveConfirmation));
            if (!windowFocused || !inTextMode || keyboard == null || !keyboard.IsKeyPressed(key))
            {
                heldEditKey = null;
                return;
            }

            heldEditKeyElapsed += deltaTime;
            var fires = 0;
            while (heldEditKeyElapsed >= heldEditKeyNextRepeat && fires < 4)
            {
                heldEditKeyNextRepeat += 0.035;
                fires++;
                DispatchTextEditKey(key);
            }
        }

        private void DispatchTextEditKey(Key key)
        {
            if (IsModTextInputFocused && options.OnModKeyDown != null)
            {
                options.OnModKeyDown(FormatBindKeyName(key), GetCurrentKeyModifiers());
                return;
            }

            if (options.SkipWorldRender)
            {
                if (key == Key.Enter)
                    ActiveScreen?.HandleChar('\r');
                else if (key == Key.Backspace)
                    ActiveScreen?.HandleChar('\b');
                else if (key == Key.Up)
                    ActiveScreen?.HandleChar('\x1E');
                else if (key == Key.Down)
                    ActiveScreen?.HandleChar('\x1F');
                else if (key == Key.Escape && (ActiveScreen == null || !ActiveScreen.HandleChar('\x1B')) && options.OnHostUpdate == null)
                    window.Close();
                return;
            }

            if (options.Hud != null && options.Hud.HasActiveConfirmation)
            {
                if (key == Key.Enter)
                    options.Hud.HandleChar('\r');
                else if (key == Key.Escape)
                    options.Hud.HandleChar('\x1B');
                else if (key == Key.Backspace)
                    options.Hud.HandleChar('\b');
                return;
            }

            if (options.Hud == null || !options.Hud.AnyTextInputFocused)
                return;

            if (options.Hud.ChatFocused)
            {
                var kbText = input != null && input.Keyboards.Count > 0 ? input.Keyboards[0] : null;
                var shiftText = kbText != null && (kbText.IsKeyPressed(Key.ShiftLeft) || kbText.IsKeyPressed(Key.ShiftRight));
                switch (key)
                {
                    case Key.Enter:
                        options.Hud.HandleChatKey(ChatEditKey.Enter);
                        break;
                    case Key.Backspace:
                        options.Hud.HandleChatKey(ChatEditKey.Backspace);
                        break;
                    case Key.Delete:
                        options.Hud.HandleChatKey(ChatEditKey.Delete);
                        break;
                    case Key.Left:
                        options.Hud.HandleChatKey(shiftText ? ChatEditKey.SelectLeft : ChatEditKey.Left);
                        break;
                    case Key.Right:
                        options.Hud.HandleChatKey(shiftText ? ChatEditKey.SelectRight : ChatEditKey.Right);
                        break;
                    case Key.Home:
                        options.Hud.HandleChatKey(shiftText ? ChatEditKey.SelectHome : ChatEditKey.Home);
                        break;
                    case Key.End:
                        options.Hud.HandleChatKey(shiftText ? ChatEditKey.SelectEnd : ChatEditKey.End);
                        break;
                    case Key.Up:
                        options.Hud.HandleChatKey(ChatEditKey.Up);
                        break;
                    case Key.Down:
                        options.Hud.HandleChatKey(ChatEditKey.Down);
                        break;
                    case Key.Escape:
                        options.Hud.HandleChatKey(ChatEditKey.Escape);
                        break;
                    case Key.Tab:
                        options.Hud.ChatFocused = false;
                        break;
                }
            }
            else
            {
                if (key == Key.Enter)
                    options.Hud.HandleChar('\r');
                else if (key == Key.Escape)
                    options.Hud.HandleChar('\x1B');
                else if (key == Key.Backspace)
                    options.Hud.HandleChar('\b');
            }
        }

        private void OnKeyDown(Key key)
        {
            if (IsModTextInputFocused)
            {
                BeginEditKeyRepeat(key);
                options.OnModKeyDown?.Invoke(FormatBindKeyName(key), GetCurrentKeyModifiers());
                return;
            }

            if (options.OnModKeyDown != null
                && (options.Hud == null || (!options.Hud.AnyTextInputFocused && !options.Hud.IsAwaitingKeybind && !options.Hud.HasActiveConfirmation))
                && options.OnModKeyDown(FormatBindKeyName(key), GetCurrentKeyModifiers()))
                return;

            if (options.SkipWorldRender)
            {
                BeginEditKeyRepeat(key);
                DispatchTextEditKey(key);
                return;
            }

            if (options.Hud != null && options.Hud.HasActiveConfirmation)
            {
                BeginEditKeyRepeat(key);
                DispatchTextEditKey(key);
                return;
            }

            if (options.Hud != null && options.Hud.IsAwaitingKeybind)
            {
                var bindName = FormatBindKeyName(key);
                if (!string.IsNullOrEmpty(bindName))
                {
                    var kbBind = input != null && input.Keyboards.Count > 0 ? input.Keyboards[0] : null;
                    var prefix = string.Empty;
                    if (kbBind != null && bindName != "Ctrl" && (kbBind.IsKeyPressed(Key.ControlLeft) || kbBind.IsKeyPressed(Key.ControlRight)))
                        prefix += "Ctrl+";
                    if (kbBind != null && bindName != "Alt" && (kbBind.IsKeyPressed(Key.AltLeft) || kbBind.IsKeyPressed(Key.AltRight)))
                        prefix += "Alt+";
                    if (kbBind != null && bindName != "Shift" && (kbBind.IsKeyPressed(Key.ShiftLeft) || kbBind.IsKeyPressed(Key.ShiftRight)))
                        prefix += "Shift+";
                    options.Hud.HandleKeyboardBindInput(prefix + bindName);
                }
                return;
            }

            if (options.Hud != null && options.Hud.Keyboard.IsOpen)
            {
                if (key == Key.Escape)
                    options.Hud.TryDismissEscapeModal();
                return;
            }

            if (options.Hud != null && options.Hud.AnyTextInputFocused)
            {
                if (options.Hud.ChatFocused)
                {
                    var kbText = input != null && input.Keyboards.Count > 0 ? input.Keyboards[0] : null;
                    var ctrlText = kbText != null && (kbText.IsKeyPressed(Key.ControlLeft) || kbText.IsKeyPressed(Key.ControlRight));
                    var shiftText = kbText != null && (kbText.IsKeyPressed(Key.ShiftLeft) || kbText.IsKeyPressed(Key.ShiftRight));
                    if (ctrlText && key == Key.A)
                    {
                        options.Hud.HandleChatKey(ChatEditKey.SelectAll);
                        return;
                    }
                    if ((ctrlText && (key == Key.C || key == Key.Insert)))
                    {
                        var copied = options.Hud.Chat.CopySelection();
                        if (string.IsNullOrEmpty(copied))
                            copied = options.Hud.CopyChatLogSelection();
                        if (!string.IsNullOrEmpty(copied) && kbText != null)
                            kbText.ClipboardText = copied;
                        return;
                    }
                    if ((ctrlText && key == Key.X) || (shiftText && key == Key.Delete))
                    {
                        var cut = options.Hud.Chat.CutSelection();
                        if (!string.IsNullOrEmpty(cut) && kbText != null)
                            kbText.ClipboardText = cut;
                        return;
                    }
                    if ((ctrlText && key == Key.V) || (shiftText && key == Key.Insert))
                    {
                        var clip = kbText?.ClipboardText;
                        if (!string.IsNullOrEmpty(clip))
                            options.Hud.Chat.InsertText(clip);
                        return;
                    }
                }

                BeginEditKeyRepeat(key);
                DispatchTextEditKey(key);
                return;
            }

            if (options.Hud != null && !options.SkipWorldRender)
            {
                var kb = input != null && input.Keyboards.Count > 0 ? input.Keyboards[0] : null;
                var altHeld = kb != null && (kb.IsKeyPressed(Key.AltLeft) || kb.IsKeyPressed(Key.AltRight));
                var ctrlHeld = kb != null && (kb.IsKeyPressed(Key.ControlLeft) || kb.IsKeyPressed(Key.ControlRight));
                if (ctrlHeld && !altHeld && !inPortalSpace && key >= Key.Number1 && key <= Key.Number9)
                {
                    // Ctrl+1..9 always fires toolbar shortcuts even in Magic mode.
                    options.Hud.ActivateShortcut((int)(key - Key.Number1));
                    return;
                }
                if (!altHeld && !ctrlHeld && !inPortalSpace && options.Hud.CurrentCombatMode == CombatMode.Magic)
                {
                    // Retail ID_InputMap_MagicCombat supports 12 quickslots (0x10000065..70): 0, -, = map to slots 10..12.
                    if (key == Key.Number0)
                    {
                        options.Hud.CastSpellBarQuickSlot(9);
                        return;
                    }
                    if (key == Key.Minus)
                    {
                        options.Hud.CastSpellBarQuickSlot(10);
                        return;
                    }
                    if (key == Key.Equal)
                    {
                        options.Hud.CastSpellBarQuickSlot(11);
                        return;
                    }
                }
            }

            if (key == Key.Enter && options.Hud != null && !options.SkipWorldRender)
            {
                options.Hud.ChatFocused = true;
                return;
            }

            if (key == Key.Escape)
            {
                var keyboard = input != null && input.Keyboards.Count > 0 ? input.Keyboards[0] : null;
                var shiftHeld = keyboard != null && (keyboard.IsKeyPressed(Key.ShiftLeft) || keyboard.IsKeyPressed(Key.ShiftRight));
                if (shiftHeld && options.OnLogoffRequested != null)
                {
                    options.OnLogoffRequested();
                    return;
                }

                if (options.Hud != null && options.Hud.TryDismissEscapeModal())
                    return;

                // Retail ClientUISystem::OnAction (UI.c:914-974):
                // 1) cancel charging jump, 2) cancel active drag, 3) interrupt auto-run / attack, 4) exit use-target mode,
                // 5) clear current selected target, 6) toggle Options panel (0x1000001B -> 0x10000202).
                if (wasJumpHeld && !cancelJumpPending)
                {
                    cancelJumpPending = true;
                    return;
                }

                if (options.Hud != null && (options.Hud.IsDraggingItem || options.Hud.IsDraggingSpell))
                {
                    options.Hud.CancelItemDrag();
                    return;
                }

                var interrupted = false;
                if (autoRun)
                {
                    autoRun = false;
                    interrupted = true;
                }
                if (options.OnInterruptAction != null && options.OnInterruptAction())
                    interrupted = true;
                if (interrupted)
                    return;

                if (options.Hud != null && options.Hud.IsUseTargetMode)
                {
                    options.Hud.CancelUseTargetMode();
                    return;
                }

                if (options.OnClearSelection != null && options.OnClearSelection())
                    return;

                if (options.Hud != null)
                    options.Hud.ToggleOptionsPanel();
                else if (options.OnHostUpdate == null)
                    window.Close();
                return;
            }

            if (options.PlayerBody != null && followCamera != null)
            {
                var combatKb = input != null && input.Keyboards.Count > 0 ? input.Keyboards[0] : null;
                var shiftHeldCombat = combatKb != null && (combatKb.IsKeyPressed(Key.ShiftLeft) || combatKb.IsKeyPressed(Key.ShiftRight));
                var ctrlHeldCombat = combatKb != null && (combatKb.IsKeyPressed(Key.ControlLeft) || combatKb.IsKeyPressed(Key.ControlRight));
                var altHeldCombat = combatKb != null && (combatKb.IsKeyPressed(Key.AltLeft) || combatKb.IsKeyPressed(Key.AltRight));
                if (ctrlHeldCombat && key == Key.C)
                {
                    if (options.Hud != null && options.Hud.HasChatLogSelection)
                    {
                        var copiedLog = options.Hud.CopyChatLogSelection();
                        if (!string.IsNullOrEmpty(copiedLog) && combatKb != null)
                            combatKb.ClipboardText = copiedLog;
                    }
                    return;
                }
                var combatMode = options.Hud?.CurrentCombatMode ?? CombatMode.NonCombat;
                if (ctrlHeldCombat && !inPortalSpace && combatMode == CombatMode.Magic)
                {
                    // Retail ID_InputMap_MagicCombat (0x10000005): Ctrl+Insert/PgUp/Delete/PgDn jump to First/Last spell tab or spell.
                    switch (key)
                    {
                        case Key.Insert:
                            options.Hud?.SelectFirstSpellBarTab();
                            return;
                        case Key.PageUp:
                            options.Hud?.SelectLastSpellBarTab();
                            return;
                        case Key.Delete:
                            options.Hud?.SelectFirstSpellBarSelection();
                            return;
                        case Key.PageDown:
                            options.Hud?.SelectLastSpellBarSelection();
                            return;
                    }
                }
                var keyName = FormatBindKeyName(key);
                if (options.Hud != null && options.Hud.Keyboard.TryResolveAction(keyName, shiftHeldCombat, ctrlHeldCombat, altHeldCombat, out var boundAction))
                {
                    if (DispatchKeyboardAction(key, boundAction, combatMode, ctrlHeldCombat))
                        return;
                }
                if (ctrlHeldCombat || altHeldCombat)
                    return;
                // Offline viewer fallback when no HudController keymap is attached.
                if (options.Hud == null)
                    switch (key)
                    {
                        case Key.Q:
                            autoRun = !autoRun;
                            break;
                        case Key.Keypad0:
                            followCamera.ResetToDefault();
                            break;
                        case Key.KeypadDecimal:
                            followCamera.EnterInHead();
                            break;
                        case Key.V:
                            if (followCamera.FirstPerson)
                                followCamera.ResetToDefault();
                            else
                                followCamera.EnterInHead();
                            break;
                        case Key.Keypad5:
                            followCamera.ToggleLookDown();
                            break;
                        case Key.KeypadEnter:
                            followCamera.ToggleMapMode();
                            break;
                    }
            }
        }

        private void OnKeyUp(Key key)
        {
            if (heldEditKey == key)
                heldEditKey = null;

            // The key ends its attack whatever has taken the input since it went down.
            if (heldAttackKeys.Remove(key))
                options.OnAttackKey?.Invoke(default, false);
        }

        private void PressAttackKey(Key key, AttackHeight height)
        {
            if (heldAttackKeys.Add(key))
                options.OnAttackKey?.Invoke(height, true);
        }

        private bool DispatchKeyboardAction(Key key, string actionKey, CombatMode combatMode, bool ctrlHeld)
        {
            switch (actionKey)
            {
                case "ToggleCombat":
                    options.OnCombatToggle?.Invoke();
                    return true;
                case "AttackHigh":
                    if (!inPortalSpace)
                    {
                        if (combatMode == CombatMode.Magic)
                        {
                            if (ctrlHeld)
                                options.Hud?.SelectLastSpellBarSelection();
                            else
                                options.Hud?.StepSpellBarSelection(1);
                        }
                        else if (combatMode == CombatMode.Melee || combatMode == CombatMode.Missile)
                            PressAttackKey(key, AttackHeight.High);
                    }
                    return true;
                case "AttackMedium":
                    if (!inPortalSpace)
                    {
                        if (combatMode == CombatMode.Magic)
                            options.Hud?.CastSelectedSpell();
                        else if (combatMode == CombatMode.Melee || combatMode == CombatMode.Missile)
                            PressAttackKey(key, AttackHeight.Medium);
                    }
                    return true;
                case "AttackLow":
                    if (!inPortalSpace)
                    {
                        if (combatMode == CombatMode.Magic)
                        {
                            if (ctrlHeld)
                                options.Hud?.SelectFirstSpellBarSelection();
                            else
                                options.Hud?.StepSpellBarSelection(-1);
                        }
                        else if (combatMode == CombatMode.Melee || combatMode == CombatMode.Missile)
                            PressAttackKey(key, AttackHeight.Low);
                    }
                    return true;
                case "StepPowerUp":
                    if (!inPortalSpace)
                    {
                        if (combatMode == CombatMode.Magic)
                            options.Hud?.StepSpellBarTab(1);
                        else if (combatMode == CombatMode.Melee || combatMode == CombatMode.Missile)
                            options.Hud?.StepDesiredAttackPower(1);
                    }
                    return true;
                case "StepPowerDown":
                    if (!inPortalSpace)
                    {
                        if (combatMode == CombatMode.Magic)
                            options.Hud?.StepSpellBarTab(-1);
                        else if (combatMode == CombatMode.Melee || combatMode == CombatMode.Missile)
                            options.Hud?.StepDesiredAttackPower(-1);
                    }
                    return true;
                case "ToggleChatEntry":
                    if (options.Hud != null)
                        options.Hud.ChatFocused = true;
                    return true;
                case "AutoRun":
                    if (options.OnHostPlayerInput != null)
                        toggleAutoRunPending = true;
                    else
                        autoRun = !autoRun;
                    return true;
                case "MovementStop":
                    if (options.OnHostPlayerInput != null)
                        stopMovementPending = true;
                    else
                        autoRun = false;
                    return true;
                case "CameraFirstPerson":
                    if (!inPortalSpace)
                        followCamera?.EnterInHead();
                    return true;
                case "CameraCenter":
                    if (!inPortalSpace)
                        followCamera?.ResetToDefault();
                    return true;
                case "CameraLookDown":
                    if (!inPortalSpace)
                        followCamera?.ToggleLookDown();
                    return true;
                case "CameraMapMode":
                    if (!inPortalSpace)
                        followCamera?.ToggleMapMode();
                    return true;
                case "ClosestEnemy":
                    if (!inPortalSpace)
                        options.OnSelectionKey?.Invoke(SelectionKeyAction.ClosestCompassItem);
                    return true;
                case "PrevCompassItem":
                    if (!inPortalSpace)
                        options.OnSelectionKey?.Invoke(SelectionKeyAction.PreviousCompassItem);
                    return true;
                case "NextCompassItem":
                    if (!inPortalSpace)
                        options.OnSelectionKey?.Invoke(SelectionKeyAction.NextCompassItem);
                    return true;
                case "ClosestItem":
                    if (!inPortalSpace)
                        options.OnSelectionKey?.Invoke(SelectionKeyAction.ClosestItem);
                    return true;
                case "PrevItem":
                    if (!inPortalSpace)
                        options.OnSelectionKey?.Invoke(SelectionKeyAction.PreviousItem);
                    return true;
                case "NextItem":
                    if (!inPortalSpace)
                        options.OnSelectionKey?.Invoke(SelectionKeyAction.NextItem);
                    return true;
                case "ClosestMonster":
                    if (!inPortalSpace)
                        options.OnSelectionKey?.Invoke(SelectionKeyAction.ClosestMonster);
                    return true;
                case "PrevEnemy":
                    if (!inPortalSpace)
                        options.OnSelectionKey?.Invoke(SelectionKeyAction.PreviousMonster);
                    return true;
                case "NextEnemy":
                    if (!inPortalSpace)
                        options.OnSelectionKey?.Invoke(SelectionKeyAction.NextMonster);
                    return true;
                case "ClosestPlayer":
                    if (!inPortalSpace)
                        options.OnSelectionKey?.Invoke(SelectionKeyAction.ClosestPlayer);
                    return true;
                case "PrevPlayer":
                    if (!inPortalSpace)
                        options.OnSelectionKey?.Invoke(SelectionKeyAction.PreviousPlayer);
                    return true;
                case "NextPlayer":
                    if (!inPortalSpace)
                        options.OnSelectionKey?.Invoke(SelectionKeyAction.NextPlayer);
                    return true;
                case "PreviousSelection":
                    if (!inPortalSpace)
                        options.OnSelectionKey?.Invoke(SelectionKeyAction.PreviousSelection);
                    return true;
                case "SelectLastAttacker":
                    if (!inPortalSpace)
                        options.OnSelectLastAttacker?.Invoke();
                    return true;
                case "SelectClosestCorpse":
                    if (!inPortalSpace)
                        options.OnSelectionKey?.Invoke(SelectionKeyAction.ClosestUnopenedCorpse);
                    return true;
                case "SelectNextCorpse":
                    if (!inPortalSpace)
                        options.OnSelectionKey?.Invoke(SelectionKeyAction.NextUnopenedCorpse);
                    return true;
                case "UseClosestCorpse":
                    if (!inPortalSpace)
                        options.OnSelectionKey?.Invoke(SelectionKeyAction.UseClosestUnopenedCorpse);
                    return true;
                case "UseNextCorpse":
                    if (!inPortalSpace)
                        options.OnSelectionKey?.Invoke(SelectionKeyAction.UseNextUnopenedCorpse);
                    return true;
                case "SelectNextFellow":
                    if (!inPortalSpace)
                        options.OnSelectFellow?.Invoke(true);
                    return true;
                case "SelectPrevFellow":
                    if (!inPortalSpace)
                        options.OnSelectFellow?.Invoke(false);
                    return true;
                case "TargetSelf":
                    if (!inPortalSpace)
                        options.OnSelectSelf?.Invoke();
                    return true;
                case "Examine":
                    options.OnExamineSelected?.Invoke();
                    return true;
                case "UseSelection":
                    options.OnUseSelected?.Invoke();
                    return true;
                case "PickupSelection":
                    options.OnPickupSelected?.Invoke();
                    return true;
                case "SplitStack":
                    if (!inPortalSpace && options.Hud != null && options.Hud.SelectedItemStackCount >= 2)
                        options.Hud.FocusStackSplitEntry();
                    return true;
                case "ToggleFloatChat1":
                case "ToggleFloatChat2":
                case "ToggleFloatChat3":
                case "ToggleFloatChat4":
                    options.Hud?.ToggleFloatingChatWindow(actionKey[^1] - '0');
                    return true;
                case "CreateShortcut":
                case "PutInMainPack":
                case "GiveSelection":
                case "DropSelection":
                    if (!inPortalSpace)
                        options.OnItemKey?.Invoke(actionKey switch
                        {
                            "CreateShortcut" => ItemKeyAction.CreateShortcut,
                            "PutInMainPack" => ItemKeyAction.PutInMainPack,
                            "GiveSelection" => ItemKeyAction.GiveToPreviousSelection,
                            _ => ItemKeyAction.Drop
                        });
                    return true;
                case var shortcut when shortcut.StartsWith("Shortcut", StringComparison.Ordinal):
                    if (!inPortalSpace && options.Hud != null)
                    {
                        var idx = int.Parse(shortcut.AsSpan("Shortcut".Length), CultureInfo.InvariantCulture) - 1;
                        if (idx < 9 && !ctrlHeld && combatMode == CombatMode.Magic)
                            options.Hud.CastSpellBarQuickSlot(idx);
                        else
                            options.Hud.ActivateShortcut(idx);
                    }
                    return true;
                case var select when select.StartsWith("SelectShortcut", StringComparison.Ordinal):
                    if (!inPortalSpace)
                        options.Hud?.ActivateShortcut(int.Parse(select.AsSpan("SelectShortcut".Length), CultureInfo.InvariantCulture) - 1, use: false);
                    return true;
                case "CastSpell":
                    if (!inPortalSpace)
                        options.Hud?.CastSelectedSpell();
                    return true;
                case "ToggleInventory":
                    ToggleDockTab(HudPanelTab.Inventory);
                    return true;
                case "ToggleCharacter":
                    ToggleDockTab(HudPanelTab.Paperdoll);
                    return true;
                case "ToggleAttributes":
                    options.Hud?.TogglePanelSubPage(HudPanelTab.Paperdoll, HudController.CharAttrPageId);
                    return true;
                case "ToggleSkills":
                    options.Hud?.TogglePanelSubPage(HudPanelTab.Paperdoll, HudController.CharSkillPageId);
                    return true;
                case "ToggleSpellbook":
                    options.Hud?.TogglePanelSubPage(HudPanelTab.Spellbook, HudController.SpellbookPageContentId);
                    return true;
                case "ToggleComponents":
                    options.Hud?.TogglePanelSubPage(HudPanelTab.Spellbook, HudController.SpellComponentsPageId);
                    return true;
                case "ToggleMap":
                    ToggleDockTab(HudPanelTab.Map);
                    return true;
                case "ToggleQuest":
                    ToggleDockTab(HudPanelTab.Journal);
                    return true;
                case "ToggleSocial":
                    ToggleDockTab(HudPanelTab.Social);
                    return true;
                case "ToggleAllegiance":
                    options.Hud?.TogglePanelSubPage(HudPanelTab.Social, HudController.SocialAllegiancePageId);
                    return true;
                case "ToggleFellowship":
                    options.Hud?.TogglePanelSubPage(HudPanelTab.Social, HudController.SocialFellowshipPageId);
                    return true;
                case "ToggleOptions":
                    ToggleDockTab(HudPanelTab.Options);
                    return true;
                case "Screenshot":
                    var screenshotDir = ClientPaths.ScreenshotsDirectory;
                    Directory.CreateDirectory(screenshotDir);
                    RequestScreenshot(Path.Combine(screenshotDir, $"screenshot-{DateTime.Now:yyyyMMdd-HHmmss}.png"));
                    return true;
                case "EmoteWave":
                    options.OnBoundEmote?.Invoke("wave");
                    return true;
                case "EmoteBow":
                    options.OnBoundEmote?.Invoke("bow");
                    return true;
                case "EmoteCheer":
                    options.OnBoundEmote?.Invoke("cheer");
                    return true;
                case "EmoteLaugh":
                    options.OnBoundEmote?.Invoke("laugh");
                    return true;
                case "EmoteCry":
                    options.OnBoundEmote?.Invoke("cry");
                    return true;
                case "EmoteSit":
                    options.OnBoundEmote?.Invoke("sit");
                    return true;
                case "EmoteCrouch":
                    options.OnBoundEmote?.Invoke("crouch");
                    return true;
                case "EmoteSleep":
                    options.OnBoundEmote?.Invoke("sleep");
                    return true;
                case "EmoteReady":
                    options.OnBoundEmote?.Invoke("ready");
                    return true;
                case "EmotePoint":
                    options.OnBoundEmote?.Invoke("point");
                    return true;
                case "EmoteSalute":
                    options.OnBoundEmote?.Invoke("salute");
                    return true;
                default:
                    return false;
            }
        }

        private bool IsBindKeyPressed(IKeyboard kb, string keyName)
        {
            if (kb == null || string.IsNullOrWhiteSpace(keyName))
                return false;

            if (keyName.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                return kb.IsKeyPressed(Key.ShiftLeft) || kb.IsKeyPressed(Key.ShiftRight);
            if (keyName.Equals("Ctrl", StringComparison.OrdinalIgnoreCase))
                return kb.IsKeyPressed(Key.ControlLeft) || kb.IsKeyPressed(Key.ControlRight);
            if (keyName.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                return kb.IsKeyPressed(Key.AltLeft) || kb.IsKeyPressed(Key.AltRight);

            var key = keyName.ToUpperInvariant() switch
            {
                "`" => Key.GraveAccent,
                "NUM0" => Key.Keypad0,
                "NUM1" => Key.Keypad1,
                "NUM2" => Key.Keypad2,
                "NUM3" => Key.Keypad3,
                "NUM4" => Key.Keypad4,
                "NUM5" => Key.Keypad5,
                "NUM6" => Key.Keypad6,
                "NUM7" => Key.Keypad7,
                "NUM8" => Key.Keypad8,
                "NUM9" => Key.Keypad9,
                "NUMADD" => Key.KeypadAdd,
                "NUMSUBTRACT" => Key.KeypadSubtract,
                "NUMDECIMAL" => Key.KeypadDecimal,
                "NUMENTER" => Key.KeypadEnter,
                "NUMMULTIPLY" => Key.KeypadMultiply,
                "NUMDIVIDE" => Key.KeypadDivide,
                "0" => Key.Number0,
                "1" => Key.Number1,
                "2" => Key.Number2,
                "3" => Key.Number3,
                "4" => Key.Number4,
                "5" => Key.Number5,
                "6" => Key.Number6,
                "7" => Key.Number7,
                "8" => Key.Number8,
                "9" => Key.Number9,
                _ => Enum.TryParse<Key>(keyName, ignoreCase: true, out var parsed) ? parsed : Key.Unknown
            };
            // retail: the alternate camera mode takes the arrow keys from movement
            if (cameraArrows && key is Key.Up or Key.Down or Key.Left or Key.Right)
                return false;
            return key != Key.Unknown && kb.IsKeyPressed(key);
        }

        private bool IsCameraHeld(IKeyboard kb, string actionKey, Key numpad, Key arrow) =>
            IsActionHeld(kb, actionKey, numpad) || (cameraArrows && kb.IsKeyPressed(arrow));

        private bool IsActionHeld(IKeyboard kb, string actionKey, Key fallbackA, Key fallbackB = Key.Unknown, bool allowAlt = false)
        {
            if (options.Hud != null)
                return options.Hud.Keyboard.IsActionHeld(actionKey, token => IsBindKeyPressed(kb, token), allowAlt);

            if (kb.IsKeyPressed(Key.ControlLeft) || kb.IsKeyPressed(Key.ControlRight))
                return false;
            if (!allowAlt && (kb.IsKeyPressed(Key.AltLeft) || kb.IsKeyPressed(Key.AltRight)))
                return false;
            return kb.IsKeyPressed(fallbackA) || (fallbackB != Key.Unknown && kb.IsKeyPressed(fallbackB));
        }

        private void ToggleDockTab(HudPanelTab tab)
        {
            if (options.Hud == null)
                return;
            if (options.Hud.ShowPanelsDock && options.Hud.ActiveTab == tab)
                options.Hud.ShowPanelsDock = false;
            else
            {
                options.Hud.ShowPanelsDock = true;
                options.Hud.SelectTab(tab);
            }
        }

        internal void TrackTarget(Vector3? point)
        {
            if (followCamera != null)
                followCamera.TrackPoint = point;
        }

        private void SetCursorLocked(IMouse mouse, bool locked)
        {
            if (mouse?.Cursor == null)
                return;

            try
            {
                mouse.Cursor.CursorMode = locked ? CursorMode.Raw : CursorMode.Normal;
            }
            catch
            {
                try
                {
                    mouse.Cursor.CursorMode = locked ? CursorMode.Disabled : CursorMode.Normal;
                }
                catch
                {
                    // Ignore platforms that do not expose cursor locking.
                }
            }
        }

        private void EndMouseLook()
        {
            mouseTurnSpeed = 0f;
            pendingLookDelta = Vector2.Zero;
            mouseLookExtentX = mouseLookExtentY = 0;
            lastMouseFilterTime = -10.0;
            if (lookMouse != null)
            {
                SetCursorLocked(lookMouse, false);
                lookMouse = null;
            }
        }

        private void OnMouseMove(IMouse mouse, Vector2 point)
        {
            var (mx, my) = ToFramebufferPoint(point);
            var mods = GetCurrentKeyModifiers();
            if (options.Hud != null)
            {
                options.Hud.ShiftHeld = (mods & ModKeyModifiers.Shift) != 0;
                options.Hud.CurrentKeyModifiers = mods;
            }
            if (options.OnModMouseMove != null && options.OnModMouseMove(mx, my, mods))
            {
                lastMouse = point;
                return;
            }
            ActiveScreen?.HandleMouseMove(mx, my);

            var isLooking = !inPortalSpace && (rightLookActive || middleMouseDown);
            if (isLooking)
                pendingLookDelta += point - lastMouse;
            if (leftMouseDown && leftWorldDragPending && !isLooking && Vector2.DistanceSquared(point, leftPressPos) >= 16f)
            {
                leftWorldDragPending = false;
                var (pressX, pressY) = ToFramebufferPoint(leftPressPos);
                var (rayOrigin, rayDir) = ScreenPointToWorldRay(pressX, pressY);
                options.OnWorldDragStart?.Invoke(rayOrigin, rayDir, mx, my);
            }
            lastMouse = point;
        }

        // retail: UIElement_SmartBoxWrapper::Global_Loop looks under the cursor every frame, so what walks under a still mouse is found too
        private void StepWorldHover()
        {
            if (input == null || options.SkipWorldRender || options.OnWorldHover == null || rightLookActive || middleMouseDown
                || elapsedSeconds - lastWorldHoverPickTime < 0.05)
                return;

            lastWorldHoverPickTime = elapsedSeconds;
            var (mx, my) = ToFramebufferPoint(lastMouse);
            if (ActiveScreen == null || !ActiveScreen.ContainsPoint(mx, my))
            {
                var (rayOrigin, rayDir) = ScreenPointToWorldRay(mx, my);
                options.OnWorldHover(rayOrigin, rayDir);
            }
            else if (options.Hud != null)
                options.Hud.WorldHoverTooltip = null;
        }

        // retail: CameraSet::MouseLookHandler takes one delta a frame, at about 60 frames a second, and a zero once the mouse has rested 0.2 s
        private void StepMouseLook()
        {
            if (inPortalSpace || !(rightLookActive || middleMouseDown))
            {
                pendingLookDelta = Vector2.Zero;
                mouseLookExtentX = mouseLookExtentY = 0;
                mouseTurnSpeed = 0f;
                return;
            }

            if (elapsedSeconds - lastMouseLookStep < 1.0 / 60)
                return;
            lastMouseLookStep = elapsedSeconds;

            var firstPerson = followCamera != null && followCamera.FirstPerson;
            // Without mouse turning a turn is one 8 degree step of the character, which the host takes while the speed is set.
            if (!turnWithTheMouse)
                mouseTurnSpeed = 0f;

            var delta = pendingLookDelta;
            pendingLookDelta = Vector2.Zero;
            if (delta != Vector2.Zero)
                lastMouseInputTime = elapsedSeconds;
            else if (elapsedSeconds - lastMouseInputTime < 0.2)
                return;

            // retail: CameraSet::FilterMouseInput
            var previous = elapsedSeconds - lastMouseFilterTime <= 0.25 ? (lastFilteredDelta + delta) * 0.5f : delta;
            lastFilteredDelta = Vector2.Lerp(delta, previous, mouseLookSmoothing);
            lastMouseFilterTime = elapsedSeconds;

            var move = lastFilteredDelta * (mouseLookSensitivity * 0.06666667f) * (invertMouseY ? -1f : 1f);
            // retail: a direction of the mouse counts once it has moved for more than five frames
            mouseLookExtentX = move.X == 0f ? 0 : mouseLookExtentX + 1;
            mouseLookExtentY = move.Y == 0f ? 0 : mouseLookExtentY + 1;
            var x = mouseLookExtentX > 5 ? move.X : 0f;
            var y = mouseLookExtentY > 5 ? move.Y : 0f;

            if (followCamera == null)
            {
                yaw -= x * FollowCamera.AdjustmentAngle;
                pitch = Math.Clamp(pitch - y * FollowCamera.AdjustmentAngle, -1.55f, 1.55f);
                return;
            }

            var steersPlayer = options.PlayerBody != null && (turnWithTheMouse || firstPerson);
            if (turnWithTheMouse)
            {
                mouseTurnSpeed = 0f;
                if (MathF.Abs(x) >= 0.02f && steersPlayer)
                    // retail: CameraSet::Rotate turns the other way round in first person
                    mouseTurnSpeed = MathF.CopySign(Math.Min(1.5f, MathF.Abs(x) * 2f), firstPerson ? x : -x);
            }
            else if (steersPlayer && x != 0f)
                mouseTurnSpeed = MathF.CopySign(1f, x);

            if (!steersPlayer)
                followCamera.AdjustYaw(x * FollowCamera.AdjustmentAngle);

            var tilt = y * FollowCamera.AdjustmentAngle;
            followCamera.AdjustPitch(-(turnWithTheMouse ? tilt * 0.25f : tilt));
        }

        private void ApplyCameraNumpadControls(IKeyboard keyboard, float dt)
        {
            if (followCamera == null || inPortalSpace)
                return;

            // retail: a unit of adjustment is AdjustmentSpeed times the frame's time
            var amount = followCamera.AdjustmentSpeed * Math.Min(dt, 0.1f);
            var turn = amount * FollowCamera.AdjustmentAngle;
            if (!followCamera.FirstPerson)
            {
                if (IsCameraHeld(keyboard, "CameraLeft", Key.Keypad4, Key.Left))
                    followCamera.AdjustYaw(-turn);
                if (IsCameraHeld(keyboard, "CameraRight", Key.Keypad6, Key.Right))
                    followCamera.AdjustYaw(turn);
            }
            // retail: with mouse turning the camera tilts a quarter as fast
            var tilt = turnWithTheMouse ? turn * 0.25f : turn;
            if (IsCameraHeld(keyboard, "CameraUp", Key.Keypad8, Key.Up))
                followCamera.AdjustPitch(tilt, dt * 60f);
            if (IsCameraHeld(keyboard, "CameraDown", Key.Keypad2, Key.Down))
                followCamera.AdjustPitch(-tilt, dt * 60f);
            if (IsActionHeld(keyboard, "CameraZoomOut", Key.KeypadAdd))
                followCamera.Zoom(amount);
            if (IsActionHeld(keyboard, "CameraZoomIn", Key.KeypadSubtract))
                followCamera.Zoom(-amount);
        }

        private static int ResolveAxis(bool pos, bool neg, ref bool wasPos, ref bool wasNeg, ref int lastDir)
        {
            if (pos && !wasPos)
                lastDir = 1;
            if (neg && !wasNeg)
                lastDir = -1;
            wasPos = pos;
            wasNeg = neg;

            if (pos && neg)
                return lastDir;
            if (pos)
                return 1;
            if (neg)
                return -1;
            return 0;
        }

        internal bool DispatchRightClick(int x, int y)
        {
            if (options.Hud != null && ActiveScreen == options.Hud && (options.Hud.IsUseTargetMode || options.Hud.IsDraggingItem || options.Hud.ContainsPoint(x, y)))
            {
                options.Hud.HandleRightClick(x, y);
                return true;
            }
            if (ActiveScreen != null && ActiveScreen.ContainsPoint(x, y))
                return false;

            if (!options.SkipWorldRender && options.OnWorldClick != null)
            {
                var (rayOrigin, rayDir) = ScreenPointToWorldRay(x, y);
                options.OnWorldClick(rayOrigin, rayDir, WorldClickKind.RightExamine);
                return true;
            }
            return false;
        }

        internal bool DispatchSpecialKey(string keyName)
        {
            if (string.IsNullOrEmpty(keyName))
                return false;

            Key? parsed = keyName.ToLowerInvariant() switch
            {
                "enter" or "return" => Key.Enter,
                "escape" or "esc" => Key.Escape,
                "backspace" or "bs" => Key.Backspace,
                "delete" or "del" => Key.Delete,
                "tab" => Key.Tab,
                "space" => Key.Space,
                "up" => Key.Up,
                "down" => Key.Down,
                "left" => Key.Left,
                "right" => Key.Right,
                "home" => Key.Home,
                "end" => Key.End,
                "tilde" or "grave" or "combat" => Key.GraveAccent,
                "0" => Key.Number0,
                "1" => Key.Number1,
                "2" => Key.Number2,
                "3" => Key.Number3,
                "4" => Key.Number4,
                "5" => Key.Number5,
                "6" => Key.Number6,
                "7" => Key.Number7,
                "8" => Key.Number8,
                "9" => Key.Number9,
                _ => Enum.TryParse<Key>(keyName, ignoreCase: true, out var k) ? k : (Key?)null
            };
            if (!parsed.HasValue)
                return false;

            OnKeyDown(parsed.Value);
            OnKeyUp(parsed.Value);
            return true;
        }
    }
}
