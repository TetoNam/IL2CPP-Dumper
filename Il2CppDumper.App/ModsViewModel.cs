using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Il2CppDumper.Browse;
using Il2CppDumper.Code;
using Il2CppDumper.Game;
using Il2CppDumper.Mods;

namespace Il2CppDumper.App;

/// <param name="Kind">"문자열", "번역" (one row per CSV file) or "코드".</param>
/// <param name="Source">The <see cref="StringEdit"/>, the <see cref="CodePatch"/>, or the CSV file name of a translation group.</param>
public sealed record PatchRow(string Kind, string Text, bool Enabled, object Source);

/// <summary>Adds the patch dialog answers to <see cref="IModPrompts"/>.</summary>
public sealed class AppModPrompts(IAppDialogs dialogs) : IModPrompts
{
    /// <summary>True once the re-backup question was answered yes (the originals changed).</summary>
    public bool Rebackedup { get; private set; }

    public bool ConfirmRebackup(string message) => Rebackedup = dialogs.Confirm(message);
}

/// <summary>The "수정" tab: the edit list, adding string/code edits, translation CSV, apply and revert.</summary>
public partial class ModsViewModel : ObservableObject
{
    public const string ManualSource = "직접";
    public const string InlineWarning = "이 메서드가 다른 메서드 안으로 인라인된 곳에는 적용되지 않을 수 있습니다.";

    private readonly GameSession session;
    private readonly IAppDialogs dialogs;
    private readonly Action onApplied;
    private readonly ModPaths paths;
    private PatchSet set = new();
    private IReadOnlyList<string> originalStrings = [];
    private CodePatcher? patcher;
    private byte[]? patcherImage;
    private int revision;

    /// <summary>Reading the edit list and the original files runs in the background, so a problem there never blocks
    /// opening the game; it disables editing with the reason instead.</summary>
    public ModsViewModel(GameSession session, IAppDialogs dialogs, Action onApplied)
    {
        this.session = session;
        this.dialogs = dialogs;
        this.onApplied = onApplied;
        paths = new ModPaths(session.Location.Root);
        Ready = PrepareAsync();
    }

    /// <summary>Completes (never faults) once the tab is ready.</summary>
    public Task Ready { get; private set; }

    internal CodePatcher? Patcher => patcher;

    /// <summary>Test seam for <see cref="PatchApplier.Apply"/>.</summary>
    internal Func<GameLocation, PatchSet, IModPrompts, Func<string, string, CodePatcher>?, ApplyReport> Applier { get; set; }
        = (g, s, p, c) => PatchApplier.Apply(g, s, p, c);

    [ObservableProperty]
    public partial bool CanEditStrings { get; private set; }

    [ObservableProperty]
    public partial bool CanEditCode { get; private set; }

