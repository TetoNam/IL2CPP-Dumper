using System.Diagnostics;
using Il2CppDumper.Mods;
using Il2CppDumper.Tests.Samples;
using static Il2CppDumper.Tests.Samples.TestFiles;

namespace Il2CppDumper.Tests.Mods;

public class MetadataStringWriterTests
{
    private const string Literal = "fixture-literal-가나다";
    private const string Longer = "바뀐 문자열입니다 — 한국어로 더 길게";

    private static byte[] FixtureBytes() => File.ReadAllBytes(FixtureOrSkip().Metadata);

    private static int IndexOf(IReadOnlyList<string> all, string value) => all.ToList().IndexOf(value);

    [Fact]
    public void No_edits_returns_identical_bytes()
    {
        var bytes = FixtureBytes();
        Assert.Equal(bytes, MetadataStringWriter.Rewrite(bytes, new Dictionary<int, string>()));
    }

    [Fact]
    public void Edited_literals_change_and_others_do_not()
    {
        var bytes = FixtureBytes();
        var before = MetadataStringWriter.ReadAll(bytes);
        var target = IndexOf(before, Literal);
        Assert.True(target >= 0);
        var shorter = Enumerable.Range(0, before.Count).First(i => i != target && before[i].Length > 10);
        var empty = Enumerable.Range(0, before.Count).First(i => i != target && i != shorter && before[i].Length > 0);
        var multi = Enumerable.Range(0, before.Count).First(i => i != target && i != shorter && i != empty && before[i].Length > 0);
        var edits = new Dictionary<int, string> { [target] = Longer, [shorter] = "짧게", [empty] = "", [multi] = "첫 줄\n둘째 줄" };

        var after = MetadataStringWriter.Rewrite(bytes, edits);
        var read = MetadataStringWriter.ReadAll(after);
        Assert.Equal(before.Count, read.Count);
        for (var i = 0; i < before.Count; i++)
        {
            Assert.Equal(edits.TryGetValue(i, out var e) ? e : before[i], read[i]);
        }
        var metadata = new Metadata(new MemoryStream(after));
        foreach (var (i, text) in edits)
        {
            Assert.Equal(text, metadata.GetStringLiteralFromIndex((uint)i));
        }
    }

    [Fact]
    public void Only_table_and_header_entry_change_before_old_end()
    {
        var bytes = FixtureBytes();
        var target = IndexOf(MetadataStringWriter.ReadAll(bytes), Literal);
        var after = MetadataStringWriter.Rewrite(bytes, new Dictionary<int, string> { [target] = Longer });
        var tableOffset = BitConverter.ToUInt32(bytes, 8);
        var tableSize = BitConverter.ToUInt32(bytes, 12);
        bool Allowed(int i) => (i >= tableOffset && i < tableOffset + tableSize) || (i >= 20 && i < 28); // section 1 offset + size
        var changed = Enumerable.Range(0, bytes.Length).Where(i => bytes[i] != after[i] && !Allowed(i)).Take(5).ToList();
        Assert.Empty(changed);
        Assert.Equal(BitConverter.ToUInt32(bytes, 28), BitConverter.ToUInt32(after, 28)); // section 1 count unchanged
        Assert.True(after.Length > bytes.Length);
    }

    [Fact]
    public void Engine_still_loads_and_dumps()
    {
        var s = FixtureOrSkip();
        var bytes = File.ReadAllBytes(s.Metadata);
        var target = IndexOf(MetadataStringWriter.ReadAll(bytes), Literal);
        var root = GameCopy.CreateMinimal(s, "rewritten");
        var meta = Path.Combine(root, "Game_Data", "il2cpp_data", "Metadata", "global-metadata.dat");
        File.WriteAllBytes(meta, MetadataStringWriter.Rewrite(bytes, new Dictionary<int, string> { [target] = Longer }));
        var load = DumpPipeline.Load(Path.Combine(root, "GameAssembly.dll"), meta, CliConfig(), new ConsolePrompts());
        Assert.Null(load.Error);
        var dir = TempDir.Create() + Path.DirectorySeparatorChar;
        DumpPipeline.WriteOutputs(load.Game!, dir, CliConfig());
        Assert.Equal(Baseline(s)["dump.cs"], Sha256(dir + "dump.cs"));
        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(dir + "stringliteral.json")); // non-ASCII is escaped
        Assert.Contains(json.RootElement.EnumerateArray(), e => e.GetProperty("value").GetString() == Longer);
    }

    [Fact]
    public void Out_of_range_index_throws()
    {
        var bytes = FixtureBytes();
        var count = MetadataStringWriter.ReadAll(bytes).Count;
        Assert.Throws<ArgumentOutOfRangeException>(() => MetadataStringWriter.Rewrite(bytes, new Dictionary<int, string> { [count] = "x" }));
    }

    [Fact]
    public void Non_v108_is_not_supported()
    {
        var bytes = File.ReadAllBytes(FakeMetadata(29));
        var ex = Assert.Throws<NotSupportedException>(() => MetadataStringWriter.ReadAll(bytes));
        Assert.Equal("이 버전은 아직 수정을 지원하지 않습니다", ex.Message);
    }

    [Fact]
    public void Rewrite_all_game_literals_is_fast()
    {
        var bytes = File.ReadAllBytes(GameOrSkip().Metadata);
        var all = MetadataStringWriter.ReadAll(bytes);
        var edits = Enumerable.Range(0, all.Count).ToDictionary(i => i, i => "[KO] " + all[i]);
        var sw = Stopwatch.StartNew();
        var after = MetadataStringWriter.Rewrite(bytes, edits);
        var elapsed = sw.ElapsedMilliseconds;
        var read = MetadataStringWriter.ReadAll(after);
        Assert.True(elapsed < 2000, $"{elapsed} ms");
        Assert.Equal(edits.Values, read);
    }
}
