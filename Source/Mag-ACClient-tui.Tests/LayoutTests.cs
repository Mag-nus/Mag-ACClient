using System;
using System.Collections.Generic;
using System.IO;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Tui.Drawing;
using Mag_ACClient.Tui.Layout;

namespace Mag_ACClient.Tui.Tests
{
    /// <summary>
    /// The settings file, and the rectangles a layout gives the windows.
    /// </summary>
    [TestClass]
    public class LayoutTests
    {
        [TestMethod]
        public void TheClientsOwnSettings_ArrangeAWideScreen()
        {
            var settings = TuiSettings.Default;

            // More than three times as wide as it is tall.
            var layout = settings.Choose(200, 50);
            Assert.AreEqual("wide", layout.Name);

            var windows = LayoutSolver.Solve(layout.Root, new Rect(0, 0, 200, 50));

            Assert.AreEqual(new Rect(0, 0, 100, 3), windows[WindowNames.Vitals]);
            Assert.AreEqual(new Rect(100, 0, 100, 3), windows[WindowNames.Status]);
            Assert.AreEqual(new Rect(0, 3, 50, 41), windows[WindowNames.Dashboard]);
            Assert.AreEqual(new Rect(50, 3, 100, 41), windows[WindowNames.Chat]);
            Assert.AreEqual(new Rect(150, 3, 50, 41), windows[WindowNames.Context]);
            Assert.AreEqual(new Rect(0, 44, 200, 3), windows[WindowNames.Target]);
            Assert.AreEqual(new Rect(0, 47, 192, 3), windows[WindowNames.Input]);
            Assert.AreEqual(new Rect(192, 47, 8, 3), windows[WindowNames.Network]);
        }

        [TestMethod]
        public void TheClientsOwnSettings_ArrangeATallScreen()
        {
            var settings = TuiSettings.Default;

            // Exactly three to one isn't wide.
            Assert.AreEqual("tall", settings.Choose(120, 40).Name);
            Assert.AreEqual("wide", settings.Choose(121, 40).Name);

            var windows = LayoutSolver.Solve(settings.Choose(120, 40).Root, new Rect(0, 0, 120, 40));

            // Dashboard and context on top, the target bar, then chat: the two halves share the 31 lines left, the odd one to the first.
            Assert.AreEqual(new Rect(0, 3, 60, 16), windows[WindowNames.Dashboard]);
            Assert.AreEqual(new Rect(60, 3, 60, 16), windows[WindowNames.Context]);
            Assert.AreEqual(new Rect(0, 19, 120, 3), windows[WindowNames.Target]);
            Assert.AreEqual(new Rect(0, 22, 120, 15), windows[WindowNames.Chat]);
            Assert.AreEqual(new Rect(0, 37, 112, 3), windows[WindowNames.Input]);
        }

        [TestMethod]
        public void ALength_IsSharedBySizePercentAndProportion()
        {
            // A fixed size, a percentage of the whole, and two that share the rest three to one.
            var children = new List<LayoutNode>
            {
                new LayoutNode { Window = "a", Size = 10 },
                new LayoutNode { Window = "b", Percent = 25 },
                new LayoutNode { Window = "c", Proportion = 3 },
                new LayoutNode { Window = "d" },
            };

            CollectionAssert.AreEqual(new[] { 10, 25, 49, 16 }, LayoutSolver.Divide(children, 100, 0, true));

            // Spacing comes off first, and the cells that rounding leaves go to the first that can take one.
            CollectionAssert.AreEqual(new[] { 10, 24, 48, 15 }, LayoutSolver.Divide(children, 103, 2, true));

            // In a row a width is a size, and in a column a height is.
            var sized = new List<LayoutNode> { new LayoutNode { Window = "a", Width = 8 }, new LayoutNode { Window = "b", Height = 3 } };
            CollectionAssert.AreEqual(new[] { 8, 12 }, LayoutSolver.Divide(sized, 20, 0, true));
            CollectionAssert.AreEqual(new[] { 17, 3 }, LayoutSolver.Divide(sized, 20, 0, false));
        }

