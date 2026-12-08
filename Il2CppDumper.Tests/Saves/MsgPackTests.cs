using Il2CppDumper.Saves;

namespace Il2CppDumper.Tests.Saves;

public class MsgPackTests
{
    internal static byte[] H(string hex) => Convert.FromHexString(hex.Replace(" ", ""));

    private static string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();

    [Fact]
    public void Reads_every_format()
    {
        // [nil, false, true, 5, 200, 300, 70000, 2^32, -3, -100, -300, -70000, -2^32, 0.5f, 3.9, "ab", str8 "c", bin8 [1,2], {1: 2}, fixext1, ext8]
        var bytes = H("dc 0015 c0 c2 c3 05 cc c8 cd 012c ce 00011170 cf 0000000100000000 fd d0 9c d1 fed4 d2 fffeee90 d3 ffffffff00000000"
            + " ca 3f000000 cb 400f333333333333 a2 6162 d9 01 63 c4 02 0102 81 01 02 d4 05 aa c7 02 07 bbcc");
        var root = MsgPackReader.Read(bytes);
        Assert.Equal(MsgKind.Array, root.Kind);
        Assert.Equal(21, root.Items.Count);
        Assert.Equal((0, bytes.Length), (root.Start, root.End));
        var i = root.Items;
        Assert.Equal(MsgKind.Nil, i[0].Kind);
        Assert.False(i[1].Bool);
        Assert.True(i[2].Bool);
        Assert.Equal(new Int128[] { 5, 200, 300, 70000, 1L << 32, -3, -100, -300, -70000, -(1L << 32) }, i.Skip(3).Take(10).Select(x => x.Int));
        Assert.All(i.Skip(3).Take(10), x => Assert.Equal(MsgKind.Int, x.Kind));
        Assert.Equal(MsgKind.Float32, i[13].Kind);
        Assert.Equal(0.5, i[13].Float);
        Assert.Equal(MsgKind.Float64, i[14].Kind);
        Assert.Equal(3.9, i[14].Float);
        Assert.Equal("ab", i[15].Str);
        Assert.Equal("c", i[16].Str);
        Assert.Equal(new byte[] { 1, 2 }, i[17].Bin);
        Assert.Equal(MsgKind.Map, i[18].Kind);
        Assert.Equal(new Int128[] { 1, 2 }, i[18].Items.Select(x => x.Int));
        Assert.Equal(MsgKind.Ext, i[19].Kind);
        Assert.Equal(MsgKind.Ext, i[20].Kind);
        Assert.Equal((6, 7), (i[3].Start, i[3].End)); // the 0x05 after the 3-byte header and nil/false/true
    }

    [Theory]
    [InlineData("01 02")]
    [InlineData("dc 00")]
    [InlineData("92 01")]
    [InlineData("c1")]
    public void Trailing_or_truncated_bytes_fail(string hex)
        => Assert.Throws<SaveFormatException>(() => MsgPackReader.Read(H(hex)));

    [Fact]
    public void Unchanged_tree_writes_original_bytes()
    {
        var bytes = H("dc 0003 cd 012c 82 a1 61 cb 400f333333333333 01 92 c3 c0 cb 4000000000000000");
        Assert.Equal(bytes, MsgPackWriter.Write(MsgPackReader.Read(bytes), bytes));
    }

    [Theory]
    [InlineData("127", "7f")]
    [InlineData("128", "cc80")]
    [InlineData("255", "ccff")]
    [InlineData("256", "cd0100")]
    [InlineData("65536", "ce00010000")]
    [InlineData("4294967296", "cf0000000100000000")]
    [InlineData("-1", "ff")]
    [InlineData("-32", "e0")]
    [InlineData("-33", "d0df")]
    [InlineData("-129", "d1ff7f")]
    [InlineData("-32769", "d2ffff7fff")]
    [InlineData("-2147483649", "d3ffffffff7fffffff")]
    [InlineData("18446744073709551615", "cfffffffffffffffff")]
    public void Integer_encoding_follows_messagepack_csharp(string value, string hex)
        => Assert.Equal(hex, Hex(MsgPackWriter.Encode(MsgValue.FromInt(Int128.Parse(value)))));

    [Fact]
    public void Floats_keep_width()
    {
        Assert.Equal("cb400f333333333333", Hex(MsgPackWriter.Encode(MsgValue.FromDouble(3.9))));
        Assert.Equal("ca3f000000", Hex(MsgPackWriter.Encode(MsgValue.FromSingle(0.5f))));
        Assert.Equal("c0", Hex(MsgPackWriter.Encode(MsgValue.Nil())));
        Assert.Equal("c3", Hex(MsgPackWriter.Encode(MsgValue.FromBool(true))));
    }

    [Fact]
    public void Changed_value_only_changes_its_bytes()
    {
        var bytes = H("93 01 cd 0af0 03");
        var root = MsgPackReader.Read(bytes);
        root.Items[1].ReplaceWith(MsgValue.FromInt(5));
        Assert.Equal("930105" + "03", Hex(MsgPackWriter.Write(root, bytes)));
        Assert.True(root.Items[1].Changed);
    }

    [Fact]
    public void Container_header_grows_to_array16()
    {
        var array = H("9f" + string.Concat(Enumerable.Repeat("01", 15)));
        var a = MsgPackReader.Read(array);
        a.Items.Add(MsgValue.FromInt(2));
        a.MarkChanged();
        Assert.Equal("dc0010" + string.Concat(Enumerable.Repeat("01", 15)) + "02", Hex(MsgPackWriter.Write(a, array)));

        var map = H("8f" + string.Concat(Enumerable.Range(0, 15).Select(k => $"{k:x2}00")));
        var m = MsgPackReader.Read(map);
        m.Items.Add(MsgValue.FromInt(15));
        m.Items.Add(MsgValue.FromInt(0));
        m.MarkChanged();
        Assert.StartsWith("de0010", Hex(MsgPackWriter.Write(m, map)));
    }

    [Fact]
    public void New_container_and_strings_encode()
    {
        var a = MsgValue.NewArray();
        a.Items.Add(MsgValue.FromString("가"));
        Assert.Equal("91a3eab080", Hex(MsgPackWriter.Encode(a)));
    }
}
