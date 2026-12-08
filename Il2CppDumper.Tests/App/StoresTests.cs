using Il2CppDumper.App;
using Il2CppDumper.Game;
using Il2CppDumper.Tests.Samples;

namespace Il2CppDumper.Tests.App;

public class StoresTests
{
    internal static AppPaths TempPaths() => new(TempDir.Create("appdata"));

    /// <summary>A located game whose two files are small temp files (enough for size/time checks).</summary>
    internal static GameLocation FakeLocation(string name)
    {
        var root = Path.Combine(TempDir.Create(), name);
        Directory.CreateDirectory(root);
        var bin = Path.Combine(root, "GameAssembly.dll");
        var meta = Path.Combine(root, "global-metadata.dat");
        File.WriteAllText(bin, "bin");
        File.WriteAllText(meta, "meta");
        return new GameLocation(root, bin, meta, name, null, LocateError.None);
    }

    [Fact]
    public void Settings_roundtrip_and_defaults()
    {
        var paths = TempPaths();
        var store = new SettingsStore(paths);
        var c = store.Load();
        Assert.True(c.GenerateStruct);
        Assert.True(c.GenerateDummyDll);
        Assert.True(c.DumpAttribute);
        Assert.True(c.DumpProperty);
        c.GenerateDummyDll = false;
        store.Save(c);
        Assert.False(new SettingsStore(paths).Load().GenerateDummyDll);
        File.WriteAllText(paths.Settings, "{ not json");
        Assert.True(new SettingsStore(paths).Load().GenerateDummyDll);
    }

    [Fact]
    public void Settings_do_not_store_RequireAnyKey()
    {
        var paths = TempPaths();
        new SettingsStore(paths).Save(new Config());
        Assert.DoesNotContain("RequireAnyKey", File.ReadAllText(paths.Settings));
    }

    [Fact]
    public void Recent_keeps_ten_most_recent_unique()
    {
        var store = new RecentGamesStore(TempPaths());
        var games = Enumerable.Range(0, 11).Select(i => FakeLocation($"g{i}")).ToList();
        foreach (var g in games)
        {
            store.Touch(g);
        }
        store.Touch(games[3]); // again: moves to the front, not duplicated
        var list = store.Load();
        Assert.Equal(10, list.Count);
        Assert.Equal(games[3].Root, list[0].Root);
        Assert.Equal(games[10].Root, list[1].Root);
        Assert.Equal(list.Count, list.Select(r => r.Root).Distinct().Count());
        Assert.DoesNotContain(list, r => r.Root == games[0].Root);
    }

    [Fact]
    public void Recent_remove_drops_entry()
    {
        var store = new RecentGamesStore(TempPaths());
        var g = FakeLocation("x");
        store.Touch(g);
        store.Remove(g.Root);
        Assert.Empty(store.Load());
    }

    [Fact]
    public void IsStale_unchanged_changed_missing()
    {
        var store = new RecentGamesStore(TempPaths());
        var g = FakeLocation("stale");
        store.Touch(g);
        Assert.Equal(RecentState.Unchanged, RecentGamesStore.Check(store.Load()[0]));
        File.WriteAllText(g.MetadataPath!, "changed metadata");
        Assert.Equal(RecentState.Changed, RecentGamesStore.Check(store.Load()[0]));
        File.Delete(g.BinaryPath!);
        Assert.Equal(RecentState.Missing, RecentGamesStore.Check(store.Load()[0]));
    }

    [Fact]
    public void Corrupt_recent_file_loads_empty()
    {
        var paths = TempPaths();
        Directory.CreateDirectory(paths.Root);
        File.WriteAllText(paths.Recent, "[ broken");
        Assert.Empty(new RecentGamesStore(paths).Load());
    }
}
