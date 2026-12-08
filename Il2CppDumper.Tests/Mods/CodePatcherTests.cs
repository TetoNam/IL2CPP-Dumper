using Il2CppDumper.Browse;
using Il2CppDumper.Code;
using Il2CppDumper.Mods;
using Il2CppDumper.Tests.Browse;
using static Il2CppDumper.Tests.Samples.TestFiles;

namespace Il2CppDumper.Tests.Mods;

public class CodePatcherTests
{
    private static readonly Lazy<(GameModel Model, SymbolMap Symbols, CodeReader Reader, byte[] Image)> fixture = new(() =>
    {
        var m = GameModelTests.Fixture();
        var symbols = SymbolMap.Build(m.Symbols.Script);
        return (m, symbols, new CodeReader(m.Game, symbols), File.ReadAllBytes(FixtureOrSkip().Binary));
    });

    private static CodePatcher Patcher(byte[]? image = null)
    {
        var f = fixture.Value;
        return new CodePatcher(f.Model, f.Symbols, image ?? f.Image);
    }

    private static TypeNode Toggles => GameModelTests.Type(fixture.Value.Model, "Fixture.Toggles");

    private static MethodNode M(TypeNode t, string name) => t.Methods.Single(m => m.Name == name);

    /// <summary>First instruction of a fixture method whose text starts with <paramref name="prefix"/>.</summary>
    private static CodeLine Line(string method, string prefix)
        => fixture.Value.Reader.Disassemble(M(Toggles, method).Rva!.Value).Lines.First(l => l.Text.StartsWith(prefix, StringComparison.Ordinal));

    private static IReadOnlyList<string> Site(CodePatch p) => Patcher().Preview(p).Site.Select(l => l.Text).ToList();

    [Fact]
    public void ReturnConstant_int_bool_void_float_null()
    {
        var p = Patcher();
        var calc = GameModelTests.Type(fixture.Value.Model, "Fixture.Calc");
        Assert.Equal(["mov eax,63h", "ret"], Site(p.ReturnConstant(calc, M(calc, "Add"), null, 99L)).Take(2));
        Assert.Equal(["mov eax,0", "ret"], Site(p.ReturnConstant(Toggles, M(Toggles, "IsLocked"), null, false)).Take(2));
        Assert.Equal("ret", Site(p.ReturnConstant(Toggles, M(Toggles, "Tick"), null, null))[0]);
        Assert.Equal(["mov eax,40400000h", "movd xmm0,eax", "ret"], Site(p.ReturnConstant(Toggles, M(Toggles, "Speed"), null, 3.0f)).Take(3));
        Assert.Equal(["xor eax,eax", "ret"], Site(p.ReturnConstant(Toggles, M(Toggles, "Name"), null, null)).Take(2));
    }

    [Fact]
    public void ReturnConstant_records_intent()
    {
        var calc = GameModelTests.Type(fixture.Value.Model, "Fixture.Calc");
        var p = Patcher().ReturnConstant(calc, M(calc, "Add"), null, 99L);
        Assert.Equal(CodePatchKind.ReturnConstant, p.Kind);
        Assert.Equal("Fixture.Calc::public int Add(int x, int y)", p.MethodKey);
        Assert.Equal(0, p.Offset);
        Assert.Equal("99", p.Value);
        Assert.Equal(6, p.Length); // mov eax, imm32 + ret
        Assert.Contains("항상 99 반환", p.Description);
    }

    [Fact]
    public void ReturnConstant_refuses_struct_return()
    {
        var ex = Assert.Throws<PatchRefusedException>(() => Patcher().ReturnConstant(Toggles, M(Toggles, "Origin"), null, null));
        Assert.Equal("이 반환 형식은 지원하지 않습니다", ex.Message);
    }

    [Fact]
    public void ReturnConstant_checks_value_range()
    {
        var calc = GameModelTests.Type(fixture.Value.Model, "Fixture.Calc");
        var ex = Assert.Throws<PatchRefusedException>(() => Patcher().ReturnConstant(calc, M(calc, "Add"), null, 1L << 40));
        Assert.Equal("값이 형식 범위를 벗어났습니다", ex.Message);
    }

    [Fact]
    public void ChangeImmediate_in_place_when_it_fits()
    {
        var mov = Line("Limit", "mov eax,64h");
        var p = Patcher().ChangeImmediate(mov.Rva, 999);
        Assert.Equal("mov eax,3E7h", Site(p)[0]);
        Assert.Empty(Patcher().Preview(p).Cave);
        Assert.Equal("Fixture.Toggles::public static int Limit(int x)", p.MethodKey);
        Assert.Equal((int)(mov.Rva - M(Toggles, "Limit").Rva!.Value), p.Offset);
    }

