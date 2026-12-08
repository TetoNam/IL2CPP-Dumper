using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Il2CppDumper.Browse;
using Il2CppDumper.Saves;

namespace Il2CppDumper.Live
{
    /// <summary>
    /// The running game's IL2CPP runtime as seen from outside: finds the loaded metadata, runtime classes (through the
    /// script.json TypeInfo slots or by their metadata handle), their fields (runtime FieldInfo, checked against the dump)
    /// and field types (runtime Il2CppType, resolved against the engine's metadata).
    /// </summary>
    public sealed class LiveRuntime
    {
        public const string NotUsedYet = "이 클래스는 아직 게임에서 쓰이지 않았습니다(쓰인 뒤 다시 찾기)";
        public const string NoMetadata = "게임 메모리에서 메타데이터를 찾지 못했습니다";
        private const int MaxDepth = 8;
        private const int HeaderProbe = 256;
        private const int ChunkSize = 4 << 20;

        private readonly IProcessMemory mem;
        private readonly ulong gameAssembly;
        private readonly GameModel model;
        private readonly LoadedGame game;
        private readonly Dictionary<string, ulong> typeInfo;
        private readonly Dictionary<string, int> typesByName;
        private readonly ulong typeDefsAddress;
        private readonly int typeDefRow;
        private readonly ConcurrentDictionary<int, ulong> classByIndex = new();

        /// <summary>Classes the handle scan did not find, with when: not scanned again for a while (a class can be
        /// initialized later, so the entry expires).</summary>
        private readonly ConcurrentDictionary<int, DateTime> missing = new();
        private static readonly TimeSpan MissingFor = TimeSpan.FromSeconds(10);

        private LiveRuntime(IProcessMemory mem, ulong gameAssembly, GameModel model, ScriptJson script, ulong metadataBase)
        {
            this.mem = mem;
            this.gameAssembly = gameAssembly;
            this.model = model;
            game = model.Game;
            MetadataBase = metadataBase;
            typeInfo = new Dictionary<string, ulong>(StringComparer.Ordinal);
            foreach (var m in script.ScriptMetadata.Where(m => m.Name.EndsWith("_TypeInfo", StringComparison.Ordinal)))
            {
                typeInfo.TryAdd(m.Name[..^"_TypeInfo".Length], m.Address);
            }
            typesByName = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var t in model.Types)
            {
                typesByName.TryAdd(FullName(t), t.TypeDefIndex);
            }
            var header = game.Metadata.header;
            typeDefsAddress = metadataBase + (ulong)header.typeDefinitionsOffset;
            typeDefRow = (int)(header.typeDefinitionsSize / game.Metadata.typeDefs.Length);
        }

        /// <summary>Where global-metadata.dat is loaded in the game.</summary>
        public ulong? MetadataBase { get; }

        public GameModel Model => model;

        public IProcessMemory Memory => mem;

        /// <exception cref="StructureMismatchException">The metadata cannot be found in the game's memory.</exception>
        public static LiveRuntime Create(IProcessMemory mem, ulong gameAssemblyBase, GameModel model, ScriptJson script)
        {
            var header = new byte[HeaderProbe];
            using (var f = File.OpenRead(model.Game.MetadataPath))
            {
                f.ReadExactly(header);
            }
            var probe = new byte[HeaderProbe];
            foreach (var r in mem.Regions())
            {
                if (r.Size >= HeaderProbe && mem.TryRead(r.Base, probe) && probe.AsSpan().SequenceEqual(header))
                {
                    return new LiveRuntime(mem, gameAssemblyBase, model, script, r.Base);
                }
            }
            throw new StructureMismatchException(NoMetadata);
        }

        public static string FullName(TypeNode t) => t.Namespace.Length > 0 ? $"{t.Namespace}.{t.Name}" : t.Name;

        // ---------------------------------------------------------------- classes

        /// <returns>Null on success, else why the class cannot be found (Korean).</returns>
        public string FindClass(string fullName, out ulong classPtr)
        {
            classPtr = 0;
            int? index = typesByName.TryGetValue(fullName, out var i) ? i : null;
            if (index is { } known && classByIndex.TryGetValue(known, out classPtr))
            {
                return null;
            }
            if (typeInfo.TryGetValue(fullName, out var rva) && mem.U64(gameAssembly + rva) is { } slot && slot != 0)
            {
                if (index is { } idx ? IsClassOf(slot, idx) : IsGenericInstance(slot, fullName))
                {
                    classPtr = slot;
                    if (index is { } k)
                    {
                        classByIndex[k] = slot;
                    }
                    return null;
                }
            }
            if (index is { } def && FindByHandle(def) is { } found)
            {
                classPtr = found;
                return null;
            }
            return NotUsedYet;
        }

