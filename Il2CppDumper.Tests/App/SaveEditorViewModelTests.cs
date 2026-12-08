using Il2CppDumper.App;
using Il2CppDumper.Game;
using Il2CppDumper.Saves;
using Il2CppDumper.Tests.Saves;

namespace Il2CppDumper.Tests.App;

[Collection(SaveStoreCollection.Name)] // saving goes through SaveStore's static seams
public class SaveEditorViewModelTests
{
    private static readonly SaveFileSpec Slot = TestProfile.Slot;

    private static IReadOnlyDictionary<string, SaveSchema> Schemas(SaveSchema? slot = null)
        => new Dictionary<string, SaveSchema> { [Slot.RootType] = slot ?? SyntheticSave.Schema() };

    private static async Task<(SaveEditorViewModel Vm, FakeDialogs Dialogs, GameLocation Game, string File)> Open(SaveSchema? schema = null, byte[]? msgPack = null, SaveProfile? saves = null)
    {
        var (game, file) = SaveStoreTests.NewGame();
        if (msgPack != null)
        {
            File.WriteAllBytes(file, SaveCodec.Encode(msgPack, Slot.Key));
        }
        var dialogs = new FakeDialogs();
        var vm = new SaveEditorViewModel(game, saves ?? TestProfile.Profile.Saves!, Schemas(schema), dialogs);
        await vm.OpenAsync(vm.Files[0]);
        return (vm, dialogs, game, file);
    }

    private static SaveItemViewModel Item(SaveEditorViewModel vm, int key) => vm.Items.Single(i => i.Item.Key == key);

    [Fact]
    public async Task Missing_file_is_listed_but_not_openable()
    {
        var (vm, _, _, _) = await Open();
        Assert.Equal([true, false, false], vm.Files.Select(f => f.Exists));
        Assert.Equal("slot2 (없음)", vm.Files[1].Text);
        await vm.OpenAsync(vm.Files[1]);
        Assert.Empty(vm.Items);
        Assert.Equal("이 파일은 아직 없습니다(게임에서 이 슬롯에 저장하면 생깁니다)", vm.Warning);
        Assert.False(vm.CanSave);
    }

    [Fact]
    public async Task Open_shows_summary_and_items()
    {
        var (vm, _, _, _) = await Open();
        Assert.Contains("3일차", vm.Summary);
        Assert.Equal("2800", Item(vm, 2030).ValueText);
        Assert.Equal(new byte[] { 0xff, 0xd8 }, vm.Thumbnail);
        Assert.Null(vm.Warning);
        Assert.Equal(0, vm.ChangedCount);
    }

    [Fact]
    public async Task Summary_comes_only_from_keys_the_profile_names()
    {
        var plain = GameProfile.Parse("""{ "saves": { "folder": "SaveData", "key": { "password": "test-password", "salt": "test-salt" }, "files": [ { "name": "slot1", "encrypted": true, "rootType": "Game.Slot" } ] } }""").Saves!;
        var (vm, _, _, _) = await Open(saves: plain);
        Assert.NotEmpty(vm.Items);
        Assert.Null(vm.Summary);
        Assert.Null(vm.Thumbnail);
    }

    [Fact]
    public async Task Edit_then_save_writes_and_resets_changed()
    {
        var (vm, _, game, file) = await Open();
        Item(vm, 2030).ValueText = "99999";
        Assert.Equal(1, vm.ChangedCount);
        Assert.True(Item(vm, 2030).IsChanged);
        Assert.True(vm.CanSave);
        await vm.SaveAsync();
        var saved = SaveDocument.Load(SaveCodec.Decode(File.ReadAllBytes(file), Slot.Key).MsgPack, SyntheticSave.Schema());
        Assert.Equal("99999", saved.Field(2030).ValueText);
        Assert.Equal(0, vm.ChangedCount);
        Assert.Single(SaveStore.Backups(game, Slot.FileName));
        Item(vm, 2030).ValueText = "5"; // a second save from the same window is allowed
        await vm.SaveAsync();
        Assert.Equal(2, SaveStore.Backups(game, Slot.FileName).Count);
    }

    [Fact]
    public async Task Bad_value_shows_error_and_disables_save()
    {
        var (vm, _, game, file) = await Open();
        var before = File.ReadAllBytes(file);
        Item(vm, 2002).ValueText = "4";
        Item(vm, 2030).ValueText = "3000000000";
        Assert.Equal("값이 형식 범위를 벗어났습니다", Item(vm, 2030).Error);
        Assert.Equal("2800", Item(vm, 2030).ValueText);
        Assert.False(vm.CanSave);
        await vm.SaveAsync();
        Assert.Equal(before, File.ReadAllBytes(file));
        Item(vm, 2030).ValueText = "10";
        Assert.Null(Item(vm, 2030).Error);
        Assert.True(vm.CanSave);
    }

