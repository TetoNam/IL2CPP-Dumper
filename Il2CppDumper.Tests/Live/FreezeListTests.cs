using System.Globalization;
using Il2CppDumper.Live;
using Il2CppDumper.Tests.Browse;

namespace Il2CppDumper.Tests.Live;

[Collection(FixtureHoldCollection.Name)]
public class FreezeListTests
{
    [Fact]
    public void Freeze_holds_a_value_the_game_changes()
    {
        using var hold = FixtureHold.Start();
        using var p = GameProcess.Open(hold.Process.Id);
        var model = GameModelTests.Fixture();
        var rt = LiveRuntime.Create(p, p.Modules().Single(m => m.Name.Equals("GameAssembly.dll", StringComparison.OrdinalIgnoreCase)).Base, model, model.Symbols.Script);
        var objects = new LiveObjects(rt);
        Assert.Null(rt.FindClass("Fixture.HoldRoot", out var root));
        Thread.Sleep(1000);
        var ticking = LiveObjectsTests.V(objects.ReadStatics(root), "ticking");
        var before = long.Parse(objects.Text(ticking), CultureInfo.InvariantCulture); // the game counts frames
        using var freeze = new FreezeList(objects, p);
        Assert.Null(freeze.Freeze(ticking, "5"));
        Thread.Sleep(300);
        var samples = new List<long>();
        for (var i = 0; i < 10; i++)
        {
            samples.Add(long.Parse(objects.Text(ticking), CultureInfo.InvariantCulture));
            Thread.Sleep(50);
        }
        // Frozen, the value is put back to 5 every 100 ms, so it stays far below where the free-running counter was.
        Assert.True(samples.Max() < before, $"before {before}, while frozen {string.Join(",", samples)}");
        Assert.Single(freeze.Frozen);
    }

    private static (FakeMemory Memory, LiveObjects Objects, LiveValue A, LiveValue B) Fake()
    {
        var m = new FakeMemory();
        m.Add(0x1000, 0x100);
        m.PutU64(0x1000, 0xAAA0);
        m.PutU64(0x1080, 0xBBB0);
        var type = LiveType.Integer("int", 4, int.MinValue, int.MaxValue);
        var a = new LiveValue(new LiveField("a", type, 0x10, false, null), new LiveTarget(0x1010, 0x1000, 0xAAA0), "0", null, null, null);
        var b = new LiveValue(new LiveField("b", type, 0x10, false, null), new LiveTarget(0x1090, 0x1080, 0xBBB0), "0", null, null, null);
        return (m, new LiveObjects(m), a, b);
    }

    [Fact]
    public void Game_exit_releases_freezes()
    {
        var (m, objects, a, b) = Fake();
        using var freeze = new FreezeList(objects, m, TimeSpan.FromMilliseconds(20));
        Assert.Null(freeze.Freeze(a, "1"));
        Assert.Null(freeze.Freeze(b, "2"));
        using var exited = new ManualResetEventSlim();
        freeze.GameExited += exited.Set;
        m.HasExited = true;
        Assert.True(exited.Wait(TimeSpan.FromMilliseconds(500)));
        Assert.Empty(freeze.Frozen);
    }

    [Fact]
    public void Vanished_object_releases_only_that_freeze()
    {
        var (m, objects, a, b) = Fake();
        using var freeze = new FreezeList(objects, m, TimeSpan.FromMilliseconds(20));
        Assert.Null(freeze.Freeze(a, "1"));
        Assert.Null(freeze.Freeze(b, "2"));
        using var released = new ManualResetEventSlim();
        (LiveValue Value, string Reason)? got = null;
        freeze.Released += (v, reason) => { got = (v, reason); released.Set(); };
        m.PutU64(0x1000, 0xCCC0); // object a was freed and reused
        m.PutI32(0x1010, 99);      // its slot no longer holds the frozen value
        Assert.True(released.Wait(TimeSpan.FromMilliseconds(500)));
        Assert.Same(a, got!.Value.Value);
        Assert.Equal("객체가 사라졌거나 바뀌었습니다. 다시 찾아 주세요", got.Value.Reason);
        Assert.Equal([b], freeze.Frozen);
        m.PutI32(0x1090, 50);      // b is still put back
        Thread.Sleep(150);
        Assert.Equal(2, m.I32(0x1090));
    }
}
