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

        /// <summary>The object is somewhere else in the world around the character than it was, or faces another way.</summary>
        Moved,

        /// <summary>
        /// Something else is known of the object now than before: its stack, its value, who holds it, or whether it is open or locked.
        /// </summary>
        Updated,
    }
}
