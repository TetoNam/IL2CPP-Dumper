using System.Diagnostics;
using Il2CppDumper.Browse;
using static Il2CppDumper.Tests.Samples.TestFiles;

namespace Il2CppDumper.Tests.Browse;

public class SearchIndexTests
{
    private static readonly Lazy<SearchIndex> fixture = new(() => SearchIndex.Build(GameModelTests.Fixture()));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_query_returns_nothing(string q) => Assert.Empty(fixture.Value.Search(q));

    [Fact]
    public void Finds_type_case_insensitively()
    {
        var hits = fixture.Value.Search("calc");
        Assert.Contains(hits, h => h.Kind == HitKind.Type && h.Text == "Fixture.Calc" && h.MemberIndex == -1);
    }

    [Fact]
    public void Finds_string_literal_with_hangul()
    {
        var hits = fixture.Value.Search("가나다");
        var hit = Assert.Single(hits, h => h.Kind == HitKind.String);
        Assert.Equal("fixture-literal-가나다", hit.Text);
        Assert.Equal(-1, hit.TypeDefIndex);
        Assert.Equal("fixture-literal-가나다", GameModelTests.Fixture().Strings[hit.MemberIndex].Value);
    }

    [Fact]
    public void Exact_match_ranks_first()
    {
        var methods = fixture.Value.Search("Add").Where(h => h.Kind == HitKind.Method).ToList();
        Assert.NotEmpty(methods);
        Assert.Equal("Add", methods[0].Text);
    }

    [Fact]
    public void Kinds_come_in_fixed_order()
    {
        var kinds = fixture.Value.Search("a").Select(h => h.Kind).ToList();
        Assert.Equal(kinds.OrderBy(k => k).ToList(), kinds);
    }

    [Fact]
    public void Limit_applies_per_kind()
    {
        var hits = fixture.Value.Search("e", limitPerKind: 3);
        Assert.All(hits.GroupBy(h => h.Kind), g => Assert.True(g.Count() <= 3));
    }

    [Fact]
    public void Game_search_is_fast()
    {
        var s = GameOrSkip();
        var (model, _) = GameModelTests.BuildWithOutputs(s);
        var index = SearchIndex.Build(model);
        index.Search("Save");
        var times = new List<long>();
        for (var i = 0; i < 5; i++)
        {
            var sw = Stopwatch.StartNew();
            Assert.NotEmpty(index.Search("Save"));
            times.Add(sw.ElapsedMilliseconds);
        }
        times.Sort();
        TestContext.Current.SendDiagnosticMessage($"game search 'Save' median {times[2]} ms");
        Assert.True(times[2] < 200, $"median {times[2]} ms");
    }
}
