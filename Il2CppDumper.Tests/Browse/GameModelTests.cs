using System.Diagnostics;
using System.Text.Json;
using Il2CppDumper.Browse;
using Il2CppDumper.Tests.Samples;
using static Il2CppDumper.Tests.Samples.TestFiles;

namespace Il2CppDumper.Tests.Browse;

public class GameModelTests
{
    /// <summary>Loads a sample, writes its outputs with the CLI config and builds the model from the same engine state.</summary>
    internal static (GameModel Model, string OutDir) BuildWithOutputs(Sample s)
    {
        var game = DumpPipeline.Load(s.Binary, s.Metadata, CliConfig(), new ConsolePrompts()).Game!;
        var symbols = new StructGenerator(game.Executor).Build();
        var dir = TempDir.Create() + Path.DirectorySeparatorChar;
        DumpPipeline.WriteOutputs(game, dir, CliConfig(), symbols);
        return (GameModelBuilder.Build(game, symbols), dir);
    }

    private static readonly Lazy<(GameModel Model, string OutDir)> fixture = new(() => BuildWithOutputs(FixtureOrSkip()));

    internal static GameModel Fixture() => fixture.Value.Model;

    internal static TypeNode Type(GameModel m, string fullName)
        => m.Types.Single(t => (t.Namespace.Length > 0 ? t.Namespace + "." : "") + t.Name == fullName);

    public static TheoryData<string> Samples() => ["fixture", "game"];

    [Theory]
    [MemberData(nameof(Samples))]
    public void Model_matches_dump_cs(string which)
    {
        var (model, dir) = which == "fixture" ? fixture.Value : BuildWithOutputs(GameOrSkip());
        var dump = DumpCsIndex.Parse(File.ReadAllText(dir + "dump.cs"));
        Assert.Equal(dump.Count, model.Types.Count);
        var problems = new List<string>();
        foreach (var t in model.Types)
        {
            var d = dump[t.TypeDefIndex];
            if (d.Header != t.Header)
            {
                problems.Add($"{t.TypeDefIndex} header: '{t.Header}' vs '{d.Header}'");
            }
            var fields = t.Fields.Where(f => !f.IsConst).Select(f => $"{f.Declaration}; // 0x{f.Offset:X}").ToList();
            if (!fields.SequenceEqual(d.Fields))
            {
                problems.Add($"{t.TypeDefIndex} fields: [{string.Join(" | ", fields)}] vs [{string.Join(" | ", d.Fields)}]");
            }
            var methods = t.Methods.Where(m => m.Rva != null).Select(m => (m.Rva!.Value, m.Signature)).ToList();
            if (!methods.SequenceEqual(d.Methods))
            {
                problems.Add($"{t.TypeDefIndex} methods: {methods.Count} vs {d.Methods.Count}");
            }
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems.Take(10)));
    }

    [Fact]
    public void Fixture_nested_and_namespaces()
    {
        var m = Fixture();
        var outer = Type(m, "Fixture.Outer");
        var inner = m.Types.Single(t => t.Name == "Outer.Inner");
        Assert.Contains(inner.TypeDefIndex, outer.NestedTypes);
        Assert.Equal(outer.TypeDefIndex, inner.DeclaringTypeDefIndex);
        Assert.DoesNotContain(m.Images.SelectMany(i => i.Namespaces).SelectMany(n => n.TopLevelTypes), x => x == inner.TypeDefIndex);
        Assert.Contains(m.Images.SelectMany(i => i.Namespaces), n => n.Name == "Fixture" && n.TopLevelTypes.Contains(outer.TypeDefIndex));
    }

    [Fact]
    public void Fixture_string_literal_has_usage()
    {
        var m = Fixture();
        var s = m.Strings.Single(x => x.Value == "fixture-literal-가나다");
        using var json = JsonDocument.Parse(File.ReadAllText(fixture.Value.OutDir + "stringliteral.json"));
        var address = json.RootElement.EnumerateArray().Single(e => e.GetProperty("value").GetString() == s.Value).GetProperty("address").GetString();
        Assert.Equal(address, $"0x{s.UsageRva:X}");
    }

    [Fact]
    public void Build_time_is_reported()
    {
        var s = GameOrSkip();
        var game = DumpPipeline.Load(s.Binary, s.Metadata, CliConfig(), new ConsolePrompts()).Game!;
        var sw = Stopwatch.StartNew();
        var symbols = new StructGenerator(game.Executor).Build();
        var symbolsMs = sw.ElapsedMilliseconds;
        sw.Restart();
        var model = GameModelBuilder.Build(game, symbols);
        TestContext.Current.SendDiagnosticMessage($"game: StructGenerator.Build {symbolsMs} ms, GameModelBuilder.Build {sw.ElapsedMilliseconds} ms, {model.Types.Count} types");
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void Literal_indexes_point_at_the_same_text(string which)
    {
        var model = which == "fixture" ? Fixture() : BuildWithOutputs(GameOrSkip()).Model;
        Assert.NotEmpty(model.Strings);
        Assert.All(model.Strings, n => Assert.Equal(n.Value, model.Game.Metadata.GetStringLiteralFromIndex((uint)n.LiteralIndex)));
    }
}
