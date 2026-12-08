using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Iced.Intel;
using Il2CppDumper.Browse;
using Il2CppDumper.Code;
using CodeReader = Il2CppDumper.Code.CodeReader;
using IcedCode = Iced.Intel.Code;

namespace Il2CppDumper.Mods
{
    public sealed class PatchRefusedException(string message) : Exception(message);

    public sealed record SkippedPatch(CodePatch Patch, string Reason);

    /// <param name="Site">The changed instructions at the original place.</param>
    /// <param name="Cave">Instructions in the code cave (empty when the edit fits in place).</param>
    /// <param name="ReturnRva">Where the cave jumps back to (0 without a cave).</param>
    public sealed record PatchPreview(IReadOnlyList<CodeLine> Site, IReadOnlyList<CodeLine> Cave, ulong ReturnRva);

    /// <summary>
    /// Turns the four code edits into intents (<see cref="CodePatch"/>) and, at apply time, into bytes over the original
    /// x64 binary. Instructions are decoded with IP = RVA. Numbers that no longer fit their instruction go to a code cave in a
    /// new ".il2dmp" section: the original place jumps there, the cave runs the changed instruction plus the other
    /// instructions it displaced, then jumps back.
    /// </summary>
    public sealed class CodePatcher
    {
        public const string CaveSectionName = ".il2dmp";
        private const int JmpRel32Length = 5;
        private const byte Nop = 0x90;
        private const byte Int3 = 0xCC;

        private const string NotX64 = "32비트 게임의 코드 수정은 아직 지원하지 않습니다";
        private const string UnsupportedReturn = "이 반환 형식은 지원하지 않습니다";
        private const string TooShort = "함수가 너무 짧아 바꿀 수 없습니다";
        private const string NoNumber = "이 명령에는 바꿀 숫자가 없습니다";
        private const string NotBranch = "조건 분기 명령이 아닙니다";
        private const string OutOfRange = "값이 형식 범위를 벗어났습니다";
        private const string IncomingBranch = "이 자리로 들어오는 분기가 있어 바꿀 수 없습니다";
        private const string Relocated = "이 자리에는 재배치 정보가 있어 바꿀 수 없습니다";
        private const string PastEnd = "함수 끝을 넘어서 바꿀 수 없습니다";
        private const string NoCode = "이 메서드는 코드 주소가 없습니다";
        private const string NotInMethod = "이 코드는 메서드에 속하지 않습니다";
        private const string DoesNotFit = "이 값은 이 자리에 들어가지 않습니다";
        private const string JumpTable = "이 함수에는 간접 분기(점프 테이블)가 있어 우회 코드를 넣을 수 없습니다";
        private const string StolenCall = "옮겨야 하는 명령에 함수 호출이 있어 우회 코드를 넣을 수 없습니다";
        public const string SkipMissing = "메서드를 찾을 수 없습니다(게임이 업데이트되었을 수 있음)";
        public const string SkipAmbiguous = "같은 이름의 메서드가 여러 개입니다";
        public const string SkipBytes = "원래 바이트가 다릅니다(게임이 업데이트되었을 수 있음)";
        public const string SkipOverlap = "다른 수정과 겹칩니다";

        private readonly GameModel model;
        private readonly SymbolMap symbols;
        private readonly byte[] image;
        private readonly PeCodeSection pe;
        private readonly IReadOnlyDictionary<string, IReadOnlyList<ulong>> keys;
        private readonly Dictionary<string, (TypeNode Type, MethodNode Method, GenericInstanceNode Instance)> targets = new();
        private readonly Dictionary<ulong, string> keyAtStart = new();
        private readonly ulong[] methodStarts;

        /// <summary>The browse model of the original binary this patcher works on.</summary>
        public GameModel Model => model;

