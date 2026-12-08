using Il2CppDumper.Game;
using Il2CppDumper.Saves;
using Il2CppDumper.Tests.Samples;

namespace Il2CppDumper.Tests.Saves;

[CollectionDefinition(Name, DisableParallelization = true)] // SaveStore.Running / BeforeReplace are static seams
public sealed class SaveStoreCollection
{
    public const string Name = "Save store";
}

[Collection(SaveStoreCollection.Name)]
public class SaveStoreTests
{
    private static readonly SaveFileSpec Slot = TestProfile.Slot;

    /// <summary>A copy of the fixture game with a synthetic data1 slot in SaveData.</summary>
    internal static (GameLocation Game, string File) NewGame()
    {
        var root = GameCopy.CreateMinimal(TestFiles.FixtureOrSkip(), "세이브 저장 테스트");
        var game = GameLocator.Locate(root);
        Directory.CreateDirectory(Path.Combine(game.Root, Slot.Folder));
        var file = Path.Combine(Path.Combine(game.Root, Slot.Folder), Slot.FileName);
        File.WriteAllBytes(file, SaveCodec.Encode(SyntheticSave.Bytes0(), Slot.Key));
        return (game, file);
    }

    private static byte[] Edited(int coins)
    {
        var d = SaveDocument.Load(SyntheticSave.Bytes0(), SyntheticSave.Schema());
        Assert.Null(d.SetValue(d.Field(2030), coins.ToString()));
        return d.Encode();
    }

    private static T WithSeams<T>(Func<T> body, Func<GameLocation, bool>? running = null, Action<string>? beforeReplace = null)
    {
        SaveStore.Running = running ?? (_ => false);
        SaveStore.BeforeReplace = beforeReplace;
        try
        {
            return body();
        }
        finally
        {
            SaveStore.Running = GameRunning.IsRunning;
            SaveStore.BeforeReplace = null;
        }
    }

    [Fact]
    public void Save_backs_up_then_writes_verified()
    {
        var (game, file) = NewGame();
        var before = File.ReadAllBytes(file);
        var msg = Edited(77);
        var r = WithSeams(() => SaveStore.Save(game, Slot, SaveStore.Hash(file), msg));
        Assert.Null(r.Error);
        Assert.True(r.Written);
        Assert.Equal(msg, SaveCodec.Decode(File.ReadAllBytes(file), Slot.Key).MsgPack);
        Assert.Equal(SaveStore.Hash(file), r.NewHash);
        var backup = Assert.Single(SaveStore.Backups(game, Slot.FileName));
        Assert.Equal(before, File.ReadAllBytes(backup.Path));
        Assert.StartsWith(Path.Combine(game.Root, "Il2CppDumper_mods", "saves", Slot.FileName + "."), backup.Path);
    }

    [Fact]
    public void Running_game_refuses()
    {
        var (game, file) = NewGame();
        var before = File.ReadAllBytes(file);
        var r = WithSeams(() => SaveStore.Save(game, Slot, SaveStore.Hash(file), Edited(1)), running: _ => true);
        Assert.False(r.Written);
        Assert.Equal("게임이 실행 중입니다. 게임을 종료한 뒤 저장하세요.", r.Error);
        Assert.Equal(before, File.ReadAllBytes(file));
        Assert.Empty(SaveStore.Backups(game, Slot.FileName));
    }

    [Fact]
    public void Changed_since_open_refuses()
    {
        var (game, file) = NewGame();
        var r = WithSeams(() => SaveStore.Save(game, Slot, "0000", Edited(1)));
        Assert.Equal("세이브 파일이 열린 뒤에 바뀌었습니다. 다시 열어 주세요.", r.Error);
        Assert.Empty(SaveStore.Backups(game, Slot.FileName));
    }

    [Fact]
    public void Locked_target_keeps_original_and_cleans_tmp()
    {
        var (game, file) = NewGame();
        var before = File.ReadAllBytes(file);
        var hash = SaveStore.Hash(file);
        SaveResult r;
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            r = WithSeams(() => SaveStore.Save(game, Slot, hash, Edited(1)));
        }
        Assert.False(r.Written);
        Assert.StartsWith("저장하지 못했습니다: ", r.Error);
        Assert.EndsWith(". 세이브 파일은 그대로입니다.", r.Error);
        Assert.Equal(before, File.ReadAllBytes(file));
        Assert.Empty(Directory.GetFiles(Path.Combine(game.Root, Slot.Folder), "*.il2cppdumper-tmp"));
    }

    [Fact]
    public void Failure_before_replace_keeps_original()
    {
        var (game, file) = NewGame();
        var before = File.ReadAllBytes(file);
        var r = WithSeams(() => SaveStore.Save(game, Slot, SaveStore.Hash(file), Edited(1)), beforeReplace: _ => throw new InvalidOperationException("boom"));
        Assert.False(r.Written);
        Assert.Equal(before, File.ReadAllBytes(file));
        Assert.Empty(Directory.GetFiles(Path.Combine(game.Root, Slot.Folder), "*.il2cppdumper-tmp"));
    }

    [Fact]
    public void Second_save_after_first_is_allowed()
    {
        var (game, file) = NewGame();
        var first = WithSeams(() => SaveStore.Save(game, Slot, SaveStore.Hash(file), Edited(1)));
        var second = WithSeams(() => SaveStore.Save(game, Slot, first.NewHash!, Edited(2)));
        Assert.Null(second.Error);
        Assert.Equal(2, SaveStore.Backups(game, Slot.FileName).Count);
        Assert.Equal(Edited(2), SaveCodec.Decode(File.ReadAllBytes(file), Slot.Key).MsgPack);
    }

    [Fact]
    public void Restore_brings_back_backup_and_backs_up_current()
    {
        var (game, file) = NewGame();
        var original = File.ReadAllBytes(file);
        WithSeams(() => SaveStore.Save(game, Slot, SaveStore.Hash(file), Edited(5)));
        var edited = File.ReadAllBytes(file);
        var backup = Assert.Single(SaveStore.Backups(game, Slot.FileName));
        var r = WithSeams(() => SaveStore.Restore(game, Slot, backup));
        Assert.Null(r.Error);
        Assert.Equal(original, File.ReadAllBytes(file));
        var all = SaveStore.Backups(game, Slot.FileName);
        Assert.Equal(2, all.Count);
        Assert.Equal(edited, File.ReadAllBytes(all[0].Path)); // newest first: the state before restoring
    }

    [Fact]
    public void Nothing_is_created_in_SaveData_folder()
    {
        var (game, file) = NewGame();
        var names = Directory.GetFiles(Path.Combine(game.Root, Slot.Folder)).Order().ToList();
        WithSeams(() => SaveStore.Save(game, Slot, SaveStore.Hash(file), Edited(5)));
        WithSeams(() => SaveStore.Restore(game, Slot, SaveStore.Backups(game, Slot.FileName)[0]));
        Assert.Equal(names, Directory.GetFiles(Path.Combine(game.Root, Slot.Folder)).Order().ToList());
    }
}
