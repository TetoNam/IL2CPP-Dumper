using Il2CppDumper.Tests.Samples;
using static Il2CppDumper.Tests.Samples.TestFiles;

namespace Il2CppDumper.Tests.Core;

public class DummyAssemblyExporterTests
{
    [Fact]
    public void Export_leaves_the_current_directory_alone()
    {
        var s = FixtureOrSkip();
        var game = DumpPipeline.Load(s.Binary, s.Metadata, CliConfig(), new ConsolePrompts()).Game!;
        var before = Directory.GetCurrentDirectory();
        var dir = TempDir.Create() + Path.DirectorySeparatorChar;
        DummyAssemblyExporter.Export(game.Executor, dir, true);
        Assert.Equal(before, Directory.GetCurrentDirectory());
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(dir, "DummyDll"), "*.dll"));
    }
}
