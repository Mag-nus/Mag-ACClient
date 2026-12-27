using System;

namespace ACE.DatLoader
{
    public class DatAudit
    {
        public int Records { get; set; }
        public uint FreeBlocks { get; set; }
        public uint OwnedBlocks { get; set; }
        public uint OrphanedBlocks { get; set; }
    }
}
