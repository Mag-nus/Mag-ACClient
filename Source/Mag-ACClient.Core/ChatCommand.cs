using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// The functions behind the retail client's chat commands, as far as this client has them.
    /// retail: the ClientCommunicationSystem::Do functions
    /// </summary>
    internal enum ChatCommand
    {
        /// <summary>
        /// One of the retail client's commands that this client doesn't do yet.
        /// </summary>
        NotSupported,

        Say,
        Tell,
        Reply,
        Retell,
        Emote,

        /// <summary>
        /// One of the game's own channels, named by the command word.
        /// </summary>
        Channel,

        AllegianceBroadcast,
        Room,
        Afk,
        Age,
        Birth,
        Lifestone,
        Marketplace,
        HouseRecall,
        MansionRecall,
        PkArena,
        PkLiteArena,
        AllegianceHometown,
    }
}
