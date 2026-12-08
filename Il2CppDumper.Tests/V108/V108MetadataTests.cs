using Il2CppDumper.Tests.Samples;

namespace Il2CppDumper.Tests.V108;

public class V108MetadataTests
{
    internal static Sample? Fixture() => SampleSet.Load().FirstOrDefault(s => s.Name == "fixture-v108");
    internal static Sample? Game() => SampleSet.Load().FirstOrDefault(s => s.Name == "game");

    internal static Metadata Load(Sample s) => new(new MemoryStream(File.ReadAllBytes(s.Metadata)));

    private static Metadata FixtureMetadata()
    {
        var s = Fixture();
        if (s == null)
        {
            Assert.Skip("fixture-v108 not built (run fixtures/build-fixture.ps1)");
        }
        return Load(s);
    }

    private static string Name(Metadata m, Il2CppTypeDefinition t) => m.GetStringFromIndex(t.nameIndex);
    private static string Ns(Metadata m, Il2CppTypeDefinition t) => m.GetStringFromIndex(t.namespaceIndex);

    private static Il2CppTypeDefinition Type(Metadata m, string ns, string name) =>
        m.typeDefs.Single(t => Ns(m, t) == ns && Name(m, t) == name);

    [Fact]
    public void Fixture_typeDefs_contain_known_types()
    {
        var m = FixtureMetadata();
        Assert.Equal(108, m.Version);
        foreach (var name in new[] { "Calc", "Vec3", "Mode", "Box`1", "Outer", "Circle", "Filler299" })
        {
            Type(m, "Fixture", name);
        }
        var outer = Type(m, "Fixture", "Outer");
        var inner = m.typeDefs.Single(t => Name(m, t) == "Inner");
        Assert.True(inner.declaringTypeIndex >= 0);
        Assert.Contains(Array.IndexOf(m.typeDefs, inner), Enumerable.Range(outer.nestedTypesStart, outer.nested_type_count).Select(i => m.nestedTypeIndices[i]));
    }

    [Fact]
    public void Fixture_Calc_members()
    {
        var m = FixtureMetadata();
        var calc = Type(m, "Fixture", "Calc");
        var fields = Enumerable.Range(calc.fieldStart, calc.field_count).Select(i => m.GetStringFromIndex(m.fieldDefs[i].nameIndex)).ToArray();
        Assert.Equal(["a", "b", "c"], fields);

        var methods = Enumerable.Range(calc.methodStart, calc.method_count).Select(i => m.methodDefs[i]).ToArray();
        var names = methods.Select(x => m.GetStringFromIndex(x.nameIndex)).ToArray();
        Assert.Contains("Add", names);
        Assert.Contains("Create", names);
        Assert.Contains(".ctor", names);

        var add = methods.Single(x => m.GetStringFromIndex(x.nameIndex) == "Add");
        Assert.Equal(2, add.parameterCount);
        var paramNames = Enumerable.Range(add.parameterStart, add.parameterCount).Select(i => m.GetStringFromIndex(m.parameterDefs[i].nameIndex));
        Assert.Equal(["x", "y"], paramNames);
        Assert.Equal(Array.IndexOf(m.typeDefs, calc), add.declaringType);
    }

    [Fact]
    public void Fixture_string_literal_roundtrip()
    {
        var m = FixtureMetadata();
        var all = Enumerable.Range(0, m.stringLiterals.Length).Select(i => m.GetStringLiteralFromIndex((uint)i));
        Assert.Contains("fixture-literal-가나다", all);
    }

    [Fact]
    public void Fixture_default_values()
    {
        var m = FixtureMetadata();
        var t = Type(m, "Fixture", "WithDefaults");
        var k = Enumerable.Range(t.fieldStart, t.field_count).Single(i => m.GetStringFromIndex(m.fieldDefs[i].nameIndex) == "K");
        Assert.True(m.GetFieldDefaultValueFromIndex(k, out var dv));
        // v29+ blobs use IL2CPP's compressed int encoding (42 is stored as 0x54), decoded like Il2CppExecutor does.
        m.Position = m.GetDefaultValueFromIndex(dv.dataIndex);
        using var reader = new BinaryReader(new MemoryStream(m.ReadBytes(5)));
        Assert.Equal(42, reader.ReadCompressedInt32());
    }

    [Fact]
    public void Sample_v108_reads_all_tables()
    {
        var s = Game();
        if (s == null)
        {
            Assert.Skip("reference game sample not configured");
        }
        var m = Load(s);
        Assert.Equal(12220, m.typeDefs.Length);
        Assert.Equal(75717, m.methodDefs.Length);
        Assert.Equal(60872, m.fieldDefs.Length);
        Assert.Equal(95, m.imageDefs.Length);
        Assert.Equal(16486, m.stringLiterals.Length);
        Assert.All(m.typeDefs, t => Assert.True(t.nameIndex < m.header.stringSize));
    }
}