        public CodePatcher(GameModel model, SymbolMap symbols, byte[] originalImage)
        {
            this.model = model;
            this.symbols = symbols;
            image = originalImage;
            pe = PeCodeSection.Read(originalImage);
            keys = MethodKeys.Index(model);
            foreach (var t in model.Types)
            {
                foreach (var m in t.Methods)
                {
                    targets[MethodKeys.Of(t, m)] = (t, m, null);
                    foreach (var g in m.GenericInstances)
                    {
                        targets[MethodKeys.Of(t, m, g)] = (t, m, g);
                    }
                }
            }
            foreach (var (key, rvas) in keys.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                foreach (var rva in rvas)
                {
                    keyAtStart.TryAdd(rva, key);
                }
            }
            methodStarts = keyAtStart.Keys.Order().ToArray();
        }

        // ---------------------------------------------------------------- intents

        public CodePatch ReturnConstant(TypeNode t, MethodNode m, GenericInstanceNode g, object value)
        {
            RequireX64();
            var start = (g != null ? g.Rva : m.Rva) ?? throw new PatchRefusedException(NoCode);
            var kind = ReturnKinds.Of(model.Game, m.MethodIndex);
            if (kind == ReturnKind.Unsupported)
            {
                throw new PatchRefusedException(UnsupportedReturn);
            }
            var text = ValueText(kind, value);
            var code = ReturnCode(kind, text);
            if (code.Length > ReturnRoom(start))
            {
                throw new PatchRefusedException(TooShort);
            }
            var display = kind switch
            {
                ReturnKind.Void => null,
                ReturnKind.Reference => "null",
                _ => text,
            };
            var what = display == null ? "아무것도 안 하기" : $"항상 {display} 반환";
            var name = g?.Name ?? $"{t.Name}.{m.Name}";
            return new CodePatch(CodePatchKind.ReturnConstant, MethodKeys.Of(t, m, g), 0, Hex(Read(start, code.Length)), text,
                $"{name} → {what}", symbols.MethodNamesAt(start), true, DateTime.UtcNow);
        }

        public CodePatch ChangeImmediate(ulong rva, long newValue)
        {
            RequireX64();
            var (start, key, fn) = Locate(rva);
            var original = fn.First(i => i.IP == rva);
            var changed = WithImmediate(original, newValue);
            var newBytes = Encode(changed, rva);
            var cave = newBytes.Length > original.Length;
            if (cave)
            {
                PlanStolen(fn, start, rva); // throws when a cave is not possible here
            }
            return new CodePatch(CodePatchKind.ChangeImmediate, key, (int)(rva - start), Hex(Read(rva, original.Length)),
                newValue.ToString(CultureInfo.InvariantCulture), $"{Format(original)} → {Format(changed)}{(cave ? " (우회 코드)" : "")}",
                symbols.MethodNamesAt(start), true, DateTime.UtcNow);
        }

        public CodePatch BranchAlways(ulong rva) => Branch(rva, true);

        public CodePatch BranchNever(ulong rva) => Branch(rva, false);

        private CodePatch Branch(ulong rva, bool always)
        {
            RequireX64();
            var (start, key, fn) = Locate(rva);
            var instr = fn.First(i => i.IP == rva);
            if (!instr.IsJccShortOrNear)
            {
                throw new PatchRefusedException(NotBranch);
            }
            var mnemonic = Format(instr).Split(' ')[0];
            return new CodePatch(always ? CodePatchKind.BranchAlways : CodePatchKind.BranchNever, key, (int)(rva - start),
                Hex(Read(rva, instr.Length)), "", $"{mnemonic} → {(always ? "항상 분기" : "분기 안 함")}",
                symbols.MethodNamesAt(start), true, DateTime.UtcNow);
        }

        // ---------------------------------------------------------------- build