        [TestMethod]
        public void Limits_AndTooLittleRoom()
        {
            var limited = new List<LayoutNode>
            {
                new LayoutNode { Window = "a", Percent = 50, Max = 20 },
                new LayoutNode { Window = "b", Min = 70 },
                new LayoutNode { Window = "c", Max = 5 },
            };

            // What the limits leave over goes to the one that can still grow; with too little room, the last children are cut short.
            CollectionAssert.AreEqual(new[] { 20, 75, 5 }, LayoutSolver.Divide(limited, 100, 0, true));
            CollectionAssert.AreEqual(new[] { 20, 20, 0 }, LayoutSolver.Divide(limited, 40, 0, true));

            // Percentages that round a cell short fill the line, and ones that ask for too much are cut from the end.
            var thirds = new List<LayoutNode> { new LayoutNode { Window = "a", Percent = 33 }, new LayoutNode { Window = "b", Percent = 33 }, new LayoutNode { Window = "c", Percent = 33 } };
            CollectionAssert.AreEqual(new[] { 3, 3, 4 }, LayoutSolver.Divide(thirds, 10, 0, true));

            var greedy = new List<LayoutNode> { new LayoutNode { Window = "a", Percent = 80 }, new LayoutNode { Window = "b", Percent = 80 } };
            CollectionAssert.AreEqual(new[] { 8, 2 }, LayoutSolver.Divide(greedy, 10, 0, true));

            // A window with no room isn't placed.
            var windows = LayoutSolver.Solve(new LayoutNode { Direction = "row", Children = greedy }, new Rect(0, 0, 4, 2));
            Assert.AreEqual(new Rect(0, 0, 3, 2), windows["a"]);
            Assert.AreEqual(new Rect(3, 0, 1, 2), windows["b"]);
            Assert.AreEqual(0, LayoutSolver.Solve(new LayoutNode { Window = "a" }, new Rect(0, 0, 0, 5)).Count);
        }

        [TestMethod]
        public void TheFile_SetsLayoutsAndFrames()
        {
            const string json = @"{
              // Comments are allowed, and a comma after a last item.
              ""Layouts"": [
                { ""name"": ""small"", ""minWidth"": 0, ""root"": { ""direction"": ""column"", ""spacing"": 1, ""children"": [
                    { ""window"": ""chat"" },
                    { ""window"": ""input"", ""height"": 3 },
                ] } },
              ],
              ""windows"": {
                ""chat"": { ""border"": ""rounded"", ""margin"": 1, ""padding"": { ""left"": 2, ""right"": 2 }, ""title"": "" Talk "" },
                ""input"": { ""border"": ""none"" },
                ""target"": { ""borderSides"": ""top"", ""focusedBorder"": ""thick"" },
              },
            }";

            Assert.IsTrue(TuiSettings.TryParse(json, out var settings, out var problem), problem);

            var windows = LayoutSolver.Solve(settings.Choose(40, 20).Root, new Rect(0, 0, 40, 20));
            Assert.AreEqual(new Rect(0, 0, 40, 16), windows[WindowNames.Chat]);
            Assert.AreEqual(new Rect(0, 17, 40, 3), windows[WindowNames.Input]);

            // What the file gives goes over the window's usual frame, and the rest of the usual stays.
            var usual = WindowFrame.Pane(" World Chat ");

            var chat = settings.GetFrame(WindowNames.Chat, usual);
            Assert.AreEqual(BorderKind.Rounded, chat.Border);
            Assert.AreEqual(BorderKind.Rounded, chat.FocusedBorder);
            Assert.AreEqual(" Talk ", chat.Title);
            Assert.AreEqual(new Rect(1, 1, 38, 14), chat.GetBorderArea(windows[WindowNames.Chat]));
            Assert.AreEqual(new Rect(4, 2, 32, 12), chat.GetContentArea(windows[WindowNames.Chat], focused: false));

            var input = settings.GetFrame(WindowNames.Input, usual);
            Assert.AreEqual(BorderKind.None, input.Border);
            Assert.AreEqual(new Rect(0, 17, 40, 3), input.GetContentArea(windows[WindowNames.Input], focused: true));

