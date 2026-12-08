using Il2CppDumper.Live;

namespace Il2CppDumper.Tests.Live;

/// <summary>Process memory made of byte arrays at chosen addresses; records writes; can pretend the game exited.</summary>
public sealed class FakeMemory : ILiveProcess
{
    private readonly List<(ulong Base, byte[] Bytes, bool Writable, bool Private)> blocks = [];

    public List<(ulong Address, byte[] Data)> Writes { get; } = [];
    public bool HasExited { get; set; }
    public int Pid { get; set; } = 4242;
    public bool Is64Bit { get; set; } = true;
    public List<ModuleInfo> ModuleList { get; } = [];
    public Dictionary<string, byte[]> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Adds a block of memory and returns it so tests can poke values.</summary>
    public byte[] Add(ulong address, int size, bool writable = true, bool isPrivate = true)
    {
        var bytes = new byte[size];
        blocks.Add((address, bytes, writable, isPrivate));
        return bytes;
    }

    public void PutU64(ulong address, ulong value) => Put(address, BitConverter.GetBytes(value));

    public void PutI32(ulong address, int value) => Put(address, BitConverter.GetBytes(value));

    public void Put(ulong address, byte[] data)
    {
        var (b, bytes, _, _) = blocks.Single(x => address >= x.Base && address + (ulong)data.Length <= x.Base + (ulong)x.Bytes.Length);
        data.CopyTo(bytes, (int)(address - b));
    }

    public bool TryRead(ulong address, Span<byte> buffer)
    {
        foreach (var (b, bytes, _, _) in blocks)
        {
            if (address >= b && address + (ulong)buffer.Length <= b + (ulong)bytes.Length)
            {
                bytes.AsSpan((int)(address - b), buffer.Length).CopyTo(buffer);
                return true;
            }
        }
        return false;
    }

    public bool TryWrite(ulong address, ReadOnlySpan<byte> data)
    {
        foreach (var (b, bytes, writable, _) in blocks)
        {
            if (writable && address >= b && address + (ulong)data.Length <= b + (ulong)bytes.Length)
            {
                data.CopyTo(bytes.AsSpan((int)(address - b)));
                Writes.Add((address, data.ToArray()));
                return true;
            }
        }
        return false;
    }

    public IReadOnlyList<MemoryRegion> Regions() => blocks.Select(x => new MemoryRegion(x.Base, (ulong)x.Bytes.Length, x.Writable, x.Private)).ToList();

    public IReadOnlyList<ModuleInfo> Modules() => ModuleList;

    public byte[]? ModuleHeader(string moduleName, int size) => Headers.TryGetValue(moduleName, out var h) ? h.Take(size).ToArray() : null;

    public void Dispose()
    {
    }
}
