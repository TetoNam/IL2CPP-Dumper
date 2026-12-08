using Il2CppDumper.App;
using Il2CppDumper.Browse;
using Il2CppDumper.Code;

namespace Il2CppDumper.Tests.App;

[Collection(ConsoleCollection.Name)]
public class BrowserViewModelTests
{
    private static readonly Lazy<Task<(GameSession Session, MainViewModel Vm)>> shared = new(async () =>
    {
        var e = MainViewModelTests.NewEnv();
        await e.Vm.OpenAsync(e.Root);
        await e.Vm.Session!.Xrefs;
        return (e.Vm.Session!, e.Vm);
    });

    private static async Task<(BrowserViewModel Browser, FakeDialogs Dialogs, GameSession Session)> NewBrowser()
    {
        var (session, _) = await shared.Value;
        var dialogs = new FakeDialogs();
        return (new BrowserViewModel(session, dialogs), dialogs, session);
    }

    private static TypeNode Type(GameSession s, string fullName)
        => s.Model.Types.Single(t => (t.Namespace.Length > 0 ? t.Namespace + "." : "") + t.Name == fullName);

    private static MethodNode Method(GameSession s, string type, string name) => Type(s, type).Methods.Single(m => m.Name == name);

    [Fact]
    public async Task Main_view_model_creates_browser_for_session()
    {
        var (_, vm) = await shared.Value;
        Assert.NotNull(vm.Browser);
    }

    [Fact]
    public async Task Tree_is_lazy_and_finds_fixture_namespace()
    {
        var (b, _, _) = await NewBrowser();
        var image = b.Roots.Single(r => r.Text == "Assembly-CSharp.dll");
        Assert.Equal(TreeItemKind.Image, image.Kind);
        var placeholder = Assert.Single(image.Children);
        Assert.True(placeholder.IsPlaceholder);
        image.IsExpanded = true;
        Assert.Contains(image.Children, c => c.Kind == TreeItemKind.Namespace && c.Text == "Fixture");
    }

    [Fact]
    public async Task ShowType_selects_nested_type()
    {
        var (b, _, s) = await NewBrowser();
        var inner = s.Model.Types.Single(t => t.Name == "Outer.Inner");
        b.ShowType(inner.TypeDefIndex);
        Assert.Equal(inner, b.SelectedType);
        var image = b.Roots.Single(r => r.Text == "Assembly-CSharp.dll");
        var ns = image.Children.Single(c => c.Text == "Fixture");
        var outer = ns.Children.Single(c => c.Text == "Outer");
        Assert.True(outer.IsExpanded);
        var innerItem = outer.Children.Single(c => c.Text == "Inner");
        Assert.True(innerItem.IsSelected);
        Assert.Equal(innerItem, b.SelectedItem);
    }

    [Fact]
    public async Task Search_then_open_type()
    {
        var (b, _, _) = await NewBrowser();
        b.SearchText = "Calc";
        var hit = b.SearchResults.First(h => h.Kind == HitKind.Type && h.Text == "Fixture.Calc");
        b.Open(hit);
        Assert.Equal("Calc", b.SelectedType!.Name);
    }

    [Fact]
    public async Task Open_method_hit_shows_its_code()
    {
        var (b, _, s) = await NewBrowser();
        b.SearchText = "Add";
        b.Open(b.SearchResults.First(h => h.Kind == HitKind.Method && h.Text == "Add" && s.Model.Types[h.TypeDefIndex].Name == "Calc"));
        Assert.Equal("Add", b.CodeMethod!.Name);
        Assert.NotNull(b.Code);
    }

    [Fact]
    public async Task String_hit_lists_users_after_xrefs()
    {
        var (b, _, _) = await NewBrowser();
        await b.XrefsLoaded;
        b.SearchText = "가나다";
        b.Open(b.SearchResults.Single(h => h.Kind == HitKind.String));
        Assert.True(b.XrefsReady);
        Assert.Contains(b.StringUsers, u => u.Text == "Fixture.Literals.Get");
    }

    [Fact]
    public async Task Method_without_rva_shows_message()
    {
        var (b, _, s) = await NewBrowser();
        b.ShowCode(Method(s, "Fixture.IShape", "Area"));
        Assert.Null(b.Code);
        Assert.Equal("이 메서드는 코드 주소가 없습니다.", b.CodeMessage);
    }

    [Fact]
    public async Task Callers_of_code_are_listed()
    {
        var (b, _, s) = await NewBrowser();
        await b.XrefsLoaded;
        var start = Method(s, "Fixture.FixtureEntry", "Start");
        b.ShowCode(start);
        var call = b.Code!.Lines.Select(l => l.Ref).OfType<CodeRef>().First(r => r.Kind == RefKind.Call && r.Names.Count > 0);
        var target = s.Methods.At(call.TargetRva)[0];
        b.ShowCode(s.Model.Types[target.TypeDefIndex].Methods.Single(m => m.MethodIndex == target.MethodIndex), null);
        Assert.Contains(b.CallersOfCode, c => c.MethodIndex == start.MethodIndex);
    }

    /// <summary>Named call references from every method of the Fixture namespace.</summary>
    private static List<CodeRef> NamedCalls(GameSession s)
        => s.Model.Types.Where(t => t.Namespace == "Fixture").SelectMany(t => t.Methods).Where(m => m.Rva != null)
            .SelectMany(m => s.Code.Disassemble(m.Rva!.Value).Lines).Select(l => l.Ref).OfType<CodeRef>()
            .Where(r => r.Kind == RefKind.Call && r.Names.Count > 0).ToList();

