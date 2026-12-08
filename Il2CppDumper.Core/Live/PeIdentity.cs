using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Il2CppDumper.Mods;

namespace Il2CppDumper.Live
{
    /// <summary>
    /// What identifies a built binary's code layout: the link timestamp and the section table. A game file edited by
    /// phase 2 keeps both and only gains a trailing ".il2dmp" cave section, so it still counts as the same code.
    /// </summary>
    public sealed record PeIdentity(uint TimeDateStamp, IReadOnlyList<(string Name, uint Rva, uint Size)> Sections)
    {
        public static PeIdentity Of(ReadOnlySpan<byte> header)
        {
            var lfanew = BinaryPrimitives.ReadInt32LittleEndian(header[0x3C..]);
            var coff = lfanew + 4;
            var count = BinaryPrimitives.ReadUInt16LittleEndian(header[(coff + 2)..]);
            var stamp = BinaryPrimitives.ReadUInt32LittleEndian(header[(coff + 4)..]);
            var table = coff + 20 + BinaryPrimitives.ReadUInt16LittleEndian(header[(coff + 16)..]);
            var sections = new List<(string, uint, uint)>();
            for (var i = 0; i < count; i++)
            {
                var h = header.Slice(table + i * 40, 40);
                sections.Add((Encoding.ASCII.GetString(h[..8]).TrimEnd('\0'),
                    BinaryPrimitives.ReadUInt32LittleEndian(h[12..]), BinaryPrimitives.ReadUInt32LittleEndian(h[8..])));
            }
            return new PeIdentity(stamp, sections);
        }

        public bool SameCode(PeIdentity other)
            => TimeDateStamp == other.TimeDateStamp && Code(Sections).SequenceEqual(Code(other.Sections));

        private static IEnumerable<(string, uint, uint)> Code(IReadOnlyList<(string Name, uint Rva, uint Size)> sections)
            => sections.Count > 0 && sections[^1].Name == CodePatcher.CaveSectionName ? sections.Take(sections.Count - 1) : sections;
    }
}
