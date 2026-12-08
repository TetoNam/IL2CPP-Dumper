namespace Il2CppDumper.Tests.V108;

public class V108ReaderTests
{
    // (size, count) per section in header order, measured on the Unity 6000.6 sample (see plan "format summary").
    internal static readonly (int Size, int Count)[] SampleSections =
    [
        (65948, 16487), (479637, 16486), (1799257, 88954), (2574, 117), (263220, 13161), (2271510, 75717),
        (24780, 2478), (85160, 10645), (101088, 101088), (26280, 3285), (765640, 76564), (608720, 60872),
        (49840, 3560), (2258, 1129), (19746, 2194), (19032, 4758), (7710, 3855), (439396, 109849),
        (67176, 11196), (769860, 12220), (0, 0), (5130, 95), (6460, 95), (2016, 504), (2356, 589),
        (945296, 945295), (219008, 27376), (23814, 11907), (31008, 3876), (0, 0), (0, 0), (12296, 3074),
        (847032, 141172), (175104, 29184), (6672, 834), (905910, 90591), (170088, 14174), (151434, 75717),
        (22140, 1845), (65680, 13136), (58, 29),
    ];

    internal static MetadataSection[] SampleSectionTable()
    {
        var offset = 500u;
        var list = new List<MetadataSection>();
        foreach (var (size, count) in SampleSections)
        {
            list.Add(new MetadataSection(offset, (uint)size, (uint)count));
            offset += (uint)size;
        }
        return list.ToArray();
    }

    [Fact]
    public void Section_enum_matches_header_order()
    {
        Assert.Equal(41, Enum.GetValues<V108Section>().Length);
        Assert.Equal(0, (int)V108Section.StringLiterals);
        Assert.Equal(19, (int)V108Section.TypeDefinitions);
        Assert.Equal(40, (int)V108Section.StaticConstructorTypeIndices);
    }

    [Fact]
    public void IndexSize_thresholds()
    {
        Assert.Equal(1, MetadataV108Layout.IndexSize(255));
        Assert.Equal(2, MetadataV108Layout.IndexSize(256));
        Assert.Equal(2, MetadataV108Layout.IndexSize(65535));
        Assert.Equal(4, MetadataV108Layout.IndexSize(65536));
    }

    [Fact]
    public void ReadIndex_max_value_is_minus_one()
    {
        byte[] data = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFE];
        var c = new V108Cursor(data, 0);
        Assert.Equal(-1, c.Index(1));
        Assert.Equal(-1, c.Index(2));
        Assert.Equal(-1, c.Index(4));
        Assert.Equal(254, c.Index(1));
        Assert.Equal(8, c.Position);
    }

    [Fact]
    public void ReadIndex_little_endian_values()
    {
        byte[] data = [0x34, 0x12, 0x78, 0x56, 0x34, 0x12];
        var c = new V108Cursor(data, 0);
        Assert.Equal(0x1234, c.Index(2));
        Assert.Equal(0x12345678, c.Index(4));
    }

    [Fact]
    public void ComputeWidths_on_sample_strides()
    {
        var w = MetadataV108Layout.ComputeWidths(SampleSectionTable());
        Assert.Equal(2, w.TypeIndex);
        Assert.Equal(4, w.MethodIndex);
        Assert.Equal(2, w.TypeDefinitionIndex);
        Assert.Equal(2, w.GenericInstIndex);
        Assert.Equal(4, w.GenericMethodIndex);
        Assert.Equal(2, w.InterfacesIndex);
        Assert.Equal(1, w.EventIndex);
        Assert.Equal(4, w.ParameterIndex);
        Assert.Equal(2, w.FieldIndex);
        Assert.Equal(2, w.GenericContainerIndex);
        Assert.Equal(2, w.AdjustorThunkIndex);
    }

    [Fact]
    public void Empty_section_yields_empty_array()
    {
        Assert.Equal(0, MetadataV108Layout.Stride(new MetadataSection(100, 0, 0)));
        Assert.Equal(10, MetadataV108Layout.Stride(new MetadataSection(100, 100, 10)));
    }
}
