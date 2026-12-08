using Il2CppDumper.App;

namespace Il2CppDumper.Tests.App;

[Collection(ConsoleCollection.Name)]
public class LogCaptureTests
{
    [Fact]
    public void LogCapture_reports_lines_and_stages()
    {
        var original = Console.Out;
        var capture = new LogCapture();
        var lines = new List<string>();
        var stages = new List<DumpStage>();
        capture.Line += lines.Add;
        capture.Stage += stages.Add;
        using (LogCapture.Redirect(capture))
        {
            Console.WriteLine("Initializing metadata...");
            Console.Write("Searching");
            Console.WriteLine("...");
            Console.WriteLine("Dumping...");
        }
        Assert.Same(original, Console.Out);
        Assert.Equal(["Initializing metadata...", "Searching...", "Dumping..."], lines);
        Assert.Equal([DumpStage.Metadata, DumpStage.Searching, DumpStage.Dumping], stages);
        Assert.Contains("Searching...", capture.Text);
    }

    [Theory]
    [InlineData("Initializing metadata...", DumpStage.Metadata)]
    [InlineData("Initializing il2cpp file...", DumpStage.Binary)]
    [InlineData("Searching...", DumpStage.Searching)]
    [InlineData("Dumping...", DumpStage.Dumping)]
    [InlineData("Generate struct...", DumpStage.Struct)]
    [InlineData("Generate dummy dll...", DumpStage.DummyDll)]
    public void Stage_lines_map_to_stages(string line, DumpStage stage) => Assert.Equal(stage, LogCapture.StageOf(line));

    [Fact]
    public void Other_lines_have_no_stage() => Assert.Null(LogCapture.StageOf("Done!"));
}

/// <summary>Tests that replace Console.Out must not run while other tests print.</summary>
[CollectionDefinition(Name, DisableParallelization = true)] // Console.Out is process-wide: run alone
public sealed class ConsoleCollection
{
    public const string Name = "Console redirect";
}
