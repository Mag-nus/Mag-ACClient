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
            heldEditKeyNextRepeat = InputSettings.KeyRepeatDelaySeconds;
        }

        private bool IsModTextInputFocused => options.IsModTextInputFocused != null && options.IsModTextInputFocused();

        private void StepTextKeyRepeat(double deltaTime, IKeyboard keyboard)
        {
            if (!heldEditKey.HasValue)
                return;

            var key = heldEditKey.Value;
            var inTextMode = IsModTextInputFocused || options.SkipWorldRender || (options.Hud != null && options.Hud.AnyTextInputFocused);
            if (!windowFocused || !inTextMode || keyboard == null || !keyboard.IsKeyPressed(key))
            {
                heldEditKey = null;
                return;
            }

            heldEditKeyElapsed += deltaTime;
            var fires = 0;
            while (heldEditKeyElapsed >= heldEditKeyNextRepeat && fires < 4)
            {
                heldEditKeyNextRepeat += InputSettings.KeyRepeatIntervalSeconds;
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

            var modifiers = GetCurrentKeyModifiers();
            var shift = modifiers.HasFlag(ModKeyModifiers.Shift);
            var ctrl = modifiers.HasFlag(ModKeyModifiers.Control);
            ChatEditKey? editKey = key switch
            {
                Key.Enter or Key.KeypadEnter => ChatEditKey.Enter,
                Key.Escape => ChatEditKey.Escape,
                Key.Backspace => ChatEditKey.Backspace,
                Key.Delete => ChatEditKey.Delete,
                Key.Left => ctrl ? ChatEditKey.WordLeft : ChatEditKey.Left,
                Key.Right => ctrl ? ChatEditKey.WordRight : ChatEditKey.Right,
                Key.Home => ctrl ? ChatEditKey.TextStart : ChatEditKey.Home,
                Key.End => ctrl ? ChatEditKey.TextEnd : ChatEditKey.End,
                Key.Up => ChatEditKey.Up,
                Key.Down => ChatEditKey.Down,
                Key.PageUp => ChatEditKey.PageUp,
                Key.PageDown => ChatEditKey.PageDown,
                // not with AltGr, which arrives as Ctrl+Alt and types a character
                Key.A when ctrl && !modifiers.HasFlag(ModKeyModifiers.Alt) => ChatEditKey.SelectAll,
                _ => null
            };

            if (options.SkipWorldRender)
            {
                if (editKey.HasValue && ActiveScreen?.HandleChatKey(editKey.Value, shift) == true)
                    return;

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

            if (options.Hud == null || !options.Hud.AnyTextInputFocused)
                return;

            if (key == Key.Tab)
            {
                if (!options.Hud.Help.HasFocus)
                    options.Hud.ChatFocused = false;
                return;
            }

            if (editKey.HasValue)
                options.Hud.HandleChatKey(editKey.Value, shift);
        }

        // Cut, copy and paste in the screen's focused text field. False for any other key.
        private bool TryClipboardKey(Key key, IUiScreen screen)
        {
            var modifiers = GetCurrentKeyModifiers();
            var shift = modifiers.HasFlag(ModKeyModifiers.Shift);
            var ctrl = modifiers.HasFlag(ModKeyModifiers.Control);
            var cut = (ctrl && key == Key.X) || (shift && key == Key.Delete);
            if (cut || (ctrl && (key == Key.C || key == Key.Insert)))
            {
                var copied = screen.CopySelectedText(cut);
                if (!string.IsNullOrEmpty(copied))
                    input.Keyboards[0].ClipboardText = copied;
                return true;
            }
            if ((ctrl && key == Key.V) || (shift && key == Key.Insert))
            {
                screen.PasteText(input.Keyboards[0].ClipboardText);
                return true;
            }
            return false;
        }

        private void OnKeyDown(Key key)
        {
            PressBindKey(FormatBindKeyName(key));
            if (IsModTextInputFocused)
            {
                BeginEditKeyRepeat(key);
                options.OnModKeyDown?.Invoke(FormatBindKeyName(key), GetCurrentKeyModifiers());
                return;
            }

            if (options.OnModKeyDown != null
                && (options.Hud == null || (!options.Hud.AnyTextInputFocused && !options.Hud.IsAwaitingKeybind))
                && options.OnModKeyDown(FormatBindKeyName(key), GetCurrentKeyModifiers()))
                return;

            if (options.SkipWorldRender)
            {
                if (ActiveScreen?.HandleKeyPress() == true)
                    return;

                if (ActiveScreen != null && TryClipboardKey(key, ActiveScreen))
                    return;

                if (key == Key.F1)
                {
                    ActiveScreen?.OpenHelp();
                    return;
                }

                BeginEditKeyRepeat(key);
                DispatchTextEditKey(key);
                return;
            }

            // a keyboard page cell that waits takes the key on its release
            if (options.Hud != null && options.Hud.IsAwaitingKeybind)
                return;

            if (options.Hud != null && options.Hud.Keyboard.IsOpen && !options.Hud.HasTextPrompt && !options.Hud.Help.HasFocus)
            {
                if (key == Key.Escape)
                    options.Hud.TryDismissEscapeModal();
                else
                {
                    // retail: the key that toggles the keyboard page also closes it
                    var name = FormatBindKeyName(key);
                    keysToKeyboardPage.Add(name);
                    if (options.Hud.Keyboard.TryResolvePress(name, out var action) && action == "ToggleKeyboard")
                        DispatchKeyboardAction(name, action);
                }
                return;
            }

            if (options.Hud != null && options.Hud.AnyTextInputFocused)
            {
                if (TryClipboardKey(key, options.Hud))
                    return;

                BeginEditKeyRepeat(key);
                DispatchTextEditKey(key);
                return;
            }

            if (key == Key.Escape)
            {
                keysToBindings.Add("Escape");
                string escapeAction = null;
                options.Hud?.Keyboard.TryResolvePress("Escape", out escapeAction);
                var endsSession = options.Hud == null
                    ? GetCurrentKeyModifiers().HasFlag(ModKeyModifiers.Shift)
                    : escapeAction == "EndSession";
                if (endsSession && options.OnLogoffRequested != null)
                {
                    options.OnLogoffRequested();
                    return;
                }

                if (escapeAction != null && DispatchKeyboardAction("Escape", escapeAction))
                    return;

                // Retail ClientUISystem::OnAction (UI.c:914-974):
                // 1) cancel charging jump, 2) close what has the focus, 3) cancel active drag, 4) interrupt auto-run / attack,
                // 5) exit use-target mode, 6) clear current selected target, 7) toggle Options panel (0x1000001B -> 0x10000202).
                if (wasJumpHeld && !cancelJumpPending)
                {
                    cancelJumpPending = true;
                    return;
                }

                if (options.Hud != null && options.Hud.TryDismissEscapeModal())
                    return;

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
                var combatKb = Keyboard;
                var held = GetCurrentKeyModifiers();
                var ctrlHeldCombat = held.HasFlag(ModKeyModifiers.Control);
                var altHeldCombat = held.HasFlag(ModKeyModifiers.Alt);
                // retail: UIElement_Text::OnAction takes copy only for a text in use; otherwise the key's binding runs
                if (ctrlHeldCombat && key is Key.C or Key.Insert && options.Hud is { HasChatLogSelection: true })
                {
                    var copiedLog = options.Hud.CopyChatLogSelection();
                    if (!string.IsNullOrEmpty(copiedLog) && combatKb != null)
                        combatKb.ClipboardText = copiedLog;
                    return;
                }
                var combatMode = options.Hud?.CurrentCombatMode ?? CombatMode.NonCombat;
                var keyName = FormatBindKeyName(key);
                keysToBindings.Add(keyName);
                if (options.Hud != null && options.Hud.Keyboard.TryResolvePress(keyName, out var boundAction))
                {
                    if (DispatchKeyboardAction(keyName, boundAction))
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

            var bind = ReleaseBindKey(FormatBindKeyName(key));

            // retail: UIOption_ActionKeyMap::KeyHitHandler takes the release, which has the modifiers of its press
            if (options.Hud != null && options.Hud.IsAwaitingKeybind)
                options.Hud.HandleKeyboardBindInput(bind);
        }

        private void PressBindKey(string keyName)
        {
            var keyboard = options.Hud?.Keyboard;
            keyboard?.PressKey(keyName, name => keyboard.IsKeyDown(name) || IsBindKeyPressed(Keyboard, name), elapsedSeconds, lastMouse);
        }

        // Ends what the key or button holds, and does what is bound to its release, such as a tap.
        // The name it returns has the modifiers of the press before it, as a binding has them.
        private string ReleaseBindKey(string keyName)
        {
            ReleaseBinding(keyName);
            var toBindings = keysToBindings.Remove(keyName);
            var toKeyboardPage = keysToKeyboardPage.Remove(keyName);
            if (options.Hud?.Keyboard.ReleaseKey(keyName, elapsedSeconds) is not { } release)
                return keyName;

            var bind = options.Hud.Keyboard.BindName(keyName, release);
            if ((toBindings || toKeyboardPage) && !options.SkipWorldRender && !options.Hud.IsAwaitingKeybind
                && options.Hud.Keyboard.TryResolveAction(keyName, release, out var action) && (toBindings || action == "ToggleKeyboard"))
            {
                options.Hud.Keyboard.TapAction(action);
                DispatchKeyboardAction(keyName, action);
                ReleaseBinding(keyName);
            }
            return bind;
        }

        // The key or button ends what it holds, whatever has taken the input since it went down.
        private void ReleaseBinding(string keyName)
        {
            heldMouseBinds.Remove(keyName);
            if (heldAttackKeys.Remove(keyName))
                options.OnAttackKey?.Invoke(default, false);
            if (mouseLookBinding == keyName)
            {
                mouseLookBinding = null;
                if (!rightLookActive)
                    EndMouseLook();
            }
        }

        private void PressAttackKey(string keyName, AttackHeight height)
        {
            if (heldAttackKeys.Add(keyName))
                options.OnAttackKey?.Invoke(height, true);
        }

        // in the order of HudKeyActions.MouseButtonNames
        private static readonly MouseButton[] BindButtons =
        {
            MouseButton.Left, MouseButton.Right, MouseButton.Middle, MouseButton.Button4, MouseButton.Button5
        };

        private static string MouseBindName(MouseButton button)
        {
            var index = Array.IndexOf(BindButtons, button);
            return index < 0 ? null : HudKeyActions.MouseButtonNames[index];
        }

        // A bound mouse button acts as a bound key does.
        // False when nothing is bound to it.
        private bool TryPressMouseBinding(string button)
        {
            if (options.SkipWorldRender)
                return false;

            // the viewer without a HUD has no keymap, and looks with the middle button
            if (options.Hud == null)
                return button == "MouseMiddle" && DispatchKeyboardAction(button, "CameraMouseLook");

            keysToBindings.Add(button);
            if (!options.Hud.Keyboard.TryResolvePress(button, out var action))
                return false;

            // retail: CInputManager gives a press to one action, and a player's binding comes before what the button does on its own
            // movement is read every frame, from the buttons whose press came here
            heldMouseBinds.Add(button);
            DispatchKeyboardAction(button, action);
            return true;
        }

        private bool DispatchKeyboardAction(string keyName, string actionKey)
        {
            if (actionKey.StartsWith(HudKeyActions.EmotePrefix, StringComparison.Ordinal))
            {
                options.OnEmoteKey?.Invoke(Enum.Parse<MotionCommand>(actionKey.AsSpan(HudKeyActions.EmotePrefix.Length)));
                return true;
            }
            if (actionKey.StartsWith(HudKeyActions.OptionPrefix, StringComparison.Ordinal))
            {
                options.Hud?.ToggleCharacterOption(Enum.Parse<CharacterOption>(actionKey.AsSpan(HudKeyActions.OptionPrefix.Length)));
                return true;
            }
            // the alternate camera map's actions are the camera's own
            if (actionKey.StartsWith(HudKeyActions.AlternatePrefix, StringComparison.Ordinal))
                actionKey = actionKey[HudKeyActions.AlternatePrefix.Length..];

            switch (actionKey)
            {
                case "ToggleCombat":
                    options.OnCombatToggle?.Invoke();
                    return true;
                case "AttackHigh":
                case "MissileAttackHigh":
                    if (!inPortalSpace)
                        PressAttackKey(keyName, AttackHeight.High);
                    return true;
                case "AttackMedium":
                case "MissileAttackMedium":
                    if (!inPortalSpace)
                        PressAttackKey(keyName, AttackHeight.Medium);
                    return true;
                case "AttackLow":
                case "MissileAttackLow":
                    if (!inPortalSpace)
                        PressAttackKey(keyName, AttackHeight.Low);
                    return true;
                case "StepPowerUp":
                case "MissileAccuracyUp":
                    if (!inPortalSpace)
                        options.Hud?.StepDesiredAttackPower(1);
                    return true;
                case "StepPowerDown":
                case "MissileAccuracyDown":
                    if (!inPortalSpace)
                        options.Hud?.StepDesiredAttackPower(-1);
                    return true;
                case "CastSpell":
                    if (!inPortalSpace)
                        options.Hud?.CastSelectedSpell();
                    return true;
                case "PrevSpell":
                    if (!inPortalSpace)
                        options.Hud?.StepSpellBarSelection(-1);
                    return true;
                case "NextSpell":
                    if (!inPortalSpace)
                        options.Hud?.StepSpellBarSelection(1);
                    return true;
                case "PrevSpellTab":
                    if (!inPortalSpace)
                        options.Hud?.StepSpellBarTab(-1);
                    return true;
                case "NextSpellTab":
                    if (!inPortalSpace)
                        options.Hud?.StepSpellBarTab(1);
                    return true;
                case "FirstSpell":
                    if (!inPortalSpace)
                        options.Hud?.SelectFirstSpellBarSelection();
                    return true;
                case "LastSpell":
                    if (!inPortalSpace)
                        options.Hud?.SelectLastSpellBarSelection();
                    return true;
                case "FirstSpellTab":
                    if (!inPortalSpace)
                        options.Hud?.SelectFirstSpellBarTab();
                    return true;
                case "LastSpellTab":
                    if (!inPortalSpace)
                        options.Hud?.SelectLastSpellBarTab();
                    return true;
                case var slot when slot.StartsWith("SpellSlot", StringComparison.Ordinal):
                    if (!inPortalSpace)
                        options.Hud?.CastSpellBarQuickSlot(int.Parse(slot.AsSpan("SpellSlot".Length), CultureInfo.InvariantCulture) - 1);
                    return true;
                case "BeginChat":
                    // retail: ChatInterface::OnAction selects what is in the entry, so typing replaces it.
                    if (options.Hud != null)
                    {
                        options.Hud.ChatFocused = true;
                        options.Hud.Chat.Input.SelectAll();
                    }
                    return true;
                case "EndSession":
                    options.OnLogoffRequested?.Invoke();
                    return true;
                case "ToggleChatEntry":
                    if (options.Hud != null)
                        options.Hud.ChatFocused = true;
                    return true;
                case "ReplyTell":
                case "ReplyMonarch":
                case "ReplyPatron":
                case "StartCommand":
                    options.Hud?.HandleChatAction(actionKey);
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
                // retail: the camera looks around for as long as the key or button is down
                // retail: CameraManager::OnAction, the alternate camera key holds mouse look too
                case "CameraAlternate":
                case "CameraMouseLook":
                    if (!inPortalSpace && input != null && input.Mice.Count > 0)
                    {
                        mouseLookBinding = keyName;
                        lookMouse = input.Mice[0];
                        lastMouse = lookMouse.Position;
                        SetCursorLocked(lookMouse, true);
                    }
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
                case "TellSelected":
                    if (!inPortalSpace)
                        options.OnItemKey?.Invoke(actionKey switch
                        {
                            "CreateShortcut" => ItemKeyAction.CreateShortcut,
                            "PutInMainPack" => ItemKeyAction.PutInMainPack,
                            "GiveSelection" => ItemKeyAction.GiveToPreviousSelection,
                            "TellSelected" => ItemKeyAction.TellSelected,
                            _ => ItemKeyAction.Drop
                        });
                    return true;
                case var shortcut when shortcut.StartsWith("Shortcut", StringComparison.Ordinal):
                    if (!inPortalSpace && options.Hud != null)
                    {
                        options.Hud.ActivateShortcut(int.Parse(shortcut.AsSpan("Shortcut".Length), CultureInfo.InvariantCulture) - 1);
                    }
                    return true;
                case var select when select.StartsWith("SelectShortcut", StringComparison.Ordinal):
                    if (!inPortalSpace)
                        options.Hud?.ActivateShortcut(int.Parse(select.AsSpan("SelectShortcut".Length), CultureInfo.InvariantCulture) - 1, use: false);
                    return true;
                case "Screenshot":
                    RequestNumberedScreenshot(ClientPaths.ScreenshotsDirectory);
                    return true;
                case "TogglePluginManager":
                    return options.OnTogglePluginManager?.Invoke() == true;
                default:
                    return options.Hud?.HandlePanelKey(actionKey) == true;
            }
        }

        private bool IsBindKeyPressed(IKeyboard kb, string keyName)
        {
            if (kb == null || string.IsNullOrWhiteSpace(keyName))
                return false;

            if (heldMouseBinds.Contains(keyName))
                return true;

            var key = keyName.ToUpperInvariant() switch
            {
                "`" => Key.GraveAccent,
                "SHIFT" => Key.ShiftLeft,
                "RIGHTSHIFT" => Key.ShiftRight,
                "CTRL" => Key.ControlLeft,
                "RIGHTCTRL" => Key.ControlRight,
                "ALT" => Key.AltLeft,
                "RIGHTALT" => Key.AltRight,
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
            // Ctrl+C on a chat log selection copies it, and must not also step.
            if (key == Key.C && options.Hud?.HasChatLogSelection == true && (kb.IsKeyPressed(Key.ControlLeft) || kb.IsKeyPressed(Key.ControlRight)))
                return false;
            return key != Key.Unknown && kb.IsKeyPressed(key);
        }

        private bool IsCameraHeld(IKeyboard kb, string actionKey, Key numpad, Key arrow) =>
            IsActionHeld(kb, actionKey, numpad)
            || (cameraArrows && (options.Hud == null ? arrow != Key.Unknown && kb.IsKeyPressed(arrow) : IsActionHeld(kb, HudKeyActions.AlternatePrefix + actionKey, Key.Unknown)));

        private bool IsActionHeld(IKeyboard kb, string actionKey, Key fallbackA, Key fallbackB = Key.Unknown)
        {
            if (options.Hud != null)
                return options.Hud.Keyboard.IsActionHeld(actionKey, token => IsBindKeyPressed(kb, token));

            return kb.IsKeyPressed(fallbackA) || (fallbackB != Key.Unknown && kb.IsKeyPressed(fallbackB));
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
            LastInputSeconds = elapsedSeconds;
            var (mx, my) = ToFramebufferPoint(point);
            var mods = GetCurrentKeyModifiers();
            if (options.Hud != null)
            {
                options.Hud.ShiftHeld = (mods & ModKeyModifiers.Shift) != 0;
                options.Hud.CurrentKeyModifiers = mods;
            }
            var isLooking = !inPortalSpace && (rightLookActive || mouseLookBinding != null);
            var mouseOverModUi = !isLooking && options.OnModMouseMove != null && options.OnModMouseMove(mx, my, mods);
            if (mouseOverModUi)
            {
                // the screen under the mod interface drops its hover
                ActiveScreen?.HandleMouseMove(-1, -1);
                lastMouse = point;
                return;
            }
            ActiveScreen?.HandleMouseMove(mx, my);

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
            if (input == null || options.SkipWorldRender || options.OnWorldHover == null || rightLookActive || mouseLookBinding != null
                || elapsedSeconds - lastWorldHoverPickTime < 0.05)
                return;

            lastWorldHoverPickTime = elapsedSeconds;
            var (mx, my) = ToFramebufferPoint(lastMouse);
            var (viewportW, viewportH) = ViewportSize;
            // retail: SmartBox::find_object picks wherever the cursor is in the 3D view, whatever lies over it, and nothing outside it
            if (WorldViewRect(viewportW, viewportH).Contains(mx, my))
            {
                var (rayOrigin, rayDir) = ScreenPointToWorldRay(mx, my);
                options.OnWorldHover(rayOrigin, rayDir);
            }
            else
                options.OnWorldHoverLeft?.Invoke();

            // asked again here: a mod window can open or close under a still mouse
            if (options.Hud != null && (options.IsOverModUi?.Invoke(mx, my) == true || ActiveScreen?.ContainsPoint(mx, my) == true))
                options.Hud.WorldHoverTooltip = null;
        }

        // retail: CameraSet::MouseLookHandler takes one delta a frame, at about 60 frames a second, and a zero once the mouse has rested 0.2 s
        private void StepMouseLook()
        {
            if (inPortalSpace || !(rightLookActive || mouseLookBinding != null))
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
            // retail: CameraSet::MouseLookHandler takes a resting mouse only with mouse turning
            else if (!turnWithTheMouse || elapsedSeconds - lastMouseInputTime < 0.2)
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
            {
                if (options.OnHostPlayerInput != null)
                    pendingHeadStep = MathF.Sign(x);
                else
                    mouseTurnSpeed = MathF.CopySign(1f, x);
            }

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
            if (IsCameraHeld(keyboard, "CameraZoomOut", Key.KeypadAdd, Key.Unknown))
                followCamera.Zoom(amount);
            if (IsCameraHeld(keyboard, "CameraZoomIn", Key.KeypadSubtract, Key.Unknown))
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
            var parsed = ParseKey(keyName);
            if (!parsed.HasValue)
                return false;

            OnKeyDown(parsed.Value);
            OnKeyUp(parsed.Value);
            return true;
        }

        private static Key? ParseKey(string keyName)
        {
            if (string.IsNullOrEmpty(keyName))
                return null;

            return keyName.ToLowerInvariant() switch
            {
                "enter" or "return" => Key.Enter,
                "escape" or "esc" => Key.Escape,
                "backspace" or "bs" => Key.Backspace,
                "delete" or "del" => Key.Delete,
                "tab" => Key.Tab,
                "space" => Key.Space,
                "shift" => Key.ShiftLeft,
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
        }
    }
}