        /// <summary>A non-generic class by its metadata handle: a writable spot holding the handle at +0x68, no generic
        /// class at +0x60, and the class's own name. Null when the class is not initialized.</summary>
        public ulong? FindByHandle(int typeDefIndex)
        {
            if (classByIndex.TryGetValue(typeDefIndex, out var cached))
            {
                return cached;
            }
            if (missing.TryGetValue(typeDefIndex, out var when) && DateTime.UtcNow - when < MissingFor)
            {
                return null;
            }
            var handle = Handle(typeDefIndex);
            var buffer = new byte[ChunkSize];
            foreach (var r in mem.Regions().Where(r => r.Writable))
            {
                for (ulong at = 0; at < r.Size; at += ChunkSize)
                {
                    var n = (int)Math.Min((ulong)ChunkSize, r.Size - at);
                    if (!mem.TryRead(r.Base + at, buffer.AsSpan(0, n)))
                    {
                        continue;
                    }
                    var words = MemoryMarshal.Cast<byte, ulong>(buffer.AsSpan(0, n & ~7));
                    for (var w = RuntimeLayout.ClassTypeHandle / 8; w < words.Length; w++)
                    {
                        if (words[w] != handle)
                        {
                            continue;
                        }
                        var candidate = r.Base + at + (ulong)(w * 8) - RuntimeLayout.ClassTypeHandle;
                        if (IsClassOf(candidate, typeDefIndex))
                        {
                            classByIndex[typeDefIndex] = candidate;
                            return candidate;
                        }
                    }
                }
            }
            missing[typeDefIndex] = DateTime.UtcNow;
            return null;
        }

        public ulong? StaticFields(ulong classPtr) => mem.U64(classPtr + RuntimeLayout.ClassStaticFields);

        /// <summary>The type's full name as the browser shows it ("Outer.Inner" for a nested class, whose runtime
        /// name is only "Data"); generic instances fall back to the runtime name.</summary>
        public string TypeName(ulong classPtr)
            => mem.U64(classPtr + RuntimeLayout.ClassGenericClass) is 0UL && TypeDefIndexOf(classPtr) is { } i ? FullName(model.Types[i]) : ClassName(classPtr);

        public bool IsValueType(ulong classPtr) => TypeDefIndexOf(classPtr) is { } i && game.Metadata.typeDefs[i].IsValueType;

        /// <summary>Strings and generic collections: their fields are the runtime's bookkeeping (length, item count).</summary>
        public bool IsRuntimeInternal(ulong classPtr)
            => TypeDefIndexOf(classPtr) is { } i && (FullName(model.Types[i]) == "System.String" || model.Types[i].Namespace == "System.Collections.Generic");

        /// <summary>Instance fields of an object of this class: a boxed value type has the object header before its fields.</summary>
        public IReadOnlyList<LiveField> ObjectFields(ulong classPtr)
        {
            var fields = Fields(classPtr, statics: false);
            return IsValueType(classPtr) ? fields.Select(f => f with { Offset = f.Offset + RuntimeLayout.FirstField }).ToList() : fields;
        }

        public string ClassName(ulong classPtr)
        {
            var name = mem.U64(classPtr + RuntimeLayout.ClassName) is { } n ? mem.Utf8Z(n) : null;
            var ns = mem.U64(classPtr + RuntimeLayout.ClassNamespace) is { } s ? mem.Utf8Z(s) : null;
            return string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
        }

        /// <summary>The engine type definition index a runtime class was made from (the generic definition for instances).</summary>
        public int? TypeDefIndexOf(ulong classPtr)
        {
            if (mem.U64(classPtr + RuntimeLayout.ClassGenericClass) is { } gc && gc != 0)
            {
                return mem.U64(gc + RuntimeLayout.GenericClassType) is { } t && mem.U64(t + RuntimeLayout.TypeData) is { } h ? IndexOfHandle(h) : null;
            }
            return mem.U64(classPtr + RuntimeLayout.ClassTypeHandle) is { } handle ? IndexOfHandle(handle) : null;
        }

