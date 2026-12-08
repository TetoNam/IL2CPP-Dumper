using System.Text;
using Il2CppDumper.App;
using Il2CppDumper.Browse;
using Il2CppDumper.Mods;
using Il2CppDumper.Tests.Samples;

namespace Il2CppDumper.Tests.App;

[Collection(ConsoleCollection.Name)]
public class ModsViewModelTests
{
    private const string Literal = "fixture-literal-가나다";

    private static async Task<(MainViewModelTests.Env Env, ModsViewModel Mods)> Open()
    {
        var e = MainViewModelTests.NewEnv();
        await e.Vm.OpenAsync(e.Root);
        await e.Vm.Session!.Xrefs;
        await e.Vm.Browser!.Mods.Ready;
        return (e, e.Vm.Browser!.Mods);
    }

    private static TypeNode Type(GameSession s, string fullName)
        => s.Model.Types.Single(t => (t.Namespace.Length > 0 ? t.Namespace + "." : "") + t.Name == fullName);

    private static MethodNode M(TypeNode t, string name) => t.Methods.Single(m => m.Name == name);

    private static int LiteralIndex(string metadata) => MetadataStringWriter.ReadAll(File.ReadAllBytes(metadata)).ToList().IndexOf(Literal);

    [Fact]
    public async Task Edit_string_then_apply_changes_metadata()
    {
        var (e, mods) = await Open();
        Assert.True(mods.CanEditStrings);
        var index = LiteralIndex(e.Metadata);
        e.Dialogs.Edits.Enqueue("좋은 아침");
        mods.EditString(index);
        Assert.Contains(mods.Rows, r => r.Kind == "문자열" && r.Text.Contains("좋은 아침"));
        Assert.True(mods.HasUnapplied);
        await mods.ApplyAsync();
        Assert.Equal("좋은 아침", MetadataStringWriter.ReadAll(File.ReadAllBytes(e.Metadata))[index]);
        Assert.StartsWith("적용 1", mods.Status);
        Assert.False(mods.HasUnapplied);
        Assert.True(File.Exists(new ModPaths(e.Root).Patches));
    }

    [Fact]
    public async Task Return_constant_asks_value_and_adds_row()
    {
        var (e, mods) = await Open();
        var calc = Type(e.Vm.Session!, "Fixture.Calc");
        e.Dialogs.Values.Enqueue("99");
        e.Dialogs.Confirms.Enqueue(true);
        mods.ReturnConstant(calc, M(calc, "Add"), null);
        Assert.Contains(e.Dialogs.Asked, a => a.StartsWith("AskValue:", StringComparison.Ordinal));
        Assert.Contains(mods.Rows, r => r.Kind == "코드" && r.Text.Contains("항상 99 반환"));
    }

    [Fact]
    public async Task Inline_warning_always_shown()
    {
        var (e, mods) = await Open();
        var toggles = Type(e.Vm.Session!, "Fixture.Toggles");
        e.Dialogs.Confirms.Enqueue(false);
        mods.ReturnConstant(toggles, M(toggles, "Tick"), null);
        Assert.Contains(e.Dialogs.Asked, a => a.StartsWith("Confirm:", StringComparison.Ordinal) && a.Contains("인라인"));
        Assert.Empty(mods.Rows); // declined
    }

    [Fact]
    public async Task Shared_address_requires_confirm()
    {
        var (e, mods) = await Open();
        var s = e.Vm.Session!;
        var shared = s.Model.Types.SelectMany(t => t.Methods.Select(m => (t, m)))
            .First(x => x.m.Rva is { } r && s.Symbols.MethodNamesAt(r).Count >= 2
                && ReturnKinds.Of(s.Model.Game, x.m.MethodIndex) == ReturnKind.Void);
        e.Dialogs.Confirms.Enqueue(false);
        mods.ReturnConstant(shared.t, shared.m, null);
        var question = e.Dialogs.Asked.Single(a => a.StartsWith("Confirm:", StringComparison.Ordinal));
        Assert.All(s.Symbols.MethodNamesAt(shared.m.Rva!.Value), n => Assert.Contains(n, question));
        Assert.Contains("모두 함께 바뀝니다", question);
    }

    [Fact]
    public async Task Refused_patch_shows_reason()
    {
        var (e, mods) = await Open();
        var toggles = Type(e.Vm.Session!, "Fixture.Toggles");
        mods.ReturnConstant(toggles, M(toggles, "Origin"), null);
        Assert.Contains("이 반환 형식은 지원하지 않습니다", e.Dialogs.Errors);
    }

    [Fact]
    public async Task Import_csv_groups_rows_by_file()
    {
        var (e, mods) = await Open();
        var originals = MetadataStringWriter.ReadAll(File.ReadAllBytes(e.Metadata));
        var path = Path.Combine(TempDir.Create("csv"), "ko.csv");
        var filled = originals.Select((o, i) => (o, i)).Where(x => !LiteralClassifier.IsInternalName(x.o)).Take(2).Select(x => x.i).ToHashSet();
        TranslationCsv.Export(path, originals, i => filled.Contains(i) ? $"번역 {i}" : "", _ => "", includeInternal: false);
        e.Dialogs.OpenFiles.Enqueue(path);
        mods.ImportTranslation();
        var row = Assert.Single(mods.Rows);
        Assert.Equal("번역", row.Kind);
        Assert.Contains("ko.csv", row.Text);
        Assert.Contains("2줄", row.Text);
        Assert.Contains("2줄을 불러왔습니다", mods.Notice);
    }

