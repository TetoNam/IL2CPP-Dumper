using Il2CppDumper.Saves;

namespace Il2CppDumper.Tests.Saves;

/// <summary>A hand-made schema and save shaped like the game's slot data.</summary>
internal static class SyntheticSave
{
    public static readonly SaveType Int32 = SaveType.Integer("int", int.MinValue, int.MaxValue);
    public static readonly SaveType Dbl = SaveType.Simple(SaveKind.Double, "double");
    public static readonly SaveType Str = SaveType.Simple(SaveKind.String, "string");
    public static readonly SaveType Bytes = SaveType.Simple(SaveKind.Bytes, "byte[]");

    public static SaveType Nullable(SaveType t) => new(SaveKind.Nullable, $"Nullable<{t.Display}>", 0, 0, [t], null, null);

    public static SaveType Enum(bool flags = false) => new(SaveKind.Enum, "Kind", int.MinValue, int.MaxValue, [],
        new EnumInfo("Kind", [("A", 1), ("B", 2), ("C", 3), ("V", 22)], flags), null);

    public static SaveType Set(SaveType t) => new(SaveKind.Set, $"HashSet<{t.Display}>", 0, 0, [t], null, null);

    public static SaveType Map(SaveType k, SaveType v) => new(SaveKind.Dictionary, $"Dictionary<{k.Display}, {v.Display}>", 0, 0, [k, v], null, null);

    public const int Length = 2101;

    public static SaveSchema Schema(bool flags = false) => new("Test.Data", new Dictionary<int, SaveField>
    {
        [0] = new(0, "SaveDataCreateTime", Dbl),
        [1] = new(1, "count", Int32),
        [3] = new(3, "name", Str),
        [5] = new(5, "thumbnail", Bytes),
        [2002] = new(2002, "day", Nullable(Int32)),
        [2030] = new(2030, "コイン数", Nullable(Int32)),
        [2040] = new(2040, "体力", Nullable(Dbl)),
        [2050] = new(2050, "kind", Enum(flags)),
        [2070] = new(2070, "skills", Set(Enum(flags))),
        [2090] = new(2090, "shop", Map(Enum(flags), Int32)),
        [2100] = new(2100, "empty", Map(Enum(flags), Int32)),
        [2500] = new(2500, "future", Int32),
    });

    /// <summary>Key 1 holds a string (type mismatch); index 7 has a value but no field.</summary>
    public static byte[] Bytes0()
    {
        var root = MsgValue.NewArray();
        for (var i = 0; i < Length; i++)
        {
            root.Items.Add(MsgValue.Nil());
        }
        root.Items[0] = MsgValue.FromDouble(1795771131.0);
        root.Items[1] = MsgValue.FromString("x");
        root.Items[3] = MsgValue.FromString("이름");
        var thumb = MsgPackReader.Read([0xc4, 0x02, 0xff, 0xd8]);
        root.Items[5] = thumb;
        root.Items[7] = MsgValue.FromInt(9);
        root.Items[2002] = MsgValue.FromInt(3);
        root.Items[2030] = MsgValue.FromInt(2800);
        root.Items[2040] = MsgValue.FromDouble(3.9);
        root.Items[2050] = MsgValue.FromInt(2);
        var skills = MsgValue.NewArray();
        skills.Items.Add(MsgValue.FromInt(1));
        skills.Items.Add(MsgValue.FromInt(22));
        root.Items[2070] = skills;
        var shop = MsgValue.NewMap();
        shop.Items.Add(MsgValue.FromInt(1));
        shop.Items.Add(MsgValue.FromInt(5));
        root.Items[2090] = shop;
        return MsgPackWriter.Encode(root);
    }
}

public class SaveDocumentTests
{
    private static (SaveDocument Doc, byte[] Original) Open(bool flags = false)
    {
        var bytes = SyntheticSave.Bytes0();
        return (SaveDocument.Load(bytes, SyntheticSave.Schema(flags)), bytes);
    }

