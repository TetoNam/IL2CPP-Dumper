using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Il2CppDumper.Browse;

namespace Il2CppDumper.Saves
{
    /// <summary>
    /// Builds Key → (field name, type) for a [MessagePackObject] class from the engine's metadata. Key numbers come from
    /// the field attribute text ("[Key(2030)]", the same text dump.cs prints); types come from the Il2CppType of each
    /// field, never from parsing names.
    /// </summary>
    public static partial class SaveSchemaBuilder
    {
        private const int MaxDepth = 8;

        [GeneratedRegex(@"^\[Key\((\d+)\)\]$")]
        private static partial Regex KeyAttribute();

        public static SaveSchema Build(GameModel model, string rootType)
        {
            var root = model.Types.FirstOrDefault(t => t.Namespace.Length == 0 && t.Name == rootType)
                ?? throw new SaveFormatException($"save root type {rootType} not found");
            var builder = new Builder(model);
            var fields = new Dictionary<int, SaveField>();
            for (var type = root; type != null; type = builder.Parent(type))
            {
                foreach (var f in type.Fields.Where(f => !f.IsStatic && !f.IsConst))
                {
                    var key = f.Attributes.Select(a => KeyAttribute().Match(a)).FirstOrDefault(m => m.Success);
                    if (key == null)
                    {
                        continue;
                    }
                    var n = int.Parse(key.Groups[1].Value);
                    if (!fields.TryAdd(n, new SaveField(n, f.Name, builder.FieldType(f.FieldIndex))))
                    {
                        throw new SaveFormatException($"duplicate [Key({n})] in {rootType}");
                    }
                }
            }
            return new SaveSchema(rootType, fields);
        }

        /// <summary>Member names and values of an enum type definition (also used by the live editor).</summary>
        public static EnumInfo EnumOf(GameModel model, int typeDefIndex) => new Builder(model).EnumOf(model.Game.Metadata.typeDefs[typeDefIndex]);

        private sealed class Builder(GameModel model)
        {
            private readonly LoadedGame game = model.Game;
            private readonly Dictionary<Il2CppTypeDefinition, int> indexes = model.Game.Metadata.typeDefs
                .Select((t, i) => (t, i)).ToDictionary(x => x.t, x => x.i);

            public TypeNode Parent(TypeNode type)
            {
                var def = game.Metadata.typeDefs[type.TypeDefIndex];
                if (def.parentIndex < 0)
                {
                    return null;
                }
                var parent = game.Executor.GetTypeDefinitionFromIl2CppType(game.Il2Cpp.types[def.parentIndex]);
                return parent != null && indexes.TryGetValue(parent, out var i) && model.Types[i].Name != "Object" ? model.Types[i] : null;
            }

            public SaveType FieldType(int fieldIndex) => Of(game.Il2Cpp.types[game.Metadata.fieldDefs[fieldIndex].typeIndex], 0);

