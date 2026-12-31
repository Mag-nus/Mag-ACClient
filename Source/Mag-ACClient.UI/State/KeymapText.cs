using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

using ACE.DatLoader;
using ACE.DatLoader.FileTypes;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// The text form of a keymap, which a player's .keymap files are in.
    /// retail: CMasterInputMap::ToFileNode and FromFileNode
    /// </summary>
    public static class KeymapText
    {
        public const byte KeyboardDevice = 1;
        public const byte MouseDevice = 2;
        public const byte JoystickDevice = 3;
        public const byte VirtualDevice = 4;

        public const uint AxisPositive = 1;
        public const uint AxisNegative = 2;
        public const uint ClickActivation = 3;

        public static readonly Guid SystemKeyboard = new("6f1d2b61-d5a0-11cf-bfc7-444553540000");
        public static readonly Guid SystemMouse = new("6f1d2b60-d5a0-11cf-bfc7-444553540000");

        private static uint HelpStringTableId => DatManager.PortalDat?.GetDidByEnum(3, 4) ?? 0;

        // The names the client's enums 0x19 and 0x1A give the actions and input maps.
        private const uint ActionNameEnum = 0x19;
        private const uint MapNameEnum = 0x1A;

        private static readonly Dictionary<byte, string> DeviceNames = new()
        {
            { KeyboardDevice, "Keyboard" }, { MouseDevice, "Mouse" }, { JoystickDevice, "Joystick" }, { VirtualDevice, "Virtual" }
        };

        // retail: SubControlIndexToString
        private static readonly string[] SubControlNames = { "None", "AxisPositive", "AxisNegative", "POVUp", "POVRight", "POVDown", "POVLeft" };

        // retail: ControlActivationTypeToString
        private static readonly Dictionary<uint, string> ActivationNames = new()
        {
            { 0x01, "Down" }, { 0x02, "Up" }, { ClickActivation, "Click" }, { 0x04, "Tap" }, { 0x08, "DblClickDown" }, { 0x10, "DblClickUp" },
            { 0x18, "DblClick" }, { 0x20, "NearbyDown" }, { 0x40, "NearbyUp" }, { 0x60, "MouseDblClick" }, { 0x80, "Analog" }
        };

        // The DirectInput names of each device's controls, as retail writes them, and the other names it also reads.
        private static readonly Dictionary<uint, string> KeyNames = BuildKeyNames();
        private static readonly Dictionary<uint, string> MouseNames = BuildMouseNames();
        private static readonly Dictionary<uint, string> JoystickNames = BuildJoystickNames();

        private static readonly (string Name, uint Code)[] Aliases =
        {
            ("DIK_BACKSPACE", 0x0E), ("DIK_MULTIPLY", 0x37), ("DIK_LALT", 0x38), ("DIK_CAPSLOCK", 0x3A), ("DIK_SUBTRACT", 0x4A), ("DIK_ADD", 0x4E),
            ("DIK_NUMPADPERIOD", 0x53), ("DIK_DIVIDE", 0xB5), ("DIK_RMENU", 0xB8), ("DIK_UP", 0xC8), ("DIK_PRIOR", 0xC9), ("DIK_LEFTARROW", 0xCB),
            ("DIK_RIGHT", 0xCD), ("DIK_DOWN", 0xD0), ("DIK_NEXT", 0xD1), ("DIMOFS_WHEEL", 0x08)
        };

        private static Dictionary<uint, string> BuildKeyNames()
        {
            var names = new Dictionary<uint, string>();
            // the codes from 0x01 on
            var row = ("ESCAPE 1 2 3 4 5 6 7 8 9 0 MINUS EQUALS BACK TAB Q W E R T Y U I O P LBRACKET RBRACKET RETURN LCONTROL "
                + "A S D F G H J K L SEMICOLON APOSTROPHE GRAVE LSHIFT BACKSLASH Z X C V B N M COMMA PERIOD SLASH RSHIFT NUMPADSTAR LMENU SPACE CAPITAL "
                + "F1 F2 F3 F4 F5 F6 F7 F8 F9 F10 NUMLOCK SCROLL NUMPAD7 NUMPAD8 NUMPAD9 NUMPADMINUS NUMPAD4 NUMPAD5 NUMPAD6 NUMPADPLUS "
                + "NUMPAD1 NUMPAD2 NUMPAD3 NUMPAD0 DECIMAL").Split(' ');
            for (var i = 0; i < row.Length; i++)
                names[(uint)i + 1] = "DIK_" + row[i];
            foreach (var (code, name) in new (uint, string)[]
            {
                (0x56, "OEM_102"), (0x57, "F11"), (0x58, "F12"), (0x64, "F13"), (0x65, "F14"), (0x66, "F15"), (0x8D, "NUMPADEQUALS"),
                (0x9C, "NUMPADENTER"), (0x9D, "RCONTROL"), (0xB3, "NUMPADCOMMA"), (0xB5, "NUMPADSLASH"), (0xB7, "SYSRQ"), (0xB8, "RALT"),
                (0xC5, "PAUSE"), (0xC7, "HOME"), (0xC8, "UPARROW"), (0xC9, "PGUP"), (0xCB, "LEFT"), (0xCD, "RIGHTARROW"), (0xCF, "END"),
                (0xD0, "DOWNARROW"), (0xD1, "PGDN"), (0xD2, "INSERT"), (0xD3, "DELETE"), (0xDB, "LWIN"), (0xDC, "RWIN"), (0xDD, "APPS")
            })
                names[code] = "DIK_" + name;
            return names;
        }

        private static Dictionary<uint, string> BuildMouseNames()
        {
            var names = new Dictionary<uint, string> { { 0x00, "DIMOFS_X" }, { 0x04, "DIMOFS_Y" }, { 0x08, "DIMOFS_Z" } };
            for (var i = 0u; i < 8; i++)
                names[0x0C + i] = "DIMOFS_BUTTON" + i;
            return names;
        }

        private static Dictionary<uint, string> BuildJoystickNames()
        {
            var names = new Dictionary<uint, string>
            {
                { 0x00, "DIJOFS_X" }, { 0x04, "DIJOFS_Y" }, { 0x08, "DIJOFS_Z" }, { 0x0C, "DIJOFS_RX" }, { 0x10, "DIJOFS_RY" }, { 0x14, "DIJOFS_RZ" },
                { 0x18, "DIJOFS_SLIDER0" }, { 0x1C, "DIJOFS_SLIDER1" }
            };
            for (var i = 0u; i < 4; i++)
                names[0x20 + i * 4] = "DIJOFS_POV" + i;
            for (var i = 0u; i < 32; i++)
                names[0x30 + i] = "DIJOFS_BUTTON" + i;
            return names;
        }

        public static string Write(KeyMap keymap)
        {
            var text = new StringBuilder();
            void Line(string line) => text.Append(line).Append("\r\n");

            var help = UiElement.ResolveStringTableText(HelpStringTableId, CharGenController.ComputeRetailStringHash("ID_KeymapHelp"),
                "Asheron's Call: Throne of Destiny Keymap File");
            foreach (var line in (help.EndsWith('\n') ? help[..^1] : help).Split('\n'))
                Line("#" + line);
            Line($"\"{keymap.Name}\" [ {keymap.MapGuid.ToString().ToUpperInvariant()} ]");
            Line(string.Empty);

            Line("Devices");
            Line("[");
            foreach (var device in keymap.Devices)
                if (DeviceNames.TryGetValue(device.Type, out var type))
                {
                    var id = device.Type == VirtualDevice ? "GUID_Virtual"
                        : device.Id == SystemKeyboard ? "GUID_SysKeyboard"
                        : device.Id == SystemMouse ? "GUID_SysMouse"
                        : device.Id.ToString().ToUpperInvariant();
                    Line($"  {type} [ {id} ]");
                }
            Line("]");
            Line(string.Empty);

            Line("MetaKeys");
            Line("[");
            foreach (var metaKey in keymap.MetaKeys)
                if (TryControlText(keymap, metaKey.Key, out var control))
                    Line($"  {BitOperations.LeadingZeroCount(metaKey.Modifier) + 1} [ {control} ]");
            Line("]");
            Line(string.Empty);

            var actionNames = ReadNames(ActionNameEnum);
            var mapNames = ReadNames(MapNameEnum);
            Line("Bindings");
            Line("[");
            var first = true;
            foreach (var (mapId, bindings) in keymap.InputMaps)
            {
                // retail's files have no empty blocks
                if (bindings.Count == 0 || !mapNames.TryGetValue(mapId, out var mapName))
                    continue;

                if (!first)
                    Line(string.Empty);
                first = false;
                Line("  " + mapName);
                Line("  [");
                foreach (var binding in bindings)
                {
                    if (!actionNames.TryGetValue(binding.ActionId, out var action) || !TryControlText(keymap, binding.Control.Key, out var control))
                        continue;

                    var line = $"    {action} [ \"\" [ {control} ]";
                    // the file's metakey bits are the dat's in reverse order
                    var metaKeys = ReverseBits(binding.Control.Modifier);
                    if (metaKeys != 0 || binding.Activation != ClickActivation)
                        line += $" 0x{metaKeys:X8}";
                    if (binding.Activation != ClickActivation && ActivationNames.TryGetValue(binding.Activation, out var activation))
                        line += " " + activation;
                    Line(line + " ]");
                }
                Line("  ]");
            }
            Line("]");
            return text.ToString();
        }

        private static bool TryControlText(KeyMap keymap, uint key, out string text)
        {
            text = null;
            var device = (int)(key & 0xFF);
            var subControl = (key >> 8) & 0xFF;
            if (device >= keymap.Devices.Count || subControl >= SubControlNames.Length)
                return false;

            var names = ControlNames(keymap.Devices[device].Type);
            if (names == null || !names.TryGetValue(key >> 16, out var name))
                return false;

            text = subControl == 0 ? $"{device} {name}" : $"{device} {name} {SubControlNames[subControl]}";
            return true;
        }

        private static Dictionary<uint, string> ControlNames(byte deviceType) => deviceType switch
        {
            KeyboardDevice => KeyNames,
            MouseDevice => MouseNames,
            JoystickDevice => JoystickNames,
            _ => null
        };

        private static uint ReverseBits(uint value)
        {
            var result = 0u;
            for (var i = 0; i < 32; i++)
                result |= ((value >> i) & 1) << (31 - i);
            return result;
        }

        private static Dictionary<uint, string> ReadNames(uint nameEnum)
        {
            var names = new Dictionary<uint, string>();
            var portal = DatManager.PortalDat;
            if (portal == null)
                return names;

            // a mapper's own names win over those of the mapper it is based on
            var read = new HashSet<uint>();
            for (var file = portal.GetDidByEnum(nameEnum, 1); portal.AllFiles.ContainsKey(file) && read.Add(file);)
            {
                var mapper = portal.ReadFromDat<EnumMapper>(file);
                foreach (var (id, name) in mapper.IdToStringMap)
                    names.TryAdd(id, name);
                file = mapper.BaseEnumMap;
            }
            return names;
        }

        private sealed class Node
        {
            public string Name { get; init; }
            public List<Node> Children { get; } = new();
        }

        private static List<Node> Parse(string text)
        {
            var top = new List<Node>();
            var open = new Stack<List<Node>>();
            var current = top;
            Node last = null;
            foreach (var line in text.Split('\n'))
            {
                if (line.TrimStart().StartsWith('#'))
                    continue;

                foreach (Match token in Regex.Matches(line, "\"[^\"]*\"|\\[|\\]|[^\\s\\[\\]\"]+"))
                {
                    if (token.Value == "[")
                    {
                        if (last == null)
                            return null;
                        open.Push(current);
                        current = last.Children;
                        last = null;
                    }
                    else if (token.Value == "]")
                    {
                        if (open.Count == 0)
                            return null;
                        current = open.Pop();
                        last = null;
                    }
                    else
                    {
                        last = new Node { Name = token.Value.Trim('"') };
                        current.Add(last);
                    }
                }
            }
            return open.Count == 0 ? top : null;
        }

        /// <summary>
        /// Reads a keymap file's text.
        /// False for a text that is no keymap, or one without a binding of an action the client knows.
        /// Bindings of unknown actions or controls are left out.
        /// </summary>
        public static bool TryRead(string text, out KeyMap keymap)
        {
            keymap = null;
            var nodes = Parse(text);
            var maps = nodes?.Find(n => n.Name == "Bindings");
            var devices = nodes?.Find(n => n.Name == "Devices");
            if (maps == null || devices == null)
                return false;

            var result = new KeyMap { Name = nodes[0].Name };
            if (nodes[0].Children.Count > 0 && Guid.TryParse(nodes[0].Children[0].Name, out var mapGuid))
                result.MapGuid = mapGuid;

            foreach (var device in devices.Children)
            {
                var type = DeviceNames.FirstOrDefault(d => d.Value == device.Name).Key;
                var id = device.Children.Count > 0 ? device.Children[0].Name : string.Empty;
                if (type == 0)
                    return false;

                Guid.TryParse(id, out var guid);
                result.Devices.Add(new KeyMapDevice { Type = type, Id = id == "GUID_SysKeyboard" ? SystemKeyboard : id == "GUID_SysMouse" ? SystemMouse : guid });
            }

            var codes = new Dictionary<byte, Dictionary<string, uint>>();
            foreach (var type in DeviceNames.Keys)
            {
                var names = ControlNames(type);
                if (names != null)
                    codes[type] = names.ToDictionary(n => n.Value, n => n.Key, StringComparer.OrdinalIgnoreCase);
            }
            foreach (var (name, code) in Aliases)
                codes[name.StartsWith("DIK_", StringComparison.Ordinal) ? KeyboardDevice : MouseDevice][name] = code;

            // a control is its device, its name and perhaps a part of it, such as one direction of an axis
            bool TryReadControl(Node node, out uint key)
            {
                key = 0;
                var parts = node.Children;
                if (parts.Count < 2 || !int.TryParse(parts[0].Name, out var device) || device < 0 || device >= result.Devices.Count
                    || !codes.TryGetValue(result.Devices[device].Type, out var names) || !names.TryGetValue(parts[1].Name, out var code))
                    return false;

                var subControl = parts.Count > 2 ? Array.IndexOf(SubControlNames, parts[2].Name) : 0;
                if (subControl < 0)
                    return false;

                key = (code << 16) | ((uint)subControl << 8) | (uint)device;
                return true;
            }

            foreach (var metaKey in nodes.Find(n => n.Name == "MetaKeys")?.Children ?? new List<Node>())
                if (int.TryParse(metaKey.Name, out var number) && number >= 1 && number <= 32 && TryReadControl(metaKey, out var key))
                    result.MetaKeys.Add(new KeyMapControl { Key = key, Modifier = 0x80000000u >> (number - 1) });

            var actionIds = ReadNames(ActionNameEnum).ToDictionary(n => n.Value, n => n.Key, StringComparer.Ordinal);
            var mapIds = ReadNames(MapNameEnum).ToDictionary(n => n.Value, n => n.Key, StringComparer.Ordinal);
            var count = 0;
            foreach (var map in maps.Children)
            {
                if (!mapIds.TryGetValue(map.Name, out var mapId))
                    continue;

                if (!result.InputMaps.TryGetValue(mapId, out var bindings))
                    result.InputMaps[mapId] = bindings = new List<KeyMapBinding>();
                foreach (var action in map.Children)
                {
                    if (!actionIds.TryGetValue(action.Name, out var actionId) || action.Children.Count == 0 || !TryReadControl(action.Children[0], out var key))
                        continue;

                    var metaKeys = 0u;
                    var activation = ClickActivation;
                    foreach (var field in action.Children.Skip(1))
                        if (field.Name.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                            uint.TryParse(field.Name.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out metaKeys);
                        else
                            activation = ActivationNames.FirstOrDefault(a => a.Value.Equals(field.Name, StringComparison.OrdinalIgnoreCase)).Key;
                    bindings.Add(new KeyMapBinding
                    {
                        Control = new KeyMapControl { Key = key, Modifier = ReverseBits(metaKeys) },
                        Activation = activation,
                        ActionId = actionId
                    });
                    count++;
                }
            }

            if (count == 0)
                return false;

            keymap = result;
            return true;
        }
    }
}
