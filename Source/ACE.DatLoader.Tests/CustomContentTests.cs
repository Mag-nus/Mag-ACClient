using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;

namespace ACE.DatLoader.Tests
{
    /// <summary>
    /// What the retail client does with content that the stock dats don't hold. These tests use hand-made objects and need no dat files.
    /// </summary>
    [TestClass]
    public class CustomContentTests
    {
        private const uint FileId = 0x01000001;

        private static byte[] Compress(byte[] data, int statedLength)
        {
            using var stream = new MemoryStream();
            stream.Write(BitConverter.GetBytes(statedLength));

            using (var zlib = new ZLibStream(stream, CompressionMode.Compress, true))
                zlib.Write(data);

            return stream.ToArray();
        }

        [TestMethod]
        [DataRow(0, true)]
        [DataRow(-1, false)] // the stream holds more than the record says
        [DataRow(1, true)]   // the stream holds less
        public void GetReaderForFile_InflatesACompressedRecord(int lengthError, bool reads)
        {
            var path = Path.Combine(Path.GetTempPath(), "ACE.DatLoader.Tests-" + Guid.NewGuid().ToString("N") + ".dat");
            var data = new byte[5000];
            for (var i = 0; i < data.Length; i++)
                data[i] = (byte)(i % 7);
            var record = Compress(data, data.Length + lengthError);

            try
            {
                using (var writer = new DatDatabaseWriter(path, new DatDatabaseHeader { BlockSize = 0x400 }))
                    writer.Add(new DatFile { ObjectId = FileId, BitFlags = 1 }, record);

                var dat = new DatDatabase(path);
                var reader = dat.GetReaderForFile(FileId);

                if (reads)
                {
                    Assert.AreEqual(data.Length + lengthError, reader.Buffer.Length);
                    CollectionAssert.AreEqual(data, reader.Buffer[..data.Length]);
                }
                else
                    Assert.IsNull(reader);

                // the record itself stays as it is, to be copied with its BitFlags
                CollectionAssert.AreEqual(record, dat.GetRawReaderForFile(FileId).Buffer);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static TabooTable Taboo(uint audience, params (uint Category, string Pattern)[] patterns)
        {
            var entry = new TabooTableEntry();
            foreach (var (category, pattern) in patterns)
                entry.BannedPatterns.Add(category, new List<string> { pattern });

            var table = new TabooTable();
            table.TabooTableEntries.Add(audience, entry);
            return table;
        }

        [TestMethod]
        [DataRow("a.b", "a.b", true)]
        [DataRow("a.b", "axb", false)]
        [DataRow("(x+?[", "(x+?[", true)]
        [DataRow("*bad*", "xxbadxx", true)]
        [DataRow("bad*", "xbad", false)]
        [DataRow("*ab", "aab", true)]
        [DataRow("*aab", "aaab", false)] // retail does not step back to where the * began to match
        public void TabooTable_TakesEveryCharacterButTheAsteriskLiterally(string pattern, string word, bool banned) =>
            Assert.AreEqual(banned, Taboo(1, (1, pattern)).ContainsBadWord(word));

        [TestMethod]
        [DataRow("bad", true)]
        [DataRow("fine bad fine", true)]
        [DataRow("zero", false)]
        [DataRow("five", false)]
        [DataRow("both", false)] // the first category with a match decides
        public void TabooTable_BansByCategories1To4(string input, bool banned)
        {
            var table = new TabooTable();
            var entry = new TabooTableEntry
            {
                BannedPatterns = new Dictionary<uint, List<string>>
                {
                    { 0, new List<string> { "zero" } },
                    { 5, new List<string> { "five", "both" } },
                    { 4, new List<string> { "bad", "both" } },
                }
            };
            table.TabooTableEntries.Add(1, entry);

            Assert.AreEqual(banned, table.ContainsBadWord(input));
        }

        [TestMethod]
        public void TabooTable_TakesTheChatAudienceAlone() => Assert.IsFalse(Taboo(0x400000, (1, "bad")).ContainsBadWord("bad"));

        [TestMethod]
        [DataRow(1u)]
        [DataRow(2u)]
        [DataRow(3u)]
        public void GetSpellFormula_TakesAFormulaOfOneComponent(uint version)
        {
            var table = new SpellTable();
            table.Spells.Add(1, new SpellBase { FormulaVersion = version, Formula = new List<uint> { 1 } });

            Assert.AreEqual(1u, SpellTable.GetSpellFormula(table, 1, "account")[0]);
        }

        [TestMethod]
        public void Language_IsTheOneTheDatsList_ElseEnglish()
        {
            var names = new Dictionary<uint, string> { { 0, "Invalid" }, { 1, "English" }, { 2, "Deutsch" } };

            Assert.AreEqual((2u, "Deutsch"), DatManager.ResolveLanguage(names, "DEUTSCH"));
            Assert.AreEqual((1u, "English"), DatManager.ResolveLanguage(names, null));
            Assert.AreEqual((1u, "English"), DatManager.ResolveLanguage(names, "Klingon"));
            Assert.AreEqual((1u, "English"), DatManager.ResolveLanguage(names, "Invalid"));
            Assert.AreEqual((1u, "English"), DatManager.ResolveLanguage(new Dictionary<uint, string>(), "Deutsch"));
        }

        [TestMethod]
        public void DidMappers_HoldTheServersTableBesideTheClients()
        {
            var mapper = new DidMapper();
            mapper.ClientEnumToID.Add(1, 10);
            mapper.ServerEnumToID.Add(1, 11);
            mapper.ServerEnumToID.Add(2, 20);

            Assert.IsTrue(mapper.TryGetDid(1, out var both));
            Assert.AreEqual(10u, both);
            Assert.IsTrue(mapper.TryGetDid(2, out var server));
            Assert.AreEqual(20u, server);
            Assert.IsFalse(mapper.TryGetDid(3, out _));
            Assert.AreEqual(10u, mapper.AllEnumToID()[1]);
            Assert.AreEqual(2, mapper.AllEnumToID().Count);

            var dual = new DualDidMapper();
            dual.ClientEnumToID.Add(1, 10);
            dual.ServerEnumToID.Add(1, 11);
            dual.ServerEnumToID.Add(2, 20);

            Assert.AreEqual(10u, dual.AllEnumToID()[1]);
            Assert.AreEqual(20u, dual.AllEnumToID()[2]);
        }
    }
}
