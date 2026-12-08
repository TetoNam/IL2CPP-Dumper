using Il2CppDumper.Game;
using Il2CppDumper.Mods;
using Il2CppDumper.Tests.Samples;
using static Il2CppDumper.Tests.Samples.TestFiles;

namespace Il2CppDumper.Tests.Mods;

/// <summary>Scripted answers for the re-backup question; records what was asked.</summary>
public sealed class FakeModPrompts(params bool[] answers) : IModPrompts
{
    private readonly Queue<bool> queue = new(answers);
    public List<string> Asked { get; } = [];

    public bool ConfirmRebackup(string message)
    {
        Asked.Add(message);
        return queue.Count > 0 ? queue.Dequeue() : throw new InvalidOperationException($"unexpected question: {message}");
    }
}

[Collection(PatchApplierCollection.Name)]
public class PatchApplierTests
{
    private const string Literal = "fixture-literal-가나다";
    private const string Longer = "바뀐 문자열입니다 — 한국어로 더 길게";

    internal sealed record Env(GameLocation Game, ModPaths Paths, string Binary, string Metadata);

    internal static Env NewGame(string name = "テスト 수정 테스트")
    {
        var root = GameCopy.CreateMinimal(FixtureOrSkip(), name);
        var game = GameLocator.Locate(root);
        Assert.Equal(LocateError.None, game.Error);
        return new Env(game, new ModPaths(game.Root), game.BinaryPath!, game.MetadataPath!);
    }

    internal static int LiteralIndex(string metadataPath, string value)
        => MetadataStringWriter.ReadAll(File.ReadAllBytes(metadataPath)).ToList().IndexOf(value);

    /// <summary>Edits are always made against the original text, so the index comes from the backup once there is one.</summary>
    private static PatchSet StringEditSet(Env e, string text = Longer)
    {
        var original = File.Exists(e.Paths.BackupMetadata) ? e.Paths.BackupMetadata : e.Metadata;
        var set = new PatchSet();
        set.SetString(new StringEdit(LiteralIndex(original, Literal), Literal, text, "직접", true, DateTime.UtcNow));
        return set;
    }

    private static (string Bin, string Meta) Hashes(Env e) => (Sha256(e.Binary), Sha256(e.Metadata));

    /// <summary>A game update: the file is replaced by a different build (different size, so it cannot look like an edit).</summary>
    private static void Update(string path) => File.AppendAllBytes(path, new byte[8192].Select((_, i) => (byte)(i * 7)).ToArray());

