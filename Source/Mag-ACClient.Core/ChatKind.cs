using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// How a <see cref="ChatMessage"/> reached the client.
    /// </summary>
    public enum ChatKind
    {
        /// <summary>Said aloud near the character.</summary>
        Speech,

        /// <summary>An emote: text that follows the sender's name.</summary>
        Emote,

        /// <summary>Said to the character alone.</summary>
        Tell,

        /// <summary>Said on one of the game's own channels, such as the fellowship's.</summary>
        Channel,

        /// <summary>Said in a chat room, such as General or Trade.</summary>
        Room,

        /// <summary>A line from the server for the chat window.</summary>
        ServerText,

        /// <summary>A line the retail client shows for a moment over the game view.</summary>
        Transient,

        /// <summary>Text the retail client shows in a window of its own.</summary>
        Popup,

        /// <summary>The server's word that something failed, as a number.</summary>
        Error,
    }
}
