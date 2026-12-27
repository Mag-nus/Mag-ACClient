using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// The titles the character has earned, and the one it shows.<para />
    /// retail: gmCharacterTitleUI, ClientUISystem::Handle_Social__CharacterTitleTable, Handle_Social__AddOrSetCharacterTitle
    /// </summary>
    public sealed class Titles
    {
        private readonly TitleNames names;
        private readonly ServerRequests requests;
        private readonly Lock gate = new Lock();

        private uint[] all = [];
        private uint shown;

        /// <param name="names">Null without the dat files.</param>
        internal Titles(ClientSession session, TitleNames names)
        {
            this.names = names;
            requests = new ServerRequests(session);
        }

        /// <summary>
        /// Raised on the thread that takes the server's messages.
        /// </summary>
        public event Action<TitleChange> Changed;

        /// <summary>
        /// The titles' numbers, in the order the server has them.
        /// </summary>
        public IReadOnlyList<uint> All
        {
            get
            {
                lock (gate)
                    return all;
            }
        }

        /// <summary>
        /// The title that others see, or 0.
        /// </summary>
        public uint Shown
        {
            get
            {
                lock (gate)
                    return shown;
            }
        }

        public string GetName(uint titleId)
        {
            return TitleNames.GetName(names, titleId);
        }

        /// <summary>
        /// A title's name as the retail client has it, or null for one it has no name for and without the dat files.
        /// </summary>
        public string FindName(uint titleId)
        {
            return names?.Find(titleId);
        }

        /// <summary>
        /// Shows one of the character's titles.
        /// retail: gmCharacterTitleUI::ListenToElementMessage
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> ShowAsync(uint titleId, CancellationToken cancellationToken = default)
        {
            // The retail client's window lists no others. ACE would give the character one that it hasn't earned.
            if (Array.IndexOf((uint[])All, titleId) < 0)
                return UseResult.Declined("The character doesn't have that title");

            // ACE says nothing when it is the one already.
            if (Shown == titleId)
                return UseResult.Done;

            return await requests.AskAsync(new GameActionTitleSet(titleId), new ServerRequest { IsDone = () => Shown == titleId }, cancellationToken)
                .ConfigureAwait(false);
        }

        internal void Process(ArrivedMessage message)
        {
            if (message.TryReadEvent(out GameEventCharacterTitle table))
            {
                lock (gate)
                {
                    all = [.. table.Titles];
                    shown = (uint)table.DisplayTitle;
                }
            }
            else if (message.TryReadEvent(out GameEventUpdateTitle update))
            {
                bool isNew;

                lock (gate)
                {
                    isNew = Array.IndexOf(all, update.TitleId) < 0;

                    if (isNew)
                        all = [.. all, update.TitleId];

                    if (update.SetAsDisplayTitle)
                        shown = update.TitleId;
                }

                requests.Check();
                Changed?.Invoke(new TitleChange(update.TitleId, GetName(update.TitleId), isNew, update.SetAsDisplayTitle));
            }
        }

        internal void Reset()
        {
            lock (gate)
            {
                all = [];
                shown = 0;
            }

            requests.Reset();
        }
    }
}
