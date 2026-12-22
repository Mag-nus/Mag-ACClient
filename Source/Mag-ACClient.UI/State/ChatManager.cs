using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    public enum ChatEditKey
    {
        Enter,
        Escape,
        Backspace,
        Delete,
        Left,
        Right,
        Home,
        End,
        Up,
        Down,
        SelectLeft,
        SelectRight,
        SelectHome,
        SelectEnd,
        SelectAll
    }

    public readonly record struct ChatTellSpan(int Start, int Length, string Target, uint LinkId = 0);

    public readonly record struct ChatEntry(
        string Text,
        UiColor Color,
        ChatMessageType Type,
        string TellTarget = null,
        int TellStart = -1,
        int TellLength = 0,
        IReadOnlyList<ChatTellSpan> TellSpans = null);

    public sealed class ChatTab
    {
        public int Index { get; }
        public string Name { get; set; }
        public ulong ChannelMask { get; set; }
        public List<ChatEntry> Lines { get; } = new List<ChatEntry>();
        public int ScrollOffset { get; set; }
        public bool HasUnread { get; set; }

        public ChatTab(int index, string name, ulong channelMask)
        {
            Index = index;
            Name = name;
            ChannelMask = channelMask;
        }

        public bool Accepts(ChatMessageType type)
        {
            var bit = (int)type;
            if (bit < 0 || bit >= 64)
                return (ChannelMask & 1UL) != 0;
            return (ChannelMask & (1UL << bit)) != 0;
        }
    }

    /// <summary>
    /// End-of-Retail multi-tab chat model: 34-entry retail channel color table, Main + 4 filter tabs,
    /// &lt;Tell:...&gt; markup parsing, timestamps, 255-char caret input editing, 100-line history, and @r reply expansion.
    /// </summary>
    public sealed class ChatManager
    {
        public const int TabCount = 5;
        public const int MaxInputLength = 255;
        public const int MaxHistory = 100;
        public const int MaxLinesPerTab = 300;
        public const int TransientNoticeChannel = 26;

        // Retail 34-entry EoR chat color table (0x00..0x21).
        private static readonly uint[] RetailChannelRgb =
        {
            0x80FF7Fu, // 0  Broadcast
            0x80FF7Fu, // 1  AllChannels
            0xFFFFFFu, // 2  Speech
            0xFFFF3Fu, // 3  Tell
            0xD2D264u, // 4  OutgoingTell
            0xFF7FFFu, // 5  System
            0xFF3F3Fu, // 6  Combat
            0x3FBFFFu, // 7  Magic
            0xFF9696u, // 8  Channel
            0xFF9696u, // 9  ChannelSend
            0xFFFF3Fu, // 10 Social
            0xD2D264u, // 11 SocialSend
            0xD2D2C8u, // 12 Emote
            0x3FDCDCu, // 13 Advancement
            0xB4DCF0u, // 14 Abuse
            0xFF3F3Fu, // 15 Help
            0x80FF7Fu, // 16 Appraisal
            0x3FBFFFu, // 17 Spellcasting
            0xEE921Eu, // 18 Allegiance
            0xFFFF3Fu, // 19 Fellowship
            0x80FF7Fu, // 20 WorldBroadcast
            0xFF3F3Fu, // 21 CombatEnemy
            0xF57572u, // 22 CombatSelf
            0x80FF7Fu, // 23 Recall
            0x80FF7Fu, // 24 Craft
            0x80FF7Fu, // 25 Salvaging
            0xFF0000u, // 26 Transient / overhead notice
            0xB4DCF0u, // 27 General / Global
            0xB4DCF0u, // 28 Trade
            0xB4DCF0u, // 29 LFG
            0xB4DCF0u, // 30 Roleplay
            0xFFFF3Fu, // 31 AdminTell
            0xB4DCF0u, // 32 Society
            0xEE921Eu  // 33 Olthoi / Allegiance aux
        };

        private readonly ChatTab[] tabs;
        private readonly List<string> history = new List<string>();
        private readonly StringBuilder input = new StringBuilder();
        private int historyIndex = -1;
        private string historyDraft = string.Empty;
        private StreamWriter logWriter;
        private string logFilePath;

        public IReadOnlyList<ChatTab> Tabs => tabs;
        public int ActiveTabIndex { get; private set; }
        public ChatTab ActiveTab => tabs[ActiveTabIndex];
        public bool ShowTimestamps { get; set; }
        public bool ExpandReplyLocally { get; set; } = true;
        public string LastTellSender { get; private set; }
        public string LastMonarchSender { get; set; }
        public string LastPatronSender { get; set; }
        public string InputText => input.ToString();
        public int CaretIndex { get; private set; }
        public int SelectionAnchor { get; private set; } = -1;
        public bool HasSelection => SelectionAnchor >= 0 && SelectionAnchor != CaretIndex;
        public (int Start, int End) SelectionRange => HasSelection
            ? (Math.Min(SelectionAnchor, CaretIndex), Math.Max(SelectionAnchor, CaretIndex))
            : (CaretIndex, CaretIndex);
        public string SelectedText
        {
            get
            {
                if (!HasSelection)
                    return string.Empty;
                var (start, end) = SelectionRange;
                return input.ToString(start, end - start);
            }
        }
        public IReadOnlyList<string> History => history;
        public bool IsLoggingToFile => logWriter != null;
        public string LogFilePath => logFilePath;
        /// <summary>
        /// Optional mod hook invoked before a chat message is parsed and added. Returning <c>Eat = true</c> suppresses the line;
        /// non-null <c>Text</c> or <c>Color</c> replaces the raw text (including custom &lt;Tell:IIDString:...&gt; links) or channel color.
        /// </summary>
        public Func<string, ChatMessageType, (bool Eat, string Text, UiColor? Color)> MessageInterceptor { get; set; }

        public ChatManager()
        {
            // Retail gmChatOptionsUI defaults: Main 0x1FBFFFFFF (drops Error/bit 26), Floaty 1..4 exact EoR masks.
            const ulong MainMask = 0x1FBFFFFFFul;
            const ulong Floaty1Mask = 0x0000101Cul;
            const ulong Floaty2Mask = 0x00040C00ul;
            const ulong Floaty3Mask = 0x00080000ul;
            const ulong Floaty4Mask = 0x78000000ul;

            tabs = new[]
            {
                new ChatTab(0, "Main", MainMask),
                new ChatTab(1, "Chat Window 1: Speech", Floaty1Mask),
                new ChatTab(2, "Chat Window 2: Allegiance", Floaty2Mask),
                new ChatTab(3, "Chat Window 3: Fellowship", Floaty3Mask),
                new ChatTab(4, "Chat Window 4: Channels", Floaty4Mask)
            };
        }

        public static UiColor GetChannelColor(ChatMessageType type) => GetChannelColor((int)type);

        public static UiColor GetChannelColor(int type)
        {
            var rgb = type >= 0 && type < RetailChannelRgb.Length ? RetailChannelRgb[type] : RetailChannelRgb[0];
            return new UiColor((byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF), 255);
        }

        /// <summary>
        /// Strips retail &lt;Tell:IIDString:id:Name&gt;Display&lt;\Tell&gt; and &lt;Examine:...&gt; markup, returning clean text and any clickable tell target.
        /// </summary>
        public static (string DisplayText, string TellTarget) ParseMarkup(string raw)
        {
            var (display, target, _, _) = ParseMarkupWithSpan(raw);
            return (display, target);
        }

        /// <summary>
        /// Strips retail &lt;Tell:...&gt; and &lt;Examine:...&gt; markup, returning clean text, the first clickable tell target, and its display span.
        /// </summary>
        public static (string DisplayText, string TellTarget, int TellStart, int TellLength) ParseMarkupWithSpan(string raw)
        {
            var (display, spans) = ParseMarkupWithSpans(raw);
            if (spans != null && spans.Count > 0)
                return (display, spans[0].Target, spans[0].Start, spans[0].Length);
            return (display, null, -1, 0);
        }

        /// <summary>
        /// Strips retail &lt;Tell:...&gt; and &lt;Examine:...&gt; markup, returning clean text and every clickable tell span in order.
        /// </summary>
        public static (string DisplayText, List<ChatTellSpan> TellSpans) ParseMarkupWithSpans(string raw)
        {
            if (string.IsNullOrEmpty(raw) || raw.IndexOf('<') < 0)
                return (raw ?? string.Empty, null);

            var sb = new StringBuilder(raw.Length);
            List<ChatTellSpan> spans = null;
            string activeTarget = null;
            var activeLinkId = 0u;
            var activeStart = -1;
            var i = 0;
            while (i < raw.Length)
            {
                if (raw[i] == '<')
                {
                    var close = raw.IndexOf('>', i + 1);
                    if (close > i)
                    {
                        var tag = raw.Substring(i + 1, close - i - 1);
                        if (tag.StartsWith("Tell:", StringComparison.OrdinalIgnoreCase))
                        {
                            ParseTellTag(tag, out activeLinkId, out activeTarget);
                            if (!string.IsNullOrEmpty(activeTarget))
                                activeStart = sb.Length;
                            i = close + 1;
                            continue;
                        }
                        if (tag.Equals(@"\Tell", StringComparison.OrdinalIgnoreCase)
                            || tag.Equals("/Tell", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!string.IsNullOrEmpty(activeTarget) && activeStart >= 0)
                            {
                                var len = sb.Length - activeStart;
                                if (len > 0)
                                    (spans ??= new List<ChatTellSpan>()).Add(new ChatTellSpan(activeStart, len, activeTarget, activeLinkId));
                            }
                            activeTarget = null;
                            activeLinkId = 0u;
                            activeStart = -1;
                            i = close + 1;
                            continue;
                        }
                        if (tag.StartsWith("Examine:", StringComparison.OrdinalIgnoreCase)
                            || tag.Equals(@"\Examine", StringComparison.OrdinalIgnoreCase)
                            || tag.Equals("/Examine", StringComparison.OrdinalIgnoreCase))
                        {
                            i = close + 1;
                            continue;
                        }
                    }
                }
                sb.Append(raw[i]);
                i++;
            }
            if (!string.IsNullOrEmpty(activeTarget) && activeStart >= 0 && sb.Length > activeStart)
                (spans ??= new List<ChatTellSpan>()).Add(new ChatTellSpan(activeStart, sb.Length - activeStart, activeTarget, activeLinkId));
            return (sb.ToString(), spans);
        }

        private static void ParseTellTag(string tag, out uint linkId, out string payload)
        {
            linkId = 0u;
            payload = null;
            // Format: Tell:IIDString:<id>:<payload> (payload itself may contain colons) or Tell:<name>.
            if (tag.StartsWith("Tell:IIDString:", StringComparison.OrdinalIgnoreCase))
            {
                var rest = tag.Substring("Tell:IIDString:".Length);
                var sep = rest.IndexOf(':');
                if (sep > 0 && sep + 1 < rest.Length)
                {
                    var idText = rest.Substring(0, sep).Trim();
                    if (!uint.TryParse(idText, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out linkId))
                        uint.TryParse(idText.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? idText.Substring(2) : idText, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out linkId);
                    payload = rest.Substring(sep + 1).Trim();
                    return;
                }
            }

            var lastColon = tag.LastIndexOf(':');
            if (lastColon >= 0 && lastColon + 1 < tag.Length)
                payload = tag.Substring(lastColon + 1).Trim();
        }

        public void AddMessage(string rawText, ChatMessageType type = ChatMessageType.Broadcast, UiColor? colorOverride = null, string senderName = null, DateTime? timestamp = null)
        {
            if (string.IsNullOrEmpty(rawText))
                return;

            var interceptor = MessageInterceptor;
            if (interceptor != null)
            {
                var (eat, replacedText, replacedColor) = interceptor(rawText, type);
                if (eat)
                    return;
                if (replacedText != null)
                    rawText = replacedText;
                if (replacedColor.HasValue)
                    colorOverride = replacedColor;
            }

            var color = colorOverride ?? GetChannelColor(type);
            var (clean, parsedSpans) = ParseMarkupWithSpans(rawText);
            var parsedTell = parsedSpans != null && parsedSpans.Count > 0 ? parsedSpans[0].Target : null;
            var tellTarget = !string.IsNullOrWhiteSpace(parsedTell)
                ? parsedTell
                : !string.IsNullOrWhiteSpace(senderName) ? senderName.Trim() : null;

            if (type == ChatMessageType.Tell && !string.IsNullOrWhiteSpace(tellTarget))
                LastTellSender = tellTarget;

            var prefix = ShowTimestamps ? $"{(timestamp ?? DateTime.Now):HH:mm:ss} " : string.Empty;
            var split = clean.Replace("\r", string.Empty).Split('\n');
            var cleanOffset = 0;
            foreach (var rawLine in split)
            {
                var lineStart = cleanOffset;
                cleanOffset += rawLine.Length + 1;
                if (string.IsNullOrWhiteSpace(rawLine) && split.Length > 1)
                    continue;

                List<ChatTellSpan> lineSpans = null;
                if (parsedSpans != null && parsedSpans.Count > 0)
                {
                    var lineEnd = lineStart + rawLine.Length;
                    for (var s = 0; s < parsedSpans.Count; s++)
                    {
                        var sp = parsedSpans[s];
                        var segStart = Math.Max(sp.Start, lineStart);
                        var segEnd = Math.Min(sp.Start + sp.Length, lineEnd);
                        if (segEnd > segStart)
                            (lineSpans ??= new List<ChatTellSpan>()).Add(new ChatTellSpan(prefix.Length + (segStart - lineStart), segEnd - segStart, sp.Target, sp.LinkId));
                    }
                }
                else if (!string.IsNullOrWhiteSpace(tellTarget))
                {
                    var nameIdx = rawLine.IndexOf(tellTarget, StringComparison.Ordinal);
                    if (nameIdx >= 0)
                        lineSpans = new List<ChatTellSpan> { new ChatTellSpan(prefix.Length + nameIdx, tellTarget.Length, tellTarget) };
                }

                var firstSpan = lineSpans != null && lineSpans.Count > 0 ? lineSpans[0] : default;
                var entry = new ChatEntry(
                    prefix + rawLine,
                    color,
                    type,
                    firstSpan.Length > 0 ? firstSpan.Target : null,
                    firstSpan.Length > 0 ? firstSpan.Start : -1,
                    firstSpan.Length,
                    lineSpans);
                if (logWriter != null)
                {
                    try
                    {
                        logWriter.WriteLine(entry.Text);
                    }
                    catch (IOException)
                    {
                    }
                }
                for (var t = 0; t < tabs.Length; t++)
                {
                    var tab = tabs[t];
                    if (!tab.Accepts(type))
                        continue;

                    tab.Lines.Add(entry);
                    if (tab.Lines.Count > MaxLinesPerTab)
                        tab.Lines.RemoveAt(0);

                    if (t != ActiveTabIndex || tab.ScrollOffset > 0)
                        tab.HasUnread = true;
                }
            }
        }

        public void SelectTab(int index)
        {
            if (index < 0 || index >= tabs.Length)
                return;

            ActiveTabIndex = index;
            if (tabs[index].ScrollOffset == 0)
                tabs[index].HasUnread = false;
        }

        public void ScrollActiveTab(int delta) => ScrollTab(ActiveTabIndex, delta);

        public void ScrollTab(int tabIndex, int delta)
        {
            if (tabIndex < 0 || tabIndex >= tabs.Length)
                return;

            var tab = tabs[tabIndex];
            tab.ScrollOffset = Math.Clamp(tab.ScrollOffset + delta, 0, Math.Max(0, tab.Lines.Count - 1));
            if (tab.ScrollOffset == 0)
                tab.HasUnread = false;
        }

        public void JumpActiveTabToBottom()
        {
            ActiveTab.ScrollOffset = 0;
            ActiveTab.HasUnread = false;
        }

        public void Clear(bool allTabs)
        {
            if (allTabs)
            {
                for (var i = 0; i < tabs.Length; i++)
                {
                    tabs[i].Lines.Clear();
                    tabs[i].ScrollOffset = 0;
                    tabs[i].HasUnread = false;
                }
            }
            else
            {
                ActiveTab.Lines.Clear();
                ActiveTab.ScrollOffset = 0;
                ActiveTab.HasUnread = false;
            }
        }

        public bool StartLogging(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return false;

            StopLogging();
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                logWriter = new StreamWriter(path, append: true, Encoding.UTF8) { AutoFlush = true };
                logFilePath = path;
                return true;
            }
            catch (Exception)
            {
                logWriter = null;
                logFilePath = null;
                return false;
            }
        }

        public bool StopLogging()
        {
            if (logWriter == null)
                return false;

            try
            {
                logWriter.Dispose();
            }
            catch (IOException)
            {
            }
            logWriter = null;
            logFilePath = null;
            return true;
        }

        public bool ToggleTabChannel(int tabIndex, ChatMessageType type)
        {
            if (tabIndex < 0 || tabIndex >= tabs.Length)
                return false;

            var bit = (int)type;
            if (bit < 0 || bit >= 64)
                return false;

            var mask = 1UL << bit;
            tabs[tabIndex].ChannelMask ^= mask;
            return (tabs[tabIndex].ChannelMask & mask) != 0;
        }

        public void InsertChar(char c)
        {
            if (char.IsControl(c))
                return;

            DeleteSelection();
            if (c == ' ' && CaretIndex == input.Length && TryExpandReplyPrefixOnSpace())
                return;
            if (input.Length >= MaxInputLength)
                return;

            input.Insert(CaretIndex, c);
            CaretIndex++;
            historyIndex = -1;
        }

        /// <summary>
        /// Retail ChatInterface live spacebar expansion: /r, /rp, /reply, /mr, /pr expand inline into @tell &lt;name&gt;, .
        /// </summary>
        public bool TryExpandReplyPrefixOnSpace()
        {
            if (input.Length < 2 || (input[0] != '/' && input[0] != '@'))
                return false;

            var cmd = input.ToString(1, input.Length - 1);
            string target = null;
            if (cmd.Equals("r", StringComparison.OrdinalIgnoreCase)
                || cmd.Equals("rp", StringComparison.OrdinalIgnoreCase)
                || cmd.Equals("reply", StringComparison.OrdinalIgnoreCase))
                target = LastTellSender;
            else if (cmd.Equals("mr", StringComparison.OrdinalIgnoreCase))
                target = LastMonarchSender;
            else if (cmd.Equals("pr", StringComparison.OrdinalIgnoreCase))
                target = LastPatronSender;

            if (string.IsNullOrWhiteSpace(target))
                return false;

            var expanded = $"@tell {target}, ";
            input.Clear();
            input.Append(expanded.Length > MaxInputLength ? expanded.Substring(0, MaxInputLength) : expanded);
            CaretIndex = input.Length;
            SelectionAnchor = -1;
            historyIndex = -1;
            return true;
        }

        public void InsertText(string text)
        {
            if (string.IsNullOrEmpty(text))
                return;

            DeleteSelection();
            for (var i = 0; i < text.Length && input.Length < MaxInputLength; i++)
            {
                var c = text[i];
                if (char.IsControl(c))
                    continue;
                input.Insert(CaretIndex, c);
                CaretIndex++;
            }
            historyIndex = -1;
        }

        public void SelectAll()
        {
            if (input.Length == 0)
            {
                SelectionAnchor = -1;
                CaretIndex = 0;
                return;
            }
            SelectionAnchor = 0;
            CaretIndex = input.Length;
        }

        public void ClearSelection() => SelectionAnchor = -1;

        public bool DeleteSelection()
        {
            if (!HasSelection)
            {
                SelectionAnchor = -1;
                return false;
            }

            var (start, end) = SelectionRange;
            input.Remove(start, end - start);
            CaretIndex = start;
            SelectionAnchor = -1;
            historyIndex = -1;
            return true;
        }

        public string CopySelection() => SelectedText;

        public string CutSelection()
        {
            var text = SelectedText;
            DeleteSelection();
            return text;
        }

        public void Backspace()
        {
            if (DeleteSelection())
                return;

            if (CaretIndex <= 0)
                return;

            input.Remove(CaretIndex - 1, 1);
            CaretIndex--;
            historyIndex = -1;
        }

        public void Delete()
        {
            if (DeleteSelection())
                return;

            if (CaretIndex >= input.Length)
                return;

            input.Remove(CaretIndex, 1);
            historyIndex = -1;
        }

        public void MoveLeft(bool extendSelection = false) => MoveCaret(Math.Max(0, CaretIndex - 1), extendSelection);
        public void MoveRight(bool extendSelection = false) => MoveCaret(Math.Min(input.Length, CaretIndex + 1), extendSelection);
        public void MoveHome(bool extendSelection = false) => MoveCaret(0, extendSelection);
        public void MoveEnd(bool extendSelection = false) => MoveCaret(input.Length, extendSelection);

        private void MoveCaret(int newPos, bool extendSelection)
        {
            if (extendSelection)
            {
                if (SelectionAnchor < 0)
                    SelectionAnchor = CaretIndex;
                CaretIndex = Math.Clamp(newPos, 0, input.Length);
                if (SelectionAnchor == CaretIndex)
                    SelectionAnchor = -1;
            }
            else
            {
                SelectionAnchor = -1;
                CaretIndex = Math.Clamp(newPos, 0, input.Length);
            }
        }

        public void HistoryUp()
        {
            if (history.Count == 0)
                return;

            if (historyIndex < 0)
            {
                historyDraft = input.ToString();
                historyIndex = history.Count - 1;
            }
            else if (historyIndex > 0)
                historyIndex--;

            SetInput(history[historyIndex]);
        }

        public void HistoryDown()
        {
            if (historyIndex < 0)
                return;

            if (historyIndex + 1 < history.Count)
            {
                historyIndex++;
                SetInput(history[historyIndex]);
            }
            else
            {
                historyIndex = -1;
                SetInput(historyDraft);
            }
        }

        public void BeginTell(string targetName)
        {
            if (string.IsNullOrWhiteSpace(targetName))
                return;

            SetInput($"@t {targetName.Trim()}, ");
            historyIndex = -1;
        }

        public void ClearInput()
        {
            input.Clear();
            CaretIndex = 0;
            SelectionAnchor = -1;
            historyIndex = -1;
        }

        /// <summary>
        /// Submits the current input, records non-empty entries in the 100-line history, and expands leading @r / /r replies.
        /// </summary>
        public string Submit()
        {
            var raw = input.ToString();
            ClearInput();
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            if (history.Count == 0 || !string.Equals(history[history.Count - 1], raw, StringComparison.Ordinal))
            {
                history.Add(raw);
                if (history.Count > MaxHistory)
                    history.RemoveAt(0);
            }

            return ExpandReplyLocally ? ExpandReplyCommand(raw) : raw;
        }

        public string ExpandReplyCommand(string line)
        {
            if (string.IsNullOrEmpty(line) || string.IsNullOrEmpty(LastTellSender))
                return line;

            if (line.StartsWith("@r ", StringComparison.OrdinalIgnoreCase) || line.StartsWith("/r ", StringComparison.OrdinalIgnoreCase))
                return $"@t {LastTellSender}, {line.Substring(3)}";

            return line;
        }

        public string FormatInputWithCaret(bool focused)
        {
            var text = input.ToString();
            if (!focused)
                return text;

            if (HasSelection)
            {
                var (start, end) = SelectionRange;
                return text.Substring(0, start) + "[" + text.Substring(start, end - start) + "]" + text.Substring(end);
            }

            var pos = Math.Clamp(CaretIndex, 0, text.Length);
            return text.Insert(pos, "|");
        }

        private void SetInput(string value)
        {
            input.Clear();
            if (!string.IsNullOrEmpty(value))
                input.Append(value.Length > MaxInputLength ? value.Substring(0, MaxInputLength) : value);
            CaretIndex = input.Length;
            SelectionAnchor = -1;
        }
    }
}
