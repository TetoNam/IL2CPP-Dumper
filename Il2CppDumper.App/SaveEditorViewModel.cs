using System.Globalization;
using System.Security.Cryptography;
using CommunityToolkit.Mvvm.ComponentModel;
using Il2CppDumper.Game;
using Il2CppDumper.Saves;

namespace Il2CppDumper.App;

public sealed record SaveFileRow(SaveFileSpec Spec, bool Exists)
{
    public string Text => Exists ? Spec.FileName : $"{Spec.FileName} (없음)";
}

/// <summary>The save editor window: pick a save file, see every field with its name and type, edit, save with backup, restore.</summary>
public partial class SaveEditorViewModel : ObservableObject
{
    public const string MissingFile = "이 파일은 아직 없습니다(게임에서 이 슬롯에 저장하면 생깁니다)";
    public const string DiscardQuestion = "저장하지 않은 변경을 버릴까요?";
    public const string CloseQuestion = "저장하지 않은 변경을 버리고 닫을까요?";

    private readonly GameLocation game;
    private readonly IReadOnlyDictionary<string, SaveSchema> schemas;
    private readonly IAppDialogs dialogs;
    private readonly SaveSummaryKeys? summary;
    private readonly HashSet<SaveItemViewModel> errors = [];
    private List<SaveItemViewModel> all = [];
    private string? hash;

    /// <param name="saves">The save section of the game's profile (files, summary fields).</param>
    public SaveEditorViewModel(GameLocation game, SaveProfile saves, IReadOnlyDictionary<string, SaveSchema> schemas, IAppDialogs dialogs)
    {
        this.game = game;
        this.schemas = schemas;
        this.dialogs = dialogs;
        summary = saves.Summary;
        Files = saves.Files.Select(s => new SaveFileRow(s, File.Exists(PathOf(s)))).ToList();
    }

    public IReadOnlyList<SaveFileRow> Files { get; }

    internal SaveDocument? Document { get; private set; }

    [ObservableProperty]
    public partial SaveFileRow? Selected { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<SaveItemViewModel> Items { get; private set; } = [];

    /// <summary>The visible rows: filtered fields, each followed by its expanded children.</summary>
    public System.Collections.ObjectModel.ObservableCollection<SaveItemViewModel> Rows { get; } = [];

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    [ObservableProperty]
    public partial string? Warning { get; private set; }

    [ObservableProperty]
    public partial string? Summary { get; private set; }

    [ObservableProperty]
    public partial string? Status { get; private set; }

    [ObservableProperty]
    public partial byte[]? Thumbnail { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    public partial int ChangedCount { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave), nameof(IsIdle))]
    public partial bool IsBusy { get; private set; }

    public bool IsIdle => !IsBusy;

    /// <summary>Something changed, nothing is refused, and no save or restore is running.</summary>
    public bool CanSave => Document != null && ChangedCount > 0 && errors.Count == 0 && !IsBusy;

    public string BackupFolder => SaveStore.BackupDir(game);

    // ---------------------------------------------------------------- open

