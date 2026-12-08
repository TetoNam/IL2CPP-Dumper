using System.Text.RegularExpressions;
using Il2CppDumper.Browse;
using Il2CppDumper.Game;
using Il2CppDumper.Saves;
using Il2CppDumper.Tests.Browse;
using static Il2CppDumper.Tests.Samples.TestFiles;

namespace Il2CppDumper.Tests.Saves;

/// <summary>Schemas of the reference game's profiled save classes (tests naming its fields live in Tests/Local).</summary>
public class SaveSchemaTests
{
    private static readonly Lazy<(GameModel Model, string OutDir)> game = new(() => GameModelTests.BuildWithOutputs(GameOrSkip()));

    [Fact]
    public void Keys_are_unique_and_match_dump()
    {
        var dump = File.ReadAllText(game.Value.OutDir + "dump.cs");
        foreach (var root in RealSaves.SavesOrSkip().Files.Select(f => f.RootType).Distinct())
        {
            var start = Regex.Match(dump, $@"\bclass {Regex.Escape(root)} [:{{]").Index;
            Assert.True(start > 0, root);
            var end = dump.IndexOf("\n}", start, StringComparison.Ordinal);
            var keys = Regex.Matches(dump[start..end], @"\[Key\((\d+)\)\]").Select(m => int.Parse(m.Groups[1].Value)).ToList();
            Assert.Equal(keys.Order(), SaveSchemaBuilder.Build(game.Value.Model, root).Fields.Keys.Order());
        }
    }

    [Fact]
    public void Check_accepts_game_and_rejects_fixture()
    {
        var saves = RealSaves.SavesOrSkip();
        Assert.Null(SaveFormat.Check(game.Value.Model, GameLocator.Locate(RealSaves.GameRootOrSkip()), saves));
        var fixture = GameLocator.Locate(Path.GetDirectoryName(FixtureOrSkip().Binary)!);
        Assert.Equal("이 게임의 세이브 형식은 지원하지 않습니다", SaveFormat.Check(GameModelTests.Fixture(), fixture, saves));
    }

    [Fact]
    public void Missing_root_type_fails()
        => Assert.Throws<SaveFormatException>(() => SaveSchemaBuilder.Build(GameModelTests.Fixture(), TestProfile.Slot.RootType));
}
