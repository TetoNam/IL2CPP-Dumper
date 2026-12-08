using Il2CppDumper.Live;

namespace Il2CppDumper.Tests.Live;

[Collection(FixtureHoldCollection.Name)]
public class InstanceScannerTests(HoldSession s) : IClassFixture<HoldSession>
{
    private const ulong Klass = 0x7000_0000;

    [Fact]
    public async Task Finds_the_three_items()
    {
        var objects = new LiveObjects(s.Runtime);
        var item = s.Class("Fixture.HoldItem");
        var found = await InstanceScanner.ScanAsync(s.Runtime, objects, item, null, CancellationToken.None);
        var all = LiveObjectsTests.V(objects.ReadStatics(s.Class("Fixture.HoldRoot")), "all").Children!.Select(c => c.Reference!.Value).ToList();
        Assert.Equal(3, all.Count);
        Assert.All(all, a => Assert.Contains(found, f => f.Address == a));
        Assert.Contains(found, f => f.Address == all[0] && f.Summary.Contains("id=101"));
    }

    [Fact]
    public async Task Unused_class_has_no_objects()
    {
        var found = await InstanceScanner.ScanAsync(s.Runtime, new LiveObjects(s.Runtime), s.Class("Fixture.UnusedHold"), null, CancellationToken.None);
        Assert.Empty(found);
    }

    private static Task<IReadOnlyList<FoundObject>> Scan(FakeMemory m, CancellationToken token = default)
        => InstanceScanner.ScanAsync(m, Klass, 0x20, [0x18], a => $"at {a:X}", null, token);

    [Fact]
    public async Task Rejects_fake_candidates()
    {
        var m = new FakeMemory();
        m.Add(0x10000, 0x100);
        m.PutU64(0x10000, Klass);                  // good: monitor 0, reference 0
        m.PutU64(0x10040, Klass);                  // bad monitor
        m.PutU64(0x10048, 0xDEAD_0000_0000);
        m.PutU64(0x10080, Klass);                  // bad reference field
        m.PutU64(0x10098, 0xBEEF_0000_0000);
        m.PutU64(0x100E8, Klass);                  // object would end past the region
        m.PutU64(0x10028, Klass);                  // not on a 16-byte boundary (GC objects always are)
        m.PutU64(0x100A0, Klass);                  // "monitor" is a class structure (its +0x78 points at itself)
        m.PutU64(0x100A8, 0x30000);
        m.Add(0x30000, 0x100);
        m.PutU64(0x30078, 0x30000);
        m.Add(0x20000, 0x40, writable: false);
        m.PutU64(0x20000, Klass);                  // not writable heap memory
        var found = await Scan(m);
        Assert.Equal([0x10000UL], found.Select(f => f.Address));
    }

    [Fact]
    public async Task Scan_can_be_cancelled()
    {
        var m = new FakeMemory();
        m.Add(0x10000, 64 << 20);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Scan(m, cts.Token));
    }

    [Fact]
    public async Task Scan_ends_when_game_exits()
    {
        var m = new FakeMemory { HasExited = true };
        m.Add(0x10000, 0x100);
        var ex = await Assert.ThrowsAsync<GameExitedException>(() => Scan(m));
        Assert.Equal("게임이 종료되었습니다", ex.Message);
    }

    [Fact]
    public async Task Result_is_capped_at_500()
    {
        var m = new FakeMemory();
        m.Add(0x10000, 600 * 0x20);
        for (var i = 0; i < 600; i++)
        {
            m.PutU64(0x10000 + (ulong)(i * 0x20), Klass);
        }
        Assert.Equal(500, (await Scan(m)).Count);
    }
}