        private bool IsClassOf(ulong candidate, int typeDefIndex)
            => mem.U64(candidate + RuntimeLayout.ClassTypeHandle) == Handle(typeDefIndex)
            && mem.U64(candidate + RuntimeLayout.ClassGenericClass) == 0
            && mem.U64(candidate + RuntimeLayout.ClassName) is { } n
            && mem.Utf8Z(n) == game.Metadata.GetStringFromIndex(game.Metadata.typeDefs[typeDefIndex].nameIndex);

        /// <summary>"Ns.Name&lt;Args&gt;" TypeInfo slot: a class with a generic class whose definition has the base name.</summary>
        private bool IsGenericInstance(ulong candidate, string fullName)
        {
            var lt = fullName.IndexOf('<');
            if (lt < 0 || mem.U64(candidate + RuntimeLayout.ClassGenericClass) is not { } gc || gc == 0)
            {
                return false;
            }
            var def = TypeDefIndexOf(candidate);
            return def is { } d && FullName(model.Types[d]).StartsWith(fullName[..lt] + "<", StringComparison.Ordinal);
        }

        private ulong Handle(int typeDefIndex) => typeDefsAddress + (ulong)(typeDefIndex * typeDefRow);

        private int? IndexOfHandle(ulong handle)
        {
            if (handle < typeDefsAddress)
            {
                return null;
            }
            var delta = handle - typeDefsAddress;
            if (delta % (ulong)typeDefRow != 0)
            {
                return null;
            }
            var index = delta / (ulong)typeDefRow;
            return index < (ulong)game.Metadata.typeDefs.Length ? (int)index : null;
        }

        // ---------------------------------------------------------------- fields

        /// <summary>
        /// Instance fields of the class and its parents, or the class's own static fields, from the runtime FieldInfo.
        /// For non-generic classes every offset must equal the dump's. Value types' instance offsets are relative to the
        /// value itself (no object header), as dump.cs prints them.
        /// </summary>
        /// <exception cref="StructureMismatchException">An offset differs from the dump.</exception>
        public IReadOnlyList<LiveField> Fields(ulong classPtr, bool statics)
        {
            var list = new List<LiveField>();
            for (var c = classPtr; c != 0;)
            {
                var name = ClassName(c);
                if (name is null or "System.Object" or "System.ValueType")
                {
                    break;
                }
                var count = mem.U16(c + RuntimeLayout.ClassFieldCount) ?? 0;
                var fields = mem.U64(c + RuntimeLayout.ClassFields) ?? 0;
                var generic = mem.U64(c + RuntimeLayout.ClassGenericClass) is { } g && g != 0;
                var defIndex = TypeDefIndexOf(c);
                var dump = !generic && defIndex is { } idx ? model.Types[idx].Fields : null;
                // Runtime FieldInfo offsets of value types count the object header (x at 0x10 in a struct whose fields start
                // at 0); stored in place (embedded in an object, a Nullable or an array) the value has no header.
                var headerless = defIndex is { } vi && game.Metadata.typeDefs[vi].IsValueType && !statics;
                for (var i = 0; i < count && fields != 0; i++)
                {
                    var fi = fields + (ulong)(i * RuntimeLayout.FieldInfoSize);
                    var fieldName = mem.U64(fi + RuntimeLayout.FieldName) is { } np ? mem.Utf8Z(np) : null;
                    var typePtr = mem.U64(fi + RuntimeLayout.FieldType) ?? 0;
                    var offset = mem.I32(fi + RuntimeLayout.FieldOffset) ?? RuntimeLayout.ThreadStaticOffset;
                    if (headerless && offset != RuntimeLayout.ThreadStaticOffset)
                    {
                        offset -= RuntimeLayout.FirstField;
                    }
                    var attrs = (mem.I32(typePtr + RuntimeLayout.TypeBits) is { } bits ? (uint)bits : 0) & 0xFFFF;
                    var isStatic = (attrs & RuntimeLayout.FieldAttributeStatic) != 0;
                    if (fieldName == null || (attrs & RuntimeLayout.FieldAttributeLiteral) != 0 || offset == RuntimeLayout.ThreadStaticOffset || isStatic != statics)
                    {
                        continue;
                    }
                    if (dump?.FirstOrDefault(f => f.Name == fieldName && f.IsStatic == isStatic) is { Offset: { } expected } && expected != offset)
                    {
                        throw new StructureMismatchException(StructureMismatchException.Text);
                    }
                    list.Add(new LiveField(fieldName, TypeOf(typePtr), offset, isStatic, null));
                }
                c = statics ? 0 : mem.U64(c + RuntimeLayout.ClassParent) ?? 0;
            }
            return list.OrderBy(f => f.Offset).ToList();
        }

