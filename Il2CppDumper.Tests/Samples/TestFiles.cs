using System.Security.Cryptography;
using System.Text.Json;
using Il2CppDumper.Tests.V108;

namespace Il2CppDumper.Tests.Samples;

/// <summary>Shared helpers for tests that need sample files, hashes and the CLI configuration.</summary>
public static class TestFiles
{
    public static Sample FixtureOrSkip() => V108MetadataTests.Fixture() ?? Skip("fixture-v108 not built (run fixtures/build-fixture.ps1)");

    public static Sample GameOrSkip() => V108MetadataTests.Game() ?? Skip("reference game sample (samples/game) not present");

    private static Sample Skip(string reason)
    {
        Assert.Skip(reason);
        throw new InvalidOperationException("unreachable");
    }

    public static string Sha256(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    /// <summary>samples/&lt;name&gt;/baseline.json (output file → SHA-256, plus dummyDllCount).</summary>
    public static IReadOnlyDictionary<string, string> Baseline(Sample s)
        => JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(s.Dir, "baseline.json")))!;

    /// <summary>The config.json the CLI reads (copied next to the test assembly); baselines were recorded with it.</summary>
    public static Config CliConfig()
        => JsonSerializer.Deserialize<Config>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "config.json")))!;

    /// <summary>A file the dumper classifies as metadata (correct magic) but whose version it rejects.</summary>
    public static string FakeMetadata(int version)
    {
        var path = Path.Combine(TempDir.Create("in"), "global-metadata.dat");
        var bytes = new byte[64];
        BitConverter.GetBytes(0xFAB11BAFu).CopyTo(bytes, 0);
        BitConverter.GetBytes(version).CopyTo(bytes, 4);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>Any valid PE file (the engine library itself).</summary>
    public static string AnyPe() => typeof(Il2CppDumper.Metadata).Assembly.Location;
}
