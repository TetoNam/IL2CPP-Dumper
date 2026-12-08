using Il2CppDumper.Mods;
using Il2CppDumper.Tests.Samples;

namespace Il2CppDumper.Tests.Mods;

public class PatchSetTests
{
    private static ModPaths NewPaths() => new(Path.Combine(TempDir.Create(), "game"));

    private static StringEdit Str(int i, string text, string source = "직접")
        => new(i, $"orig{i}", text, source, true, new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc));

    private static CodePatch Code(string key, int offset, string hex, CodePatchKind kind = CodePatchKind.ChangeImmediate)
        => new(kind, key, offset, hex, "999", "desc", ["A$$B"], true, new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc));

    [Fact]
    public void Paths_live_under_Il2CppDumper_mods()
    {
        var p = new ModPaths(@"C:\G");
        Assert.Equal(@"C:\G\Il2CppDumper_mods", p.Root);
        Assert.Equal(@"C:\G\Il2CppDumper_mods\patches.json", p.Patches);
        Assert.Equal(@"C:\G\Il2CppDumper_mods\state.json", p.State);
        Assert.Equal(@"C:\G\Il2CppDumper_mods\backup\GameAssembly.dll", p.BackupBinary);
        Assert.Equal(@"C:\G\Il2CppDumper_mods\backup\global-metadata.dat", p.BackupMetadata);
        Assert.Equal(@"C:\G\Il2CppDumper_mods\backup\backup.json", p.BackupInfo);
    }

    [Fact]
    public void Roundtrip_keeps_everything()
    {
        var paths = NewPaths();
        var set = new PatchSet();
        set.SetString(Str(3, "한국어\n두 줄"));
        set.AddCode(Code("Fixture.Toggles::public static int Limit(int x)", 4, "83F964"));
        set.Save(paths);
        var loaded = PatchSet.Load(paths, out var warning);
        Assert.Null(warning);
        Assert.Equal(set.Strings, loaded.Strings);
        Assert.Equal(set.Code.Single() with { MethodNames = [] }, loaded.Code.Single() with { MethodNames = [] });
        Assert.Equal(set.Code.Single().MethodNames, loaded.Code.Single().MethodNames);
        Assert.Contains("\"version\": 1", File.ReadAllText(paths.Patches));
    }

    [Fact]
    public void Same_literal_replaces()
    {
        var set = new PatchSet();
        set.SetString(Str(3, "a"));
        set.SetString(Str(3, "b"));
        Assert.Equal("b", Assert.Single(set.Strings).NewText);
    }

    [Fact]
    public void Overlapping_code_is_refused()
    {
        var set = new PatchSet();
        set.AddCode(Code("K", 0, "B8000000C3", CodePatchKind.ReturnConstant)); // 0..5
        var ex = Assert.Throws<InvalidOperationException>(() => set.AddCode(Code("K", 4, "7405")));
        Assert.Equal("이미 수정한 코드와 겹칩니다", ex.Message);
        set.AddCode(Code("K", 5, "7405"));   // touching, not overlapping
        set.AddCode(Code("Other", 0, "7405")); // other method
        Assert.Equal(3, set.Code.Count);
    }

    [Fact]
    public void Remove_and_toggle()
    {
        var set = new PatchSet();
        var s = Str(1, "x");
        var c = Code("K", 0, "90");
        set.SetString(s);
        set.AddCode(c);
        set.SetEnabled(s, false);
        set.SetEnabled(c, false);
        Assert.False(set.Strings.Single().Enabled);
        Assert.False(set.Code.Single().Enabled);
        set.Remove(set.Strings.Single());
        set.Remove(set.Code.Single());
        Assert.Empty(set.Strings);
        Assert.Empty(set.Code);
    }

    [Fact]
    public void Missing_file_is_empty()
    {
        var set = PatchSet.Load(NewPaths(), out var warning);
        Assert.Null(warning);
        Assert.Empty(set.Strings);
        Assert.Empty(set.Code);
    }

    [Fact]
    public void Corrupt_patch_file_is_set_aside()
    {
        var paths = NewPaths();
        Directory.CreateDirectory(paths.Root);
        File.WriteAllText(paths.Patches, "{ broken");
        var set = PatchSet.Load(paths, out var warning);
        Assert.Empty(set.Strings);
        Assert.Contains("수정 목록 파일이 손상되어", warning);
        Assert.False(File.Exists(paths.Patches));
        Assert.Single(Directory.GetFiles(paths.Root, "patches.json.bad-*"));
    }

    [Fact]
    public void Null_entries_count_as_a_corrupt_file()
    {
        var paths = NewPaths();
        Directory.CreateDirectory(paths.Root);
        File.WriteAllText(paths.Patches, "{\"version\":1,\"strings\":[null],\"code\":[]}");
        var set = PatchSet.Load(paths, out var warning);
        Assert.Empty(set.Strings);
        Assert.Contains("수정 목록 파일이 손상되어", warning);
    }

    [Fact]
    public void Clone_is_independent()
    {
        var set = new PatchSet();
        set.SetString(new StringEdit(1, "a", "b", "직접", true, DateTime.UtcNow));
        var copy = set.Clone();
        set.Remove(set.Strings[0]);
        Assert.Single(copy.Strings);
    }
}
