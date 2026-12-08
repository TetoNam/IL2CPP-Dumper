using System;
using System.Collections.Generic;
using Il2CppDumper.Saves;

namespace Il2CppDumper.Live
{
    public enum LiveKind { Bool, Integer, Single, Double, Enum, Nullable, Struct, String, Reference, Array, List, Dictionary, Set, Protected, Unsupported }

    /// <param name="Size">Bytes the value takes where it is stored (8 for references).</param>
    /// <param name="Args">Nullable [T], Array/List/Set [T], Dictionary [K, V].</param>
    /// <param name="ClassPtr">The runtime class whose fields describe this value (structs, Nullable, collections); 0 when unknown.</param>
    /// <param name="ReadOnly">Why values of this type cannot be written (Korean), or null.</param>
    public sealed record LiveType(LiveKind Kind, string Display, int Size, Int128 Min, Int128 Max, IReadOnlyList<LiveType> Args,
        EnumInfo Enum, ulong ClassPtr, string ReadOnly)
    {
        public const string ProtectedValue = "보호된 값이라 고칠 수 없습니다";
        public const string ReferenceValue = "참조는 바꿀 수 없습니다(열기로 따라가세요)";
        public const string TextValue = "문자열은 실행 중에 바꿀 수 없습니다";
        public const string NativePointer = "네이티브 포인터는 바꿀 수 없습니다";
        public const string RuntimeInternal = "실행 중에 바꿀 수 없는 내부 값입니다";

        public static LiveType Simple(LiveKind kind, string display, int size, string readOnly = null)
            => new(kind, display, size, 0, 0, [], null, 0, readOnly);

        public static LiveType Integer(string display, int size, Int128 min, Int128 max) => new(LiveKind.Integer, display, size, min, max, [], null, 0, null);
    }

    /// <param name="Offset">From the object start (instance fields; includes the object header) or from the static block.</param>
    /// <param name="SaveKey">The save file's [Key(n)] for this field when it belongs to the progress data, else null.</param>
    public sealed record LiveField(string Name, LiveType Type, int Offset, bool IsStatic, int? SaveKey);

    /// <summary>The runtime layout does not match what the dump says (Korean message).</summary>
    public sealed class StructureMismatchException(string message) : Exception(message)
    {
        public const string Text = "구조가 예상과 다릅니다";
    }

    /// <summary>The game process ended while reading or writing.</summary>
    public sealed class GameExitedException() : Exception(Text)
    {
        public const string Text = "게임이 종료되었습니다";
    }
}
