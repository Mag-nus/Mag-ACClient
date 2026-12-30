using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader.FileTypes;

namespace ACE.DatLoader.Tests
{
    [TestClass]
    public class IterationTests
    {
        /// <summary>
        /// retail: CMostlyConsecutiveIntSet::Serialize
        /// </summary>
        [TestMethod]
        [DataRow(new[] { 1, 1 }, new[] { 1 })]
        [DataRow(new[] { 2, 1, 2 }, new[] { 1, 2 })]
        [DataRow(new[] { 3, -3, 1 }, new[] { 1, 2, 3 })]
        [DataRow(new[] { 6, -3, 1, 5, 7, 8 }, new[] { 1, 2, 3, 5, 7, 8 })]
        public void ASet_IsReadAndWrittenAsRetailDoes(int[] stored, int[] iterations)
        {
            var bytes = stored.SelectMany(BitConverter.GetBytes).ToArray();
            var read = new Iteration();
            using (var reader = new BinaryReader(new MemoryStream(bytes)))
                read.Unpack(reader);

            Assert.AreEqual(iterations.Length, read.TotalIterations);

            var added = new Iteration();
            added.Add(iterations.Reverse().Concat(iterations));

            foreach (var iteration in new[] { read, added })
            {
                CollectionAssert.AreEqual(iterations, iteration.Ints.SelectMany(run => Enumerable.Range(run.Key, -run.Value)).ToArray());

                using (var stream = new MemoryStream())
                using (var writer = new BinaryWriter(stream))
                {
                    iteration.Pack(writer);
                    writer.Flush();
                    CollectionAssert.AreEqual(bytes, stream.ToArray());
                }
            }
        }

        [TestMethod]
        public void ADatWithARunOfOne_IsRead()
        {
            // as DatWriter wrote it before, which retail reads too
            var read = new Iteration();
            using (var reader = new BinaryReader(new MemoryStream(new[] { 1, -1, 1 }.SelectMany(BitConverter.GetBytes).ToArray())))
                read.Unpack(reader);

            CollectionAssert.AreEqual(new List<int> { 1 }, read.GetSet());
        }
    }
}
