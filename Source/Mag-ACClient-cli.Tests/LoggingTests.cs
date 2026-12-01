using System;
using System.IO;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Common.Logging;

namespace Mag_ACClient.Cli.Tests
{
    /// <summary>
    /// The log, as serilog.json sets it up.
    /// </summary>
    [TestClass]
    public class LoggingTests
    {
        private string directory;

        [TestInitialize]
        public void MakeADirectory()
        {
            directory = Path.Combine(Path.GetTempPath(), "Mag-ACClient-cli.Tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
        }

        [TestCleanup]
        public void RemoveTheDirectory()
        {
            Directory.Delete(directory, true);
        }

        /// <summary>
        /// One test, in this order, because logging once started can't be taken out of ACE's LogManager again: a later step also feeds the
        /// loggers of the steps before it, which by then write nowhere or write no more than the step expects.
        /// </summary>
        [TestMethod]
        public void TheSettingsFile_SaysWhereTheLogGoesAndHowMuch()
        {
            // 1. The file that ships with the client: the console, each line with its logger's name, at information and above.
            Assert.IsTrue(File.Exists(Path.Combine(AppContext.BaseDirectory, Logging.ConfigFileName)), "The client's serilog.json isn't beside it.");

            var screen = Capture(null, directory, AppContext.BaseDirectory, out var problem);
            Assert.IsNull(problem);

            var lines = screen.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.AreEqual(2, lines.Length, screen);
            StringAssert.Matches(lines[0].TrimEnd(), new Regex(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d,\d{3} INF \[cli\] Starting session 1 of 2: load0001$"));
            StringAssert.EndsWith(lines[1].TrimEnd(), " WRN [load0001] Lost the connection: TimedOut");

            // 2. The command line's level comes before the file's.
            screen = Capture(LogLevel.Debug, directory, AppContext.BaseDirectory, out problem);
            Assert.IsNull(problem);
            StringAssert.Contains(screen, " DBG [load0001] Answered the dat check");
            Assert.IsFalse(screen.Contains("Sent 20 bytes"), screen);

            // 3. A file in the working directory comes before the client's own: here, to a file, with one logger kept quiet.
            var logFile = Path.Combine(directory, "client.log");
            File.WriteAllText(Path.Combine(directory, Logging.ConfigFileName), @"{
  ""Serilog"": {
    ""Using"": [ ""Serilog.Sinks.File"" ],
    ""MinimumLevel"": { ""Default"": ""Debug"", ""Override"": { ""load0001"": ""Warning"" } },
    ""WriteTo"": [ { ""Name"": ""File"", ""Args"": { ""path"": """ + logFile.Replace(@"\", @"\\") + @""", ""outputTemplate"": ""{Level:u3} [{SourceContext}] {Message:lj}{NewLine}"" } } ]
  }
}");

            Capture(null, directory, AppContext.BaseDirectory, out problem);
            Assert.IsNull(problem);
            CollectionAssert.AreEqual(new[] { "INF [cli] Starting session 1 of 2: load0001", "WRN [load0001] Lost the connection: TimedOut" },
                File.ReadAllLines(logFile));

            // 4. A file that can't be read, and no file at all: the console, and a word about why.
            File.WriteAllText(Path.Combine(directory, Logging.ConfigFileName), "{ this isn't JSON");
            screen = Capture(null, directory, AppContext.BaseDirectory, out problem);
            StringAssert.Contains(problem, "couldn't be used, so the log goes to the console only");
            StringAssert.Contains(screen, " INF [cli] Starting session 1 of 2: load0001");

            File.Delete(Path.Combine(directory, Logging.ConfigFileName));
            screen = Capture(null, directory, directory, out problem);
            Assert.AreEqual("There is no serilog.json in the working directory or beside the client, so the log goes to the console only.", problem);
            StringAssert.Contains(screen, " WRN [load0001] Lost the connection: TimedOut");
        }

        /// <summary>
        /// Starts the logging, writes the same four entries at four levels, and returns what reached the screen.
        /// </summary>
        private static string Capture(LogLevel? level, string workingDirectory, string clientDirectory, out string problem)
        {
            var screen = new StringWriter();
            var before = Console.Out;
            Console.SetOut(screen);

            try
            {
                using (Logging.Start(level, workingDirectory, clientDirectory, out problem))
                {
                    LogManager.GetLogger("cli").LogInformation("Starting session {Number} of {Count}: {Account}", 1, 2, "load0001");
                    LogManager.GetLogger("load0001").LogDebug("Answered the dat check");
                    LogManager.GetLogger("load0001").LogTrace("Sent 20 bytes");
                    LogManager.GetLogger("load0001").LogWarning("Lost the connection: {Reason}", "TimedOut");
                }
            }
            finally
            {
                Console.SetOut(before);
            }

            return screen.ToString();
        }
    }
}