        /// <summary>
        /// Applies the enabled-or-not decision of the caller: every patch given is built over a copy of the original image.
        /// Patches whose method cannot be found uniquely, whose original bytes differ, or which overlap an earlier one are skipped.
        /// </summary>
        public byte[] Build(IReadOnlyList<CodePatch> patches, out IReadOnlyList<SkippedPatch> skipped)
        {
            var result = (byte[])image.Clone();
            var skip = new List<SkippedPatch>();
            var caves = new List<(ulong Site, int Stolen, List<Instruction> Body)>();
            var used = new List<(ulong From, ulong To)>();
            if (!pe.IsX64)
            {
                skipped = patches.Select(p => new SkippedPatch(p, NotX64)).ToList();
                return result;
            }
            foreach (var p in patches)
            {
                if (!keys.TryGetValue(p.MethodKey, out var starts) || starts.Count == 0)
                {
                    skip.Add(new SkippedPatch(p, SkipMissing));
                    continue;
                }
                if (starts.Count > 1)
                {
                    skip.Add(new SkippedPatch(p, SkipAmbiguous));
                    continue;
                }
                var start = starts[0];
                var site = start + (ulong)p.Offset;
                if (!SameBytes(site, p.OriginalHex))
                {
                    skip.Add(new SkippedPatch(p, SkipBytes));
                    continue;
                }
                try
                {
                    var (bytes, cave) = BuildOne(p, start, site);
                    var span = (site, site + (ulong)(cave?.Stolen ?? bytes.Length));
                    if (used.Any(u => u.From < span.Item2 && span.site < u.To))
                    {
                        skip.Add(new SkippedPatch(p, SkipOverlap));
                        continue;
                    }
                    used.Add(span);
                    if (cave != null)
                    {
                        caves.Add((site, cave.Value.Stolen, cave.Value.Body));
                    }
                    else
                    {
                        bytes.CopyTo(result, pe.RvaToFileOffset(site));
                    }
                }
                catch (PatchRefusedException e)
                {
                    skip.Add(new SkippedPatch(p, e.Message));
                }
            }
            if (caves.Count > 0)
            {
                result = AddCaves(result, caves);
            }
            skipped = skip;
            return result;
        }

        public PatchPreview Preview(CodePatch p)
        {
            var built = Build([p], out var skipped);
            if (skipped.Count > 0)
            {
                throw new PatchRefusedException(skipped[0].Reason);
            }
            var builtPe = PeCodeSection.Read(built);
            var site = keys[p.MethodKey][0] + (ulong)p.Offset;
            var siteLines = DecodeLines(built, builtPe, site, Math.Max(p.Length, JmpRel32Length), stopAtCaveReturn: false, out _);
            var first = siteLines[0];
            if (first.Ref is { Kind: RefKind.Jump } j && builtPe.SectionNames[^1] == CaveSectionName && j.TargetRva >= pe.NextSectionRva)
            {
                var cave = DecodeLines(built, builtPe, j.TargetRva, 4096, stopAtCaveReturn: true, out var back);
                return new PatchPreview([first], cave, back);
            }
            return new PatchPreview(siteLines, [], 0);
        }

        // ---------------------------------------------------------------- helpers used by tests

        /// <summary>Instructions of the function starting at <paramref name="start"/> (IP = RVA), up to its padding or the next known start.</summary>
        public IReadOnlyList<Instruction> DecodeFunction(ulong start)
        {
            var end = Math.Min(symbols.NextFunctionStart(start) ?? start + CodeReader.MaxBytes, start + CodeReader.MaxBytes);
            var offset = pe.RvaToFileOffset(start);
            var length = (int)Math.Min(end - start, (ulong)(image.Length - offset));
            var decoder = Decoder.Create(64, new ByteArrayCodeReader(image, offset, length), start);
            var list = new List<Instruction>();
            while (decoder.IP < start + (ulong)length)
            {
                decoder.Decode(out var instr);
                if (decoder.LastError != DecoderError.None || instr.Code == IcedCode.Int3)
                {
                    break; // padding between functions (or undecodable bytes): the function ends here
                }
                list.Add(instr);
            }
            return list;
        }