    [Fact]
    public async Task Switching_file_with_changes_asks()
    {
        var (vm, dialogs, _, _) = await Open();
        Item(vm, 2030).ValueText = "1";
        dialogs.Confirms.Enqueue(false);
        await vm.OpenAsync(vm.Files[1]);
        Assert.Same(vm.Files[0], vm.Selected);
        Assert.Equal(1, vm.ChangedCount);
        Assert.Contains(dialogs.Asked, a => a == "Confirm: 저장하지 않은 변경을 버릴까요?");
    }

    [Fact]
    public async Task Checksum_warning_is_shown()
    {
        var (game, file) = SaveStoreTests.NewGame();
        var bytes = SaveCodec.Encode(SyntheticSave.Bytes0(), null);
        bytes[^1] ^= 0x55;
        File.WriteAllBytes(file, Encrypt(bytes));
        var vm = new SaveEditorViewModel(game, TestProfile.Profile.Saves!, Schemas(), new FakeDialogs());
        await vm.OpenAsync(vm.Files[0]);
        Assert.Equal("이 파일은 압축 검사값이 맞지 않습니다. 게임이 이 파일 대신 백업(.bak)을 읽고 있을 수 있습니다. 저장하면 올바른 값으로 고쳐집니다.", vm.Warning);
        Assert.NotEmpty(vm.Items);
    }

    [Fact]
    public async Task Children_are_built_on_expand()
    {
        var set = SyntheticSave.Set(SyntheticSave.Int32);
        var schema = new SaveSchema("Big", new Dictionary<int, SaveField> { [0] = new(0, "big", set) });
        var root = MsgValue.NewArray();
        var big = MsgValue.NewArray();
        for (var i = 0; i < 5000; i++)
        {
            big.Items.Add(MsgValue.FromInt(i));
        }
        root.Items.Add(big);
        var (vm, _, _, _) = await Open(schema, MsgPackWriter.Encode(root));
        var item = Item(vm, 0);
        Assert.True(item.HasChildren);
        Assert.Empty(item.Children);
        Assert.Single(vm.Rows);
        item.IsExpanded = true;
        Assert.Equal(5000, item.Children.Count);
        Assert.Equal(5001, vm.Rows.Count);
        Assert.Equal(1, vm.Rows[1].Depth);
        item.IsExpanded = false;
        Assert.Single(vm.Rows);
    }

    [Fact]
    public async Task Collection_edits_update_rows()
    {
        var (vm, _, _, _) = await Open();
        var skills = Item(vm, 2070);
        skills.IsExpanded = true;
        Assert.Equal(["A (1)", "V (22)"], skills.Children.Select(c => c.Label));
        skills.Add("C");
        Assert.Equal(["A (1)", "V (22)", "C (3)"], skills.Children.Select(c => c.Label));
        skills.Add("C");
        Assert.Equal("이미 있는 항목입니다", skills.Error);
        skills.Children[0].Remove();
        Assert.Equal(["V (22)", "C (3)"], skills.Children.Select(c => c.Label));
        Assert.Contains(vm.Rows, r => r.Label == "C (3)");
        Assert.Equal(1, vm.ChangedCount);
        Item(vm, 2040).Clear();
        Assert.Equal("(없음)", Item(vm, 2040).ValueText);
        Assert.Equal(2, vm.ChangedCount);
    }

    [Fact]
    public async Task Filter_matches_number_name_and_enum_value()
    {
        var (vm, _, _, _) = await Open();
        vm.Filter = "コイン";
        Assert.Equal([2030], vm.Items.Select(i => i.Item.Key));
        vm.Filter = "2002";
        Assert.Equal([2002], vm.Items.Select(i => i.Item.Key));
        vm.Filter = "B (2)";
        Assert.Equal([2050], vm.Items.Select(i => i.Item.Key));
        vm.Filter = "";
        Assert.True(vm.Items.Count > 5);
    }

    [Fact]
    public async Task Restore_picks_backup()
    {
        var (vm, dialogs, _, file) = await Open();
        var original = SaveCodec.Decode(File.ReadAllBytes(file), Slot.Key).MsgPack;
        Item(vm, 2030).ValueText = "1";
        await vm.SaveAsync();
        Item(vm, 2030).ValueText = "2";
        await vm.SaveAsync();
        dialogs.Choices.Enqueue(1); // newest first: [0] = after the first save, [1] = the original
        await vm.RestoreAsync();
        Assert.Contains(dialogs.Asked, a => a.StartsWith("Choose: 백업에서 되돌리기", StringComparison.Ordinal));
        Assert.Equal(original, SaveCodec.Decode(File.ReadAllBytes(file), Slot.Key).MsgPack);
        Assert.Equal("2800", Item(vm, 2030).ValueText);
    }

