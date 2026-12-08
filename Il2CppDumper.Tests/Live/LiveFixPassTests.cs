using Il2CppDumper.Live;
using Il2CppDumper.Tests.Browse;

namespace Il2CppDumper.Tests.Live;

/// <summary>Counts reads, to see whether a lookup scans memory again.</summary>
internal sealed class CountingMemory(IProcessMemory inner) : IProcessMemory
{
    public int Reads;

    public bool TryRead(ulong address, Span<byte> buffer)
    {
        Interlocked.Increment(ref Reads);
        return inner.TryRead(address, buffer);
    }

    public bool TryWrite(ulong address, ReadOnlySpan<byte> data) => inner.TryWrite(address, data);
    public IReadOnlyList<MemoryRegion> Regions() => inner.Regions();
    public bool HasExited => inner.HasExited;
}

[Collection(FixtureHoldCollection.Name)]
public class LiveFixPassTests(HoldSession s) : IClassFixture<HoldSession>
{
    private IReadOnlyList<LiveValue> Statics(LiveObjects o)
    {
        Assert.Null(s.Runtime.FindClass("Fixture.HoldRoot", out var root));
        return o.ReadStatics(root);
    }

    [Fact]
    public void Boxed_struct_fields_skip_the_header()
    {
        var objects = new LiveObjects(s.Runtime);
        var boxed = objects.ReadObject(LiveObjectsTests.V(Statics(objects), "boxed").Reference!.Value);
        Assert.Equal("31", LiveObjectsTests.V(boxed, "x").Text);
        Assert.Equal("4.5", LiveObjectsTests.V(boxed, "y").Text);
    }

    [Fact]
    public void Nested_class_has_its_full_name()
    {
        var objects = new LiveObjects(s.Runtime);
        var nested = LiveObjectsTests.V(Statics(objects), "nested");
        // The browser's name for a nested type: declaring type + name (dump.cs puts nested types in no namespace).
        Assert.StartsWith("Outer.Inner @0x", nested.Text);
        Assert.Equal("Outer.Inner", s.Runtime.TypeName(s.Process.U64(nested.Reference!.Value)!.Value));
        Assert.Equal("Fixture.HoldItem", s.Runtime.TypeName(s.Class("Fixture.HoldItem")));
    }

    [Fact]
    public async Task Native_pointers_and_runtime_internals_are_read_only()
    {
        var objects = new LiveObjects(s.Runtime);
        var runner = await InstanceScanner.ScanAsync(s.Runtime, objects, s.Class("Fixture.HoldRunner"), null, CancellationToken.None);
        Assert.NotEmpty(runner); // dead runner objects can appear too (scan results are candidates)
        var fields = objects.ReadObject(runner[0].Address);
        Assert.Equal("네이티브 포인터는 바꿀 수 없습니다", LiveObjectsTests.V(fields, "m_CachedPtr").ReadOnly);

        var first = objects.ReadObject(LiveObjectsTests.V(Statics(objects), "first").Reference!.Value);
        var text = objects.ReadObject(LiveObjectsTests.V(first, "label").Reference!.Value);
        Assert.All(text, v => Assert.NotNull(v.ReadOnly));
        var list = objects.ReadObject(LiveObjectsTests.V(first, "list").Reference!.Value);
        Assert.NotNull(LiveObjectsTests.V(list, "_size").ReadOnly);
    }

    [Fact]
    public void Failed_class_lookup_is_cached()
    {
        var counting = new CountingMemory(s.Process);
        var ga = s.Process.Modules().Single(m => m.Name.Equals("GameAssembly.dll", StringComparison.OrdinalIgnoreCase));
        var rt = LiveRuntime.Create(counting, ga.Base, s.Model, s.Model.Symbols.Script);
        Assert.NotNull(rt.FindClass("Fixture.Literals", out _)); // never given a runtime class
        var first = counting.Reads;
        Assert.NotNull(rt.FindClass("Fixture.Literals", out _));
        Assert.True(counting.Reads - first < 10, $"second lookup read memory {counting.Reads - first} times");
    }