    [Fact]
    public async Task Apply_updates_status_and_recent_stamps()
    {
        var (e, mods) = await Open();
        e.Dialogs.Edits.Enqueue("다른 문장");
        mods.EditString(LiteralIndex(e.Metadata));
        await mods.ApplyAsync();
        await e.Vm.OpenRecentAsync(e.Vm.RecentGames[0]);
        Assert.DoesNotContain(e.Dialogs.Asked, a => a.Contains("게임 파일이 바뀌었습니다"));
        await e.Vm.Browser!.Mods.Ready;
        await e.Vm.Browser!.Mods.RevertAsync();
        Assert.Equal("원본으로 되돌렸습니다", e.Vm.Browser!.Mods.Status);
    }

    [Fact]
    public async Task Apply_ignores_edits_made_while_it_runs()
    {
        var (e, mods) = await Open();
        var index = LiteralIndex(e.Metadata);
        e.Dialogs.Edits.Enqueue("첫 문장");
        mods.EditString(index);
        var release = new TaskCompletionSource();
        PatchSet? applied = null;
        mods.Applier = (game, set, prompts, code) =>
        {
            applied = set;
            release.Task.Wait();
            return PatchApplier.Apply(game, set, prompts, code);
        };
        var apply = mods.ApplyAsync();
        Assert.True(mods.IsBusy);
        e.Dialogs.Edits.Enqueue("적용 중에 바꾼 문장");
        mods.EditString(index);
        mods.Remove(mods.Rows[0]);
        release.SetResult();
        await apply;
        Assert.Equal("첫 문장", Assert.Single(applied!.Strings).NewText);
        Assert.Equal("첫 문장", MetadataStringWriter.ReadAll(File.ReadAllBytes(e.Metadata))[index]);
        Assert.Contains(mods.Rows, r => r.Text.Contains("첫 문장"));
        Assert.False(mods.HasUnapplied);
    }

    [Fact]
    public async Task Code_confirm_shows_the_changed_code()
    {
        var (e, mods) = await Open();
        var s = e.Vm.Session!;
        var over = M(Type(s, "Fixture.Toggles"), "Over");
        var cmp = s.Code.Disassemble(over.Rva!.Value).Lines.First(l => l.Text == "cmp ecx,0Ah");
        e.Dialogs.Values.Enqueue("999");
        e.Dialogs.Confirms.Enqueue(false);
        mods.ChangeImmediate(cmp.Rva);
        var question = e.Dialogs.Asked.Single(a => a.StartsWith("Confirm:", StringComparison.Ordinal));
        Assert.Contains("바뀐 뒤 코드", question);
        Assert.Contains("cmp ecx,3E7h", question);
        Assert.Contains("우회 코드", question);
    }

    [Fact]
    public async Task Apply_reuses_the_code_of_the_opened_game_and_its_settings()
    {
        var (e, mods) = await Open();
        Assert.NotNull(e.Vm.Session!.Config);
        var paths = new ModPaths(e.Root);
        e.Dialogs.Edits.Enqueue("문장");
        mods.EditString(LiteralIndex(e.Metadata));
        Func<string, string, CodePatcher>? context = null;
        mods.Applier = (game, set, prompts, code) =>
        {
            context = code;
            return PatchApplier.Apply(game, set, prompts, code);
        };
        await mods.ApplyAsync();
        Assert.Same(mods.Patcher, context!(paths.BackupBinary, paths.BackupMetadata));
    }

    [Fact]
    public async Task Mods_setup_failure_does_not_block_opening()
    {
        var (e, mods) = await Open();
        e.Dialogs.Edits.Enqueue("문장");
        mods.EditString(LiteralIndex(e.Metadata));
        await mods.ApplyAsync();
        using (new FileStream(new ModPaths(e.Root).BackupMetadata, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await e.Vm.OpenRecentAsync(e.Vm.RecentGames[0]);
            Assert.Equal(Screen.Browsing, e.Vm.Screen);
            var reopened = e.Vm.Browser!.Mods;
            await reopened.Ready;
            Assert.False(reopened.CanEditStrings);
            Assert.Contains("준비하지 못했습니다", reopened.DisabledReason);
        }
    }

    [Fact]
    public async Task Non_v108_hides_string_editing()
    {
        var (e, _) = await Open();
        var s = e.Vm.Session!;
        var fake = Path.Combine(TempDir.Create("fake"), "global-metadata.dat");
        File.Copy(TestFiles.FakeMetadata(29), fake);
        var mods = new ModsViewModel(s with { Location = s.Location with { MetadataPath = fake } }, e.Dialogs, () => { });
        await mods.Ready;
        Assert.False(mods.CanEditStrings);
        Assert.Contains("v108", mods.DisabledReason);
        Assert.True(mods.CanEditCode);
    }
}
