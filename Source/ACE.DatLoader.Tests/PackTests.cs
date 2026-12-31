using System;
using System.Collections.Generic;
using System.IO;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader.Entity;
using ACE.DatLoader.Entity.AnimationHooks;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace ACE.DatLoader.Tests
{
    /// <summary>
    /// Pack writes what Unpack reads. These tests use hand-made objects and need no dat files.
    /// DatTests packs every file of the client's dat files, where they are installed.
    /// </summary>
    [TestClass]
    public class PackTests
    {
        private static byte[] Pack(IPackable value)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                value.Pack(writer);
                writer.Flush();

                return stream.ToArray();
            }
        }

        private static T Unpack<T>(byte[] bytes) where T : IUnpackable, new()
        {
            using (var stream = new MemoryStream(bytes))
            using (var reader = new BinaryReader(stream))
            {
                var value = new T();
                value.Unpack(reader);

                Assert.AreEqual(bytes.Length, stream.Position, "Unpack did not read every byte.");

                return value;
            }
        }

        /// <summary>
        /// The client writes a part's id in 2 bytes under 0x4000 and in 4 bytes from there.
        /// </summary>
        [TestMethod]
        [DataRow(0x01000000u, 3)]
        [DataRow(0x01003FFFu, 3)]
        [DataRow(0x01004000u, 5)]
        [DataRow(0x01007FFFu, 5)]
        [DataRow(0x0100F2A1u, 5)]
        public void AnimationPartChange_PacksTheIdAsTheClientDoes(uint partId, int expectedLength)
        {
            var bytes = Pack(new AnimationPartChange { PartIndex = 7, PartID = partId });

            Assert.AreEqual(expectedLength, bytes.Length);

            var unpacked = Unpack<AnimationPartChange>(bytes);

            Assert.AreEqual((byte)7, unpacked.PartIndex);
            Assert.AreEqual(partId, unpacked.PartID);
        }

        /// <summary>
        /// The hook holds a one-byte part index and the part's id, and ends on a DWORD boundary.
        /// </summary>
        [TestMethod]
        public void ReplaceObjectHook_ReadsThePartChangeAndThePadding()
        {
            byte[] bytes =
            {
                0x05, 0x00, 0x00, 0x00, // AnimationHookType.ReplaceObject
                0x01, 0x00, 0x00, 0x00, // AnimationHookDir.Forward
                0x01,                   // part index
                0xB4, 0x0B,             // part id, without the 0x01000000
                0x00,                   // padding
            };

            using (var stream = new MemoryStream(bytes))
            using (var reader = new BinaryReader(stream))
            {
                var hook = (ReplaceObjectHook)AnimationHook.ReadHook(reader);

                Assert.AreEqual(bytes.Length, stream.Position, "The hook did not read every byte.");
                Assert.AreEqual(AnimationHookType.ReplaceObject, hook.HookType);
                Assert.AreEqual((byte)1, hook.APChange.PartIndex);
                Assert.AreEqual(0x01000BB4u, hook.APChange.PartID);

                CollectionAssert.AreEqual(bytes, Pack(hook));
            }
        }

        /// <summary>
        /// The client reads a hook of type NoOp as a hook without data of its own. A new PhysicsScriptData holds one.
        /// </summary>
        [TestMethod]
        public void NoOpHook_IsReadAsAHookWithoutData()
        {
            var bytes = Pack(new PhysicsScriptData { StartTime = 1.5 });

            Assert.AreEqual(16, bytes.Length);

            var unpacked = Unpack<PhysicsScriptData>(bytes);

            Assert.AreEqual(1.5, unpacked.StartTime);
            Assert.IsNotNull(unpacked.Hook);
            Assert.AreEqual(AnimationHookType.NoOp, unpacked.Hook.HookType);
        }

        /// <summary>
        /// The file holds the formula encrypted with a key made from the name and the description, in 8 slots.
        /// </summary>
        [TestMethod]
        public void SpellBase_PackEncryptsTheFormula()
        {
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);

            var spell = new SpellBase
            {
                Name = "Test Spell I",
                Desc = "Does nothing for 30 minutes.",
                School = MagicSchool.CreatureEnchantment,
                MetaSpellType = SpellType.Enchantment,
                MetaSpellId = 1,
                Duration = 1800,
                Power = 50,
                Formula = new List<uint> { 1, 15, 34, 63, 111 },
                DisplayOrder = 3,
            };

            var bytes = Pack(spell);
            var unpacked = Unpack<SpellBase>(bytes);

            Assert.AreEqual(spell.Name, unpacked.Name);
            Assert.AreEqual(spell.Desc, unpacked.Desc);
            Assert.AreEqual(1800d, unpacked.Duration);
            CollectionAssert.AreEqual(spell.Formula, unpacked.Formula);
            CollectionAssert.AreEqual(bytes, Pack(unpacked));

            // With another name the same formula is stored as other values.
            spell.Name = "Test Spell II";
            var renamed = Pack(spell);

            Assert.AreEqual(bytes.Length, renamed.Length);
            CollectionAssert.AreNotEqual(bytes, renamed);
            CollectionAssert.AreEqual(spell.Formula, Unpack<SpellBase>(renamed).Formula);
        }

        /// <summary>
        /// A material with every part the format has. No retail file holds a shader resource or a layer modifier,
        /// so for those this only shows that Pack and Unpack agree with each other.
        /// </summary>
        [TestMethod]
        public void RenderMaterial_PacksWhatItUnpacks()
        {
            var waveform = new Waveform { Type = 4, Base = 0.5f, Amplitude = 1f, Frequency = 2f };

            var layer = new MaterialLayer
            {
                Options = 0x20,
                SourceBlend = 5,
                DestBlend = 6,
                BlendOp = 1,
                DepthTest = 4,
                DepthWrite = true,
                CullMode = 2,
                AlphaTestRef = waveform,
                Diffuse = 0xFFFFFFFF,
                Specular = 0xFF808080,
                Dye = 0xFF102030,
            };
            layer.ShaderResources.Add(new ShaderResource { Version = 2, BinaryVertexShaderData = new byte[] { 1, 2, 3 }, BinaryPixelShaderData = new byte[] { 4, 5 } });
            layer.Stages.Add(new LayerStage { SamplerName = "diffuse", TextureDID = 0x05001234, AddressModeU = 1, AddressModeV = 1, FFColorOp = 4, FFColorArg1 = 3, FFUseProjection = true });
            layer.FFModifiers.Add(new LayerModifier { Type = LayerModifierType.UVTranslate, Index = 0, U = waveform, V = new Waveform { Type = 1 } });
            layer.FFModifiers.Add(new LayerModifier { Type = LayerModifierType.UVRotate, Index = 1, U = waveform });
            layer.FFModifiers.Add(new LayerModifier { Type = LayerModifierType.UVScale, Index = 2, U = new Waveform { Type = 1 }, V = waveform });
            layer.FFModifiers.Add(new LayerModifier { Type = LayerModifierType.UVTransform, Index = 3, Transform = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 } });

            var property = new MaterialProperty { NameId = 0x7D0, DataType = 0x7D0, Data = new byte[16], IsShaderConstant = true };
            property.Fields.Add(new MaterialField { FieldType = 0, DataType = 0x7D0, LayerIndex = 0, Index = 0 });

            var material = new RenderMaterial { Id = 0x16000001 };
            material.Properties.Properties.Add(property);
            material.Layers.Add(layer);

            var bytes = Pack(material);
            var unpacked = Unpack<RenderMaterial>(bytes);

            Assert.AreEqual(0x16000001u, unpacked.Id);
            Assert.AreEqual(1, unpacked.Properties.Properties.Count);
            Assert.AreEqual(1, unpacked.Properties.Properties[0].Fields.Count);
            Assert.IsTrue(unpacked.Properties.Properties[0].IsShaderConstant);
            Assert.AreEqual("diffuse", unpacked.Layers[0].Stages[0].SamplerName);
            Assert.AreEqual(0x05001234u, unpacked.Layers[0].Stages[0].TextureDID);
            Assert.AreEqual(4, unpacked.Layers[0].FFModifiers.Count);
            Assert.AreEqual(2f, unpacked.Layers[0].FFModifiers[1].U.Frequency);
            Assert.AreEqual(16, unpacked.Layers[0].FFModifiers[3].Transform.Length);
            CollectionAssert.AreEqual(new byte[] { 4, 5 }, unpacked.Layers[0].ShaderResources[0].BinaryPixelShaderData);
            Assert.AreEqual(0xFF102030u, unpacked.Layers[0].Dye);
            CollectionAssert.AreEqual(bytes, Pack(unpacked));
        }

        [TestMethod]
        public void MaterialInstance_PacksWhatItUnpacks()
        {
            var instance = new MaterialInstance { Id = 0x18000001, MaterialId = 0x16000001, MaterialType = 2, AllowStencilShadows = true };
            instance.ModifierRefs.Add(0x17000001);

            var bytes = Pack(instance);

            // Id, material, type, count, one modifier, two flags
            Assert.AreEqual(22, bytes.Length);

            var unpacked = Unpack<MaterialInstance>(bytes);

            Assert.AreEqual(0x16000001u, unpacked.MaterialId);
            Assert.AreEqual(2u, unpacked.MaterialType);
            CollectionAssert.AreEqual(instance.ModifierRefs, unpacked.ModifierRefs);
            Assert.IsTrue(unpacked.AllowStencilShadows);
            Assert.IsFalse(unpacked.WantDiscardGeometry);
        }

        /// <summary>
        /// A dat file with enough files for a directory tree of three levels is written and read back.
        /// </summary>
        [TestMethod]
        public void DatDatabaseWriter_WritesADatThatDatDatabaseReads()
        {
            const int Count = 5000;

            var header = new DatDatabaseHeader { BlockSize = 0x100, DataSet = DatDatabaseType.Portal, DataSubset = 1, EnginePackVersion = 22, VersionMinor = 7 };
            var path = Path.Combine(Path.GetTempPath(), "ACE.DatLoader.Tests-" + Guid.NewGuid().ToString("N") + ".dat");

            try
            {
                var instance = new MaterialInstance { Id = 0x18000001, MaterialId = 0x16000001, MaterialType = 2 };

                using (var writer = new DatDatabaseWriter(path, header))
                {
                    // Out of order on purpose: the directory is sorted by id.
                    for (int i = Count - 1; i >= 0; i--)
                        writer.Add(new DatFile { ObjectId = 0x01000000 + (uint)i * 3, BitFlags = 0x20000, Date = 1000 + (uint)i, Iteration = 5 }, MakeData(i));

                    writer.Add(new DatFile { ObjectId = instance.Id, BitFlags = 0x30000, Date = 1, Iteration = 6 }, instance);
                }

                var dat = new DatDatabase(path);

                Assert.AreEqual(0x100u, dat.Header.BlockSize);
                Assert.AreEqual(DatDatabaseType.Portal, dat.Header.DataSet);
                Assert.AreEqual(1u, dat.Header.DataSubset);
                Assert.AreEqual(22u, dat.Header.EnginePackVersion);
                Assert.AreEqual(7u, dat.Header.VersionMinor);
                Assert.AreEqual((uint)new FileInfo(path).Length, dat.Header.FileSize);
                Assert.AreEqual(Count + 1, dat.AllFiles.Count);

                for (int i = 0; i < Count; i++)
                {
                    var entry = dat.AllFiles[0x01000000 + (uint)i * 3];

                    Assert.AreEqual(0x20000u, entry.BitFlags);
                    Assert.AreEqual(1000 + (uint)i, entry.Date);
                    Assert.AreEqual(5u, entry.Iteration);
                    CollectionAssert.AreEqual(MakeData(i), dat.GetReaderForFile(entry.ObjectId).Buffer, $"file {i}");
                }

                Assert.AreEqual(0x30000u, dat.AllFiles[instance.Id].BitFlags);
                Assert.AreEqual(0x16000001u, dat.ReadFromDat<MaterialInstance>(instance.Id).MaterialId);

                // The directory is a B-tree: ids in order, every leaf at the same depth, every node but the root at least half full.
                var leafDepths = new HashSet<int>();
                var ids = new List<uint>();
                CheckNode(dat.RootDirectory, 0, leafDepths, ids);

                Assert.AreEqual(1, leafDepths.Count, "The leaves are at different depths.");
                Assert.IsTrue(leafDepths.Contains(2), "5,001 files need three levels.");
                Assert.AreEqual(Count + 1, ids.Count);

                for (int i = 1; i < ids.Count; i++)
                    Assert.IsTrue(ids[i - 1] < ids[i], "The directory is not in the order of the ids.");
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>
        /// Sizes around the 252 bytes a block of 0x100 holds, an empty file among them.
        /// </summary>
        private static byte[] MakeData(int i)
        {
            int[] sizes = { 0, 1, 251, 252, 253, 504, 505, 1000 };

            var data = new byte[sizes[i % sizes.Length]];

            for (int j = 0; j < data.Length; j++)
                data[j] = (byte)(i + j * 7);

            return data;
        }

        private static void CheckNode(DatDirectory node, int depth, HashSet<int> leafDepths, List<uint> ids)
        {
            var entries = node.DatDirectoryHeader.Entries;

            if (depth > 0)
                Assert.IsTrue(entries.Length >= 30 && entries.Length <= 61, $"A node holds {entries.Length} entries.");

            if (node.Directories.Count == 0)
            {
                leafDepths.Add(depth);

                foreach (var entry in entries)
                    ids.Add(entry.ObjectId);

                return;
            }

            Assert.AreEqual(entries.Length + 1, node.Directories.Count);

            for (int i = 0; i < entries.Length; i++)
            {
                CheckNode(node.Directories[i], depth + 1, leafDepths, ids);
                ids.Add(entries[i].ObjectId);
            }

            CheckNode(node.Directories[entries.Length], depth + 1, leafDepths, ids);
        }

        [TestMethod]
        public void DatDatabaseWriter_WritesADatWithoutFiles()
        {
            var path = Path.Combine(Path.GetTempPath(), "ACE.DatLoader.Tests-" + Guid.NewGuid().ToString("N") + ".dat");

            try
            {
                using (new DatDatabaseWriter(path, new DatDatabaseHeader { BlockSize = 0x400 }))
                {
                }

                var dat = new DatDatabase(path);

                Assert.AreEqual(0, dat.AllFiles.Count);
                Assert.AreEqual((uint)new FileInfo(path).Length, dat.Header.FileSize);
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>
        /// A length of 128 and more takes two bytes in the one form, and one of 65,535 and more six bytes in the other.
        /// </summary>
        [TestMethod]
        [DataRow(1u, 200, new byte[] { 0x80, 0xC8 })]
        [DataRow(2u, 65535, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0x00, 0x00 })]
        public void PString_WritesALongLengthAsTheClientDoes(uint sizeOfLength, int length, byte[] prefix)
        {
            var text = new string('a', length);

            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
                writer.WritePString(text, sizeOfLength);

            CollectionAssert.AreEqual(prefix, stream.ToArray()[..prefix.Length]);
            Assert.AreEqual(prefix.Length + length, stream.Length);

            stream.Position = 0;
            using var reader = new BinaryReader(stream);
            Assert.AreEqual(text, reader.ReadPString(sizeOfLength));
        }

        [TestMethod]
        public void PString_IsWindows1252()
        {
            using var stream = new MemoryStream(new byte[] { 0x03, 0x00, 0x92, 0x96, 0xE9 });
            using var reader = new BinaryReader(stream);

            Assert.AreEqual("\u2019\u2013\u00E9", reader.ReadPString());
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void StringTableData_HoldsItsTablesIdAndTheVariableNamesItFlags(bool hasVarNames)
        {
            var data = new StringTableData { Id = 5, TableId = 0x00012345, HasVarNames = hasVarNames };
            data.Strings.Add("text");
            data.Variables.Add(7);
            if (hasVarNames)
                data.VarNames.Add("name");

            var bytes = Pack(data);
            var unpacked = Unpack<StringTableData>(bytes);

            Assert.AreEqual(0x00012345u, BitConverter.ToUInt32(bytes, 4));
            Assert.AreEqual(0x00012345u, unpacked.TableId);
            CollectionAssert.AreEqual(data.VarNames, unpacked.VarNames);
        }

        [TestMethod]
        public void ActionMapValue_ReadsItsList()
        {
            byte[] bytes =
            {
                0x00, 0x00, 0x00, 0x00, // magic number
                0x00,                   // a bool
                0x03, 0x00, 0x00, 0x00, // toggle type
                0x02, 0x00, 0x00, 0x00, 0x08, 0x00, 0x00, 0x00, 0x09, 0x00, 0x00, 0x00, // the list
                0x01, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x03, 0x00, 0x00, 0x00, // the binding
            };

            var value = Unpack<ActionMapValue>(bytes);

            Assert.AreEqual(3u, value.ToggleType);
            CollectionAssert.AreEqual(new List<uint> { 8, 9 }, value.ListDummy);
            Assert.AreEqual(1u, value.UserBindingData.ActionClass);
            CollectionAssert.AreEqual(bytes, Pack(value));
        }

        [TestMethod]
        public void StringInfo_ReadsItsVariables()
        {
            var info = new StringInfo { StringId = 1, TableId = 2 };
            info.Variables.Add(10, new StringInfoData { Type = 1, VarId = 10, StringValue = new StringInfo { m_strToken = StringInfo.LiteralToken, Text = "a" } });
            info.Variables.Add(11, new StringInfoData { Type = 3, VarId = 11, DoubleValue = 1.5, Precision = 2, Grouping = true, Base = 10 });
            info.Variables.Add(12, new StringInfoData { Type = 4, VarId = 12, IntValue = 0x100000000 });

            var bytes = Pack(info);
            var unpacked = Unpack<StringInfo>(bytes);

            Assert.AreEqual("a", unpacked.Variables[10].StringValue.Text);
            Assert.AreEqual(1.5, unpacked.Variables[11].DoubleValue);
            Assert.AreEqual((ushort)10, unpacked.Variables[11].Base);
            Assert.AreEqual(0x100000000ul, unpacked.Variables[12].IntValue);
            CollectionAssert.AreEqual(bytes, Pack(unpacked));
        }

        [TestMethod]
        public void StateDesc_CountsItsMediaInACompressedUInt32()
        {
            var state = new StateDesc();
            for (var i = 0u; i < 200; i++)
                state.Media.Add(new MediaDesc { Type = MediaType.Alpha, File = i });

            var unpacked = Unpack<StateDesc>(Pack(state));

            Assert.AreEqual(200, unpacked.Media.Count);
            Assert.AreEqual(199u, unpacked.Media[199].File);
        }

        /// <summary>
        /// The array in the second property's default names the first, which is known only from the table being read.
        /// </summary>
        [TestMethod]
        public void MasterProperty_ReadsDefaultsAndLimitsOfEveryForm()
        {
            var master = new MasterProperty();
            master.m_properties.Add(1, new BasePropertyDesc
            {
                m_propertyName = 1, m_propertyType = BasePropertyType.LongInteger,
                has_default_value = true, DefaultValue = new BaseProperty { PropertyType = BasePropertyType.LongInteger, ValueLongInteger = 0x100000000 },
                hasMin = true, MinValue = new BaseProperty { PropertyType = BasePropertyType.LongInteger, ValueLongInteger = -5 },
                hasMax = true, MaxValue = new BaseProperty { PropertyType = BasePropertyType.LongInteger, ValueLongInteger = 5 },
            });
            master.m_properties.Add(2, new BasePropertyDesc
            {
                m_propertyName = 2, m_propertyType = BasePropertyType.Array,
                has_default_value = true,
                DefaultValue = new BaseProperty
                {
                    PropertyType = BasePropertyType.Array,
                    ValueArray = new List<BaseProperty> { new BaseProperty { Id = 1, PropertyType = BasePropertyType.LongInteger, ValueLongInteger = 9 } }
                },
            });
            master.m_properties.Add(3, new BasePropertyDesc
            {
                m_propertyName = 3, m_propertyType = BasePropertyType.String,
                has_default_value = true, DefaultValue = new BaseProperty { PropertyType = BasePropertyType.String, ValueText = "text" },
            });

            var bytes = Pack(master);
            var unpacked = Unpack<MasterProperty>(bytes);

            Assert.AreEqual(0x100000000, unpacked.m_properties[1].DefaultValue.ValueLongInteger);
            Assert.AreEqual(5, unpacked.m_properties[1].MaxValue.ValueLongInteger);
            Assert.AreEqual(9, unpacked.m_properties[2].DefaultValue.ValueArray[0].ValueLongInteger);
            Assert.AreEqual("text", unpacked.m_properties[3].DefaultValue.ValueText);
            CollectionAssert.AreEqual(bytes, Pack(unpacked));
        }

        [TestMethod]
        public void SpellBase_KeepsAComponentIdOver255()
        {
            var spell = new SpellBase { Name = "name", Desc = "description", Formula = new List<uint> { 1, 199, 257 } };

            CollectionAssert.AreEqual(spell.Formula, Unpack<SpellBase>(Pack(spell)).Formula);
        }

        [TestMethod]
        public void TabooTableEntry_ReadsATableOfCategories()
        {
            var entry = new TabooTableEntry { BucketSizeIndex = 1 };
            entry.BannedPatterns.Add(1, new List<string> { "a*" });
            entry.BannedPatterns.Add(2, new List<string> { new string('b', 130) });

            var unpacked = Unpack<TabooTableEntry>(Pack(entry));

            Assert.AreEqual(2, unpacked.BannedPatterns.Count);
            Assert.AreEqual(new string('b', 130), unpacked.BannedPatterns[2][0]);
        }

        [TestMethod]
        public void SoundData_ReadsTheTablesInsideIt()
        {
            var inner = new SoundData();
            inner.Data.Add(new SoundTableData { SoundId = 0x0A000002 });
            var sounds = new SoundData();
            sounds.Data.Add(new SoundTableData { SoundId = 0x0A000001 });
            sounds.SubTables.Add(7, new SoundData { SubTables = { { 8, inner } } });

            var unpacked = Unpack<SoundData>(Pack(sounds));

            Assert.AreEqual(0x0A000002u, unpacked.SubTables[7].SubTables[8].Data[0].SoundId);
        }

        [TestMethod]
        public void DatDatabaseWriter_RefusesAnIdTwice()
        {
            var path = Path.Combine(Path.GetTempPath(), "ACE.DatLoader.Tests-" + Guid.NewGuid().ToString("N") + ".dat");

            try
            {
                using (var writer = new DatDatabaseWriter(path, new DatDatabaseHeader { BlockSize = 0x400 }))
                {
                    writer.Add(new DatFile { ObjectId = 0x01000001 }, new byte[10]);

                    Assert.ThrowsExactly<ArgumentException>(() => writer.Add(new DatFile { ObjectId = 0x01000001 }, new byte[10]));
                }
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