    [Fact]
    public void Concurrent_lookups_keep_the_cache_whole()
    {
        var ga = s.Process.Modules().Single(m => m.Name.Equals("GameAssembly.dll", StringComparison.OrdinalIgnoreCase));
        var names = new[] { "Fixture.HoldRoot", "Fixture.HoldItem", "Fixture.HoldPoint", "Fixture.HoldRunner", "Fixture.Calc", "Fixture.Toggles", "Outer.Inner", "Fixture.Circle" };
        for (var round = 0; round < 20; round++)
        {
            var rt = LiveRuntime.Create(s.Process, ga.Base, s.Model, s.Model.Symbols.Script);
            Parallel.For(0, 64, i => rt.FindByHandle(GameModelTests.Type(s.Model, names[i % names.Length]).TypeDefIndex));
            foreach (var n in names)
            {
                Assert.Null(rt.FindClass(n, out var p));
                Assert.Equal(n, rt.TypeName(p));
            }
        }
    }
}

[Collection(FixtureHoldCollection.Name)]
public class LiveFixPassWriteTests
{
    private static (FixtureHold, GameProcess, LiveRuntime) Attach()
    {
        var hold = FixtureHold.Start();
        var p = GameProcess.Open(hold.Process.Id);
        var model = GameModelTests.Fixture();
        var ga = p.Modules().Single(m => m.Name.Equals("GameAssembly.dll", StringComparison.OrdinalIgnoreCase));
        return (hold, p, LiveRuntime.Create(p, ga.Base, model, model.Symbols.Script));
    }

    [Fact]
    public void Boxed_struct_write_reaches_the_value()
    {
        var (hold, p, rt) = Attach();
        using (hold)
        using (p)
        {
            var objects = new LiveObjects(rt);
            Assert.Null(rt.FindClass("Fixture.HoldRoot", out var root));
            var boxedAddress = LiveObjectsTests.V(objects.ReadStatics(root), "boxed").Reference!.Value;
            var klass = p.U64(boxedAddress);
            Assert.Null(objects.Write(LiveObjectsTests.V(objects.ReadObject(boxedAddress), "x"), "32"));
            Assert.Equal(klass, p.U64(boxedAddress)); // the class pointer is untouched
            Assert.Equal("32", hold.Stop()["boxed.x"]);
        }
    }

    [Fact]
    public void Enum_accepts_its_shown_text()
    {
        var (hold, p, rt) = Attach();
        using (hold)
        using (p)
        {
            var objects = new LiveObjects(rt);
            var (_, first) = LiveObjectsTests.Open(rt, objects);
            Assert.Null(objects.Write(LiveObjectsTests.V(first, "kind"), "Two (2)"));
            Assert.Equal("Two", hold.Stop()["first.kind"]);
        }
    }
}

public class FreezeKeyTests
{
    [Fact]
    public void Freeze_is_found_again_after_reopening()
    {
        var m = new FakeMemory();
        m.Add(0x1000, 0x40);
        m.PutU64(0x1000, 0xAAA0);
        var type = LiveType.Integer("int", 4, int.MinValue, int.MaxValue);
        LiveValue Open(string shown) => new(new LiveField("a", type with { Args = [] }, 0x10, false, null), new LiveTarget(0x1010, 0x1000, 0xAAA0), shown, null, null, null);
        using var freeze = new FreezeList(new LiveObjects(m), m, TimeSpan.FromMilliseconds(20));
        Assert.Null(freeze.Freeze(Open("0"), "5"));
        var reopened = Open("5"); // read again later: same place, different shown text and new type instances
        Assert.True(freeze.IsFrozen(reopened));
        freeze.Unfreeze(reopened);
        Assert.Empty(freeze.Frozen);
    }
}