    [Fact]
    public async Task Close_with_changes_asks()
    {
        var (vm, dialogs, _, _) = await Open();
        Assert.True(vm.ConfirmClose());
        Item(vm, 2030).ValueText = "1";
        dialogs.Confirms.Enqueue(false);
        Assert.False(vm.ConfirmClose());
        vm.Discard();
        Assert.Equal(0, vm.ChangedCount);
        Assert.Equal("2800", Item(vm, 2030).ValueText);
    }

    [Fact]
    public async Task Refused_add_does_not_block_saving()
    {
        var (vm, _, _, _) = await Open();
        Item(vm, 2030).ValueText = "1";
        var skills = Item(vm, 2070);
        skills.Add("A"); // already in the set
        Assert.Equal("이미 있는 항목입니다", skills.Error);
        Assert.True(vm.CanSave);
    }

    [Fact]
    public async Task Retyping_the_original_value_clears_the_error()
    {
        var (vm, _, _, _) = await Open();
        Item(vm, 2002).ValueText = "4";
        Item(vm, 2030).ValueText = "abc";
        Assert.False(vm.CanSave);
        Item(vm, 2030).ValueText = "2800";
        Assert.Null(Item(vm, 2030).Error);
        Assert.True(vm.CanSave);
    }

    [Fact]
    public async Task Errors_of_discarded_child_rows_do_not_block_saving()
    {
        var (vm, _, _, _) = await Open();
        Item(vm, 2030).ValueText = "1";
        var shop = Item(vm, 2090);
        shop.IsExpanded = true;
        shop.Children[0].ValueText = "abc";
        Assert.False(vm.CanSave);
        shop.IsExpanded = false;
        shop.IsExpanded = true;
        Assert.All(vm.Rows, r => Assert.Null(r.Error));
        Assert.True(vm.CanSave);
    }

    [Fact]
    public async Task Rows_collection_is_updated_in_place()
    {
        var (vm, _, _, _) = await Open();
        var rows = vm.Rows;
        var skills = Item(vm, 2070);
        var at = rows.IndexOf(skills);
        skills.IsExpanded = true;
        Assert.Same(rows, vm.Rows);
        Assert.Equal(["A (1)", "V (22)"], rows.Skip(at + 1).Take(2).Select(r => r.Label));
        skills.Add("C");
        Assert.Same(rows, vm.Rows);
        Assert.Equal(["A (1)", "V (22)", "C (3)"], rows.Skip(at + 1).Take(3).Select(r => r.Label));
        skills.IsExpanded = false;
        Assert.Same(rows, vm.Rows);
        Assert.Equal(vm.Items.Count, rows.Count);
    }

    [Fact]
    public async Task Out_of_range_save_time_does_not_break_the_summary()
    {
        var schema = new SaveSchema("T", new Dictionary<int, SaveField> { [2] = new(2, "SaveDataUpdateTime", SyntheticSave.Dbl) });
        var root = MsgValue.NewArray();
        root.Items.Add(MsgValue.Nil());
        root.Items.Add(MsgValue.Nil());
        root.Items.Add(MsgValue.FromDouble(1e300));
        var (vm, _, _, _) = await Open(schema, MsgPackWriter.Encode(root));
        Assert.Null(vm.Summary);
        Item(vm, 2).ValueText = "1e299";
        await vm.SaveAsync();
        Assert.Equal(0, vm.ChangedCount);
    }

    /// <summary>AES-wraps already-compressed bytes the way a profiled game does (the compressed part is kept as given).</summary>
    private static byte[] Encrypt(byte[] compressed)
    {
        using var kdf = new System.Security.Cryptography.Rfc2898DeriveBytes(TestProfile.Key.Password, System.Text.Encoding.UTF8.GetBytes(TestProfile.Key.Salt),
            TestProfile.Key.Iterations, System.Security.Cryptography.HashAlgorithmName.SHA1);
        var key = kdf.GetBytes(16);
        var iv = kdf.GetBytes(16);
        using var aes = System.Security.Cryptography.Aes.Create();
        aes.Key = key;
        return aes.EncryptCbc(compressed, iv, System.Security.Cryptography.PaddingMode.PKCS7);
    }
}
