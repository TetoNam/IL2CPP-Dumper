using System;
using Il2CppDumper.Browse;
using Il2CppDumper.Game;

namespace Il2CppDumper.Live
{
    /// <summary>
    /// Runtime structure offsets of libil2cpp 6000.6 (metadata v108) on x64, computed from the engine's
    /// <see cref="HeaderConstants.HeaderV108"/> (il2cpp-class-internals.h / il2cpp-object-internals.h) and checked
    /// against a running fixture player by the live tests. Nothing here is used for any other Unity version.
    /// </summary>
    public static class RuntimeLayout
    {
        public const string NotSupported = "실행 중 편집은 Unity 6000.6 (메타데이터 v108) 64비트 게임만 지원합니다";

        public const int ObjectKlass = 0x00;
        public const int ObjectMonitor = 0x08;
        public const int FirstField = 0x10;

        public const int ClassName = 0x10;
        public const int ClassNamespace = 0x18;
        public const int ClassParent = 0x58;
        public const int ClassGenericClass = 0x60;
        public const int ClassTypeHandle = 0x68;
        /// <summary>Il2CppClass_1.klass: a class points at itself here.</summary>
        public const int ClassSelf = 0x78;
        public const int ClassFields = 0x80;
        public const int ClassStaticFields = 0x98;
        public const int ClassInstanceSize = 0xF0;
        public const int ClassFieldCount = 0x11C;

        public const int FieldInfoSize = 0x20;
        public const int FieldName = 0x00;
        public const int FieldType = 0x08;
        public const int FieldParent = 0x10;
        public const int FieldOffset = 0x18;

        public const int TypeData = 0x00;
        public const int TypeBits = 0x08;

        /// <summary>Il2CppGenericClass: { const Il2CppType* type; class_inst; cached_class } (v108 context has no method_inst).</summary>
        public const int GenericClassType = 0x00;
        public const int GenericClassInst = 0x08;
        public const int GenericClassCached = 0x10;

        /// <summary>Il2CppGenericInst: { type_argc; type_argv }.</summary>
        public const int GenericInstArgc = 0x00;
        public const int GenericInstArgv = 0x08;

        public const int ArrayLength = 0x18;
        public const int ArrayData = 0x20;
        public const int StringLength = 0x10;
        public const int StringChars = 0x14;

        /// <summary>FIELD_ATTRIBUTE_STATIC / FIELD_ATTRIBUTE_LITERAL in Il2CppType.attrs; THREAD_STATIC_FIELD_OFFSET.</summary>
        public const uint FieldAttributeStatic = 0x10;
        public const uint FieldAttributeLiteral = 0x40;
        public const int ThreadStaticOffset = -1;

        /// <summary>Null when the opened game has this layout (v108, x64 PE, Unity 6000.6.x), else why not.</summary>
        public static string Unsupported(GameModel model, GameLocation game)
        {
            var g = model.Game;
            var fits = Math.Abs(g.Metadata.Version - 108) < 0.001 && g.Il2Cpp is PE && !g.Il2Cpp.Is32Bit
                && game.UnityVersion != null && game.UnityVersion.StartsWith("6000.6.", StringComparison.Ordinal);
            return fits ? null : NotSupported;
        }
    }
}
