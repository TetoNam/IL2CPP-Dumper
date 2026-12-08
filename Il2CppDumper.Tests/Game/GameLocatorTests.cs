using Il2CppDumper.Game;
using Il2CppDumper.Tests.Samples;

namespace Il2CppDumper.Tests.Game;

public class GameLocatorTests
{
    /// <summary>Empty-file game layout under a non-ASCII root: Game.exe, GameAssembly.dll, Game_Data\il2cpp_data\Metadata\global-metadata.dat, app.info.</summary>
    private static string FakeGame(bool binary = true, bool metadata = true, string dataName = "Game_Data", bool mono = false)
    {
        var root = Path.Combine(TempDir.Create(), "テスト ゲーム 게임");
        var data = Path.Combine(root, dataName);
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(root, "Game.exe"), "");
        File.WriteAllText(Path.Combine(data, "app.info"), "TestStudio\nTestGame");
        if (binary)
        {
            File.WriteAllText(Path.Combine(root, "GameAssembly.dll"), "");
        }
        if (metadata)
        {
            Directory.CreateDirectory(Path.Combine(data, "il2cpp_data", "Metadata"));
            File.WriteAllText(Path.Combine(data, "il2cpp_data", "Metadata", "global-metadata.dat"), "");
        }
        if (mono)
        {
            Directory.CreateDirectory(Path.Combine(data, "Managed"));
            File.WriteAllText(Path.Combine(data, "Managed", "Assembly-CSharp.dll"), "");
        }
        return root;
    }

    [Fact]
    public void Locate_root_folder_finds_both_files()
    {
        var root = FakeGame();
        var g = GameLocator.Locate(root);
        Assert.Equal(LocateError.None, g.Error);
        Assert.Null(g.Message);
        Assert.Equal(root, g.Root);
        Assert.Equal(Path.Combine(root, "GameAssembly.dll"), g.BinaryPath);
        Assert.Equal(Path.Combine(root, "Game_Data", "il2cpp_data", "Metadata", "global-metadata.dat"), g.MetadataPath);
        Assert.Equal("TestGame", g.Name);
        Assert.Null(g.UnityVersion);
    }

    [Theory]
    [InlineData("Game.exe")]
    [InlineData("GameAssembly.dll")]
    [InlineData("Game_Data")]
    [InlineData(@"Game_Data\il2cpp_data\Metadata\global-metadata.dat")]
    public void Locate_from_inner_paths_finds_same_root(string inner)
    {
        var root = FakeGame();
        var g = GameLocator.Locate(Path.Combine(root, inner));
        Assert.Equal(LocateError.None, g.Error);
        Assert.Equal(root, g.Root);
    }

    [Fact]
    public void Locate_picks_data_folder_matching_exe()
    {
        var root = FakeGame();
        Directory.CreateDirectory(Path.Combine(root, "Other_Data", "il2cpp_data", "Metadata"));
        File.WriteAllText(Path.Combine(root, "Other_Data", "il2cpp_data", "Metadata", "global-metadata.dat"), "");
        var g = GameLocator.Locate(root);
        Assert.Equal(Path.Combine(root, "Game_Data", "il2cpp_data", "Metadata", "global-metadata.dat"), g.MetadataPath);
    }

    [Fact]
    public void Locate_without_metadata_reports_NoMetadata()
    {
        var g = GameLocator.Locate(FakeGame(metadata: false));
        Assert.Equal(LocateError.NoMetadata, g.Error);
        Assert.Equal("global-metadata.dat을 찾지 못했습니다. 이 게임은 메타데이터가 암호화되었거나 IL2CPP 게임이 아닐 수 있습니다. 파일을 직접 선택할 수도 있습니다.", g.Message);
        Assert.NotNull(g.BinaryPath);
    }

    [Fact]
    public void Locate_mono_game_reports_MonoGame()
    {
        var g = GameLocator.Locate(FakeGame(binary: false, metadata: false, mono: true));
        Assert.Equal(LocateError.MonoGame, g.Error);
        Assert.Equal(@"IL2CPP 게임이 아니라 Mono 게임이라 이 도구가 필요 없습니다. dnSpy 등으로 Game_Data\Managed\Assembly-CSharp.dll을 바로 열 수 있습니다.", g.Message);
    }

    [Fact]
    public void Locate_without_binary_reports_NoBinary()
    {
        var g = GameLocator.Locate(FakeGame(binary: false));
        Assert.Equal(LocateError.NoBinary, g.Error);
        Assert.Equal("GameAssembly.dll을 찾지 못했습니다. 게임 폴더(게임 .exe가 있는 폴더)를 선택하세요.", g.Message);
    }

    [Fact]
    public void Locate_missing_path_reports_PathNotFound()
    {
        var path = Path.Combine(TempDir.Create(), "nope");
        var g = GameLocator.Locate(path);
        Assert.Equal(LocateError.PathNotFound, g.Error);
        Assert.Equal($"선택한 경로를 찾을 수 없습니다: {path}", g.Message);
    }

    [Fact]
    public void Locate_real_game_reads_unity_version()
    {
        var s = TestFiles.GameOrSkip();
        var g = GameLocator.Locate(Path.GetDirectoryName(s.Binary)!);
        Assert.Equal(LocateError.None, g.Error);
        Assert.Matches(@"^\d+.\d+.\d+[a-z]\d+$", g.UnityVersion);
        Assert.False(string.IsNullOrEmpty(g.Name));
        Assert.Equal(s.Metadata, g.MetadataPath);
    }

    [Fact]
    public void Locate_game_under_a_parent_folder_named_Data()
    {
        var parent = Path.Combine(TempDir.Create(), "My_Data", "Games");
        Directory.CreateDirectory(parent);
        var root = Path.Combine(parent, "Game");
        Directory.Move(FakeGame(), root);
        foreach (var inner in new[] { "", "Game.exe", @"Game_Data\il2cpp_data\Metadata\global-metadata.dat" })
        {
            var g = GameLocator.Locate(Path.Combine(root, inner));
            Assert.Equal(LocateError.None, g.Error);
            Assert.Equal(root, g.Root);
        }
    }
}
