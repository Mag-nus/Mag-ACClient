using System;
using System.IO;
using System.Collections.Generic;

using Microsoft.Extensions.Logging;

using ACE.Common.Logging;
using ACE.DatLoader;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Assets;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.UI;

namespace Mag_ACClient
{
    // The dat update a server sends at login: stages its records, writes them into the dats and reports how far it is.
    internal sealed class DatPatchManager
    {
        private const double DataCheckGraceSeconds = 5.0;

        private static readonly ILogger log = LogManager.GetLogger(typeof(DatPatchManager));

        private readonly DatPatchApplier datPatchApplier = new DatPatchApplier();
        private readonly string datsFolder;
        private long dddTotalBytes;
        private long dddReceivedBytes;
        private long dddLastDiskCheckTicks;
        private bool dataPatchStarted;
        private bool dataCheckDone;
        private double? characterListedSeconds;

        public DatPatchManager(string datsFolder)
        {
            this.datsFolder = datsFolder;
        }

        /// <summary>
        /// The phase, the bytes received and the bytes expected.
        /// </summary>
        public Action<DataPatchPhase, long, long> Progress { get; init; }

        /// <summary>
        /// Every record is in and written; the server waits to hear it.
        /// </summary>
        public Action Completed { get; init; }

        public Action DatsChanged { get; init; }
        public Action<string> Failed { get; init; }

        public bool PatchStarted => dataPatchStarted;

        public static DatIterations ReadDatIterations()
        {
            var portal = DatManager.PortalDat?.Iteration ?? DatIterations.EndOfRetail.Portal;
            var cell = DatManager.CellDat?.Iteration ?? DatIterations.EndOfRetail.Cell;
            var language = DatManager.LanguageDat?.Iteration ?? DatIterations.EndOfRetail.Language;
            return new DatIterations(portal, cell, language, DatManager.HighResDat?.Iteration);
        }

        public void Reset()
        {
            datPatchApplier.Reset();
            dddTotalBytes = 0;
            dddReceivedBytes = 0;
            dataPatchStarted = false;
            dataCheckDone = false;
            characterListedSeconds = null;
        }

        // The server ends every login's data check with DDD_EndDDD. One that doesn't, and starts no patch either, is given a few seconds.
        public bool IsCheckDone(double elapsedSeconds)
        {
            characterListedSeconds ??= elapsedSeconds;
            return dataCheckDone || !dataPatchStarted && elapsedSeconds - characterListedSeconds > DataCheckGraceSeconds;
        }

        public void Begin(ArrivedMessage msg)
        {
            Reset();
            dataPatchStarted = true;
            dddLastDiskCheckTicks = Environment.TickCount64;
            if (!msg.TryRead(out GameMessageDDDBeginDDD beginDdd))
            {
                Fail("the list of updates could not be read");
                return;
            }

            var missing = new List<(int, int, uint, IReadOnlyList<uint>, IReadOnlyList<uint>)>();
            if (beginDdd.MissingIterations != null)
                for (var i = 0; i < beginDdd.MissingIterations.Count; i++)
                {
                    var mi = beginDdd.MissingIterations[i];
                    missing.Add((mi.FileType, mi.FileId, mi.Iteration, mi.IdsToDownload, mi.IdsToPurge));
                }
            datPatchApplier.StageBeginDDD(missing);
            dddTotalBytes = beginDdd.DataExpected;
            if (!HasDiskSpaceForPatch(dddTotalBytes))
            {
                Fail("not enough disk space");
                return;
            }

            Progress?.Invoke(DataPatchPhase.Patching, 0, dddTotalBytes);
            // A patch that only purges has nothing to wait for.
            if (datPatchApplier.IsBeginDddComplete)
                Finish();
        }

        public void StageRecord(ArrivedMessage msg)
        {
            if (!msg.TryRead(out GameMessageDDDDataMessage record))
                return;

            // retail: DDD_DataMessage::GetCompressedSize counts the file's bytes and nothing around them
            dddReceivedBytes += record.Data.Length;
            var nowTicks = Environment.TickCount64;
            var remainingBytes = Math.Max(0L, dddTotalBytes - dddReceivedBytes);
            if (remainingBytes > 0 && nowTicks - dddLastDiskCheckTicks >= 60_000)
            {
                dddLastDiskCheckTicks = nowTicks;
                if (!HasDiskSpaceForPatch(remainingBytes))
                {
                    Fail("not enough disk space");
                    return;
                }
            }

            try
            {
                datPatchApplier.StageData(record.FileType, record.FileId, record.DataId, record.Iteration, record.IsCompressed, record.Data.Span);
            }
            catch (InvalidDataException ex)
            {
                Fail($"record 0x{record.DataId:X8} is damaged ({ex.Message})");
                return;
            }

            Progress?.Invoke(DataPatchPhase.Progress, dddReceivedBytes, dddTotalBytes);
            if (datPatchApplier.IsBeginDddComplete)
                Finish();
        }

        /// <summary>
        /// The server's DDD_EndDDD: the data check is over.
        /// </summary>
        public void End()
        {
            if (datPatchApplier.HasPendingChanges)
            {
                // Writing a part of a patch would stamp the dat as complete, and the server would never offer the rest again.
                if (!datPatchApplier.IsBeginDddComplete)
                {
                    Fail($"{datPatchApplier.RemainingExpectedDownloads} records never arrived");
                    return;
                }

                if (!Apply())
                    return;
            }

            dataCheckDone = true;
            Progress?.Invoke(DataPatchPhase.Done, 0, 0);
        }

        public void Fail(string reason)
        {
            log.LogError("The dat patch failed: {Reason}", reason);
            Failed?.Invoke(reason);
        }

        // Every record is in: writes them and reports it, which is answered with DDD_EndDDD.
        private void Finish()
        {
            if (Apply())
                Completed?.Invoke();
        }

        private bool Apply()
        {
            try
            {
                var result = datPatchApplier.ApplyToDatsFolder(datsFolder);
                if (result.FilesUpdated > 0)
                {
                    DatsChanged?.Invoke();
                    log.LogInformation("Patched {Dats}: {Written} records written, {Purged} purged", string.Join(", ", result.UpdatedDatNames), result.RecordsWritten, result.RecordsPurged);
                }
                return true;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "The dat patch could not be written");
                Fail(ex.Message);
                return false;
            }
        }

        // The download, and a whole second copy of each dat that changes.
        private bool HasDiskSpaceForPatch(long downloadBytes)
        {
            var targetDir = !string.IsNullOrWhiteSpace(datsFolder) ? datsFolder : AppContext.BaseDirectory;
            try
            {
                var root = Path.GetPathRoot(Path.GetFullPath(targetDir));
                if (string.IsNullOrEmpty(root))
                    return true;
                var drive = new DriveInfo(root);
                return !drive.IsReady || drive.AvailableFreeSpace >= downloadBytes + datPatchApplier.RewriteBytes(targetDir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return true;
            }
        }
    }
}
