using Il2CppDumper.Browse;
using Il2CppDumper.Code;
using Il2CppDumper.Game;
using Il2CppDumper.Mods;
using Il2CppDumper.Tests.Samples;

namespace Il2CppDumper.Tests.Mods;

/// <summary>Applies edits to a copy of the fixture player and runs it: the end-to-end proof that edited files still run.</summary>
[Collection(PatchApplierCollection.Name)]
public class FixtureRunTests
{
    private static void CopyDir(string from, string to)
    {
        foreach (var dir in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(dir.Replace(from, to));
        }
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            File.Copy(file, file.Replace(from, to));
        }
    }

    [Fact]
    public void Patched_fixture_runs_with_changes_and_reverts()
    {
        var source = FixtureProbe.BuildDir();
        var copy = Path.Combine(TempDir.Create("run"), "Fixture 실행 테스트");
        Directory.CreateDirectory(copy);
        CopyDir(source, copy);
        var game = GameLocator.Locate(copy);
        Assert.Equal(LocateError.None, game.Error);

        var patcher = PatchApplier.LoadCodePatcher(game.BinaryPath!, game.MetadataPath!)!;
        var model = patcher.Model;
        TypeNode T(string name) => model.Types.Single(t => (t.Namespace.Length > 0 ? t.Namespace + "." : "") + t.Name == name);
        MethodNode M(TypeNode t, string name) => t.Methods.Single(m => m.Name == name);
        var reader = new CodeReader(model.Game, SymbolMap.Build(model.Symbols.Script));
        ulong Instr(string method, string prefix)
            => reader.Disassemble(M(T("Fixture.Toggles"), method).Rva!.Value).Lines.First(l => l.Text.StartsWith(prefix, StringComparison.Ordinal)).Rva;

        const string longer = "바뀐 문자열입니다 — 한국어로 더 길게";
        var set = new PatchSet();
        set.SetString(new StringEdit(PatchApplierTests.LiteralIndex(game.MetadataPath!, "fixture-literal-가나다"), "fixture-literal-가나다", longer, "직접", true, DateTime.UtcNow));
        var toggles = T("Fixture.Toggles");
        var calc = T("Fixture.Calc");
        set.AddCode(patcher.ReturnConstant(calc, M(calc, "Add"), null, 99L));
        set.AddCode(patcher.ReturnConstant(toggles, M(toggles, "IsLocked"), null, false));
        set.AddCode(patcher.ChangeImmediate(Instr("Limit", "mov eax,64h"), 120));   // fits in place
        set.AddCode(patcher.ChangeImmediate(Instr("Over", "cmp ecx,0Ah"), 999));   // needs a code cave
        set.AddCode(patcher.ReturnConstant(toggles, M(toggles, "Speed"), null, 3.0f));
        set.AddCode(patcher.ReturnConstant(toggles, M(toggles, "Tick"), null, null));
        set.AddCode(patcher.ReturnConstant(toggles, M(toggles, "Name"), null, null));

        var report = PatchApplier.Apply(game, set, new FakeModPrompts());
        Assert.True(report.Error == null, report.Error);
        Assert.Empty(report.Skipped);
        Assert.Equal(8, report.Applied);

        var patched = FixtureProbe.Run(copy);
        var expected = new Dictionary<string, string>(FixtureProbe.Original)
        {
            ["literal"] = longer,
            ["add"] = "99",
            ["locked"] = "False",
            ["limit150"] = "120",
            ["over50"] = "False",
            ["speed"] = "3",
            ["counter"] = "0",
            ["name"] = "null",
        };
        Assert.Equal(expected.OrderBy(kv => kv.Key), patched.OrderBy(kv => kv.Key));

        Assert.Null(PatchApplier.Revert(game).Error);
        Assert.Equal(FixtureProbe.Original.OrderBy(kv => kv.Key), FixtureProbe.Run(copy).OrderBy(kv => kv.Key));
    }
}
