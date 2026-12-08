using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace Il2CppDumper.Saves
{
    /// <summary>Reads one complete MessagePack value; anything left over or missing is an error.</summary>
    public static class MsgPackReader
    {
        private const int MaxDepth = 64;

        public static MsgValue Read(byte[] data)
        {
            var pos = 0;
            var value = ReadValue(data, ref pos, 0);
            if (pos != data.Length)
            {
                throw new SaveFormatException($"MessagePack: {data.Length - pos} bytes left after the value");
            }
            return value;
        }

        private static MsgValue ReadValue(byte[] d, ref int pos, int depth)
        {
            if (depth > MaxDepth)
            {
                throw new SaveFormatException("MessagePack: nested too deeply");
            }
            var start = pos;
            var t = Byte(d, ref pos);
            MsgValue v;
            if (t <= 0x7f)
            {
                v = Int(start, pos, t);
            }
            else if (t >= 0xe0)
            {
                v = Int(start, pos, (sbyte)t);
            }
            else if (t is >= 0x80 and <= 0x8f)
            {
                return Container(d, ref pos, start, MsgKind.Map, t & 0x0f, depth);
            }
            else if (t is >= 0x90 and <= 0x9f)
            {
                return Container(d, ref pos, start, MsgKind.Array, t & 0x0f, depth);
            }
            else if (t is >= 0xa0 and <= 0xbf)
            {
                v = Str(d, ref pos, start, t & 0x1f);
            }
            else
            {
                switch (t)
                {
                    case 0xc0: v = MsgValue.Read(MsgKind.Nil, start, pos); break;
                    case 0xc2:
                    case 0xc3:
                        v = MsgValue.Read(MsgKind.Bool, start, pos);
                        v.SetBool(t == 0xc3);
                        break;
                    case 0xc4: v = Bin(d, ref pos, start, Byte(d, ref pos)); break;
                    case 0xc5: v = Bin(d, ref pos, start, BinaryPrimitives.ReadUInt16BigEndian(Take(d, ref pos, 2))); break;
                    case 0xc6: v = Bin(d, ref pos, start, Length(BinaryPrimitives.ReadUInt32BigEndian(Take(d, ref pos, 4)))); break;
                    case 0xc7: v = Ext(d, ref pos, start, Byte(d, ref pos)); break;
                    case 0xc8: v = Ext(d, ref pos, start, BinaryPrimitives.ReadUInt16BigEndian(Take(d, ref pos, 2))); break;
                    case 0xc9: v = Ext(d, ref pos, start, Length(BinaryPrimitives.ReadUInt32BigEndian(Take(d, ref pos, 4)))); break;
                    case 0xca:
                        v = MsgValue.Read(MsgKind.Float32, start, 0);
                        v.SetFloat(BinaryPrimitives.ReadSingleBigEndian(Take(d, ref pos, 4)));
                        break;
                    case 0xcb:
                        v = MsgValue.Read(MsgKind.Float64, start, 0);
                        v.SetFloat(BinaryPrimitives.ReadDoubleBigEndian(Take(d, ref pos, 8)));
                        break;
                    case 0xcc: v = Int(start, pos + 1, Byte(d, ref pos)); break;
                    case 0xcd: v = Int(start, pos + 2, BinaryPrimitives.ReadUInt16BigEndian(Take(d, ref pos, 2))); break;
                    case 0xce: v = Int(start, pos + 4, BinaryPrimitives.ReadUInt32BigEndian(Take(d, ref pos, 4))); break;
                    case 0xcf: v = Int(start, pos + 8, BinaryPrimitives.ReadUInt64BigEndian(Take(d, ref pos, 8))); break;
                    case 0xd0: v = Int(start, pos + 1, (sbyte)Byte(d, ref pos)); break;
                    case 0xd1: v = Int(start, pos + 2, BinaryPrimitives.ReadInt16BigEndian(Take(d, ref pos, 2))); break;
                    case 0xd2: v = Int(start, pos + 4, BinaryPrimitives.ReadInt32BigEndian(Take(d, ref pos, 4))); break;
                    case 0xd3: v = Int(start, pos + 8, BinaryPrimitives.ReadInt64BigEndian(Take(d, ref pos, 8))); break;
                    case 0xd4: v = Ext(d, ref pos, start, 1); break;
                    case 0xd5: v = Ext(d, ref pos, start, 2); break;
                    case 0xd6: v = Ext(d, ref pos, start, 4); break;
                    case 0xd7: v = Ext(d, ref pos, start, 8); break;
                    case 0xd8: v = Ext(d, ref pos, start, 16); break;
                    case 0xd9: v = Str(d, ref pos, start, Byte(d, ref pos)); break;
                    case 0xda: v = Str(d, ref pos, start, BinaryPrimitives.ReadUInt16BigEndian(Take(d, ref pos, 2))); break;
                    case 0xdb: v = Str(d, ref pos, start, Length(BinaryPrimitives.ReadUInt32BigEndian(Take(d, ref pos, 4)))); break;
                    case 0xdc: return Container(d, ref pos, start, MsgKind.Array, BinaryPrimitives.ReadUInt16BigEndian(Take(d, ref pos, 2)), depth);
                    case 0xdd: return Container(d, ref pos, start, MsgKind.Array, Length(BinaryPrimitives.ReadUInt32BigEndian(Take(d, ref pos, 4))), depth);
                    case 0xde: return Container(d, ref pos, start, MsgKind.Map, BinaryPrimitives.ReadUInt16BigEndian(Take(d, ref pos, 2)), depth);
                    case 0xdf: return Container(d, ref pos, start, MsgKind.Map, Length(BinaryPrimitives.ReadUInt32BigEndian(Take(d, ref pos, 4))), depth);
                    default: throw new SaveFormatException($"MessagePack: unknown type byte 0x{t:x2} at {start}");
                }
            }
            v.End = pos;
            return v;
        }

        private static MsgValue Int(int start, int end, Int128 value)
        {
            var v = MsgValue.Read(MsgKind.Int, start, end);
            v.SetInt(value);
            return v;
        }

        private static MsgValue Str(byte[] d, ref int pos, int start, int length)
        {
            var v = MsgValue.Read(MsgKind.Str, start, 0);
            v.SetStr(Encoding.UTF8.GetString(Take(d, ref pos, length)));
            return v;
        }

        private static MsgValue Bin(byte[] d, ref int pos, int start, int length)
        {
            var v = MsgValue.Read(MsgKind.Bin, start, 0);
            v.SetBin(Take(d, ref pos, length).ToArray());
            return v;
        }

        private static MsgValue Ext(byte[] d, ref int pos, int start, int length)
        {
            Byte(d, ref pos); // ext type
            Take(d, ref pos, length);
            return MsgValue.Read(MsgKind.Ext, start, 0);
        }

        private static MsgValue Container(byte[] d, ref int pos, int start, MsgKind kind, int count, int depth)
        {
            var n = kind == MsgKind.Map ? (long)count * 2 : count;
            if (n > d.Length - pos)
            {
                throw new SaveFormatException("MessagePack: container longer than the data");
            }
            var items = new List<MsgValue>((int)n);
            for (var i = 0; i < n; i++)
            {
                items.Add(ReadValue(d, ref pos, depth + 1));
            }
            var v = MsgValue.Read(kind, start, pos);
            v.SetItems(items);
            return v;
        }

        private static int Length(uint n) => n > int.MaxValue ? throw new SaveFormatException("MessagePack: length too large") : (int)n;

        private static byte Byte(byte[] d, ref int pos) => Take(d, ref pos, 1)[0];

        private static ReadOnlySpan<byte> Take(byte[] d, ref int pos, int n)
        {
            if (n < 0 || n > d.Length - pos)
            {
                throw new SaveFormatException("MessagePack: data ends too early");
            }
            var span = new ReadOnlySpan<byte>(d, pos, n);
            pos += n;
            return span;
        }
    }
}
