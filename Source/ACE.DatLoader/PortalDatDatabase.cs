
using ACE.DatLoader.FileTypes;

namespace ACE.DatLoader
{
    public class PortalDatDatabase : DatDatabase
    {
        public PortalDatDatabase(string filename, bool keepOpen = false) : base(filename, keepOpen)
        {
            BadData = ReadByEnum<BadData>(2, TableGroup);
            ChatPoseTable = ReadByEnum<ChatPoseTable>(7, TableGroup);
            CharGen = ReadByEnum<CharGen>(0xE, TableGroup);
            ContractTable = ReadByEnum<ContractTable>(0x17, TableGroup);
            GeneratorTable = ReadByEnum<GeneratorTable>(9, TableGroup);
            MasterProperty = ReadByEnum<MasterProperty>(0xF, TableGroup);
            NameFilterTable = ReadByEnum<NameFilterTable>(0x10, TableGroup);
            RegionDesc = ReadByEnum<RegionDesc>(1, RegionGroup);
            SecondaryAttributeTable = ReadByEnum<SecondaryAttributeTable>(1, TableGroup);
            SkillTable = ReadByEnum<SkillTable>(4, TableGroup);
            SpellComponentsTable = ReadByEnum<SpellComponentsTable>(5, TableGroup);
            SpellTable = ReadByEnum<SpellTable>(6, TableGroup);
            TabooTable = ReadByEnum<TabooTable>(0x11, TableGroup);
            XpTable = ReadByEnum<XpTable>(3, TableGroup);
        }

        public BadData BadData { get; }
        public ChatPoseTable ChatPoseTable { get; }
        public CharGen CharGen { get; }
        public ContractTable ContractTable { get; }
        public GeneratorTable GeneratorTable { get; }
        public MasterProperty MasterProperty { get; }
        public NameFilterTable NameFilterTable { get; }
        public RegionDesc RegionDesc { get; }
        public SecondaryAttributeTable SecondaryAttributeTable { get; }
        public SkillTable SkillTable { get; }
        public SpellComponentsTable SpellComponentsTable { get; }
        public SpellTable SpellTable { get; }
        public TabooTable TabooTable { get; }
        public XpTable XpTable { get; }

        // retail: DBObj::GetByEnum, which the client loads these tables with
        private const uint TableGroup = 2;
        private const uint RegionGroup = 11;

        private T ReadByEnum<T>(uint enumId, uint group) where T : FileType, new() => ReadFromDat<T>(GetDidByEnum(enumId, group));

        /// <summary>
        /// The mapper that the master map, which the header names, lists for a group, or null.
        /// </summary>
        public DidMapper GetEnumMapper(uint group)
        {
            var master = Header.MasterMapID;
            if (!AllFiles.ContainsKey(master)
                || !ReadFromDat<DidMapper>(master).TryGetDid(group, out var mapperId)
                || !AllFiles.ContainsKey(mapperId))
                return null;

            return ReadFromDat<DidMapper>(mapperId);
        }

        /// <summary>
        /// The id of the file that the dats list under an enum of a group, or 0.
        /// retail: DBCache::GetDIDFromEnum
        /// </summary>
        public uint GetDidByEnum(uint enumId, uint group)
        {
            return GetEnumMapper(group) is { } mapper && mapper.TryGetDid(enumId, out var did) ? did : 0;
        }
    }
}
