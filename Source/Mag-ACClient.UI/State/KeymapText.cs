using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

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
        public const uint DownActivation = 0x01;
        public const uint UpActivation = 0x02;
        public const uint ClickActivation = DownActivation | UpActivation;
        public const uint TapActivation = 0x04;
        public const uint DoubleClickDownActivation = 0x08;
        public const uint DoubleClickUpActivation = 0x10;
        public const uint NearbyDownActivation = 0x20;
        public const uint NearbyUpActivation = 0x40;
        public const uint AnalogActivation = 0x80;
        /// <summary>A binding with none of these acts when its key is let go.</summary>
        public const uint PressActivations = DownActivation | DoubleClickDownActivation | NearbyDownActivation | AnalogActivation;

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
            { DownActivation, "Down" }, { UpActivation, "Up" }, { ClickActivation, "Click" }, { TapActivation, "Tap" },
            { DoubleClickDownActivation, "DblClickDown" }, { DoubleClickUpActivation, "DblClickUp" }, { DoubleClickDownActivation | DoubleClickUpActivation, "DblClick" },
            { NearbyDownActivation, "NearbyDown" }, { NearbyUpActivation, "NearbyUp" }, { NearbyDownActivation | NearbyUpActivation, "MouseDblClick" },
            { AnalogActivation, "Analog" }
        };

        // The DirectInput names of each device's controls, as retail writes them, and the other names it also reads.
        private static readonly Dictionary<uint, string> KeyNames = BuildKeyNames();
        private static readonly Dictionary<uint, string> MouseNames = BuildMouseNames();
        private static readonly Dictionary<uint, string> JoystickNames = BuildJoystickNames();
        private static readonly Dictionary<uint, string> VirtualNames = new() { { 0x01, "DIV_MOUSELOOK" } };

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
            var name = keymap.Name.Replace("\\", "\\\\").Replace("\"", "\\\"");
            Line($"\"{name}\" [ {keymap.MapGuid.ToString().ToUpperInvariant()} ]");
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
                    if (binding.Activation != ClickActivation)
                        line += " " + (ActivationNames.TryGetValue(binding.Activation, out var activation) ? activation
                            : string.Join('/', ActivationNames.Where(a => BitOperations.IsPow2(a.Key) && (a.Key & binding.Activation) != 0).Select(a => a.Value)));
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
            VirtualDevice => VirtualNames,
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

        // retail: NewParser
        private static List<Node> Parse(string text)
        {
            var top = new List<Node>();
            var open = new Stack<(List<Node> Nodes, char End)>();
            var current = top;
            Node last = null;
            for (var i = 0; i < text.Length;)
            {
                var c = text[i];
                if (c is ' ' or '\t' or '\r' or '\n' or ',')
                    i++;
                else if (c == '#')
                    while (i < text.Length && text[i] != '\n')
                        i++;
                else if (c is '[' or '(' or '{')
                {
                    if (last == null)
                        return null;
                    open.Push((current, c == '[' ? ']' : c == '(' ? ')' : '}'));
                    current = last.Children;
                    last = null;
                    i++;
                }
                else if (c is ']' or ')' or '}')
                {
                    if (open.Count == 0 || open.Peek().End != c)
                        return null;
                    current = open.Pop().Nodes;
                    last = null;
                    i++;
                }
                else
                {
                    var quoted = c == '"';
                    if (quoted)
                        i++;
                    var name = new StringBuilder();
                    while (i < text.Length && !(quoted ? text[i] is '"' or '\n' : " \t\r\n,\"#[](){}".Contains(text[i])))
                    {
                        if (text[i] == '\\' && i + 1 < text.Length)
                            i++;
                        name.Append(text[i++]);
                    }
                    if (quoted)
                        i++;
                    last = new Node { Name = name.ToString() };
                    current.Add(last);
                }
            }
            return open.Count == 0 ? top : null;
        }

        // retail: strtoul, which takes hexadecimal, octal and decimal numbers
        private static bool TryParseNumber(string text, out uint number)
        {
            number = 0;
            var radix = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? 16u : text.StartsWith('0') ? 8u : 10u;
            var total = 0ul;
            foreach (var c in radix == 16 ? text.AsSpan(2) : text)
            {
                if (!char.IsAsciiHexDigit(c))
                    return false;
                var digit = (uint)Uri.FromHex(c);
                total = total * radix + digit;
                if (digit >= radix || total > uint.MaxValue)
                    return false;
            }
            number = (uint)total;
            return true;
        }

        private static bool TryParseActivation(string text, out uint activation)
        {
            activation = 0;
            foreach (var part in text.Split('/'))
            {
                var bits = ActivationNames.FirstOrDefault(a => a.Value.Equals(part, StringComparison.OrdinalIgnoreCase)).Key;
                if (bits == 0)
                    return false;
                activation |= bits;
            }
            return true;
        }

        // retail: CMasterInputMap::ReadGuidFromFileNode
        private static bool TryReadGuid(Node node, out Guid id)
        {
            var text = node.Children.Count > 0 ? node.Children[0].Name : string.Empty;
            id = text.Equals("GUID_SysKeyboard", StringComparison.OrdinalIgnoreCase) ? SystemKeyboard
                : text.Equals("GUID_SysMouse", StringComparison.OrdinalIgnoreCase) ? SystemMouse : Guid.Empty;
            return id != Guid.Empty || text.Equals("GUID_Virtual", StringComparison.OrdinalIgnoreCase) || Guid.TryParse(text, out id);
        }

        // a control is its device, its name and perhaps a part of it, such as one direction of an axis
        // retail: ControlSpecification::FromFileNode
        private static bool TryReadControl(Node node, Dictionary<string, uint> codes, out uint key)
        {
            key = 0;
            var parts = node.Children;
            if (parts.Count is < 2 or > 3 || !TryParseNumber(parts[0].Name, out var device) || device > 0xFF || !codes.TryGetValue(parts[1].Name, out var code))
                return false;

            var subControl = parts.Count > 2 ? Array.FindIndex(SubControlNames, n => n.Equals(parts[2].Name, StringComparison.OrdinalIgnoreCase)) : 0;
            if (subControl < 0)
                return false;

            key = (code << 16) | ((uint)subControl << 8) | device;
            return true;
        }

        /// <summary>
        /// Reads a keymap file's text.
        /// False for a text that is no keymap, or one with a line that can't be read: retail refuses the whole file then.
        /// </summary>
        public static bool TryRead(string text, out KeyMap keymap)
        {
            keymap = null;
            var nodes = Parse(text);
            var actionMap = HudKeyActions.ReadActionMap();
            // its name, devices, metakeys and bindings, in this order
            if (nodes?.Count != 4 || actionMap == null || !TryReadGuid(nodes[0], out var mapGuid))
                return false;

            var result = new KeyMap { Name = nodes[0].Name, MapGuid = mapGuid };
            foreach (var device in nodes[1].Children)
            {
                var type = DeviceNames.FirstOrDefault(d => d.Value.Equals(device.Name, StringComparison.OrdinalIgnoreCase)).Key;
                if (type == 0 || !TryReadGuid(device, out var id))
                    return false;
                result.Devices.Add(new KeyMapDevice { Type = type, Id = id });
            }

            var codes = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
            foreach (var type in DeviceNames.Keys)
                foreach (var (code, name) in ControlNames(type))
                    codes[name] = code;
            foreach (var (name, code) in Aliases)
                codes[name] = code;

            foreach (var metaKey in nodes[2].Children)
            {
                if (!TryParseNumber(metaKey.Name, out var number) || number is < 1 or > 32 || !TryReadControl(metaKey, codes, out var key)
                    || (key & 0xFF) >= result.Devices.Count)
                    return false;
                result.MetaKeys.Add(new KeyMapControl { Key = key, Modifier = 0x80000000u >> (int)(number - 1) });
            }

            var actionIds = ReadNames(ActionNameEnum).ToDictionary(n => n.Value, n => n.Key, StringComparer.Ordinal);
            var mapIds = ReadNames(MapNameEnum).ToDictionary(n => n.Value, n => n.Key, StringComparer.Ordinal);
            var mapsRead = new HashSet<uint>();
            foreach (var map in nodes[3].Children)
            {
                if (!mapIds.TryGetValue(map.Name, out var mapId) || !mapsRead.Add(mapId))
                    return false;

                actionMap.InputMaps.TryGetValue(mapId, out var allowed);
                foreach (var action in map.Children)
                {
                    var fields = action.Children;
                    var metaKeys = 0u;
                    var activation = ClickActivation;
                    ActionMapValue value = null;
                    if (!actionIds.TryGetValue(action.Name, out var actionId) || fields.Count == 0 || !TryReadControl(fields[0], codes, out var key)
                        || (fields.Count > 1 && !TryParseNumber(fields[1].Name, out metaKeys))
                        || (fields.Count > 2 && !TryParseActivation(fields[2].Name, out activation))
                        // action 1 is DoNothing, which any map takes
                        || (allowed?.TryGetValue(actionId, out value) != true && actionId != 1))
                        return false;

                    // retail: CInputMap::VerifyActivationAndToggleType, what repeats or goes on needs a key that is held
                    if ((ToggleType?)value?.ToggleType is ToggleType.AutoRepeat or ToggleType.Continuous && (activation & PressActivations) == 0)
                        continue;

                    HudKeyActions.AddBinding(result, actionMap, mapId, new KeyMapBinding
                    {
                        Control = new KeyMapControl { Key = key, Modifier = ReverseBits(metaKeys) },
                        Activation = activation,
                        ActionId = actionId
                    });
                }
            }

            keymap = result;
            return true;
        }
    }
}
