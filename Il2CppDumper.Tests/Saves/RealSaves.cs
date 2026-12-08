using Il2CppDumper.Saves;
using Il2CppDumper.Tests.Samples;

namespace Il2CppDumper.Tests.Saves;

/// <summary>
/// The reference game's saves, copied to a temp folder (the game folder is only ever read). Its profile is kept next to
/// the local sample (samples/game/game-profile.json), so no game's key or class names live in the repository.
/// </summary>
internal static class RealSaves
{
    public static string GameRootOrSkip() => Path.GetDirectoryName(TestFiles.GameOrSkip().Binary)!;

    public static GameProfile ProfileOrSkip()
    {
        var path = Path.Combine(TestFiles.GameOrSkip().Dir, GameProfile.FileName);
        if (!File.Exists(path))
        {
            Assert.Skip($"{path} not present");
        }
        return GameProfile.Parse(File.ReadAllText(path));
    }

    public static SaveProfile SavesOrSkip()
    {
        var saves = ProfileOrSkip().Saves;
        if (saves == null)
        {
            Assert.Skip("the reference game's profile has no saves section");
        }
        return saves!;
    }

    /// <summary>A temp folder holding copies of the profile's save files that exist in the game.</summary>
    public static string CopyOrSkip()
    {
        var saves = SavesOrSkip();
        var source = Path.Combine(GameRootOrSkip(), saves.Folder);
        if (!Directory.Exists(source))
        {
            Assert.Skip($"the reference game has no {saves.Folder} folder");
        }
        var dir = TempDir.Create("saves");
        foreach (var spec in saves.Files)
        {
            var file = Path.Combine(source, spec.FileName);
            if (File.Exists(file))
            {
                File.Copy(file, Path.Combine(dir, spec.FileName));
            }
        }
        return dir;
    }

    public static IEnumerable<(SaveFileSpec Spec, string Path)> Files(string dir)
        => SavesOrSkip().Files.Select(s => (s, Path.Combine(dir, s.FileName))).Where(x => File.Exists(x.Item2));
}
