using CommunityToolkit.Mvvm.ComponentModel;
using Il2CppDumper.Browse;
using Il2CppDumper.Code;

namespace Il2CppDumper.App;

/// <param name="Text">"Type.Method" (or the generic instance name) as shown in lists.</param>
public sealed record MethodRefItem(int TypeDefIndex, int MethodIndex, int? MethodSpecIndex, string Text, ulong Rva);

/// <summary>A code view line with the edit buttons it supports.</summary>
public sealed record CodeRow(CodeLine Line, bool HasImmediate, bool IsConditionalBranch);

/// <summary>Order in which members are listed.</summary>
public enum MemberKind { Field, Property, Method, GenericInstance }

/// <param name="Text">The dump.cs declaration (or generic instance name).</param>
/// <param name="Detail">Field offset ("0x10"), method address ("RVA 0x…" / "RVA 없음"), or null.</param>
public sealed record MemberRow(MemberKind Kind, int MemberIndex, string Text, string? Detail, IReadOnlyList<string> Attributes,
    MethodNode? Method, GenericInstanceNode? Instance);

/// <summary>Tree, class details, search, code view and navigation for one open game.</summary>
public partial class BrowserViewModel : ObservableObject
{
    public const string NoCodeMessage = "이 메서드는 코드 주소가 없습니다.";
    public const string UnsupportedMessage = "이 형식은 코드 보기를 지원하지 않습니다";
    public const string TruncatedMessage = "코드가 길어 앞부분 64KB만 표시합니다.";
    public const string XrefsScanning = "참조 찾는 중…";
    public const string XrefsFailed = "참조를 찾지 못했습니다.";
    public const string XrefsUnsupported = "이 형식은 참조 찾기를 지원하지 않습니다.";

    private readonly GameSession session;
    private readonly IAppDialogs dialogs;
    private XrefIndex? xrefs;
    private StringLiteralNode? openString;

