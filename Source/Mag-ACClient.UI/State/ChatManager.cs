using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    public readonly record struct ChatTellSpan(int Start, int Length, string Target, uint LinkId = 0);

    public readonly record struct ChatEntry(
        string Text,
        UiColor Color,
        ChatMessageType Type,
        string TellTarget = null,
        int TellStart = -1,
        int TellLength = 0,
        IReadOnlyList<ChatTellSpan> TellSpans = null,
        int StampLength = 0);

    public sealed class ChatTab
    {
        public int Index { get; }
        public string Name { get; set; }
        public ulong ChannelMask { get; set; }
        public List<ChatEntry> Lines { get; } = new List<ChatEntry>();
        public ScrollState Scroll { get; } = new ScrollState(isText: true);
        // A line arrived below the visible ones; the window that shows it takes this back.
        public bool HasNewTextBelow { get; set; }

        // The characters in Lines, each line with its line end.
        public int CharCount { get; private set; }

        // Every line ever added, the ones since cut or cleared too.
        public int LinesAdded { get; private set; }

        // The height of each line drawn so far, in the font and width it was drawn with.
        private readonly List<int> lineHeights = new List<int>();
        private UiFont measuredFont;
        private int measuredWidth;

        public ChatTab(int index, string name, ulong channelMask)
        {
            Index = index;
            Name = name;
            ChannelMask = channelMask;
        }

        /// <summary>
        /// Measures the lines added since the last time. A chat that showed its end still does, any other keeps its place.
        /// </summary>
        // retail: ChatInterface::RecvNotice_DisplayFinalStringInfo
        public IReadOnlyList<int> MeasureLines(UiFont font, int width, int minLineHeight, int viewHeight)
        {
            if (measuredFont != font || measuredWidth != width)
                lineHeights.Clear();
            measuredFont = font;
            measuredWidth = width;
            while (lineHeights.Count < Lines.Count)
                lineHeights.Add(Math.Max(minLineHeight, font.Measure(Lines[lineHeights.Count].Text, width).Height));

            var contentHeight = 0;
            foreach (var height in lineHeights)
                contentHeight += height;
            var wasAtEnd = Scroll.IsAtEnd;
            Scroll.Measure(contentHeight, minLineHeight, viewHeight);
            if (wasAtEnd)
                Scroll.MoveTo(Scroll.MaxOffset);
            return lineHeights;
        }

        public void AddLine(ChatEntry entry)
        {
            Lines.Add(entry);
            CharCount += entry.Text.Length + 1;
            LinesAdded++;
        }

        public void RemoveFirstLine()
        {
            CharCount -= Lines[0].Text.Length + 1;
            Lines.RemoveAt(0);
            if (lineHeights.Count == 0)
                return;
            Scroll.RemoveFromStart(lineHeights[0]);
            lineHeights.RemoveAt(0);
        }

        public void Clear()
        {
            Lines.Clear();
            CharCount = 0;
            lineHeights.Clear();
            Scroll.Measure(0, 1, Scroll.ViewSize);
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
        // retail: ChatInterface::RecvNotice_DisplayFinalStringInfo cuts a log over 10,000 characters back to 7,500.
        public const int MaxScrollback = 10000;
        public const int TrimmedScrollback = 7500;
        public const int TransientNoticeChannel = 26;
        private const int MaxLoggedScreenText = 2048;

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
        // One per chat window's entry, each with its own history.
        private sealed class EntryState
        {
            public readonly TextEditor Editor = new TextEditor { MaxLength = MaxInputLength };
            public readonly List<string> History = new List<string>();
            public int HistoryIndex = -1;

            public EntryState() => Editor.Edited = () => HistoryIndex = -1;
        }

        private readonly EntryState[] entries = { new EntryState(), new EntryState(), new EntryState(), new EntryState(), new EntryState() };

        // retail: ChatInterface, which each chat window has its own of. 0 is the main window.
        public int InputWindow { get; set; }

        private EntryState Entry => entries[InputWindow];
        private StreamWriter logWriter;
        private string logFilePath;

        public IReadOnlyList<ChatTab> Tabs => tabs;
        public int ActiveTabIndex { get; private set; }
        public ChatTab ActiveTab => tabs[ActiveTabIndex];
        public bool ShowTimestamps { get; set; }
        // The window the line being run was typed in, which shows its notices whatever its filter.
        public int CommandSourceTab { get; set; } = -1;
        public bool ExpandReplyLocally { get; set; } = true;
        public string LastTellSender { get; set; }
        public string LastMonarchSender { get; set; }
        public string LastPatronSender { get; set; }
        public TextEditor Input => Entry.Editor;

        public string InputTextOf(int window) => entries[window].Editor.Text;
        public string InputText => Input.Text;
        public IReadOnlyList<string> History => Entry.History;
        public bool IsLoggingToFile => logWriter != null;
        public string LogFileName => Path.GetFileName(logFilePath);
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

        public void AddMessage(string rawText, ChatMessageType type = ChatMessageType.Broadcast, UiColor? colorOverride = null, DateTime? timestamp = null)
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

            // retail: ClientSystem::AddTextToScroll trims line ends off the whole text and neither stamps nor logs a top notice.
            var prefix = ShowTimestamps && (int)type != TransientNoticeChannel ? $"{(timestamp ?? DateTime.Now):H:mm:ss} " : string.Empty;
            clean = clean.Replace("\r", string.Empty);
            var trimmedStart = clean.Length - clean.TrimStart('\n').Length;
            if (trimmedStart > 0 && parsedSpans != null)
                for (var s = 0; s < parsedSpans.Count; s++)
                    parsedSpans[s] = parsedSpans[s] with { Start = parsedSpans[s].Start - trimmedStart };
            var text = clean.Trim('\n');
            if (logWriter != null && (int)type != TransientNoticeChannel)
            {
                // retail: ClientSystem::AddTextToScroll logs the text with its mark-up, and counts that
                var logged = prefix + rawText.Replace("\r", string.Empty).Trim('\n');
                try
                {
                    logWriter.WriteLine(logged);
                }
                catch (IOException)
                {
                }

                // A very long text is left to the log, and the notice of that goes where its kind of text does.
                if (logged.Length + 1 > MaxLoggedScreenText)
                {
                    var source = CommandSourceTab;
                    CommandSourceTab = -1;
                    AddMessage($"Wrote long string ({logged.Length + 1} characters) to log file instead of to the screen.", type, colorOverride, timestamp);
                    CommandSourceTab = source;
                    return;
                }
            }

            var split = text.Split('\n');
            var cleanOffset = 0;
            foreach (var rawLine in split)
            {
                // retail: ChatInterface::RecvNotice_DisplayFinalStringInfo appends the time once, before the whole text.
                var linePrefix = cleanOffset == 0 ? prefix : string.Empty;
                var lineStart = cleanOffset;
                cleanOffset += rawLine.Length + 1;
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
                            (lineSpans ??= new List<ChatTellSpan>()).Add(new ChatTellSpan(linePrefix.Length + (segStart - lineStart), segEnd - segStart, sp.Target, sp.LinkId));
                    }
                }
                var firstSpan = lineSpans != null && lineSpans.Count > 0 ? lineSpans[0] : default;
                var entry = new ChatEntry(
                    linePrefix + rawLine,
                    color,
                    type,
                    firstSpan.Length > 0 ? firstSpan.Target : null,
                    firstSpan.Length > 0 ? firstSpan.Start : -1,
                    firstSpan.Length,
                    lineSpans,
                    linePrefix.Length);
                for (var t = 0; t < tabs.Length; t++)
                {
                    var tab = tabs[t];
                    // retail: ChatInterface::RecvNotice_DisplayFinalStringInfo, what a floating window's command prints stays in it
                    if (CommandSourceTab > 0 ? t != CommandSourceTab : !tab.Accepts(type) && t != CommandSourceTab)
                        continue;

                    tab.AddLine(entry);
                    if (tab.CharCount > MaxScrollback)
                        while (tab.CharCount > TrimmedScrollback && tab.Lines.Count > 1)
                            tab.RemoveFirstLine();

                    if (!tab.Scroll.IsAtEnd)
                        tab.HasNewTextBelow = true;
                }
            }
        }

        public void SelectTab(int index)
        {
            if (index < 0 || index >= tabs.Length)
                return;

            ActiveTabIndex = index;
        }

        public void Clear(bool allTabs)
        {
            if (allTabs)
            {
                for (var i = 0; i < tabs.Length; i++)
                {
                    tabs[i].Clear();
                }
            }
            else
            {
                // retail: ChatInterface::RecvNotice_ClearChatBuffer, the window the command was typed in
                (CommandSourceTab >= 0 ? tabs[CommandSourceTab] : ActiveTab).Clear();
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
            Input.InsertChar(c);
            if (c == ' ')
                TryExpandReplyPrefix();
        }

        /// <summary>
        /// Turns /r, /rp, /reply, /mr or /pr at the start of the line into @tell and the name, and keeps the rest of the line.
        /// retail: ChatInterface::HandleTextReplacements, after any space typed
        /// </summary>
        public bool TryExpandReplyPrefix()
        {
            var typed = InputText.TrimStart();
            var space = typed.IndexOf(' ');
            if (space < 2 || (typed[0] != '/' && typed[0] != '@'))
                return false;

            var cmd = typed.Substring(1, space - 1);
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

            var tell = $"@tell {target},";
            Input.SetText(tell + typed.Substring(space));
            Input.MoveCaret(tell.Length + 1);
            Entry.HistoryIndex = -1;
            return true;
        }

        public void HistoryUp()
        {
            if (Entry.History.Count == 0)
                return;

            if (Entry.HistoryIndex < 0)
                Entry.HistoryIndex = Entry.History.Count - 1;
            else if (Entry.HistoryIndex > 0)
                Entry.HistoryIndex--;

            Input.SetText(Entry.History[Entry.HistoryIndex]);
        }

        // retail: ChatInterface::SelectCommandFromHistory empties the entry past the newest line.
        public void HistoryDown()
        {
            if (Entry.HistoryIndex >= 0 && Entry.HistoryIndex + 1 < Entry.History.Count)
                Input.SetText(Entry.History[++Entry.HistoryIndex]);
            else
                ClearInput();
        }

        public void BeginTell(string targetName)
        {
            if (string.IsNullOrWhiteSpace(targetName))
                return;

            InputWindow = 0;
            Input.SetText($"@tell {targetName.Trim()}, ");
            Entry.HistoryIndex = -1;
        }

        public void ClearInput()
        {
            Input.SetText(null);
            Entry.HistoryIndex = -1;
        }

        /// <summary>
        /// Submits the current input, records non-empty entries in the 100-line history, and expands leading @r / /r replies.
        /// </summary>
        public string Submit()
        {
            var raw = InputText;
            ClearInput();
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            Entry.History.Add(raw);
            if (Entry.History.Count > MaxHistory)
                Entry.History.RemoveAt(0);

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
            var text = InputText;
            if (!focused)
                return text;

            if (Input.HasSelection)
            {
                var (start, end) = Input.SelectionRange;
                return text.Substring(0, start) + "[" + text.Substring(start, end - start) + "]" + text.Substring(end);
            }

            var pos = Input.CaretIndex;
            return text.Insert(pos, "|");
        }
    }
}
