using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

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
    /// Buffers incoming DDD_BeginDDD / DDD_DataMessage records, decompresses zlib payloads,
    /// and atomically rewrites updated DAT files via ACE.DatLoader.DatDatabaseWriter.
    /// </summary>
    public sealed class DatPatchApplier
    {
        public const int PortalFileType = 0;
        public const int PortalFileId = 1;
        public const int CellFileType = 1;
        public const int CellFileId = 2;
        public const int LanguageFileType = 1;
        public const int LanguageFileId = 3;
        public const int HighResFileType = 0x69466948; // "HiFi" little-endian
        public const int HighResFileId = 1;

        private const uint DatFileTypeLandBlock = 0x01u;
        private const uint DatFileTypeLandBlockInfo = 0x02u;
        private const uint DatFileTypeEnvCell = 0x03u;

        private sealed class StagedDat
        {
            public Dictionary<uint, (byte[] Data, uint Iteration)> Writes { get; } = new Dictionary<uint, (byte[], uint)>();
            public HashSet<uint> Purges { get; } = new HashSet<uint>();
            public uint MaxIteration;
        }

        private readonly Dictionary<(int FileType, int FileId), StagedDat> staged = new Dictionary<(int, int), StagedDat>();
        private readonly HashSet<(int FileType, int FileId, uint DataId)> expectedDownloads = new HashSet<(int, int, uint)>();
        private readonly List<(uint ResourceType, uint DataId)> cellPullRequests = new List<(uint, uint)>();
        private bool beginReceived;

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
            staged.Clear();
            expectedDownloads.Clear();
            cellPullRequests.Clear();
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

        public static uint ResolveCellResourceType(uint dataId)
        {
            var low = dataId & 0xFFFFu;
            if (low == 0xFFFFu)
                return DatFileTypeLandBlock;
            if (low == 0xFFFEu)
                return DatFileTypeLandBlockInfo;
            return DatFileTypeEnvCell;
        }

        /// <summary>
        /// Stages iteration metadata, purge lists, and expected download IDs from DDD_BeginDDD.
        /// </summary>
        public void StageBeginDDD(IReadOnlyList<(int FileType, int FileId, uint Iteration, IReadOnlyList<uint> IdsToDownload, IReadOnlyList<uint> IdsToPurge)> missingIterations)
        {
            beginReceived = true;
            expectedDownloads.Clear();
            cellPullRequests.Clear();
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
                {
                    var isCell = mi.FileType == CellFileType && mi.FileId == CellFileId;
                    for (var d = 0; d < mi.IdsToDownload.Count; d++)
                    {
                        var id = mi.IdsToDownload[d];
                        if (isCell)
                            cellPullRequests.Add((ResolveCellResourceType(id), id));
                        else
                            expectedDownloads.Add((mi.FileType, mi.FileId, id));
                    }
                }
            }
        }

        public IReadOnlyList<(uint ResourceType, uint DataId)> TakeCellPullRequests()
        {
            if (cellPullRequests.Count == 0)
                return Array.Empty<(uint, uint)>();

            var copy = cellPullRequests.ToArray();
            cellPullRequests.Clear();
            return copy;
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
        /// Writes all staged updates and purges to temporary DAT files, atomically swaps them in place, and optionally reloads DatManager.
        /// </summary>
        public DatPatchApplyResult ApplyToDatsFolder(string datDirectory, bool reopenDatManager = true, bool keepOpen = true)
        {
            if (string.IsNullOrWhiteSpace(datDirectory) || !HasPendingChanges)
                return new DatPatchApplyResult(0, 0, 0, Array.Empty<string>());

            var datDir = Path.GetFullPath(datDirectory);
            var pendingSwaps = new List<(string TempPath, string DestPath, string FileName)>();
            var recordsWritten = 0;
            var recordsPurged = 0;
            var nowUnix = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            try
            {
                foreach (var ((fileType, fileId), bucket) in staged)
                {
                    if (bucket.Writes.Count == 0 && bucket.Purges.Count == 0 && bucket.MaxIteration == 0)
                        continue;

                    var fileName = ResolveDatFileName(fileType, fileId);
                    if (fileName == null)
                        continue;

                    var datPath = Path.Combine(datDir, fileName);
                    if (!File.Exists(datPath))
                        continue;

                    var tempPath = datPath + ".patch.tmp";
                    var existing = new DatDatabase(datPath, keepOpen: false);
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
                                Iteration = (uint)nextIteration
                            }, iterRecord);
                        }
                    }

                    pendingSwaps.Add((tempPath, datPath, fileName));
                }

                if (pendingSwaps.Count == 0)
                {
                    Reset();
                    return new DatPatchApplyResult(0, 0, 0, Array.Empty<string>());
                }

                if (reopenDatManager)
                    DatManager.CloseAll();

                var updatedNames = new List<string>(pendingSwaps.Count);
                for (var i = 0; i < pendingSwaps.Count; i++)
                {
                    var (tempPath, destPath, fileName) = pendingSwaps[i];
                    File.Move(tempPath, destPath, overwrite: true);
                    updatedNames.Add(fileName);
                }

                if (reopenDatManager)
                    DatManager.Initialize(datDir, keepOpen);

                Reset();
                return new DatPatchApplyResult(updatedNames.Count, recordsWritten, recordsPurged, updatedNames);
            }
            catch
            {
                for (var i = 0; i < pendingSwaps.Count; i++)
                {
                    try
                    {
                        if (File.Exists(pendingSwaps[i].TempPath))
                            File.Delete(pendingSwaps[i].TempPath);
                    }
                    catch (IOException)
                    {
                    }
                }
                throw;
            }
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

        private static bool LooksLikeZlibHeader(byte cmf, byte flg) =>
            (cmf & 0x0F) == 8 && (cmf >> 4) <= 7 && (((cmf << 8) | flg) % 31) == 0;
    }
}