    public async Task OpenAsync(SaveFileRow row)
    {
        if (IsBusy)
        {
            return;
        }
        if (row != Selected && (Document?.ChangedCount ?? 0) > 0 && !dialogs.Confirm(DiscardQuestion))
        {
            OnPropertyChanged(nameof(Selected)); // put the picker back
            return;
        }
        IsBusy = true;
        try
        {
            await LoadAsync(row);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadAsync(SaveFileRow row)
    {
        Selected = row;
        Document = null;
        hash = null;
        Warning = null;
        Summary = null;
        Thumbnail = null;
        Status = null;
        errors.Clear();
        var path = PathOf(row.Spec);
        if (!File.Exists(path))
        {
            Warning = MissingFile;
            Show();
            return;
        }
        try
        {
            var (document, fileHash, mismatch) = await Task.Run(() =>
            {
                var bytes = File.ReadAllBytes(path);
                var decoded = SaveCodec.Decode(bytes, row.Spec.Key);
                var schema = schemas.TryGetValue(row.Spec.RootType, out var s) ? s : throw new SaveFormatException(SaveFormat.NotSupported);
                return (SaveDocument.Load(decoded.MsgPack, schema), Hash(bytes), decoded.ChecksumMismatch);
            });
            Document = document;
            hash = fileHash;
            Warning = mismatch ? SaveCodec.ChecksumWarning : null;
        }
        catch (Exception e) when (e is SaveFormatException or IOException or UnauthorizedAccessException)
        {
            Warning = e.Message;
        }
        Show();
    }

    // ---------------------------------------------------------------- save, restore, discard

    public async Task SaveAsync()
    {
        if (!CanSave || Selected is not { } row)
        {
            return;
        }
        IsBusy = true;
        try
        {
            var bytes = Document!.Encode();
            var expected = hash!;
            var result = await Task.Run(() => SaveStore.Save(game, row.Spec, expected, bytes));
            if (result.Error != null)
            {
                dialogs.ShowError(result.Error);
                return;
            }
            hash = result.NewHash;
            Document = SaveDocument.Load(bytes, schemas[row.Spec.RootType]);
            errors.Clear();
            Warning = null; // the checksum is written correctly now
            Show();
            Status = $"저장했습니다. 원래 파일은 {BackupFolder}에 백업했습니다.";
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            dialogs.ShowError($"저장하지 못했습니다: {e.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task RestoreAsync()
    {
        if (IsBusy || Selected is not { } row)
        {
            return;
        }
        var backups = SaveStore.Backups(game, row.Spec.FileName);
        if (backups.Count == 0)
        {
            dialogs.ShowError("이 파일의 백업이 없습니다. 이 프로그램으로 저장한 적이 없습니다.");
            return;
        }
        var choice = dialogs.Choose("백업에서 되돌리기", backups.Select(b => b.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).ToList());
        if (choice is not { } index || ((Document?.ChangedCount ?? 0) > 0 && !dialogs.Confirm(DiscardQuestion)))
        {
            return;
        }
        IsBusy = true;
        try
        {
            var result = await Task.Run(() => SaveStore.Restore(game, row.Spec, backups[index]));
            if (result.Error != null)
            {
                dialogs.ShowError(result.Error);
                return;
            }
            await LoadAsync(row);
            Status = "백업으로 되돌렸습니다. 되돌리기 직전 파일도 백업해 두었습니다.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void Discard()
    {
        if (IsBusy || Document == null)
        {
            return;
        }
        Document.Discard();
        errors.Clear();
        Show();
    }

    public bool ConfirmClose() => (Document?.ChangedCount ?? 0) == 0 || dialogs.Confirm(CloseQuestion);

    // ---------------------------------------------------------------- rows

    /// <param name="blocksSaving">False for refusals that changed nothing (a refused add): shown, but saving stays possible.</param>
    internal void OnEdited(SaveItemViewModel item, bool blocksSaving = true)
    {
        if (item.Error != null && blocksSaving)
        {
            errors.Add(item);
        }
        else
        {
            errors.Remove(item);
        }
        for (var x = item; x != null; x = x.Parent)
        {
            x.NotifyChanged();
        }
        ChangedCount = Document?.ChangedCount ?? 0;
        OnPropertyChanged(nameof(CanSave));
    }

    /// <summary>A row view model that is being dropped (collapsed or rebuilt): its refusal no longer blocks saving.</summary>
    internal void Forget(SaveItemViewModel item)
    {
        errors.Remove(item);
        foreach (var child in item.Children)
        {
            Forget(child);
        }
        OnPropertyChanged(nameof(CanSave));
    }

    /// <summary>Replaces the rows under <paramref name="item"/> with its current (expanded) children, in place, so the
    /// list keeps its scroll position.</summary>
    internal void UpdateRows(SaveItemViewModel item)
    {
        var at = Rows.IndexOf(item);
        if (at < 0)
        {
            return; // filtered out
        }
        while (at + 1 < Rows.Count && Rows[at + 1].Depth > item.Depth)
        {
            Rows.RemoveAt(at + 1);
        }
        var insert = at + 1;
        foreach (var row in Flatten(item.Children))
        {
            Rows.Insert(insert++, row);
        }
    }

    private void RebuildRows()
    {
        Rows.Clear();
        foreach (var row in Flatten(Items))
        {
            Rows.Add(row);
        }
    }

    private static IEnumerable<SaveItemViewModel> Flatten(IEnumerable<SaveItemViewModel> items)
    {
        foreach (var x in items)
        {
            yield return x;
            foreach (var child in Flatten(x.Children))
            {
                yield return child;
            }
        }
    }

    partial void OnFilterChanged(string value) => ApplyFilter();

    private void Show()
    {
        all = Document?.Items.Select(i => new SaveItemViewModel(this, i, 0, null)).ToList() ?? [];
        ChangedCount = Document?.ChangedCount ?? 0;
        Summary = Document == null || summary == null ? null : SummaryOf(Document, summary);
        Thumbnail = Document != null && summary?.Thumbnail is { } thumb
            && Document.Items.FirstOrDefault(i => i.Key == thumb && i.Node?.Kind == MsgKind.Bin) is { } t ? t.Node.Bin : null;
        ApplyFilter();
        OnPropertyChanged(nameof(CanSave));
    }

    private void ApplyFilter()
    {
        var f = Filter.Trim();
        Items = f.Length == 0 ? all : all.Where(i => i.Label.Contains(f, StringComparison.OrdinalIgnoreCase) || i.ValueText.Contains(f, StringComparison.OrdinalIgnoreCase)).ToList();
        RebuildRows();
    }

    /// <summary>"저장 시각 … · N일차 · 저장 N회" from the fields the profile names.</summary>
    private static string? SummaryOf(SaveDocument d, SaveSummaryKeys keys)
    {
        var parts = new List<string>();
        SaveItem? Field(int? key) => key == null ? null : d.Items.FirstOrDefault(i => i.Key == key && i.ReadOnly == null && i.Node != null);
        // Unix seconds; anything outside what a date can hold (an edited value) is left out of the summary.
        if (Field(keys.SavedAt) is { Node.Kind: MsgKind.Float64 } time && time.Node.Float > 0 && time.Node.Float < 253402300799)
        {
            parts.Add($"저장 시각 {DateTimeOffset.FromUnixTimeSeconds((long)time.Node.Float).ToLocalTime():yyyy-MM-dd HH:mm}");
        }
        if (Field(keys.Day) is { Node.Kind: MsgKind.Int } day)
        {
            parts.Add($"{day.Node.Int}일차");
        }
        if (Field(keys.SaveCount) is { Node.Kind: MsgKind.Int } count)
        {
            parts.Add($"저장 {count.Node.Int}회");
        }
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    private string PathOf(SaveFileSpec spec) => spec.PathIn(game);

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
