using System;
using System.Collections.Generic;

namespace Il2CppDumper.Saves
{
    public enum MsgKind { Nil, Bool, Int, Float32, Float64, Str, Bin, Array, Map, Ext }

    /// <summary>The save format is unreadable or not what this game writes (message in Korean when shown to the user).</summary>
    public sealed class SaveFormatException(string message) : Exception(message);

    /// <summary>
    /// One MessagePack value read from a buffer, remembering where it came from so unchanged values can be written back
    /// byte for byte. Map items alternate key, value. Ext values keep their raw bytes and are never re-encoded.
    /// </summary>
    public sealed class MsgValue
    {
        public MsgKind Kind { get; private set; }
        public Int128 Int { get; private set; }
        public double Float { get; private set; }
        public bool Bool { get; private set; }
        public string Str { get; private set; }
        public byte[] Bin { get; private set; }
        public List<MsgValue> Items { get; private set; }

        /// <summary>Original byte range [Start, End); -1 for values made in memory.</summary>
        public int Start { get; internal set; } = -1;
        public int End { get; internal set; } = -1;

        /// <summary>This value itself was replaced or (for containers) its item list changed.</summary>
        public bool Changed { get; private set; }

        internal MsgValue(MsgKind kind) => Kind = kind;

        public static MsgValue Nil() => new(MsgKind.Nil);
        public static MsgValue FromInt(Int128 value) => new(MsgKind.Int) { Int = value };
        public static MsgValue FromDouble(double value) => new(MsgKind.Float64) { Float = value };
        public static MsgValue FromSingle(float value) => new(MsgKind.Float32) { Float = value };
        public static MsgValue FromBool(bool value) => new(MsgKind.Bool) { Bool = value };
        public static MsgValue FromString(string value) => new(MsgKind.Str) { Str = value };
        public static MsgValue NewArray() => new(MsgKind.Array) { Items = [] };
        public static MsgValue NewMap() => new(MsgKind.Map) { Items = [] };

        internal static MsgValue Read(MsgKind kind, int start, int end) => new(kind) { Start = start, End = end };

        internal void SetInt(Int128 v) => Int = v;
        internal void SetFloat(double v) => Float = v;
        internal void SetBool(bool v) => Bool = v;
        internal void SetStr(string v) => Str = v;
        internal void SetBin(byte[] v) => Bin = v;
        internal void SetItems(List<MsgValue> v) => Items = v;

        /// <summary>Takes over the other value's content; this value is then written anew.</summary>
        public void ReplaceWith(MsgValue other)
        {
            Kind = other.Kind;
            Int = other.Int;
            Float = other.Float;
            Bool = other.Bool;
            Str = other.Str;
            Bin = other.Bin;
            Items = other.Items;
            Changed = true;
        }

        /// <summary>For containers whose item list was edited in place.</summary>
        public void MarkChanged() => Changed = true;

        /// <summary>A deep copy including original ranges and change marks (for discarding edits).</summary>
        public MsgValue Clone()
        {
            var copy = new MsgValue(Kind)
            {
                Int = Int, Float = Float, Bool = Bool, Str = Str, Bin = Bin, Start = Start, End = End, Changed = Changed,
            };
            if (Items != null)
            {
                copy.Items = Items.ConvertAll(x => x.Clone());
            }
            return copy;
        }

        /// <summary>True when this value or anything inside it must be re-encoded.</summary>
        public bool IsDirty()
        {
            if (Changed || Start < 0)
            {
                return true;
            }
            if (Items != null)
            {
                foreach (var item in Items)
                {
                    if (item.IsDirty())
                    {
                        return true;
                    }
                }
            }
            return false;
        }
    }
}
