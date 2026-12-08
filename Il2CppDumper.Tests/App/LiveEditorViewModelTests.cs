using System.Globalization;
using Il2CppDumper.App;
using Il2CppDumper.Game;
using Il2CppDumper.Live;
using Il2CppDumper.Tests.Browse;
using Il2CppDumper.Tests.Live;
using Il2CppDumper.Tests.Mods;

namespace Il2CppDumper.Tests.App;

[Collection(FixtureHoldCollection.Name)]
public class LiveEditorViewModelTests
{
    private static PeIdentity Analysed(GameLocation game)
        => PeIdentity.Of(File.ReadAllBytes(game.BinaryPath).AsSpan(0, 4096));

    private static LiveEditorViewModel Vm(FixtureHold hold, FakeDialogs? dialogs = null, Func<AttachResult>? attach = null)
        => new(hold.Game, GameModelTests.Fixture(), Analysed(hold.Game), null, dialogs ?? new FakeDialogs(), attach);

    private static LiveValueViewModel Row(LiveEditorViewModel vm, string label) => vm.Rows.First(r => r.Label == label);

    [Fact]
    public async Task Connect_find_open_edit()
    {
        using var hold = FixtureHold.Start();
        var vm = Vm(hold);
        await vm.ConnectAsync();
        Assert.True(vm.IsConnected, vm.Status);
        vm.ClassName = "Fixture.HoldItem";
        await vm.FindAsync();
        Assert.Equal(4, vm.Objects.Count);
        Assert.Equal("[정적 필드]", vm.Objects[0].Text);
        await vm.OpenAsync(vm.Objects.First(o => o.Text.Contains("id=101")));
        Assert.Equal("101", Row(vm, "id").ValueText);
        Row(vm, "id").ValueText = "999";
        Assert.Null(Row(vm, "id").Error);
        vm.Close();
        Assert.Equal("999", hold.Stop()["first.id"]);
    }

    [Fact]
    public async Task Freeze_toggle_from_row()
    {
        using var hold = FixtureHold.Start();
        var vm = Vm(hold);
        await vm.ConnectAsync();
        vm.ClassName = "Fixture.HoldRoot";
        await vm.FindAsync();
        await vm.OpenAsync(vm.Objects[0]);
        Thread.Sleep(500);
        await vm.RefreshAsync();
        var before = long.Parse(Row(vm, "ticking").ValueText, CultureInfo.InvariantCulture);
        Row(vm, "ticking").ValueText = "5";
        Row(vm, "ticking").IsFrozen = true;
        Assert.True(Row(vm, "ticking").IsFrozen);
        Thread.Sleep(400);
        await vm.RefreshAsync();
        Assert.True(long.Parse(Row(vm, "ticking").ValueText, CultureInfo.InvariantCulture) < before);
        Row(vm, "ticking").IsFrozen = false;
        vm.Close();
    }

    [Fact]
    public async Task Not_running_shows_status()
    {
        using var hold = FixtureHold.Start();
        var vm = Vm(hold, attach: () => new AttachResult(null, LiveAttach.NotRunning));
        await vm.ConnectAsync();
        Assert.False(vm.IsConnected);
        Assert.Equal("게임이 실행 중이 아닙니다. 게임을 켠 뒤 다시 연결하세요.", vm.Status);
        vm.ClassName = "Fixture.HoldItem";
        await vm.FindAsync(); // not connected: nothing happens, no exception
        Assert.Empty(vm.Objects);
    }

    [Fact]
    public async Task Progress_button_off_for_fixture()
    {
        using var hold = FixtureHold.Start();
        var vm = Vm(hold);
        Assert.False(vm.CanShowProgress);
        await vm.ConnectAsync();
        Assert.False(vm.CanShowProgress);
        vm.Close();
    }

    [Fact]
    public async Task Close_clears_and_open_checks_the_class()
    {
        using var hold = FixtureHold.Start();
        var vm = Vm(hold);
        await vm.ConnectAsync();
        vm.ClassName = "Fixture.HoldItem";
        await vm.FindAsync();
        var item = vm.Objects.First(o => o.Address != null);
        vm.ClassName = "Fixture.HoldRoot";
        await vm.FindAsync();
        await vm.OpenAsync(item); // an object of another class than the one now searched
        Assert.Equal("객체가 사라졌거나 바뀌었습니다. 다시 찾아 주세요", vm.Status);
        Assert.Empty(vm.Rows);
        await vm.OpenAsync(vm.Objects[0]);
        Assert.NotEmpty(vm.Rows);
        vm.Close();
        Assert.Empty(vm.Objects);
        Assert.Empty(vm.Rows);
        Assert.Null(vm.Opened);
    }

    [Fact]
    public void Live_support_follows_the_layout_rule()
    {
        var build = GameLocator.Locate(FixtureProbe.BuildDir());
        var model = GameModelTests.Fixture();
        Assert.Null(MainViewModel.LiveSupport(model, build));
        Assert.Equal("실행 중 편집은 Unity 6000.6 (메타데이터 v108) 64비트 게임만 지원합니다", MainViewModel.LiveSupport(model, build with { UnityVersion = "2022.3.1f1" }));
    }
}

[Collection(ConsoleCollection.Name)]
public class LiveSupportInMainViewModelTests
{
    [Fact]
    public async Task Opened_game_without_unity_version_has_live_editing_off()
    {
        var e = MainViewModelTests.NewEnv(); // a minimal copy: no Unity version file
        await e.Vm.OpenAsync(e.Root);
        Assert.False(e.Vm.CanEditLive);
        Assert.Equal("실행 중 편집은 Unity 6000.6 (메타데이터 v108) 64비트 게임만 지원합니다", e.Vm.LiveSupportReason);
        Assert.NotNull(e.Vm.Session!.BinaryHeader);
    }

    [Fact]
    public async Task Opening_a_supported_game_turns_live_editing_on()
    {
        var e = MainViewModelTests.NewEnv();
        // UnityPlayer.dll carries the Unity version: with the fixture's, the copy is a supported 6000.6 game.
        File.Copy(Path.Combine(FixtureProbe.BuildDir(), "UnityPlayer.dll"), Path.Combine(e.Root, "UnityPlayer.dll"));
        var changed = new List<string?>();
        e.Vm.PropertyChanged += (_, a) => changed.Add(a.PropertyName);
        await e.Vm.OpenAsync(e.Root);
        Assert.True(e.Vm.CanEditLive);
        Assert.Null(e.Vm.LiveSupportReason);
        Assert.Contains(nameof(MainViewModel.CanEditLive), changed); // the window's button learns it turned on
    }
}
