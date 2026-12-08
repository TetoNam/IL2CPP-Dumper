using Il2CppDumper.Live;
using Il2CppDumper.Saves;
using Il2CppDumper.Tests.Browse;

namespace Il2CppDumper.Tests.Live;

[Collection(FixtureHoldCollection.Name)]
public class ObjectPathTests(HoldSession s) : IClassFixture<HoldSession>
{
    private static readonly PathStep[] ById = [new StaticField("Fixture.HoldRoot", null), new DictionaryValue("byId", "currentId")];

    [Fact]
    public void Follows_static_dictionary_path()
    {
        var objects = new LiveObjects(s.Runtime);
        var (address, failed) = ObjectPath.Follow(s.Runtime, objects, ById);
        Assert.Null(failed);
        Assert.Equal("102", LiveObjectsTests.V(objects.ReadObject(address!.Value), "id").Text);
    }

    [Fact]
    public void Static_reference_then_field_path()
    {
        var objects = new LiveObjects(s.Runtime);
        var (address, failed) = ObjectPath.Follow(s.Runtime, objects, [new StaticField("Fixture.HoldRoot", "first")]);
        Assert.Null(failed);
        Assert.Equal("101", LiveObjectsTests.V(objects.ReadObject(address!.Value), "id").Text);
    }

    [Fact]
    public void ProgressData_on_fixture_says_no_slot()
    {
        var error = ProgressData.Find(s.Runtime, new LiveObjects(s.Runtime), Il2CppDumper.Tests.Saves.TestProfile.Profile.Progress!, out var address);
        Assert.StartsWith("진행 중인 슬롯이 없습니다(게임에서 슬롯을 불러온 뒤 새로 고침)", error);
        Assert.Equal(0UL, address);
    }

    [Fact]
    public void Progress_fields_are_labelled_with_save_keys()
    {
        var schema = new SaveSchema("T", new Dictionary<int, SaveField> { [2030] = new(2030, "コイン数", SaveType.Simple(SaveKind.Integer, "int")) });
        Assert.Equal(2030, ProgressData.KeysByName(schema)["コイン数"]);
    }
}

[Collection(FixtureHoldCollection.Name)]
public class ObjectPathWriteTests
{
    [Fact]
    public void Missing_key_reports_step()
    {
        using var hold = FixtureHold.Start();
        using var p = GameProcess.Open(hold.Process.Id);
        var model = GameModelTests.Fixture();
        var rt = LiveRuntime.Create(p, p.Modules().Single(m => m.Name.Equals("GameAssembly.dll", StringComparison.OrdinalIgnoreCase)).Base, model, model.Symbols.Script);
        var objects = new LiveObjects(rt);
        Assert.Null(rt.FindClass("Fixture.HoldRoot", out var root));
        Assert.Null(objects.Write(LiveObjectsTests.V(objects.ReadStatics(root), "currentId"), "999"));
        var (address, failed) = ObjectPath.Follow(rt, objects, [new StaticField("Fixture.HoldRoot", null), new DictionaryValue("byId", "currentId")]);
        Assert.Null(address);
        Assert.StartsWith("DictionaryValue", failed);
    }
}
