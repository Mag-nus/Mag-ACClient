using System;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// One character in the account's list.
    /// </summary>
    /// <param name="SecondsGreyedOut">How long ago the character was marked for deletion, or 0 if it isn't.</param>
    public readonly record struct CharacterIdentity(uint Id, string Name, uint SecondsGreyedOut);
}
