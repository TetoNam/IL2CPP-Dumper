using Il2CppDumper.Tests.Samples;

namespace Il2CppDumper.Tests.V108;

/// <summary>Runs the CLI on the fixture once and shares the output across tests.</summary>
public sealed class FixtureDump
{
    private static readonly Lazy<FixtureDump?> instance = new(Create);

    public required Sample Sample { get; init; }
    public required CliResult Result { get; init; }
    public required string OutDir { get; init; }
    public string DumpCs => File.ReadAllText(Path.Combine(OutDir, "dump.cs"));

    public static FixtureDump Get()
    {
        var d = instance.Value;
        if (d == null)
        {
            Assert.Skip("fixture-v108 not built (run fixtures/build-fixture.ps1)");
        }
        return d;
    }

    private static FixtureDump? Create()
    {
        var s = V108MetadataTests.Fixture();
        if (s == null)
        {
            return null;
        }
        var outDir = TempDir.Create();
        var r = CliRunner.Run(TimeSpan.FromMinutes(5), s.Binary, s.Metadata, outDir);
        return new FixtureDump { Sample = s, Result = r, OutDir = outDir };
    }
}

public class V108BinaryTests
{
    [Fact]
    public void Fixture_registrations_are_found()
    {
        var d = FixtureDump.Get();
        Assert.True(d.Result.ExitCode == 0, d.Result.StdOut + d.Result.StdErr);
        Assert.Contains("CodeRegistration :", d.Result.StdOut);
        Assert.Contains("MetadataRegistration :", d.Result.StdOut);
        Assert.True(File.Exists(Path.Combine(d.OutDir, "dump.cs")));
    }

    [Fact]
    public void TypeIndexWidth_matches_binary_typesCount()
    {
        var d = FixtureDump.Get();
        Assert.DoesNotContain("width mismatch", d.Result.StdOut);
    }

    [Fact]
    public void Fixture_generic_instances_listed()
    {
        var d = FixtureDump.Get();
        Assert.True(d.Result.ExitCode == 0, d.Result.StdOut + d.Result.StdErr);
        var dump = d.DumpCs;
        Assert.Contains("|-Box<int>.Get", dump);
        Assert.Contains("|-Box<__Canon>.Get", dump); // reference-type instances share __Canon code
        Assert.Contains("|-Generic.Echo<int>", dump);
    }
}
