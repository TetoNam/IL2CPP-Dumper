using System.Security.Cryptography;
using System.Text.Json;

namespace Il2CppDumper.Tests.Samples;

public class SampleRegressionTests
{
    private const string NoSamples = "<none>";

    // Output files compared by SHA-256. DummyDll assemblies are only counted (Cecil output is not byte-stable).
    internal static readonly string[] HashedOutputs = ["dump.cs", "script.json", "il2cpp.h", "stringliteral.json"];

    public static TheoryData<string> OkSamples()
    {
        var data = new TheoryData<string>();
        foreach (var s in SampleSet.Load().Where(s => s.Expect == "ok"))
        {
            data.Add(s.Name);
        }
        if (data.Count == 0)
        {
            data.Add(NoSamples);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(OkSamples))]
    public void Ok_sample_matches_baseline(string name)
    {
        if (name == NoSamples)
        {
            Assert.Skip("No 'ok' samples (set IL2CPP_SAMPLES or add <repo>/samples/<name>/sample.json)");
        }
        var sample = SampleSet.Load().Single(s => s.Name == name);
        var outDir = TempDir.Create();

        var r = CliRunner.Run(TimeSpan.FromMinutes(10), sample.Binary, sample.Metadata, outDir);
        Assert.True(r.ExitCode == 0, $"exit {r.ExitCode}. stdout:\n{r.StdOut}\nstderr:\n{r.StdErr}");

        foreach (var file in HashedOutputs)
        {
            Assert.True(File.Exists(Path.Combine(outDir, file)), $"{file} missing. stdout:\n{r.StdOut}\nstderr:\n{r.StdErr}");
        }
        var actual = Snapshot(outDir);
        var baselinePath = Path.Combine(sample.Dir, "baseline.json");

        if (Environment.GetEnvironmentVariable("IL2CPP_RECORD") == "1")
        {
            File.WriteAllText(baselinePath, JsonSerializer.Serialize(actual, new JsonSerializerOptions { WriteIndented = true }));
            return;
        }

        Assert.True(File.Exists(baselinePath), $"No baseline for '{name}'. Record with IL2CPP_RECORD=1.");
        var expected = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(baselinePath))!;
        foreach (var (key, value) in expected)
        {
            Assert.True(actual.TryGetValue(key, out var got), $"{key} not produced");
            Assert.True(value == got, $"{key} differs from baseline: expected {value}, got {got}");
        }
    }

    public static TheoryData<string> UnsupportedSamples()
    {
        var data = new TheoryData<string>();
        foreach (var s in SampleSet.Load().Where(s => s.Expect == "unsupported"))
        {
            data.Add(s.Name);
        }
        if (data.Count == 0)
        {
            data.Add(NoSamples);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(UnsupportedSamples))]
    public void Unsupported_v108_reports_version_and_layout(string name)
    {
        if (name == NoSamples)
        {
            Assert.Skip("No 'unsupported' samples");
        }
        var sample = SampleSet.Load().Single(s => s.Name == name);

        var r = CliRunner.Run(TimeSpan.FromMinutes(2), sample.Binary, sample.Metadata, TempDir.Create());

        var output = r.StdOut + r.StdErr;
        Assert.Equal(1, r.ExitCode);
        Assert.Contains("108", output);
        Assert.Contains("not supported yet", output);
        Assert.DoesNotContain("   at ", output);
    }

    private static Dictionary<string, string> Snapshot(string outDir)
    {
        var result = new Dictionary<string, string>();
        foreach (var file in HashedOutputs)
        {
            var path = Path.Combine(outDir, file);
            result[file] = File.Exists(path) ? Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))) : "absent";
        }
        var dummy = Path.Combine(outDir, "DummyDll");
        result["dummyDllCount"] = (Directory.Exists(dummy) ? Directory.GetFiles(dummy, "*.dll").Length : 0).ToString();
        return result;
    }
}
