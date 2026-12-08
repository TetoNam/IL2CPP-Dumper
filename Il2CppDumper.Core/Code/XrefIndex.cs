using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Il2CppDumper.Code
{
    /// <summary>
    /// Direct references only: which functions call/jump to a function start, and which functions read a metadata usage slot
    /// (string literal, type info, method, field). Built by disassembling every function once. Results are function start RVAs.
    /// </summary>
    public sealed class XrefIndex
    {
        private static readonly IReadOnlyList<ulong> None = [];
        private readonly Dictionary<ulong, ulong[]> callers;
        private readonly Dictionary<ulong, ulong[]> slotUsers;

        private XrefIndex(Dictionary<ulong, ulong[]> callers, Dictionary<ulong, ulong[]> slotUsers)
        {
            this.callers = callers;
            this.slotUsers = slotUsers;
        }

        public static XrefIndex Build(CodeReader reader, IEnumerable<ulong> functionStarts, IProgress<double> progress, CancellationToken ct)
        {
            var starts = functionStarts.Distinct().ToArray();
            var callers = new Dictionary<ulong, SortedSet<ulong>>();
            var slots = new Dictionary<ulong, SortedSet<ulong>>();
            for (var i = 0; i < starts.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                var start = starts[i];
                foreach (var line in reader.Disassemble(start).Lines)
                {
                    if (line.Ref is not { } r)
                    {
                        continue;
                    }
                    var target = r.Kind == RefKind.Data ? slots : callers;
                    if (r.Kind == RefKind.Jump && r.Names.Count == 0)
                    {
                        continue; // jumps inside the function, not to another function
                    }
                    if (!target.TryGetValue(r.TargetRva, out var set))
                    {
                        target[r.TargetRva] = set = new SortedSet<ulong>();
                    }
                    set.Add(start);
                }
                if (progress != null && (i % 1024 == 0 || i == starts.Length - 1))
                {
                    progress.Report((i + 1) / (double)starts.Length);
                }
            }
            return new XrefIndex(callers.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray()), slots.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray()));
        }

        /// <summary>Functions with a direct call (or tail jump) to <paramref name="targetRva"/>, ascending.</summary>
        public IReadOnlyList<ulong> CallersOf(ulong targetRva) => callers.TryGetValue(targetRva, out var a) ? a : None;

        /// <summary>Functions that read the metadata usage slot at <paramref name="slotRva"/>, ascending.</summary>
        public IReadOnlyList<ulong> UsersOfSlot(ulong slotRva) => slotUsers.TryGetValue(slotRva, out var a) ? a : None;
    }
}
