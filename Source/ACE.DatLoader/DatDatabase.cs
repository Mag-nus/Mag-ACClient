using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;

using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;

using ACE.Common.Logging;
using ACE.DatLoader.FileTypes;

namespace ACE.DatLoader
{
    public class DatDatabase
    {
        private static readonly ILogger log = LogManager.GetLogger(typeof(DatDatabase));

        private const uint DAT_HEADER_OFFSET = 0x140;

        public string FilePath { get; private set; }

        public int Iteration { get { return GetTotalIterations(); } }

        /// <summary>
        /// The file that is kept open. Any number of threads read from it at a time.
        /// </summary>
        private SafeFileHandle handle;

        /// <summary>
        /// Records that arrived after the dat was opened. <see cref="AllFiles"/> is read by several threads and never changes.
        /// </summary>
        private readonly ConcurrentDictionary<uint, byte[]> downloaded = new ConcurrentDictionary<uint, byte[]>();

        private int recordChanges;

        /// <summary>
        /// Moves when records arrive or are given up, so that what was left out for want of them can be looked at again.
        /// </summary>
        public int RecordChanges => Volatile.Read(ref recordChanges);

        public void RecordsGivenUp() => Interlocked.Increment(ref recordChanges);

        public DatDatabaseHeader Header { get; } = new DatDatabaseHeader();

        public DatDirectory RootDirectory { get; private set; }

        public Dictionary<uint, DatFile> AllFiles { get; } = new Dictionary<uint, DatFile>();

        public ConcurrentDictionary<uint, FileType> FileCache { get; } = new ConcurrentDictionary<uint, FileType>();

        public DatDatabase(string filePath, bool keepOpen = false)
        {
            if (!File.Exists(filePath))
                throw new FileNotFoundException(filePath);

            FilePath = filePath;

            using (var stream = OpenForDirectory(filePath))
            {
                stream.Seek(DAT_HEADER_OFFSET, SeekOrigin.Begin);
                using (var reader = new BinaryReader(stream, System.Text.Encoding.Default, true))
                    Header.Unpack(reader);

                RootDirectory = new DatDirectory(Header.BTree, Header.BlockSize);
                RootDirectory.Read(stream);
            }

            if (keepOpen)
                handle = OpenShared(filePath);

            RootDirectory.AddFilesToList(AllFiles);
        }

