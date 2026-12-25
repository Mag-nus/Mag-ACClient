using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// A change to what is around the character, or to what it carries.
    /// </summary>
    /// <param name="Object">The object: as it is now, or as it was last when it is gone.</param>
    /// <param name="Before">How many of it the character carried, for <see cref="ObjectChangeKind.CarriedChanged"/>.</param>
    /// <param name="Now">How many of it the character carries now.</param>
    internal readonly record struct ObjectChange(ObjectChangeKind Kind, KnownObject Object, uint Before = 0, uint Now = 0);
}
