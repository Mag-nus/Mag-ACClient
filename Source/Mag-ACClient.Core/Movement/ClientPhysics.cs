using System;
using System.IO;
using System.Text;

using ACE.DatLoader;
using ACE.DatLoader.FileTypes;
using ACE.Physics.Common;

using Mag_ACClient.Core.Routes;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// What a client needs from the dat files: to move its character, the land, the buildings, the models and the skill formulas, to cast, the spells,
    /// and to raise what the character is good at, what each point costs.
    /// Nothing in it changes once it is read, short of <see cref="Reload"/>, so one serves every client in the process, from any thread.
    /// </summary>
    public sealed class ClientPhysics
    {
        public const string PortalFileName = "client_portal.dat";
        public const string CellFileName = "client_cell_1.dat";

        // Only the titles' names are read from it, and the clients do without it.
        private const string LanguageFileName = "client_local_English.dat";

        /// <summary>
        /// The folder inside the program's own that the files can be in.
        /// </summary>
        private const string UsualFolder = "Dats";

        // The filters of properties by what they are for, and the one of those that enchantments may change.
        // retail: DBObj::GetByEnum(0x10000002, 3, 0x1000000C)
        private const uint QualityFiltersFile = 0x25000003;
        private const uint EnchantableFilter = 0x10000002;

        /// <summary>
        /// What the command line says in a folder's place to do without the files.
        /// </summary>
        public const string NoFolder = "none";

        private ClientPhysics(string folder, PhysicsData data)
        {
            Folder = folder;
            Data = data;
            Spells = new SpellCatalog(data.PortalDat);
            Routes = new RouteMap(data);

            var language = Path.Combine(folder, LanguageFileName);
            Titles = new TitleNames(() => Data.PortalDat, File.Exists(language) ? language : null);
        }

        /// <summary>
        /// The folder the files were read from.
        /// </summary>
        public string Folder { get; }

        internal PhysicsData Data { get; private set; }

        internal SkillTable Skills => Data.PortalDat.SkillTable;

        internal XpTable Experience => Data.PortalDat.XpTable;

        internal ContractTable Contracts => Data.PortalDat.ContractTable;

        /// <summary>
        /// Which properties and vitals enchantments may change, or null if the portal file doesn't say.
        /// </summary>
        internal QualityFilter Enchantable =>
            Data.PortalDat.ReadFromDat<DidMapper>(QualityFiltersFile).ClientEnumToID.TryGetValue(EnchantableFilter, out var file)
                ? Data.PortalDat.ReadFromDat<QualityFilter>(file)
                : null;

        internal SpellCatalog Spells { get; }

        internal TitleNames Titles { get; }

        /// <summary>
        /// The ways through the world. It reads what it needs when it is first asked for one.
        /// </summary>
        internal RouteMap Routes { get; }

        /// <summary>
        /// Whether the folder has the two dat files that <see cref="Load"/> opens.
        /// </summary>
        public static bool IsIn(string folder)
        {
            return File.Exists(Path.Combine(folder, PortalFileName)) && File.Exists(Path.Combine(folder, CellFileName));
        }

        /// <summary>
        /// Looks for the files in the program's folder, and then in a folder Dats inside it.
        /// </summary>
        /// <returns>The folder they are in, or null.</returns>
        public static string Find(string programFolder)
        {
            if (IsIn(programFolder))
                return programFolder;

            var folder = Path.Combine(programFolder, UsualFolder);
            return IsIn(folder) ? folder : null;
        }

        /// <summary>
        /// Reads the dat files a client is to use.
        /// </summary>
        /// <param name="given">
        /// The folder the command line names, or <see cref="NoFolder"/>, or null.
        /// With null it is the one that <see cref="Find"/> finds, if any.
        /// </param>
        /// <returns>Null if the client is to do without them.</returns>
        /// <exception cref="IOException">The folder that was named doesn't have the files, or they can't be read.</exception>
        public static ClientPhysics LoadFor(string given, string programFolder)
        {
            if (string.Equals(given, NoFolder, StringComparison.OrdinalIgnoreCase))
                return null;

            if (given != null)
            {
                if (!IsIn(given))
                    throw new FileNotFoundException($"--dats: '{given}' doesn't have {PortalFileName} and {CellFileName}.");

                return Load(given);
            }

            var folder = Find(programFolder);
            return folder == null ? null : Load(folder);
        }

        /// <summary>
        /// Opens the retail client's dat files, which stay open for as long as the process runs.
        /// They are read and never written.
        /// </summary>
        /// <exception cref="IOException">A file is missing or can't be read.</exception>
        public static ClientPhysics Load(string folder)
        {
            // The dat files' text is in Windows' western code page, which .NET has only once it is asked for.
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

            // Opened one by one and not with DatManager.Initialize: nothing the clients read goes through DatManager.PortalDat, and the library's
            // README lists what does.
            // Initialize adds the retired weapon skills to the skill table, which character creation would then offer.
            // It also opens the language and high-resolution files, and logs a missing file where this throws.
            var portal = new PortalDatDatabase(Path.Combine(folder, PortalFileName), keepOpen: true);
            var cell = new CellDatDatabase(Path.Combine(folder, CellFileName), keepOpen: true);

            return new ClientPhysics(folder, new PhysicsData(portal, cell));
        }

        /// <summary>
        /// Wraps already-opened portal and cell DAT databases so a graphical host shares one pair of readers.
        /// </summary>
        public static ClientPhysics FromDatabases(string folder, PortalDatDatabase portal, CellDatDatabase cell)
        {
            ArgumentNullException.ThrowIfNull(portal);
            ArgumentNullException.ThrowIfNull(cell);
            return new ClientPhysics(folder ?? string.Empty, new PhysicsData(portal, cell));
        }

        /// <summary>
        /// Takes the databases opened again after the dat files were patched. A character already in the world keeps the old ones until it
        /// enters again.
        /// </summary>
        public void Reload(PortalDatDatabase portal, CellDatDatabase cell)
        {
            ArgumentNullException.ThrowIfNull(portal);
            ArgumentNullException.ThrowIfNull(cell);
            Data = new PhysicsData(portal, cell);
            Spells.Reload(portal);
        }
    }
}
