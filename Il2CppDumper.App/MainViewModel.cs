using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using Il2CppDumper.Browse;
using Il2CppDumper.Code;
using Il2CppDumper.Game;
using Il2CppDumper.Live;
using Il2CppDumper.Saves;

namespace Il2CppDumper.App;

public enum Screen { Start, Loading, Browsing }

/// <summary>Opening, dumping and reopening games. The engine runs on a worker thread with its console output captured.</summary>
public partial class MainViewModel : ObservableObject
{
    public const string ChangedQuestion = "게임 파일이 바뀌었습니다. 다시 덤프할까요?";
    public const string OverwriteQuestion = "결과 폴더의 기존 파일을 덮어씁니다. 계속할까요?";
    public const string NotWrittenNotice = "결과 파일은 새로 만들지 않았습니다.";

    private readonly IAppDialogs dialogs;
    private readonly SettingsStore settings;
    private readonly RecentGamesStore recent;
    private LogCapture log = new();

    public MainViewModel(IAppDialogs dialogs, SettingsStore settings, RecentGamesStore recent)
    {
        this.dialogs = dialogs;
        this.settings = settings;
        this.recent = recent;
        RecentGames = recent.Load();
    }

    [ObservableProperty]
    public partial Screen Screen { get; set; } = Screen.Start;

    [ObservableProperty]
    public partial string? Notice { get; set; }

