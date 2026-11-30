using System;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// How many iterations of each dat file the client has.
    /// The server compares them with its own, and offers to patch a client that is behind.
    /// </summary>
    public readonly record struct DatIterations(int Portal, int Cell, int Language)
    {
        /// <summary>
        /// The dat files as they were when the retail servers closed.
        /// </summary>
        public static DatIterations EndOfRetail => new DatIterations(Portal: 2072, Cell: 982, Language: 994);
    }
}
