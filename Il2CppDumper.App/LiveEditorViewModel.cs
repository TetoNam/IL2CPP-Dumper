using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Il2CppDumper.Browse;
using Il2CppDumper.Game;
using Il2CppDumper.Live;
using Il2CppDumper.Saves;

namespace Il2CppDumper.App;

/// <param name="Address">The object; null for the class's static fields.</param>
public sealed record FoundRow(string Text, ulong? Address);

/// <summary>The live editor window: attach to the running game, open the progress data or objects of a class, edit and freeze values.</summary>
public partial class LiveEditorViewModel : ObservableObject
{
    public const string StaticRow = "[정적 필드]";
    public const string Notice = "메모리 값은 게임을 끄면 사라지고, 게임이 저장할 때 세이브에 들어갑니다.";

    private readonly GameLocation game;
    private readonly GameModel model;
    private readonly PeIdentity analysed;
    private readonly IReadOnlyDictionary<string, SaveSchema>? saveSchemas;
    private readonly ProgressPath? progress;
    private readonly IAppDialogs dialogs;
    private readonly Func<AttachResult> attach;
    private readonly SynchronizationContext? ui = SynchronizationContext.Current;
    private ILiveProcess? process;
    private LiveRuntime? runtime;
    private LiveObjects? objects;
    private FreezeList? freeze;
    private ulong currentClass;
    private CancellationTokenSource? finding;
    private List<LiveValueViewModel> top = [];

    /// <param name="saveSchemas">The game's save schemas (to label progress data with [Key(n)]), or null.</param>
    /// <param name="attach">Test seam; by default <see cref="LiveAttach.Attach"/> for the opened game.</param>
    public LiveEditorViewModel(GameLocation game, GameModel model, PeIdentity analysed, IReadOnlyDictionary<string, SaveSchema>? saveSchemas,
        IAppDialogs dialogs, Func<AttachResult>? attach = null, ProgressPath? progress = null)
    {
        this.progress = progress;
        this.game = game;
        this.model = model;
        this.analysed = analysed;
        this.saveSchemas = saveSchemas;
        this.dialogs = dialogs;
        this.attach = attach ?? (() => LiveAttach.Attach(game, analysed,
            pids => dialogs.Choose("게임이 여러 개 실행 중입니다. 연결할 게임을 고르세요", pids.Select(p => $"PID {p}").ToList()) is { } i ? pids[i] : null));
    }