        /// <summary>
        /// Every instruction between <paramref name="start"/> and the next known function start, decoding on past int3
        /// (code after a no-return call still belongs to the function) and past undecodable bytes. Used for safety
        /// checks only: anything misread here can only add refusals.
        /// </summary>
        public IReadOnlyList<Instruction> ScanFunction(ulong start)
        {
            var end = Math.Min(symbols.NextFunctionStart(start) ?? start + CodeReader.MaxBytes, start + CodeReader.MaxBytes);
            var offset = pe.RvaToFileOffset(start);
            var length = (int)Math.Min(end - start, (ulong)(image.Length - offset));
            var list = new List<Instruction>();
            var ip = start;
            while (ip < start + (ulong)length)
            {
                var at = offset + (int)(ip - start);
                var decoder = Decoder.Create(64, new ByteArrayCodeReader(image, at, length - (int)(ip - start)), ip);
                decoder.Decode(out var instr);
                if (decoder.LastError != DecoderError.None || instr.Length == 0)
                {
                    ip++;
                    continue;
                }
                if (instr.Code != IcedCode.Int3)
                {
                    list.Add(instr);
                }
                ip = instr.NextIP;
            }
            return list;
        }

        /// <summary>True when a branch in <paramref name="fn"/> lands strictly inside (from, to).</summary>
        public static bool HasIncomingBranch(IReadOnlyList<Instruction> fn, ulong from, ulong to)
            => fn.Any(i => i.FlowControl is FlowControl.ConditionalBranch or FlowControl.UnconditionalBranch or FlowControl.Call
                && i.OpCount > 0 && i.GetOpKind(0) is OpKind.NearBranch16 or OpKind.NearBranch32 or OpKind.NearBranch64
                && i.NearBranchTarget > from && i.NearBranchTarget < to);

        // ---------------------------------------------------------------- internals

        private void RequireX64()
        {
            if (!pe.IsX64)
            {
                throw new PatchRefusedException(NotX64);
            }
        }

        private (ulong Start, string Key, IReadOnlyList<Instruction> Fn) Locate(ulong rva)
        {
            var i = Array.BinarySearch(methodStarts, rva);
            i = i >= 0 ? i : ~i - 1;
            if (i < 0)
            {
                throw new PatchRefusedException(NotInMethod);
            }
            var start = methodStarts[i];
            var fn = DecodeFunction(start);
            if (!fn.Any(x => x.IP == rva))
            {
                throw new PatchRefusedException(NotInMethod);
            }
            return (start, keyAtStart[start], fn);
        }

        /// <summary>Bytes available for "always return": the function's instructions plus the int3 padding right after them.</summary>
        private int ReturnRoom(ulong start)
        {
            var fn = DecodeFunction(start);
            var end = fn.Count == 0 ? start : fn[^1].NextIP;
            var limit = symbols.NextFunctionStart(start) ?? start + CodeReader.MaxBytes;
            var offset = pe.RvaToFileOffset(end);
            while (end < limit && offset < image.Length && image[offset] == Int3)
            {
                end++;
                offset++;
            }
            return (int)(end - start);
        }

        private static string ValueText(ReturnKind kind, object value)
        {
            var c = CultureInfo.InvariantCulture;
            switch (kind)
            {
                case ReturnKind.Void:
                    return "";
                case ReturnKind.Reference:
                    return value == null ? "null" : throw new PatchRefusedException(OutOfRange);
                case ReturnKind.Bool:
                    return value is bool b ? (b ? "true" : "false") : throw new PatchRefusedException(OutOfRange);
                case ReturnKind.Int32:
                {
                    var v = Convert.ToInt64(value, c);
                    return v is >= int.MinValue and <= uint.MaxValue ? v.ToString(c) : throw new PatchRefusedException(OutOfRange);
                }
                case ReturnKind.Int64:
                    return Convert.ToInt64(value, c).ToString(c);
                case ReturnKind.Single:
                    return Convert.ToSingle(value, c).ToString("R", c);
                case ReturnKind.Double:
                    return Convert.ToDouble(value, c).ToString("R", c);
                default:
                    throw new PatchRefusedException(UnsupportedReturn);
            }
        }

