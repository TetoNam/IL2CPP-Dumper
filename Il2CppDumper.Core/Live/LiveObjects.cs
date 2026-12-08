using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Il2CppDumper.Saves;

namespace Il2CppDumper.Live
{
    /// <param name="Address">Where the value is stored.</param>
    /// <param name="OwnerCheck">An address re-read before every write: the owning object's klass slot, or the class's static_fields slot.</param>
    /// <param name="OwnerExpected">What <paramref name="OwnerCheck"/> held when the value was read.</param>
    public sealed record LiveTarget(ulong Address, ulong OwnerCheck, ulong OwnerExpected);

    /// <param name="Children">Struct fields, or collection elements (at most <see cref="LiveObjects.MaxElements"/>).</param>
    /// <param name="Reference">For references: the object pointed at (0 = null), for "open".</param>
    public sealed record LiveValue(LiveField Field, LiveTarget Target, string Text, string ReadOnly, IReadOnlyList<LiveValue> Children, ulong? Reference);

    /// <summary>Reads and writes field values of live objects and static fields, checking the owner before every write.</summary>
    public sealed class LiveObjects
    {
        public const int MaxElements = 1000;
        public const string Vanished = "객체가 사라졌거나 바뀌었습니다. 다시 찾아 주세요";
        public const string Overwritten = "값을 썼지만 게임이 바로 다른 값으로 바꿨습니다";
        public const string WriteFailed = "게임 메모리에 쓰지 못했습니다";
        public const string NotClearable = "비울 수 없는 항목입니다";
        public const string StructValue = "안쪽 필드를 펼쳐서 고치세요";

        private readonly IProcessMemory mem;
        private readonly LiveRuntime runtime;

        public LiveObjects(LiveRuntime runtime) : this(runtime.Memory, runtime)
        {
        }

        /// <summary>For tests: writing needs only the memory.</summary>
        internal LiveObjects(IProcessMemory mem, LiveRuntime runtime = null)
        {
            this.mem = mem;
            this.runtime = runtime;
        }

        public IReadOnlyList<LiveValue> ReadObject(ulong objectAddress)
        {
            var klass = mem.U64(objectAddress + RuntimeLayout.ObjectKlass) ?? throw new GameExitedOrGoneException();
            var owner = (objectAddress + RuntimeLayout.ObjectKlass, klass);
            var internals = runtime.IsRuntimeInternal(klass);
            return runtime.ObjectFields(klass).Select(f => Read(internals ? Internal(f) : f, objectAddress + (ulong)f.Offset, owner)).ToList();
        }

        public IReadOnlyList<LiveValue> ReadStatics(ulong classPtr)
        {
            var block = runtime.StaticFields(classPtr) ?? 0;
            var owner = (classPtr + RuntimeLayout.ClassStaticFields, block);
            return block == 0 ? [] : runtime.Fields(classPtr, statics: true).Select(f => Read(f, block + (ulong)f.Offset, owner)).ToList();
        }

        /// <summary>"name=value" of an object's first <paramref name="count"/> scalar fields (cheap: no collections are read).</summary>
        public string Summary(ulong objectAddress, int count)
        {
            if (mem.U64(objectAddress) is not { } klass)
            {
                return "?";
            }
            var scalars = runtime.ObjectFields(klass)
                .Where(f => f.Type.Kind is LiveKind.Bool or LiveKind.Integer or LiveKind.Enum or LiveKind.Single or LiveKind.Double or LiveKind.Nullable)
                .Take(count);
            return string.Join(" ", scalars.Select(f => $"{f.Name}={Read(f, objectAddress + (ulong)f.Offset, (0, 0)).Text}"));
        }

        /// <summary>The value's current text (for refreshing a row).</summary>
        public string Text(LiveValue v) => Read(v.Field, v.Target.Address, (v.Target.OwnerCheck, v.Target.OwnerExpected)).Text;

        // ---------------------------------------------------------------- writing