    private static ulong? ShownRva(BrowserViewModel b) => b.CodeInstance?.Rva ?? b.CodeMethod?.Rva;

    [Fact]
    public async Task Follow_lands_on_the_called_address()
    {
        // Overloads share a script.json name (Type$$Method); navigation must use the call's address, not the name.
        var (b, d, s) = await NewBrowser();
        // Every single-method function start (mscorlib has many overloads), plus the calls seen in fixture code.
        var single = s.Symbols.MethodStarts.Where(rva => s.Methods.At(rva).Count == 1)
            .Select(rva => new CodeRef(RefKind.Call, rva, s.Symbols.MethodNamesAt(rva)))
            .Concat(NamedCalls(s).Where(r => s.Methods.At(r.TargetRva).Count == 1))
            .Where(r => r.Names.Count == 1).DistinctBy(r => r.TargetRva).ToList();
        Assert.True(single.Count > 1000, $"{single.Count} targets");
        foreach (var r in single)
        {
            b.Follow(r);
            Assert.True(ShownRva(b) == r.TargetRva, $"{r.Names[0]}: shown 0x{ShownRva(b):X}, called 0x{r.TargetRva:X}");
        }
        Assert.Empty(d.Asked);
    }

    [Fact]
    public async Task Follow_shared_address_asks_which_method()
    {
        var (b, d, s) = await NewBrowser();
        var shared = s.Symbols.MethodStarts.First(rva => s.Methods.At(rva).Count >= 2);
        var targets = s.Methods.At(shared);
        d.Choices.Enqueue(1);
        b.Follow(new CodeRef(RefKind.Call, shared, s.Symbols.MethodNamesAt(shared)));
        Assert.Contains(d.Asked, a => a.StartsWith("Choose: 이동할 메서드 선택", StringComparison.Ordinal) && a.Contains(targets[1].Text, StringComparison.Ordinal));
        Assert.Equal(targets[1].MethodIndex, b.CodeMethod!.MethodIndex);
        Assert.Equal(shared, ShownRva(b));
    }

    [Fact]
    public void Follow_unknown_target_does_nothing()
    {
        var text = BrowserViewModel.RefText(new CodeRef(RefKind.Call, 0x1234, []));
        Assert.Equal("0x1234", text);
    }

    [Fact]
    public void Display_text_for_shared_address()
        => Assert.Equal("A 외 2개", BrowserViewModel.RefText(new CodeRef(RefKind.Call, 1, ["A", "B", "C"])));

    [Fact]
    public async Task Members_list_fields_properties_methods_and_instances()
    {
        var (b, _, s) = await NewBrowser();
        b.ShowType(Type(s, "Fixture.Calc").TypeDefIndex);
        Assert.Contains(b.Members, r => r.Kind == MemberKind.Field && r.Text.EndsWith(" a", StringComparison.Ordinal) && r.Detail == "0x10");
        Assert.Contains(b.Members, r => r.Kind == MemberKind.Method && r.Text == "public int Add(int x, int y)" && r.Method != null && r.Detail!.StartsWith("RVA 0x", StringComparison.Ordinal));
        var kinds = b.Members.Select(r => r.Kind).ToList();
        Assert.Equal(kinds.OrderBy(k => k).ToList(), kinds); // fields, properties, methods, instances grouped in that order

        b.ShowType(s.Model.Types.Single(t => t.Name == "Box<T>").TypeDefIndex);
        Assert.Contains(b.Members, r => r.Kind == MemberKind.GenericInstance && r.Text == "Box<int>.Get" && r.Instance != null);
    }

    [Fact]
    public async Task Failed_cross_references_show_a_status()
    {
        var (session, _) = await shared.Value;
        var b = new BrowserViewModel(session with { Xrefs = Task.FromException<XrefIndex>(new InvalidOperationException("scan failed")) }, new FakeDialogs());
        await b.XrefsLoaded;
        Assert.False(b.XrefsReady);
        Assert.Equal("참조를 찾지 못했습니다.", b.XrefStatus);
    }

    [Fact]
    public async Task Ready_cross_references_clear_the_status()
    {
        var (b, _, _) = await NewBrowser();
        Assert.Equal("참조 찾는 중…", new BrowserViewModel((await shared.Value).Session with { Xrefs = new TaskCompletionSource<XrefIndex>().Task }, new FakeDialogs()).XrefStatus);
        await b.XrefsLoaded;
        Assert.Null(b.XrefStatus);
    }

    [Fact]
    public async Task Code_rows_flag_numbers_and_conditional_branches()
    {
        var (b, _, s) = await NewBrowser();
        b.ShowCode(Method(s, "Fixture.Toggles", "Tick"));
        Assert.Equal(b.Code!.Lines.Count, b.CodeRows.Count);
        Assert.Contains(b.CodeRows, r => r.Line.Text.StartsWith("jne ", StringComparison.Ordinal) && r.IsConditionalBranch && !r.HasImmediate);
        Assert.Contains(b.CodeRows, r => r.Line.Text.StartsWith("cmp byte ptr", StringComparison.Ordinal) && r.HasImmediate && !r.IsConditionalBranch);
        Assert.All(b.CodeRows.Where(r => r.Line.Text == "ret"), r => Assert.False(r.HasImmediate || r.IsConditionalBranch));
        b.ShowCode(Method(s, "Fixture.IShape", "Area"));
        Assert.Empty(b.CodeRows);
    }
}
