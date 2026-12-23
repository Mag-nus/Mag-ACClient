using System;
using System.IO;
using System.Collections.Generic;

using Microsoft.Extensions.Logging;

using ACE.DatLoader;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Assets;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Render;
using Mag_ACClient.UI;

namespace Mag_ACClient
{
    public sealed partial class LiveSessionController
    {
        private const double DataCheckGraceSeconds = 5.0;

        private readonly DatPatchApplier datPatchApplier = new DatPatchApplier();
        private long dddTotalBytes;
        private long dddReceivedBytes;
        private long dddStartTicks;
        private long dddLastDiskCheckTicks;
        private bool dataPatchStarted;
        private bool dataCheckDone;
        private double? characterListedSeconds;

        private void ResetDataPatch()
        {
            datPatchApplier.Reset();
            dddTotalBytes = 0;
            dddReceivedBytes = 0;
            dataPatchStarted = false;
            dataCheckDone = false;
            characterListedSeconds = null;
        }

        // The server ends every login's data check with DDD_EndDDD. One that doesn't, and starts no patch either, is given a few seconds.
        private bool IsDataCheckDone(GameWindowContext ctx)
        {
            characterListedSeconds ??= ctx.ElapsedSeconds;
            return dataCheckDone || !dataPatchStarted && ctx.ElapsedSeconds - characterListedSeconds > DataCheckGraceSeconds;
        }

        private void BeginDataPatch(GameWindowContext ctx, ArrivedMessage msg)
        {
            ResetDataPatch();
            dataPatchStarted = true;
            dddStartTicks = Environment.TickCount64;
            dddLastDiskCheckTicks = dddStartTicks;
            if (!msg.TryRead(out GameMessageDDDBeginDDD beginDdd))
            {
                FailDataPatch(ctx, "the list of updates could not be read");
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
                FailDataPatch(ctx, "not enough disk space");
                return;
            }

            pregame?.SetConnectProgress(1f);
            pregame?.SetPatchState(DataPatchPhase.Patching, 0, dddTotalBytes);
            // A patch that only purges has nothing to wait for.
            if (datPatchApplier.IsBeginDddComplete)
                FinishDataPatch(ctx);
        }

        private void StageDataPatchRecord(GameWindowContext ctx, ArrivedMessage msg)
        {
            dddReceivedBytes += Math.Max(0, msg.Data.Length - 4);
            var nowTicks = Environment.TickCount64;
            var remainingBytes = Math.Max(0L, dddTotalBytes - dddReceivedBytes);
            if (remainingBytes > 0 && nowTicks - dddLastDiskCheckTicks >= 60_000)
            {
                dddLastDiskCheckTicks = nowTicks;
                if (!HasDiskSpaceForPatch(remainingBytes))
                {
                    FailDataPatch(ctx, "not enough disk space");
                    return;
                }
            }

            if (!msg.TryRead(out GameMessageDDDDataMessage record))
                return;

            try
            {
                datPatchApplier.StageData(record.FileType, record.FileId, record.DataId, record.Iteration, record.IsCompressed, record.Data.Span);
            }
            catch (InvalidDataException ex)
            {
                FailDataPatch(ctx, $"record 0x{record.DataId:X8} is damaged ({ex.Message})");
                return;
            }

            var elapsedSec = Math.Max(0.001, (nowTicks - dddStartTicks) / 1000.0);
            pregame?.SetConnectProgress(1f);
            pregame?.SetPatchState(DataPatchPhase.Progress, dddReceivedBytes, Math.Max(dddTotalBytes, dddReceivedBytes), bytesPerSecond: dddReceivedBytes / elapsedSec);
            if (datPatchApplier.IsBeginDddComplete)
                FinishDataPatch(ctx);
        }

        // Every record is in: writes them and tells the server, which answers with DDD_EndDDD.
        private void FinishDataPatch(GameWindowContext ctx)
        {
            if (ApplyDataPatch(ctx))
                client.Session.Send(new GameMessageDDDEndDDD());
        }

        private void EndDataPatch(GameWindowContext ctx)
        {
            if (datPatchApplier.HasPendingChanges)
            {
                // Writing a part of a patch would stamp the dat as complete, and the server would never offer the rest again.
                if (!datPatchApplier.IsBeginDddComplete)
                {
                    FailDataPatch(ctx, $"{datPatchApplier.RemainingExpectedDownloads} records never arrived");
                    return;
                }

                if (!ApplyDataPatch(ctx))
                    return;
            }

            dataCheckDone = true;
            pregame?.SetConnectProgress(1f);
            pregame?.SetPatchState(DataPatchPhase.Done);
        }

        private bool ApplyDataPatch(GameWindowContext ctx)
        {
            try
            {
                var result = datPatchApplier.ApplyToDatsFolder(options.DatsFolder);
                if (result.FilesUpdated > 0)
                {
                    clientPhysics?.Reload(DatManager.PortalDat, DatManager.CellDat);
                    log.LogInformation("Patched {Dats}: {Written} records written, {Purged} purged", string.Join(", ", result.UpdatedDatNames), result.RecordsWritten, result.RecordsPurged);
                }
                return true;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "The dat patch could not be written");
                FailDataPatch(ctx, ex.Message);
                return false;
            }
        }

        private void FailDataPatch(GameWindowContext ctx, string reason)
        {
            log.LogError("The dat patch failed: {Reason}", reason);
            ShowDisconnected(ctx, $"The game data could not be updated: {reason}");
        }

        // The download, and a whole second copy of each dat that changes.
        private bool HasDiskSpaceForPatch(long downloadBytes)
        {
            var targetDir = !string.IsNullOrWhiteSpace(options.DatsFolder) ? options.DatsFolder : AppContext.BaseDirectory;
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
