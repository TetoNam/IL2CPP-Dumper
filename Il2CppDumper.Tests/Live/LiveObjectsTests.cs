using Il2CppDumper.Live;
using Il2CppDumper.Tests.Browse;

namespace Il2CppDumper.Tests.Live;

[Collection(FixtureHoldCollection.Name)]
public class LiveObjectsTests(HoldSession s) : IClassFixture<HoldSession>
{
    internal static LiveValue V(IEnumerable<LiveValue> values, string name) => values.Single(v => v.Field.Name == name);

    /// <summary>HoldRoot's static fields and the object HoldRoot.first points at.</summary>
    internal static (IReadOnlyList<LiveValue> Statics, IReadOnlyList<LiveValue> First) Open(LiveRuntime rt, LiveObjects objects)
    {
        Assert.Null(rt.FindClass("Fixture.HoldRoot", out var root));
        var statics = objects.ReadStatics(root);
        var first = objects.ReadObject(V(statics, "first").Reference!.Value);
        return (statics, first);
    }

    [Fact]
    public void Reads_all_kinds()
    {
        var objects = new LiveObjects(s.Runtime);
        var (statics, f) = Open(s.Runtime, objects);
        Assert.Equal("1234567", V(statics, "number").Text);
        Assert.Equal("102", V(statics, "currentId").Text);
        Assert.Equal("101", V(f, "id").Text);
        Assert.Equal("7", V(f, "maybe").Text);
        Assert.Equal("0.25", V(f, "ratio").Text);
        Assert.Equal("One (1)", V(f, "kind").Text);
        Assert.Equal("true", V(f, "flag").Text);
        Assert.Equal("5000000000", V(f, "big").Text);
        Assert.Equal("alpha", V(f, "label").Text);
        var point = V(f, "point");
        Assert.Equal("안쪽 필드를 펼쳐서 고치세요", point.ReadOnly); // the struct as a whole is not written
        Assert.Equal("3", V(point.Children!, "x").Text);
        Assert.Equal("1.5", V(point.Children!, "y").Text);
        Assert.Equal(["1", "2", "3"], V(f, "list").Children!.Select(c => c.Text));
        Assert.Equal(["[0]", "[1]", "[2]"], V(f, "list").Children!.Select(c => c.Field.Name));
        Assert.Equal(["10", "20"], V(f, "map").Children!.Select(c => c.Text));
        Assert.Equal(["1", "2"], V(f, "map").Children!.Select(c => c.Field.Name));
        Assert.Equal(["4", "5"], V(f, "arr").Children!.Select(c => c.Text));
        Assert.Equal("3개", V(f, "list").Text);
    }

    [Fact]
    public void String_and_reference_are_read_only()
    {
        var objects = new LiveObjects(s.Runtime);
        var (statics, f) = Open(s.Runtime, objects);
        Assert.NotNull(V(f, "label").ReadOnly);
        Assert.NotNull(V(statics, "first").ReadOnly);
        Assert.NotNull(objects.Write(V(f, "label"), "x"));
        Assert.Equal("alpha", objects.Text(V(f, "label")));
    }

    [Fact]
    public void Out_of_range_is_refused()
    {
        var objects = new LiveObjects(s.Runtime);
        var (_, f) = Open(s.Runtime, objects);
        Assert.Equal("true 또는 false를 입력하세요", objects.Write(V(f, "flag"), "2"));
        Assert.Equal("값이 형식 범위를 벗어났습니다", objects.Write(V(f, "id"), "3000000000"));
        Assert.Equal("true", objects.Text(V(f, "flag")));
        Assert.Equal("101", objects.Text(V(f, "id")));
    }

