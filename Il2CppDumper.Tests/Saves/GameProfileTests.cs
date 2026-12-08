using Il2CppDumper.Game;
using Il2CppDumper.Live;
using Il2CppDumper.Saves;
using Il2CppDumper.Tests.Browse;
using Il2CppDumper.Tests.Samples;

namespace Il2CppDumper.Tests.Saves;

/// <summary>A made-up profile for tests: the repository carries no real game's key or names.</summary>
internal static class TestProfile
{
    public static readonly SaveKey Key = new("test-password", "test-salt", 1000);

    public const string Json = """
        {
          "saves": {
            "folder": "SaveData",
            "summary": { "savedAt": 2, "day": 2002, "saveCount": 4, "thumbnail": 5 },
            "key": { "password": "test-password", "salt": "test-salt", "iterations": 1000 },
            "files": [
              { "name": "slot1", "encrypted": true, "rootType": "Game.Slot" },
              { "name": "slot2", "encrypted": true, "rootType": "Game.Slot" },
              { "name": "settings", "encrypted": false, "rootType": "Game.Settings" }
            ]
          },
          "progressData": {
            "rootType": "Game.Slot",
            "path": [
              { "static": "SlotManager", "field": "_instance" },
              { "dictionary": "_slots", "key": "_current" },
              { "field": "_data" }
            ]
          }
        }
        """;

    public static GameProfile Profile => GameProfile.Parse(Json);

    public static SaveFileSpec Slot => Profile.Saves!.Files[0];
}

public class GameProfileTests
{
    [Fact]
    public void Profile_lists_save_files_and_progress_path()
    {
        var p = TestProfile.Profile;
        Assert.Equal(["slot1", "slot2", "settings"], p.Saves!.Files.Select(f => f.FileName));
        Assert.Equal(TestProfile.Key, p.Saves.Files[0].Key);
        Assert.True(p.Saves.Files[0].Aes);
        Assert.Null(p.Saves.Files[2].Key);
        Assert.All(p.Saves.Files, f => Assert.Equal("SaveData", f.Folder));
        Assert.Equal("Game.Settings", p.Saves.Files[2].RootType);
        Assert.Equal(new SaveSummaryKeys(2, 2002, 4, 5), p.Saves.Summary);
        Assert.Equal("Game.Slot", p.Progress!.RootType);
        Assert.Equal([new StaticField("SlotManager", "_instance"), new DictionaryValue("_slots", "_current"), new Field("_data")], p.Progress.Steps);
    }

    [Fact]
    public void Both_sections_are_optional()
    {
        var p = GameProfile.Parse("{}");
        Assert.Null(p.Saves);
        Assert.Null(GameProfile.Parse(TestProfile.Json.Replace("\"summary\"", "\"unused\"")).Saves!.Summary);
        Assert.Null(p.Progress);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{ "saves": { "folder": "S", "files": [ { "name": "a", "encrypted": true, "rootType": "R" } ] } }""")] // encrypted without a key
    [InlineData("""{ "saves": { "folder": "S", "files": [ { "encrypted": false, "rootType": "R" } ] } }""")] // no name
    [InlineData("""{ "saves": { "folder": "..\\..", "files": [ { "name": "a", "encrypted": false, "rootType": "R" } ] } }""")] // leaves the game folder
    [InlineData("""{ "progressData": { "rootType": "R", "path": [ { "jump": "x" } ] } }""")] // unknown step
    public void Broken_profile_is_refused_in_korean(string json)
    {
        var ex = Assert.Throws<GameProfileException>(() => GameProfile.Parse(json));
        Assert.StartsWith("게임 프로필(game-profile.json)을 읽지 못했습니다", ex.Message);
    }

    [Fact]
    public void Profile_lives_in_the_mods_folder_of_the_game()
    {
        var root = TempDir.Create("profile");
        var game = new GameLocation(root, null!, null!, "t", null!, LocateError.None);
        Assert.Equal(Path.Combine(root, "Il2CppDumper_mods", "game-profile.json"), GameProfile.PathFor(game));
        Assert.Equal((null, null), GameProfile.Load(game));
        Directory.CreateDirectory(Path.GetDirectoryName(GameProfile.PathFor(game))!);
        File.WriteAllText(GameProfile.PathFor(game), TestProfile.Json);
        Assert.Equal("slot1", GameProfile.Load(game).Profile!.Saves!.Files[0].FileName);
        File.WriteAllText(GameProfile.PathFor(game), "{");
        var (profile, error) = GameProfile.Load(game);
        Assert.Null(profile);
        Assert.StartsWith("게임 프로필(game-profile.json)을 읽지 못했습니다", error);
    }

    [Fact]
    public void Save_editing_needs_a_profile()
    {
        var game = new GameLocation(TempDir.Create("profile"), null!, null!, "t", null!, LocateError.None);
        Assert.Equal(SaveFormat.NoProfile, SaveFormat.Check(GameModelTests.Fixture(), game, null));
        Assert.Equal(SaveFormat.NotSupported, SaveFormat.Check(GameModelTests.Fixture(), game, TestProfile.Profile.Saves));
    }

    [Fact]
    public void Codec_uses_the_profile_key()
    {
        var msgPack = MsgPackTests.H("93 01 02 03");
        var file = SaveCodec.Encode(msgPack, TestProfile.Key);
        Assert.Equal(msgPack, SaveCodec.Decode(file, TestProfile.Key).MsgPack);
        Assert.Equal(SaveCodec.CannotDecrypt, Assert.Throws<SaveFormatException>(() => SaveCodec.Decode(file, new SaveKey("other", "test-salt", 1000))).Message);
    }
}
