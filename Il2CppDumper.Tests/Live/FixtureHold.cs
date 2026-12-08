using System.Diagnostics;
using Il2CppDumper.Game;
using Il2CppDumper.Tests.Mods;
using Il2CppDumper.Tests.Samples;

namespace Il2CppDumper.Tests.Live;

/// <summary>
/// Runs the fixture player in hold mode (fixtures/.../Hold.cs): it creates known objects, writes "ready", keeps running,
/// and on a stop file writes the values it then sees. Lets tests attach to a real IL2CPP process.
/// </summary>
public sealed class FixtureHold : IDisposable
{
    private readonly string output;

    private FixtureHold(Process process, GameLocation game, string output)
    {
        Process = process;
        Game = game;
        this.output = output;
    }

    public Process Process { get; }
    public GameLocation Game { get; }

    public static FixtureHold Start()
    {
        var build = FixtureProbe.BuildDir();
        var dir = TempDir.Create("hold");
        var output = Path.Combine(dir, "hold.txt");
        var psi = new ProcessStartInfo(Path.Combine(build, "Fixture.exe")) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "-batchmode", "-nographics", "-logFile", Path.Combine(dir, "player.log"), "-fixtureHold", output })
        {
            psi.ArgumentList.Add(a);
        }
        var p = Process.Start(psi)!;
        var hold = new FixtureHold(p, GameLocator.Locate(build), output);
        var until = DateTime.UtcNow.AddSeconds(60);
        while (!(File.Exists(output) && File.ReadAllText(output).StartsWith("ready", StringComparison.Ordinal)))
        {
            if (p.HasExited || DateTime.UtcNow > until)
            {
                hold.Dispose();
                throw new TimeoutException("fixture hold mode did not get ready (is the fixture built with Hold.cs?)");
            }
            Thread.Sleep(100);
        }
        return hold;
    }

    /// <summary>Asks the player to report its values and exit; returns them.</summary>
    public IReadOnlyDictionary<string, string> Stop()
    {
        File.WriteAllText(output + ".stop", "");
        if (!Process.WaitForExit(TimeSpan.FromSeconds(30)))
        {
            Process.Kill(true);
            throw new TimeoutException("fixture did not stop within 30 s");
        }
        return File.ReadAllLines(output)
            .Where(l => l.Contains('='))
            .ToDictionary(l => l[..l.IndexOf('=')], l => l[(l.IndexOf('=') + 1)..]);
    }

    public void Dispose()
    {
        if (!Process.HasExited)
        {
            Process.Kill(true);
            Process.WaitForExit(10000);
        }
        Process.Dispose();
    }
}

/// <summary>Hold-mode runs start real processes; run them one at a time.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class FixtureHoldCollection
{
    public const string Name = "Fixture hold";
}

[Collection(FixtureHoldCollection.Name)]
public class FixtureHoldTests
{
    [Fact]
    public void Hold_mode_reports_initial_values()
    {
        using var hold = FixtureHold.Start();
        Thread.Sleep(500);
        var v = hold.Stop();
        Assert.Equal("1234567", v["number"]);
        Assert.Equal("101", v["first.id"]);
        Assert.Equal("7", v["first.maybe"]);
        Assert.Equal("0.25", v["first.ratio"]);
        Assert.Equal("One", v["first.kind"]);
        Assert.Equal("True", v["first.flag"]);
        Assert.Equal("5000000000", v["first.big"]);
        Assert.Equal("3", v["first.point.x"]);
        Assert.Equal("1.5", v["first.point.y"]);
        Assert.Equal("1,2,3", v["first.list"]);
        Assert.Equal("1:10,2:20", v["first.map"]);
        Assert.Equal("4,5", v["first.arr"]);
        Assert.Equal("null", v["second.maybe"]);
        Assert.True(int.Parse(v["ticking"]) > 0);
    }
}
