using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging;

using ACE.Common.Logging;
using ACE.DatLoader.FileTypes;

namespace ACE.DatLoader
{
    public static class DatManager
    {
        private static readonly ILogger log = LogManager.GetLogger(typeof(DatManager));

        private static string datFile;

        private static int count;

        // End of retail Iteration versions.
        private static int ITERATION_CELL = 982;
        private static int ITERATION_PORTAL = 2072;
        private static int ITERATION_HIRES = 497;
        private static int ITERATION_LANGUAGE = 994;
        public static CellDatDatabase CellDat { get; private set; }

        public static PortalDatDatabase PortalDat { get; private set; }
        public static DatDatabase HighResDat { get; private set; }
        public static LanguageDatDatabase LanguageDat { get; private set; }

        // retail: DBObj::GetByEnum(0xC, 1)
        private const uint LanguageEnum = 0xC;
        private const uint EnumMapperGroup = 1;

        /// <summary>
        /// The language the client is set to, by the name the dats give it, or null for English. To be set before <see cref="Initialize"/>.
        /// retail: the -language command line option
        /// </summary>
        public static string Language { get; set; }

        /// <summary>
        /// The id of the language whose dat is opened, which the server is told.
        /// </summary>
        public static uint LanguageId { get; private set; } = 1;

        public static string LanguageFileName { get; private set; } = "client_local_English.dat";

        public static void CloseAll()
        {
            CellDat?.Close();
            PortalDat?.Close();
            HighResDat?.Close();
            LanguageDat?.Close();
        }

        /// <summary>
        /// Takes the cell dat away while its file is written, so that nothing is read from it by an outdated directory.
        /// </summary>
        public static void RemoveCellDat()
        {
            CellDat?.Close();
            CellDat = null;
        }

        /// <summary>
        /// Puts a dat that was opened apart in the place of the one of its kind, which is closed.
        /// </summary>
        public static void Replace(DatDatabase dat)
        {
            switch (dat)
            {
                case CellDatDatabase cellDat:
                    CellDat?.Close();
                    CellDat = cellDat;
                    break;
                case PortalDatDatabase portalDat:
                    portalDat.SkillTable.AddRetiredSkills();
                    PortalDat?.Close();
                    PortalDat = portalDat;
                    break;
                case LanguageDatDatabase languageDat:
                    LanguageDat?.Close();
                    LanguageDat = languageDat;
                    break;
                default:
                    HighResDat?.Close();
                    HighResDat = dat;
                    break;
            }

            log.LogInformation("Replaced {DatFile}, containing {Count} records, iteration {Iteration}", dat.FilePath, dat.AllFiles.Count, dat.Iteration);
        }

        // Records are added to a dat in place, and a write that was cut short is finished from the journal when a writer opens it.
        public static void RecoverInterruptedWrite(string datPath)
        {
            try
            {
                if (File.Exists(datPath) && DatWriter.HasPendingTransaction(datPath))
                    new DatWriter(datPath).Dispose();
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                // Another process may be writing it now.
                log.LogWarning("{DatFile} has a write pending in its journal that could not be finished: {Message}", datPath, ex.Message);
            }
        }

        private static Dictionary<uint, string> ReadLanguageNames()
        {
            var names = new Dictionary<uint, string>();
            // The enum's own table is empty; the names are in the one it is based on.
            for (var id = PortalDat?.GetDidByEnum(LanguageEnum, EnumMapperGroup) ?? 0; id != 0 && PortalDat.AllFiles.ContainsKey(id); )
            {
                var mapper = PortalDat.ReadFromDat<EnumMapper>(id);
                foreach (var entry in mapper.IdToStringMap)
                    names.TryAdd(entry.Key, entry.Value);
                id = mapper.BaseEnumMap;
            }
            return names;
        }

        // A name that the dats don't list means English. retail: Client::GetLanguage, CLCache::SetLanguageInternal
        internal static (uint Id, string Name) ResolveLanguage(IReadOnlyDictionary<uint, string> names, string language)
        {
            const uint english = 1;
            var id = names.FirstOrDefault(entry => string.Equals(entry.Value, language, StringComparison.OrdinalIgnoreCase)).Key;
            if (id == 0)
                id = english;

            return (id, names.GetValueOrDefault(id, "English"));
        }