        // Not shared with writers, to avoid reading the directory while one is changing it. A writer holds the file for a frame's records at most.
        private static FileStream OpenForDirectory(string filePath)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                }
                catch (IOException) when (attempt < 20)
                {
                    Thread.Sleep(50);
                }
            }
        }

        public void Close()
        {
            handle?.Dispose();
            handle = null;
        }

        /// <summary>
        /// Moves the file over another one, which nothing may have open, and keeps it open there.
        /// </summary>
        public void MoveTo(string filePath)
        {
            Close();
            File.Move(FilePath, filePath, overwrite: true);
            FilePath = filePath;
            handle = OpenShared(filePath);
        }

        // Shared with writers, to let records be added while the dat is in use.
        private static SafeFileHandle OpenShared(string filePath) => File.OpenHandle(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

        public bool Contains(uint fileId) => AllFiles.ContainsKey(fileId) || downloaded.ContainsKey(fileId);

        /// <summary>
        /// Takes a record that arrived after the dat was opened. It is read from memory from here on.
        /// </summary>
        public void AddRecord(uint fileId, byte[] data)
        {
            downloaded[fileId] = data;
            FileCache.TryRemove(fileId, out _);
            Interlocked.Increment(ref recordChanges);
        }

        /// <summary>
        /// Releases the parsed B-tree directory node graph after <see cref="AllFiles"/> has been populated.
        /// </summary>
        public void ReleaseDirectoryTree()
        {
            RootDirectory = null;
        }

        /// <summary>
        /// Clears the in-memory parsed record cache when it exceeds <paramref name="maxEntries"/> (or unconditionally when 0).
        /// </summary>
        public int TrimFileCache(int maxEntries = 0)
        {
            var count = FileCache.Count;
            if (count <= maxEntries)
                return 0;

            FileCache.Clear();
            return count;
        }

        /// <summary>
        /// This will try to find the object for the given fileId in local cache. If the object was not found, it will be read from the dat and cached.<para />
        /// This function is thread safe.
        /// </summary>
        public T ReadFromDat<T>(uint fileId) where T : FileType, new()
        {
            // Check the FileCache so we don't need to hit the FileSystem repeatedly
            if (FileCache.TryGetValue(fileId, out FileType result))
                return (T)result;

            // 0 is no file: an empty object cached under it would go to the next reader of 0, whatever its type
            if (fileId == 0)
                return new T();

            var datReader = GetReaderForFile(fileId);

            var obj = new T();

            if (datReader != null)
            {
                using (var memoryStream = new MemoryStream(datReader.Buffer))
                using (var reader = new BinaryReader(memoryStream))
                    obj.Unpack(reader);
            }

            // Store this object in the FileCache
            obj = (T)FileCache.GetOrAdd(fileId, obj);

            // AddRecord can have run while the dat came up empty
            if (datReader == null && downloaded.ContainsKey(fileId))
            {
                FileCache.TryRemove(fileId, out _);
                return ReadFromDat<T>(fileId);
            }

            return obj;
        }

        /// <summary>
        /// Reads and unpacks a file from the dat without inserting it into <see cref="FileCache"/> (returns an already-cached entry if present).
        /// Use for large one-shot payloads such as textures that callers cache in decoded or GPU form.
        /// </summary>
        public T ReadFromDatUncached<T>(uint fileId) where T : FileType, new()
        {
            if (FileCache.TryGetValue(fileId, out FileType result))
                return (T)result;

            var datReader = GetReaderForFile(fileId);
            var obj = new T();
            if (datReader != null)
            {
                using (var memoryStream = new MemoryStream(datReader.Buffer))
                using (var reader = new BinaryReader(memoryStream))
                    obj.Unpack(reader);
            }
            return obj;
        }

        /// <summary>
        /// A file's record as the dat holds it, which may be compressed: for copying it to another dat along with its BitFlags.
        /// </summary>
        public DatReader GetRawReaderForFile(uint fileId)
        {
            if (downloaded.TryGetValue(fileId, out var data))
                return new DatReader(data);

            if (!AllFiles.TryGetValue(fileId, out var file))
                return null;

            return handle != null
                ? new DatReader(handle, file.FileOffset, file.FileSize, Header.BlockSize)
                : new DatReader(FilePath, file.FileOffset, file.FileSize, Header.BlockSize);
        }

        /// <summary>
        /// The data of a compressed record, which is its length and then its zlib stream. A stream that holds less leaves the rest zero.
        /// Null when it holds more, or is not one.
        /// retail: DiskController::Decompress
        /// </summary>
        private static byte[] Decompress(byte[] record)
        {
            if (record.Length <= 4)
                return null;

            var length = BitConverter.ToInt32(record, 0);
            if (length < 0)
                return null;

            try
            {
                using var zlib = new ZLibStream(new MemoryStream(record, 4, record.Length - 4), CompressionMode.Decompress);
                var data = new byte[length];
                zlib.ReadAtLeast(data, length, false);

                // more than the record says it holds
                return zlib.ReadByte() < 0 ? data : null;
            }
            catch (InvalidDataException)
            {
                return null;
            }
        }

        public DatReader GetReaderForFile(uint fileId)
        {
            var reader = GetRawReaderForFile(fileId);
            if (reader != null)
            {
                if (downloaded.ContainsKey(fileId) || (AllFiles[fileId].BitFlags & 1) == 0)
                    return reader;

                var data = Decompress(reader.Buffer);
                if (data != null)
                    return new DatReader(data);

                log.LogWarning("File {FileId:X8} in {Name} could not be decompressed", fileId, Enum.GetName(typeof(DatDatabaseType), Header.DataSet));
                return null;
            }

            if ((fileId & 0xFFFF) == 0xFFFE) // These are LandBlockInfo objects. Not every landblock has extra info (buildings, etc..)
            {
                //log.DebugFormat("Unable to find object_id {0:X8} in {1}", fileId, Enum.GetName(typeof(DatDatabaseType), Header.DataSet));
            }
            else
                log.LogInformation("Unable to find object_id {FileId:X8} in {Name}", fileId, Enum.GetName(typeof(DatDatabaseType), Header.DataSet));

            return null;
        }

        public void ExtractCategorizedPortalContents(string path)
        {
            foreach (KeyValuePair<uint, DatFile> entry in AllFiles)
            {
                string thisFolder;

                if (entry.Value.GetFileType(DatDatabaseType.Portal) != null)
                    thisFolder = Path.Combine(path, entry.Value.GetFileType(DatDatabaseType.Portal).ToString());
                else
                    thisFolder = Path.Combine(path, "UnknownType");

                if (!Directory.Exists(thisFolder))
                    Directory.CreateDirectory(thisFolder);

                string hex = entry.Value.ObjectId.ToString("X8");
                string thisFile = Path.Combine(thisFolder, hex + ".bin");

                // Use the DatReader to get the file data
                DatReader dr = GetReaderForFile(entry.Value.ObjectId) ?? GetRawReaderForFile(entry.Value.ObjectId);

                File.WriteAllBytes(thisFile, dr.Buffer);
            }
        }

        /// <summary>
        /// Gets the latest iteration from the dat file (basically, it functions like internal versioning system)
        ///
        /// Per InterrogationResponse generate by the client:
        /// PORTAL.DAT is 2072
        /// client_English.dat (idDatFile.Type = 1, idDatFile.Id = 3) = 994
        /// Cell.dat is 982
        ///
        /// For final end-of-retail dat files, this returns:
        /// Cell: 982
        /// portal: 2072
        /// highres: 497
        /// Language: 994
        /// </summary>
        /// <returns>The iteration from the dat file, or 0 if there was an error</returns>
        private int GetTotalIterations()
        {
            var iteration = ReadFromDat<Iteration>(FileTypes.Iteration.FILE_ID);
            if (iteration.TotalIterations > 0)
            {
                if (iteration.Ints.Count > 1)
                    log.LogError("{FilePath} contains an incomplete dat file!", FilePath);
                return iteration.TotalIterations;
            }
            else
            {
                log.LogError("Unable to read iteration from {FilePath}", FilePath);
                return 0;
            }
        }
    }
}
