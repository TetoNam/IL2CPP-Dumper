using Il2CppDumper.Browse;
using Il2CppDumper.Mods;
using Il2CppDumper.Tests.Browse;
using Il2CppDumper.Tests.Samples;
using static Il2CppDumper.Tests.Samples.TestFiles;

namespace Il2CppDumper.Tests.Mods;

public class MethodKeysTests
{
    [Fact]
    public void Keys_are_unique_for_fixture_methods()
    {
        var index = MethodKeys.Index(GameModelTests.Fixture());
        var add = Assert.Single(index["Fixture.Calc::public int Add(int x, int y)"]);
        var model = GameModelTests.Fixture();
        Assert.Equal(GameModelTests.Type(model, "Fixture.Calc").Methods.Single(m => m.Name == "Add").Rva, add);
        Assert.Single(index["Fixture.Toggles::public static int Limit(int x)"]);
    }

    [Fact]
    public void Generic_instance_keys_include_the_instance_name()
    {
        var model = GameModelTests.Fixture();
        var t = GameModelTests.Type(model, "Fixture.Generic");
        var m = t.Methods.Single(x => x.Name == "Echo");
        var g = m.GenericInstances.First(x => x.Rva != null);
        Assert.Equal($"Fixture.Generic::{m.Signature}::<{g.Name}>", MethodKeys.Of(t, m, g));
        Assert.Contains(g.Rva!.Value, MethodKeys.Index(model)[MethodKeys.Of(t, m, g)]);
    }

    [Fact]
    public void Key_survives_reloading_the_game()
    {
        var a = MethodKeys.Index(GameModelTests.Fixture());
        var (other, _) = GameModelTests.BuildWithOutputs(FixtureOrSkip());
        var b = MethodKeys.Index(other);
        Assert.Equal(a.Keys.Order(), b.Keys.Order());
    }
}

public class PeCodeSectionTests
{
    private static byte[] Image() => File.ReadAllBytes(FixtureOrSkip().Binary);

    [Fact]
    public void Read_fixture_pe()
    {
        var pe = PeCodeSection.Read(Image());
        Assert.True(pe.IsX64);
        Assert.Null(pe.CannotAddSection);
        Assert.Contains(".text", pe.SectionNames);
        Assert.True(pe.NextSectionRva > 0 && pe.NextSectionRva % pe.SectionAlignment == 0);
    }

    [Fact]
    public void Add_section_keeps_existing_bytes_and_maps_code()
    {
        var image = Image();
        var before = PeCodeSection.Read(image);
        var patched = PeCodeSection.AddSection(image, ".il2dmp", [0xC3, 0x90]);
        var after = PeCodeSection.Read(patched);
        Assert.Equal(before.SectionNames.Count + 1, after.SectionNames.Count);
        Assert.Equal(".il2dmp", after.SectionNames[^1]);
        var offset = after.RvaToFileOffset(before.NextSectionRva);
        Assert.Equal(0xC3, patched[offset]);
        Assert.Equal(0x90, patched[offset + 1]);
        Assert.True(after.IsExecutable(before.NextSectionRva));
        // Section data of the original sections is untouched (headers may change).
        var firstRaw = before.FirstSectionFileOffset;
        Assert.True(image.AsSpan(firstRaw).SequenceEqual(patched.AsSpan(firstRaw, image.Length - firstRaw)));
    }

    [Fact]
    public void Engine_still_loads_patched_pe()
    {
        var s = FixtureOrSkip();
        var root = GameCopy.CreateMinimal(s, "cave");
        var dll = Path.Combine(root, "GameAssembly.dll");
        File.WriteAllBytes(dll, PeCodeSection.AddSection(File.ReadAllBytes(dll), ".il2dmp", [0xC3]));
        var load = DumpPipeline.Load(dll, Path.Combine(root, "Game_Data", "il2cpp_data", "Metadata", "global-metadata.dat"), CliConfig(), new ConsolePrompts());
        Assert.Null(load.Error);
        var dir = TempDir.Create() + Path.DirectorySeparatorChar;
        DumpPipeline.WriteOutputs(load.Game!, dir, CliConfig());
        Assert.Equal(Baseline(s)["dump.cs"], Sha256(dir + "dump.cs"));
    }

    [Fact]
    public void Signed_pe_is_refused()
    {
        var image = Image();
        var pe = PeCodeSection.Read(image);
        BitConverter.GetBytes(0x1000u).CopyTo(image, pe.SecurityDirectoryFileOffset);     // certificate table offset
        BitConverter.GetBytes(0x10u).CopyTo(image, pe.SecurityDirectoryFileOffset + 4); // size
        Assert.Contains("서명", PeCodeSection.Read(image).CannotAddSection);
    }

    [Fact]
    public void Used_slot_after_the_section_table_is_refused()
    {
        var image = Image();
        var lfanew = BitConverter.ToInt32(image, 0x3C);
        var count = BitConverter.ToUInt16(image, lfanew + 6);
        var table = lfanew + 24 + BitConverter.ToUInt16(image, lfanew + 20);
        image[table + count * 40 + 5] = 1; // e.g. bound-import data right after the table
        Assert.Equal("이 실행 파일에는 우회 코드를 넣을 자리가 없습니다", PeCodeSection.Read(image).CannotAddSection);
    }

    [Fact]
    public void Relocations_are_read()
    {
        var pe = PeCodeSection.Read(Image());
        Assert.NotEmpty(pe.RelocationRvas);
        var any = pe.RelocationRvas.First();
        Assert.True(pe.HasRelocationIn(any - 2, 4));
        Assert.False(pe.HasRelocationIn(any + 8, 0));
    }
}