        /// <summary>x64 code that returns the value: eax/rax for integers and bool, xmm0 for floating point.</summary>
        private static byte[] ReturnCode(ReturnKind kind, string text)
        {
            var c = CultureInfo.InvariantCulture;
            byte[] Imm32(uint v) => [0xB8, (byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24)];          // mov eax, imm32
            byte[] Imm64(ulong v) => [0x48, 0xB8, .. BitConverter.GetBytes(v)];                                   // mov rax, imm64
            return kind switch
            {
                ReturnKind.Void => [0xC3],
                ReturnKind.Reference => [0x31, 0xC0, 0xC3],                                                         // xor eax,eax; ret
                ReturnKind.Bool => [.. Imm32(text == "true" ? 1u : 0u), 0xC3],
                ReturnKind.Int32 => [.. Imm32(unchecked((uint)long.Parse(text, c))), 0xC3],
                ReturnKind.Int64 => [.. Imm64(unchecked((ulong)long.Parse(text, c))), 0xC3],
                ReturnKind.Single => [.. Imm32(BitConverter.SingleToUInt32Bits(float.Parse(text, c))), 0x66, 0x0F, 0x6E, 0xC0, 0xC3], // movd xmm0,eax
                ReturnKind.Double => [.. Imm64(BitConverter.DoubleToUInt64Bits(double.Parse(text, c))), 0x66, 0x48, 0x0F, 0x6E, 0xC0, 0xC3], // movq xmm0,rax
                _ => throw new PatchRefusedException(UnsupportedReturn),
            };
        }

        private static Instruction WithImmediate(Instruction original, long value)
        {
            var op = Enumerable.Range(0, original.OpCount).Cast<int?>().FirstOrDefault(i => IsImmediate(original.GetOpKind(i!.Value)))
                ?? throw new PatchRefusedException(NoNumber);
            var kind = original.GetOpKind(op);
            var (min, max) = kind switch
            {
                OpKind.Immediate8 or OpKind.Immediate8_2nd => (sbyte.MinValue, (long)byte.MaxValue),
                OpKind.Immediate16 or OpKind.Immediate8to16 => (short.MinValue, (long)ushort.MaxValue),
                OpKind.Immediate32 or OpKind.Immediate8to32 => (int.MinValue, (long)uint.MaxValue),
                OpKind.Immediate8to64 or OpKind.Immediate32to64 => (int.MinValue, (long)int.MaxValue),
                _ => (long.MinValue, long.MaxValue),
            };
            if (value < min || value > max)
            {
                throw new PatchRefusedException(OutOfRange);
            }
            var instr = original;
            var fitsSbyte = kind == OpKind.Immediate8to32 ? unchecked((int)value) is >= sbyte.MinValue and <= sbyte.MaxValue
                : kind == OpKind.Immediate8to16 ? unchecked((short)value) is >= sbyte.MinValue and <= sbyte.MaxValue
                : value is >= sbyte.MinValue and <= sbyte.MaxValue;
            if (kind is OpKind.Immediate8to16 or OpKind.Immediate8to32 or OpKind.Immediate8to64 && !fitsSbyte)
            {
                var wider = kind == OpKind.Immediate8to16 ? "imm16" : "imm32";
                if (!Enum.TryParse<IcedCode>(original.Code.ToString().Replace("imm8", wider), out var code) || code == original.Code)
                {
                    throw new PatchRefusedException(DoesNotFit);
                }
                instr.Code = code;
                instr.SetOpKind(op, kind switch
                {
                    OpKind.Immediate8to16 => OpKind.Immediate16,
                    OpKind.Immediate8to32 => OpKind.Immediate32,
                    _ => OpKind.Immediate32to64,
                });
            }
            instr.SetImmediate(op, value);
            return instr;
        }

        private static bool IsImmediate(OpKind k) => k is OpKind.Immediate8 or OpKind.Immediate8_2nd or OpKind.Immediate16 or OpKind.Immediate32
            or OpKind.Immediate64 or OpKind.Immediate8to16 or OpKind.Immediate8to32 or OpKind.Immediate8to64 or OpKind.Immediate32to64;

