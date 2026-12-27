using System;

using ACE.Networking.Common.Messages;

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

        /// <summary>
        /// Whether it makes sense to ask again in a while, for a login or a character that was refused: the server is busy, or still has the
        /// character or the account from before.
        /// </summary>
        public bool MayPass
        {
            get
            {
                switch ((CharacterError)ErrorCode.GetValueOrDefault())
                {
                    case CharacterError.Logon:
                    case CharacterError.ServerCrash1:
                    case CharacterError.ServerCrash2:
                    case CharacterError.EnterGameCharacterInWorld:
                    case CharacterError.EnterGameCharacterInWorldServer:
                    case CharacterError.EnterGameStartServerDown:
                    case CharacterError.LogonServerFull:
                        return true;

                    default:
                        return false;
                }
            }
        }
    }
}
