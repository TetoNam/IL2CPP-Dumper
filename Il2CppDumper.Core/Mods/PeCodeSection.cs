using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Il2CppDumper.Mods
{
    /// <summary>
    /// Just enough PE reading and writing for game file edits: section table, base relocations, the security (signature)
    /// directory, and appending one executable section for code caves.
    /// </summary>
    public sealed class PeCodeSection
    {
        private const ushort MachineAmd64 = 0x8664;
        private const uint CodeExecuteRead = 0x60000020; // CNT_CODE | MEM_EXECUTE | MEM_READ
        private const uint MemExecute = 0x20000000;
        private const int SectionHeaderSize = 40;

        private readonly List<Section> sections = [];
        private readonly SortedSet<ulong> relocations = [];

        private int coffOffset;
        private int optionalOffset;
        private int sectionTableOffset;
        private uint sizeOfHeaders;

        private sealed record Section(string Name, uint VirtualSize, uint VirtualAddress, uint SizeOfRawData, uint PointerToRawData, uint Characteristics);

        public bool IsX64 { get; private set; }
        public ulong ImageBase { get; private set; }
        public uint SectionAlignment { get; private set; }
        public uint FileAlignment { get; private set; }
        public IReadOnlyList<string> SectionNames => sections.Select(s => s.Name).ToList();
        public IReadOnlyCollection<ulong> RelocationRvas => relocations;

        /// <summary>File offset of the security (certificate) data directory entry.</summary>
        public int SecurityDirectoryFileOffset { get; private set; }

        /// <summary>File offset where the first section's raw data starts.</summary>
        public int FirstSectionFileOffset => (int)sections.Where(s => s.SizeOfRawData > 0).Min(s => s.PointerToRawData);

        /// <summary>Where a new section would be placed (aligned after the last one).</summary>
        public ulong NextSectionRva => Align(sections.Max(s => (ulong)s.VirtualAddress + Math.Max(s.VirtualSize, s.SizeOfRawData)), SectionAlignment);

        /// <summary>Why a code section cannot be added (Korean), or null.</summary>
        public string CannotAddSection { get; private set; }

        public static PeCodeSection Read(byte[] image)
        {
            var pe = new PeCodeSection();
            var span = image.AsSpan();
            var lfanew = BinaryPrimitives.ReadInt32LittleEndian(span[0x3C..]);
            if (BinaryPrimitives.ReadUInt32LittleEndian(span[lfanew..]) != 0x00004550)
            {
                throw new InvalidOperationException("ERROR: not a PE file.");
            }
            pe.coffOffset = lfanew + 4;
            var machine = BinaryPrimitives.ReadUInt16LittleEndian(span[pe.coffOffset..]);
            var numberOfSections = BinaryPrimitives.ReadUInt16LittleEndian(span[(pe.coffOffset + 2)..]);
            var sizeOfOptional = BinaryPrimitives.ReadUInt16LittleEndian(span[(pe.coffOffset + 16)..]);
            pe.optionalOffset = pe.coffOffset + 20;
            pe.sectionTableOffset = pe.optionalOffset + sizeOfOptional;
            pe.IsX64 = machine == MachineAmd64;
            var magic = BinaryPrimitives.ReadUInt16LittleEndian(span[pe.optionalOffset..]);
            var pe32Plus = magic == 0x20B;
            pe.ImageBase = pe32Plus
                ? BinaryPrimitives.ReadUInt64LittleEndian(span[(pe.optionalOffset + 24)..])
                : BinaryPrimitives.ReadUInt32LittleEndian(span[(pe.optionalOffset + 28)..]);
            pe.SectionAlignment = BinaryPrimitives.ReadUInt32LittleEndian(span[(pe.optionalOffset + 32)..]);
            pe.FileAlignment = BinaryPrimitives.ReadUInt32LittleEndian(span[(pe.optionalOffset + 36)..]);
            pe.sizeOfHeaders = BinaryPrimitives.ReadUInt32LittleEndian(span[(pe.optionalOffset + 60)..]);
            var dataDirectories = pe.optionalOffset + (pe32Plus ? 112 : 96);
            pe.SecurityDirectoryFileOffset = dataDirectories + 4 * 8;
            var relocDir = dataDirectories + 5 * 8;

            for (var i = 0; i < numberOfSections; i++)
            {
                var h = span[(pe.sectionTableOffset + i * SectionHeaderSize)..];
                pe.sections.Add(new Section(
                    Encoding.ASCII.GetString(h[..8]).TrimEnd('\0'),
                    BinaryPrimitives.ReadUInt32LittleEndian(h[8..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(h[12..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(h[16..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(h[20..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(h[36..])));
            }

            var relocRva = BinaryPrimitives.ReadUInt32LittleEndian(span[relocDir..]);
            var relocSize = BinaryPrimitives.ReadUInt32LittleEndian(span[(relocDir + 4)..]);
            if (relocRva != 0 && relocSize != 0)
            {
                var p = pe.RvaToFileOffset(relocRva);
                var end = p + (int)relocSize;
                while (p + 8 <= end)
                {
                    var page = BinaryPrimitives.ReadUInt32LittleEndian(span[p..]);
                    var blockSize = BinaryPrimitives.ReadUInt32LittleEndian(span[(p + 4)..]);
                    if (blockSize < 8)
                    {
                        break;
                    }
                    for (var e = p + 8; e + 2 <= p + blockSize; e += 2)
                    {
                        var entry = BinaryPrimitives.ReadUInt16LittleEndian(span[e..]);
                        if (entry >> 12 != 0) // type 0 = padding
                        {
                            pe.relocations.Add(page + (uint)(entry & 0xFFF));
                        }
                    }
                    p += (int)blockSize;
                }
            }

            var securitySize = BinaryPrimitives.ReadUInt32LittleEndian(span[(pe.SecurityDirectoryFileOffset + 4)..]);
            var tableEnd = pe.sectionTableOffset + (numberOfSections + 1) * SectionHeaderSize;
            if (securitySize != 0)
            {
                pe.CannotAddSection = "이 실행 파일은 서명되어 있어 우회 코드를 넣을 수 없습니다";
            }
            else if (tableEnd > pe.sizeOfHeaders || tableEnd > pe.FirstSectionFileOffset
                || span.Slice(tableEnd - SectionHeaderSize, SectionHeaderSize).IndexOfAnyExcept((byte)0) >= 0)
            {
                // The slot for the new header must be free: bound-import data or other header data can sit there.
                pe.CannotAddSection = "이 실행 파일에는 우회 코드를 넣을 자리가 없습니다";
            }
            return pe;
        }

        public int RvaToFileOffset(ulong rva)
        {
            foreach (var s in sections)
            {
                if (rva >= s.VirtualAddress && rva < (ulong)s.VirtualAddress + Math.Max(s.VirtualSize, s.SizeOfRawData))
                {
                    return (int)(rva - s.VirtualAddress + s.PointerToRawData);
                }
            }
            throw new ArgumentOutOfRangeException(nameof(rva), $"RVA 0x{rva:X} is not in any section");
        }

        public bool IsExecutable(ulong rva) => sections.Any(s => rva >= s.VirtualAddress
            && rva < (ulong)s.VirtualAddress + Math.Max(s.VirtualSize, s.SizeOfRawData) && (s.Characteristics & MemExecute) != 0);

        /// <summary>True when any base relocation patches a byte in [rva, rva + length).</summary>
        public bool HasRelocationIn(ulong rva, int length)
        {
            // A relocation entry covers 8 bytes (DIR64) or 4 (HIGHLOW) starting at its RVA; check both overlaps.
            return relocations.GetViewBetween(rva >= 8 ? rva - 7 : 0, rva + (ulong)Math.Max(length, 0)).Any(r => r + 8 > rva && r < rva + (ulong)length);
        }

        /// <summary>Appends an executable section holding <paramref name="code"/> at <see cref="NextSectionRva"/>.</summary>
        public static byte[] AddSection(byte[] image, string name, byte[] code)
        {
            var pe = Read(image);
            if (pe.CannotAddSection != null)
            {
                throw new InvalidOperationException(pe.CannotAddSection);
            }
            var rva = (uint)pe.NextSectionRva;
            var rawOffset = (uint)Align((ulong)image.Length, pe.FileAlignment);
            var rawSize = (uint)Align((ulong)code.Length, pe.FileAlignment);
            var result = new byte[rawOffset + rawSize];
            Buffer.BlockCopy(image, 0, result, 0, image.Length);
            Buffer.BlockCopy(code, 0, result, (int)rawOffset, code.Length);

            var header = result.AsSpan(pe.sectionTableOffset + pe.sections.Count * SectionHeaderSize, SectionHeaderSize);
            header.Clear();
            Encoding.ASCII.GetBytes(name.PadRight(8, '\0')[..8]).CopyTo(header);
            BinaryPrimitives.WriteUInt32LittleEndian(header[8..], (uint)code.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(header[12..], rva);
            BinaryPrimitives.WriteUInt32LittleEndian(header[16..], rawSize);
            BinaryPrimitives.WriteUInt32LittleEndian(header[20..], rawOffset);
            BinaryPrimitives.WriteUInt32LittleEndian(header[36..], CodeExecuteRead);

            var span = result.AsSpan();
            BinaryPrimitives.WriteUInt16LittleEndian(span[(pe.coffOffset + 2)..], (ushort)(pe.sections.Count + 1));
            BinaryPrimitives.WriteUInt32LittleEndian(span[(pe.optionalOffset + 56)..], (uint)Align((ulong)rva + (ulong)code.Length, pe.SectionAlignment)); // SizeOfImage
            BinaryPrimitives.WriteUInt32LittleEndian(span[(pe.optionalOffset + 64)..], 0); // CheckSum (not verified for user-mode DLLs)
            return result;
        }

        private static ulong Align(ulong value, uint alignment) => alignment == 0 ? value : (value + alignment - 1) / alignment * alignment;
    }
}
