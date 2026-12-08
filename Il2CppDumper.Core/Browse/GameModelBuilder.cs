using System;
using System.Collections.Generic;
using System.Linq;
using static Il2CppDumper.Il2CppConstants;

namespace Il2CppDumper.Browse
{
    public static class GameModelBuilder
    {
        /// <summary>Builds the browse model. Uses the same declaration strings and address calls as dump.cs.</summary>
        public static GameModel Build(LoadedGame game, StructOutput symbols)
        {
            var metadata = game.Metadata;
            var il2Cpp = game.Il2Cpp;
            var executor = game.Executor;
            var decl = new CSharpDeclarations(executor);

            var specIndex = new Dictionary<Il2CppMethodSpec, int>(ReferenceEqualityComparer.Instance);
            if (il2Cpp.methodSpecs != null)
            {
                for (var i = 0; i < il2Cpp.methodSpecs.Length; i++)
                {
                    specIndex.TryAdd(il2Cpp.methodSpecs[i], i);
                }
            }

            var declaring = new Dictionary<int, int>();
            for (var t = 0; t < metadata.typeDefs.Length; t++)
            {
                var td = metadata.typeDefs[t];
                for (var n = 0; n < td.nested_type_count; n++)
                {
                    declaring[metadata.nestedTypeIndices[td.nestedTypesStart + n]] = t;
                }
            }

            var types = new TypeNode[metadata.typeDefs.Length];
            var images = new List<ImageNode>();
            for (var imageIndex = 0; imageIndex < metadata.imageDefs.Length; imageIndex++)
            {
                var imageDef = metadata.imageDefs[imageIndex];
                var imageName = metadata.GetStringFromIndex(imageDef.nameIndex);
                var typeEnd = imageDef.typeStart + imageDef.typeCount;
                for (var t = imageDef.typeStart; t < typeEnd; t++)
                {
                    types[t] = BuildType(t, imageIndex, imageDef, imageName, declaring, specIndex, game, decl);
                }
                var namespaces = Enumerable.Range(imageDef.typeStart, (int)imageDef.typeCount)
                    .Where(t => types[t].DeclaringTypeDefIndex == null)
                    .GroupBy(t => types[t].Namespace)
                    .OrderBy(g => g.Key, StringComparer.Ordinal)
                    .Select(g => new NamespaceNode(g.Key, g.OrderBy(t => types[t].Name, StringComparer.OrdinalIgnoreCase).ToArray()))
                    .ToArray();
                images.Add(new ImageNode(imageIndex, imageName, namespaces));
            }

            var strings = symbols.Script.ScriptString.Select((s, i) => new StringLiteralNode(i, s.Value, s.Address, symbols.StringLiteralIndexes[i])).ToArray();
            return new GameModel(images, types, strings, symbols, game);
        }

        private static TypeNode BuildType(int typeDefIndex, int imageIndex, Il2CppImageDefinition imageDef, string imageName,
            Dictionary<int, int> declaring, Dictionary<Il2CppMethodSpec, int> specIndex, LoadedGame game, CSharpDeclarations decl)
        {
            var metadata = game.Metadata;
            var il2Cpp = game.Il2Cpp;
            var executor = game.Executor;
            var typeDef = metadata.typeDefs[typeDefIndex];

            var attributes = decl.Attributes(imageDef, typeDef.customAttributeIndex, typeDef.token).ToList();
            if (decl.TypeIsSerializable(typeDefIndex))
            {
                attributes.Add("[Serializable]");
            }

            var fields = new List<FieldNode>();
            for (var i = typeDef.fieldStart; i < typeDef.fieldStart + typeDef.field_count; i++)
            {
                var fieldDef = metadata.fieldDefs[i];
                var isConst = decl.FieldIsConst(i);
                var isStatic = decl.FieldIsStatic(i);
                int? offset = isConst ? null : il2Cpp.GetFieldOffsetFromIndex(typeDefIndex, i - typeDef.fieldStart, i, typeDef.IsValueType, isStatic);
                fields.Add(new FieldNode(i, metadata.GetStringFromIndex(fieldDef.nameIndex), decl.FieldDeclaration(i), isStatic, isConst, offset,
                    decl.Attributes(imageDef, fieldDef.customAttributeIndex, fieldDef.token)));
            }

            var properties = new List<PropertyNode>();
            for (var i = typeDef.propertyStart; i < typeDef.propertyStart + typeDef.property_count; i++)
            {
                var propertyDef = metadata.propertyDefs[i];
                properties.Add(new PropertyNode(i, metadata.GetStringFromIndex(propertyDef.nameIndex), decl.PropertyDeclaration(i, typeDefIndex),
                    decl.Attributes(imageDef, propertyDef.customAttributeIndex, propertyDef.token)));
            }

            var methods = new List<MethodNode>();
            for (var i = typeDef.methodStart; i < typeDef.methodStart + typeDef.method_count; i++)
            {
                var methodDef = metadata.methodDefs[i];
                var isAbstract = (methodDef.flags & METHOD_ATTRIBUTE_ABSTRACT) != 0;
                var pointer = il2Cpp.GetMethodPointer(imageName, methodDef);
                var hasCode = !isAbstract && pointer > 0;
                var instances = new List<GenericInstanceNode>();
                if (il2Cpp.methodDefinitionMethodSpecs.TryGetValue(i, out var specs))
                {
                    foreach (var spec in specs)
                    {
                        var p = il2Cpp.methodSpecGenericMethodPointers[spec];
                        instances.Add(new GenericInstanceNode(specIndex.TryGetValue(spec, out var si) ? si : -1, decl.GenericInstanceName(spec),
                            p > 0 ? il2Cpp.GetRVA(p) : null));
                    }
                }
                methods.Add(new MethodNode(i, metadata.GetStringFromIndex(methodDef.nameIndex), decl.MethodSignature(i),
                    hasCode ? il2Cpp.GetRVA(pointer) : null, hasCode ? pointer : null, hasCode ? il2Cpp.MapVATR(pointer) : null,
                    methodDef.slot != ushort.MaxValue ? methodDef.slot : null, instances,
                    decl.Attributes(imageDef, methodDef.customAttributeIndex, methodDef.token)));
            }

            var kind = (typeDef.flags & TYPE_ATTRIBUTE_INTERFACE) != 0 ? TypeKind.Interface
                : typeDef.IsEnum ? TypeKind.Enum
                : typeDef.IsValueType ? TypeKind.Struct
                : TypeKind.Class;
            var nested = Enumerable.Range(0, typeDef.nested_type_count).Select(n => metadata.nestedTypeIndices[typeDef.nestedTypesStart + n]).ToArray();
            return new TypeNode(typeDefIndex, imageIndex, metadata.GetStringFromIndex(typeDef.namespaceIndex),
                executor.GetTypeDefName(typeDef, false, true), kind, decl.TypeHeader(typeDefIndex), attributes,
                declaring.TryGetValue(typeDefIndex, out var d) ? d : null, nested, fields, properties, methods);
        }
    }
}
