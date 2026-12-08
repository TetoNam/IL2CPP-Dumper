using Il2CppDumper.Browse;
using Il2CppDumper.Game;
using Il2CppDumper.Live;
using Il2CppDumper.Tests.Browse;

namespace Il2CppDumper.Tests.Live;

/// <summary>One fixture player in hold mode, attached, shared by read-only tests.</summary>
public sealed class HoldSession : IDisposable
{
    // Started by the first test that uses it: a skip (fixture not built) thrown from a class fixture's constructor would
    // be reported as a failure of every test in the class, while thrown from a test it skips just that test.
    private readonly Lazy<(FixtureHold Hold, GameProcess Process, GameModel Model, LiveRuntime Runtime)> state = new(() =>
    {
        var hold = FixtureHold.Start();
        var process = GameProcess.Open(hold.Process.Id);
        var model = GameModelTests.Fixture();
        var ga = process.Modules().Single(m => m.Name.Equals("GameAssembly.dll", StringComparison.OrdinalIgnoreCase));
        return (hold, process, model, LiveRuntime.Create(process, ga.Base, model, model.Symbols.Script));
    });

    public FixtureHold Hold => state.Value.Hold;
    public GameProcess Process => state.Value.Process;
    public GameModel Model => state.Value.Model;
    public LiveRuntime Runtime => state.Value.Runtime;

    public ulong Class(string name)
    {
        Assert.Null(Runtime.FindClass(name, out var ptr));
        return ptr;
    }

    public void Dispose()
    {
        if (state.IsValueCreated)
        {
            state.Value.Process.Dispose();
            state.Value.Hold.Dispose();
        }
    }
}

[Collection(FixtureHoldCollection.Name)]
public class LiveRuntimeTests(HoldSession s) : IClassFixture<HoldSession>
{
    private static FieldNode DumpField(GameModel m, string type, string field)
        => GameModelTests.Type(m, type).Fields.Single(f => f.Name == field);

    [Fact]
    public void Unsupported_reports_version()
    {
        var game = GameLocator.Locate(Path.GetDirectoryName(s.Hold.Game.BinaryPath)!);
        Assert.Null(RuntimeLayout.Unsupported(s.Model, game));
        Assert.Equal("실행 중 편집은 Unity 6000.6 (메타데이터 v108) 64비트 게임만 지원합니다",
            RuntimeLayout.Unsupported(s.Model, game with { UnityVersion = "2022.3.1f1" }));
        Assert.NotNull(RuntimeLayout.Unsupported(s.Model, game with { UnityVersion = null! }));
    }

    [Fact]
    public void Metadata_is_found_in_memory()
    {
        var b = s.Runtime.MetadataBase;
        Assert.NotNull(b);
        Assert.Equal(unchecked((int)0xFAB11BAF), s.Process.I32(b!.Value));
        Assert.Equal(108, s.Process.I32(b.Value + 4));
    }

    [Fact]
    public void Class_by_typeinfo_and_by_handle_agree()
    {
        var byTypeInfo = s.Class("Fixture.HoldRoot");
        Assert.Equal(byTypeInfo, s.Runtime.FindByHandle(GameModelTests.Type(s.Model, "Fixture.HoldRoot").TypeDefIndex));
        Assert.Equal("HoldRoot", s.Process.Utf8Z(s.Process.U64(byTypeInfo + RuntimeLayout.ClassName)!.Value));
        Assert.Equal("Fixture", s.Process.Utf8Z(s.Process.U64(byTypeInfo + RuntimeLayout.ClassNamespace)!.Value));
    }

    [Fact]
    public void Static_number_reads_1234567()
    {
        var root = s.Class("Fixture.HoldRoot");
        var number = s.Runtime.Fields(root, statics: true).Single(f => f.Name == "number");
        Assert.True(number.IsStatic);
        Assert.Equal(DumpField(s.Model, "Fixture.HoldRoot", "number").Offset, number.Offset);
        Assert.Equal(1234567, s.Process.I32(s.Runtime.StaticFields(root)!.Value + (ulong)number.Offset));
        Assert.DoesNotContain(s.Runtime.Fields(root, statics: false), f => f.Name == "number");
    }

    [Fact]
    public void Item_fields_match_dump_and_types()
    {
        var item = s.Class("Fixture.HoldItem");
        var fields = s.Runtime.Fields(item, statics: false).ToDictionary(f => f.Name);
        foreach (var f in fields.Values)
        {
            Assert.Equal(DumpField(s.Model, "Fixture.HoldItem", f.Name).Offset, f.Offset);
        }
        Assert.Equal((LiveKind.Integer, 4), (fields["id"].Type.Kind, fields["id"].Type.Size));
        Assert.Equal(LiveKind.Nullable, fields["maybe"].Type.Kind);
        Assert.Equal(LiveKind.Integer, Assert.Single(fields["maybe"].Type.Args).Kind);
        Assert.Equal(LiveKind.Double, fields["ratio"].Type.Kind);
        Assert.Equal(LiveKind.Enum, fields["kind"].Type.Kind);
        Assert.Contains(fields["kind"].Type.Enum!.Members, m => m.Name == "Big" && m.Value == 1000);
        Assert.Equal((LiveKind.Bool, 1), (fields["flag"].Type.Kind, fields["flag"].Type.Size));
        Assert.Equal((LiveKind.Integer, 8), (fields["big"].Type.Kind, fields["big"].Type.Size));
        Assert.Equal(LiveKind.String, fields["label"].Type.Kind);
        Assert.Equal(LiveKind.Struct, fields["point"].Type.Kind);
        Assert.Equal(LiveKind.List, fields["list"].Type.Kind);
        Assert.Equal(LiveKind.Integer, Assert.Single(fields["list"].Type.Args).Kind);
        Assert.Equal(LiveKind.Dictionary, fields["map"].Type.Kind);
        Assert.Equal([LiveKind.Integer, LiveKind.Integer], fields["map"].Type.Args.Select(a => a.Kind));
        Assert.Equal(LiveKind.Array, fields["arr"].Type.Kind);
        Assert.Equal(LiveKind.Integer, Assert.Single(fields["arr"].Type.Args).Kind);
    }

    [Fact]
    public void Struct_layout_matches_dump()
    {
        var point = s.Class("Fixture.HoldPoint");
        var fields = s.Runtime.Fields(point, statics: false).ToDictionary(f => f.Name);
        // Runtime FieldInfo and dump.cs must agree; whether both count the object header is pinned by Task 4 (embedded point.x).
        Assert.Equal(DumpField(s.Model, "Fixture.HoldPoint", "x").Offset, fields["x"].Offset);
        Assert.Equal(DumpField(s.Model, "Fixture.HoldPoint", "y").Offset, fields["y"].Offset);
    }

    [Fact]
    public void Unused_class_reports_not_used_yet()
    {
        // UnusedHold is referenced only through typeof(): observed on the fixture, typeof() initializes the class, so it
        // is found (by its metadata handle) and an object scan finds nothing (InstanceScannerTests).
        Assert.Null(s.Runtime.FindClass("Fixture.UnusedHold", out var ptr));
        Assert.NotEqual(0UL, ptr);
        Assert.Equal("이 클래스는 아직 게임에서 쓰이지 않았습니다(쓰인 뒤 다시 찾기)", s.Runtime.FindClass("Fixture.NoSuchType", out _));
    }
}