    [Fact]
    public void ChangeImmediate_uses_cave_when_bigger()
    {
        var cmp = Line("Over", "cmp ecx,0Ah");
        var preview = Patcher().Preview(Patcher().ChangeImmediate(cmp.Rva, 999));
        Assert.StartsWith("jmp ", preview.Site[0].Text);
        Assert.Equal("cmp ecx,3E7h", preview.Cave[0].Text);
        Assert.StartsWith("jmp ", preview.Cave[^1].Text);
        Assert.Equal(preview.ReturnRva, preview.Cave[^1].Ref!.TargetRva);
    }

    [Fact]
    public void Byte_immediate_out_of_range_is_refused()
    {
        var cmp = Line("Tick", "cmp byte ptr");
        var ex = Assert.Throws<PatchRefusedException>(() => Patcher().ChangeImmediate(cmp.Rva, 300));
        Assert.Equal("값이 형식 범위를 벗어났습니다", ex.Message);
    }

    [Fact]
    public void Instruction_without_number_is_refused()
    {
        var ret = Line("Limit", "ret");
        Assert.Equal("이 명령에는 바꿀 숫자가 없습니다", Assert.Throws<PatchRefusedException>(() => Patcher().ChangeImmediate(ret.Rva, 1)).Message);
        Assert.Equal("조건 분기 명령이 아닙니다", Assert.Throws<PatchRefusedException>(() => Patcher().BranchAlways(ret.Rva)).Message);
    }

    [Fact]
    public void Branch_always_and_never()
    {
        var jne = Line("Tick", "jne ");
        var target = jne.Ref!.TargetRva;
        var always = Site(Patcher().BranchAlways(jne.Rva));
        Assert.StartsWith("jmp ", always[0]);
        var never = Patcher().Preview(Patcher().BranchNever(jne.Rva));
        Assert.All(never.Site.Take(2), l => Assert.Equal("nop", l.Text));
        var alwaysPreview = Patcher().Preview(Patcher().BranchAlways(jne.Rva));
        Assert.Equal(target, alwaysPreview.Site[0].Ref!.TargetRva);
    }

    [Fact]
    public void Branch_target_inside_range_is_detected()
    {
        var f = fixture.Value;
        var tick = M(Toggles, "Tick").Rva!.Value;
        var jne = Line("Tick", "jne ");
        var target = jne.Ref!.TargetRva;
        var fn = Patcher().DecodeFunction(tick);
        Assert.True(CodePatcher.HasIncomingBranch(fn, target - 3, target + 3));
        Assert.False(CodePatcher.HasIncomingBranch(fn, target, target + 3)); // a branch to the first stolen byte is fine
    }

    [Fact]
    public void Build_applies_and_skips()
    {
        var calc = GameModelTests.Type(fixture.Value.Model, "Fixture.Calc");
        var add = Patcher().ReturnConstant(calc, M(calc, "Add"), null, 99L);
        var over = Patcher().ChangeImmediate(Line("Over", "cmp ecx,0Ah").Rva, 999);
        var gone = add with { MethodKey = "Nope::void X()" };
        var changed = add with { MethodKey = over.MethodKey, OriginalHex = "CCCCCCCCCCCC" };
        var image = Patcher().Build([add, over, gone, changed], out var skipped);
        Assert.Equal(2, skipped.Count);
        Assert.Contains(skipped, s => s.Patch == gone && s.Reason == "메서드를 찾을 수 없습니다(게임이 업데이트되었을 수 있음)");
        Assert.Contains(skipped, s => s.Patch == changed && s.Reason == "원래 바이트가 다릅니다(게임이 업데이트되었을 수 있음)");
        var pe = PeCodeSection.Read(image);
        Assert.Equal(".il2dmp", pe.SectionNames[^1]);
        var addRva = M(calc, "Add").Rva!.Value;
        Assert.Equal(0xB8, image[pe.RvaToFileOffset(addRva)]); // mov eax, imm32
    }

    [Fact]
    public void Shared_address_lists_all_names()
    {
        var f = fixture.Value;
        var shared = f.Model.Types.SelectMany(t => t.Methods.Select(m => (t, m)))
            .FirstOrDefault(x => x.m.Rva is { } r && f.Symbols.MethodNamesAt(r).Count >= 2
                && ReturnKinds.Of(f.Model.Game, x.m.MethodIndex) is ReturnKind.Void or ReturnKind.Int32 or ReturnKind.Bool);
        Assert.True(shared.m != null, "no shared function with a simple return type in the fixture");
        var value = ReturnKinds.Of(f.Model.Game, shared.m.MethodIndex) switch { ReturnKind.Bool => (object)false, ReturnKind.Int32 => 0L, _ => null };
        var p = Patcher().ReturnConstant(shared.t, shared.m, null, value);
        Assert.Equal(f.Symbols.MethodNamesAt(shared.m.Rva!.Value), p.MethodNames);
    }

