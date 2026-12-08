using System.Text.Json;
using System.Text.RegularExpressions;
using Il2CppDumper.Tests.Samples;

namespace Il2CppDumper.Tests.V108;

/// <summary>Checks the v108 fixture dump against facts that do not come from the dumper: PDB symbols and IL2CPP's generated C++.</summary>
public class FixtureGroundTruthTests
{
    private static readonly Lazy<IReadOnlyDictionary<string, ulong>> symbols = new(() => { FixtureDump.Get(); return FixturePdb.NameToRva; });

    /// <summary>RVA printed in dump.cs on the line before the method signature inside the given class.</summary>
    private static ulong DumpRva(string className, string signature)
    {
        var dump = FixtureDump.Get().DumpCs;
        var start = dump.IndexOf($" class {className} ", StringComparison.Ordinal);
        Assert.True(start >= 0, $"class {className} not in dump.cs");
        var end = dump.IndexOf("\n}\n", start, StringComparison.Ordinal);
        var body = dump[start..end];
        var m = Regex.Match(body, @"// RVA: 0x([0-9A-F]+) [^\n]*\n\s*" + Regex.Escape(signature));
        Assert.True(m.Success, $"{signature} with RVA not found in {className}");
        return Convert.ToUInt64(m.Groups[1].Value, 16);
    }

    /// <summary>Single PDB symbol whose name starts with the IL2CPP-generated prefix (Type_Method_m&lt;hash&gt;).</summary>
    private static ulong PdbRva(string prefix)
    {
        var matches = symbols.Value.Where(kv => kv.Key.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
        Assert.True(matches.Length == 1, $"{matches.Length} PDB symbols start with {prefix}: {string.Join(", ", matches.Take(5).Select(x => x.Key))}");
        return matches[0].Value;
    }

    [Fact]
    public void Calc_Add_rva_matches_pdb() => Assert.Equal(PdbRva("Calc_Add_m"), DumpRva("Calc", "public int Add(int x, int y)"));

    [Fact]
    public void Calc_Create_rva_matches_pdb() => Assert.Equal(PdbRva("Calc_Create_m"), DumpRva("Calc", "public static Calc Create()"));

    [Fact]
    public void Circle_Area_rva_matches_pdb() => Assert.Equal(PdbRva("Circle_Area_m"), DumpRva("Circle", "public float Area()"));

    [Fact]
    public void Generic_Echo_int_rva_matches_pdb()
    {
        var dump = FixtureDump.Get().DumpCs;
        var m = Regex.Match(dump, @"\|-RVA: 0x([0-9A-F]+) [^\n]*\n\s*\|-Generic\.Echo<int>\n");
        Assert.True(m.Success, "Generic.Echo<int> instance not found");
        Assert.Equal(PdbRva("Generic_Echo_TisInt32_t"), Convert.ToUInt64(m.Groups[1].Value, 16));
    }

    [Fact]
    public void Field_offsets_match_layout()
    {
        // Expected values from il2cppOutput/Assembly-CSharp.cpp: Calc_t : RuntimeObject { int32 a; int64 b; String* c; },
        // Vec3_t { float x, y, z; } (value types are printed unboxed).
        var dump = FixtureDump.Get().DumpCs;
        Assert.Contains("public int a; // 0x10", dump);
        Assert.Contains("public long b; // 0x18", dump);
        Assert.Contains("public string c; // 0x20", dump);
        Assert.Contains("public float y; // 0x4", dump);
        Assert.Contains("public float z; // 0x8", dump);
    }

    [Fact]
    public void Enum_and_const_values()
    {
        var dump = FixtureDump.Get().DumpCs;
        Assert.Contains("public enum Mode", dump);
        Assert.Contains("public byte value__; // 0x0", dump);
        Assert.Contains("public const Mode On = 7;", dump);
        Assert.Contains("public const int K = 42;", dump);
    }

    [Fact]
    public void Attributes_dumped()
    {
        var dump = FixtureDump.Get().DumpCs;
        var start = dump.IndexOf("public class Attributed ", StringComparison.Ordinal);
        var block = dump[(start - 40)..(start + 200)];
        Assert.Contains("[Serializable]", block);
        Assert.Contains("[SerializeField]\n\tprivate int hidden; // 0x10", block);
    }

    [Fact]
    public void Nested_type_named()
    {
        Assert.Contains("public class Outer.Inner", FixtureDump.Get().DumpCs);
    }

    [Fact]
    public void String_literal_exported()
    {
        // Requires v108 metadata usage kinds (StringLiteral = 4) to be mapped; JSON escapes non-ASCII, so parse it.
        var path = Path.Combine(FixtureDump.Get().OutDir, "stringliteral.json");
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Contains("fixture-literal-가나다", json.RootElement.EnumerateArray().Select(e => e.GetProperty("value").GetString()));
    }
}
