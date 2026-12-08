namespace Il2CppDumper.Tests.Samples;

/// <summary>Minimal copy of a sample as a game folder: GameAssembly.dll + Game_Data\il2cpp_data\Metadata\global-metadata.dat.</summary>
public static class GameCopy
{
    public static string CreateMinimal(Sample s, string folderName)
    {
        var root = Path.Combine(TempDir.Create(), folderName);
        var meta = Path.Combine(root, "Game_Data", "il2cpp_data", "Metadata");
        Directory.CreateDirectory(meta);
        File.Copy(s.Binary, Path.Combine(root, "GameAssembly.dll"));
        File.Copy(s.Metadata, Path.Combine(meta, "global-metadata.dat"));
        return root;
    }
}
