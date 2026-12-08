namespace Il2CppDumper.Tests.V108;

public class V108ConsistencyTests
{
    private static IndexWidths Widths(int typeIndex, int genericInst) =>
        new(typeIndex, 2, 2, 2, 2, 2, 1, 2, 2, 2, 2, 4, genericInst, 4, 2);

    [Fact]
    public void Consistent_widths_give_no_error()
    {
        Assert.Null(MetadataV108Layout.CheckBinaryCounts(Widths(2, 2), typesCount: 10007, genericInstsCount: 3000));
    }

    [Fact]
    public void TypeIndex_width_mismatch_is_an_error()
    {
        var error = MetadataV108Layout.CheckBinaryCounts(Widths(2, 2), typesCount: 70000, genericInstsCount: 3000);
        Assert.NotNull(error);
        Assert.Contains("typeIndex", error);
    }

    [Fact]
    public void GenericInst_width_mismatch_is_an_error()
    {
        var error = MetadataV108Layout.CheckBinaryCounts(Widths(2, 2), typesCount: 10007, genericInstsCount: 100);
        Assert.NotNull(error);
        Assert.Contains("genericInstIndex", error);
    }

    [Theory]
    [InlineData(0x400052EDu, 10614)] // MethodDef (usage 2), real SerializeField ctor token from the fixture
    [InlineData(0x40000001u, 0)]
    public void Attribute_ctor_methoddef_decodes(uint raw, int expected)
    {
        Assert.Equal(expected, CustomAttributeDataReader.DecodeCtorIndexV108(raw, _ => -99));
    }

    [Fact]
    public void Attribute_ctor_methodref_resolves_through_specs()
    {
        // usage 5 (MethodRef) index 3 -> spec lookup
        Assert.Equal(77, CustomAttributeDataReader.DecodeCtorIndexV108((5u << 29) | (3u << 1) | 1, i => i == 3 ? 77 : -1));
    }

    [Theory]
    [InlineData(0x00000001u)] // Invalid / NoData
    [InlineData(0x20000007u)] // TypeInfo
    [InlineData(0xC0000003u)] // FieldRva
    public void Attribute_ctor_other_usage_is_rejected(uint raw)
    {
        Assert.Throws<InvalidDataException>(() => CustomAttributeDataReader.DecodeCtorIndexV108(raw, _ => 0));
    }
}
