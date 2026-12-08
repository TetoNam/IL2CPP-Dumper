using System.Text.Json;
using Il2CppDumper.Tests.Samples;
using static Il2CppDumper.Tests.Samples.TestFiles;

namespace Il2CppDumper.Tests.Core;

public class StructGeneratorTests
{
    private static readonly JsonSerializerOptions Opts = new() { IncludeFields = true };

    private static LoadedGame LoadFixture()
    {
        var s = FixtureOrSkip();
        return DumpPipeline.Load(s.Binary, s.Metadata, CliConfig(), new ConsolePrompts()).Game!;
    }

    [Fact]
    public void WriteScript_twice_in_one_process_gives_identical_header()
    {
        string Once()
        {
            var dir = TempDir.Create() + Path.DirectorySeparatorChar;
            new StructGenerator(LoadFixture().Executor).WriteScript(dir);
            return File.ReadAllText(dir + "il2cpp.h");
        }
        Assert.Equal(Once(), Once());
    }

    [Fact]
    public void Build_twice_in_one_process_gives_identical_output()
    {
        StructOutput Once() => new StructGenerator(LoadFixture().Executor).Build();
        var a = Once();
        var b = Once();
        Assert.Equal(a.Header, b.Header);
        Assert.Equal(JsonSerializer.Serialize(a.Script, Opts), JsonSerializer.Serialize(b.Script, Opts));
    }

    [Fact]
    public void WriteOutputs_with_prebuilt_matches_baseline()
    {
        var s = FixtureOrSkip();
        var game = LoadFixture();
        var prebuilt = new StructGenerator(game.Executor).Build();
        var dir = TempDir.Create() + Path.DirectorySeparatorChar;
        DumpPipeline.WriteOutputs(game, dir, CliConfig(), prebuilt);
        var baseline = Baseline(s);
        foreach (var file in new[] { "dump.cs", "script.json", "il2cpp.h", "stringliteral.json" })
        {
            Assert.Equal(baseline[file], Sha256(dir + file));
        }
    }
}
