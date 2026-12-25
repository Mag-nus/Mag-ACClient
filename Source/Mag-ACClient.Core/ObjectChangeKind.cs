using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What an <see cref="ObjectChange"/> says has happened.
    /// </summary>
    internal enum ObjectChangeKind
    {
        /// <summary>The object is in the world around the character now, or back in it.</summary>
        Appeared,

        /// <summary>The object isn't in the world around the character any more.</summary>
        Left,

        /// <summary>The character carries another number of it than before, in its hands and packs together: none before, or none now.</summary>
        CarriedChanged,
    }
}