        // ---------------------------------------------------------------- types

        public LiveType TypeOf(ulong il2CppTypePtr) => TypeOf(il2CppTypePtr, 0);

        private LiveType TypeOf(ulong p, int depth)
        {
            if (depth > MaxDepth || mem.U64(p + RuntimeLayout.TypeData) is not { } data || mem.I32(p + RuntimeLayout.TypeBits) is not { } bits)
            {
                return LiveType.Simple(LiveKind.Unsupported, "?", 0, "형식을 읽지 못했습니다");
            }
            var t = new Il2CppType { bits = (uint)bits };
            t.Init(108);
            if (t.byref == 1)
            {
                return LiveType.Simple(LiveKind.Unsupported, "ref", 8, "형식을 읽지 못했습니다");
            }
            switch (t.type)
            {
                case Il2CppTypeEnum.IL2CPP_TYPE_BOOLEAN:
                    return new LiveType(LiveKind.Bool, "bool", 1, 0, 1, [], null, 0, null);
                case Il2CppTypeEnum.IL2CPP_TYPE_R4:
                    return LiveType.Simple(LiveKind.Single, "float", 4);
                case Il2CppTypeEnum.IL2CPP_TYPE_R8:
                    return LiveType.Simple(LiveKind.Double, "double", 8);
                case Il2CppTypeEnum.IL2CPP_TYPE_STRING:
                    return LiveType.Simple(LiveKind.String, "string", 8, LiveType.TextValue);
                case Il2CppTypeEnum.IL2CPP_TYPE_OBJECT:
                    return LiveType.Simple(LiveKind.Reference, "object", 8, LiveType.ReferenceValue);
                case Il2CppTypeEnum.IL2CPP_TYPE_SZARRAY:
                {
                    var element = TypeOf(data, depth + 1);
                    return new LiveType(LiveKind.Array, element.Display + "[]", 8, 0, 0, [element], null, 0, LiveType.ReferenceValue);
                }
                case Il2CppTypeEnum.IL2CPP_TYPE_CLASS:
                    return IndexOfHandle(data) is { } ci
                        ? LiveType.Simple(LiveKind.Reference, model.Types[ci].Name, 8, LiveType.ReferenceValue)
                        : LiveType.Simple(LiveKind.Reference, "?", 8, LiveType.ReferenceValue);
                case Il2CppTypeEnum.IL2CPP_TYPE_VALUETYPE:
                    return IndexOfHandle(data) is { } vi ? ValueType(vi) : LiveType.Simple(LiveKind.Unsupported, "?", 0, "형식을 읽지 못했습니다");
                case Il2CppTypeEnum.IL2CPP_TYPE_GENERICINST:
                    return GenericInstance(data, depth);
                default:
                    if (IntegerOf(t.type) is not { } r)
                    {
                        return LiveType.Simple(LiveKind.Unsupported, t.type.ToString(), 0, "지원하지 않는 형식입니다");
                    }
                    var integer = LiveType.Integer(r.Name, r.Size, r.Min, r.Max);
                    // IntPtr/UIntPtr hold native addresses (UnityEngine.Object.m_CachedPtr): writing one crashes the game.
                    return t.type is Il2CppTypeEnum.IL2CPP_TYPE_I or Il2CppTypeEnum.IL2CPP_TYPE_U ? integer with { ReadOnly = LiveType.NativePointer } : integer;
            }
        }

        private LiveType ValueType(int index)
        {
            var def = game.Metadata.typeDefs[index];
            var node = model.Types[index];
            if (def.IsEnum && def.elementTypeIndex >= 0 && IntegerOf(game.Il2Cpp.types[def.elementTypeIndex].type) is { } r)
            {
                return new LiveType(LiveKind.Enum, node.Name, r.Size, r.Min, r.Max, [], SaveSchemaBuilder.EnumOf(model, index), 0, null);
            }
            if (node.Name.StartsWith("Obscured", StringComparison.Ordinal))
            {
                return LiveType.Simple(LiveKind.Protected, node.Name, 0, LiveType.ProtectedValue) with { ClassPtr = FindStruct(node) };
            }
            var cls = FindStruct(node);
            var size = cls != 0 && mem.I32(cls + RuntimeLayout.ClassInstanceSize) is { } s ? s - RuntimeLayout.FirstField : 0;
            return new LiveType(LiveKind.Struct, node.Name, size, 0, 0, [], null, cls, cls == 0 ? "구조를 확인할 수 없습니다" : null);
        }

