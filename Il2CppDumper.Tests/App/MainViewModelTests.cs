using System.ComponentModel;
using Il2CppDumper.App;
using Il2CppDumper.Tests.Samples;
using static Il2CppDumper.Tests.Samples.TestFiles;

namespace Il2CppDumper.Tests.App;

[Collection(ConsoleCollection.Name)]
public class MainViewModelTests
{
    internal sealed record Env(MainViewModel Vm, FakeDialogs Dialogs, string Root, string Binary, string Metadata);

    /// <summary>Fixture copied as a game folder with a non-ASCII name; settings skip DummyDll to keep tests quick.</summary>
    internal static Env NewEnv()
    {
        var s = FixtureOrSkip();
        var root = GameCopy.CreateMinimal(s, "テスト 테스트");
        var paths = StoresTests.TempPaths();
        var settings = new SettingsStore(paths);
        var c = SettingsStore.Defaults();
        c.GenerateDummyDll = false;
        settings.Save(c);
        var dialogs = new FakeDialogs();
        var vm = new MainViewModel(dialogs, settings, new RecentGamesStore(paths));
        return new Env(vm, dialogs, root, Path.Combine(root, "GameAssembly.dll"),
            Path.Combine(root, "Game_Data", "il2cpp_data", "Metadata", "global-metadata.dat"));
    }

    private static string Output(Env e) => Path.Combine(e.Root, "Il2CppDumper_output");

    [Fact]
    public async Task Open_fixture_writes_outputs_and_browses()
    {
        var e = NewEnv();
        var before = (Sha256(e.Binary), Sha256(e.Metadata));
        await e.Vm.OpenAsync(e.Root);
        Assert.Equal(Screen.Browsing, e.Vm.Screen);
        Assert.True(File.Exists(Path.Combine(Output(e), "dump.cs")));
        Assert.Equal(Output(e) + Path.DirectorySeparatorChar, e.Vm.OutputDir);
        Assert.Equal(before, (Sha256(e.Binary), Sha256(e.Metadata)));
        Assert.Single(e.Vm.RecentGames);
        Assert.NotNull(await e.Vm.Session!.Xrefs);
        Assert.Empty(e.Dialogs.Asked);
        Assert.Null(e.Vm.Notice);
        // The GUI builds the model before writing; the files must still match the CLI baselines byte for byte.
        var baseline = Baseline(FixtureOrSkip());
        foreach (var file in new[] { "dump.cs", "script.json", "il2cpp.h", "stringliteral.json" })
        {
            Assert.Equal(baseline[file], Sha256(Path.Combine(Output(e), file)));
        }
    }

    [Fact]
    public async Task Reopen_does_not_write_outputs()
    {
        var e = NewEnv();
        await e.Vm.OpenAsync(e.Root);
        Directory.Delete(Output(e), true);
        await e.Vm.OpenRecentAsync(e.Vm.RecentGames[0]);
        Assert.Equal(Screen.Browsing, e.Vm.Screen);
        Assert.False(Directory.Exists(Output(e)));
    }

    [Fact]
    public async Task Reopen_changed_game_asks_to_redump()
    {
        var e = NewEnv();
        await e.Vm.OpenAsync(e.Root);
        File.SetLastWriteTimeUtc(e.Metadata, DateTime.UtcNow.AddDays(-3));
        e.Dialogs.Confirms.Enqueue(false);
        await e.Vm.OpenRecentAsync(e.Vm.RecentGames[0]);
        Assert.Contains("Confirm: 게임 파일이 바뀌었습니다. 다시 덤프할까요?", e.Dialogs.Asked);
        Assert.Equal(Screen.Browsing, e.Vm.Screen);
    }

    [Fact]
    public async Task Recent_missing_game_is_removed_with_notice()
    {
        var e = NewEnv();
        await e.Vm.OpenAsync(e.Root);
        await e.Vm.Session!.Xrefs;
        Directory.Delete(e.Root, true);
        await e.Vm.OpenRecentAsync(e.Vm.RecentGames[0]);
        Assert.Contains("찾을 수 없습니다", e.Vm.Notice);
        Assert.Empty(e.Vm.RecentGames);
    }