    [Fact]
    public void Write_to_vanished_object_is_refused()
    {
        var m = new FakeMemory();
        m.Add(0x1000, 0x40);
        m.PutU64(0x1000, 0xAAA0);
        m.PutI32(0x1010, 5);
        var field = new LiveField("n", LiveType.Integer("int", 4, int.MinValue, int.MaxValue), 0x10, false, null);
        var value = new LiveValue(field, new LiveTarget(0x1010, 0x1000, 0xAAA0), "5", null, null, null);
        var objects = new LiveObjects(m);
        Assert.Null(objects.Write(value, "6"));
        Assert.Equal(6, m.I32(0x1010));
        m.PutU64(0x1000, 0xBBB0); // freed and reused for another object
        m.Writes.Clear();
        Assert.Equal("객체가 사라졌거나 바뀌었습니다. 다시 찾아 주세요", objects.Write(value, "7"));
        Assert.Empty(m.Writes);
    }

    [Fact]
    public void Obscured_type_is_read_only()
    {
        var m = new FakeMemory();
        m.Add(0x1000, 0x40);
        var type = LiveType.Simple(LiveKind.Protected, "ObscuredInt", 8, LiveType.ProtectedValue);
        var value = new LiveValue(new LiveField("hp", type, 0x10, false, null), new LiveTarget(0x1010, 0x1000, 0), "?", type.ReadOnly, null, null);
        Assert.Equal("보호된 값이라 고칠 수 없습니다", new LiveObjects(m).Write(value, "1"));
        Assert.Empty(m.Writes);
    }
}

[Collection(FixtureHoldCollection.Name)]
public class LiveObjectsWriteTests
{
    private static (FixtureHold Hold, GameProcess Process, LiveRuntime Runtime) Attach()
    {
        var hold = FixtureHold.Start();
        var p = GameProcess.Open(hold.Process.Id);
        var ga = p.Modules().Single(m => m.Name.Equals("GameAssembly.dll", StringComparison.OrdinalIgnoreCase));
        var model = GameModelTests.Fixture();
        return (hold, p, LiveRuntime.Create(p, ga.Base, model, model.Symbols.Script));
    }

    [Fact]
    public void Writes_reach_the_game()
    {
        var (hold, p, rt) = Attach();
        using (hold)
        using (p)
        {
            var objects = new LiveObjects(rt);
            var (_, f) = LiveObjectsTests.Open(rt, objects);
            var V = (string n) => LiveObjectsTests.V(f, n);
            Assert.Null(objects.Write(V("id"), "999"));
            Assert.Null(objects.Write(V("maybe"), "42"));
            Assert.Null(objects.Write(V("ratio"), "0.5"));
            Assert.Null(objects.Write(V("kind"), "Two"));
            Assert.Null(objects.Write(V("flag"), "false"));
            Assert.Null(objects.Write(V("big"), "-1"));
            Assert.Null(objects.Write(LiveObjectsTests.V(V("point").Children!, "x"), "8"));
            Assert.Null(objects.Write(V("list").Children![1], "77"));
            Assert.Null(objects.Write(V("map").Children!.Single(c => c.Field.Name == "2"), "99"));
            var r = hold.Stop();
            Assert.Equal("999", r["first.id"]);
            Assert.Equal("42", r["first.maybe"]);
            Assert.Equal("0.5", r["first.ratio"]);
            Assert.Equal("Two", r["first.kind"]);
            Assert.Equal("False", r["first.flag"]);
            Assert.Equal("-1", r["first.big"]);
            Assert.Equal("8", r["first.point.x"]);
            Assert.Equal("1,77,3", r["first.list"]);
            Assert.Equal("1:10,2:99", r["first.map"]);
        }
    }

    [Fact]
    public void Nullable_clear_and_set()
    {
        var (hold, p, rt) = Attach();
        using (hold)
        using (p)
        {
            var objects = new LiveObjects(rt);
            var (statics, f) = LiveObjectsTests.Open(rt, objects);
            var second = objects.ReadObject(LiveObjectsTests.V(statics, "byId").Children!.Single(c => c.Field.Name == "102").Reference!.Value);
            Assert.Equal("(없음)", LiveObjectsTests.V(second, "maybe").Text);
            Assert.Null(objects.Write(LiveObjectsTests.V(second, "maybe"), "5"));
            Assert.Null(objects.Clear(LiveObjectsTests.V(f, "maybe")));
            var r = hold.Stop();
            Assert.Equal("5", r["second.maybe"]);
            Assert.Equal("null", r["first.maybe"]);
        }
    }
}
