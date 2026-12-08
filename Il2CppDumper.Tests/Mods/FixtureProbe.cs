using System.Diagnostics;
using Il2CppDumper.Tests.Samples;

namespace Il2CppDumper.Tests.Mods;

/// <summary>Runs a fixture player build with -fixtureProbe and reads the values it reports (see fixtures/.../Probe.cs).</summary>
public static class FixtureProbe
{
    public static readonly IReadOnlyDictionary<string, string> Original = new Dictionary<string, string>
    {
        ["literal"] = "fixture-literal-가나다",
        ["add"] = "3",
        ["locked"] = "True",
        ["limit150"] = "100",
        ["limit50"] = "50",
        ["over50"] = "True",
        ["speed"] = "1.5",
        ["counter"] = "2",
        ["name"] = "toggles",
        ["origin"] = "1",
        ["pick7"] = "1",
        ["pick3"] = "2",
    };

    /// <summary>The fixture build folder (the one holding Fixture.exe).</summary>
    public static string BuildDir() => Path.GetDirectoryName(TestFiles.FixtureOrSkip().Binary)!;

    public static IReadOnlyDictionary<string, string> Run(string buildDir)
    {
        var output = Path.Combine(TempDir.Create("probe"), "probe.txt");
        var psi = new ProcessStartInfo(Path.Combine(buildDir, "Fixture.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in new[] { "-batchmode", "-nographics", "-logFile", Path.Combine(Path.GetDirectoryName(output)!, "player.log"), "-fixtureProbe", output })
        {
            psi.ArgumentList.Add(a);
        }
        using var p = Process.Start(psi)!;
        if (!p.WaitForExit(TimeSpan.FromSeconds(60)))
        {
            p.Kill(true);
            throw new TimeoutException("fixture player did not exit within 60 s");
        }
        Assert.True(File.Exists(output), $"probe file not written (exit {p.ExitCode})");
        return File.ReadAllLines(output)
            .Where(l => l.Contains('='))
            .ToDictionary(l => l[..l.IndexOf('=')], l => l[(l.IndexOf('=') + 1)..]);
    }
}

public class FixtureProbeTests
{
    [Fact]
    public void Original_fixture_reports_original_values()
    {
        var values = FixtureProbe.Run(FixtureProbe.BuildDir());
        Assert.Equal(FixtureProbe.Original.OrderBy(kv => kv.Key), values.OrderBy(kv => kv.Key));
    }
}