    private static SaveItem F(SaveDocument d, int key) => d.Field(key);

    /// <summary>Indexes where two buffers of equal length differ.</summary>
    private static List<int> Diff(byte[] a, byte[] b) => Enumerable.Range(0, Math.Min(a.Length, b.Length)).Where(i => a[i] != b[i]).ToList();

    [Fact]
    public void Items_are_named_and_typed()
    {
        var (d, _) = Open();
        Assert.Equal("2030  コイン数", F(d, 2030).Label);
        Assert.Equal("2800", F(d, 2030).ValueText);
        Assert.Equal("Nullable<int>", F(d, 2030).Type.Display);
        Assert.Equal("(없음)", F(d, 2100).ValueText);
        Assert.Equal("B (2)", F(d, 2050).ValueText);
        Assert.Equal("2개", F(d, 2070).ValueText);
        Assert.Equal(["A (1)", "V (22)"], F(d, 2070).Children.Select(c => c.Label));
        Assert.Equal("A (1)", Assert.Single(F(d, 2090).Children).Label);
        Assert.Equal("5", F(d, 2090).Children[0].ValueText);
        Assert.Contains(d.Items, i => i.Label == "7  (이름 없음 #7)");
        Assert.Equal(d.Items.Select(i => i.Key).Order(), d.Items.Select(i => i.Key));
    }

    [Fact]
    public void Set_int_changes_only_that_value()
    {
        var (d, original) = Open();
        Assert.Null(d.SetValue(F(d, 2030), "99999"));
        var after = d.Encode();
        Assert.Equal("99999", SaveDocument.Load(after, SyntheticSave.Schema()).Field(2030).ValueText);
        Assert.Equal(1, d.ChangedCount);
        // 2800 = cd 0af0 (3 bytes) → 99999 = ce 0001869f (5 bytes): everything before is identical, everything after shifted by 2.
        var at = Array.IndexOf(original, (byte)0xcd);
        Assert.Equal(original[..at], after[..at]);
        Assert.Equal(original[(at + 3)..], after[(at + 5)..]);
    }

    [Fact]
    public void Out_of_range_and_bad_text_are_refused()
    {
        var (d, original) = Open();
        Assert.Equal("값이 형식 범위를 벗어났습니다", d.SetValue(F(d, 2030), "3000000000"));
        Assert.Equal("숫자를 읽지 못했습니다", d.SetValue(F(d, 2030), "abc"));
        Assert.Equal(original, d.Encode());
        Assert.Equal(0, d.ChangedCount);
    }

    [Fact]
    public void Number_text_is_invariant_and_trimmed()
    {
        var (d, _) = Open();
        Assert.Null(d.SetValue(F(d, 2040), " 4.5 "));
        Assert.Equal("4.5", F(d, 2040).ValueText);
        Assert.Equal("소수점은 마침표(.)로 입력하세요", d.SetValue(F(d, 2040), "3,5"));
        Assert.Null(d.SetValue(F(d, 2030), " 12 "));
    }

    [Fact]
    public void Nullable_can_be_cleared()
    {
        var (d, _) = Open();
        Assert.True(F(d, 2030).CanClear);
        Assert.Null(d.SetNull(F(d, 2030)));
        Assert.Equal(MsgKind.Nil, F(d, 2030).Node.Kind);
        Assert.Equal("(없음)", F(d, 2030).ValueText);
        Assert.NotNull(d.SetNull(F(d, 2050)));
        Assert.False(F(d, 2030).CanClear); // nothing left to clear
        Assert.False(F(d, 2050).CanClear);
    }

