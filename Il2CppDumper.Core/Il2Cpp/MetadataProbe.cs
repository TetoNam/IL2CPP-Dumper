using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Il2CppDumper
{
    public enum HeaderLayout
    {
        /// <summary>Metadata v16–v31: header is (offset, size) pairs.</summary>
        OffsetSize,
        /// <summary>Newer metadata (seen at v108, Unity 6000.6): header is (offset, size, count) triples.</summary>
        OffsetSizeCount,
    }

    /// <param name="Count">0 for <see cref="HeaderLayout.OffsetSize"/>.</param>
    public sealed record MetadataSection(uint Offset, uint Size, uint Count);

    public sealed record MetadataInfo(int Version, HeaderLayout Layout, IReadOnlyList<MetadataSection> Sections);

    /// <summary>
    /// Reads the global-metadata.dat header without assuming a version-specific struct:
    /// magic, version, and the section table. The first section offset equals the header size.
    /// </summary>
    public static class MetadataProbe
    {
        public const uint Magic = 0xFAB11BAF;

        public static MetadataInfo ProbeFile(string path) => Probe(File.ReadAllBytes(path));

        public static MetadataInfo Probe(ReadOnlySpan<byte> data)
        {
            if (data.Length < 12 || BinaryPrimitives.ReadUInt32LittleEndian(data) != Magic)
            {
                throw new InvalidDataException("ERROR: Not a global-metadata.dat file (bad magic).");
            }
            var version = BinaryPrimitives.ReadInt32LittleEndian(data[4..]);
            var headerSize = BinaryPrimitives.ReadUInt32LittleEndian(data[8..]);
            if (headerSize < 8 || headerSize > data.Length)
            {
                throw new InvalidDataException($"ERROR: Metadata header size {headerSize} is out of range.");
            }

            var triples = TryReadTriples(data, headerSize);
            if (triples != null)
            {
                return new MetadataInfo(version, HeaderLayout.OffsetSizeCount, triples);
            }

            var pairs = new List<MetadataSection>();
            for (var p = 8; p + 8 <= headerSize; p += 8)
            {
                pairs.Add(new MetadataSection(
                    BinaryPrimitives.ReadUInt32LittleEndian(data[p..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(data[(p + 4)..]),
                    0));
            }
            return new MetadataInfo(version, HeaderLayout.OffsetSize, pairs);
        }

        /// <summary>
        /// Triples when the first section starts right after the header and every section lies inside the file after the
        /// header without overlapping another. Sections need not be contiguous: game file edits move the string literal
        /// data block to the end of the file, and libil2cpp only reads the offsets.
        /// </summary>
        private static List<MetadataSection> TryReadTriples(ReadOnlySpan<byte> data, uint headerSize)
        {
            if ((headerSize - 8) % 12 != 0)
            {
                return null;
            }
            var list = new List<MetadataSection>();
            for (var p = 8; p + 12 <= headerSize; p += 12)
            {
                var s = new MetadataSection(
                    BinaryPrimitives.ReadUInt32LittleEndian(data[p..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(data[(p + 4)..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(data[(p + 8)..]));
                if (list.Count == 0 ? s.Offset != headerSize : s.Offset < headerSize)
                {
                    return null;
                }
                if ((ulong)s.Offset + s.Size > (ulong)data.Length)
                {
                    return null;
                }
                list.Add(s);
            }
            if (list.Count == 0)
            {
                return null;
            }
            ulong previousEnd = headerSize;
            foreach (var s in list.Where(x => x.Size > 0).OrderBy(x => x.Offset))
            {
                if (s.Offset < previousEnd)
                {
                    return null; // overlapping sections: these words are not triples
                }
                previousEnd = (ulong)s.Offset + s.Size;
            }
            return list;
        }
    }
}
