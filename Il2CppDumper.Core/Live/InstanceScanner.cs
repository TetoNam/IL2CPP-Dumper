using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Il2CppDumper.Live
{
    /// <param name="Summary">The first scalar fields as "name=value", to tell objects apart.</param>
    public sealed record FoundObject(ulong Address, string Summary);

    /// <summary>
    /// Finds objects of a class by scanning the game's writable heap for its class pointer at an object start, keeping only
    /// candidates that look like objects (monitor and reference fields null or readable, the object inside the region).
    /// Objects the garbage collector has not reclaimed yet can still appear.
    /// </summary>
    public static class InstanceScanner
    {
        public const int MaxResults = 500;
        private const int ChunkSize = 4 << 20;
        private const ulong ObjectAlignment = 16;

        public static Task<IReadOnlyList<FoundObject>> ScanAsync(LiveRuntime runtime, LiveObjects objects, ulong classPtr,
            IProgress<double> progress, CancellationToken token)
            => Task.Run(() =>
            {
                // Reading the class's fields can scan memory too, so it runs in the background with the scan itself.
                var mem = runtime.Memory;
                var size = mem.I32(classPtr + RuntimeLayout.ClassInstanceSize) ?? 0;
                var references = runtime.ObjectFields(classPtr)
                    .Where(f => f.Type.Kind is LiveKind.Reference or LiveKind.String or LiveKind.Array or LiveKind.List or LiveKind.Dictionary or LiveKind.Set)
                    .Select(f => f.Offset).ToList();
                return ScanAsync(mem, classPtr, size, references, a => objects.Summary(a, 4), progress, token);
            }, token);

        /// <param name="instanceSize">Bytes of one object (header included).</param>
        /// <param name="referenceOffsets">Offsets of reference fields: each must hold 0 or a readable address.</param>
        public static Task<IReadOnlyList<FoundObject>> ScanAsync(IProcessMemory mem, ulong classPtr, int instanceSize,
            IReadOnlyList<int> referenceOffsets, Func<ulong, string> summarize, IProgress<double> progress, CancellationToken token)
            => Task.Run<IReadOnlyList<FoundObject>>(() =>
            {
                var regions = mem.Regions().Where(r => r.Writable && r.Private).ToList();
                var total = Math.Max(1UL, regions.Aggregate(0UL, (s, r) => s + r.Size));
                ulong done = 0;
                var found = new List<FoundObject>();
                var buffer = new byte[ChunkSize];
                foreach (var r in regions)
                {
                    for (ulong at = 0; at < r.Size; at += ChunkSize)
                    {
                        token.ThrowIfCancellationRequested();
                        if (mem.HasExited)
                        {
                            throw new GameExitedException();
                        }
                        var n = (int)Math.Min((ulong)ChunkSize, r.Size - at);
                        done += (ulong)n;
                        progress?.Report((double)done / total);
                        if (!mem.TryRead(r.Base + at, buffer.AsSpan(0, n)))
                        {
                            continue;
                        }
                        var words = MemoryMarshal.Cast<byte, ulong>(buffer.AsSpan(0, n & ~7));
                        for (var w = 0; w < words.Length; w++)
                        {
                            if (words[w] != classPtr)
                            {
                                continue;
                            }
                            var address = r.Base + at + (ulong)(w * 8);
                            if (LooksLikeObject(mem, address, instanceSize, referenceOffsets, r))
                            {
                                found.Add(new FoundObject(address, summarize(address)));
                                if (found.Count >= MaxResults)
                                {
                                    return found;
                                }
                            }
                        }
                    }
                }
                progress?.Report(1);
                return found;
            }, token);

        private static bool LooksLikeObject(IProcessMemory mem, ulong address, int instanceSize, IReadOnlyList<int> references, MemoryRegion r)
        {
            // GC objects start on a 16-byte granule; anything else holding the class pointer (a class structure's own
            // element_class / castClass / klass fields, tables) is not an object.
            if (address % ObjectAlignment != 0 || instanceSize < RuntimeLayout.FirstField || address + (ulong)instanceSize > r.Base + r.Size)
            {
                return false;
            }
            var monitor = mem.U64(address + RuntimeLayout.ObjectMonitor);
            if (!NullOrReadable(mem, monitor) || (monitor is { } m && m != 0 && mem.U64(m + RuntimeLayout.ClassSelf) == m))
            {
                return false; // a real monitor never is a class structure (whose klass field points at itself)
            }
            foreach (var o in references)
            {
                if (!NullOrReadable(mem, mem.U64(address + (ulong)o)))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool NullOrReadable(IProcessMemory mem, ulong? pointer)
        {
            Span<byte> probe = stackalloc byte[1];
            return pointer is { } v && (v == 0 || mem.TryRead(v, probe));
        }
    }
}
