using Il2CppDumper.Tests.Samples;

namespace Il2CppDumper.Tests;

public class CliBehaviorTests
{
    private static Sample? FirstOkSample() => SampleSet.Load().FirstOrDefault(s => s.Expect == "ok");

    private static string FakeMetadata(int version) => TestFiles.FakeMetadata(version);

    private static string AnyPe() => TestFiles.AnyPe();

    [Fact]
    public void Newer_version_with_unrecognized_header_is_one_line_error()
    {
        var path = FakeMetadata(40);
        var bytes = File.ReadAllBytes(path);
        BitConverter.GetBytes(0x10000u).CopyTo(bytes, 8); // header size beyond file length
        File.WriteAllBytes(path, bytes);

        var r = CliRunner.Run(TimeSpan.FromMinutes(1), AnyPe(), path, TempDir.Create());

        var output = r.StdOut + r.StdErr;
        Assert.Equal(1, r.ExitCode);
        Assert.Contains("version 40", output);
        Assert.Contains("not supported yet", output);
        Assert.DoesNotContain("   at ", output);
    }

    [Fact]
    public void Pipeline_allows_v108_but_not_109()
    {
        var r = CliRunner.Run(TimeSpan.FromMinutes(1), AnyPe(), FakeMetadata(109), TempDir.Create());
        Assert.Equal(1, r.ExitCode);
        Assert.Contains("version 109", r.StdOut + r.StdErr);
        Assert.Contains("not supported yet", r.StdOut + r.StdErr);
    }

    [Fact]
    public void Old_unsupported_version_keeps_original_message()
    {
        var r = CliRunner.Run(TimeSpan.FromMinutes(1), AnyPe(), FakeMetadata(15), TempDir.Create());
        Assert.Equal(1, r.ExitCode);
        Assert.Contains("not a supported version[15]", r.StdOut + r.StdErr);
    }

    [Fact]
    public void Usage_error_exits_2()
    {
        var r = CliRunner.Run(TimeSpan.FromMinutes(1), "a", "b", "c", "d");
        Assert.Equal(2, r.ExitCode);
    }

    [Fact]
    public void Missing_input_file_exits_2()
    {
        var outDir = TempDir.Create();
        var r = CliRunner.Run(TimeSpan.FromMinutes(1), Path.Combine(outDir, "nope.dll"), FakeMetadata(29), outDir);
        Assert.Equal(2, r.ExitCode);
        Assert.Contains("nope.dll", r.StdOut + r.StdErr);
    }

    [Fact]
    public void Missing_output_dir_is_created_even_when_dump_fails()
    {
        var dir = Path.Combine(TempDir.Create(), "out new", "결과");
        var r = CliRunner.Run(TimeSpan.FromMinutes(1), AnyPe(), FakeMetadata(15), dir);
        Assert.Equal(1, r.ExitCode);
        Assert.True(Directory.Exists(dir));
    }

    [Fact]
    public void Missing_output_dir_is_created_and_used()
    {
        var sample = FirstOkSample();
        if (sample == null)
        {
            Assert.Skip("No 'ok' samples");
        }
        var dir = Path.Combine(TempDir.Create(), "out new", "결과");
        var r = CliRunner.Run(TimeSpan.FromMinutes(10), sample.Binary, sample.Metadata, dir);
        Assert.Equal(0, r.ExitCode);
        Assert.True(File.Exists(Path.Combine(dir, "dump.cs")));
    }

    [Fact]
    public void NonInteractive_search_failure_exits_nonzero_without_hang()
    {
        var sample = FirstOkSample();
        if (sample == null)
        {
            Assert.Skip("No 'ok' samples");
        }
        var r = CliRunner.Run(TimeSpan.FromMinutes(2), AnyPe(), sample.Metadata, TempDir.Create());
        Assert.Equal(1, r.ExitCode);
    }

    [Fact]
    public void Cli_with_two_args_writes_next_to_binary_and_leaves_game_files_untouched()
    {
        var s = TestFiles.FixtureOrSkip();
        var root = GameCopy.CreateMinimal(s, "テスト 테스트 game");
        var bin = Path.Combine(root, "GameAssembly.dll");
        var meta = Path.Combine(root, "Game_Data", "il2cpp_data", "Metadata", "global-metadata.dat");
        var before = (TestFiles.Sha256(bin), TestFiles.Sha256(meta));
        var r = CliRunner.Run(TimeSpan.FromMinutes(5), bin, meta); // no output directory argument
        Assert.True(r.ExitCode == 0, r.StdOut + r.StdErr);
        Assert.True(File.Exists(Path.Combine(root, "Il2CppDumper_output", "dump.cs")));
        Assert.False(File.Exists(Path.Combine(AppContext.BaseDirectory, "dump.cs"))); // the CLI exe sits next to the test assembly
        Assert.Equal(before, (TestFiles.Sha256(bin), TestFiles.Sha256(meta)));
    }

    [Fact]
    public void Cli_reports_unwritable_default_output_folder()
    {
        var s = TestFiles.FixtureOrSkip();
        var root = GameCopy.CreateMinimal(s, "game");
        File.WriteAllText(Path.Combine(root, "Il2CppDumper_output"), "a file where the output folder should be");
        var r = CliRunner.Run(TimeSpan.FromMinutes(2), Path.Combine(root, "GameAssembly.dll"),
            Path.Combine(root, "Game_Data", "il2cpp_data", "Metadata", "global-metadata.dat"));
        Assert.Equal(1, r.ExitCode);
        Assert.Contains("Pass an output folder as the third argument", r.StdOut);
        Assert.DoesNotContain("   at ", r.StdOut + r.StdErr);
    }
}
