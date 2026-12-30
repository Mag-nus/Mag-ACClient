using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

using Microsoft.Extensions.Logging;

using ACE.Common.Logging;
using ACE.DatLoader;
using ACE.DatLoader.FileTypes;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// Summary of a completed DDD DAT writeback pass.
    /// </summary>
    public readonly record struct DatPatchApplyResult(
        int FilesUpdated,
        int RecordsWritten,
        int RecordsPurged,
        IReadOnlyList<string> UpdatedDatNames);

    /// <summary>
    /// Buffers incoming DDD_BeginDDD / DDD_DataMessage records and decompresses zlib payloads. Changes the cell dat in place and atomically rewrites
    /// the other updated DAT files via ACE.DatLoader.DatDatabaseWriter: <see cref="WriteCopies"/>, then <see cref="SwapIn"/>, then
    /// <see cref="PatchCellDat()"/>. The first and the last take long and may run on any thread; the second belongs to the thread that reads the dats.
    /// The cell dat comes last so that a dat held by another client is found before any is changed. If its write fails the others stay updated:
    /// each has its own iteration, and the next login brings what is missing.
    /// </summary>
    public sealed class DatPatchApplier
    {
        private static readonly ILogger log = LogManager.GetLogger(typeof(DatPatchApplier));

        public const int PortalFileType = 0;
        public const int PortalFileId = 1;
        public const int CellFileType = 1;
        public const int CellFileId = 2;
        public const int LanguageFileType = 1;
        public const int LanguageFileId = 3;
        public const int HighResFileType = 0x69466948; // "HiFi" little-endian
        public const int HighResFileId = 1;

        private sealed class StagedDat
        {
            public Dictionary<uint, (byte[] Data, uint Iteration)> Writes { get; } = new Dictionary<uint, (byte[], uint)>();
            public HashSet<uint> Purges { get; } = new HashSet<uint>();
            public uint MaxIteration;
        }

        private readonly Dictionary<(int FileType, int FileId), StagedDat> staged = new Dictionary<(int, int), StagedDat>();
        // the records still to come, each with the first iteration that lists it
        private readonly Dictionary<(int FileType, int FileId, uint DataId), uint> expectedDownloads = new Dictionary<(int, int, uint), uint>();
        // the last two are DatManager's dat and the one opened on the copy to replace it, both null where DatManager is left alone
        private readonly List<(string TempPath, string DestPath, DatDatabase Current, DatDatabase Copy)> pendingSwaps = new List<(string, string, DatDatabase, DatDatabase)>();
        private readonly List<string> updatedNames = new List<string>();
        private bool reopenDatManager;
        private bool beginReceived;
        private string copiedDir;
        private int recordsWritten;
        private int recordsPurged;

        public bool HasPendingChanges
        {
            get
            {
                foreach (var s in staged.Values)
                    if (s.Writes.Count > 0 || s.Purges.Count > 0 || s.MaxIteration > 0)
                        return true;
                return false;
            }
        }

        public bool IsBeginDddComplete => beginReceived && expectedDownloads.Count == 0;

        public int RemainingExpectedDownloads => expectedDownloads.Count;

        public void Reset()
        {
            DeleteCopies();
            staged.Clear();
            expectedDownloads.Clear();
            beginReceived = false;
        }

        public static string ResolveDatFileName(int fileType, int fileId)
        {
            if (fileType == PortalFileType && fileId == PortalFileId)
                return "client_portal.dat";
            if (fileType == CellFileType && fileId == CellFileId)
                return "client_cell_1.dat";
            if (fileType == LanguageFileType && fileId == LanguageFileId)
                return "client_local_English.dat";
            if (fileType == HighResFileType && fileId == HighResFileId)
                return "client_highres.dat";
            return null;
        }

        /// <summary>
        /// Stages iteration metadata, purge lists, and expected download IDs from DDD_BeginDDD.
        /// </summary>
        public void StageBeginDDD(IReadOnlyList<(int FileType, int FileId, uint Iteration, IReadOnlyList<uint> IdsToDownload, IReadOnlyList<uint> IdsToPurge)> missingIterations)
        {
            beginReceived = true;
            expectedDownloads.Clear();
            if (missingIterations == null)
                return;

            for (var i = 0; i < missingIterations.Count; i++)
            {
                var mi = missingIterations[i];
                if (ResolveDatFileName(mi.FileType, mi.FileId) == null)
                    continue;

                var bucket = GetOrCreateBucket(mi.FileType, mi.FileId);
                if (mi.Iteration > bucket.MaxIteration)
                    bucket.MaxIteration = mi.Iteration;

                if (mi.IdsToPurge != null)
                    for (var p = 0; p < mi.IdsToPurge.Count; p++)
                        bucket.Purges.Add(mi.IdsToPurge[p]);

                if (mi.IdsToDownload != null)
                    for (var d = 0; d < mi.IdsToDownload.Count; d++)
                    {
                        var key = (mi.FileType, mi.FileId, mi.IdsToDownload[d]);
                        if (!expectedDownloads.TryGetValue(key, out var first) || mi.Iteration < first)
                            expectedDownloads[key] = mi.Iteration;
                    }
            }
        }

        /// <summary>
        /// Gives up on the records that have not arrived. What did arrive is still written, but a dat is stamped only up to the last iteration that
        /// is in whole, so that the server offers the rest again.
        /// </summary>
        public void GiveUpOnMissing()
        {
            foreach (var ((fileType, fileId, _), iteration) in expectedDownloads)
            {
                var bucket = staged[(fileType, fileId)];
                bucket.MaxIteration = Math.Min(bucket.MaxIteration, Math.Max(1, iteration) - 1);
            }
            expectedDownloads.Clear();
        }

        /// <summary>
        /// The bytes <see cref="ApplyToDatsFolder"/> needs on disk beside the download: it writes a whole copy of each dat it rewrites.
        /// </summary>
        public long RewriteBytes(string datDirectory)
        {
            var bytes = 0L;
            foreach (var (fileType, fileId) in staged.Keys)
            {
                var file = new FileInfo(Path.Combine(datDirectory, ResolveDatFileName(fileType, fileId)));
                if (!IsCellDat(fileType, fileId) && file.Exists)
                    bytes += file.Length;
            }
            return bytes;
        }

        /// <summary>
        /// Opens the dats into <see cref="DatManager"/> as the client reads them.
        /// </summary>
        public static void OpenDats(string datDirectory, bool keepOpen = true)
        {
            DatManager.Initialize(datDirectory, keepOpen);
            DatManager.CellDat?.ReleaseDirectoryTree();
            DatManager.PortalDat?.ReleaseDirectoryTree();
            DatManager.HighResDat?.ReleaseDirectoryTree();
            DatManager.LanguageDat?.ReleaseDirectoryTree();
        }

        /// <summary>
        /// Stages one DDD_DataMessage payload, decompressing it when IsCompressed is set.
        /// </summary>
        public bool StageData(int fileType, int fileId, uint dataId, uint iteration, bool isCompressed, ReadOnlySpan<byte> payload)
        {
            if (ResolveDatFileName(fileType, fileId) == null)
                return false;

            var rawBytes = isCompressed ? DecompressPayload(payload) : payload.ToArray();
            if (rawBytes == null)
                return false;

            var bucket = GetOrCreateBucket(fileType, fileId);
            bucket.Writes[dataId] = (rawBytes, iteration);
            bucket.Purges.Remove(dataId);
            if (iteration > bucket.MaxIteration)
                bucket.MaxIteration = iteration;

            expectedDownloads.Remove((fileType, fileId, dataId));
            return true;
        }

        /// <summary>
        /// Decompresses a DDD_DataMessage zlib payload (4-byte LE uncompressed length prefix + zlib stream, with raw zlib fallback).
        /// </summary>
        public static byte[] DecompressPayload(ReadOnlySpan<byte> payload)
        {
            if (payload.Length == 0)
                return Array.Empty<byte>();

            var offset = 0;
            if (payload.Length >= 6 && LooksLikeZlibHeader(payload[4], payload[5]))
                offset = 4;

            try
            {
                using var input = new MemoryStream(payload.Slice(offset).ToArray(), writable: false);
                using var zlib = new ZLibStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream();
                zlib.CopyTo(output);
                return output.ToArray();
            }
            catch (InvalidDataException) when (offset == 4 && LooksLikeZlibHeader(payload[0], payload[1]))
            {
                using var input = new MemoryStream(payload.ToArray(), writable: false);
                using var zlib = new ZLibStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream();
                zlib.CopyTo(output);
                return output.ToArray();
            }
        }

        /// <summary>
        /// Builds a valid compressed DDD_DataMessage payload (4-byte LE uncompressed length + zlib stream).
        /// </summary>
        public static byte[] CompressPayload(ReadOnlySpan<byte> raw)
        {
            using var output = new MemoryStream();
            Span<byte> lenBuf = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(lenBuf, (uint)raw.Length);
            output.Write(lenBuf);
            using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
                zlib.Write(raw);
            return output.ToArray();
        }

        /// <summary>
        /// Writes all staged updates and purges: the cell dat in place, the others to temporary files that are then swapped in. Optionally reloads
        /// DatManager.
        /// </summary>
        public DatPatchApplyResult ApplyToDatsFolder(string datDirectory, bool reopenDatManager = true)
        {
            WriteCopies(datDirectory, reopenDatManager);
            SwapIn();
            return PatchCellDat();
        }

        /// <summary>
        /// Writes the new copy of each dat that is rewritten and opens it, leaving the dats themselves and DatManager as they are.
        /// Nothing may be staged from here until <see cref="PatchCellDat()"/> is through.
        /// </summary>
        public void WriteCopies(string datDirectory, bool reopenDatManager = true)
        {
            DeleteCopies();
            this.reopenDatManager = reopenDatManager;
            updatedNames.Clear();
            recordsWritten = 0;
            recordsPurged = 0;
            if (string.IsNullOrWhiteSpace(datDirectory) || !HasPendingChanges)
                return;

            var datDir = Path.GetFullPath(datDirectory);
            var nowUnix = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var written = false;

            try
            {
                foreach (var ((fileType, fileId), bucket) in staged)
                {
                    // too big to rewrite, so it is changed in place below
                    if (IsCellDat(fileType, fileId) || bucket.Writes.Count == 0 && bucket.Purges.Count == 0 && bucket.MaxIteration == 0)
                        continue;

                    var fileName = ResolveDatFileName(fileType, fileId);
                    if (fileName == null)
                        continue;

                    var datPath = Path.Combine(datDir, fileName);
                    if (!File.Exists(datPath))
                        continue;

                    var tempPath = $"{datPath}.{System.Environment.ProcessId}.patch.tmp";
                    pendingSwaps.Add((tempPath, datPath, null, null));
                    var existing = new DatDatabase(datPath, keepOpen: true);
                    try
                    {
                        var nextIteration = Math.Max(existing.Iteration, (int)bucket.MaxIteration);

                        using (var writer = new DatDatabaseWriter(tempPath, existing.Header))
                        {
                            foreach (var (objId, entry) in existing.AllFiles)
                            {
                                if (objId == Iteration.FILE_ID)
                                    continue;
                                if (bucket.Purges.Contains(objId))
                                {
                                    recordsPurged++;
                                    continue;
                                }
                                if (bucket.Writes.ContainsKey(objId))
                                    continue;

                                var reader = existing.GetReaderForFile(objId);
                                if (reader != null)
                                    writer.Add(entry, reader.Buffer);
                            }

                            foreach (var (objId, (bytes, iter)) in bucket.Writes)
                            {
                                if (objId == Iteration.FILE_ID)
                                    continue;

                                var bitFlags = existing.AllFiles.TryGetValue(objId, out var prev) ? prev.BitFlags : 0u;
                                writer.Add(new DatFile
                                {
                                    BitFlags = bitFlags,
                                    ObjectId = objId,
                                    Date = nowUnix,
                                    Iteration = iter > 0 ? iter : (uint)Math.Max(1, nextIteration)
                                }, bytes);
                                recordsWritten++;
                            }

                            if (nextIteration > 0)
                            {
                                var iterRecord = new Iteration
                                {
                                    TotalIterations = nextIteration,
                                    Ints = new Dictionary<int, int> { [1] = -nextIteration }
                                };
                                writer.Add(new DatFile
                                {
                                    BitFlags = 0,
                                    ObjectId = Iteration.FILE_ID,
                                    Date = nowUnix,
                                    // retail: DiskController::SaveData, which gives the record itself iteration 1
                                    Iteration = 1
                                }, iterRecord);
                            }
                        }
                    }
                    finally
                    {
                        existing.Close();
                    }

                    if (reopenDatManager)
                    {
                        DatDatabase current = (fileType, fileId) switch
                        {
                            (PortalFileType, PortalFileId) => DatManager.PortalDat,
                            (LanguageFileType, LanguageFileId) => DatManager.LanguageDat,
                            _ => DatManager.HighResDat
                        };
                        var copy = (fileType, fileId) switch
                        {
                            (PortalFileType, PortalFileId) => new PortalDatDatabase(tempPath),
                            (LanguageFileType, LanguageFileId) => new LanguageDatDatabase(tempPath),
                            _ => new DatDatabase(tempPath)
                        };
                        copy.ReleaseDirectoryTree();
                        pendingSwaps[^1] = (tempPath, datPath, current, copy);
                    }
                }

                copiedDir = datDir;
                written = true;
            }
            finally
            {
                if (!written)
                    DeleteCopies();
            }
        }

        /// <summary>
        /// Swaps in what <see cref="WriteCopies"/> wrote. A cell dat that is to be patched is gone from DatManager until <see cref="PatchCellDat()"/> is through.
        /// </summary>
        public void SwapIn()
        {
            if (copiedDir == null)
                return;

            var patchesCellDat = FindCellPatch(out var cellPath) != null;
            var swapped = false;
            try
            {
                if (reopenDatManager)
                {
                    foreach (var swap in pendingSwaps)
                        swap.Current?.Close();
                    if (patchesCellDat)
                        DatManager.RemoveCellDat();
                }

                // Another client with one of them open stops the patch before any dat is changed.
                foreach (var swap in pendingSwaps)
                    CheckNotInUse(swap.DestPath);
                if (patchesCellDat)
                    CheckNotInUse(cellPath);

                foreach (var (tempPath, destPath, _, copy) in pendingSwaps)
                {
                    if (copy == null)
                        File.Move(tempPath, destPath, overwrite: true);
                    else
                    {
                        copy.MoveTo(destPath);
                        DatManager.Replace(copy);
                    }
                    updatedNames.Add(Path.GetFileName(destPath));
                }

                swapped = true;
                pendingSwaps.Clear();
            }
            finally
            {
                if (!swapped)
                {
                    if (reopenDatManager)
                    {
                        DatManager.CloseAll();
                        OpenDats(copiedDir);
                    }
                    DeleteCopies();
                }
            }
        }

        /// <summary>
        /// Changes the cell dat in place and opens it again, which ends the patch. To follow <see cref="SwapIn"/>.
        /// </summary>
        public DatPatchApplyResult PatchCellDat()
        {
            if (copiedDir == null)
                return new DatPatchApplyResult(0, 0, 0, Array.Empty<string>());

            var cell = FindCellPatch(out var cellPath);
            if (cell != null)
            {
                try
                {
                    // another client may have opened it since SwapIn looked
                    CheckNotInUse(cellPath);
                    WriteCellRecords(cellPath, cell);
                    updatedNames.Add(Path.GetFileName(cellPath));
                }
                catch
                {
                    try
                    {
                        ReopenCellDat(cellPath);
                    }
                    catch (Exception ex)
                    {
                        log.LogError(ex, "{DatFile} could not be opened again after its patch failed", cellPath);
                    }
                    throw;
                }
                ReopenCellDat(cellPath);
            }

            var result = new DatPatchApplyResult(updatedNames.Count, recordsWritten, recordsPurged, updatedNames.ToArray());
            Reset();
            return result;
        }

        private void ReopenCellDat(string cellPath)
        {
            if (!reopenDatManager)
                return;

            DatManager.RecoverInterruptedWrite(cellPath);
            var cellDat = new CellDatDatabase(cellPath, keepOpen: true);
            cellDat.ReleaseDirectoryTree();
            DatManager.Replace(cellDat);
        }

        private StagedDat FindCellPatch(out string cellPath)
        {
            cellPath = Path.Combine(copiedDir, ResolveDatFileName(CellFileType, CellFileId));
            return staged.TryGetValue((CellFileType, CellFileId), out var cell) && File.Exists(cellPath) ? cell : null;
        }

        private void DeleteCopies()
        {
            foreach (var swap in pendingSwaps)
            {
                try
                {
                    File.Delete(swap.TempPath);
                }
                catch (IOException)
                {
                }
            }
            pendingSwaps.Clear();
            copiedDir = null;
        }

        private static void CheckNotInUse(string datPath) =>
            new FileStream(datPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose();

        private void WriteCellRecords(string datPath, StagedDat patch)
        {
            using var writer = new DatWriter(datPath);

            var iterations = writer.Read(DatWriter.IterationRecordId);
            var nextIteration = Math.Max(iterations == null ? 0 : BinaryPrimitives.ReadUInt32LittleEndian(iterations), patch.MaxIteration);

            foreach (var objId in patch.Purges)
                if (objId != Iteration.FILE_ID && writer.Delete(objId))
                    recordsPurged++;

            foreach (var (objId, (bytes, iteration)) in patch.Writes)
            {
                if (objId == Iteration.FILE_ID)
                    continue;

                writer.Save(objId, bytes, iteration > 0 ? iteration : Math.Max(1, nextIteration));
                recordsWritten++;
            }

            if (nextIteration > 0)
                writer.SaveIterationRecord(nextIteration);
        }

        private StagedDat GetOrCreateBucket(int fileType, int fileId)
        {
            var key = (fileType, fileId);
            if (!staged.TryGetValue(key, out var bucket))
            {
                bucket = new StagedDat();
                staged[key] = bucket;
            }
            return bucket;
        }

        private static bool IsCellDat(int fileType, int fileId) => fileType == CellFileType && fileId == CellFileId;

        private static bool LooksLikeZlibHeader(byte cmf, byte flg) =>
            (cmf & 0x0F) == 8 && (cmf >> 4) <= 7 && (((cmf << 8) | flg) % 31) == 0;
    }
}
