using System.Runtime.InteropServices;
using Il2CppDumper.Game;
using Il2CppDumper.Live;
using Il2CppDumper.Mods;
using Il2CppDumper.Tests.Samples;

namespace Il2CppDumper.Tests.Live;

public class GameProcessTests
{
    [Fact]
    public void Reads_and_writes_own_process()
    {
        var data = new byte[16];
        data[0] = 0x5A;
        var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            var address = (ulong)handle.AddrOfPinnedObject();
            using var p = GameProcess.Open(Environment.ProcessId);
            Assert.True(p.Is64Bit);
            Assert.Equal((byte)0x5A, p.Bytes(address, 1)![0]);
            Assert.True(p.TryWrite(address + 8, BitConverter.GetBytes(0x1122334455667788UL)));
            Assert.Equal(0x1122334455667788UL, BitConverter.ToUInt64(data, 8));
            Assert.Equal(0x1122334455667788UL, p.U64(address + 8));
            Assert.Contains(p.Regions(), r => r.Writable && address >= r.Base && address < r.Base + r.Size);
            Assert.Contains(p.Modules(), m => m.Name.Equals("Il2CppDumper.Core.dll", StringComparison.OrdinalIgnoreCase));
            Assert.False(p.HasExited);
        }
        finally
        {
            handle.Free();
        }
    }

    [Fact]
    public void Unreadable_address_returns_null()
    {
        using var p = GameProcess.Open(Environment.ProcessId);
        Assert.Null(p.U64(0x10));
        Assert.Null(p.Utf8Z(0x10));
    }

    [Fact]
    public void Reader_helpers_decode_strings_and_ints()
    {
        var m = new FakeMemory();
        m.Add(0x1000, 64);
        m.Put(0x1000, "Hold\0"u8.ToArray());
        m.Put(0x1010, [0x41, 0, 0x00, 0xAC]); // "A가" in UTF-16LE
        m.PutI32(0x1020, -5);
        Assert.Equal("Hold", m.Utf8Z(0x1000));
        Assert.Equal("A가", m.Utf16(0x1010, 2));
        Assert.Equal(-5, m.I32(0x1020));
        Assert.Null(m.I32(0x2000));
    }

    [Fact]
    public void Pe_identity_ignores_trailing_cave_section()
    {
        var image = File.ReadAllBytes(TestFiles.FixtureOrSkip().Binary); // a game binary with room for a section
        var original = PeIdentity.Of(image.AsSpan(0, 4096));
        var patched = PeCodeSection.AddSection(image, ".il2dmp", [0xC3]);
        Assert.True(original.SameCode(PeIdentity.Of(patched.AsSpan(0, 4096))));
        Assert.True(PeIdentity.Of(patched.AsSpan(0, 4096)).SameCode(original));

        var stamped = (byte[])image.Clone();
        var lfanew = BitConverter.ToInt32(stamped, 0x3C);
        stamped[lfanew + 8] ^= 0xFF; // TimeDateStamp
        Assert.False(original.SameCode(PeIdentity.Of(stamped.AsSpan(0, 4096))));

        var resized = (byte[])image.Clone();
        var table = lfanew + 24 + BitConverter.ToUInt16(resized, lfanew + 20);
        resized[table + 8] ^= 0x10; // first section's VirtualSize
        Assert.False(original.SameCode(PeIdentity.Of(resized.AsSpan(0, 4096))));
    }

    // ---------------------------------------------------------------- attach

    private static (GameLocation Game, string Exe) Game()
    {
        var root = Path.Combine(TempDir.Create("live"), "Game");
        Directory.CreateDirectory(Path.Combine(root, "Hold_Data"));
        var exe = Path.Combine(root, "Hold.exe");
        File.WriteAllBytes(exe, [0]);
        var game = new GameLocation(root, Path.Combine(root, "GameAssembly.dll"), "m", "Hold", "6000.6.11f1", LocateError.None) { DataFolderName = "Hold_Data" };
        return (game, exe);
    }

    private static readonly byte[] Header = File.ReadAllBytes(TestFiles.AnyPe()).AsSpan(0, 4096).ToArray();

    private static FakeMemory Target(int pid, params string[] modules)
    {
        var m = new FakeMemory { Pid = pid };
        m.ModuleList.Add(new ModuleInfo("GameAssembly.dll", 0x180000000, 0x1000, "x"));
        foreach (var name in modules)
        {
            m.ModuleList.Add(new ModuleInfo(name, 0x7FF000000000, 0x1000, name));
        }
        m.Headers["GameAssembly.dll"] = Header;
        return m;
    }

    [Fact]
    public void Attaches_to_the_matching_process()
    {
        var (game, exe) = Game();
        var r = LiveAttach.Attach(game, PeIdentity.Of(Header), _ => throw new InvalidOperationException("no question expected"),
            () => [(1, @"C:\other.exe"), (7, exe.ToUpperInvariant())], pid => Target(pid));
        Assert.Null(r.Error);
        Assert.Equal(7, r.Process!.Pid);
    }

    [Fact]
    public void No_matching_process_says_not_running()
    {
        var (game, _) = Game();
        var r = LiveAttach.Attach(game, PeIdentity.Of(Header), _ => null, () => [(1, @"C:\a.exe"), (2, null)], pid => Target(pid));
        Assert.Null(r.Process);
        Assert.Equal("게임이 실행 중이 아닙니다. 게임을 켠 뒤 다시 연결하세요.", r.Error);
    }

    [Fact]
    public void Two_matching_processes_ask_which()
    {
        var (game, exe) = Game();
        IReadOnlyList<int>? asked = null;
        var cancelled = LiveAttach.Attach(game, PeIdentity.Of(Header), c => { asked = c; return null; }, () => [(3, exe), (4, exe)], pid => Target(pid));
        Assert.Equal([3, 4], asked);
        Assert.Null(cancelled.Process);
        Assert.Null(cancelled.Error);
        var picked = LiveAttach.Attach(game, PeIdentity.Of(Header), c => c[1], () => [(3, exe), (4, exe)], pid => Target(pid));
        Assert.Equal(4, picked.Process!.Pid);
    }

    [Fact]
    public void Anti_cheat_module_is_refused()
    {
        var (game, exe) = Game();
        var r = LiveAttach.Attach(game, PeIdentity.Of(Header), _ => null, () => [(5, exe)], pid => Target(pid, "EasyAntiCheat_x64.dll"));
        Assert.Null(r.Process);
        Assert.Equal("이 게임에는 보호 장치가 있어 연결하지 않습니다. 이 도구는 보호를 우회하지 않습니다.", r.Error);
    }

    [Fact]
    public void Thirty_two_bit_process_is_refused()
    {
        var (game, exe) = Game();
        var r = LiveAttach.Attach(game, PeIdentity.Of(Header), _ => null, () => [(5, exe)], pid => { var t = Target(pid); t.Is64Bit = false; return t; });
        Assert.Equal("64비트 게임만 지원합니다", r.Error);
    }

    [Fact]
    public void Different_binary_is_refused()
    {
        var (game, exe) = Game();
        var other = (byte[])Header.Clone();
        other[BitConverter.ToInt32(other, 0x3C) + 8] ^= 0xFF;
        var r = LiveAttach.Attach(game, PeIdentity.Of(other), _ => null, () => [(5, exe)], pid => Target(pid));
        Assert.Null(r.Process);
        Assert.Equal("실행 중인 게임이 분석한 파일과 다릅니다(게임이 업데이트되었으면 GUI에서 게임을 다시 여세요).", r.Error);
    }
}
