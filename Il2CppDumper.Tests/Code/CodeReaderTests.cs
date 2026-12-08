using System.Text.RegularExpressions;
using Il2CppDumper.Browse;
using Il2CppDumper.Code;
using Il2CppDumper.Tests.Browse;
using Il2CppDumper.Tests.Samples;

namespace Il2CppDumper.Tests.Code;

public class CodeReaderTests
{
    private static readonly Lazy<(GameModel Model, SymbolMap Symbols, CodeReader Reader)> fixture = new(() =>
    {
        var m = GameModelTests.Fixture();
        var symbols = SymbolMap.Build(m.Symbols.Script);
        return (m, symbols, new CodeReader(m.Game, symbols));
    });

    internal static (GameModel Model, SymbolMap Symbols, CodeReader Reader) Fixture() => fixture.Value;

    internal static MethodNode Method(string type, string name)
        => GameModelTests.Type(fixture.Value.Model, type).Methods.Single(m => m.Name == name);

    internal static IReadOnlyList<CodeRef> Calls(string type, string name)
        => fixture.Value.Reader.Disassemble(Method(type, name).Rva!.Value).Lines
            .Select(l => l.Ref).OfType<CodeRef>().Where(r => r.Kind == RefKind.Call).ToList();

    [Fact]
    public void Fixture_is_supported_pe()
        => Assert.True(Fixture().Reader.IsSupported);

    [Fact]
    public void Every_named_call_target_is_a_real_function_start()
    {
        var named = Calls("Fixture.FixtureEntry", "Start").Where(c => c.Names.Count > 0).ToList();
        Assert.NotEmpty(named);
        Assert.All(named, c => Assert.True(FixturePdb.RvaToNames[c.TargetRva].Any(), $"no PDB symbol at 0x{c.TargetRva:X} ({c.Names[0]})"));
    }

    /// <summary>Call references from every method of the Fixture namespace (Start alone has few calls left after inlining).</summary>
    private static IEnumerable<CodeRef> FixtureNamespaceCalls()
    {
        var (model, _, reader) = Fixture();
        return model.Types.Where(t => t.Namespace == "Fixture").SelectMany(t => t.Methods).Where(m => m.Rva != null)
            .SelectMany(m => reader.Disassemble(m.Rva!.Value).Lines).Select(l => l.Ref).OfType<CodeRef>()
            .Where(r => r.Kind == RefKind.Call);
    }

    [Fact]
    public void Named_call_target_names_match_pdb()
    {
        // IL2CPP C++ names managed methods <Type>_<Method>_m<hash>; check the simple ones.
        var simple = new Regex("^([A-Za-z0-9]+)_([A-Za-z0-9]+)_m[0-9A-F]+$");
        var checkedCount = 0;
        foreach (var c in FixtureNamespaceCalls().Where(c => c.Names.Count > 0))
        {
            foreach (var pdbName in FixturePdb.RvaToNames[c.TargetRva])
            {
                var m = simple.Match(pdbName);
                if (!m.Success)
                {
                    continue;
                }
                checkedCount++;
                var (type, method) = (m.Groups[1].Value, m.Groups[2].Value);
                Assert.True(c.Names.Any(n => n.EndsWith("$$" + method, StringComparison.Ordinal)
                    && n[..n.IndexOf("$$", StringComparison.Ordinal)].Split('.')[^1] == type),
                    $"PDB {pdbName} at 0x{c.TargetRva:X}, names: {string.Join(", ", c.Names)}");
            }
        }
        Assert.True(checkedCount > 0, "no simple PDB names among call targets");
    }

    [Fact]
    public void Every_named_call_target_in_fixture_namespace_is_a_pdb_function()
    {
        var named = FixtureNamespaceCalls().Where(c => c.Names.Count > 0).ToList();
        Assert.NotEmpty(named);
        Assert.All(named, c => Assert.True(FixturePdb.RvaToNames[c.TargetRva].Any(), $"no PDB symbol at 0x{c.TargetRva:X} ({c.Names[0]})"));
    }

    [Fact]
    public void Unknown_call_targets_have_no_names()
    {
        var (_, symbols, _) = Fixture();
        var unknown = Calls("Fixture.FixtureEntry", "Start").Where(c => symbols.MethodNamesAt(c.TargetRva).Count == 0).ToList();
        Assert.NotEmpty(unknown); // runtime helpers (allocation, metadata init) are not managed methods
        Assert.All(unknown, c => Assert.Empty(c.Names));
    }

    [Fact]
    public void String_reference_is_named()
    {
        var lines = Fixture().Reader.Disassemble(Method("Fixture.Literals", "Get").Rva!.Value).Lines;
        Assert.Contains(lines, l => l.Ref is { Kind: RefKind.Data } r && r.Names.SequenceEqual(["\"fixture-literal-가나다\""]));
    }

    [Fact]
    public void Shared_address_lists_all_names_in_script_order()
    {
        var script = new ScriptJson();
        script.ScriptMethod.Add(new ScriptMethod { Address = 0x100, Name = "B$$Two" });
        script.ScriptMethod.Add(new ScriptMethod { Address = 0x100, Name = "A$$One" });
        script.ScriptMethod.Add(new ScriptMethod { Address = 0x100, Name = "B$$Two" });
        script.Addresses = [0x100, 0x180];
        var map = SymbolMap.Build(script);
        Assert.Equal(["B$$Two", "A$$One"], map.MethodNamesAt(0x100));
        Assert.Empty(map.MethodNamesAt(0x104));
        Assert.Equal(0x180ul, map.NextFunctionStart(0x100));
        Assert.Null(map.NextFunctionStart(0x180));
    }

    [Fact]
    public void Fixture_call_names_equal_symbol_map_names()
    {
        var (_, symbols, _) = Fixture();
        Assert.All(Calls("Fixture.FixtureEntry", "Start"), c => Assert.Equal(symbols.MethodNamesAt(c.TargetRva), c.Names));
    }

    [Fact]
    public void All_fixture_methods_disassemble()
    {
        var (model, _, reader) = Fixture();
        foreach (var m in model.Types.SelectMany(t => t.Methods).Where(m => m.Rva != null))
        {
            var d = reader.Disassemble(m.Rva!.Value);
            Assert.True(d.EndRva > d.StartRva, m.Signature);
            Assert.True(d.EndRva - d.StartRva <= CodeReader.MaxBytes, m.Signature);
            Assert.NotEmpty(d.Lines);
            Assert.Equal(d.StartRva, d.Lines[0].Rva);
        }
    }

    [Fact]
    public void Disassemble_does_not_move_the_engine_stream()
    {
        // Background cross-reference scanning runs while the engine writes DummyDll from the same stream.
        var (model, _, reader) = Fixture();
        var il2Cpp = model.Game.Il2Cpp;
        il2Cpp.Position = 0x1234;
        reader.Disassemble(CodeReaderTests.Method("Fixture.Calc", "Add").Rva!.Value);
        Assert.Equal(0x1234ul, il2Cpp.Position);
    }

    [Fact]
    public void Unmapped_address_gives_no_lines()
    {
        var d = Fixture().Reader.Disassemble(0xFFFFFF00);
        Assert.Empty(d.Lines);
    }
}