    [Fact]
    public void Enum_by_name_or_number()
    {
        var (d, _) = Open();
        Assert.Null(d.SetValue(F(d, 2050), "C"));
        Assert.Equal("C (3)", F(d, 2050).ValueText);
        Assert.Null(d.SetValue(F(d, 2050), "2"));
        Assert.Equal("목록에 없는 값입니다", d.SetValue(F(d, 2050), "9"));
        var (flags, _) = Open(flags: true);
        Assert.Null(flags.SetValue(F(flags, 2050), "9"));
        Assert.Equal("9", F(flags, 2050).ValueText);
        Assert.Equal(["A", "B", "C", "V"], F(d, 2050).Choices);
    }

    [Fact]
    public void Set_add_remove_and_duplicate()
    {
        var (d, _) = Open();
        var skills = F(d, 2070);
        Assert.Null(d.Add(skills, "C"));
        Assert.Equal(["A (1)", "V (22)", "C (3)"], skills.Children.Select(c => c.Label));
        Assert.Equal("이미 있는 항목입니다", d.Add(skills, "3"));
        d.Remove(skills.Children[0]);
        Assert.Equal(["V (22)", "C (3)"], skills.Children.Select(c => c.Label));
        var reread = SaveDocument.Load(d.Encode(), SyntheticSave.Schema()).Field(2070);
        Assert.Equal(new Int128[] { 22, 3 }, reread.Node.Items.Select(x => x.Int));
    }

    [Fact]
    public void Map_add_entry_with_default_value()
    {
        var (d, _) = Open();
        var shop = F(d, 2090);
        Assert.Null(d.Add(shop, "B"));
        Assert.Equal(["A (1)", "B (2)"], shop.Children.Select(c => c.Label));
        Assert.Equal("0", shop.Children[1].ValueText);
        Assert.Null(d.SetValue(shop.Children[1], "7"));
        Assert.Equal("이미 있는 항목입니다", d.Add(shop, "A"));
        var node = SaveDocument.Load(d.Encode(), SyntheticSave.Schema()).Field(2090).Node;
        Assert.Equal(new Int128[] { 1, 5, 2, 7 }, node.Items.Select(x => x.Int));
    }

    [Fact]
    public void Nil_collection_becomes_new_collection_on_add()
    {
        var (d, original) = Open();
        Assert.Null(d.Add(F(d, 2100), "A"));
        var after = d.Encode();
        Assert.Equal(original.Length + 2, after.Length); // c0 → 81 01 00
        var node = SaveDocument.Load(after, SyntheticSave.Schema()).Field(2100).Node;
        Assert.Equal(MsgKind.Map, node.Kind);
        Assert.Equal(new Int128[] { 1, 0 }, node.Items.Select(x => x.Int));
    }

    [Fact]
    public void Readonly_cases()
    {
        var (d, original) = Open();
        Assert.Equal("이 세이브에는 아직 없는 항목입니다(게임에서 한 번 저장하면 생깁니다)", F(d, 2500).ReadOnly);
        Assert.Equal("형식이 맞지 않아 고칠 수 없습니다", F(d, 1).ReadOnly);
        Assert.NotNull(d.Items.Single(i => i.Key == 7).ReadOnly);
        Assert.NotNull(F(d, 5).ReadOnly);
        Assert.Equal("2바이트", F(d, 5).ValueText);
        Assert.NotNull(d.SetValue(F(d, 2500), "1"));
        Assert.NotNull(d.SetValue(F(d, 1), "1"));
        Assert.NotNull(d.SetValue(F(d, 5), "1"));
        Assert.Equal(original, d.Encode());
    }

    [Fact]
    public void Discard_restores_original_bytes()
    {
        var (d, original) = Open();
        d.SetValue(F(d, 2030), "1");
        d.Add(F(d, 2070), "B");
        d.SetNull(F(d, 2040));
        Assert.Equal(3, d.ChangedCount);
        d.Discard();
        Assert.Equal(0, d.ChangedCount);
        Assert.Equal(original, d.Encode());
        Assert.Equal("2800", F(d, 2030).ValueText);
    }
}