        /// <summary>Instructions from the site that a 5-byte jmp would overwrite (whole instructions), checked for safety.</summary>
        private (int Length, List<Instruction> Instructions) PlanStolen(IReadOnlyList<Instruction> fn, ulong start, ulong site)
        {
            var list = new List<Instruction>();
            var length = 0;
            foreach (var i in fn.SkipWhile(x => x.IP != site))
            {
                list.Add(i);
                length += i.Length;
                if (length >= JmpRel32Length)
                {
                    break;
                }
            }
            if (length < JmpRel32Length)
            {
                throw new PatchRefusedException(PastEnd);
            }
            // A call made from the cave would leave a return address with no unwind information: an exception thrown
            // below it could not be unwound through the cave and the game would crash.
            if (list.Any(i => i.FlowControl is FlowControl.Call or FlowControl.IndirectCall or FlowControl.IndirectBranch))
            {
                throw new PatchRefusedException(StolenCall);
            }
            var whole = ScanFunction(start);
            if (whole.Any(i => i.FlowControl == FlowControl.IndirectBranch && i.OpCount > 0 && i.GetOpKind(0) == OpKind.Register))
            {
                throw new PatchRefusedException(JumpTable);
            }
            if (HasIncomingBranch(whole, site, site + (ulong)length))
            {
                throw new PatchRefusedException(IncomingBranch);
            }
            if (pe.HasRelocationIn(site, length))
            {
                throw new PatchRefusedException(Relocated);
            }
            if (pe.CannotAddSection != null)
            {
                throw new PatchRefusedException(pe.CannotAddSection);
            }
            return (length, list);
        }

        private (byte[] Bytes, (int Stolen, List<Instruction> Body)? Cave) BuildOne(CodePatch p, ulong start, ulong site)
        {
            switch (p.Kind)
            {
                case CodePatchKind.ReturnConstant:
                {
                    var (t, m, g) = targets.TryGetValue(p.MethodKey, out var target) ? target : throw new PatchRefusedException(SkipMissing);
                    var code = ReturnCode(ReturnKinds.Of(model.Game, m.MethodIndex), p.Value);
                    if (code.Length > ReturnRoom(start))
                    {
                        throw new PatchRefusedException(TooShort);
                    }
                    return (code, null);
                }
                case CodePatchKind.ChangeImmediate:
                {
                    var fn = DecodeFunction(start);
                    var original = fn.FirstOrDefault(x => x.IP == site);
                    if (original.Length == 0)
                    {
                        throw new PatchRefusedException(SkipBytes);
                    }
                    var changed = WithImmediate(original, long.Parse(p.Value, CultureInfo.InvariantCulture));
                    var bytes = Encode(changed, site);
                    if (bytes.Length <= original.Length)
                    {
                        return (Pad(bytes, original.Length), null);
                    }
                    var (stolen, instrs) = PlanStolen(fn, start, site);
                    var body = new List<Instruction> { changed };
                    body.AddRange(instrs.Skip(1));
                    body.Add(Instruction.CreateBranch(IcedCode.Jmp_rel32_64, site + (ulong)stolen));
                    return ([], (stolen, body));
                }
                case CodePatchKind.BranchAlways:
                {
                    var jcc = DecodeFunction(start).FirstOrDefault(x => x.IP == site);
                    if (!jcc.IsJccShortOrNear)
                    {
                        throw new PatchRefusedException(NotBranch);
                    }
                    var jmp = Instruction.CreateBranch(jcc.IsJccShort ? IcedCode.Jmp_rel8_64 : IcedCode.Jmp_rel32_64, jcc.NearBranchTarget);
                    return (Pad(Encode(jmp, site), jcc.Length), null);
                }
                case CodePatchKind.BranchNever:
                {
                    var jcc = DecodeFunction(start).FirstOrDefault(x => x.IP == site);
                    if (!jcc.IsJccShortOrNear || jcc.Length != p.Length)
                    {
                        throw new PatchRefusedException(NotBranch);
                    }
                    return (Enumerable.Repeat(Nop, p.Length).ToArray(), null);
                }
                default:
                    throw new PatchRefusedException(NotBranch);
            }
        }

