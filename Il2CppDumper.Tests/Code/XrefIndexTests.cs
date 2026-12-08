using System.Diagnostics;
using Il2CppDumper.Code;
using Il2CppDumper.Tests.Browse;
using static Il2CppDumper.Tests.Samples.TestFiles;

namespace Il2CppDumper.Tests.Code;

public class XrefIndexTests
{
    private static readonly Lazy<XrefIndex> fixture = new(() =>
    {
        var (_, symbols, reader) = CodeReaderTests.Fixture();
        return XrefIndex.Build(reader, symbols.MethodStarts, null, CancellationToken.None);
    });

    [Fact]
    public void String_slot_users_include_literal_getter()
    {
        var model = CodeReaderTests.Fixture().Model;
        var literal = model.Strings.Single(s => s.Value == "fixture-literal-가나다");
        var getter = CodeReaderTests.Method("Fixture.Literals", "Get").Rva!.Value;
        Assert.Contains(getter, fixture.Value.UsersOfSlot(literal.UsageRva));
    }

    [Fact]
    public void Callers_include_the_caller_seen_in_disassembly()
    {
        var start = CodeReaderTests.Method("Fixture.FixtureEntry", "Start").Rva!.Value;
        var target = CodeReaderTests.Calls("Fixture.FixtureEntry", "Start").First(c => c.Names.Count > 0).TargetRva;
        Assert.Contains(start, fixture.Value.CallersOf(target));
    }

    [Fact]
    public void Results_are_sorted_and_unique()
    {
        var target = CodeReaderTests.Calls("Fixture.FixtureEntry", "Start").First().TargetRva;
        var callers = fixture.Value.CallersOf(target);
        Assert.Equal(callers.Distinct().Order().ToList(), callers);
        Assert.Empty(fixture.Value.CallersOf(0xFFFFFFFF));
        Assert.Empty(fixture.Value.UsersOfSlot(0xFFFFFFFF));
    }

    [Fact]
    public void Cancellation_stops_build()
    {
        var (_, symbols, reader) = CodeReaderTests.Fixture();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => XrefIndex.Build(reader, symbols.MethodStarts, null, cts.Token));
    }

    [Fact]
    public void Game_xref_time_is_reported()
    {
        var s = GameOrSkip();
        var (model, _) = GameModelTests.BuildWithOutputs(s);
        var symbols = SymbolMap.Build(model.Symbols.Script);
        var reader = new CodeReader(model.Game, symbols);
        var sw = Stopwatch.StartNew();
        double last = 0;
        XrefIndex.Build(reader, symbols.MethodStarts, new Progress<double>(p => last = p), CancellationToken.None);
        TestContext.Current.SendDiagnosticMessage($"game: XrefIndex.Build {sw.ElapsedMilliseconds} ms over {symbols.MethodStarts.Count()} functions");
    }
}
