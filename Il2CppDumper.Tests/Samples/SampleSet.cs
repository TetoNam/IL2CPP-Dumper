using System.Text.Json;

namespace Il2CppDumper.Tests.Samples;

public sealed record Sample(string Name, string Dir, string Binary, string Metadata, string Expect);

/// <summary>
/// Local game samples. Each sub folder of the samples root holds a sample.json:
/// { "binary": "...", "metadata": "...", "expect": "ok" | "unsupported" }.
/// The root is IL2CPP_SAMPLES, or &lt;repo&gt;/samples (git-ignored) when the variable is unset.
/// </summary>
public static class SampleSet
{
    public static IReadOnlyList<Sample> Load()
    {
        var root = Root();
        if (root == null || !Directory.Exists(root))
        {
            return [];
        }
        var list = new List<Sample>();
        foreach (var dir in Directory.GetDirectories(root).Order(StringComparer.Ordinal))
        {
            var json = Path.Combine(dir, "sample.json");
            if (!File.Exists(json))
            {
                continue;
            }
            using var doc = JsonDocument.Parse(File.ReadAllText(json));
            var e = doc.RootElement;
            list.Add(new Sample(
                Path.GetFileName(dir),
                dir,
                e.GetProperty("binary").GetString()!,
                e.GetProperty("metadata").GetString()!,
                e.TryGetProperty("expect", out var x) ? x.GetString()! : "ok"));
        }
        return list;
    }

    private static string? Root()
    {
        var env = Environment.GetEnvironmentVariable("IL2CPP_SAMPLES");
        if (!string.IsNullOrEmpty(env))
        {
            return env;
        }
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Il2CppDumper.sln")))
            {
                return Path.Combine(dir.FullName, "samples");
            }
        }
        return null;
    }
}

public static class TempDir
{
    public static string Create(string? name = null)
    {
        var dir = Path.Combine(Path.GetTempPath(), "il2cppdumper-tests", Guid.NewGuid().ToString("N"), name ?? "out");
        Directory.CreateDirectory(dir);
        return dir;
    }
}