        private byte[] AddCaves(byte[] patched, List<(ulong Site, int Stolen, List<Instruction> Body)> caves)
        {
            var caveBase = pe.NextSectionRva;
            var code = new List<byte>();
            foreach (var (site, stolen, body) in caves)
            {
                while (code.Count % 16 != 0)
                {
                    code.Add(Int3);
                }
                var caveRva = caveBase + (ulong)code.Count;
                var writer = new ListWriter();
                if (!BlockEncoder.TryEncode(64, new InstructionBlock(writer, body, caveRva), out var error, out _))
                {
                    throw new InvalidOperationException($"ERROR: code cave encoding failed: {error}");
                }
                code.AddRange(writer.Bytes);
                var jmp = Encode(Instruction.CreateBranch(IcedCode.Jmp_rel32_64, caveRva), site);
                Pad(jmp, stolen).CopyTo(patched, pe.RvaToFileOffset(site));
            }
            return PeCodeSection.AddSection(patched, CaveSectionName, code.ToArray());
        }

        private List<CodeLine> DecodeLines(byte[] bytes, PeCodeSection layout, ulong rva, int maxBytes, bool stopAtCaveReturn, out ulong back)
        {
            back = 0;
            var offset = layout.RvaToFileOffset(rva);
            var decoder = Decoder.Create(64, new ByteArrayCodeReader(bytes, offset, Math.Min(maxBytes, bytes.Length - offset)), rva);
            var formatter = new IntelFormatter();
            var output = new StringOutput();
            var lines = new List<CodeLine>();
            var consumed = 0;
            while (consumed < maxBytes)
            {
                decoder.Decode(out var instr);
                if (decoder.LastError != DecoderError.None)
                {
                    break;
                }
                consumed += instr.Length;
                formatter.Format(instr, output);
                CodeRef r = null;
                if (instr.FlowControl is FlowControl.ConditionalBranch or FlowControl.UnconditionalBranch or FlowControl.Call
                    && instr.OpCount > 0 && instr.GetOpKind(0) is OpKind.NearBranch16 or OpKind.NearBranch32 or OpKind.NearBranch64)
                {
                    r = new CodeRef(instr.FlowControl == FlowControl.Call ? RefKind.Call : RefKind.Jump, instr.NearBranchTarget, []);
                }
                lines.Add(new CodeLine(instr.IP, output.ToStringAndReset(), r));
                if (stopAtCaveReturn && instr.FlowControl == FlowControl.UnconditionalBranch && r != null && r.TargetRva < pe.NextSectionRva)
                {
                    back = r.TargetRva;
                    break;
                }
            }
            return lines;
        }

        private static byte[] Encode(Instruction instr, ulong rip)
        {
            var writer = new ListWriter();
            var encoder = Encoder.Create(64, writer);
            if (!encoder.TryEncode(instr, rip, out _, out var error))
            {
                throw new PatchRefusedException($"{DoesNotFit} ({error})");
            }
            return writer.Bytes.ToArray();
        }

        private static byte[] Pad(byte[] bytes, int length)
        {
            if (bytes.Length > length)
            {
                throw new PatchRefusedException(DoesNotFit);
            }
            return [.. bytes, .. Enumerable.Repeat(Nop, length - bytes.Length)];
        }

        private byte[] Read(ulong rva, int length) => image.AsSpan(pe.RvaToFileOffset(rva), length).ToArray();

        private bool SameBytes(ulong rva, string hex)
        {
            try
            {
                return Hex(Read(rva, hex.Length / 2)) == hex;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private static string Hex(byte[] bytes) => Convert.ToHexString(bytes);

        private static string Format(Instruction instr)
        {
            var output = new StringOutput();
            new IntelFormatter().Format(instr, output);
            return output.ToStringAndReset();
        }

        private sealed class ListWriter : CodeWriter
        {
            public List<byte> Bytes { get; } = [];

            public override void WriteByte(byte value) => Bytes.Add(value);
        }
    }
}
