using System.Text;
using Il2CppDumper.Mods;
using Il2CppDumper.Tests.Samples;

namespace Il2CppDumper.Tests.Mods;

public class TranslationCsvTests
{
    private static readonly string[] Originals =
    [
        "お兄ちゃん、おはよう。",
        "p161_出力_物理_頭髪",
        "a,\"b\"\nc",
        "{0}さんの番です",
        "btnGroup_お触タオル",
    ];

    private static string NewCsv() => Path.Combine(TempDir.Create("csv"), "ko.csv");

    private static void Export(string path, bool includeInternal = false, Func<int, string>? current = null)
        => TranslationCsv.Export(path, Originals, current ?? (_ => ""), i => i == 0 ? "Fixture.Talk.Morning" : "", includeInternal);

    /// <summary>Rewrites the 번역 column of the rows whose index is in <paramref name="translations"/>.</summary>
    private static void Fill(string path, IReadOnlyDictionary<int, string> translations)
    {
        var rows = TranslationCsv.ReadRows(path);
        var sb = new StringBuilder("index,구분,원문,번역,쓰는 곳\r\n");
        foreach (var r in rows)
        {
            var t = translations.TryGetValue(r.Index, out var v) ? v : r.Translation;
            sb.Append(r.Index).Append(',').Append(r.IsInternal ? "내부 이름" : "대사").Append(',')
              .Append(TranslationCsv.Quote(r.Original)).Append(',').Append(TranslationCsv.Quote(t)).Append(',').Append(TranslationCsv.Quote(r.UsedBy)).Append("\r\n");
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    [Fact]
    public void Export_writes_bom_header_and_dialogue_only_by_default()
    {
        var path = NewCsv();
        Export(path);
        var bytes = File.ReadAllBytes(path);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        Assert.StartsWith("index,구분,원문,번역,쓰는 곳\r\n", Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3));
        var rows = TranslationCsv.ReadRows(path);
        Assert.Equal([0, 2, 3], rows.Select(r => r.Index));
        Assert.Equal("Fixture.Talk.Morning", rows[0].UsedBy);
    }

    [Fact]
    public void Internal_names_are_included_on_request()
    {
        var path = NewCsv();
        Export(path, includeInternal: true);
        var rows = TranslationCsv.ReadRows(path);
        Assert.Equal(5, rows.Count);
        Assert.True(rows.Single(r => r.Index == 1).IsInternal);
        Assert.True(rows.Single(r => r.Index == 4).IsInternal);
    }

    [Fact]
    public void Export_then_import_unchanged_gives_no_edits()
    {
        var path = NewCsv();
        Export(path);
        var result = TranslationCsv.Import(path, Originals);
        Assert.Empty(result.Edits);
        Assert.Empty(result.SkippedMismatch);
    }

    [Fact]
    public void Filled_translation_becomes_edit()
    {
        var path = NewCsv();
        Export(path);
        Fill(path, new Dictionary<int, string> { [0] = "오빠, 좋은 아침." });
        var edit = Assert.Single(TranslationCsv.Import(path, Originals).Edits);
        Assert.Equal(0, edit.LiteralIndex);
        Assert.Equal(Originals[0], edit.Original);
        Assert.Equal("오빠, 좋은 아침.", edit.NewText);
        Assert.Equal("ko.csv", edit.Source);
        Assert.True(edit.Enabled);
    }

    [Fact]
    public void Current_edits_are_exported_in_the_translation_column()
    {
        var path = NewCsv();
        Export(path, current: i => i == 0 ? "좋은 아침" : "");
        Assert.Equal("좋은 아침", TranslationCsv.ReadRows(path)[0].Translation);
    }

    [Fact]
    public void Mismatched_original_is_skipped()
    {
        var path = NewCsv();
        Export(path);
        Fill(path, new Dictionary<int, string> { [0] = "번역" });
        var changed = Originals.ToArray();
        changed[0] = "業者の更新で変わった";
        var result = TranslationCsv.Import(path, changed);
        Assert.Empty(result.Edits);
        Assert.Equal([0], result.SkippedMismatch);
    }

    [Fact]
    public void Quotes_commas_and_newlines_roundtrip()
    {
        var path = NewCsv();
        Export(path);
        Fill(path, new Dictionary<int, string> { [2] = "가,\"나\"\n다" });
        var edit = Assert.Single(TranslationCsv.Import(path, Originals).Edits);
        Assert.Equal(Originals[2], edit.Original);
        Assert.Equal("가,\"나\"\n다", edit.NewText);
    }

    [Fact]
    public void Placeholder_difference_is_warned()
    {
        var path = NewCsv();
        Export(path);
        Fill(path, new Dictionary<int, string> { [3] = "님의 차례입니다" });
        var result = TranslationCsv.Import(path, Originals);
        Assert.Single(result.Edits);
        Assert.Equal([3], result.PlaceholderWarnings);
        Assert.True(Placeholders.Differ("{0}さん", "님"));
        Assert.False(Placeholders.Differ("{0}さん[r]<color=red>", "<color=red>{0}님[r]"));
    }

    [Fact]
    public void Import_rejects_non_utf8_csv()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var path = NewCsv();
        File.WriteAllText(path, "index,구분,원문,번역,쓰는 곳\r\n0,대사,원문,번역,\r\n", Encoding.GetEncoding(949));
        var ex = Assert.Throws<InvalidDataException>(() => TranslationCsv.Import(path, Originals));
        Assert.Equal("CSV가 UTF-8이 아닙니다. 엑셀에서 'CSV UTF-8(쉼표로 분리)'로 저장하세요.", ex.Message);
    }

    [Fact]
    public void Wrong_header_is_rejected()
    {
        var path = NewCsv();
        File.WriteAllText(path, "a,b\r\n1,2\r\n", new UTF8Encoding(true));
        Assert.Equal("번역 CSV 형식이 아닙니다", Assert.Throws<InvalidDataException>(() => TranslationCsv.Import(path, Originals)).Message);
    }

    [Theory]
    [InlineData("p161_出力_物理_頭髪", true)]
    [InlineData("btnGroup_お触タオル", true)]
    [InlineData("ReInit画面Ui: {0}", true)]
    [InlineData("SaveData", true)]
    [InlineData("お兄ちゃん、おはよう。", false)]
    [InlineData("え…これって…", false)]
    [InlineData("오빠 안녕", false)]
    public void Classifier_separates_dialogue_from_internal_names(string s, bool isInternal)
        => Assert.Equal(isInternal, LiteralClassifier.IsInternalName(s));
}
