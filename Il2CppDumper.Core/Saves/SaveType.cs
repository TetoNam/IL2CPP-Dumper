using System;
using System.Collections.Generic;

namespace Il2CppDumper.Saves
{
    public enum SaveKind { Integer, Double, Single, Bool, String, Bytes, Enum, Nullable, Dictionary, Set, List, Tuple, Unsupported }

    /// <param name="Name">The enum type's name as the browser shows it ("Outer.Inner" for nested types).</param>
    public sealed record EnumInfo(string Name, IReadOnlyList<(string Name, long Value)> Members, bool IsFlags);

    /// <param name="Display">The C# type name as dump.cs prints it ("Nullable&lt;int&gt;").</param>
    /// <param name="Min">Integer and Enum: the smallest value of the (underlying) type.</param>
    /// <param name="Max">Integer and Enum: the largest value of the (underlying) type.</param>
    /// <param name="Args">Nullable [T], Dictionary [K, V], Set/List [T], Tuple [T1..Tn].</param>
    /// <param name="Unsupported">Why a value of this type cannot be edited (Korean), for Kind Unsupported.</param>
    public sealed record SaveType(SaveKind Kind, string Display, Int128 Min, Int128 Max, IReadOnlyList<SaveType> Args, EnumInfo Enum, string Unsupported)
    {
        public static SaveType Simple(SaveKind kind, string display) => new(kind, display, 0, 0, [], null, null);

        public static SaveType Integer(string display, Int128 min, Int128 max) => new(SaveKind.Integer, display, min, max, [], null, null);
    }

    public sealed record SaveField(int Key, string Name, SaveType Type);

    /// <param name="Fields">By [Key(n)] number.</param>
    public sealed record SaveSchema(string RootType, IReadOnlyDictionary<int, SaveField> Fields);
}