        /// <returns>Null on success, else why nothing (or not that) was written (Korean).</returns>
        public string Write(LiveValue v, string text)
        {
            if (v.ReadOnly != null)
            {
                return v.ReadOnly;
            }
            var type = v.Field.Type;
            var scalar = type.Kind == LiveKind.Nullable ? type.Args[0] : type;
            var error = SaveValues.Parse(AsSaveType(scalar), EnumText(scalar, text), out var parsed);
            if (error != null)
            {
                return error;
            }
            if (!OwnerStillThere(v.Target))
            {
                return Vanished;
            }
            var bytes = Encode(scalar, parsed);
            if (type.Kind == LiveKind.Nullable)
            {
                var (hasValue, value) = NullableLayout(type);
                if (!mem.TryWrite(v.Target.Address + (ulong)value, bytes) || !mem.TryWrite(v.Target.Address + (ulong)hasValue, [1]))
                {
                    return WriteFailed;
                }
            }
            else if (!mem.TryWrite(v.Target.Address, bytes))
            {
                return WriteFailed;
            }
            var after = mem.Bytes(v.Target.Address + (ulong)(type.Kind == LiveKind.Nullable ? NullableLayout(type).Value : 0), bytes.Length);
            return after != null && after.AsSpan().SequenceEqual(bytes) ? null : Overwritten;
        }

        /// <summary>Sets a Nullable to "no value" (only the hasValue flag is written).</summary>
        public string Clear(LiveValue v)
        {
            if (v.Field.Type.Kind != LiveKind.Nullable || v.ReadOnly != null)
            {
                return v.ReadOnly ?? NotClearable;
            }
            if (!OwnerStillThere(v.Target))
            {
                return Vanished;
            }
            return mem.TryWrite(v.Target.Address + (ulong)NullableLayout(v.Field.Type).HasValue, [0]) ? null : WriteFailed;
        }

        private bool OwnerStillThere(LiveTarget t) => t.OwnerCheck == 0 || mem.U64(t.OwnerCheck) == t.OwnerExpected;

        private static SaveType AsSaveType(LiveType t) => t.Kind switch
        {
            LiveKind.Integer => SaveType.Integer(t.Display, t.Min, t.Max),
            LiveKind.Enum => new SaveType(SaveKind.Enum, t.Display, t.Min, t.Max, [], t.Enum, null),
            LiveKind.Bool => SaveType.Simple(SaveKind.Bool, "bool"),
            LiveKind.Single => SaveType.Simple(SaveKind.Single, "float"),
            LiveKind.Double => SaveType.Simple(SaveKind.Double, "double"),
            _ => SaveType.Simple(SaveKind.Unsupported, t.Display),
        };

        private static byte[] Encode(LiveType t, MsgValue v)
        {
            var b = new byte[t.Size];
            switch (t.Kind)
            {
                case LiveKind.Bool:
                    b[0] = v.Bool ? (byte)1 : (byte)0;
                    break;
                case LiveKind.Single:
                    BinaryPrimitives.WriteSingleLittleEndian(b, (float)v.Float);
                    break;
                case LiveKind.Double:
                    BinaryPrimitives.WriteDoubleLittleEndian(b, v.Float);
                    break;
                default:
                    var raw = v.Int < 0 ? unchecked((ulong)(long)v.Int) : (ulong)v.Int;
                    for (var i = 0; i < b.Length; i++)
                    {
                        b[i] = (byte)(raw >> (8 * i));
                    }
                    break;
            }
            return b;
        }

        // ---------------------------------------------------------------- reading

