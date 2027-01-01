using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

using ACE.DatLoader;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// The actions a key can be bound to, as the portal dat has them: the action map 0x26000000 gives their names, pages and
    /// conflicts, the keymaps 0x14000000 and 0x14000002 their default keys.
    /// </summary>
    public static class HudKeyActions
    {
        public const string EmotePrefix = "Emote:";
        public const string OptionPrefix = "Option:";
        public const string AlternatePrefix = "Alternate";

        public const uint MeleeMap = 0x10000003u;
        public const uint MissileMap = 0x10000004u;
        public const uint MagicMap = 0x10000005u;
        public const uint AlternateCameraMap = 0x00000006u;

        private static uint ActionMapId => DatManager.PortalDat?.GetDidByEnum(1, 8) ?? 0;

        private static uint[] DefaultKeymapIds => new[]
        {
            DatManager.PortalDat?.GetDidByEnum(0x10000001, 10) ?? 0, DatManager.PortalDat?.GetDidByEnum(1, 10) ?? 0
        };

        // Retail's action ids, under the names the key handlers know them by.
        private static readonly Dictionary<uint, string> Names = new()
        {
            { 0x00000029, "MoveForward" }, { 0x0000002A, "MoveBackward" }, { 0x0000002B, "MovementStop" }, { 0x0000002C, "SidestepRight" },
            { 0x0000002D, "SidestepLeft" }, { 0x0000002E, "TurnRight" }, { 0x0000002F, "TurnLeft" }, { 0x00000030, "AutoRun" },
            { 0x00000031, "Jump" }, { 0x00000032, "ToggleRun" }, { 0x00000033, "CameraZoomIn" }, { 0x00000034, "CameraZoomOut" },
            { 0x00000035, "CameraLeft" }, { 0x00000036, "CameraRight" }, { 0x00000037, "CameraUp" }, { 0x00000038, "CameraDown" },
            { 0x00000039, "CameraCenter" }, { 0x0000003A, "CameraFirstPerson" }, { 0x0000003B, "CameraLookDown" }, { 0x0000003C, "CameraMapMode" },
            { 0x0000003D, "CameraMouseLook" }, { 0x0000003E, "CameraAlternate" }, { 0x00000055, "Screenshot" }, { 0x0000007B, "OpenHelp" },
            { 0x0000007C, "TogglePluginManager" }, { 0x10000003, "ToggleAbuse" }, { 0x10000005, "ToggleCharacterInfo" }, { 0x10000006, "TogglePositiveMagic" },
            { 0x10000007, "ToggleNegativeMagic" }, { 0x10000009, "ToggleLinkStatus" }, { 0x1000000A, "ToggleMiniGame" }, { 0x1000000B, "ToggleUrgentAssistance" }, { 0x1000000C, "ToggleVitae" },
            { 0x1000000D, "ToggleSocial" }, { 0x1000000E, "ToggleAllegiance" }, { 0x1000000F, "ToggleFellowship" }, { 0x10000118, "ToggleFriends" },
            { 0x10000010, "ToggleSpellManagement" }, { 0x10000011, "ToggleSpellbook" }, { 0x10000012, "ToggleComponents" }, { 0x10000013, "ToggleCharacter" },
            { 0x10000014, "ToggleAttributes" }, { 0x10000015, "ToggleSkills" }, { 0x1000011A, "ToggleTitles" }, { 0x10000127, "ToggleQuest" },
            { 0x10000128, "ToggleJournalPage" }, { 0x1000012E, "ToggleContracts" }, { 0x10000129, "ToggleJournalPageList" }, { 0x10000016, "ToggleWorld" },
            { 0x10000017, "ToggleMap" }, { 0x10000018, "ToggleHouse" }, { 0x10000019, "ToggleInventory" }, { 0x1000001A, "ToggleOptions" },
            { 0x1000001B, "ToggleGameplayOptions" }, { 0x1000001C, "ToggleCharacterOptions" }, { 0x1000001D, "ToggleConfigOptions" }, { 0x1000001E, "ToggleCompass" },
            { 0x1000001F, "ToggleKeyboard" }, { 0x10000114, "ToggleFloatChat1" }, { 0x10000115, "ToggleFloatChat2" }, { 0x10000116, "ToggleFloatChat3" },
            { 0x10000117, "ToggleFloatChat4" }, { 0x10000020, "ReplyMonarch" }, { 0x10000021, "ReplyPatron" }, { 0x10000022, "ReplyTell" },
            { 0x10000023, "BeginChat" }, { 0x10000024, "ToggleChatEntry" }, { 0x10000025, "UseSelection" }, { 0x10000026, "EndSession" },
            { 0x10000028, "StartCommand" }, { 0x10000119, "TellSelected" }, { 0x1000002A, "TargetSelf" }, { 0x1000002B, "Examine" },
            { 0x1000002C, "PickupSelection" }, { 0x1000011C, "PutInMainPack" }, { 0x1000002D, "SplitStack" }, { 0x1000002E, "PreviousSelection" },
            { 0x1000002F, "ClosestEnemy" }, { 0x10000030, "PrevCompassItem" }, { 0x10000031, "NextCompassItem" }, { 0x10000032, "ClosestItem" },
            { 0x10000033, "PrevItem" }, { 0x10000034, "NextItem" }, { 0x10000035, "ClosestMonster" }, { 0x10000036, "PrevEnemy" },
            { 0x10000037, "NextEnemy" }, { 0x10000038, "SelectLastAttacker" }, { 0x10000039, "ClosestPlayer" }, { 0x1000003A, "PrevPlayer" },
            { 0x1000003B, "NextPlayer" }, { 0x1000003C, "SelectPrevFellow" }, { 0x1000003D, "SelectNextFellow" }, { 0x10000121, "SelectClosestCorpse" },
            { 0x10000122, "SelectNextCorpse" }, { 0x1000003E, "UseClosestCorpse" }, { 0x1000003F, "UseNextCorpse" }, { 0x10000040, "GiveSelection" },
            { 0x10000041, "DropSelection" }, { 0x1000010D, "CreateShortcut" }, { 0x1000005A, "ToggleCombat" }, { 0x1000005B, "StepPowerDown" },
            { 0x1000005C, "StepPowerUp" }, { 0x1000005D, "AttackLow" }, { 0x1000005E, "AttackMedium" }, { 0x1000005F, "AttackHigh" },
            { 0x100000EF, "MissileAccuracyDown" }, { 0x100000F0, "MissileAccuracyUp" }, { 0x100000F1, "MissileAttackLow" }, { 0x100000F2, "MissileAttackMedium" },
            { 0x100000F3, "MissileAttackHigh" }, { 0x10000060, "CastSpell" }, { 0x10000061, "PrevSpell" }, { 0x10000062, "NextSpell" },
            { 0x10000063, "PrevSpellTab" }, { 0x10000064, "NextSpellTab" }, { 0x10000102, "FirstSpell" }, { 0x10000103, "LastSpell" },
            { 0x10000104, "FirstSpellTab" }, { 0x10000105, "LastSpellTab" }, { 0x10000065, "SpellSlot1" }, { 0x10000066, "SpellSlot2" },
            { 0x10000067, "SpellSlot3" }, { 0x10000068, "SpellSlot4" }, { 0x10000069, "SpellSlot5" }, { 0x1000006A, "SpellSlot6" },
            { 0x1000006B, "SpellSlot7" }, { 0x1000006C, "SpellSlot8" }, { 0x1000006D, "SpellSlot9" }, { 0x1000006E, "SpellSlot10" },
            { 0x1000006F, "SpellSlot11" }, { 0x10000070, "SpellSlot12" }, { 0x10000042, "Shortcut1" }, { 0x10000043, "Shortcut2" },
            { 0x10000044, "Shortcut3" }, { 0x10000045, "Shortcut4" }, { 0x10000046, "Shortcut5" }, { 0x10000047, "Shortcut6" },
            { 0x10000048, "Shortcut7" }, { 0x10000049, "Shortcut8" }, { 0x1000004A, "Shortcut9" }, { 0x1000004B, "Shortcut10" },
            { 0x1000004C, "Shortcut11" }, { 0x1000004D, "Shortcut12" }, { 0x10000132, "Shortcut13" }, { 0x10000133, "Shortcut14" },
            { 0x10000134, "Shortcut15" }, { 0x10000135, "Shortcut16" }, { 0x10000136, "Shortcut17" }, { 0x10000137, "Shortcut18" },
            { 0x1000004E, "SelectShortcut1" }, { 0x1000004F, "SelectShortcut2" }, { 0x10000050, "SelectShortcut3" }, { 0x10000051, "SelectShortcut4" },
            { 0x10000052, "SelectShortcut5" }, { 0x10000053, "SelectShortcut6" }, { 0x10000054, "SelectShortcut7" }, { 0x10000055, "SelectShortcut8" },
            { 0x10000056, "SelectShortcut9" },
        };

        /// <summary>
        /// The name the key handlers know an input action by, or null.
        /// </summary>
        public static string ActionName(uint action)
        {
            return Names.GetValueOrDefault(action);
        }

        // retail: ACCmdInterp::InitializeEmoteInputActionHash
        private static readonly (uint Action, MotionCommand Motion)[] Emotes =
        {
            (0x10000094, MotionCommand.Ready), (0x10000095, MotionCommand.Crouch), (0x10000096, MotionCommand.Sitting),
            (0x10000097, MotionCommand.Sleeping), (0x10000098, MotionCommand.AFKState), (0x10000099, MotionCommand.Akimbo),
            (0x1000009A, MotionCommand.ATOYOT), (0x1000009B, MotionCommand.AkimboState), (0x1000009C, MotionCommand.AtEaseState),
            (0x1000009D, MotionCommand.Beckon), (0x1000009E, MotionCommand.BeSeeingYou), (0x1000009F, MotionCommand.BlowKiss),
            (0x100000A0, MotionCommand.BowDeep), (0x100000A1, MotionCommand.BowDeepState), (0x100000A2, MotionCommand.Cheer),
            (0x100000A3, MotionCommand.ClapHands), (0x100000A4, MotionCommand.ClapHandsState), (0x100000A5, MotionCommand.Cringe),
            (0x100000A6, MotionCommand.CrossArmsState), (0x100000A7, MotionCommand.Cry), (0x100000A8, MotionCommand.CurtseyState),
            (0x100000A9, MotionCommand.DrudgeDance), (0x100000AA, MotionCommand.DrudgeDanceState), (0x100000AB, MotionCommand.HaveASeat),
            (0x100000AC, MotionCommand.HaveASeatState), (0x100000AD, MotionCommand.HeartyLaugh), (0x100000AE, MotionCommand.Helper),
            (0x100000AF, MotionCommand.Kneel), (0x100000B0, MotionCommand.KneelState), (0x100000B1, MotionCommand.Knock),
            (0x100000B2, MotionCommand.Laugh), (0x100000B3, MotionCommand.LeanState), (0x100000B4, MotionCommand.MeditateState),
            (0x100000B5, MotionCommand.MimeDrink), (0x100000B6, MotionCommand.MimeEat), (0x100000B7, MotionCommand.Mock),
            (0x100000B8, MotionCommand.Nod), (0x100000B9, MotionCommand.NudgeLeft), (0x100000BA, MotionCommand.NudgeRight),
            (0x100000BB, MotionCommand.Plead), (0x100000BC, MotionCommand.PleadState), (0x100000BD, MotionCommand.Point),
            (0x100000BE, MotionCommand.PointState), (0x100000BF, MotionCommand.PointDown), (0x100000C0, MotionCommand.PointDownState),
            (0x100000C1, MotionCommand.PointLeft), (0x100000C2, MotionCommand.PointLeftState), (0x100000C3, MotionCommand.PointRight),
            (0x100000C4, MotionCommand.PointRightState), (0x100000C5, MotionCommand.PossumState), (0x100000C6, MotionCommand.Pray),
            (0x100000C7, MotionCommand.PrayState), (0x100000C8, MotionCommand.ReadState), (0x100000C9, MotionCommand.Salute),
            (0x100000CA, MotionCommand.SaluteState), (0x100000CB, MotionCommand.ScanHorizon), (0x100000CC, MotionCommand.ScratchHead),
            (0x100000CD, MotionCommand.ScratchHeadState), (0x100000CE, MotionCommand.ShakeFist), (0x100000CF, MotionCommand.ShakeFistState),
            (0x100000D0, MotionCommand.ShakeHead), (0x100000D1, MotionCommand.Shiver), (0x100000D2, MotionCommand.ShiverState),
            (0x100000D3, MotionCommand.Shoo), (0x100000D4, MotionCommand.Shrug), (0x100000D5, MotionCommand.SitState),
            (0x100000D6, MotionCommand.SitBackState), (0x100000D7, MotionCommand.SitCrossleggedState), (0x100000D8, MotionCommand.Slouch),
            (0x100000D9, MotionCommand.SlouchState), (0x100000DA, MotionCommand.SmackHead), (0x100000DB, MotionCommand.SnowAngelState),
            (0x100000DC, MotionCommand.Spit), (0x100000DD, MotionCommand.Surrender), (0x100000DE, MotionCommand.SurrenderState),
            (0x100000DF, MotionCommand.TalktotheHandState), (0x100000E0, MotionCommand.TapFoot), (0x100000E1, MotionCommand.TapFootState),
            (0x100000E2, MotionCommand.Teapot), (0x100000E3, MotionCommand.ThinkerState), (0x100000E4, MotionCommand.WarmHands),
            (0x100000E5, MotionCommand.Wave), (0x100000E6, MotionCommand.WaveState), (0x100000E7, MotionCommand.WaveLow),
            (0x100000E8, MotionCommand.WaveHigh), (0x100000E9, MotionCommand.Winded), (0x100000EA, MotionCommand.WindedState),
            (0x100000EB, MotionCommand.Woah), (0x100000EC, MotionCommand.WoahState), (0x100000ED, MotionCommand.YawnStretch),
            (0x100000EE, MotionCommand.YMCA),
        };

        // retail: CPlayerSystem::OnAction
        private static readonly (uint Action, CharacterOption Option)[] Options =
        {
            (0x10000071, CharacterOption.AutoRepeatAttacks), (0x10000072, CharacterOption.IgnoreAllegianceRequests),
            (0x10000073, CharacterOption.IgnoreFellowshipRequests), (0x10000074, CharacterOption.IgnoreAllTradeRequests), (0x10000075, CharacterOption.DisableMostWeatherEffects),
            (0x10000076, CharacterOption.AlwaysDaylightOutdoors), (0x10000077, CharacterOption.LetOtherPlayersGiveYouItems),
            (0x10000078, CharacterOption.KeepCombatTargetsInView), (0x10000079, CharacterOption.Display3dTooltips),
            (0x1000007A, CharacterOption.AttemptToDeceiveOtherPlayers), (0x1000007B, CharacterOption.RunAsDefaultMovement),
            (0x1000007C, CharacterOption.StayInChatModeAfterSendingMessage), (0x1000007D, CharacterOption.AdvancedCombatInterface),
            (0x1000007E, CharacterOption.AutoTarget), (0x1000007F, CharacterOption.VividTargetingIndicator),
            (0x10000080, CharacterOption.ShareFellowshipExpAndLuminance), (0x10000081, CharacterOption.AcceptCorpseLootingPermissions),
            (0x10000082, CharacterOption.ShareFellowshipLoot), (0x10000083, CharacterOption.AutomaticallyAcceptFellowshipRequests),
            (0x10000085, CharacterOption.ShowCoordinatesByTheRadar), (0x10000086, CharacterOption.DisplaySpellDurations),
            (0x10000087, CharacterOption.DisableHouseRestrictionEffects), (0x10000088, CharacterOption.DragItemToPlayerOpensTrade),
            (0x10000089, CharacterOption.ShowAllegianceLogons), (0x1000008A, CharacterOption.UseChargeAttack),
            (0x1000008B, CharacterOption.UseCraftingChanceOfSuccessDialog), (0x1000008C, CharacterOption.ListenToAllegianceChat),
            (0x1000008D, CharacterOption.AllowOthersToSeeYourDateOfBirth), (0x1000008E, CharacterOption.AllowOthersToSeeYourAge),
            (0x1000008F, CharacterOption.AllowOthersToSeeYourChessRank), (0x10000090, CharacterOption.AllowOthersToSeeYourFishingSkill),
            (0x10000091, CharacterOption.AllowOthersToSeeYourNumberOfDeaths), (0x10000092, CharacterOption.DisplayTimestamps),
            (0x10000093, CharacterOption.SalvageMultipleMaterialsAtOnce), (0x1000010E, CharacterOption.ListenToGeneralChat),
            (0x1000010F, CharacterOption.ListenToTradeChat), (0x10000110, CharacterOption.ListenToLFGChat),
            (0x10000112, CharacterOption.ListenToRoleplayChat), (0x1000011B, CharacterOption.AllowOthersToSeeYourNumberOfTitles),
            (0x1000011D, CharacterOption.UseMainPackAsDefaultForPickingUpItems), (0x1000011E, CharacterOption.LeadMissileTargets),
            (0x1000011F, CharacterOption.UseFastMissiles), (0x10000120, CharacterOption.FilterLanguage),
            (0x10000123, CharacterOption.ConfirmUseOfRareGems), (0x10000125, CharacterOption.ListenToSocietyChat),
            (0x1000012A, CharacterOption.ShowYourHelmOrHeadGear), (0x1000012C, CharacterOption.DisableDistanceFog), (0x1000012D, CharacterOption.UseMouseTurning),
            (0x1000012F, CharacterOption.ShowYourCloak), (0x1000013E, CharacterOption.SideBySideVitals), (0x1000013F, CharacterOption.ListenToPKDeathMessages),
        };

        // The names retail's GetStringInfoFromInputMapID gives the maps, which head their rows on the keyboard page.
        private static readonly Dictionary<uint, string> MapHeaders = new()
        {
            { 0x00000004, "MovementCommands" }, { 0x00000005, "CameraControls" }, { AlternateCameraMap, "CameraAlternateControls" },
            { 0x10000002, "Combat" }, { MeleeMap, "MeleeCombat" }, { MissileMap, "MissileCombat" }, { MagicMap, "MagicCombat" },
            { 0x10000006, "Emotes" }, { 0x10000007, "ItemSelectionCommands" }, { 0x10000008, "CharacterOptionCommands" },
            { 0x10000009, "UICommands" }, { 0x1000000A, "ChatCommands" }, { 0x1000000C, "QuickslotCommands" }, { 0x1000000D, "ToggleChatEntry" }
        };

        // DirectInput scan codes, under the names keys are bound by.
        private static readonly Dictionary<uint, string> ScanCodeNames = BuildScanCodeNames();
        private static readonly Dictionary<string, uint> ScanCodes = BuildScanCodes();

        private static uint KeyNameTableId => DatIds.KeyNameStrings;

        // DirectInput's offsets of the mouse's wheel and of its first button.
        private const uint MouseWheelCode = 0x08;
        private const uint FirstMouseButtonCode = 0x0C;
        public static readonly string[] MouseButtonNames = { "MouseLeft", "MouseRight", "MouseMiddle", "MouseButton4", "MouseButton5" };

        private static Dictionary<uint, string> BuildScanCodeNames()
        {
            var names = new Dictionary<uint, string>
            {
                { 0x01, "Escape" }, { 0x0C, "Minus" }, { 0x0D, "Equal" }, { 0x0E, "Backspace" }, { 0x0F, "Tab" }, { 0x1A, "LeftBracket" },
                { 0x1B, "RightBracket" }, { 0x1C, "Enter" }, { 0x1D, "Ctrl" }, { 0x27, "Semicolon" }, { 0x28, "Apostrophe" }, { 0x29, "`" },
                { 0x2A, "Shift" }, { 0x2B, "BackSlash" }, { 0x33, "Comma" }, { 0x34, "Period" }, { 0x35, "Slash" }, { 0x37, "NumMultiply" },
                { 0x39, "Space" }, { 0x47, "Num7" }, { 0x48, "Num8" }, { 0x49, "Num9" }, { 0x4A, "NumSubtract" }, { 0x4B, "Num4" },
                { 0x4C, "Num5" }, { 0x4D, "Num6" }, { 0x4E, "NumAdd" }, { 0x4F, "Num1" }, { 0x50, "Num2" }, { 0x51, "Num3" },
                { 0x52, "Num0" }, { 0x53, "NumDecimal" }, { 0x57, "F11" }, { 0x58, "F12" }, { 0x9C, "NumEnter" }, { 0xB5, "NumDivide" },
                { 0xC7, "Home" }, { 0xC8, "Up" }, { 0xC9, "PageUp" }, { 0xCB, "Left" }, { 0xCD, "Right" }, { 0xCF, "End" },
                { 0xD0, "Down" }, { 0xD1, "PageDown" }, { 0xD2, "Insert" }, { 0xD3, "Delete" }
            };
            void Row(uint first, string keys)
            {
                for (var i = 0; i < keys.Length; i++)
                    names[first + (uint)i] = keys.Substring(i, 1);
            }
            Row(0x02, "1234567890");
            Row(0x10, "QWERTYUIOP");
            Row(0x1E, "ASDFGHJKL");
            Row(0x2C, "ZXCVBNM");
            for (var i = 0u; i < 10; i++)
                names[0x3B + i] = "F" + (i + 1);
            for (var i = 0u; i < 3; i++)
                names[0x64 + i] = "F" + (i + 13);
            // the rest of the keys a binding can be made with, under the window library's names
            foreach (var (code, name) in new (uint, string)[]
            {
                (0x36, "RightShift"), (0x9D, "RightCtrl"), (0x38, "Alt"), (0xB8, "RightAlt"), (0x3A, "CapsLock"), (0x45, "NumLock"), (0x46, "ScrollLock"),
                (0x56, "World2"), (0x8D, "KeypadEqual"), (0xB7, "PrintScreen"), (0xC5, "Pause"), (0xDB, "SuperLeft"), (0xDC, "SuperRight"), (0xDD, "Menu")
            })
                names[code] = name;
            return names;
        }

        private static Dictionary<string, uint> BuildScanCodes()
        {
            var codes = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
            foreach (var (code, name) in ScanCodeNames)
                codes.TryAdd(name, code);
            return codes;
        }

        /// <summary>
        /// What the key of a bound name types in the current keyboard layout, or null for a key that types no character. The window sets it.
        /// </summary>
        public static Func<string, string> LayoutKeyName { get; set; }

        /// <summary>
        /// A bound name as the player reads it: a character key shows what it types in their layout.
        /// </summary>
        public static string DisplayName(string bind)
        {
            if (string.IsNullOrEmpty(bind))
                return bind;

            SplitBind(bind, out var modifiers, out var key, out _);
            var label = key switch
            {
                // the dat names only these two
                "Ctrl" => UiElement.ResolveStringTableText(KeyNameTableId, 0x04CD833C, "Left Ctrl"),
                "Alt" => UiElement.ResolveStringTableText(KeyNameTableId, 0x014152D5, "Left Alt"),
                _ => RightKeyLabel(key)
            };
            if (LayoutKeyName?.Invoke(key) is { Length: > 0 } typed)
                label = typed.ToUpper(CultureInfo.CurrentCulture);

            var prefix = string.Empty;
            foreach (var modifier in modifiers.Split('+', StringSplitOptions.RemoveEmptyEntries))
                prefix += modifier switch
                {
                    "SuperLeft" or "SuperRight" => UiElement.ResolveStringTableText(DatIds.ModifierNameStrings,
                        CharGenController.ComputeRetailStringHash(modifier == "SuperLeft" ? "DIK_LWIN" : "DIK_RWIN"), "Windows"),
                    _ => RightKeyLabel(modifier)
                } + "+";
            return prefix + label;
        }

        private static string RightKeyLabel(string key) => key switch
        {
            "RightCtrl" => "Right Ctrl",
            "RightAlt" => "Right Alt",
            "RightShift" => "Right Shift",
            _ => key
        };

        // A bound name is its modifiers and its key, and after them the bits of its activation unless that is a click: "Ctrl+F (4)" is a tap.
        public static void SplitBind(string bind, out string modifiers, out string key, out uint activation)
        {
            activation = KeymapText.ClickActivation;
            var end = bind.IndexOf(" (", StringComparison.Ordinal);
            if (end >= 0)
                activation = uint.Parse(bind.AsSpan((end + 2)..^1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            else
                end = bind.Length;
            var start = bind.LastIndexOf('+', end - 1) + 1;
            modifiers = bind[..start];
            key = bind[start..end];
        }

        /// <summary>
        /// Whether two bound names take the same key with the same modifiers, for activations they share.
        /// retail: QualifiedControl::IsConflicting
        /// </summary>
        public static bool IsConflicting(string bind, string other)
        {
            if (string.IsNullOrWhiteSpace(bind) || string.IsNullOrWhiteSpace(other))
                return false;

            SplitBind(bind, out var modifiers, out var key, out var activation);
            SplitBind(other, out var otherModifiers, out var otherKey, out var otherActivation);
            return key.Equals(otherKey, StringComparison.OrdinalIgnoreCase) && modifiers.Equals(otherModifiers, StringComparison.OrdinalIgnoreCase)
                && (activation & otherActivation) != 0;
        }

        public static ActionMap ReadActionMap()
        {
            var portal = DatManager.PortalDat;
            return portal != null && portal.AllFiles.ContainsKey(ActionMapId) ? portal.ReadFromDat<ActionMap>(ActionMapId) : null;
        }

        public static List<HudKeyBindingEntry> BuildDefaultEntries()
        {
            var entries = new List<HudKeyBindingEntry>();
            var actionMap = ReadActionMap();
            if (actionMap == null)
                return entries;

            var defaults = ReadBinds(BuildDefaultKeymap());

            var names = new Dictionary<uint, string>(Names);
            foreach (var (action, motion) in Emotes)
                names[action] = EmotePrefix + motion;
            foreach (var (action, option) in Options)
                names[action] = OptionPrefix + option;

            foreach (var (mapId, actions) in actionMap.InputMaps)
            {
                var header = MapHeaders.TryGetValue(mapId, out var headerName)
                    ? Text(actionMap.StringTable, CharGenController.ComputeRetailStringHash("ID_InputMap_" + headerName), headerName)
                    : string.Empty;
                var conflicts = actionMap.ConflictingMaps.TryGetValue(mapId, out var conflict) ? conflict.ConflictingInputMaps : new List<uint> { mapId };

                foreach (var (actionId, value) in actions)
                {
                    // retail: ActionMap::IsUserBindable
                    var binding = value.UserBindingData;
                    if (binding.ActionClass == 0 || binding.ActionName == 0 || !names.TryGetValue(actionId, out var name))
                        continue;

                    if (mapId == AlternateCameraMap)
                        name = AlternatePrefix + name;
                    defaults.TryGetValue((mapId, actionId), out var keys);
                    var entry = new HudKeyBindingEntry
                    {
                        // the tab: retail's action classes are movement, camera, UI, combat, emotes and, as 7, character settings
                        Category = binding.ActionClass switch { 1 => 0, 2 => 1, 4 => 2, 3 => 3, 7 => 4, _ => 5 },
                        MapId = mapId,
                        ActionId = actionId,
                        ConflictingMaps = conflicts,
                        Header = header,
                        ActionKey = name,
                        Label = Text(actionMap.StringTable, binding.ActionName, name).Trim(),
                        DefaultBind1 = keys?.Count > 0 ? keys[0].Bind : string.Empty,
                        DefaultBind2 = keys?.Count > 1 ? keys[1].Bind : string.Empty,
                        DefaultBind3 = keys?.Count > 2 ? keys[2].Bind : string.Empty
                    };
                    entry.Binds[0] = entry.SavedBinds[0] = entry.DefaultBind1;
                    entry.Binds[1] = entry.SavedBinds[1] = entry.DefaultBind2;
                    entry.Binds[2] = entry.SavedBinds[2] = entry.DefaultBind3;
                    entries.Add(entry);
                }
            }
            return entries;
        }

        private static string Text(uint table, uint hash, string fallback) => UiElement.ResolveStringTableText(table, hash, fallback);

        /// <summary>
        /// The keymap a player starts with: the dat's two default keymaps as one.
        /// </summary>
        public static KeyMap BuildDefaultKeymap()
        {
            var keymap = new KeyMap
            {
                Name = "User Defined Keymap",
                Devices = new List<KeyMapDevice>
                {
                    new() { Type = KeymapText.KeyboardDevice, Id = KeymapText.SystemKeyboard },
                    new() { Type = KeymapText.MouseDevice, Id = KeymapText.SystemMouse },
                    new() { Type = KeymapText.VirtualDevice }
                }
            };
            var portal = DatManager.PortalDat;
            if (portal == null)
                return keymap;

            var actionMap = ReadActionMap();
            foreach (var keymapId in DefaultKeymapIds)
            {
                if (!portal.AllFiles.ContainsKey(keymapId))
                    continue;

                var part = portal.ReadFromDat<KeyMap>(keymapId);
                foreach (var metaKey in part.MetaKeys)
                    if (!keymap.MetaKeys.Exists(m => m.Key == metaKey.Key))
                        keymap.MetaKeys.Add(metaKey);
                foreach (var (mapId, bindings) in part.InputMaps)
                    foreach (var binding in bindings)
                        AddBinding(keymap, actionMap, mapId, binding);
            }

            // deliberate deviation: S walks backward and X stops (docs/INTENDED-DEVIATIONS.md)
            SetKeys(keymap, 0x00000004, 0x2A, "S", "Down");
            SetKeys(keymap, 0x00000004, 0x2B, "X");
            return keymap;
        }

        /// <summary>
        /// Adds a binding, unless a map that conflicts with its own already has one for the same control.
        /// retail: CInputMap::AddMapping
        /// </summary>
        public static void AddBinding(KeyMap keymap, ActionMap actionMap, uint mapId, KeyMapBinding binding)
        {
            if (!keymap.InputMaps.TryGetValue(mapId, out var bindings))
                keymap.InputMaps[mapId] = bindings = new List<KeyMapBinding>();

            if (actionMap != null && actionMap.ConflictingMaps.TryGetValue(mapId, out var conflict))
                foreach (var otherId in conflict.ConflictingInputMaps)
                    if (otherId != mapId && keymap.InputMaps.TryGetValue(otherId, out var others)
                        && others.Exists(b => b.Control.Key == binding.Control.Key && b.Control.Modifier == binding.Control.Modifier
                            && (b.Activation & binding.Activation) != 0))
                        return;
            bindings.Add(binding);
        }

        private static void SetKeys(KeyMap keymap, uint mapId, uint actionId, params string[] binds)
        {
            if (!keymap.InputMaps.TryGetValue(mapId, out var bindings))
                return;

            bindings.RemoveAll(b => b.ActionId == actionId);
            foreach (var bind in binds)
                if (TryGetControl(keymap, bind, out var control))
                    bindings.Add(NewBinding(control, actionId));
        }

        // KeyMapBinding.ActionId is the action.
        public static KeyMapBinding NewBinding(KeyMapControl control, uint actionId, uint activation = KeymapText.ClickActivation) =>
            new() { Control = control, Activation = activation, ActionId = actionId };

        /// <summary>
        /// The bindings of each action under the names keys are bound by: each one that has a name here.
        /// </summary>
        public static Dictionary<(uint Map, uint Action), List<(string Bind, KeyMapBinding Binding)>> ReadBinds(KeyMap keymap)
        {
            var result = new Dictionary<(uint, uint), List<(string Bind, KeyMapBinding Binding)>>();
            foreach (var (mapId, bindings) in keymap.InputMaps)
                foreach (var binding in bindings)
                {
                    var bind = BindName(keymap, binding);
                    if (bind == null)
                        continue;

                    var at = (mapId, binding.ActionId);
                    if (!result.TryGetValue(at, out var binds))
                        result[at] = binds = new List<(string, KeyMapBinding)>();
                    if (!binds.Exists(b => b.Bind == bind))
                        binds.Add((bind, binding));
                }
            return result;
        }

        /// <summary>
        /// The name a binding is shown and matched by, or null for one that a key or mouse button can't trigger here.
        /// </summary>
        public static string BindName(KeyMap keymap, KeyMapBinding binding)
        {
            var name = ControlName(keymap, binding.Control.Key);
            var prefix = ModifierPrefix(keymap, binding.Control.Modifier);
            if (name == null || prefix == null)
                return null;

            return prefix + name + (binding.Activation == KeymapText.ClickActivation ? string.Empty : $" ({binding.Activation:X})");
        }

        private static string ControlName(KeyMap keymap, uint key)
        {
            var device = (int)(key & 0xFF);
            if (device >= keymap.Devices.Count)
                return null;

            var subControl = (key >> 8) & 0xFF;
            var code = key >> 16;
            if (keymap.Devices[device].Type == KeymapText.KeyboardDevice && subControl == 0)
                return ScanCodeNames.GetValueOrDefault(code);
            if (keymap.Devices[device].Type != KeymapText.MouseDevice)
                return null;
            if (code == MouseWheelCode)
                return subControl == KeymapText.AxisPositive ? "MouseWheelUp" : subControl == KeymapText.AxisNegative ? "MouseWheelDown" : null;
            return subControl == 0 && code >= FirstMouseButtonCode && code - FirstMouseButtonCode < MouseButtonNames.Length
                ? MouseButtonNames[code - FirstMouseButtonCode] : null;
        }

        /// <summary>
        /// What a bound name has before its key for these modifiers, or null when one of them has no metakey with a name.
        /// retail: CInputManager_WIN32::GetNameFromKey, the lowest bit first and each under its first metakey, here the first with a name
        /// </summary>
        public static string ModifierPrefix(KeyMap keymap, uint modifiers)
        {
            var prefix = string.Empty;
            for (var bit = 1u; bit != 0; bit <<= 1)
            {
                if ((modifiers & bit) == 0)
                    continue;

                string name = null;
                foreach (var metaKey in keymap.MetaKeys)
                    if ((metaKey.Modifier & bit) != 0)
                        name ??= ControlName(keymap, metaKey.Key);
                if (name == null)
                    return null;
                prefix += name + "+";
            }
            return prefix;
        }

        /// <summary>
        /// The modifiers that the held keys and buttons give in this keymap.
        /// </summary>
        public static uint HeldModifiers(KeyMap keymap, Func<string, bool> isHeld)
        {
            var modifiers = 0u;
            foreach (var metaKey in keymap.MetaKeys)
                if (ControlName(keymap, metaKey.Key) is string name && isHeld(name))
                    modifiers |= metaKey.Modifier;
            return modifiers;
        }

        /// <summary>
        /// The keymap's form of a bound name.
        /// </summary>
        public static bool TryGetControl(KeyMap keymap, string bind, out KeyMapControl control)
        {
            control = null;
            SplitBind(bind, out var modifierNames, out var name, out _);
            var modifiers = 0u;
            foreach (var modifier in modifierNames.Split('+', StringSplitOptions.RemoveEmptyEntries))
            {
                var bits = HeldModifiers(keymap, held => held == modifier);
                if (bits == 0)
                    return false;

                // the first of the modifier's metakeys
                modifiers |= 0x80000000u >> BitOperations.LeadingZeroCount(bits);
            }

            var type = KeymapText.MouseDevice;
            var subControl = 0u;
            uint code;
            var button = Array.IndexOf(MouseButtonNames, name);
            if (button >= 0)
                code = FirstMouseButtonCode + (uint)button;
            else if (name == "MouseWheelUp" || name == "MouseWheelDown")
            {
                code = MouseWheelCode;
                subControl = name == "MouseWheelUp" ? KeymapText.AxisPositive : KeymapText.AxisNegative;
            }
            else
            {
                type = KeymapText.KeyboardDevice;
                if (!ScanCodes.TryGetValue(name, out code))
                    return false;
            }

            var device = keymap.Devices.FindIndex(d => d.Type == type);
            if (device < 0)
                return false;

            control = new KeyMapControl { Key = (code << 16) | (subControl << 8) | (uint)device, Modifier = modifiers };
            return true;
        }
    }
}
