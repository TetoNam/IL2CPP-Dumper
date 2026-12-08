using System;
using System.Collections.Generic;
using Iced.Intel;

namespace Il2CppDumper.Code
{
    public enum RefKind { Call, Jump, Data }

    /// <param name="Names">Empty when the target is unknown: the view then shows only the address.</param>
    public sealed record CodeRef(RefKind Kind, ulong TargetRva, IReadOnlyList<string> Names);

    public sealed record CodeLine(ulong Rva, string Text, CodeRef Ref);

    public sealed record Disassembly(ulong StartRva, ulong EndRva, bool Truncated, IReadOnlyList<CodeLine> Lines);

    /// <summary>Disassembles x86/x64 code of a PE binary and names call targets and metadata slots from <see cref="SymbolMap"/>.</summary>
    public sealed class CodeReader
    {
        public const int MaxBytes = 0x10000;

        private readonly LoadedGame game;
        private readonly SymbolMap symbols;
        private readonly byte[] image; // own copy: the engine stream is not thread-safe and is used by output writing

        /// <summary>Copies the binary once; create it while no other engine work is running.</summary>
        public CodeReader(LoadedGame game, SymbolMap symbols)
        {
            this.game = game;
            this.symbols = symbols;
            image = IsSupported ? game.Il2Cpp.CopyAllBytes() : [];
        }

        /// <summary>Only PE (Windows) binaries in phase 1.</summary>
        public bool IsSupported => game.Il2Cpp is PE;

        /// <summary>Whether the instruction at <paramref name="rva"/> holds an immediate number, and whether it is a conditional jump.</summary>
        public (bool HasImmediate, bool IsConditionalBranch) Classify(ulong rva)
        {
            if (!IsSupported)
            {
                return (false, false);
            }
            var il2Cpp = game.Il2Cpp;
            var offset = (long)il2Cpp.MapVATR(il2Cpp.ImageBase + rva);
            if (offset <= 0 || offset >= image.LongLength)
            {
                return (false, false);
            }
            var decoder = Decoder.Create(il2Cpp.Is32Bit ? 32 : 64,
                new ByteArrayCodeReader(image, (int)offset, (int)Math.Min(16, image.LongLength - offset)), il2Cpp.ImageBase + rva);
            decoder.Decode(out var instr);
            if (decoder.LastError != DecoderError.None)
            {
                return (false, false);
            }
            var hasImmediate = false;
            for (var i = 0; i < instr.OpCount; i++)
            {
                hasImmediate |= instr.GetOpKind(i) is OpKind.Immediate8 or OpKind.Immediate8_2nd or OpKind.Immediate16 or OpKind.Immediate32
                    or OpKind.Immediate64 or OpKind.Immediate8to16 or OpKind.Immediate8to32 or OpKind.Immediate8to64 or OpKind.Immediate32to64;
            }
            return (hasImmediate, instr.IsJccShortOrNear);
        }

        public Disassembly Disassemble(ulong startRva)
        {
            if (!IsSupported)
            {
                throw new NotSupportedException("이 형식은 코드 보기를 지원하지 않습니다");
            }
            var il2Cpp = game.Il2Cpp;
            var next = symbols.NextFunctionStart(startRva);
            var truncated = next == null || next.Value - startRva > MaxBytes;
            var endRva = truncated ? startRva + MaxBytes : next.Value;
            var imageBase = il2Cpp.ImageBase;
            var startVa = imageBase + startRva;

            // MapVATR on PE only computes from the section table; bytes come from the private copy.
            var offset = (long)il2Cpp.MapVATR(startVa);
            if (offset <= 0 || offset >= image.LongLength)
            {
                return new Disassembly(startRva, startRva, false, []); // not inside any section of the file: nothing to show
            }
            var length = (int)Math.Max(0, Math.Min((long)(endRva - startRva), image.LongLength - offset));
            var bytes = new byte[length];
            Array.Copy(image, offset, bytes, 0, length);

            var bitness = il2Cpp.Is32Bit ? 32 : 64;
            var decoder = Decoder.Create(bitness, new ByteArrayCodeReader(bytes), startVa);
            var formatter = new IntelFormatter();
            var output = new StringOutput();
            var lines = new List<CodeLine>();
            var endVa = startVa + (ulong)bytes.Length;
            while (decoder.IP < endVa)
            {
                decoder.Decode(out var instr);
                if (decoder.LastError == DecoderError.NoMoreBytes)
                {
                    break; // last instruction crosses the end of the range
                }
                formatter.Format(instr, output);
                lines.Add(new CodeLine(instr.IP - imageBase, output.ToStringAndReset(), RefOf(instr, imageBase)));
            }
            var actualEnd = lines.Count == 0 ? endRva : Math.Max(endRva, decoder.IP - imageBase);
            return new Disassembly(startRva, Math.Min(actualEnd, endRva), truncated, lines);
        }

        private CodeRef RefOf(in Instruction instr, ulong imageBase)
        {
            var flow = instr.FlowControl;
            if ((flow == FlowControl.Call || flow == FlowControl.UnconditionalBranch || flow == FlowControl.ConditionalBranch)
                && instr.OpCount > 0 && IsNearBranch(instr.GetOpKind(0)))
            {
                var target = instr.NearBranchTarget;
                if (target < imageBase)
                {
                    return null;
                }
                var rva = target - imageBase;
                return new CodeRef(flow == FlowControl.Call ? RefKind.Call : RefKind.Jump, rva, symbols.MethodNamesAt(rva));
            }
            for (var i = 0; i < instr.OpCount; i++)
            {
                if (instr.GetOpKind(i) != OpKind.Memory)
                {
                    continue;
                }
                ulong va;
                if (instr.IsIPRelativeMemoryOperand)
                {
                    va = instr.IPRelativeMemoryAddress;
                }
                else if (game.Il2Cpp.Is32Bit && instr.MemoryBase == Register.None && instr.MemoryIndex == Register.None)
                {
                    va = instr.MemoryDisplacement32; // x86 absolute address
                }
                else
                {
                    return null;
                }
                if (va < imageBase)
                {
                    return null;
                }
                var name = symbols.DataNameAt(va - imageBase);
                return name == null ? null : new CodeRef(RefKind.Data, va - imageBase, [name]);
            }
            return null;
        }

        private static bool IsNearBranch(OpKind k) => k == OpKind.NearBranch16 || k == OpKind.NearBranch32 || k == OpKind.NearBranch64;
    }
}
