using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What kind of thing an object is, as far as the server's description of it says.
    /// </summary>
    public enum ObjectClass
    {
        Unknown,
        Player,
        Vendor,
        Npc,
        Monster,
        Portal,
        Lifestone,
        Door,
        Corpse,
        Container,
        Item,
    }
}
