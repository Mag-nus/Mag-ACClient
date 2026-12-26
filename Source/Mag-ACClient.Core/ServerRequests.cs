using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What one part of the client has asked of the server and has no answer to yet, in the order it was asked.
    /// </summary>
    internal sealed class ServerRequests
    {
        private readonly ClientSession session;
        private readonly Lock gate = new Lock();
        private readonly List<ServerRequest> pending = new List<ServerRequest>();

        public ServerRequests(ClientSession session)
        {
            this.session = session;
        }

        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> AskAsync<T>(T action, ServerRequest request, CancellationToken cancellationToken) where T : IGameAction<T>
        {
            lock (gate)
                pending.Add(request);

            try
            {
                session.SendAction(action);
                return await request.Answer.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                lock (gate)
                    pending.Remove(request);
            }
        }

        /// <summary>
        /// Gives a message to the first request that it answers, if it is one of the server's lines or a line that is shown for a moment.
        /// </summary>
        public void TakeLine(ArrivedMessage message)
        {
            string line = null;

            if (message.TryRead(out GameMessageServerMessage said) && said.Type == ChatMessageType.Broadcast)
                line = said.Text;
            else if (message.TryReadEvent(out GameEventCommunicationTransientString shown))
                line = shown.Text;

            if (string.IsNullOrWhiteSpace(line))
                return;

            line = line.Trim();

            foreach (var request in GetPending())
            {
                if (request.TakeLine(line))
                    return;
            }
        }

        /// <summary>
        /// Gives an error to what was asked first.
        /// </summary>
        public void Fail(WeenieError error)
        {
            var waiting = GetPending();
            if (waiting.Length > 0)
                waiting[0].Finish(new UseResult(true, error, null));
        }

        /// <summary>
        /// Ends the requests that ask for what the server has just sent.
        /// </summary>
        public void Check()
        {
            foreach (var request in GetPending())
                request.Check();
        }

        public void Reset()
        {
            foreach (var request in GetPending())
                request.Cancel();
        }

        private ServerRequest[] GetPending()
        {
            // One that was answered a moment ago is still here until whoever waits for it goes on.
            lock (gate)
                return pending.FindAll(request => !request.Answer.IsCompleted).ToArray();
        }
    }
}
