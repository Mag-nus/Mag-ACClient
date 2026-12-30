using System;

using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.Core.Networking
{
    /// <summary>
    /// Which iterations of each dat file the client has.
    /// The server compares them with its own, and offers to patch a client that is behind.
    /// </summary>
    /// <param name="HighRes">Null without client_highres.dat.</param>
    public readonly record struct DatIterations(
        DatIterationList Portal,
        DatIterationList Cell,
        DatIterationList Language,
        DatIterationList? HighRes = null)
    {
        /// <summary>
        /// The dat files as they were when the retail servers closed.
        /// </summary>
        public static DatIterations EndOfRetail => new DatIterations(
            Portal: DatIterationList.UpTo(fileType: 0, fileId: 1, 2072),
            Cell: DatIterationList.UpTo(fileType: 1, fileId: 2, 982),
            Language: DatIterationList.UpTo(fileType: 1, fileId: 3, 994));
    }
}
