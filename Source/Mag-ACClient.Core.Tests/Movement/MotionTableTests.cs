using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Physics.Common;

using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests.Movement
{
    /// <summary>
    /// The motion tables of the dat files with the motions that a server can ask of a creature at once.
    /// The tests are inconclusive without the files.
    /// </summary>
    [TestClass]
    public class MotionTableTests
    {
        private const uint FirstTable = 0x09000000;
        private const uint LastTable = 0x0900FFFF;

        private static readonly MotionCommand[] turnsAndSidesteps =
        {
            MotionCommand.TurnRight, MotionCommand.TurnLeft, MotionCommand.SideStepRight, MotionCommand.SideStepLeft,
        };

        /// <summary>
        /// In 090001A9, 090001FE, 0900020F and 09000230 two of these motions start one another again without end (docs/ACE-ISSUES.md #19).
        /// Without the library's guard that is a stack overflow, which ends the test run, and a stop that never ends runs into the time limit.
        /// </summary>
        [TestMethod]
        [Timeout(120_000, CooperativeCancellation = false)]
        public void EveryTable_TakesTurnsAndSidestepsTogether_AndStops()
        {
            var data = DatFiles.Physics.Data;
            var tables = data.PortalDat.AllFiles.Keys.Where(id => id >= FirstTable && id <= LastTable).Order().ToList();
            var stopped = 0;

            foreach (var id in tables)
            {
                var table = data.GetMotionTable(id);

                foreach (var style in table.StyleDefaults.Keys)
                {
                    foreach (var motions in Orders())
                    {
                        var state = new MotionState();
                        var sequence = new Sequence(data);
                        uint animations = 0;

                        table.SetDefaultState(state, sequence, ref animations);
                        table.DoObjectMotion(style, state, sequence, 1.0f, out _);

                        foreach (var motion in motions)
                            table.DoObjectMotion((uint)motion, state, sequence, 1.0f, out _);

                        table.StopObjectCompletely(state, sequence, out _);
                        Assert.AreEqual(0, state.Modifiers.Count, $"{id:X8}, style {style:X8}, {string.Join(", ", motions)}");
                        stopped++;
                    }
                }
            }

            Assert.IsTrue(stopped > 0);
            Console.WriteLine($"{tables.Count} tables, {stopped} times");
        }

        /// <summary>
        /// The motions in every order of two and of three.
        /// </summary>
        private static IEnumerable<MotionCommand[]> Orders()
        {
            foreach (var first in turnsAndSidesteps)
            {
                foreach (var second in turnsAndSidesteps.Where(motion => motion != first))
                {
                    yield return new[] { first, second };

                    foreach (var third in turnsAndSidesteps.Where(motion => motion != first && motion != second))
                        yield return new[] { first, second, third };
                }
            }
        }
    }
}