    [Fact]
    public void First_apply_creates_backup_and_writes()
    {
        var e = NewGame();
        var before = Hashes(e);
        Assert.Equal(BackupState.None, PatchApplier.Check(e.Game));
        var r = PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts());
        Assert.Null(r.Error);
        Assert.True(r.Written);
        Assert.Equal(1, r.Applied);
        Assert.Equal(before, (Sha256(e.Paths.BackupBinary), Sha256(e.Paths.BackupMetadata)));
        Assert.Equal(Longer, MetadataStringWriter.ReadAll(File.ReadAllBytes(e.Metadata))[LiteralIndex(e.Paths.BackupMetadata, Literal)]);
        Assert.Equal(BackupState.Applied, PatchApplier.Check(e.Game));
        Assert.True(File.Exists(e.Paths.State));
    }

    [Fact]
    public void Apply_twice_builds_from_backup()
    {
        var e = NewGame();
        PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts());
        var once = Sha256(e.Metadata);
        PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts());
        Assert.Equal(once, Sha256(e.Metadata));
        PatchApplier.Apply(e.Game, StringEditSet(e, "다른 문장"), new FakeModPrompts());
        var all = MetadataStringWriter.ReadAll(File.ReadAllBytes(e.Metadata));
        Assert.Contains("다른 문장", all);
        Assert.DoesNotContain(Longer, all);
    }

    [Fact]
    public void Revert_restores_original_hashes()
    {
        var e = NewGame();
        var before = Hashes(e);
        PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts());
        var r = PatchApplier.Revert(e.Game);
        Assert.Null(r.Error);
        Assert.Equal(before, Hashes(e));
        Assert.Equal(BackupState.Original, PatchApplier.Check(e.Game));
    }

    [Fact]
    public void Revert_without_backup_says_so()
    {
        var e = NewGame();
        Assert.Equal("백업이 없습니다. 아직 게임에 적용한 적이 없습니다.", PatchApplier.Revert(e.Game).Error);
    }

    [Fact]
    public void Locked_file_writes_nothing()
    {
        var e = NewGame();
        var before = Hashes(e);
        using (new FileStream(e.Binary, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var r = PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts());
            Assert.False(r.Written);
            Assert.Equal("게임이 실행 중입니다. 게임을 종료한 뒤 다시 시도하세요.", r.Error);
        }
        Assert.Equal(before, Hashes(e));
        Assert.False(Directory.Exists(e.Paths.BackupDir));
    }

    [Fact]
    public void Changed_game_asks_to_rebackup()
    {
        var e = NewGame();
        PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts());
        Update(e.Binary);
        Assert.Equal(BackupState.Changed, PatchApplier.Check(e.Game));

        var no = new FakeModPrompts(false);
        var r = PatchApplier.Apply(e.Game, StringEditSet(e), no);
        Assert.Equal("적용을 취소했습니다.", r.Error);
        Assert.Equal(["게임 파일이 바뀌었습니다(업데이트로 보임). 지금 파일을 새 원본으로 백업할까요?"], no.Asked);

        var updated = Sha256(e.Binary);
        var yes = new FakeModPrompts(true);
        Assert.Null(PatchApplier.Apply(e.Game, StringEditSet(e), yes).Error);
        Assert.Equal(updated, Sha256(e.Paths.BackupBinary));
    }

    [Fact]
    public void Mismatched_string_edit_is_skipped()
    {
        var e = NewGame();
        var set = new PatchSet();
        set.SetString(new StringEdit(LiteralIndex(e.Metadata, Literal), "다른 원문", "x", "직접", true, DateTime.UtcNow));
        var r = PatchApplier.Apply(e.Game, set, new FakeModPrompts());
        Assert.Equal(0, r.Applied);
        Assert.Contains(r.Skipped, s => s.Reason == "원문이 다릅니다");
    }

    [Fact]
    public void Mismatched_and_unknown_code_patches_are_skipped()
    {
        var e = NewGame();
        var set = new PatchSet();
        set.AddCode(new CodePatch(CodePatchKind.BranchNever, "Fixture.Toggles::public static void Tick()", 0, "CCCCCC", "", "x", [], true, DateTime.UtcNow));
        set.AddCode(new CodePatch(CodePatchKind.BranchNever, "Nope::void X()", 0, "74", "", "y", [], true, DateTime.UtcNow));
        var r = PatchApplier.Apply(e.Game, set, new FakeModPrompts());
        Assert.Equal(0, r.Applied);
        Assert.Contains(r.Skipped, s => s.What == "x" && s.Reason == CodePatcher.SkipBytes);
        Assert.Contains(r.Skipped, s => s.What == "y" && s.Reason == CodePatcher.SkipMissing);
    }

    [Fact]
    public void Code_that_cannot_be_read_says_so()
    {
        var e = NewGame();
        var set = new PatchSet();
        set.AddCode(new CodePatch(CodePatchKind.BranchNever, "Fixture.Toggles::public static void Tick()", 0, "75", "", "x", [], true, DateTime.UtcNow));
        var r = PatchApplier.Apply(e.Game, set, new FakeModPrompts(), (_, _) => throw new InvalidOperationException("ERROR: auto mode failed"));
        Assert.Equal("코드를 읽지 못했습니다", Assert.Single(r.Skipped).Reason);
    }

    [Fact]
    public void Disabled_edits_are_not_applied()
    {
        var e = NewGame();
        var set = StringEditSet(e);
        set.SetEnabled(set.Strings[0], false);
        var r = PatchApplier.Apply(e.Game, set, new FakeModPrompts());
        Assert.Equal(0, r.Applied);
        Assert.Equal(Sha256(e.Paths.BackupMetadata), Sha256(e.Metadata));
    }

    [Fact]
    public void Failure_during_write_rolls_back()
    {
        var e = NewGame();
        PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts());
        var before = Hashes(e); // the applied state
        var calls = 0;
        PatchApplier.BeforeReplace = target =>
        {
            if (++calls == 2)
            {
                throw new IOException("disk full");
            }
        };
        try
        {
            var r = PatchApplier.Apply(e.Game, StringEditSet(e, "또 다른 문장"), new FakeModPrompts());
            Assert.False(r.Written);
            Assert.StartsWith("적용하지 못했습니다", r.Error);
        }
        finally
        {
            PatchApplier.BeforeReplace = null;
        }
        Assert.Equal(before, Hashes(e));
        Assert.Empty(Directory.GetFiles(e.Game.Root, "*.il2cppdumper-tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public void Corrupt_backup_blocks_apply_and_revert()
    {
        var e = NewGame();
        PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts());
        var before = Hashes(e);
        var backup = File.ReadAllBytes(e.Paths.BackupMetadata);
        backup[100] ^= 0xFF;
        File.WriteAllBytes(e.Paths.BackupMetadata, backup);
        const string corrupt = "백업이 손상되었습니다. 게임 파일 무결성 검사 등으로 원본을 복구한 뒤 백업을 새로 만드세요.";
        Assert.Equal(BackupState.Corrupt, PatchApplier.Check(e.Game));
        Assert.Equal(corrupt, PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts()).Error);
        Assert.Equal(corrupt, PatchApplier.Revert(e.Game).Error);
        Assert.Equal(before, Hashes(e));
    }

    [Fact]
    public void Deleted_backup_folder_blocks_apply_and_revert()
    {
        var e = NewGame();
        PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts());
        Directory.Delete(e.Paths.BackupDir, recursive: true);
        var edited = Hashes(e);
        Assert.Equal(BackupState.BackupMissing, PatchApplier.Check(e.Game));
        Assert.Equal(PatchApplier.BackupMissing, PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts()).Error);
        Assert.Equal(PatchApplier.BackupMissing, PatchApplier.Revert(e.Game).Error);
        Assert.Equal(edited, Hashes(e));
        Assert.False(File.Exists(e.Paths.BackupMetadata)); // the edited file never becomes the "original"
    }

    [Fact]
    public void Edited_files_without_any_record_are_not_taken_as_originals()
    {
        var e = NewGame();
        PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts());
        Directory.Delete(e.Paths.Root, recursive: true); // the whole mods folder is gone, the edited files stay
        Assert.Equal(BackupState.BackupMissing, PatchApplier.Check(e.Game));
        Assert.Equal(PatchApplier.BackupMissing, PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts()).Error);
    }

    [Fact]
    public void Unreadable_backup_record_is_corrupt()
    {
        var e = NewGame();
        PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts());
        File.WriteAllText(e.Paths.BackupInfo, "{ \"binarySha256\": ");
        var edited = Hashes(e);
        Assert.Equal(BackupState.Corrupt, PatchApplier.Check(e.Game));
        Assert.Equal(PatchApplier.Corrupt, PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts()).Error);
        Assert.Equal(edited, Hashes(e));
    }

    [Fact]
    public void Lost_apply_record_is_not_taken_for_an_update()
    {
        var e = NewGame();
        PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts());
        var originals = (Sha256(e.Paths.BackupBinary), Sha256(e.Paths.BackupMetadata));
        File.Delete(e.Paths.State);
        Assert.Equal(BackupState.Applied, PatchApplier.Check(e.Game));
        Assert.Null(PatchApplier.Apply(e.Game, StringEditSet(e, "다시"), new FakeModPrompts()).Error); // no re-backup question
        Assert.Equal(originals, (Sha256(e.Paths.BackupBinary), Sha256(e.Paths.BackupMetadata)));
    }

    [Fact]
    public void In_place_code_bytes_with_lost_record_are_not_taken_for_an_update()
    {
        var e = NewGame();
        PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts());
        var bytes = File.ReadAllBytes(e.Binary);
        bytes[0x1000] ^= 0xFF; // what an in-place code edit looks like: same size, a few bytes differ
        bytes[0x1001] ^= 0xFF;
        File.WriteAllBytes(e.Binary, bytes);
        File.WriteAllText(e.Paths.State, "{ broken");
        var original = Sha256(e.Paths.BackupBinary);
        Assert.Equal(BackupState.Applied, PatchApplier.Check(e.Game));
        Assert.Null(PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts()).Error);
        Assert.Equal(original, Sha256(e.Paths.BackupBinary));
        Assert.Equal(original, Sha256(e.Binary)); // rebuilt from the backup
    }

    [Fact]
    public void Pending_result_is_recorded_before_the_files_are_replaced()
    {
        var e = NewGame();
        string? recorded = null;
        PatchApplier.BeforeReplace = _ => recorded ??= File.ReadAllText(e.Paths.State);
        try
        {
            Assert.Null(PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts()).Error);
        }
        finally
        {
            PatchApplier.BeforeReplace = null;
        }
        Assert.Contains(Sha256(e.Metadata), recorded);
    }

    [Fact]
    public void Only_the_updated_file_is_backed_up_again()
    {
        var e = NewGame();
        var originalMetadata = Sha256(e.Metadata);
        PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts());
        Update(e.Binary);
        var updated = Sha256(e.Binary);
        var yes = new FakeModPrompts(true);
        Assert.Null(PatchApplier.Apply(e.Game, StringEditSet(e), yes).Error);
        Assert.Single(yes.Asked);
        Assert.Equal(updated, Sha256(e.Paths.BackupBinary));
        Assert.Equal(originalMetadata, Sha256(e.Paths.BackupMetadata)); // the edited metadata is never the new original
        Assert.Contains(Longer, MetadataStringWriter.ReadAll(File.ReadAllBytes(e.Metadata)));
    }

    [Fact]
    public void Revert_after_an_update_keeps_the_update()
    {
        var e = NewGame();
        PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts());
        Update(e.Binary);
        var now = Hashes(e);
        Assert.Equal(PatchApplier.RevertChanged, PatchApplier.Revert(e.Game).Error);
        Assert.Equal(now, Hashes(e));
    }

    [Fact]
    public void Unexpected_failure_during_write_rolls_back()
    {
        var e = NewGame();
        var before = Hashes(e);
        var calls = 0;
        PatchApplier.BeforeReplace = _ =>
        {
            if (++calls == 2)
            {
                throw new InvalidOperationException("boom");
            }
        };
        try
        {
            var r = PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts());
            Assert.False(r.Written);
            Assert.StartsWith("적용하지 못했습니다", r.Error);
        }
        finally
        {
            PatchApplier.BeforeReplace = null;
        }
        Assert.Equal(before, Hashes(e));
        Assert.Equal(BackupState.Original, PatchApplier.Check(e.Game));
    }

    [Fact]
    public void Backup_interrupted_before_its_record_is_redone()
    {
        var e = NewGame();
        Directory.CreateDirectory(e.Paths.BackupDir);
        File.Copy(e.Binary, e.Paths.BackupBinary); // copies made, record not yet written
        Assert.Equal(BackupState.None, PatchApplier.Check(e.Game));
        Assert.Null(PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts()).Error);
    }

    [Fact]
    public void Save_folder_is_never_touched()
    {
        var e = NewGame();
        var save = Path.Combine(e.Game.Root, "SaveData", "data1");
        Directory.CreateDirectory(Path.GetDirectoryName(save)!);
        File.WriteAllBytes(save, [1, 2, 3]);
        var stamp = File.GetLastWriteTimeUtc(save);
        PatchApplier.Apply(e.Game, StringEditSet(e), new FakeModPrompts());
        PatchApplier.Revert(e.Game);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(save));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(save));
    }
}

[CollectionDefinition(Name, DisableParallelization = true)] // BeforeReplace is a static seam
public sealed class PatchApplierCollection
{
    public const string Name = "Patch applier";
}