    [ObservableProperty]
    public partial string? DisabledReason { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsReady { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<PatchRow> Rows { get; set; } = [];

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    [ObservableProperty]
    public partial string? Notice { get; set; }

    [ObservableProperty]
    public partial bool HasUnapplied { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsBusy { get; set; }

    /// <summary>Ready and not applying or reverting: the list and the buttons may be used.</summary>
    public bool IsIdle => IsReady && !IsBusy;

    // ---------------------------------------------------------------- setup

    private sealed record Setup(PatchSet Set, string? Warning, BackupState State, IReadOnlyList<string> Originals,
        CodePatcher? Patcher, byte[]? Image, IReadOnlyList<string> Reasons);

    private async Task PrepareAsync()
    {
        try
        {
            var s = await Task.Run(Prepare);
            set = s.Set;
            originalStrings = s.Originals;
            patcher = s.Patcher;
            patcherImage = s.Image;
            CanEditStrings = s.Originals.Count > 0;
            CanEditCode = s.Patcher != null;
            DisabledReason = s.Reasons.Count == 0 ? null : string.Join(" ", s.Reasons);
            Notice = s.Warning ?? Notice;
            Status = StatusOf(s.State);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            CanEditStrings = false;
            CanEditCode = false;
            DisabledReason = $"수정 기능을 준비하지 못했습니다: {e.Message}";
            Status = "";
        }
        finally
        {
            Refresh();
            IsReady = true;
        }
    }

    private Setup Prepare()
    {
        var loaded = PatchSet.Load(paths, out var warning);
        var (state, binary, metadata) = PatchApplier.Originals(session.Location);
        if (binary == null || metadata == null)
        {
            // The backup cannot be trusted: edits made now could describe already edited files.
            return new Setup(loaded, warning, state, [], null, null, [state == BackupState.Corrupt ? PatchApplier.Corrupt : PatchApplier.BackupMissing]);
        }
        var reasons = new List<string>();
        IReadOnlyList<string> originals = [];
        try
        {
            originals = MetadataStringWriter.ReadAll(File.ReadAllBytes(metadata));
        }
        catch (NotSupportedException)
        {
            reasons.Add("문자열 수정은 메타데이터 v108만 지원합니다.");
        }
        CodePatcher? code = null;
        byte[]? image = File.ReadAllBytes(binary);
        if (session.Code.IsSupported && image.Length > 2 && image[0] == 'M' && image[1] == 'Z' && PeCodeSection.Read(image).IsX64)
        {
            // The browse model has the same addresses as the original: edits never move code.
            code = new CodePatcher(session.Model, session.Symbols, image);
        }
        else
        {
            reasons.Add("코드 수정은 64비트 Windows 게임만 지원합니다.");
            image = null;
        }
        return new Setup(loaded, warning, state, originals, code, image, reasons);
    }

    // ---------------------------------------------------------------- strings

    public void EditString(int literalIndex)
    {
        if (!IsIdle || !CanEditStrings || literalIndex < 0 || literalIndex >= originalStrings.Count)
        {
            return;
        }
        var original = originalStrings[literalIndex];
        var current = set.Strings.FirstOrDefault(s => s.LiteralIndex == literalIndex)?.NewText ?? original;
        var text = dialogs.EditText("문자열 수정", original, current);
        if (text == null || !IsIdle)
        {
            return;
        }
        if (text == original)
        {
            var existing = set.Strings.FirstOrDefault(s => s.LiteralIndex == literalIndex);
            if (existing != null)
            {
                set.Remove(existing);
            }
        }
        else
        {
            set.SetString(new StringEdit(literalIndex, original, text, ManualSource, true, DateTime.UtcNow));
            Notice = Placeholders.Differ(original, text)
                ? "자리표시자({0}, [r], <color> 등)가 원문과 다릅니다. 게임에서 오류가 날 수 있습니다."
                : null;
        }
        Changed();
    }

    public void ExportTranslation(bool includeInternal)
    {
        if (!IsIdle || !CanEditStrings || dialogs.PickSaveFile("번역 내보내기", "translation.csv") is not { } path)
        {
            return;
        }
        var users = UsedBy();
        TranslationCsv.Export(path, originalStrings,
            i => set.Strings.FirstOrDefault(s => s.LiteralIndex == i && s.Enabled)?.NewText ?? "",
            i => users.TryGetValue(i, out var u) ? u : "", includeInternal);
        Notice = $"{Path.GetFileName(path)}에 내보냈습니다. 엑셀에서 '번역' 칸을 채운 뒤 'CSV UTF-8'로 저장하세요.";
    }

    public void ImportTranslation()
    {
        if (!IsIdle || !CanEditStrings || dialogs.PickOpenFile("번역 불러오기", "번역 CSV|*.csv|모든 파일|*.*") is not { } path)
        {
            return;
        }
        ImportResult result;
        try
        {
            result = TranslationCsv.Import(path, originalStrings);
        }
        catch (InvalidDataException e)
        {
            dialogs.ShowError(e.Message);
            return;
        }
        foreach (var edit in result.Edits)
        {
            set.SetString(edit);
        }
        Notice = $"{result.Edits.Count}줄을 불러왔습니다. 원문이 달라 건너뛴 줄 {result.SkippedMismatch.Count}개, 자리표시자 경고 {result.PlaceholderWarnings.Count}개."
            + (result.PlaceholderWarnings.Count > 0 ? $" (경고: #{string.Join(", #", result.PlaceholderWarnings.Take(10))})" : "");
        Changed();
    }

    // ---------------------------------------------------------------- code

    public void ReturnConstant(TypeNode t, MethodNode m, GenericInstanceNode? g)
    {
        if (!IsIdle || patcher is not { } p)
        {
            return;
        }
        var kind = ReturnKinds.Of(session.Model.Game, m.MethodIndex);
        object? value = null;
        switch (kind)
        {
            case ReturnKind.Unsupported:
                dialogs.ShowError("이 반환 형식은 지원하지 않습니다");
                return;
            case ReturnKind.Bool:
                var b = dialogs.AskValue("항상 값 반환", "돌려줄 값 (true 또는 false)", "false");
                if (b == null)
                {
                    return;
                }
                if (!bool.TryParse(b.Trim(), out var bv))
                {
                    dialogs.ShowError("true 또는 false를 입력하세요.");
                    return;
                }
                value = bv;
                break;
            case ReturnKind.Int32 or ReturnKind.Int64:
                var n = dialogs.AskValue("항상 값 반환", "돌려줄 정수 (10진수, 또는 0x로 시작하는 16진수)", "0");
                if (n == null)
                {
                    return;
                }
                if (ParseInteger(n) is not { } nv)
                {
                    dialogs.ShowError("정수를 읽지 못했습니다.");
                    return;
                }
                value = nv;
                break;
            case ReturnKind.Single or ReturnKind.Double:
                var f = dialogs.AskValue("항상 값 반환", "돌려줄 실수 (예: 1.5)", "0");
                if (f == null)
                {
                    return;
                }
                if (!double.TryParse(f.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var fv))
                {
                    dialogs.ShowError("실수를 읽지 못했습니다.");
                    return;
                }
                value = kind == ReturnKind.Single ? (object)(float)fv : fv;
                break;
        }
        AddCode(p, () => p.ReturnConstant(t, m, g, value));
    }

    public void ChangeImmediate(ulong rva)
    {
        if (!IsIdle || patcher is not { } p)
        {
            return;
        }
        var text = dialogs.AskValue("숫자 바꾸기", "새 값 (10진수, 또는 0x로 시작하는 16진수)", "");
        if (text == null)
        {
            return;
        }
        if (ParseInteger(text) is not { } value)
        {
            dialogs.ShowError("정수를 읽지 못했습니다.");
            return;
        }
        AddCode(p, () => p.ChangeImmediate(rva, value));
    }

    public void Branch(ulong rva, bool always)
    {
        if (IsIdle && patcher is { } p)
        {
            AddCode(p, () => always ? p.BranchAlways(rva) : p.BranchNever(rva));
        }
    }

    private void AddCode(CodePatcher p, Func<CodePatch> make)
    {
        CodePatch patch;
        PatchPreview preview;
        try
        {
            patch = make();
            preview = p.Preview(patch);
        }
        catch (PatchRefusedException e)
        {
            dialogs.ShowError(e.Message);
            return;
        }
        var names = patch.MethodNames.Count > 0 ? string.Join("\n  ", patch.MethodNames) : patch.MethodKey;
        var shared = patch.MethodNames.Count > 1 ? "\n이 코드는 위 메서드들이 함께 쓰는 코드라 모두 함께 바뀝니다." : "";
        if (!dialogs.Confirm($"{patch.Description}\n\n{PreviewText(preview)}\n\n이 코드를 쓰는 메서드:\n  {names}{shared}\n\n{InlineWarning}\n\n수정 목록에 추가할까요?")
            || !IsIdle)
        {
            return;
        }
        try
        {
            set.AddCode(patch);
        }
        catch (InvalidOperationException e)
        {
            dialogs.ShowError(e.Message);
            return;
        }
        Changed();
    }

    /// <summary>The changed instructions, and the cave with where it returns, as the confirm dialog shows them.</summary>
    internal static string PreviewText(PatchPreview preview)
    {
        static string Lines(IEnumerable<CodeLine> lines) => string.Join("\n", lines.Select(l => $"  {l.Rva:X8}  {l.Text}"));
        var text = $"바뀐 뒤 코드:\n{Lines(preview.Site.Take(8))}";
        if (preview.Cave.Count > 0)
        {
            text += $"\n우회 코드 (실행 파일에 새로 붙는 부분, 끝나면 {preview.ReturnRva:X8}로 돌아감):\n{Lines(preview.Cave.Take(12))}";
        }
        return text;
    }

    // ---------------------------------------------------------------- list

    public void Remove(PatchRow row)
    {
        if (!IsIdle)
        {
            return;
        }
        switch (row.Source)
        {
            case StringEdit s:
                set.Remove(s);
                break;
            case CodePatch c:
                set.Remove(c);
                break;
            case string source:
                foreach (var s in set.Strings.Where(x => x.Source == source).ToList())
                {
                    set.Remove(s);
                }
                break;
        }
        Changed();
    }

    public void Toggle(PatchRow row)
    {
        if (!IsIdle)
        {
            Refresh(); // put the checkbox back
            return;
        }
        switch (row.Source)
        {
            case StringEdit s:
                set.SetEnabled(s, !s.Enabled);
                break;
            case CodePatch c:
                set.SetEnabled(c, !c.Enabled);
                break;
            case string source:
                var group = set.Strings.Where(x => x.Source == source).ToList();
                var enable = !group.All(x => x.Enabled);
                foreach (var s in group)
                {
                    set.SetEnabled(s, enable);
                }
                break;
        }
        Changed();
    }

    // ---------------------------------------------------------------- apply

    public async Task ApplyAsync()
    {
        if (!IsIdle)
        {
            return;
        }
        IsBusy = true;
        var snapshot = set.Clone();
        var appliedRevision = revision;
        var prompts = new AppModPrompts(dialogs);
        var reuse = (Patcher: patcher, Image: patcherImage);
        try
        {
            var report = await Task.Run(() => Applier(session.Location, snapshot, prompts, (binary, metadata) => CodeContext(reuse, binary, metadata)));
            if (report.Error != null)
            {
                dialogs.ShowError(report.Error);
                return;
            }
            Status = $"적용 {report.Applied} · 건너뜀 {report.Skipped.Count} · {DateTime.Now:yyyy-MM-dd HH:mm}";
            Notice = report.Skipped.Count == 0 ? "게임에 적용했습니다." :
                "게임에 적용했습니다. 건너뛴 수정:\n" + string.Join("\n", report.Skipped.Take(20).Select(s => $"- {s.What}: {s.Reason}"))
                + (report.Skipped.Count > 20 ? $"\n… 외 {report.Skipped.Count - 20}개" : "");
            HasUnapplied = revision != appliedRevision;
            onApplied();
            if (prompts.Rebackedup)
            {
                await ReprepareAsync(); // the originals changed: new edits must describe the new files
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            dialogs.ShowError($"적용하지 못했습니다: {e.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task RevertAsync()
    {
        if (!IsIdle)
        {
            return;
        }
        IsBusy = true;
        try
        {
            var report = await Task.Run(() => PatchApplier.Revert(session.Location));
            if (report.Error != null)
            {
                dialogs.ShowError(report.Error);
                return;
            }
            Status = "원본으로 되돌렸습니다";
            Notice = "게임 파일을 원본으로 되돌렸습니다. 수정 목록은 그대로 있어 다시 적용할 수 있습니다.";
            HasUnapplied = set.Strings.Any(s => s.Enabled) || set.Code.Any(c => c.Enabled);
            onApplied();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            dialogs.ShowError($"되돌리지 못했습니다: {e.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>The code of the backup for applying: the patcher made when the tab opened while the backup is still that
    /// binary (no engine reload), otherwise the engine re-read with the settings and prompts the game was opened with.</summary>
    private CodePatcher CodeContext((CodePatcher? Patcher, byte[]? Image) reuse, string binary, string metadata)
    {
        if (reuse.Patcher != null && reuse.Image != null && File.ReadAllBytes(binary).AsSpan().SequenceEqual(reuse.Image))
        {
            return reuse.Patcher;
        }
        return PatchApplier.LoadCodePatcher(binary, metadata, session.Config, new GuiPrompts(dialogs));
    }

    private async Task ReprepareAsync()
    {
        var status = Status;
        var notice = Notice;
        IsReady = false;
        Ready = PrepareAsync();
        await Ready;
        Status = status;
        Notice = notice;
    }

    // ---------------------------------------------------------------- helpers

    private void Changed()
    {
        revision++;
        set.Save(paths);
        HasUnapplied = true;
        Refresh();
    }

    private void Refresh()
    {
        var rows = new List<PatchRow>();
        foreach (var s in set.Strings.Where(s => s.Source == ManualSource))
        {
            rows.Add(new PatchRow("문자열", $"#{s.LiteralIndex} \"{Short(s.Original)}\" → \"{Short(s.NewText)}\"", s.Enabled, s));
        }
        foreach (var g in set.Strings.Where(s => s.Source != ManualSource).GroupBy(s => s.Source))
        {
            rows.Add(new PatchRow("번역", $"{g.Key} — {g.Count()}줄", g.All(s => s.Enabled), g.Key));
        }
        foreach (var c in set.Code)
        {
            rows.Add(new PatchRow("코드", c.Description, c.Enabled, c));
        }
        Rows = rows;
    }

    private Dictionary<int, string> UsedBy()
    {
        var result = new Dictionary<int, string>();
        if (session.Xrefs.IsCompletedSuccessfully && session.Xrefs.Result is { } xrefs)
        {
            foreach (var s in session.Model.Strings)
            {
                if (result.ContainsKey(s.LiteralIndex))
                {
                    continue;
                }
                var user = xrefs.UsersOfSlot(s.UsageRva).SelectMany(session.Methods.At).FirstOrDefault();
                if (user != null)
                {
                    result[s.LiteralIndex] = user.Text;
                }
            }
        }
        return result;
    }

    private static string StatusOf(BackupState state) => state switch
    {
        BackupState.None => "아직 게임에 적용한 적 없음",
        BackupState.Original => "원본 상태 (백업 있음)",
        BackupState.Applied => "수정이 적용된 상태",
        BackupState.Changed => "게임 파일이 바뀌었습니다 (업데이트로 보임)",
        BackupState.BackupMissing => "백업 기록이 없습니다 (원본 확인 필요)",
        _ => "백업이 손상되었습니다",
    };

    private static string Short(string s)
    {
        var one = s.Replace("\r", "").Replace('\n', '⏎');
        return one.Length > 40 ? one[..40] + "…" : one;
    }

    private static long? ParseInteger(string text)
    {
        var t = text.Trim();
        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return long.TryParse(t[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var h) ? h : null;
        }
        return long.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) ? d : null;
    }
}
