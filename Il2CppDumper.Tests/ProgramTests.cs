namespace Il2CppDumper.Tests;

[CollectionDefinition("Console", DisableParallelization = true)]
public class ConsoleCollection;

/// <summary>In-process tests that swap Console.In; never run in parallel.</summary>
[Collection("Console")]
public class ProgramTests
{
    private static T WithStdin<T>(string input, Func<T> body)
    {
        var old = Console.In;
        Console.SetIn(new StringReader(input));
        try
        {
            return body();
        }
        finally
        {
            Console.SetIn(old);
        }
    }

    [Fact]
    public void Piped_registrations_are_read()
    {
        var answer = WithStdin("1a\n2b\n", () => Program.CreatePrompts().AskRegistrations());
        Assert.Equal((0x1aUL, 0x2bUL), answer);
    }

    [Fact]
    public void Piped_fat_index_is_read()
    {
        var answer = WithStdin("2\n", () => Program.CreatePrompts().AskFatIndex(["64bit", "32bit"]));
        Assert.Equal(1, answer);
    }

    [Fact]
    public void Dump_address_at_eof_forces_continue_like_original()
    {
        var answer = WithStdin("", () => Program.CreatePrompts().AskDumpAddress());
        Assert.Equal(0UL, answer);
    }

    [Fact]
    public void Registrations_at_eof_give_no_answer()
    {
        var answer = WithStdin("", () => Program.CreatePrompts().AskRegistrations());
        Assert.Null(answer);
    }

    [Fact]
    public void Dump_path_attempts_a_dump()
    {
        var meta = Path.Combine(Samples.TempDir.Create("in"), "global-metadata.dat");
        var bytes = new byte[64];
        BitConverter.GetBytes(0xFAB11BAFu).CopyTo(bytes, 0);
        BitConverter.GetBytes(15).CopyTo(bytes, 4);
        File.WriteAllBytes(meta, bytes);

        var outcome = Program.Run([typeof(Metadata).Assembly.Location, meta, Samples.TempDir.Create()]);

        Assert.True(outcome.DumpAttempted);
        Assert.Equal(1, outcome.ExitCode);
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("a", "b", "c", "d")]
    public void Help_and_usage_errors_do_not_attempt_a_dump(params string[] args)
    {
        var outcome = Program.Run(args);
        Assert.False(outcome.DumpAttempted);
    }
}