    [Fact]
    public void Code_outside_any_method_is_refused()
    {
        var call = fixture.Value.Reader.Disassemble(M(Toggles, "IsLocked").Rva!.Value).Lines.First(l => l.Text.StartsWith("call ", StringComparison.Ordinal));
        var runtime = call.Ref!.TargetRva; // a runtime helper, not a managed method
        var first = fixture.Value.Reader.Disassemble(runtime).Lines[0];
        var ex = Assert.Throws<PatchRefusedException>(() => Patcher().BranchNever(first.Rva));
        Assert.True(ex.Message is "이 코드는 메서드에 속하지 않습니다" or "조건 분기 명령이 아닙니다", ex.Message);
    }

    /// <summary>A copy of the fixture image with <paramref name="bytes"/> written at <paramref name="rva"/>.</summary>
    private static byte[] With(ulong rva, params byte[] bytes)
    {
        var image = (byte[])fixture.Value.Image.Clone();
        bytes.CopyTo(image, PeCodeSection.Read(image).RvaToFileOffset(rva));
        return image;
    }

    /// <summary>Over is "cmp ecx,0Ah; setg al; ret" followed by int3 padding; returns the cmp and the ret.</summary>
    private static (CodeLine Cmp, CodeLine Ret) OverLines()
    {
        var lines = fixture.Value.Reader.Disassemble(M(Toggles, "Over").Rva!.Value).Lines;
        return (lines.First(l => l.Text == "cmp ecx,0Ah"), lines.First(l => l.Text == "ret"));
    }

    [Fact]
    public void Branch_back_after_an_int3_inside_the_function_blocks_the_cave()
    {
        var (cmp, ret) = OverLines();
        // int3 (e.g. after a no-return call), then more code of the same function that jumps into the stolen bytes.
        var at = ret.Rva + 1;
        var target = cmp.Rva + 3;
        var image = With(at, 0xCC, 0xEB, unchecked((byte)(sbyte)(long)(target - (at + 3))));
        var ex = Assert.Throws<PatchRefusedException>(() => Patcher(image).ChangeImmediate(cmp.Rva, 999));
        Assert.Equal("이 자리로 들어오는 분기가 있어 바꿀 수 없습니다", ex.Message);
    }

    [Fact]
    public void Register_jump_in_the_function_blocks_the_cave()
    {
        var (cmp, ret) = OverLines();
        var image = With(ret.Rva + 1, 0xCC, 0xFF, 0xE0); // int3; jmp rax (a jump table: targets unknown)
        var ex = Assert.Throws<PatchRefusedException>(() => Patcher(image).ChangeImmediate(cmp.Rva, 999));
        Assert.Equal("이 함수에는 간접 분기(점프 테이블)가 있어 우회 코드를 넣을 수 없습니다", ex.Message);
    }

    [Fact]
    public void Call_among_the_moved_instructions_blocks_the_cave()
    {
        var (cmp, _) = OverLines();
        var after = cmp.Rva + 3;
        var image = With(after, 0xE8, 0, 0, 0, 0); // call next instruction: a return address inside the cave has no unwind info
        var ex = Assert.Throws<PatchRefusedException>(() => Patcher(image).ChangeImmediate(cmp.Rva, 999));
        Assert.Equal("옮겨야 하는 명령에 함수 호출이 있어 우회 코드를 넣을 수 없습니다", ex.Message);
    }

    [Fact]
    public void Branch_never_is_skipped_when_the_bytes_are_no_longer_a_branch()
    {
        var (cmp, _) = OverLines();
        var over = Patcher().ChangeImmediate(cmp.Rva, 5);
        // An update left the old two bytes at the old offset, but they are now the middle of another instruction.
        var stale = new CodePatch(CodePatchKind.BranchNever, over.MethodKey, 1, "F90A", "", "jg → 분기 안 함", [], true, DateTime.UtcNow);
        var image = Patcher().Build([stale], out var skipped);
        Assert.Equal("조건 분기 명령이 아닙니다", Assert.Single(skipped).Reason);
        Assert.Equal(fixture.Value.Image, image);
    }

    [Fact]
    public void X86_is_refused()
    {
        var image = (byte[])fixture.Value.Image.Clone();
        var lfanew = BitConverter.ToInt32(image, 0x3C);
        BitConverter.GetBytes((ushort)0x14C).CopyTo(image, lfanew + 4);
        var calc = GameModelTests.Type(fixture.Value.Model, "Fixture.Calc");
        var ex = Assert.Throws<PatchRefusedException>(() => Patcher(image).ReturnConstant(calc, M(calc, "Add"), null, 1L));
        Assert.Equal("32비트 게임의 코드 수정은 아직 지원하지 않습니다", ex.Message);
    }
}
