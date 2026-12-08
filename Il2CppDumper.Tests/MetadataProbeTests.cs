using Il2CppDumper.Tests.Samples;

namespace Il2CppDumper.Tests;

public class MetadataProbeTests
{
    private static byte[] Build(int version, int length, params uint[] headerWords)
    {
        var bytes = new byte[length];
        BitConverter.GetBytes(0xFAB11BAFu).CopyTo(bytes, 0);
        BitConverter.GetBytes(version).CopyTo(bytes, 4);
        for (var i = 0; i < headerWords.Length; i++)
        {
            BitConverter.GetBytes(headerWords[i]).CopyTo(bytes, 8 + i * 4);
        }
        return bytes;
    }

    // header = 8 + 3*12 = 44 bytes; sections chain 44 -> Align4(54)=56 -> 64, file length 64
    private static byte[] TripleV108() => Build(108, 64, 44, 10, 10, 56, 8, 2, 64, 0, 0);

    [Fact]
    public void Probe_detects_triple_layout()
    {
        var info = MetadataProbe.Probe(TripleV108());
        Assert.Equal(108, info.Version);
        Assert.Equal(HeaderLayout.OffsetSizeCount, info.Layout);
        Assert.Equal(3, info.Sections.Count);
        Assert.Equal(new MetadataSection(56, 8, 2), info.Sections[1]);
    }

    [Fact]
    public void Probe_detects_pair_layout()
    {
        var info = MetadataProbe.Probe(Build(29, 32, 24, 4, 28, 4));
        Assert.Equal(29, info.Version);
        Assert.Equal(HeaderLayout.OffsetSize, info.Layout);
        Assert.Equal(2, info.Sections.Count);
        Assert.Equal(new MetadataSection(28, 4, 0), info.Sections[1]);
    }

    [Fact]
    public void Probe_pair_layout_with_triple_divisible_header()
    {
        // 3 pairs -> header 32 bytes, (32-8) % 12 == 0, but the words do not chain as triples
        var info = MetadataProbe.Probe(Build(31, 44, 32, 4, 36, 4, 40, 4));
        Assert.Equal(HeaderLayout.OffsetSize, info.Layout);
        Assert.Equal(3, info.Sections.Count);
    }

    [Fact]
    public void Probe_rejects_bad_magic()
    {
        Assert.Throws<InvalidDataException>(() => MetadataProbe.Probe(new byte[64]));
    }

    [Fact]
    public void Probe_reads_file_under_unicode_path()
    {
        var dir = TempDir.Create("テスト テスト");
        var path = Path.Combine(dir, "global-metadata.dat");
        File.WriteAllBytes(path, TripleV108());
        Assert.Equal(108, MetadataProbe.ProbeFile(path).Version);
    }

    [Fact]
    public void Real_v108_sample_probe()
    {
        var sample = SampleSet.Load().FirstOrDefault(s => s.Expect == "unsupported");
        if (sample == null)
        {
            Assert.Skip("No 'unsupported' (v108) sample");
        }
        var info = MetadataProbe.ProbeFile(sample.Metadata);
        Assert.Equal(108, info.Version);
        Assert.Equal(HeaderLayout.OffsetSizeCount, info.Layout);
        Assert.Equal(41, info.Sections.Count);
        Assert.Equal(new MetadataSection(0x1F4, 0x1019C, 16487), info.Sections[0]);
    }

    [Fact]
    public void Probe_accepts_a_section_moved_to_the_end()
    {
        // Game file edits append a new string literal data block and point section 1 at it; libil2cpp only reads offsets.
        var bytes = File.ReadAllBytes(Il2CppDumper.Tests.Samples.TestFiles.FixtureOrSkip().Metadata);
        var all = Il2CppDumper.Mods.MetadataStringWriter.ReadAll(bytes);
        var moved = Il2CppDumper.Mods.MetadataStringWriter.Rewrite(bytes, new Dictionary<int, string> { [0] = all[0] + "!" });
        var info = MetadataProbe.Probe(moved);
        Assert.Equal(HeaderLayout.OffsetSizeCount, info.Layout);
        Assert.Equal(41, info.Sections.Count);
    }
}