            private SaveType Of(Il2CppType t, int depth)
            {
                var display = game.Executor.GetTypeName(t, false, false);
                if (depth > MaxDepth)
                {
                    return Unsupported(display);
                }
                switch (t.type)
                {
                    case Il2CppTypeEnum.IL2CPP_TYPE_BOOLEAN:
                        return SaveType.Simple(SaveKind.Bool, display);
                    case Il2CppTypeEnum.IL2CPP_TYPE_R4:
                        return SaveType.Simple(SaveKind.Single, display);
                    case Il2CppTypeEnum.IL2CPP_TYPE_R8:
                        return SaveType.Simple(SaveKind.Double, display);
                    case Il2CppTypeEnum.IL2CPP_TYPE_STRING:
                        return SaveType.Simple(SaveKind.String, display);
                    case Il2CppTypeEnum.IL2CPP_TYPE_SZARRAY:
                    {
                        var element = game.Il2Cpp.GetIl2CppType(t.data.type);
                        return element.type == Il2CppTypeEnum.IL2CPP_TYPE_U1
                            ? SaveType.Simple(SaveKind.Bytes, display)
                            : new SaveType(SaveKind.List, display, 0, 0, [Of(element, depth + 1)], null, null);
                    }
                    case Il2CppTypeEnum.IL2CPP_TYPE_VALUETYPE:
                    case Il2CppTypeEnum.IL2CPP_TYPE_CLASS:
                    {
                        var def = game.Executor.GetTypeDefinitionFromIl2CppType(t);
                        if (def != null && def.IsEnum && def.elementTypeIndex >= 0)
                        {
                            var underlying = IntegerRange(game.Il2Cpp.types[def.elementTypeIndex].type);
                            if (underlying is { } r)
                            {
                                return new SaveType(SaveKind.Enum, display, r.Min, r.Max, [], EnumOf(def), null);
                            }
                        }
                        return Unsupported(display);
                    }
                    case Il2CppTypeEnum.IL2CPP_TYPE_GENERICINST:
                    {
                        var genericClass = game.Il2Cpp.MapVATR<Il2CppGenericClass>(t.data.generic_class);
                        var def = game.Executor.GetGenericClassTypeDefinition(genericClass);
                        var name = $"{game.Metadata.GetStringFromIndex(def.namespaceIndex)}.{game.Metadata.GetStringFromIndex(def.nameIndex)}";
                        var inst = game.Il2Cpp.MapVATR<Il2CppGenericInst>(genericClass.context.class_inst);
                        var args = game.Il2Cpp.MapVATR<ulong>(inst.type_argv, inst.type_argc)
                            .Select(p => Of(game.Il2Cpp.GetIl2CppType(p), depth + 1)).ToList();
                        var kind = name switch
                        {
                            "System.Nullable`1" => SaveKind.Nullable,
                            "System.Collections.Generic.Dictionary`2" => SaveKind.Dictionary,
                            "System.Collections.Generic.HashSet`1" => SaveKind.Set,
                            "System.Collections.Generic.List`1" => SaveKind.List,
                            _ when name.StartsWith("System.ValueTuple`", StringComparison.Ordinal) => SaveKind.Tuple,
                            _ => SaveKind.Unsupported,
                        };
                        return kind == SaveKind.Unsupported ? Unsupported(display) : new SaveType(kind, display, 0, 0, args, null, null);
                    }
                    default:
                        return IntegerRange(t.type) is { } range ? SaveType.Integer(display, range.Min, range.Max) : Unsupported(display);
                }
            }

            public EnumInfo EnumOf(Il2CppTypeDefinition def)
            {
                var index = indexes[def];
                var node = model.Types[index];
                var members = new List<(string, long)>();
                for (var i = def.fieldStart; i < def.fieldStart + def.field_count; i++)
                {
                    if (game.Metadata.GetFieldDefaultValueFromIndex(i, out var dv) && dv.dataIndex != -1
                        && game.Executor.TryGetDefaultValue(dv.typeIndex, dv.dataIndex, out var value))
                    {
                        var v = value is ulong u ? unchecked((long)u) : Convert.ToInt64(value);
                        members.Add((game.Metadata.GetStringFromIndex(game.Metadata.fieldDefs[i].nameIndex), v));
                    }
                }
                return new EnumInfo(node.Name, members, node.Attributes.Contains("[Flags]"));
            }

            private static SaveType Unsupported(string display)
                => new(SaveKind.Unsupported, display, 0, 0, [], null, $"지원하지 않는 형식: {display}");

            /// <summary>MessagePack-CSharp writes char as ushort; native ints as 64-bit.</summary>
            private static (Int128 Min, Int128 Max)? IntegerRange(Il2CppTypeEnum type) => type switch
            {
                Il2CppTypeEnum.IL2CPP_TYPE_I1 => (sbyte.MinValue, sbyte.MaxValue),
                Il2CppTypeEnum.IL2CPP_TYPE_U1 => (byte.MinValue, byte.MaxValue),
                Il2CppTypeEnum.IL2CPP_TYPE_CHAR or Il2CppTypeEnum.IL2CPP_TYPE_U2 => (ushort.MinValue, ushort.MaxValue),
                Il2CppTypeEnum.IL2CPP_TYPE_I2 => (short.MinValue, short.MaxValue),
                Il2CppTypeEnum.IL2CPP_TYPE_I4 => (int.MinValue, int.MaxValue),
                Il2CppTypeEnum.IL2CPP_TYPE_U4 => (uint.MinValue, uint.MaxValue),
                Il2CppTypeEnum.IL2CPP_TYPE_I8 or Il2CppTypeEnum.IL2CPP_TYPE_I => (long.MinValue, long.MaxValue),
                Il2CppTypeEnum.IL2CPP_TYPE_U8 or Il2CppTypeEnum.IL2CPP_TYPE_U => (ulong.MinValue, ulong.MaxValue),
                _ => null,
            };
        }
    }
}