        private ulong FindStruct(TypeNode node) => FindClass(FullName(node), out var ptr) == null ? ptr : 0;

        private LiveType GenericInstance(ulong genericClass, int depth)
        {
            var defType = mem.U64(genericClass + RuntimeLayout.GenericClassType) ?? 0;
            var inst = mem.U64(genericClass + RuntimeLayout.GenericClassInst) ?? 0;
            var cached = mem.U64(genericClass + RuntimeLayout.GenericClassCached) ?? 0;
            if (mem.U64(defType + RuntimeLayout.TypeData) is not { } h || IndexOfHandle(h) is not { } di)
            {
                return LiveType.Simple(LiveKind.Unsupported, "?", 0, "형식을 읽지 못했습니다");
            }
            var argc = (int)Math.Min(mem.U64(inst + RuntimeLayout.GenericInstArgc) ?? 0, 8);
            var argv = mem.U64(inst + RuntimeLayout.GenericInstArgv) ?? 0;
            var args = Enumerable.Range(0, argc).Select(i => mem.U64(argv + (ulong)(i * 8)) is { } a ? TypeOf(a, depth + 1) : LiveType.Simple(LiveKind.Unsupported, "?", 0, "형식을 읽지 못했습니다")).ToList();
            var def = game.Metadata.typeDefs[di];
            var node = model.Types[di];
            var full = $"{game.Metadata.GetStringFromIndex(def.namespaceIndex)}.{game.Metadata.GetStringFromIndex(def.nameIndex)}";
            var baseName = node.Name.Contains('<') ? node.Name[..node.Name.IndexOf('<')] : node.Name;
            var display = $"{baseName}<{string.Join(", ", args.Select(a => a.Display))}>";
            var size = def.IsValueType && cached != 0 && mem.I32(cached + RuntimeLayout.ClassInstanceSize) is { } s ? s - RuntimeLayout.FirstField : 8;
            var kind = full switch
            {
                "System.Nullable`1" => LiveKind.Nullable,
                "System.Collections.Generic.List`1" => LiveKind.List,
                "System.Collections.Generic.Dictionary`2" => LiveKind.Dictionary,
                "System.Collections.Generic.HashSet`1" => LiveKind.Set,
                _ => def.IsValueType ? LiveKind.Struct : LiveKind.Reference,
            };
            var readOnly = kind switch
            {
                LiveKind.Reference or LiveKind.List or LiveKind.Dictionary or LiveKind.Set => LiveType.ReferenceValue,
                LiveKind.Nullable or LiveKind.Struct when cached == 0 => "구조를 확인할 수 없습니다",
                _ => null,
            };
            if (kind == LiveKind.Nullable)
            {
                display = args[0].Display + "?";
            }
            return new LiveType(kind, display, size, 0, 0, args, null, cached, readOnly);
        }

        private static (string Name, int Size, Int128 Min, Int128 Max)? IntegerOf(Il2CppTypeEnum type) => type switch
        {
            Il2CppTypeEnum.IL2CPP_TYPE_I1 => ("sbyte", 1, sbyte.MinValue, sbyte.MaxValue),
            Il2CppTypeEnum.IL2CPP_TYPE_U1 => ("byte", 1, byte.MinValue, byte.MaxValue),
            Il2CppTypeEnum.IL2CPP_TYPE_CHAR => ("char", 2, ushort.MinValue, ushort.MaxValue),
            Il2CppTypeEnum.IL2CPP_TYPE_U2 => ("ushort", 2, ushort.MinValue, ushort.MaxValue),
            Il2CppTypeEnum.IL2CPP_TYPE_I2 => ("short", 2, short.MinValue, short.MaxValue),
            Il2CppTypeEnum.IL2CPP_TYPE_I4 => ("int", 4, int.MinValue, int.MaxValue),
            Il2CppTypeEnum.IL2CPP_TYPE_U4 => ("uint", 4, uint.MinValue, uint.MaxValue),
            Il2CppTypeEnum.IL2CPP_TYPE_I8 or Il2CppTypeEnum.IL2CPP_TYPE_I => ("long", 8, long.MinValue, long.MaxValue),
            Il2CppTypeEnum.IL2CPP_TYPE_U8 or Il2CppTypeEnum.IL2CPP_TYPE_U => ("ulong", 8, ulong.MinValue, ulong.MaxValue),
            _ => null,
        };
    }
}
