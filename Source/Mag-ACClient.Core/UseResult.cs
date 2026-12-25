using System;

using ACE.Entity.Enum;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What came of using something, or of casting a spell.
    /// </summary>
    /// <param name="Sent">Whether the server was asked.</param>
    /// <param name="Error">The server's answer to one that was sent: no error if it went as asked.</param>
    /// <param name="Message">For one that wasn't sent, what the retail client tells its player instead of asking the server, or why this
    /// client didn't ask. For one that was, what the server said when it refused with a line of text and no error.</param>
    public readonly record struct UseResult(bool Sent, WeenieError Error, string Message)
    {
        /// <summary>
        /// Whether the player has been told already, by the server's own error or line of text, which needs showing once.
        /// </summary>
        public bool Reported { get; init; }

        public bool Succeeded => Sent && Error == WeenieError.None && Message == null;

        internal static UseResult Done => new UseResult(true, WeenieError.None, null);

        internal static UseResult Refused(string message)
        {
            return new UseResult(true, WeenieError.None, message);
        }

        internal static UseResult Declined(string message)
        {
            return new UseResult(false, WeenieError.None, message);
        }
    }
}