        private LiveValue Read(LiveField f, ulong address, (ulong Check, ulong Expected) owner)
        {
            var t = f.Type;
            var target = new LiveTarget(address, owner.Check, owner.Expected);
            switch (t.Kind)
            {
                case LiveKind.Bool:
                case LiveKind.Integer:
                case LiveKind.Enum:
                case LiveKind.Single:
                case LiveKind.Double:
                    return new LiveValue(f, target, Scalar(t, address), t.ReadOnly, null, null);
                case LiveKind.Nullable:
                {
                    if (t.ReadOnly != null)
                    {
                        return new LiveValue(f, target, "?", t.ReadOnly, null, null);
                    }
                    var (hasValue, value) = NullableLayout(t);
                    var text = mem.Bytes(address + (ulong)hasValue, 1) is [0] ? "(없음)" : Scalar(t.Args[0], address + (ulong)value);
                    var ro = t.Args[0].Kind is LiveKind.Bool or LiveKind.Integer or LiveKind.Enum or LiveKind.Single or LiveKind.Double ? null : LiveType.ReferenceValue;
                    return new LiveValue(f, target, text, ro, null, null);
                }
                case LiveKind.Struct:
                case LiveKind.Protected:
                {
                    var children = t.ClassPtr == 0 ? [] : runtime.Fields(t.ClassPtr, statics: false)
                        .Select(c => Read(t.Kind == LiveKind.Protected ? Locked(c) : c, address + (ulong)c.Offset, owner)).ToList();
                    return new LiveValue(f, target, t.Display, t.ReadOnly ?? StructValue, children, null);
                }
                case LiveKind.String:
                {
                    var p = mem.U64(address) ?? 0;
                    var text = p == 0 ? "null" : mem.I32(p + RuntimeLayout.StringLength) is { } n && n >= 0 && n <= 4096 ? mem.Utf16(p + RuntimeLayout.StringChars, n) ?? "?" : "?";
                    return new LiveValue(f, target, text, LiveType.TextValue, null, p);
                }
                case LiveKind.Array:
                case LiveKind.List:
                case LiveKind.Dictionary:
                case LiveKind.Set:
                {
                    var p = mem.U64(address) ?? 0;
                    if (p == 0)
                    {
                        return new LiveValue(f, target, "null", LiveType.ReferenceValue, [], 0);
                    }
                    var children = Elements(t, p);
                    return new LiveValue(f, target, $"{children.Count}개", LiveType.ReferenceValue, children, p);
                }
                case LiveKind.Reference:
                {
                    var p = mem.U64(address) ?? 0;
                    var text = p == 0 ? "null" : $"{(mem.U64(p) is { } k && runtime != null ? runtime.TypeName(k) : "?")} @0x{p:X}";
                    return new LiveValue(f, target, text, LiveType.ReferenceValue, null, p);
                }
                default:
                    return new LiveValue(f, target, "?", t.ReadOnly ?? "지원하지 않는 형식입니다", null, null);
            }
        }

        private static LiveField Locked(LiveField f) => f with { Type = f.Type with { ReadOnly = LiveType.ProtectedValue } };

        private static LiveField Internal(LiveField f) => f with { Type = f.Type with { ReadOnly = f.Type.ReadOnly ?? LiveType.RuntimeInternal } };

        /// <summary>Enum rows show "Name (n)": that text (shown, or used to freeze) means the number.</summary>
        private static string EnumText(LiveType scalar, string text)
        {
            if (scalar.Kind != LiveKind.Enum || text == null)
            {
                return text;
            }
            var m = System.Text.RegularExpressions.Regex.Match(text.Trim(), @"^.+ \((-?\d+)\)$");
            return m.Success ? m.Groups[1].Value : text;
        }

        private string Scalar(LiveType t, ulong address)
        {
            var b = mem.Bytes(address, Math.Max(t.Size, 1));
            if (b == null)
            {
                return "?";
            }
            var c = CultureInfo.InvariantCulture;
            switch (t.Kind)
            {
                case LiveKind.Bool:
                    return b[0] != 0 ? "true" : "false";
                case LiveKind.Single:
                    return BinaryPrimitives.ReadSingleLittleEndian(b).ToString("R", c);
                case LiveKind.Double:
                    return BinaryPrimitives.ReadDoubleLittleEndian(b).ToString("R", c);
            }
            Int128 v = t.Min < 0
                ? t.Size switch { 1 => (sbyte)b[0], 2 => BinaryPrimitives.ReadInt16LittleEndian(b), 4 => BinaryPrimitives.ReadInt32LittleEndian(b), _ => BinaryPrimitives.ReadInt64LittleEndian(b) }
                : t.Size switch { 1 => b[0], 2 => BinaryPrimitives.ReadUInt16LittleEndian(b), 4 => BinaryPrimitives.ReadUInt32LittleEndian(b), _ => BinaryPrimitives.ReadUInt64LittleEndian(b) };
            if (t.Kind == LiveKind.Enum && t.Enum.Members.FirstOrDefault(m => m.Value == v) is { Name: { } name })
            {
                return $"{name} ({v.ToString(c)})";
            }
            return v.ToString(c);
        }

        /// <summary>Offsets of hasValue and value inside a Nullable&lt;T&gt; (from its runtime class).</summary>
        private (int HasValue, int Value) NullableLayout(LiveType nullable)
        {
            var fields = runtime.Fields(nullable.ClassPtr, statics: false);
            return (fields.Single(f => f.Name == "hasValue").Offset, fields.Single(f => f.Name == "value").Offset);
        }

        // ---------------------------------------------------------------- collections