        public static void Initialize(string datFileDirectory, bool keepOpen = false, bool loadCell = true)
        {
            var datDir = Path.GetFullPath(Path.Combine(datFileDirectory));

            if (loadCell)
            {
                try
                {
                    datFile = Path.Combine(datDir, "client_cell_1.dat");
                    RecoverInterruptedWrite(datFile);
                    CellDat = new CellDatDatabase(datFile, keepOpen);
                    count = CellDat.AllFiles.Count;
                    log.LogInformation("Successfully opened {DatFile} file, containing {Count} records, iteration {Iteration}", datFile, count, CellDat.Iteration);
                    if (CellDat.Iteration != ITERATION_CELL)
                        log.LogWarning("{DatFile} iteration does not match expected end-of-retail version of {ITERATION_CELL}.", datFile, ITERATION_CELL);
                }
                catch (FileNotFoundException ex)
                {
                    log.LogError("An exception occured while attempting to open {DatFile} file!  This needs to be corrected in order for Landblocks to load!", datFile);
                    log.LogError("Exception: {Message}", ex.Message);
                }
            }

            try
            {
                datFile = Path.Combine(datDir, "client_portal.dat");
                RecoverInterruptedWrite(datFile);
                PortalDat = new PortalDatDatabase(datFile, keepOpen);
                PortalDat.SkillTable.AddRetiredSkills();
                count = PortalDat.AllFiles.Count;
                log.LogInformation("Successfully opened {DatFile} file, containing {Count} records, iteration {Iteration}", datFile, count, PortalDat.Iteration);
                if (PortalDat.Iteration != ITERATION_PORTAL)
                    log.LogWarning("{DatFile} iteration does not match expected end-of-retail version of {ITERATION_PORTAL}.", datFile, ITERATION_PORTAL);
            }
            catch (FileNotFoundException ex)
            {
                log.LogError("An exception occured while attempting to open {DatFile} file!\n\n *** Please check your 'DatFilesDirectory' setting in the config.js file. ***\n *** ACE will not run properly without this properly configured! ***\n", datFile);
                log.LogError("Exception: {Message}", ex.Message);
            }

            // Load the client_highres.dat file. This is not required for ACE operation, so no exception needs to be generated.
            datFile = Path.Combine(datDir, "client_highres.dat");
            if (File.Exists(datFile))
            {
                RecoverInterruptedWrite(datFile);
                HighResDat = new DatDatabase(datFile, keepOpen);
                count = HighResDat.AllFiles.Count;
                log.LogInformation("Successfully opened {DatFile} file, containing {Count} records, iteration {Iteration}", datFile, count, HighResDat.Iteration);
                if (HighResDat.Iteration != ITERATION_HIRES)
                    log.LogWarning("{DatFile} iteration does not match expected end-of-retail version of {ITERATION_HIRES}.", datFile, ITERATION_HIRES);
            }

            (LanguageId, var languageName) = ResolveLanguage(ReadLanguageNames(), Language);
            LanguageFileName = $"client_local_{languageName}.dat";

            try
            {
                datFile = Path.Combine(datDir, LanguageFileName);
                RecoverInterruptedWrite(datFile);
                LanguageDat = new LanguageDatDatabase(datFile, keepOpen);
                count = LanguageDat.AllFiles.Count;
                log.LogInformation("Successfully opened {DatFile} file, containing {Count} records, iteration {Iteration}", datFile, count, LanguageDat.Iteration);
                if(LanguageDat.Iteration != ITERATION_LANGUAGE)
                    log.LogWarning("{DatFile} iteration does not match expected end-of-retail version of {ITERATION_LANGUAGE}.", datFile, ITERATION_LANGUAGE);
            }
            catch (FileNotFoundException ex)
            {
                log.LogError("An exception occured while attempting to open {DatFile} file!\n\n *** Please check your 'DatFilesDirectory' setting in the config.json file. ***\n *** ACE will not run properly without this properly configured! ***\n", datFile);
                log.LogError("Exception: {Message}", ex.Message);
            }
        }
    }
}
