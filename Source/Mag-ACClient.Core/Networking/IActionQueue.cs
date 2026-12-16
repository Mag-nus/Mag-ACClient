using System;

using Microsoft.Extensions.Logging;

using ACE.Networking.Common.Messages;

namespace Mag_ACClient.Core.Networking
{
    /// <summary>
    /// Where what a client does of its own accord goes: queued as it happens, and then sent together, as the retail client sends what it queued in a frame.
    /// </summary>
    internal interface IActionQueue
    {
        ILogger Logger { get; }

        void QueueAction<T>(in T action) where T : IGameAction<T>;

        /// <summary>
        /// Sends what has been queued, if anything has.
        /// </summary>
        void FlushQueued();
    }
}
