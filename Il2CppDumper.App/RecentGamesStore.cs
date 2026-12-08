using System.Text.Json;
using Il2CppDumper.Game;

namespace Il2CppDumper.App;

public sealed record RecentGame(string Root, string BinaryPath, string MetadataPath, string Name, long BinarySize, DateTime BinaryWriteUtc,
    long MetadataSize, DateTime MetadataWriteUtc, DateTime LastOpenedUtc);

public enum RecentState { Unchanged, Changed, Missing }

/// <summary>Games opened before, most recent first, at most <see cref="MaxEntries"/>, one entry per game root.</summary>
public sealed class RecentGamesStore(AppPaths paths)
{
    public const int MaxEntries = 10;

    public IReadOnlyList<RecentGame> Load()
    {
        try
        {
            return File.Exists(paths.Recent) ? JsonSerializer.Deserialize<List<RecentGame>>(File.ReadAllText(paths.Recent)) ?? [] : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public void Touch(GameLocation g)
    {
        var bin = new FileInfo(g.BinaryPath!);
        var meta = new FileInfo(g.MetadataPath!);
        var entry = new RecentGame(g.Root, g.BinaryPath!, g.MetadataPath!, g.Name, bin.Length, bin.LastWriteTimeUtc,
            meta.Length, meta.LastWriteTimeUtc, DateTime.UtcNow);
        Save([entry, .. Load().Where(r => !SameRoot(r.Root, g.Root))]);
    }

    public void Remove(string root) => Save(Load().Where(r => !SameRoot(r.Root, root)).ToList());

    /// <summary>Missing if either file is gone; Changed if size or write time differs (a game update).</summary>
    public static RecentState Check(RecentGame r)
    {
        var bin = new FileInfo(r.BinaryPath);
        var meta = new FileInfo(r.MetadataPath);
        if (!bin.Exists || !meta.Exists)
        {
            return RecentState.Missing;
        }
        return bin.Length == r.BinarySize && bin.LastWriteTimeUtc == r.BinaryWriteUtc
            && meta.Length == r.MetadataSize && meta.LastWriteTimeUtc == r.MetadataWriteUtc
            ? RecentState.Unchanged : RecentState.Changed;
    }

    private static bool SameRoot(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    private void Save(IEnumerable<RecentGame> list)
    {
        Directory.CreateDirectory(paths.Root);
        File.WriteAllText(paths.Recent, JsonSerializer.Serialize(list.Take(MaxEntries).ToList(), new JsonSerializerOptions { WriteIndented = true }));
    }
}
