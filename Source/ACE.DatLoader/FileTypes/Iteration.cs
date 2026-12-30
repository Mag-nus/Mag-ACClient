using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ACE.DatLoader.FileTypes
{
    /// <summary>
    /// These are stored in the client_cell.dat, client_portal.dat, and client_local_English.dat files with the index 0xFFFF0001
    ///
    /// This is essentially the dat "versioning" system.
    /// This is used when first connecting to the server to compare the client dat files with the server dat files and any subsequent patching that may need to be done.
    /// 
    /// Special thanks to the GDLE team for pointing me the right direction on how/where to find this info in the dat files- OptimShi
    /// </summary>
    public class Iteration : FileType
    {
        public const uint FILE_ID = 0xFFFF0001;

        public int TotalIterations { get; set; }

        /// <summary>
        /// The runs of consecutive iterations, in ascending order: the first number of each, with the run's length, negated.
        /// </summary>
        public Dictionary<int, int> Ints { get; set; } = new Dictionary<int, int>();

        public override void Unpack(BinaryReader reader)
        {
            TotalIterations = reader.ReadInt32();

            var iterationCount = TotalIterations;
            Ints = new Dictionary<int, int>();
            while (iterationCount > 0)
            {
                // A negative number is the length of a run, with its first number after it. Any other is an iteration by itself.
                var number = reader.ReadInt32();
                var consecutiveIterations = number < 0 ? -number : 1;
                var startingIteration = number < 0 ? reader.ReadInt32() : number;
                AddRun(startingIteration, consecutiveIterations);
                iterationCount -= consecutiveIterations;
            }
        }

        public override void Pack(BinaryWriter writer)
        {
            writer.Write(TotalIterations);

            foreach (var number in GetSet())
                writer.Write(number);
        }

        /// <summary>
        /// The iterations as the dat holds them after their count, and as the client sends them.
        /// retail: CMostlyConsecutiveIntSet::Serialize, which gives a run of one or two as single numbers
        /// </summary>
        public List<int> GetSet()
        {
            var set = new List<int>();

            foreach (var kvp in Ints)
            {
                if (kvp.Value < -2)
                {
                    set.Add(kvp.Value);
                    set.Add(kvp.Key);
                }
                else
                    set.AddRange(Enumerable.Range(kvp.Key, -kvp.Value));
            }

            return set;
        }

        /// <summary>
        /// Adds iterations that the dat now has.
        /// retail: CMostlyConsecutiveIntSet::Add and Sort
        /// </summary>
        public void Add(IEnumerable<int> iterations)
        {
            var all = new SortedSet<int>(Ints.SelectMany(run => Enumerable.Range(run.Key, -run.Value)));
            all.UnionWith(iterations);

            TotalIterations = all.Count;
            Ints = new Dictionary<int, int>();
            foreach (var iteration in all)
                AddRun(iteration, 1);
        }

        private void AddRun(int first, int length)
        {
            var last = Ints.LastOrDefault();

            if (Ints.Count > 0 && last.Key - last.Value == first)
                Ints[last.Key] = last.Value - length;
            else
                Ints[first] = -length;
        }

        public override string ToString()
        {
            return TotalIterations.ToString();
        }
    }
}