    [Fact]
    public async Task Unwritable_output_keeps_browsing_and_offers_other_folder()
    {
        var e = NewEnv();
        File.WriteAllText(Output(e), "a file where the output folder should be");
        var other = TempDir.Create("other");
        e.Dialogs.Folders.Enqueue(other);
        await e.Vm.OpenAsync(e.Root);
        Assert.Equal(Screen.Browsing, e.Vm.Screen);
        Assert.StartsWith("결과 폴더에 쓸 수 없습니다", e.Vm.Notice);
        Assert.Contains("PickFolder: 결과를 저장할 폴더 선택", e.Dialogs.Asked);
        Assert.True(File.Exists(Path.Combine(other, "Il2CppDumper_output", "dump.cs")));
    }

    [Fact]
    public async Task Other_folder_with_existing_results_asks_before_overwrite()
    {
        var e = NewEnv();
        File.WriteAllText(Output(e), "a file where the output folder should be");
        var other = TempDir.Create("other");
        Directory.CreateDirectory(Path.Combine(other, "Il2CppDumper_output"));
        File.WriteAllText(Path.Combine(other, "Il2CppDumper_output", "dump.cs"), "game A");
        e.Dialogs.Folders.Enqueue(other);
        e.Dialogs.Confirms.Enqueue(false);
        await e.Vm.OpenAsync(e.Root);
        Assert.Contains("Confirm: 결과 폴더의 기존 파일을 덮어씁니다. 계속할까요?", e.Dialogs.Asked);
        Assert.Equal("game A", File.ReadAllText(Path.Combine(other, "Il2CppDumper_output", "dump.cs")));
        Assert.Equal(Screen.Browsing, e.Vm.Screen);
    }

    [Fact]
    public async Task Build_failure_shows_error_and_returns_to_start()
    {
        var e = NewEnv();
        e.Vm.BuildModel = (_, _) => throw new InvalidOperationException("boom");
        await e.Vm.OpenAsync(e.Root);
        var error = Assert.Single(e.Dialogs.Errors);
        Assert.Contains("게임을 읽지 못했습니다", error);
        Assert.Contains("boom", error);
        Assert.Equal(Screen.Start, e.Vm.Screen);
        Assert.False(e.Vm.IsBusy);
    }

    [Fact]
    public async Task Write_failure_keeps_browsing_with_notice()
    {
        var e = NewEnv();
        e.Vm.Writer = (_, _, _, _) => throw new InvalidOperationException("cecil boom");
        await e.Vm.OpenAsync(e.Root);
        Assert.Equal(Screen.Browsing, e.Vm.Screen);
        Assert.StartsWith("결과 파일을 만들지 못했습니다", e.Vm.Notice);
        Assert.Contains("cecil boom", e.Vm.Notice);
        Assert.False(e.Vm.IsBusy);
    }

    [Fact]
    public async Task Missing_binary_offers_manual_pick()
    {
        var e = NewEnv();
        var moved = Path.Combine(TempDir.Create("moved"), "GameAssembly.dll");
        File.Move(e.Binary, moved);
        e.Dialogs.Files.Enqueue((moved, e.Metadata));
        await e.Vm.OpenAsync(e.Root);
        Assert.Contains(e.Dialogs.Errors, m => m.StartsWith("GameAssembly.dll을 찾지 못했습니다", StringComparison.Ordinal));
        Assert.Equal(Screen.Browsing, e.Vm.Screen);
    }

    [Fact]
    public async Task Encrypted_metadata_gets_korean_guidance()
    {
        var e = NewEnv();
        File.WriteAllBytes(e.Metadata, Enumerable.Range(0, 4096).Select(i => (byte)(i * 37 + 11)).ToArray());
        await e.Vm.OpenAsync(e.Root);
        var error = Assert.Single(e.Dialogs.Errors);
        Assert.Contains("암호화", error);
        Assert.Contains("not valid metadata file", error);
        Assert.Equal(Screen.Start, e.Vm.Screen);
    }

    [Fact]
    public async Task Unsupported_metadata_shows_error_and_stays_on_start()
    {
        var e = NewEnv();
        File.Copy(FakeMetadata(109), e.Metadata, overwrite: true);
        await e.Vm.OpenAsync(e.Root);
        var error = Assert.Single(e.Dialogs.Errors);
        Assert.Contains("게임을 읽지 못했습니다", error);
        Assert.Contains("아직 지원하지 않습니다", error);
        Assert.Contains("not supported yet", error);
        Assert.Equal(Screen.Start, e.Vm.Screen);
        Assert.Null(e.Vm.Session);
    }