        private List<LiveValue> Elements(LiveType t, ulong obj)
        {
            var owner = (obj + RuntimeLayout.ObjectKlass, mem.U64(obj) ?? 0);
            switch (t.Kind)
            {
                case LiveKind.Array:
                    return ArrayElements(t.Args[0], obj, int.MaxValue, owner);
                case LiveKind.List:
                {
                    var fields = runtime.Fields(mem.U64(obj) ?? 0, statics: false);
                    var items = Ref(obj, fields, "_items");
                    var size = Int(obj, fields, "_size") ?? 0;
                    return items == 0 ? [] : ArrayElements(t.Args[0], items, size, (items, mem.U64(items) ?? 0));
                }
                case LiveKind.Dictionary:
                case LiveKind.Set:
                {
                    var fields = runtime.Fields(mem.U64(obj) ?? 0, statics: false);
                    var entries = Ref(obj, fields, "_entries", "entries", "_slots", "m_slots");
                    var count = Int(obj, fields, "_count", "count", "_lastIndex", "m_lastIndex") ?? 0;
                    if (entries == 0 || mem.U64(entries) is not { } arrayClass)
                    {
                        return [];
                    }
                    var entryType = EntryTypeOf(fields, "_entries", "entries", "_slots", "m_slots");
                    return entryType == null ? [] : EntryElements(t, entryType, entries, count, (entries, arrayClass));
                }
                default:
                    return [];
            }
        }

        private LiveType EntryTypeOf(IReadOnlyList<LiveField> fields, params string[] names)
            => fields.FirstOrDefault(f => names.Contains(f.Name))?.Type is { Kind: LiveKind.Array } a && a.Args[0].ClassPtr != 0 ? a.Args[0] : null;

        private List<LiveValue> ArrayElements(LiveType element, ulong array, int limit, (ulong, ulong) owner)
        {
            var length = (int)Math.Min(mem.U64(array + RuntimeLayout.ArrayLength) ?? 0, (ulong)Math.Min(limit, MaxElements));
            var size = element.Kind is LiveKind.Struct or LiveKind.Nullable or LiveKind.Protected ? element.Size : Math.Max(element.Size, 1);
            var list = new List<LiveValue>(length);
            for (var i = 0; i < length && size > 0; i++)
            {
                var field = new LiveField($"[{i}]", element, 0, false, null);
                list.Add(Read(field, array + RuntimeLayout.ArrayData + (ulong)(i * size), owner));
            }
            return list;
        }

        /// <summary>Dictionary/HashSet entries: skips free slots (hashCode &lt; 0, or next &lt; -1 in the .NET Core layout).</summary>
        private List<LiveValue> EntryElements(LiveType collection, LiveType entry, ulong array, int count, (ulong, ulong) owner)
        {
            var fields = runtime.Fields(entry.ClassPtr, statics: false);
            var hash = fields.FirstOrDefault(f => f.Name is "hashCode" or "HashCode");
            var next = fields.FirstOrDefault(f => f.Name is "next" or "Next");
            var key = fields.FirstOrDefault(f => f.Name is "key");
            var value = fields.FirstOrDefault(f => f.Name is "value" or "Value");
            var length = (int)Math.Min(mem.U64(array + RuntimeLayout.ArrayLength) ?? 0, (ulong)Math.Min(count, MaxElements));
            var list = new List<LiveValue>();
            for (var i = 0; i < length && value != null; i++)
            {
                var at = array + RuntimeLayout.ArrayData + (ulong)(i * entry.Size);
                if ((hash != null && mem.I32(at + (ulong)hash.Offset) < 0) || (next != null && mem.I32(at + (ulong)next.Offset) < -1))
                {
                    continue;
                }
                var label = collection.Kind == LiveKind.Dictionary && key != null ? Read(key, at + (ulong)key.Offset, owner).Text : $"[{i}]";
                list.Add(Read(value with { Name = label }, at + (ulong)value.Offset, owner));
            }
            return list;
        }

        private ulong Ref(ulong obj, IReadOnlyList<LiveField> fields, params string[] names)
            => fields.FirstOrDefault(f => names.Contains(f.Name)) is { } f ? mem.U64(obj + (ulong)f.Offset) ?? 0 : 0;

        private int? Int(ulong obj, IReadOnlyList<LiveField> fields, params string[] names)
            => fields.FirstOrDefault(f => names.Contains(f.Name)) is { } f ? mem.I32(obj + (ulong)f.Offset) : null;
    }

    /// <summary>The object could not be read any more (freed, or the game exited).</summary>
    public sealed class GameExitedOrGoneException() : Exception(LiveObjects.Vanished);
}