    [ObservableProperty]
    public partial string? Status { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanShowProgress))]
    public partial bool IsConnected { get; private set; }

    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    public partial double Progress { get; private set; }

    [ObservableProperty]
    public partial string ClassName { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<FoundRow> Objects { get; private set; } = [];

    /// <summary>What the field list shows ("Game.PlayerData @0x…").</summary>
    [ObservableProperty]
    public partial string? Opened { get; private set; }

    public ObservableCollection<LiveValueViewModel> Rows { get; } = [];

    public bool CanShowProgress => progress != null && IsConnected;

    // ---------------------------------------------------------------- connect

    public async Task ConnectAsync()
    {
        Close();
        IsBusy = true;
        try
        {
            var (result, error) = await Task.Run(() =>
            {
                var r = attach();
                if (r.Process == null)
                {
                    return (r, (string?)null);
                }
                try
                {
                    var ga = r.Process.Modules().First(m => m.Name.Equals(LiveAttach.GameAssembly, StringComparison.OrdinalIgnoreCase));
                    runtime = LiveRuntime.Create(r.Process, ga.Base, model, model.Symbols.Script);
                    return (r, null);
                }
                catch (Exception e) when (e is StructureMismatchException or InvalidOperationException)
                {
                    r.Process.Dispose();
                    return (r, e.Message);
                }
            });
            if (result.Process == null || error != null)
            {
                Status = error ?? result.Error ?? "연결을 취소했습니다";
                return;
            }
            process = result.Process;
            objects = new LiveObjects(runtime!);
            freeze = new FreezeList(objects, process);
            freeze.GameExited += () => OnUi(() => Disconnected(GameExitedException.Text));
            freeze.Released += (v, reason) => OnUi(() => Status = $"{v.Field.Name}: {reason}");
            IsConnected = true;
            Status = $"연결됨 (PID {process.Pid})";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void Close()
    {
        finding?.Cancel();
        freeze?.Dispose();
        freeze = null;
        process?.Dispose();
        process = null;
        runtime = null;
        objects = null;
        IsConnected = false;
        // Nothing from a closed connection may be read or written through a new one.
        currentClass = 0;
        top = [];
        Objects = [];
        Rows.Clear();
        Opened = null;
    }

    private void Disconnected(string reason)
    {
        Close();
        Status = reason;
    }

    // ---------------------------------------------------------------- open

    public async Task ShowProgressAsync()
    {
        if (!CanShowProgress || runtime == null || objects == null)
        {
            return;
        }
        var (error, address) = await Task.Run(() => (ProgressData.Find(runtime, objects, progress!, out var a), a));
        if (error != null)
        {
            Status = error;
            return;
        }
        var keys = saveSchemas != null && saveSchemas.TryGetValue(progress!.RootType, out var schema) ? ProgressData.KeysByName(schema) : null;
        await ShowAsync(() => objects.ReadObject(address), $"{progress!.RootType} @0x{address:X}", keys);
    }

    public async Task FindAsync()
    {
        if (runtime == null || objects == null || IsBusy)
        {
            return;
        }
        var rt = runtime;
        var name = ClassName.Trim();
        finding = new CancellationTokenSource();
        IsBusy = true;
        Objects = [];
        try
        {
            // The lookup may scan memory (a class without a TypeInfo slot), so it runs in the background too.
            var (error, cls) = await Task.Run(() => (rt.FindClass(name, out var c), c));
            if (error != null)
            {
                Status = error;
                return;
            }
            currentClass = cls;
            var progress = new Progress<double>(p => Progress = p);
            var found = await InstanceScanner.ScanAsync(runtime, objects, cls, progress, finding.Token);
            Objects = [new FoundRow(StaticRow, null), .. found.Select(f => new FoundRow($"0x{f.Address:X}  {f.Summary}", f.Address))];
            Status = found.Count >= InstanceScanner.MaxResults
                ? $"객체 {found.Count}개 이상 (앞의 {InstanceScanner.MaxResults}개만 표시). 아직 회수되지 않은 객체가 섞일 수 있습니다."
                : $"객체 {found.Count}개. 아직 회수되지 않은 객체가 섞일 수 있습니다.";
        }
        catch (OperationCanceledException)
        {
            Status = "찾기를 취소했습니다";
        }
        catch (GameExitedException e)
        {
            Disconnected(e.Message);
        }
        catch (StructureMismatchException e)
        {
            Status = e.Message;
        }
        finally
        {
            IsBusy = false;
            Progress = 0;
        }
    }

    public void CancelFind() => finding?.Cancel();

    public Task OpenAsync(FoundRow row)
    {
        if (objects == null)
        {
            return Task.CompletedTask;
        }
        var o = objects;
        var mem = process!;
        var cls = currentClass;
        if (cls == 0)
        {
            return Task.CompletedTask;
        }
        return row.Address is { } a
            ? ShowAsync(() => mem.U64(a) == cls ? o.ReadObject(a) : throw new GameExitedOrGoneException(), $"{ClassName.Trim()} @0x{a:X}", null)
            : ShowAsync(() => o.ReadStatics(cls), $"{ClassName.Trim()} (정적 필드)", null);
    }

    public Task OpenReferenceAsync(LiveValueViewModel v)
    {
        if (objects == null || v.Value.Reference is not { } a || a == 0)
        {
            return Task.CompletedTask;
        }
        var o = objects;
        return ShowAsync(() => o.ReadObject(a), $"{v.Value.Text}", null);
    }

    private async Task ShowAsync(Func<IReadOnlyList<LiveValue>> read, string title, IReadOnlyDictionary<string, int>? keys)
    {
        try
        {
            var values = await Task.Run(read);
            top = values.Select(v => new LiveValueViewModel(this, v, 0, null, keys != null && keys.TryGetValue(v.Field.Name, out var k) ? k : null)).ToList();
            Opened = title;
            Rows.Clear();
            foreach (var r in top)
            {
                Rows.Add(r);
            }
        }
        catch (Exception e) when (e is GameExitedOrGoneException or StructureMismatchException)
        {
            Status = e.Message;
            top = [];
            Rows.Clear();
            Opened = null;
        }
    }

    /// <summary>Re-reads every row that is not being edited (called every 2 seconds).</summary>
    public async Task RefreshAsync()
    {
        if (process == null)
        {
            return;
        }
        if (process.HasExited)
        {
            Disconnected(GameExitedException.Text);
            return;
        }
        foreach (var row in Rows.Where(r => !r.IsEditing).ToList())
        {
            row.Refresh();
        }
        await Task.CompletedTask;
    }

    // ---------------------------------------------------------------- for rows

    internal string? Read(LiveValueViewModel row) => objects?.Text(row.Value);

    internal string? Write(LiveValueViewModel row, string text) => objects == null ? GameExitedException.Text : objects.Write(row.Value, text);

    internal string? Clear(LiveValueViewModel row) => objects == null ? GameExitedException.Text : objects.Clear(row.Value);

    internal bool IsFrozen(LiveValueViewModel row) => freeze?.IsFrozen(row.Value) == true;

    internal string? Freeze(LiveValueViewModel row, string text) => freeze == null ? GameExitedException.Text : freeze.Freeze(row.Value, text);

    internal string? Unfreeze(LiveValueViewModel row)
    {
        freeze?.Unfreeze(row.Value);
        return null;
    }

    /// <summary>Replaces the rows under <paramref name="row"/> with its (expanded) children, in place.</summary>
    internal void UpdateRows(LiveValueViewModel row)
    {
        var at = Rows.IndexOf(row);
        if (at < 0)
        {
            return;
        }
        while (at + 1 < Rows.Count && Rows[at + 1].Depth > row.Depth)
        {
            Rows.RemoveAt(at + 1);
        }
        var insert = at + 1;
        foreach (var r in Flatten(row.Children))
        {
            Rows.Insert(insert++, r);
        }
    }

    private static IEnumerable<LiveValueViewModel> Flatten(IEnumerable<LiveValueViewModel> rows)
    {
        foreach (var r in rows)
        {
            yield return r;
            foreach (var c in Flatten(r.Children))
            {
                yield return c;
            }
        }
    }

    private void OnUi(Action action)
    {
        if (ui != null)
        {
            ui.Post(_ => action(), null);
        }
        else
        {
            action();
        }
    }
}
