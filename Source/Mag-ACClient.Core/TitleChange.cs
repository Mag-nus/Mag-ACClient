using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// The server's word on one of the character's titles.
    /// </summary>
    /// <param name="IsNew">Whether the character didn't have it before.</param>
    /// <param name="IsShown">Whether it is the one that others see now.</param>
    public readonly record struct TitleChange(uint TitleId, string Name, bool IsNew, bool IsShown);
}
