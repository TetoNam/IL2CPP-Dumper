using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace Il2CppDumper.Mods
{
    /// <summary>
    /// Reads and rewrites the string literals of a v108 global-metadata.dat (libil2cpp 6000.6: stringLiterals is an int32
    /// dataIndex table with one entry more than there are literals; length = next - this; UTF-8 data starts at
    /// stringLiteralData.offset). The table is rewritten in place and the new data block is appended at the end of the file,
    /// so no other section moves.
    /// </summary>
    public static class MetadataStringWriter
    {
        private const int Sanity = unchecked((int)0xFAB11BAF);
        private const int SupportedVersion = 108;
        private const int TableSection = 0;
        private const int DataSection = 1;

        public static IReadOnlyList<string> ReadAll(byte[] metadata)
        {
            var (table, data) = Sections(metadata);
            var count = (int)(table.Size / 4) - 1;
            var result = new string[count];
            for (var i = 0; i < count; i++)
            {
                var (start, length) = Slice(metadata, table, data, i);
                result[i] = Encoding.UTF8.GetString(metadata, (int)(data.Offset + start), length);
            }
            return result;
        }

        public static byte[] Rewrite(byte[] metadata, IReadOnlyDictionary<int, string> edits)
        {
            var (table, data) = Sections(metadata);
            var count = (int)(table.Size / 4) - 1;
            foreach (var index in edits.Keys)
            {
                if (index < 0 || index >= count)
                {
                    throw new ArgumentOutOfRangeException(nameof(edits), index, $"string literal index must be 0..{count - 1}");
                }
            }
            if (edits.Count == 0)
            {
                return (byte[])metadata.Clone();
            }

            var block = new List<byte>((int)data.Size + 1024);
            var offsets = new uint[count + 1];
            for (var i = 0; i < count; i++)
            {
                offsets[i] = (uint)block.Count;
                if (edits.TryGetValue(i, out var text))
                {
                    block.AddRange(Encoding.UTF8.GetBytes(text));
                }
                else
                {
                    var (start, length) = Slice(metadata, table, data, i);
                    block.AddRange(new ReadOnlySpan<byte>(metadata, (int)(data.Offset + start), length).ToArray());
                }
            }
            offsets[count] = (uint)block.Count;

            var newDataOffset = (metadata.Length + 3) & ~3;
            var result = new byte[newDataOffset + block.Count];
            Buffer.BlockCopy(metadata, 0, result, 0, metadata.Length);
            block.CopyTo(result, newDataOffset);
            for (var i = 0; i <= count; i++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan((int)table.Offset + i * 4), offsets[i]);
            }
            // header section 1: {offset, size, count}; count (number of literals) stays.
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(8 + 12 * DataSection), (uint)newDataOffset);
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(8 + 12 * DataSection + 4), (uint)block.Count);
            return result;
        }

        /// <summary>True when the file carries this tool's rewrite: the string data section was moved past the section
        /// that follows it (Unity writes the sections in index order, <see cref="Rewrite"/> appends the data at the end).</summary>
        public static bool IsRewritten(byte[] metadata)
        {
            if (metadata.Length < 8 + 12 * 3 || BinaryPrimitives.ReadInt32LittleEndian(metadata) != Sanity
                || BinaryPrimitives.ReadInt32LittleEndian(metadata.AsSpan(4)) != SupportedVersion)
            {
                return false;
            }
            var data = BinaryPrimitives.ReadUInt32LittleEndian(metadata.AsSpan(8 + 12 * DataSection));
            var next = BinaryPrimitives.ReadUInt32LittleEndian(metadata.AsSpan(8 + 12 * (DataSection + 1)));
            return data > next;
        }

        private static (int Start, int Length) Slice(byte[] metadata, MetadataSection table, MetadataSection data, int i)
        {
            var start = BinaryPrimitives.ReadUInt32LittleEndian(metadata.AsSpan((int)table.Offset + i * 4));
            var next = BinaryPrimitives.ReadUInt32LittleEndian(metadata.AsSpan((int)table.Offset + (i + 1) * 4));
            if (next < start || next > data.Size)
            {
                throw new InvalidOperationException($"ERROR: string literal {i} has an invalid range ({start}..{next}).");
            }
            return ((int)start, (int)(next - start));
        }

        private static (MetadataSection Table, MetadataSection Data) Sections(byte[] metadata)
        {
            if (metadata.Length < 8 + 12 * 2 || BinaryPrimitives.ReadInt32LittleEndian(metadata) != Sanity
                || BinaryPrimitives.ReadInt32LittleEndian(metadata.AsSpan(4)) != SupportedVersion)
            {
                throw new NotSupportedException("이 버전은 아직 수정을 지원하지 않습니다");
            }
            MetadataSection Read(int i) => new(
                BinaryPrimitives.ReadUInt32LittleEndian(metadata.AsSpan(8 + 12 * i)),
                BinaryPrimitives.ReadUInt32LittleEndian(metadata.AsSpan(8 + 12 * i + 4)),
                BinaryPrimitives.ReadUInt32LittleEndian(metadata.AsSpan(8 + 12 * i + 8)));
            var table = Read(TableSection);
            var data = Read(DataSection);
            if (table.Size < 4 || table.Size % 4 != 0 || table.Offset + table.Size > metadata.Length || data.Offset + data.Size > metadata.Length)
            {
                throw new InvalidOperationException("ERROR: v108 string literal sections are out of range.");
            }
            return (table, data);
        }
    }
}