    [ObservableProperty]
    public partial DumpStage? Stage { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial GameSession? Session { get; set; }

    [ObservableProperty]
    public partial string? OutputDir { get; set; }

    /// <summary>Browser for the open game (recreated when another game is opened).</summary>
    [ObservableProperty]
    public partial BrowserViewModel? Browser { get; set; }

    /// <summary>Save schemas by root type when this game's save format is supported, else null.</summary>
    public IReadOnlyDictionary<string, SaveSchema>? SaveSchemas { get; private set; }

    /// <summary>The opened game's profile (save files, progress data), or null when it has none.</summary>
    public GameProfile? Profile { get; private set; }

    /// <summary>Why save editing is off (Korean), or null when it is available.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditSaves))]
    public partial string? SaveSupportReason { get; private set; }

    public bool CanEditSaves => Session != null && SaveSchemas != null && SaveSupportReason == null;

    /// <summary>The editor for the opened game's saves, or null when they are not supported.</summary>
    /// <summary>Why live editing is off (Korean), or null when it is available.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditLive))]
    public partial string? LiveSupportReason { get; private set; }

    public bool CanEditLive => Session?.BinaryHeader != null && LiveSupportReason == null;

    /// <summary>Null when the opened game's runtime layout is supported by the live editor.</summary>
    public static string? LiveSupport(GameModel model, GameLocation loc) => RuntimeLayout.Unsupported(model, loc);

    /// <param name="windowDialogs">Dialogs owned by the editor window (the main window's when null).</param>
    public LiveEditorViewModel? CreateLiveEditor(IAppDialogs? windowDialogs = null)
        => CanEditLive ? new LiveEditorViewModel(Session!.Location, Session.Model, PeIdentity.Of(Session.BinaryHeader), SaveSchemas, windowDialogs ?? dialogs, progress: Profile?.Progress) : null;

    private static byte[] ReadHeader(string path)
    {
        using var f = File.OpenRead(path);
        var header = new byte[Math.Min(4096, f.Length)];
        f.ReadExactly(header);
        return header;
    }

    /// <param name="windowDialogs">Dialogs owned by the editor window (the main window's when null).</param>
    public SaveEditorViewModel? CreateSaveEditor(IAppDialogs? windowDialogs = null)
        => CanEditSaves ? new SaveEditorViewModel(Session!.Location, Profile!.Saves!, SaveSchemas!, windowDialogs ?? dialogs) : null;

    /// <param name="check">Test seam for <see cref="SaveFormat.Check"/>.</param>
    /// <param name="build">Test seam for <see cref="SaveSchemaBuilder.Build"/>.</param>
    /// <param name="profileError">Why the game's profile could not be read, if it could not.</param>
    internal static (IReadOnlyDictionary<string, SaveSchema>? Schemas, string? Reason) SaveSupport(GameModel model, GameLocation loc,
        SaveProfile? profile, string? profileError = null,
        Func<GameModel, GameLocation, SaveProfile?, string?>? check = null, Func<GameModel, string, SaveSchema>? build = null)
    {
        check ??= SaveFormat.Check;
        build ??= SaveSchemaBuilder.Build;
        if ((profileError ?? check(model, loc, profile)) is { } reason)
        {
            return (null, reason);
        }
        try
        {
            var schemas = profile!.Files.Select(f => f.RootType).Distinct().ToDictionary(r => r, r => build(model, r));
            return (schemas, null);
        }
        catch (Exception e)
        {
            // Save editing is optional: whatever goes wrong here only turns it off, the game still opens.
            Console.Error.WriteLine(e);
            return (null, $"세이브 형식을 읽지 못했습니다: {e.Message}");
        }
    }

    partial void OnSessionChanged(GameSession? value) => Browser = value == null ? null : new BrowserViewModel(value, dialogs, () =>
    {
        // Applying edits changes the game files on purpose: record the new stamps so reopening does not ask to redump.
        recent.Touch(value.Location);
        RecentGames = recent.Load();
    });

    [ObservableProperty]
    public partial IReadOnlyList<RecentGame> RecentGames { get; set; }

    /// <summary>"name · Unity version · v108" for the window title bar.</summary>
    [ObservableProperty]
    public partial string? Title { get; set; }

    public string LogText => log.Text;

    /// <summary>Test seam: builds the browse model after loading.</summary>
    internal Func<LoadedGame, StructOutput, GameModel> BuildModel { get; set; } = GameModelBuilder.Build;

    /// <summary>Test seam: writes the output files.</summary>
    internal Action<LoadedGame, string, Config, StructOutput> Writer { get; set; } = (g, dir, c, s) => DumpPipeline.WriteOutputs(g, dir, c, s);

    public SettingsStore Settings => settings;

    /// <summary>First open: locate, load, build, write outputs next to the game, then browse.</summary>
    public async Task OpenAsync(string path)
    {
        var loc = GameLocator.Locate(path);
        if (loc.Error is LocateError.NoMetadata or LocateError.NoBinary)
        {
            dialogs.ShowError(loc.Message!);
            var picked = dialogs.PickFilesManually();
            if (picked == null)
            {
                return;
            }
            loc = loc with { BinaryPath = picked.Value.Binary, MetadataPath = picked.Value.Metadata, Error = LocateError.None };
        }
        else if (loc.Error != LocateError.None)
        {
            dialogs.ShowError(loc.Message!);
            return;
        }
        await OpenCoreAsync(loc, writeOutputs: true);
    }

    /// <summary>Reopen from the recent list: no outputs are written unless the game changed and the user wants a new dump.</summary>
    public async Task OpenRecentAsync(RecentGame r)
    {
        var state = RecentGamesStore.Check(r);
        if (state == RecentState.Missing)
        {
            recent.Remove(r.Root);
            RecentGames = recent.Load();
            Notice = $"최근 게임을 찾을 수 없습니다: {r.Root}";
            return;
        }
        var located = GameLocator.Locate(r.Root);
        var loc = located.Error == LocateError.None && located.BinaryPath == r.BinaryPath && located.MetadataPath == r.MetadataPath
            ? located
            : new GameLocation(r.Root, r.BinaryPath, r.MetadataPath, r.Name, null, LocateError.None);
        var write = state == RecentState.Changed && dialogs.Confirm(ChangedQuestion);
        await OpenCoreAsync(loc, write);
    }

    /// <summary>Write the result files again for the open game.</summary>
    public async Task RedumpAsync()
    {
        if (Session == null || IsBusy)
        {
            return;
        }
        IsBusy = true;
        try
        {
            Notice = null;
            await WriteOutputsAsync(Session.Model, OutputDir ?? OutputLocation.DefaultFor(Session.Location.BinaryPath!));
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void SaveLog(string path) => File.WriteAllText(path, LogText, new UTF8Encoding(false));

    private async Task OpenCoreAsync(GameLocation loc, bool writeOutputs)
    {
        if (IsBusy)
        {
            return;
        }
        IsBusy = true;
        var previous = Screen;
        Screen = Screen.Loading;
        Notice = null;
        Stage = null;
        log = new LogCapture();
        log.Line += _ => OnPropertyChanged(nameof(LogText));
        log.Stage += s => Stage = s;
        try
        {
            var config = settings.Load();
            var built = await Task.Run<(GameModel? Model, string? Error, IReadOnlyDictionary<string, SaveSchema>? Saves, string? SaveReason, byte[]? Header, GameProfile? Profile)>(() =>
            {
                using (LogCapture.Redirect(log))
                {
                    var load = DumpPipeline.Load(loc.BinaryPath!, loc.MetadataPath!, config, new GuiPrompts(dialogs));
                    if (load.Error != null)
                    {
                        return (null, load.Error, null, null, null, null);
                    }
                    var symbols = new StructGenerator(load.Game.Executor).Build();
                    var opened = BuildModel(load.Game, symbols);
                    // Save schemas read the engine streams, so they are built here, before anything else uses the game.
                    var (profile, profileError) = GameProfile.Load(loc);
                    var (saves, reason) = SaveSupport(opened, loc, profile?.Saves, profileError);
                    return (opened, null, saves, reason, ReadHeader(loc.BinaryPath!), profile);
                }
            });
            if (built.Model == null)
            {
                dialogs.ShowError(LoadErrorText(built.Error!));
                Screen = previous == Screen.Browsing ? Screen.Browsing : Screen.Start;
                return;
            }
            var model = built.Model;
            recent.Touch(loc);
            RecentGames = recent.Load();

            var symbolMap = SymbolMap.Build(model.Symbols.Script);
            var code = new CodeReader(model.Game, symbolMap);
            var search = SearchIndex.Build(model);
            var methods = MethodLookup.Build(model);
            var xrefs = code.IsSupported
                ? Task.Run(() => XrefIndex.Build(code, symbolMap.MethodStarts, null, CancellationToken.None))
                : Task.FromResult<XrefIndex>(null!);
            Session = new GameSession(loc, model, search, code, symbolMap, methods, xrefs) { Config = config, BinaryHeader = built.Header };
            LiveSupportReason = LiveSupport(model, loc);
            OnPropertyChanged(nameof(CanEditLive)); // the reason may stay null while the session (and header) changed
            Profile = built.Profile;
            SaveSchemas = built.Saves;
            SaveSupportReason = built.SaveReason;
            OnPropertyChanged(nameof(CanEditSaves));
            Title = $"{loc.Name}{(loc.UnityVersion != null ? $" · Unity {loc.UnityVersion}" : "")} · v{model.Game.Metadata.Version}";

            var defaultDir = OutputLocation.DefaultFor(loc.BinaryPath!);
            OutputDir = Directory.Exists(defaultDir) ? defaultDir : null;
            if (writeOutputs)
            {
                await WriteOutputsAsync(model, defaultDir); // never throws: failures become a notice
            }
            Stage = DumpStage.Done;
            Screen = Screen.Browsing;
        }
        catch (Exception ex)
        {
            // Anything unexpected while loading must not leave the loading screen up.
            Console.Error.WriteLine(ex);
            dialogs.ShowError(LoadErrorText(ex.Message));
            Screen = previous == Screen.Browsing && Session != null ? Screen.Browsing : Screen.Start;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>The engine's (English) error with a Korean explanation of what it means and what to do.</summary>
    internal static string LoadErrorText(string engineError)
    {
        var e = engineError ?? "";
        string reason;
        if (e.Contains("not supported yet", StringComparison.OrdinalIgnoreCase) || e.Contains("not a supported version", StringComparison.OrdinalIgnoreCase))
        {
            reason = "이 게임의 메타데이터 버전은 아직 지원하지 않습니다.";
        }
        else if (e.Contains("not valid metadata file", StringComparison.OrdinalIgnoreCase))
        {
            reason = "global-metadata.dat이 암호화되었거나 변조된 것 같습니다. 이 도구는 암호화된 메타데이터를 풀지 않습니다.";
        }
        else if (e.Contains("auto mode", StringComparison.OrdinalIgnoreCase) || e.Contains("error occurred while processing", StringComparison.OrdinalIgnoreCase))
        {
            reason = "GameAssembly.dll에서 필요한 정보를 찾지 못했습니다. 실행 파일이 보호(패킹)되어 있을 수 있습니다.";
        }
        else if (e.Contains("il2cpp file not supported", StringComparison.OrdinalIgnoreCase))
        {
            reason = "GameAssembly.dll 형식을 인식하지 못했습니다. 올바른 파일을 골랐는지 확인하세요.";
        }
        else
        {
            reason = "예상하지 못한 오류가 발생했습니다.";
        }
        return $"게임을 읽지 못했습니다.\n{reason}\n\n엔진 메시지: {e}\n로그를 저장해 개발자에게 보낼 수 있습니다.";
    }

    /// <summary>
    /// Writes all outputs to <paramref name="dir"/>. Asks before overwriting existing files. Never throws: when the folder cannot
    /// be written the user may pick another folder (results go to its Il2CppDumper_output), other failures become a notice,
    /// and browsing goes on either way.
    /// </summary>
    private async Task WriteOutputsAsync(GameModel model, string dir, bool allowOtherFolder = true)
    {
        try
        {
            if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any() && !dialogs.Confirm(OverwriteQuestion))
            {
                Notice = NotWrittenNotice;
                return;
            }
            await WriteToAsync(model, dir);
            OutputDir = dir;
        }
        catch (Exception ex) when (allowOtherFolder && ex is IOException or UnauthorizedAccessException)
        {
            var reason = $"결과 폴더에 쓸 수 없습니다: {ex.Message}";
            Notice = reason;
            var other = dialogs.PickFolder("결과를 저장할 폴더 선택");
            if (other == null)
            {
                return;
            }
            var otherDir = Path.Combine(Path.GetFullPath(other), OutputLocation.FolderName) + Path.DirectorySeparatorChar;
            Notice = null;
            await WriteOutputsAsync(model, otherDir, allowOtherFolder: false);
            Notice = OutputDir == otherDir && Notice == null
                ? $"{reason}\n대신 {otherDir}에 저장했습니다."
                : $"{reason}\n{Notice}";
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            Notice = $"결과 파일을 만들지 못했습니다: {ex.Message}\n탐색은 계속할 수 있습니다. 로그를 저장해 개발자에게 보낼 수 있습니다.";
        }
    }

    private Task WriteToAsync(GameModel model, string dir)
    {
        var config = settings.Load();
        return Task.Run(() =>
        {
            using (LogCapture.Redirect(log))
            {
                Directory.CreateDirectory(dir);
                Writer(model.Game, dir, config, model.Symbols);
            }
        });
    }
}
