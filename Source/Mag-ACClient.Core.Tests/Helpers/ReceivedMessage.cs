using System;

using ACE.Networking.Common;

namespace Mag_ACClient.Core.Tests.Helpers
{
    /// <summary>
    /// One whole message that the client sent.
    /// </summary>
    internal readonly record struct ReceivedMessage(GameMessageGroup Queue, byte[] Data);
}
