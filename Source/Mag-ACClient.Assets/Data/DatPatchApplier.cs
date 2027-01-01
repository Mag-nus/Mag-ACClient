using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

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

        private const uint LandblockMask = 0xFFFF0000;

        private sealed class StagedDat
        {
            public Dictionary<uint, (byte[] Data, uint Iteration, ushort Version)> Writes { get; } = new Dictionary<uint, (byte[], uint, ushort)>();
            // all of them go before the first write, whatever their iterations; in the cell dat each is the first id of a landblock
            public HashSet<uint> Purges { get; } = new HashSet<uint>();
            // what the server offered, each with its records still to come
            public List<(int Iteration, HashSet<uint> Missing)> Iterations { get; } = new List<(int, HashSet<uint>)>();

            public IEnumerable<int> WholeIterations => Iterations.Where(offered => offered.Missing.Count == 0).Select(offered => offered.Iteration);
            public bool HasChanges => Writes.Count > 0 || Purges.Count > 0 || WholeIterations.Any();
        }

        private readonly Dictionary<(int FileType, int FileId), StagedDat> staged = new Dictionary<(int, int), StagedDat>();
        // the records still to come, each with what is missing of the first iteration that lists it
        private readonly Dictionary<(int FileType, int FileId, uint DataId), HashSet<uint>> expectedDownloads = new Dictionary<(int, int, uint), HashSet<uint>>();
        // the last two are DatManager's dat and the one opened on the copy to replace it, both null where DatManager is left alone
        private readonly List<(string TempPath, string DestPath, DatDatabase Current, DatDatabase Copy)> pendingSwaps = new List<(string, string, DatDatabase, DatDatabase)>();
        private readonly List<string> updatedNames = new List<string>();
        private bool reopenDatManager;
        private bool beginReceived;
        private string copiedDir;
        private int recordsWritten;
        private int recordsPurged;

        public bool HasPendingChanges => staged.Values.Any(dat => dat.HasChanges);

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
                return DatManager.LanguageFileName;
            if (fileType == HighResFileType && fileId == HighResFileId)
                return "client_highres.dat";
            return null;
        }

        /// <summary>
        /// Stages iteration metadata, purge lists, and expected download IDs from DDD_BeginDDD.
        /// retail: CLCache::WorkerExecuteBeginDDDRequest and OnBeginDDDRequestFinished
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
                var missing = new HashSet<uint>(mi.IdsToDownload ?? Array.Empty<uint>());
                bucket.Iterations.Add(((int)mi.Iteration, missing));

                // retail: SerializeIDs, which takes every id to purge from the cell dat for a landblock's, and that takes the landblock's other records along
                if (mi.IdsToPurge != null)
                    foreach (var id in mi.IdsToPurge)
                        bucket.Purges.Add(IsCellDat(mi.FileType, mi.FileId) ? id & LandblockMask : id);

                foreach (var id in missing)
                    expectedDownloads.TryAdd((mi.FileType, mi.FileId, id), missing);
            }
        }

        /// <summary>
        /// Gives up on the records that have not arrived. What did arrive is still written, but a dat is stamped only with the iterations that are in
        /// whole. The server can offer the rest again, which ACE doesn't once the dat has the highest iteration (docs/ACE-ISSUES.md, 54).
        /// </summary>
        public void GiveUpOnMissing() => expectedDownloads.Clear();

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
        /// <param name="version">The dat holds its lower 16 bits, and a record can't be without one.</param>
        public bool StageData(int fileType, int fileId, uint dataId, uint iteration, int version, bool isCompressed, ReadOnlySpan<byte> payload)
        {
            if (ResolveDatFileName(fileType, fileId) == null)
                return false;

            // retail: DiskController::SaveDataEx refuses it, which ends the client
            if ((ushort)version == 0)
                throw new InvalidDataException("it has no version");

            var rawBytes = isCompressed ? DecompressPayload(payload) : payload.ToArray();
            if (rawBytes == null)
                return false;

            var bucket = GetOrCreateBucket(fileType, fileId);
            if (!bucket.Writes.TryGetValue(dataId, out var earlier) || !IsOlder(iteration, earlier.Iteration))
                bucket.Writes[dataId] = (rawBytes, iteration, (ushort)version);

            if (expectedDownloads.Remove((fileType, fileId, dataId), out var missing))
                missing.Remove(dataId);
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
                    if (IsCellDat(fileType, fileId) || !bucket.HasChanges)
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
                        var iterations = existing.ReadFromDat<Iteration>(Iteration.FILE_ID);
                        iterations.Add(bucket.WholeIterations);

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
                                if (bucket.Writes.TryGetValue(objId, out var write) && !IsOlder(write.Iteration, entry.Iteration))
                                    continue;

                                var reader = existing.GetRawReaderForFile(objId);
                                if (reader != null)
                                    writer.Add(entry, reader.Buffer);
                            }

                            foreach (var (objId, (bytes, iteration, version)) in bucket.Writes)
                            {
                                if (objId == Iteration.FILE_ID
                                    || !bucket.Purges.Contains(objId) && existing.AllFiles.TryGetValue(objId, out var kept) && IsOlder(iteration, kept.Iteration))
                                    continue;

                                writer.Add(new DatFile
                                {
                                    BitFlags = (uint)version << 16,
                                    ObjectId = objId,
                                    Date = nowUnix,
                                    Iteration = iteration
                                }, bytes);
                                recordsWritten++;
                            }

                            if (iterations.TotalIterations > 0)
                                writer.Add(new DatFile
                                {
                                    // retail: DiskController::SaveIterationList, whose version 1 LoadIterationList requires, and SaveData, which gives the
                                    // record itself iteration 1
                                    BitFlags = 1 << 16,
                                    ObjectId = Iteration.FILE_ID,
                                    Date = nowUnix,
                                    Iteration = 1
                                }, iterations);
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
            return staged.TryGetValue((CellFileType, CellFileId), out var cell) && cell.HasChanges && File.Exists(cellPath) ? cell : null;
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

            var iterations = new Iteration();
            if (writer.Read(DatWriter.IterationRecordId) is { } stored)
                using (var reader = new BinaryReader(new MemoryStream(stored)))
                    iterations.Unpack(reader);
            iterations.Add(patch.WholeIterations);

            foreach (var landblock in patch.Purges)
            {
                var first = landblock;
                // The iteration record stays until it is replaced below, to avoid a dat without one when the patch is cut short.
                if (landblock == (Iteration.FILE_ID & LandblockMask))
                {
                    recordsPurged += writer.DeleteRange(first, Iteration.FILE_ID - 1);
                    first = Iteration.FILE_ID + 1;
                }
                recordsPurged += writer.DeleteRange(first, landblock | ~LandblockMask);
            }

            foreach (var (objId, (bytes, iteration, version)) in patch.Writes)
                if (objId != Iteration.FILE_ID && writer.Save(objId, bytes, iteration, version) != DatSaveOutcome.RefusedOlderIteration)
                    recordsWritten++;

            if (iterations.TotalIterations > 0)
                writer.SaveIterationRecord(iterations);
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

        // retail: DiskController::SaveDataEx, which leaves a newer record as it is, except for one sent without an iteration
        private static bool IsOlder(uint iteration, uint stored) => iteration != 0 && iteration < stored;

        private static bool IsCellDat(int fileType, int fileId) => fileType == CellFileType && fileId == CellFileId;

        private static bool LooksLikeZlibHeader(byte cmf, byte flg) =>
            (cmf & 0x0F) == 8 && (cmf >> 4) <= 7 && (((cmf << 8) | flg) % 31) == 0;
    }
}
