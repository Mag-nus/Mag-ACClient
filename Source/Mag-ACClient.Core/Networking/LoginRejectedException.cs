using System;

namespace Mag_ACClient.Core.Networking
{
    /// <summary>
    /// The server refused a login, or refused to let a character into the world.
    /// </summary>
    public sealed class LoginRejectedException : Exception
    {
        public LoginRejectedException(string message, uint? errorCode = null)
            : base(message)
        {
            ErrorCode = errorCode;
        }

        /// <summary>
        /// The server's character error code, when that is how it refused.
        /// </summary>
        public uint? ErrorCode { get; }
    }
}