            var target = settings.GetFrame(WindowNames.Target, usual);
            Assert.IsTrue(target.TopOnly);
            Assert.AreEqual(BorderKind.Plain, target.Border);
            Assert.AreEqual(BorderKind.Thick, target.FocusedBorder);
            Assert.AreEqual(new Rect(0, 1, 40, 2), target.GetContentArea(new Rect(0, 0, 40, 3), focused: false));

            Assert.AreEqual(usual, settings.GetFrame(WindowNames.Dashboard, usual));
        }

        [TestMethod]
        public void AFileThatCantBeUsed_SaysWhy()
        {
            Assert.AreEqual("It has no layouts.", Fail("{}"));
            Assert.AreEqual("A layout has no root.", Fail(@"{ ""layouts"": [ { ""name"": ""a"" } ] }"));
            Assert.AreEqual("In the layout 'a', 'chatter' isn't a window. The windows are vitals, status, dashboard, chat, context, target, input, network.",
                Fail(@"{ ""layouts"": [ { ""name"": ""a"", ""root"": { ""window"": ""chatter"" } } ] }"));
            Assert.AreEqual("The layout 'a' has a piece that is neither a window nor a row or column of pieces.",
                Fail(@"{ ""layouts"": [ { ""name"": ""a"", ""root"": { ""direction"": ""row"" } } ] }"));
            Assert.AreEqual("In the layout 'a', a piece with children has the direction 'sideways'. It has to be row or column.",
                Fail(@"{ ""layouts"": [ { ""name"": ""a"", ""root"": { ""direction"": ""sideways"", ""children"": [ { ""window"": ""chat"" } ] } } ] }"));
            Assert.AreEqual("'dotted' isn't a border. The borders are plain, rounded, double, thick and none.",
                Fail(@"{ ""layouts"": [ { ""root"": { ""window"": ""chat"" } } ], ""windows"": { ""chat"": { ""border"": ""dotted"" } } }"));
            Assert.AreEqual("'map' isn't a window. The windows are vitals, status, dashboard, chat, context, target, input, network.",
                Fail(@"{ ""layouts"": [ { ""root"": { ""window"": ""chat"" } } ], ""windows"": { ""map"": { } } }"));

            StringAssert.Contains(Fail(@"{ ""layouts"": [ { ""root"": { ""window"": ""chat"" } } ], ""windows"": { ""chat"": { ""margin"": -1 } } }"), "0 or more");
            Assert.IsNotNull(Fail("{ not json"));
        }

        [TestMethod]
        public void TheFileInTheWorkingDirectory_ComesBeforeTheClients()
        {
            var working = Directory.CreateTempSubdirectory("Mag-ACClient-tui.Tests-").FullName;
            var beside = Directory.CreateTempSubdirectory("Mag-ACClient-tui.Tests-").FullName;

            try
            {
                // Neither has one: the client's own.
                Assert.AreEqual("wide", TuiSettings.Load(working, beside, out var problem).Layouts[0].Name);
                Assert.IsNull(problem);

                File.WriteAllText(Path.Combine(beside, TuiSettings.FileName), @"{ ""layouts"": [ { ""name"": ""beside"", ""root"": { ""window"": ""chat"" } } ] }");
                Assert.AreEqual("beside", TuiSettings.Load(working, beside, out problem).Layouts[0].Name);

                File.WriteAllText(Path.Combine(working, TuiSettings.FileName), @"{ ""layouts"": [ { ""name"": ""working"", ""root"": { ""window"": ""chat"" } } ] }");
                Assert.AreEqual("working", TuiSettings.Load(working, beside, out problem).Layouts[0].Name);
                Assert.IsNull(problem);

                // One that can't be used: the client's own, and a word about why.
                File.WriteAllText(Path.Combine(working, TuiSettings.FileName), "{ }");
                Assert.AreEqual("wide", TuiSettings.Load(working, beside, out problem).Layouts[0].Name);
                StringAssert.Contains(problem, "can't be used, so the windows are laid out the usual way: It has no layouts.");
            }
            finally
            {
                Directory.Delete(working, true);
                Directory.Delete(beside, true);
            }
        }

        private static string Fail(string json)
        {
            Assert.IsFalse(TuiSettings.TryParse(json, out var settings, out var problem));
            Assert.IsNull(settings);
            return problem;
        }
    }
}
