using Il2CppDumper.Saves;

namespace Il2CppDumper.Tests.Saves;

public class SaveCodecTests
{
    private static readonly byte[] Sample = MsgPackTests.H("93 01 cd 0af0 cb 400f333333333333");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Encode_then_decode_round_trips(bool aes)
    {
        var file = SaveCodec.Encode(Sample, aes ? TestProfile.Key : null);
        var decoded = SaveCodec.Decode(file, aes ? TestProfile.Key : null);
        Assert.Equal(Sample, decoded.MsgPack);
        Assert.False(decoded.ChecksumMismatch);
        if (!aes)
        {
            Assert.Equal(new byte[] { 0x78, 0x9C }, file[..2]);
        }
    }

    [Fact]
    public void Wrong_key_or_garbage_fails_with_korean_message()
    {
        var garbage = Enumerable.Range(0, 32).Select(i => (byte)(i * 37 + 11)).ToArray();
        var ex = Assert.Throws<SaveFormatException>(() => SaveCodec.Decode(garbage, TestProfile.Key));
        Assert.Equal("세이브를 풀지 못했습니다(게임이 업데이트되어 암호가 바뀌었을 수 있음)", ex.Message);
        Assert.Throws<SaveFormatException>(() => SaveCodec.Decode([1, 2, 3], null));
    }

    [Fact]
    public void Bad_adler_is_flagged_not_rejected()
    {
        var file = SaveCodec.Encode(Sample, null);
        file[^1] ^= 0x55;
        var decoded = SaveCodec.Decode(file, null);
        Assert.True(decoded.ChecksumMismatch);
        Assert.Equal(Sample, decoded.MsgPack);
    }

    [Fact]
    public void Extra_bytes_after_checksum_fail()
    {
        var file = SaveCodec.Encode(Sample, null);
        Assert.Throws<SaveFormatException>(() => SaveCodec.Decode([.. file, 0], null));
    }

    // ---------------------------------------------------------------- real saves (copies)

    [Fact]
    public void Real_saves_decode_and_parse()
    {
        var dir = RealSaves.CopyOrSkip();
        var files = RealSaves.Files(dir).ToList();
        Assert.NotEmpty(files);
        foreach (var (spec, path) in files)
        {
            var root = MsgPackReader.Read(SaveCodec.Decode(File.ReadAllBytes(path), spec.Key).MsgPack);
            Assert.Equal(MsgKind.Array, root.Kind);
            Assert.True(root.Items.Count > 0, $"{spec.FileName}: {root.Items.Count}");
        }
    }

    [Fact]
    public void Real_scalars_reencode_to_identical_bytes()
    {
        var dir = RealSaves.CopyOrSkip();
        var checkedCount = 0;
        foreach (var (spec, path) in RealSaves.Files(dir))
        {
            var bytes = SaveCodec.Decode(File.ReadAllBytes(path), spec.Key).MsgPack;
            foreach (var v in Walk(MsgPackReader.Read(bytes)).Where(v => v.Kind is MsgKind.Int or MsgKind.Float32 or MsgKind.Float64 or MsgKind.Bool or MsgKind.Nil))
            {
                Assert.Equal(Convert.ToHexString(bytes, v.Start, v.End - v.Start), Convert.ToHexString(MsgPackWriter.Encode(Fresh(v))));
                checkedCount++;
            }
        }
        Assert.True(checkedCount > 100);
    }

    [Fact]
    public void Real_saves_rewrite_unchanged()
    {
        var dir = RealSaves.CopyOrSkip();
        foreach (var (spec, path) in RealSaves.Files(dir))
        {
            var bytes = SaveCodec.Decode(File.ReadAllBytes(path), spec.Key).MsgPack;
            Assert.Equal(bytes, SaveCodec.Decode(SaveCodec.Encode(bytes, spec.Key), spec.Key).MsgPack);
        }
    }

    internal static IEnumerable<MsgValue> Walk(MsgValue v)
    {
        yield return v;
        foreach (var child in v.Items ?? [])
        {
            foreach (var x in Walk(child))
            {
                yield return x;
            }
        }
    }

    /// <summary>The same scalar as a value made in memory, so the writer must encode it rather than copy it.</summary>
    private static MsgValue Fresh(MsgValue v) => v.Kind switch
    {
        MsgKind.Int => MsgValue.FromInt(v.Int),
        MsgKind.Float32 => MsgValue.FromSingle((float)v.Float),
        MsgKind.Float64 => MsgValue.FromDouble(v.Float),
        MsgKind.Bool => MsgValue.FromBool(v.Bool),
        _ => MsgValue.Nil(),
    };
}
