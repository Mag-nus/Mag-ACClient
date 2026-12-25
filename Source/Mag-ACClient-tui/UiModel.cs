using System;
using System.Collections.Generic;

using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.Tui
{
    /// <summary>
    /// Everything the screen shows.
    /// It is changed only by the client's own loop, and drawn from by the views.
    /// </summary>
    internal sealed class UiModel
    {
        private const int MostChatLines = 500;
        private const int DashboardTabs = 5;

        public AppScreen Screen { get; set; } = AppScreen.Waiting;

        /// <summary>
        /// What the waiting screen says.
        /// </summary>
        public string Banner { get; set; } = string.Empty;

        public string Account { get; set; }

        public string ServerName { get; set; }

        /// <summary>
        /// A letter for where the session is, for the network window.
        /// </summary>
        public char SessionSymbol { get; set; } = '-';

        // The selection screen.
        public IReadOnlyList<CharacterIdentity> Characters { get; set; } = Array.Empty<CharacterIdentity>();

        public int CharacterCursor { get; set; }

        /// <summary>
        /// Whether a command is being typed under the list of characters.
        /// </summary>
        public bool IsTyping { get; set; }

        /// <summary>
        /// Whether the newest lines of the log and the chat are under the list: from the first command that is typed there.
        /// </summary>
        public bool ShowsLines { get; set; }

        // The game screen.
        public FocusedPane Focus { get; set; } = FocusedPane.Dashboard;

        public DashboardTab Tab { get; set; }

        /// <summary>
        /// The row the cursor is on, in each dashboard tab.
        /// </summary>
        public int[] Cursors { get; } = new int[DashboardTabs];

        public WorldSnapshot World { get; set; } = WorldSnapshot.Empty;

        public List<ChatLine> Lines { get; } = new List<ChatLine>();

        public ChatView ChatView { get; set; }

        /// <summary>
        /// How many lines up from the newest the chat window is scrolled.
        /// </summary>
        public int ChatScroll { get; set; }

        public TextInput Input { get; } = new TextInput();

        /// <summary>
        /// The object the context and target windows are about, or 0.
        /// </summary>
        public uint SelectedId { get; set; }

        public string SelectedName { get; set; }

        public GameEventIdentifyObjectResponse? Appraisal { get; set; }

        /// <summary>
        /// What the context window says in place of an appraisal: that one is on its way, or why there is none.
        /// </summary>
        public string AppraisalNote { get; set; }

        public int ContextScroll { get; set; }

        /// <summary>
        /// The box that has to be answered now, or null.
        /// </summary>
        public Dialog Dialog { get; set; }

        public Queue<Dialog> WaitingDialogs { get; } = new Queue<Dialog>();

        /// <summary>
        /// How many datagrams came in and went out in each of the last few moments, newest last, for the network window.
        /// </summary>
        public List<(int In, int Out)> Traffic { get; } = new List<(int In, int Out)>();

        public int Cursor
        {
            get => Cursors[(int)Tab];
            set => Cursors[(int)Tab] = value;
        }

        public void AddLine(ChatLine line)
        {
            Lines.Add(line);
            if (Lines.Count > MostChatLines)
                Lines.RemoveAt(0);

            // A window that is scrolled up stays on the lines it was showing.
            if (ChatScroll > 0)
                ChatScroll++;
        }

        /// <summary>
        /// Puts up a box, or queues it behind the one that is up.
        /// </summary>
        public void Show(Dialog dialog)
        {
            if (Dialog == null)
                Dialog = dialog;
            else
                WaitingDialogs.Enqueue(dialog);
        }

        /// <summary>
        /// Takes the box down, and puts up the next one that was waiting.
        /// </summary>
        public void CloseDialog()
        {
            Dialog = WaitingDialogs.Count > 0 ? WaitingDialogs.Dequeue() : null;
        }
    }
}
