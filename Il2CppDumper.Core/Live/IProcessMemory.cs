using System;
using System.Collections.Generic;
using System.Text;

namespace Il2CppDumper.Live
{
    /// <param name="Private">MEM_PRIVATE (heap) rather than an image or a mapped file.</param>
    public sealed record MemoryRegion(ulong Base, ulong Size, bool Writable, bool Private);

    public sealed record ModuleInfo(string Name, ulong Base, uint Size, string Path);

    /// <summary>Reading and writing another process's memory.</summary>
    public interface IProcessMemory
    {
        bool TryRead(ulong address, Span<byte> buffer);

        bool TryWrite(ulong address, ReadOnlySpan<byte> data);

        /// <summary>Committed readable regions (read-only ones too, e.g. the mapped metadata), with whether each is writable.</summary>
        IReadOnlyList<MemoryRegion> Regions();

        bool HasExited { get; }
    }

    /// <summary>A process the live editor attaches to (the real one, or a fake in tests).</summary>
    public interface ILiveProcess : IProcessMemory, IDisposable
    {
        int Pid { get; }

        bool Is64Bit { get; }

        IReadOnlyList<ModuleInfo> Modules();

        /// <summary>The first <paramref name="size"/> bytes of a loaded module's image, or null.</summary>
        byte[] ModuleHeader(string moduleName, int size);
    }

    /// <summary>Typed reads over <see cref="IProcessMemory"/>; null when the memory cannot be read.</summary>
    public static class MemoryReader
    {
        public static ulong? U64(this IProcessMemory m, ulong a)
        {
            Span<byte> b = stackalloc byte[8];
            return m.TryRead(a, b) ? BitConverter.ToUInt64(b) : null;
        }

        public static int? I32(this IProcessMemory m, ulong a)
        {
            Span<byte> b = stackalloc byte[4];
            return m.TryRead(a, b) ? BitConverter.ToInt32(b) : null;
        }

        public static ushort? U16(this IProcessMemory m, ulong a)
        {
            Span<byte> b = stackalloc byte[2];
            return m.TryRead(a, b) ? BitConverter.ToUInt16(b) : null;
        }

        public static byte[] Bytes(this IProcessMemory m, ulong a, int n)
        {
            var b = new byte[n];
            return m.TryRead(a, b) ? b : null;
        }

        /// <summary>A zero-terminated UTF-8 string, read in small steps so a string near the end of a region still reads.</summary>
        public static string Utf8Z(this IProcessMemory m, ulong a, int max = 1024)
        {
            var bytes = new List<byte>();
            Span<byte> chunk = stackalloc byte[16];
            while (bytes.Count < max)
            {
                if (!m.TryRead(a + (ulong)bytes.Count, chunk))
                {
                    // fall back to single bytes at a region end
                    Span<byte> one = stackalloc byte[1];
                    if (!m.TryRead(a + (ulong)bytes.Count, one))
                    {
                        return null;
                    }
                    if (one[0] == 0)
                    {
                        return Encoding.UTF8.GetString(bytes.ToArray());
                    }
                    bytes.Add(one[0]);
                    continue;
                }
                foreach (var c in chunk)
                {
                    if (c == 0)
                    {
                        return Encoding.UTF8.GetString(bytes.ToArray());
                    }
                    bytes.Add(c);
                }
            }
            return null;
        }

        public static string Utf16(this IProcessMemory m, ulong a, int chars)
        {
            if (chars < 0 || chars > 1 << 20)
            {
                return null;
            }
            var b = m.Bytes(a, chars * 2);
            return b == null ? null : Encoding.Unicode.GetString(b);
        }
    }
}
