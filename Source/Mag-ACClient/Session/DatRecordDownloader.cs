using System;
using System.Collections.Concurrent;
using System.IO;

using Microsoft.Extensions.Logging;

using ACE.Common.Logging;
using ACE.DatLoader;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Assets;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Physics;

namespace Mag_ACClient
{
    // The cell dat records that the world needs and the dat lacks: asked of the server in game, and written into the dat as they arrive.
    internal sealed class DatRecordDownloader
    {
        // A server that lacks a record says nothing.
        private const long GiveUpMilliseconds = 10_000;
        private const long GivenUp = -1;

        private static readonly ILogger log = LogManager.GetLogger(typeof(DatRecordDownloader));

        // When each record was asked for: 0 while it waits to be sent, GivenUp once no answer is expected.
        private readonly ConcurrentDictionary<uint, long> askedAt = new ConcurrentDictionary<uint, long>();
        private readonly ConcurrentQueue<GameMessageDDDRequestDataMessage> toSend = new ConcurrentQueue<GameMessageDDDRequestDataMessage>();
        private long lastArrival;
        private long lastSweep;
        // open from a frame's first record to its last, and no longer, for another client to write the dat
        private DatWriter writer;

        // What the download bar shows: the most that was waiting since it came up, and how many of those have arrived.
        public int Received { get; private set; }
        public int Total { get; private set; }

        /// <summary>
        /// Counts the records portal space is held for: landblocks, and indoors also the rooms of the player's landblock.
        /// retail: CellManager::PreFetchCells, which counts no landblock info.
        /// </summary>
        public void CountProgress(uint playerCellId, bool holding)
        {
            if (!holding)
            {
                Total = 0;
                return;
            }

            var indoors = DatWorldCollision.IsIndoor(playerCellId);
            var waiting = 0;

            foreach (var (id, sent) in askedAt)
            {
                var cell = id & 0xFFFF;

                if (sent != GivenUp && (cell == 0xFFFF || (indoors && cell != 0xFFFE && id >> 16 == playerCellId >> 16)))
                    waiting++;
            }

            if (waiting == 0)
            {
                // nothing is counted between a landblock and its rooms, so the bar stays up until the player's landblock is whole
                if (DatManager.CellDat?.AwaitsLandblock(playerCellId) != true)
                    Total = 0;

                return;
            }

            Total = Math.Max(Total, waiting);
            Received = Total - waiting;
        }

        /// <summary>
        /// Queues a record to be asked for, once. Any thread may call it.
        /// retail: CLCache::AsyncGetFromOtherSources, which waits for the answer however long it takes.
        /// </summary>
        /// <returns>Whether the record is still expected.</returns>
        public bool Request(DatFileType type, uint id)
        {
            if (askedAt.TryAdd(id, 0))
            {
                toSend.Enqueue(new GameMessageDDDRequestDataMessage((uint)type, id));
                return true;
            }

            return askedAt.TryGetValue(id, out var sent) && sent != GivenUp;
        }

        /// <summary>
        /// Sends what is queued and gives up what has gone unanswered, to avoid holding the portal tunnel for a record that never comes.
        /// </summary>
        public void Update(ClientSession session)
        {
            var now = Environment.TickCount64;

            while (toSend.TryDequeue(out var request))
            {
                askedAt[request.DataId] = now;

                try
                {
                    session.Send(request);
                }
                catch (InvalidOperationException)
                {
                    // The connection has closed.
                    return;
                }
            }

            // a long queue of records keeps arriving, so the wait counts from the last one
            if (now - lastSweep < 1000 || now - lastArrival < GiveUpMilliseconds)
                return;

            lastSweep = now;
            var gaveUp = false;

            foreach (var (id, sent) in askedAt)
                if (sent > 0 && now - sent >= GiveUpMilliseconds)
                {
                    askedAt[id] = GivenUp;
                    gaveUp = true;
                }

            if (gaveUp)
                DatManager.CellDat?.RecordsGivenUp();
        }

        public void Receive(ArrivedMessage msg)
        {
            var cellDat = DatManager.CellDat;

            if (cellDat == null || !msg.TryRead(out GameMessageDDDDataMessage record)
                || record.FileType != DatPatchApplier.CellFileType || record.FileId != DatPatchApplier.CellFileId)
                return;

            lastArrival = Environment.TickCount64;

            try
            {
                var data = record.IsCompressed ? DatPatchApplier.DecompressPayload(record.Data.Span) : record.Data.ToArray();
                cellDat.AddRecord(record.DataId, data);
                askedAt.TryRemove(record.DataId, out _);

                writer ??= new DatWriter(cellDat.FilePath);

                if (!writer.Contains(record.DataId))
                    writer.Save(record.DataId, data, record.Iteration, (ushort)record.Version is > 0 and var version ? version : null);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
            {
                // the next record opens the dat again, which recovers a write that was cut short
                CloseDat();

                // Another client may be writing the dat. A record that arrived is kept in memory.
                log.LogWarning("Record 0x{DataId:X8} could not be saved: {Message}", record.DataId, ex.Message);
            }
        }

        /// <summary>
        /// The server can't send a record: that one is not waited for, and nothing else comes of it.
        /// retail: AsyncCache::OnAsyncGetFromOtherSourcesFailed
        /// </summary>
        public void Refused(ArrivedMessage msg)
        {
            if (!msg.TryRead(out GameMessageDDDErrorMessage refused))
                return;

            log.LogWarning("The server could not send record 0x{DataId:X8} (error 0x{Error:X})", refused.DataId, refused.Error);
            if (askedAt.ContainsKey(refused.DataId))
            {
                askedAt[refused.DataId] = GivenUp;
                DatManager.CellDat?.RecordsGivenUp();
            }
        }

        /// <summary>
        /// Lets go of the dat once a frame's records are written.
        /// </summary>
        public void CloseDat()
        {
            writer?.Dispose();
            writer = null;
        }

        public void Reset()
        {
            CloseDat();
            askedAt.Clear();
            toSend.Clear();
            Total = 0;
        }
    }
}
