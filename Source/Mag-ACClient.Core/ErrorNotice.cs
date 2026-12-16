using System;

using ACE.Entity.Enum;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// The server's word that something failed or can't be done, as a number.
    /// The retail client shows the line of text it has for that number.
    /// </summary>
    /// <param name="Error">Which line, when the message carries no text.</param>
    /// <param name="ErrorWithText">Which line, when the message carries text to put in it.</param>
    /// <param name="Text">The text to put in the line, such as a name, or null.</param>
    public readonly record struct ErrorNotice(WeenieError Error, WeenieErrorWithString ErrorWithText, string Text)
    {
        public bool HasText => Text != null;
    }
}