    public BrowserViewModel(GameSession session, IAppDialogs dialogs, Action? onApplied = null)
    {
        this.session = session;
        this.dialogs = dialogs;
        Mods = new ModsViewModel(session, dialogs, onApplied ?? (() => { }));
        Roots = session.Model.Images.Select(ImageItem).ToList();
        var context = SynchronizationContext.Current;
        var scheduler = context != null ? TaskScheduler.FromCurrentSynchronizationContext() : TaskScheduler.Default;
        XrefStatus = XrefsScanning;
        XrefsLoaded = session.Xrefs.ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully && t.Result != null)
            {
                xrefs = t.Result;
                XrefsReady = true;
                XrefStatus = null;
                RefreshXrefLists();
            }
            else
            {
                XrefStatus = t.IsCompletedSuccessfully ? XrefsUnsupported : XrefsFailed;
            }
        }, CancellationToken.None, TaskContinuationOptions.None, scheduler);
    }

    public GameSession Session => session;

    /// <summary>The "수정" tab (game file edits).</summary>
    public ModsViewModel Mods { get; }

    /// <summary>Lines of <see cref="Code"/> with which edit buttons apply to each.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<CodeRow> CodeRows { get; set; } = [];

    partial void OnCodeChanged(Disassembly? value) => CodeRows = value == null ? [] : value.Lines.Select(l =>
    {
        var (imm, jcc) = session.Code.Classify(l.Rva);
        return new CodeRow(l, imm, jcc);
    }).ToList();

    public IReadOnlyList<TreeItemViewModel> Roots { get; }

    /// <summary>Completes once cross-references are available and the lists that depend on them are filled.</summary>
    public Task XrefsLoaded { get; }

    [ObservableProperty]
    public partial TypeNode? SelectedType { get; set; }

    [ObservableProperty]
    public partial TreeItemViewModel? SelectedItem { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<SearchHit> SearchResults { get; set; } = [];

    /// <summary>Member of <see cref="SelectedType"/> opened from search (kind + index), for highlighting.</summary>
    [ObservableProperty]
    public partial SearchHit? HighlightedMember { get; set; }

    [ObservableProperty]
    public partial MethodNode? CodeMethod { get; set; }

    [ObservableProperty]
    public partial GenericInstanceNode? CodeInstance { get; set; }

    [ObservableProperty]
    public partial Disassembly? Code { get; set; }

    [ObservableProperty]
    public partial string? CodeMessage { get; set; }

    [ObservableProperty]
    public partial bool XrefsReady { get; set; }

    /// <summary>"참조 찾는 중…" while scanning, a reason when there are no references, null when ready.</summary>
    [ObservableProperty]
    public partial string? XrefStatus { get; set; }

    /// <summary>Methods that read the string opened from search (direct references only).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<MethodRefItem> StringUsers { get; set; } = [];

    [ObservableProperty]
    public partial StringLiteralNode? OpenedString { get; set; }

    /// <summary>Methods that call the method in the code view (direct calls only).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<MethodRefItem> CallersOfCode { get; set; } = [];

    /// <summary>Members of <see cref="SelectedType"/> in one list: fields, properties, methods, then generic instances.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<MemberRow> Members { get; set; } = [];

    partial void OnSearchTextChanged(string value) => SearchResults = session.Search.Search(value);

    partial void OnSelectedTypeChanged(TypeNode? value) => Members = value == null ? [] : MembersOf(value);

    private static string RvaText(ulong? rva) => rva is { } r ? $"RVA 0x{r:X}" : "RVA 없음";

    private static List<MemberRow> MembersOf(TypeNode t)
    {
        var rows = new List<MemberRow>();
        rows.AddRange(t.Fields.Select(f => new MemberRow(MemberKind.Field, f.FieldIndex, f.Declaration, f.Offset is { } o ? $"0x{o:X}" : null, f.Attributes, null, null)));
        rows.AddRange(t.Properties.Select(p => new MemberRow(MemberKind.Property, p.PropertyIndex, p.Declaration, null, p.Attributes, null, null)));
        rows.AddRange(t.Methods.Select(m => new MemberRow(MemberKind.Method, m.MethodIndex, m.Signature, RvaText(m.Rva), m.Attributes, m, null)));
        rows.AddRange(t.Methods.SelectMany(m => m.GenericInstances.Select(g => new MemberRow(MemberKind.GenericInstance, m.MethodIndex, g.Name, RvaText(g.Rva), [], m, g))));
        return rows;
    }

    /// <summary>"0x1234" for unknown targets, the name for one, "A 외 N개" when several methods share the address.</summary>
    public static string RefText(CodeRef r) => r.Names.Count switch
    {
        0 => $"0x{r.TargetRva:X}",
        1 => r.Names[0],
        _ => $"{r.Names[0]} 외 {r.Names.Count - 1}개",
    };

    public void SelectItem(TreeItemViewModel? item)
    {
        SelectedItem = item;
        if (item?.TypeDefIndex is { } t)
        {
            SelectedType = session.Model.Types[t];
        }
    }

    /// <summary>Expands the tree down to the type and selects it.</summary>
    public void ShowType(int typeDefIndex)
    {
        var types = session.Model.Types;
        var chain = new List<int>();
        for (int? t = typeDefIndex; t != null; t = types[t.Value].DeclaringTypeDefIndex)
        {
            chain.Insert(0, t.Value);
        }
        var top = types[chain[0]];
        var image = Roots[top.ImageIndex];
        image.IsExpanded = true;
        var node = image.Children.FirstOrDefault(c => c.Kind == TreeItemKind.Namespace && NamespaceText(top.Namespace) == c.Text);
        foreach (var index in chain)
        {
            if (node == null)
            {
                break;
            }
            node.IsExpanded = true;
            node = node.Children.FirstOrDefault(c => c.TypeDefIndex == index);
        }
        if (SelectedItem != null)
        {
            SelectedItem.IsSelected = false;
        }
        if (node != null)
        {
            node.IsSelected = true;
        }
        SelectedItem = node;
        SelectedType = types[typeDefIndex];
    }

    public void Open(SearchHit hit)
    {
        HighlightedMember = null;
        switch (hit.Kind)
        {
            case HitKind.String:
                OpenedString = openString = session.Model.Strings[hit.MemberIndex];
                RefreshXrefLists();
                break;
            case HitKind.Type:
                ShowType(hit.TypeDefIndex);
                break;
            default:
                ShowType(hit.TypeDefIndex);
                HighlightedMember = hit;
                if (hit.Kind == HitKind.Method)
                {
                    ShowCode(session.Model.Types[hit.TypeDefIndex].Methods.Single(m => m.MethodIndex == hit.MemberIndex));
                }
                break;
        }
    }

    /// <summary>Shows the code of a method, or of one of its generic instances.</summary>
    public void ShowCode(MethodNode m, GenericInstanceNode? instance = null)
    {
        CodeMethod = m;
        CodeInstance = instance;
        var rva = instance != null ? instance.Rva : m.Rva;
        if (rva == null)
        {
            Code = null;
            CodeMessage = NoCodeMessage;
        }
        else if (!session.Code.IsSupported)
        {
            Code = null;
            CodeMessage = UnsupportedMessage;
        }
        else
        {
            Code = session.Code.Disassemble(rva.Value);
            CodeMessage = Code.Truncated ? TruncatedMessage : null;
        }
        RefreshXrefLists();
    }

    /// <summary>
    /// Follows a call/jump by its target address (overloads share a script.json name, so names cannot identify the target):
    /// one method there → go; several → ask which; none → nothing (the address is all we know).
    /// </summary>
    public void Follow(CodeRef r)
    {
        if (r.Names.Count == 0)
        {
            return;
        }
        var targets = session.Methods.At(r.TargetRva);
        if (targets.Count == 0)
        {
            return;
        }
        var target = targets[0];
        if (targets.Count > 1)
        {
            var choice = dialogs.Choose("이동할 메서드 선택", targets.Select(t => t.Text).ToList());
            if (choice is not { } i || i < 0 || i >= targets.Count)
            {
                return;
            }
            target = targets[i];
        }
        Go(target.TypeDefIndex, target.MethodIndex, target.MethodSpecIndex);
    }

    /// <summary>Shows a method from a list (callers, string users).</summary>
    public void Go(MethodRefItem item) => Go(item.TypeDefIndex, item.MethodIndex, item.MethodSpecIndex);

    private void Go(int typeDefIndex, int methodIndex, int? methodSpecIndex)
    {
        ShowType(typeDefIndex);
        var method = session.Model.Types[typeDefIndex].Methods.Single(m => m.MethodIndex == methodIndex);
        var instance = methodSpecIndex == null ? null : method.GenericInstances.FirstOrDefault(g => g.MethodSpecIndex == methodSpecIndex);
        ShowCode(method, instance);
    }

    private void RefreshXrefLists()
    {
        if (xrefs == null)
        {
            StringUsers = [];
            CallersOfCode = [];
            return;
        }
        StringUsers = openString == null ? [] : Items(xrefs.UsersOfSlot(openString.UsageRva));
        var rva = CodeInstance?.Rva ?? CodeMethod?.Rva;
        CallersOfCode = rva == null ? [] : Items(xrefs.CallersOf(rva.Value));
    }

    private List<MethodRefItem> Items(IReadOnlyList<ulong> functionStarts)
        => functionStarts.SelectMany(session.Methods.At)
            .Select(t => new MethodRefItem(t.TypeDefIndex, t.MethodIndex, t.MethodSpecIndex, t.Text, t.Rva)).ToList();

    private static string NamespaceText(string ns) => ns.Length == 0 ? "(전역)" : ns;

    private TreeItemViewModel ImageItem(ImageNode image)
    {
        TreeItemViewModel? item = null;
        item = new TreeItemViewModel(TreeItemKind.Image, image.Name, null, null,
            image.Namespaces.Count == 0 ? null : () => image.Namespaces.Select(n => NamespaceItem(n, item!)));
        return item;
    }

    private TreeItemViewModel NamespaceItem(NamespaceNode ns, TreeItemViewModel parent)
    {
        TreeItemViewModel? item = null;
        item = new TreeItemViewModel(TreeItemKind.Namespace, NamespaceText(ns.Name), null, parent,
            ns.TopLevelTypes.Count == 0 ? null : () => ns.TopLevelTypes.Select(t => TypeItem(t, item!)));
        return item;
    }

    private TreeItemViewModel TypeItem(int typeDefIndex, TreeItemViewModel parent)
    {
        var types = session.Model.Types;
        var t = types[typeDefIndex];
        // Nested types are named "Outer.Inner" like dump.cs; under their parent the short name is enough.
        var text = t.DeclaringTypeDefIndex is { } d && t.Name.StartsWith(types[d].Name + ".", StringComparison.Ordinal)
            ? t.Name[(types[d].Name.Length + 1)..]
            : t.Name;
        TreeItemViewModel? item = null;
        item = new TreeItemViewModel(TreeItemKind.Type, text, typeDefIndex, parent,
            t.NestedTypes.Count == 0 ? null : () => t.NestedTypes.Order().Select(n => TypeItem(n, item!)));
        return item;
    }
}
