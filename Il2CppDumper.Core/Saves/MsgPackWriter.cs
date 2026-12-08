using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace Il2CppDumper.Saves
{
    /// <summary>
    /// Writes a MessagePack tree: values that are unchanged (and contain nothing changed) are copied from the original
    /// buffer; everything else is encoded the way MessagePack-CSharp (the game's library) writes it.
    /// </summary>
    public static class MsgPackWriter
    {
        public static byte[] Write(MsgValue root, byte[] original)
        {
            var output = new List<byte>(original.Length + 64);
            Write(root, original, output);
            return output.ToArray();
        }

        /// <summary>Encodes a value without an original buffer (every part is written anew).</summary>
        public static byte[] Encode(MsgValue value)
        {
            var output = new List<byte>();
            Write(value, null, output);
            return output.ToArray();
        }

        private static void Write(MsgValue v, byte[] original, List<byte> o)
        {
            if (original != null && !v.IsDirty())
            {
                o.AddRange(new ReadOnlySpan<byte>(original, v.Start, v.End - v.Start));
                return;
            }
            switch (v.Kind)
            {
                case MsgKind.Nil:
                    o.Add(0xc0);
                    break;
                case MsgKind.Bool:
                    o.Add(v.Bool ? (byte)0xc3 : (byte)0xc2);
                    break;
                case MsgKind.Int:
                    WriteInt(v.Int, o);
                    break;
                case MsgKind.Float32:
                    o.Add(0xca);
                    Big(o, 4, b => BinaryPrimitives.WriteSingleBigEndian(b, (float)v.Float));
                    break;
                case MsgKind.Float64:
                    o.Add(0xcb);
                    Big(o, 8, b => BinaryPrimitives.WriteDoubleBigEndian(b, v.Float));
                    break;
                case MsgKind.Str:
                {
                    var bytes = Encoding.UTF8.GetBytes(v.Str);
                    Header(o, bytes.Length, 0xa0, 31, 0xd9, 0xda, 0xdb);
                    o.AddRange(bytes);
                    break;
                }
                case MsgKind.Bin:
                    Header(o, v.Bin.Length, 0, -1, 0xc4, 0xc5, 0xc6);
                    o.AddRange(v.Bin);
                    break;
                case MsgKind.Array:
                    Header(o, v.Items.Count, 0x90, 15, 0, 0xdc, 0xdd);
                    foreach (var item in v.Items)
                    {
                        Write(item, original, o);
                    }
                    break;
                case MsgKind.Map:
                    Header(o, v.Items.Count / 2, 0x80, 15, 0, 0xde, 0xdf);
                    foreach (var item in v.Items)
                    {
                        Write(item, original, o);
                    }
                    break;
                default:
                    // Ext values are never edited; an ext that must be re-encoded has no original to copy.
                    throw new InvalidOperationException("ext values cannot be re-encoded");
            }
        }

        /// <summary>MessagePack-CSharp: non-negative values use the smallest unsigned form, negative ones the smallest signed form.</summary>
        private static void WriteInt(Int128 value, List<byte> o)
        {
            if (value >= 0)
            {
                if (value <= 0x7f)
                {
                    o.Add((byte)value);
                }
                else if (value <= byte.MaxValue)
                {
                    o.Add(0xcc);
                    o.Add((byte)value);
                }
                else if (value <= ushort.MaxValue)
                {
                    o.Add(0xcd);
                    Big(o, 2, b => BinaryPrimitives.WriteUInt16BigEndian(b, (ushort)value));
                }
                else if (value <= uint.MaxValue)
                {
                    o.Add(0xce);
                    Big(o, 4, b => BinaryPrimitives.WriteUInt32BigEndian(b, (uint)value));
                }
                else if (value <= ulong.MaxValue)
                {
                    o.Add(0xcf);
                    Big(o, 8, b => BinaryPrimitives.WriteUInt64BigEndian(b, (ulong)value));
                }
                else
                {
                    throw new ArgumentOutOfRangeException(nameof(value));
                }
            }
            else if (value >= -32)
            {
                o.Add(unchecked((byte)(sbyte)value));
            }
            else if (value >= sbyte.MinValue)
            {
                o.Add(0xd0);
                o.Add(unchecked((byte)(sbyte)value));
            }
            else if (value >= short.MinValue)
            {
                o.Add(0xd1);
                Big(o, 2, b => BinaryPrimitives.WriteInt16BigEndian(b, (short)value));
            }
            else if (value >= int.MinValue)
            {
                o.Add(0xd2);
                Big(o, 4, b => BinaryPrimitives.WriteInt32BigEndian(b, (int)value));
            }
            else if (value >= long.MinValue)
            {
                o.Add(0xd3);
                Big(o, 8, b => BinaryPrimitives.WriteInt64BigEndian(b, (long)value));
            }
            else
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }
        }

        /// <param name="fix">Fix-form base byte (0 = none), used when length &lt;= fixMax.</param>
        /// <param name="b8">8-bit length form (0 = none).</param>
        private static void Header(List<byte> o, int length, byte fix, int fixMax, byte b8, byte b16, byte b32)
        {
            if (fix != 0 && length <= fixMax)
            {
                o.Add((byte)(fix | length));
            }
            else if (b8 != 0 && length <= byte.MaxValue)
            {
                o.Add(b8);
                o.Add((byte)length);
            }
            else if (length <= ushort.MaxValue)
            {
                o.Add(b16);
                Big(o, 2, b => BinaryPrimitives.WriteUInt16BigEndian(b, (ushort)length));
            }
            else
            {
                o.Add(b32);
                Big(o, 4, b => BinaryPrimitives.WriteUInt32BigEndian(b, (uint)length));
            }
        }

        private delegate void SpanWriter(Span<byte> span);

        private static void Big(List<byte> o, int size, SpanWriter write)
        {
            Span<byte> buffer = stackalloc byte[8];
            write(buffer[..size]);
            foreach (var b in buffer[..size])
            {
                o.Add(b);
            }
        }
    }
}
