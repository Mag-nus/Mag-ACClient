using System;
using System.Collections.Generic;

using Microsoft.Extensions.Logging;

using ACE.Networking.Common.Messages;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core.Tests.Helpers
{
    /// <summary>
    /// Keeps the actions a client would have sent, in their order.
    /// </summary>
    internal sealed class RecordingQueue : IActionQueue
    {
        public readonly List<object> Sent = new List<object>();

        public RecordingQueue(ILogger logger)
        {
            Logger = logger;
        }

        public ILogger Logger { get; }

        public void QueueAction<T>(in T action) where T : IGameAction<T>
        {
            Sent.Add(action);
        }

        public void FlushQueued()
        {
        }
    }
}
