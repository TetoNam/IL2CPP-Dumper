using Il2CppDumper.Tests.Samples;
using static Il2CppDumper.Tests.Samples.TestFiles;

namespace Il2CppDumper.Tests.Core;

public class DumpPipelineTests
{
    [Fact]
    public void Load_then_WriteOutputs_matches_cli_baseline()
    {
        var s = FixtureOrSkip();
        var r = DumpPipeline.Load(s.Binary, s.Metadata, CliConfig(), new ConsolePrompts());
        Assert.Null(r.Error);
        var dir = TempDir.Create() + Path.DirectorySeparatorChar;
        DumpPipeline.WriteOutputs(r.Game!, dir, CliConfig());
        var baseline = Baseline(s);
        Assert.Equal(baseline["dump.cs"], Sha256(dir + "dump.cs"));
        Assert.Equal(baseline["script.json"], Sha256(dir + "script.json"));
        Assert.Equal(baseline["il2cpp.h"], Sha256(dir + "il2cpp.h"));
        Assert.Equal(baseline["stringliteral.json"], Sha256(dir + "stringliteral.json"));
    }

    [Fact]
    public void Load_reports_error_for_unsupported_metadata()
    {
        var r = DumpPipeline.Load(AnyPe(), FakeMetadata(109), new Config(), new ConsolePrompts());
        Assert.Null(r.Game);
        Assert.Contains("not supported yet", r.Error);
    }
}
