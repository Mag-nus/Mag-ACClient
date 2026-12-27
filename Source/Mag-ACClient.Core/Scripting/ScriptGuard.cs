using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using Lua;
using Lua.Runtime;

namespace Mag_ACClient.Core.Scripting
{
    /// <summary>
    /// Keeps a script to its limits. It looks in every few instructions of the script's code, and at the end of each of its turns.
    /// Whatever it finds, the script can't catch it: pcall catches errors, and this stops the script.
    /// It can't look in while one of Lua's own functions runs, such as a string.find with a pattern that takes very long.
    /// </summary>
    internal sealed class ScriptGuard
    {
        // A string can double with each few instructions, so this isn't many. Looking in costs the script some 5% of its speed.
        private const int InstructionsBetweenLooks = 100;

        // What is counted for the time between two looks, at most. More went by because the computer was busy, or in a function of the client's.
        private static readonly long mostBetweenLooks = Stopwatch.Frequency / 4;

        // What a script holds is added up only when it has made at least this much new since the last time.
        private const long LeastBetweenMeasures = 16_000_000;

        // What coroutine.wrap returns keeps its coroutine where what that holds can't be counted. This has it in the script's reach as well.
        private const string Wrap = @"
            local wrap, running, type = coroutine.wrap, coroutine.running, type
            function coroutine.wrap(f)
                if type(f) ~= 'function' then return wrap(f) end
                local made = f
                local step = wrap(function(...) made = running() return f(...) end)
                return function(...) local held = made return step(...) end
            end";

        private readonly ScriptLimits limits;
        private readonly Func<IEnumerable<object>> getRoots;
        private readonly Action<string> stop;
        private readonly CancellationToken stopped;

        private long lastLook;
        private long ran;

        // The thread the turn is on, and what that thread had allocated when it was last looked at.
        private int thread;
        private long threadAllocated;

        private long allocated;
        private long held;

        /// <param name="getRoots">What the script's code can get at everything it holds from: states, tables and functions.</param>
        /// <param name="stop">Stops the script, given why.</param>
        /// <param name="stopped">Cancelled once the script is stopped.</param>
        public ScriptGuard(ScriptLimits limits, Func<IEnumerable<object>> getRoots, Action<string> stop, CancellationToken stopped)
        {
            this.limits = limits;
            this.getRoots = getRoots;
            this.stop = stop;
            this.stopped = stopped;
        }

        /// <summary>
        /// Watches the code that runs in a state, and in the coroutines and threads made from it.
        /// </summary>
        public async Task WatchAsync(LuaState state)
        {
            await state.DoStringAsync(Wrap, "=coroutine.wrap", stopped).ConfigureAwait(false);
            state.SetHook(new LuaFunction("guard", Look), string.Empty, InstructionsBetweenLooks);
        }

        /// <summary>
        /// The script's code goes on, on this thread.
        /// </summary>
        public void BeginTurn()
        {
            ran = 0;
            lastLook = Stopwatch.GetTimestamp();
            thread = Environment.CurrentManagedThreadId;
            threadAllocated = GC.GetAllocatedBytesForCurrentThread();
        }

        /// <summary>
        /// The script's code is about to wait or is through. A short piece of it may have ended before the first look.
        /// </summary>
        public void EndTurn()
        {
            if (HoldsTooMuch())
                stop(TooMuch());
        }

        private ValueTask<int> Look(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var now = Stopwatch.GetTimestamp();
            ran += Math.Min(now - lastLook, mostBetweenLooks);
            lastLook = now;

            string problem = null;

            if (ran > limits.MaxRunTime.TotalSeconds * Stopwatch.Frequency)
                problem = $"the script ran for {limits.MaxRunTime.TotalSeconds:0.#} seconds without a wait, such as a sleep, and was stopped";
            else if (HoldsTooMuch())
                problem = TooMuch();

            if (problem == null)
                return new ValueTask<int>(0);

            stop(Where(context.State) + problem);
            throw new OperationCanceledException(stopped);
        }

        private string TooMuch()
        {
            return $"the script holds more than {limits.MaxMemory / 1_000_000} MB, and was stopped";
        }

        private bool HoldsTooMuch()
        {
            var bytes = GC.GetAllocatedBytesForCurrentThread();

            // A function of the client's may have gone on on another thread.
            if (Environment.CurrentManagedThreadId == thread)
                allocated += bytes - threadAllocated;

            thread = Environment.CurrentManagedThreadId;
            threadAllocated = bytes;

            // Adding it up takes as long as there is much of it, so it is done less often the more there is.
            if (allocated < Math.Max(LeastBetweenMeasures, held))
                return false;

            held = Measure(getRoots(), limits.MaxMemory);
            allocated = 0;
            threadAllocated = GC.GetAllocatedBytesForCurrentThread();
            return held > limits.MaxMemory;
        }

        /// <summary>
        /// The file and line the script is at, as its errors begin with them.
        /// </summary>
        private static string Where(LuaState state)
        {
            foreach (var line in state.GetTraceback().ToString().Split('\n'))
            {
                // After a tab, "loop.lua:4: in function <loop.lua:2>", and "[C#]: in function 'pcall'" for what isn't the script's.
                var end = line.IndexOf(": in ", StringComparison.Ordinal);
                if (end > 0 && line[0] == '\t' && !line.StartsWith("\t[", StringComparison.Ordinal))
                    return line.Substring(1, end - 1) + ": ";
            }

            return string.Empty;
        }

        /// <summary>
        /// About how many bytes there are in all that can be got at from some values. It stops counting once there are more than enough.
        /// </summary>
        internal static long Measure(IEnumerable<object> roots, long enough)
        {
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            var open = new Stack<object>();
            var total = 0L;

            void AddObject(object one)
            {
                if (one != null && seen.Add(one))
                    open.Push(one);
            }

            void Add(LuaValue value)
            {
                switch (value.Type)
                {
                    case LuaValueType.String when value.TryRead<string>(out var text):
                        if (seen.Add(text))
                            total += 32 + 2L * text.Length;

                        break;

                    case LuaValueType.Table when value.TryRead<LuaTable>(out var table):
                        AddObject(table);
                        break;

                    case LuaValueType.Function when value.TryRead<LuaFunction>(out var function):
                        AddObject(function);
                        break;

                    case LuaValueType.Thread when value.TryRead<LuaState>(out var coroutine):
                        AddObject(coroutine);
                        break;
                }
            }

            foreach (var root in roots)
                AddObject(root);

            while (total <= enough && open.TryPop(out var one))
            {
                switch (one)
                {
                    case LuaTable table:
                        total += 96 + 16L * Capacity(table.ArrayLength) + 64L * Capacity(table.HashMapCount);
                        AddObject(table.Metatable);

                        foreach (var (key, value) in table)
                        {
                            Add(key);
                            Add(value);
                        }

                        break;

                    case LuaClosure closure:
                        total += 100;

                        foreach (var captured in closure.UpValues)
                        {
                            total += 40;
                            Add(captured.GetValue());
                        }

                        break;

                    case LuaState state:
                        total += 1000;
                        AddObject(state.Environment);
                        AddObject(state.Registry);

                        foreach (var value in state.GetStackValues())
                            Add(value);

                        break;
                }
            }

            return total;
        }

        // The library makes room in powers of two, and for 8 at first.
        private static long Capacity(int count)
        {
            return count == 0 ? 0 : BitOperations.RoundUpToPowerOf2((uint)Math.Max(count, 8));
        }
    }
}
