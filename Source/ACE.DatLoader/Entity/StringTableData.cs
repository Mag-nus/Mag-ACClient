using System;
using System.IO;
using System.Collections.Generic;

namespace ACE.DatLoader.Entity
{
    public class StringTableData : IUnpackable, IPackable
    {
        public uint Id { get; set; }
        public uint TableId { get; set; }
        public List<string> Strings { get; set; } = new List<string>();
        public List<uint> Variables { get; set; } = new List<uint>();

        // Whether the names of the variables follow
        public bool HasVarNames { get; set; }
        public List<string> VarNames { get; set; } = new List<string>();

        public void Unpack(BinaryReader reader)
        {
            Id = reader.ReadUInt32();

            TableId = reader.ReadUInt32();

            var num_strings = reader.ReadUInt32();
            for (uint i = 0; i < num_strings; i++)
                Strings.Add(reader.ReadUnicodeString());

            var num_variables = reader.ReadUInt32();
            for (uint i = 0; i < num_variables; i++)
                Variables.Add(reader.ReadUInt32());

            HasVarNames = reader.ReadBoolean();

            if (HasVarNames)
            {
                var num_varnames = reader.ReadUInt32();
                for (uint i = 0; i < num_varnames; i++)
                    VarNames.Add(reader.ReadUnicodeString());
            }
        }

        public void Pack(BinaryWriter writer)
        {
            writer.Write(Id);

            writer.Write(TableId);

            writer.Write((uint)Strings.Count);
            foreach (var str in Strings)
                writer.WriteUnicodeString(str);

            writer.Write((uint)Variables.Count);
            foreach (var variable in Variables)
                writer.Write(variable);

            writer.Write(HasVarNames);

            if (HasVarNames)
            {
                writer.Write((uint)VarNames.Count);
                foreach (var varName in VarNames)
                    writer.WriteUnicodeString(varName);
            }
        }
    }
}