    [Fact]
    public async Task Missing_metadata_offers_manual_pick()
    {
        var e = NewEnv();
        var moved = Path.Combine(TempDir.Create("moved"), "global-metadata.dat");
        File.Move(e.Metadata, moved);
        e.Dialogs.Files.Enqueue((e.Binary, moved));
        await e.Vm.OpenAsync(e.Root);
        Assert.Contains(e.Dialogs.Errors, m => m.StartsWith("global-metadata.dat을 찾지 못했습니다", StringComparison.Ordinal));
        Assert.Equal(Screen.Browsing, e.Vm.Screen);
    }

    [Fact]
    public async Task Existing_output_asks_before_overwrite()
    {
        var e = NewEnv();
        Directory.CreateDirectory(Output(e));
        File.WriteAllText(Path.Combine(Output(e), "dump.cs"), "keep me");
        e.Dialogs.Confirms.Enqueue(false);
        await e.Vm.OpenAsync(e.Root);
        Assert.Contains("Confirm: 결과 폴더의 기존 파일을 덮어씁니다. 계속할까요?", e.Dialogs.Asked);
        Assert.Equal("keep me", File.ReadAllText(Path.Combine(Output(e), "dump.cs")));
        Assert.Equal("결과 파일은 새로 만들지 않았습니다.", e.Vm.Notice);
        Assert.Equal(Screen.Browsing, e.Vm.Screen);
    }

    [Fact]
    public async Task Redump_overwrites_after_confirm()
    {
        var e = NewEnv();
        await e.Vm.OpenAsync(e.Root);
        File.WriteAllText(Path.Combine(Output(e), "dump.cs"), "old");
        e.Dialogs.Confirms.Enqueue(true);
        await e.Vm.RedumpAsync();
        Assert.NotEqual("old", File.ReadAllText(Path.Combine(Output(e), "dump.cs")));
    }

    [Fact]
    public async Task Stages_are_reported_in_order()
    {
        var e = NewEnv();
        var stages = new List<DumpStage>();
        e.Vm.PropertyChanged += (_, a) =>
        {
            if (a.PropertyName == nameof(MainViewModel.Stage) && e.Vm.Stage is { } s)
            {
                lock (stages) { stages.Add(s); }
            }
        };
        await e.Vm.OpenAsync(e.Root);
        var order = new[] { DumpStage.Metadata, DumpStage.Binary, DumpStage.Searching, DumpStage.Dumping };
        Assert.Equal(order, stages.Where(order.Contains).Distinct().ToArray());
    }

    [Fact]
    public async Task SaveLog_writes_log_text()
    {
        var e = NewEnv();
        await e.Vm.OpenAsync(e.Root);
        var path = Path.Combine(TempDir.Create("log"), "log.txt");
        e.Vm.SaveLog(path);
        Assert.Contains("Initializing metadata...", File.ReadAllText(path));
    }

    [Fact]
    public void GuiPrompts_parse_hex_and_treat_cancel_as_no_answer()
    {
        var d = new FakeDialogs();
        var p = new GuiPrompts(d);
        d.Texts.Enqueue("1A2B");
        Assert.Equal(0x1A2Bul, p.AskDumpAddress());
        d.Texts.Enqueue(null);
        Assert.Null(p.AskDumpAddress());
        d.Texts.Enqueue("not hex");
        Assert.Null(p.AskDumpAddress());
        d.Texts.Enqueue("10");
        d.Texts.Enqueue("20");
        Assert.Equal((0x10ul, 0x20ul), p.AskRegistrations());
        d.Choices.Enqueue(1);
        Assert.Equal(1, p.AskFatIndex(["64bit", "32bit"]));
    }

    [Fact]
    public async Task Save_editing_is_off_for_other_games()
    {
        var e = NewEnv();
        await e.Vm.OpenAsync(e.Root);
        Assert.Equal(Screen.Browsing, e.Vm.Screen);
        Assert.False(e.Vm.CanEditSaves);
        Assert.Equal(Il2CppDumper.Saves.SaveFormat.NoProfile, e.Vm.SaveSupportReason); // no game-profile.json in the game folder
        Assert.Null(e.Vm.SaveSchemas);
    }

    [Fact]
    public void Unexpected_save_schema_failure_only_turns_save_editing_off()
    {
        var (schemas, reason) = MainViewModel.SaveSupport(Il2CppDumper.Tests.Browse.GameModelTests.Fixture(), null!, Il2CppDumper.Tests.Saves.TestProfile.Profile.Saves,
            check: (_, _, _) => null, build: (_, _) => throw new NullReferenceException("boom"));
        Assert.Null(schemas);
        Assert.StartsWith("세이브 형식을 읽지 못했습니다", reason);
    }
}
