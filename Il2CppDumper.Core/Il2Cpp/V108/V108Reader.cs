using System;
using System.Collections.Generic;
using System.IO;

namespace Il2CppDumper
{
    /// <summary>v108-only tables that have no slot in the legacy model (used by the binary side).</summary>
    public sealed class V108Tables
    {
        public IndexWidths Widths;
        public MetadataSection[] Sections;
        public byte[] Data;
        public Il2CppTokenRangePair[] RgctxRanges;
        public Il2CppRGCTXDefinition[] RgctxValues;
        public int[] InvokerIndices;

        public MetadataSection this[V108Section s] => Sections[(int)s];
        public int Stride(V108Section s) => MetadataV108Layout.Stride(this[s]);
    }

    /// <summary>
    /// Deserializes v108 tables into the legacy model classes. Field order and widths follow
    /// libil2cpp vm/MetadataDeserialization.cpp (Unity 6000.6).
    /// </summary>
    public static class V108Reader
    {
        public delegate T Row<T>(ref V108Cursor c, IndexWidths w);

        /// <summary>Reads every row of a section and checks that exactly count * stride bytes were consumed.</summary>
        public static T[] ReadTable<T>(byte[] data, MetadataSection s, IndexWidths w, Row<T> row, string name)
        {
            if (s.Count == 0)
            {
                return [];
            }
            if (s.Size % s.Count != 0)
            {
                throw new InvalidDataException($"ERROR: v108 section {name}: size {s.Size} is not a multiple of count {s.Count}.");
            }
            var stride = (int)(s.Size / s.Count);
            var result = new T[s.Count];
            var c = new V108Cursor(data, (int)s.Offset);
            for (var i = 0; i < result.Length; i++)
            {
                var start = c.Position;
                result[i] = row(ref c, w);
                if (c.Position - start != stride)
                {
                    throw new InvalidDataException($"ERROR: v108 section {name}: row {i} used {c.Position - start} bytes, stride is {stride}.");
                }
            }
            return result;
        }

        /// <summary>Tables whose elements are a single index of the given width (or the section stride).</summary>
        public static int[] ReadIndices(byte[] data, MetadataSection s, int width, string name)
        {
            if (s.Count == 0)
            {
                return [];
            }
            var stride = (int)(s.Size / s.Count);
            if (stride != width || s.Size % s.Count != 0)
            {
                throw new InvalidDataException($"ERROR: v108 section {name}: stride {s.Size}/{s.Count} does not match index width {width}.");
            }
            var result = new int[s.Count];
            var c = new V108Cursor(data, (int)s.Offset);
            for (var i = 0; i < result.Length; i++)
            {
                result[i] = c.Index(width);
            }
            return result;
        }

        public static Il2CppEventDefinition Event(ref V108Cursor c, IndexWidths w) => new()
        {
            nameIndex = c.U32(),
            typeIndex = c.Index(w.TypeIndex),
            add = c.Index(w.MethodIndex),
            remove = c.Index(w.MethodIndex),
            raise = c.Index(w.MethodIndex),
            token = c.U32(),
        };

        public static Il2CppPropertyDefinition Property(ref V108Cursor c, IndexWidths w) => new()
        {
            nameIndex = c.U32(),
            get = c.Index(w.MethodIndex),
            set = c.Index(w.MethodIndex),
            attrs = c.U32(),
            token = c.U32(),
        };

        public static Il2CppMethodDefinition Method(ref V108Cursor c, IndexWidths w) => new()
        {
            nameIndex = c.U32(),
            declaringType = c.Index(w.TypeDefinitionIndex),
            returnType = c.Index(w.TypeIndex),
            returnParameterToken = c.I32(),
            parameterStart = c.Index(w.ParameterIndex),
            genericContainerIndex = c.Index(w.GenericContainerIndex),
            token = c.U32(),
            flags = c.U16(),
            iflags = c.U16(),
            slot = c.U16(),
            parameterCount = c.U16(),
        };

        public static Il2CppParameterDefaultValue ParameterDefault(ref V108Cursor c, IndexWidths w) => new()
        {
            parameterIndex = c.Index(w.ParameterIndex),
            typeIndex = c.Index(w.TypeIndex),
            dataIndex = c.Index(w.DefaultValueDataIndex),
        };

        public static Il2CppFieldDefaultValue FieldDefault(ref V108Cursor c, IndexWidths w) => new()
        {
            fieldIndex = c.Index(w.FieldIndex),
            typeIndex = c.Index(w.TypeIndex),
            dataIndex = c.Index(w.DefaultValueDataIndex),
        };

        public static Il2CppParameterDefinition Parameter(ref V108Cursor c, IndexWidths w) => new()
        {
            nameIndex = c.U32(),
            token = c.U32(),
            typeIndex = c.Index(w.TypeIndex),
        };

        public static Il2CppFieldDefinition Field(ref V108Cursor c, IndexWidths w) => new()
        {
            nameIndex = c.U32(),
            typeIndex = c.Index(w.TypeIndex),
            token = c.U32(),
        };

        public static Il2CppTypeDefinition TypeDefinition(ref V108Cursor c, IndexWidths w) => new()
        {
            nameIndex = c.U32(),
            namespaceIndex = c.U32(),
            byvalTypeIndex = c.Index(w.TypeIndex),
            declaringTypeIndex = c.Index(w.TypeIndex),
            parentIndex = c.Index(w.TypeIndex),
            elementTypeIndex = -1, // not serialized in v108
            genericContainerIndex = c.Index(w.GenericContainerIndex),
            flags = c.U32(),
            fieldStart = c.Index(w.FieldIndex),
            methodStart = c.Index(w.MethodIndex),
            eventStart = c.Index(w.EventIndex),
            propertyStart = c.Index(w.PropertyIndex),
            nestedTypesStart = c.Index(w.NestedTypeIndex),
            interfacesStart = c.Index(w.InterfacesIndex),
            vtableStart = c.I32(),
            interfaceOffsetsStart = c.Index(w.InterfacesIndex),
            method_count = c.U16(),
            property_count = c.U16(),
            field_count = c.U16(),
            event_count = c.U16(),
            nested_type_count = c.U16(),
            vtable_count = c.U16(),
            interfaces_count = c.U16(),
            interface_offsets_count = c.U16(),
            bitfield = c.U32(),
            token = c.U32(),
        };

        public static Il2CppImageDefinition Image(ref V108Cursor c, IndexWidths w) => new()
        {
            nameIndex = c.U32(),
            assemblyIndex = c.I32(),
            typeStart = c.Index(w.TypeDefinitionIndex),
            typeCount = c.U32(),
            exportedTypeStart = c.Index(w.TypeDefinitionIndex),
            exportedTypeCount = c.U32(),
            entryPointIndex = c.Index(w.MethodIndex),
            token = c.U32(),
            customAttributeStart = c.I32(),
            customAttributeCount = c.U32(),
            invokerIndicesStart = c.U32(),
            rgctxRangesStart = c.U32(),
            rgctxRangesCount = c.U32(),
            staticConstructorStart = (uint)c.Index(w.TypeDefinitionIndex),
            staticConstructorCount = c.U32(),
        };

        public static Il2CppAssemblyDefinition Assembly(ref V108Cursor c, IndexWidths w)
        {
            var a = new Il2CppAssemblyDefinition
            {
                imageIndex = c.I32(),
                token = c.U32(),
            };
            c.U32(); // moduleToken (no slot in the legacy model)
            a.referencedAssemblyStart = c.I32();
            a.referencedAssemblyCount = c.I32();
            var n = new Il2CppAssemblyNameDefinition
            {
                nameIndex = c.U32(),
                cultureIndex = c.U32(),
                publicKeyIndex = c.U32(),
                hash_alg = c.U32(),
                hash_len = c.I32(),
                flags = c.U32(),
                major = c.I32(),
                minor = c.I32(),
                build = c.I32(),
                revision = c.I32(),
                public_key_token = new byte[8],
            };
            for (var i = 0; i < 8; i++)
            {
                n.public_key_token[i] = c.U8();
            }
            a.aname = n;
            return a;
        }

        public static Il2CppFieldRef FieldRef(ref V108Cursor c, IndexWidths w) => new()
        {
            typeIndex = c.Index(w.TypeIndex),
            fieldIndex = c.Index(w.FieldIndex),
        };

        public static Il2CppGenericParameter GenericParameter(ref V108Cursor c, IndexWidths w) => new()
        {
            ownerIndex = c.Index(w.GenericContainerIndex),
            nameIndex = c.U32(),
            constraintsStart = c.I16(),
            constraintsCount = c.I16(),
            num = c.U16(),
            flags = c.U16(),
        };

        public static Il2CppGenericContainer GenericContainer(ref V108Cursor c, IndexWidths w) => new()
        {
            ownerIndex = c.I32(),
            type_argc = c.U16(),
            is_method = c.U8(),
            genericParameterStart = c.Index(w.GenericParameterIndex),
        };

        public static Il2CppCustomAttributeDataRange AttributeDataRange(ref V108Cursor c, IndexWidths w) => new()
        {
            token = c.U32(),
            startOffset = c.U32(),
        };

        public static Il2CppTokenRangePair RgctxRange(ref V108Cursor c, IndexWidths w) => new()
        {
            token = c.U32(),
            range = new Il2CppRange { start = c.I32(), length = c.I32() },
        };

        /// <summary>libil2cpp MetadataCache.h RGCTXCollection: 1 byte type + 4 bytes data.</summary>
        public static Il2CppRGCTXDefinition RgctxValue(ref V108Cursor c, IndexWidths w)
        {
            var type = c.U8();
            var value = c.U32();
            // The value is stored inline (an index), not behind a pointer as in v27.2-v31.
            return new Il2CppRGCTXDefinition { type_post29 = type, _data = value, data = new Il2CppRGCTXDefinitionData { rgctxDataDummy = (int)value } };
        }

        /// <summary>Category 1: non-generic method on a generic type (class instance only).</summary>
        public static Il2CppMethodSpec MethodSpecOnGenericType(ref V108Cursor c, IndexWidths w) => new()
        {
            methodDefinitionIndex = c.Index(w.MethodIndex),
            classIndexIndex = c.Index(w.GenericInstIndex),
            methodIndexIndex = -1,
        };

        /// <summary>Category 2: generic method on a non-generic type (method instance only).</summary>
        public static Il2CppMethodSpec GenericMethodSpecOnType(ref V108Cursor c, IndexWidths w) => new()
        {
            methodDefinitionIndex = c.Index(w.MethodIndex),
            classIndexIndex = -1,
            methodIndexIndex = c.Index(w.GenericInstIndex),
        };

        /// <summary>Category 3: generic method on a generic type.</summary>
        public static Il2CppMethodSpec MethodSpec(ref V108Cursor c, IndexWidths w) => new()
        {
            methodDefinitionIndex = c.Index(w.MethodIndex),
            classIndexIndex = c.Index(w.GenericInstIndex),
            methodIndexIndex = c.Index(w.GenericInstIndex),
        };

        /// <summary>Generic method function tables; their pointer/invoker widths come from CodeRegistration counts.</summary>
        public static Row<Il2CppGenericMethodFunctionsDefinitions> GenericMethodFunctions(int pointerWidth, int invokerWidth, bool withAdjustor) =>
            (ref V108Cursor c, IndexWidths w) =>
            {
                var d = new Il2CppGenericMethodFunctionsDefinitions
                {
                    genericMethodIndex = c.Index(w.GenericMethodIndex),
                    indices = new Il2CppGenericMethodIndices
                    {
                        methodIndex = c.Index(pointerWidth),
                        invokerIndex = c.Index(invokerWidth),
                        adjustorThunk = -1,
                    },
                };
                if (withAdjustor)
                {
                    d.indices.adjustorThunk = c.Index(w.AdjustorThunkIndex);
                }
                return d;
            };

        /// <summary>stringLiterals holds count = literals + 1 data offsets; length is the next offset minus this one.</summary>
        public static Il2CppStringLiteral[] StringLiterals(byte[] data, MetadataSection s, MetadataSection literalData)
        {
            if (s.Count == 0)
            {
                return [];
            }
            if (s.Size != s.Count * 4)
            {
                throw new InvalidDataException($"ERROR: v108 stringLiterals: size {s.Size} != 4 * count {s.Count}.");
            }
            var c = new V108Cursor(data, (int)s.Offset);
            var offsets = new uint[s.Count];
            for (var i = 0; i < offsets.Length; i++)
            {
                offsets[i] = c.U32();
            }
            var result = new Il2CppStringLiteral[s.Count - 1];
            for (var i = 0; i < result.Length; i++)
            {
                if (offsets[i + 1] < offsets[i] || offsets[i + 1] > literalData.Size)
                {
                    throw new InvalidDataException($"ERROR: v108 stringLiterals: offset {i} out of order or out of range.");
                }
                result[i] = new Il2CppStringLiteral { dataIndex = (int)offsets[i], length = offsets[i + 1] - offsets[i] };
            }
            return result;
        }

        /// <summary>Legacy header with each v108 section's offset and size, so existing consumers keep working.</summary>
        public static Il2CppGlobalMetadataHeader LegacyHeader(int version, IReadOnlyList<MetadataSection> s)
        {
            uint O(V108Section x) => s[(int)x].Offset;
            int Z(V108Section x) => (int)s[(int)x].Size;
            return new Il2CppGlobalMetadataHeader
            {
                sanity = MetadataProbe.Magic,
                version = version,
                stringLiteralOffset = O(V108Section.StringLiterals), stringLiteralSize = Z(V108Section.StringLiterals),
                stringLiteralDataOffset = O(V108Section.StringLiteralData), stringLiteralDataSize = Z(V108Section.StringLiteralData),
                stringOffset = O(V108Section.Strings), stringSize = Z(V108Section.Strings),
                eventsOffset = O(V108Section.Events), eventsSize = Z(V108Section.Events),
                propertiesOffset = O(V108Section.Properties), propertiesSize = Z(V108Section.Properties),
                methodsOffset = O(V108Section.Methods), methodsSize = Z(V108Section.Methods),
                parameterDefaultValuesOffset = O(V108Section.ParameterDefaultValues), parameterDefaultValuesSize = Z(V108Section.ParameterDefaultValues),
                fieldDefaultValuesOffset = O(V108Section.FieldDefaultValues), fieldDefaultValuesSize = Z(V108Section.FieldDefaultValues),
                fieldAndParameterDefaultValueDataOffset = O(V108Section.FieldAndParameterDefaultValueData), fieldAndParameterDefaultValueDataSize = Z(V108Section.FieldAndParameterDefaultValueData),
                fieldMarshaledSizesOffset = (int)O(V108Section.FieldMarshaledSizes), fieldMarshaledSizesSize = Z(V108Section.FieldMarshaledSizes),
                parametersOffset = O(V108Section.Parameters), parametersSize = Z(V108Section.Parameters),
                fieldsOffset = O(V108Section.Fields), fieldsSize = Z(V108Section.Fields),
                genericParametersOffset = O(V108Section.GenericParameters), genericParametersSize = Z(V108Section.GenericParameters),
                genericParameterConstraintsOffset = O(V108Section.GenericParameterConstraints), genericParameterConstraintsSize = Z(V108Section.GenericParameterConstraints),
                genericContainersOffset = O(V108Section.GenericContainers), genericContainersSize = Z(V108Section.GenericContainers),
                nestedTypesOffset = O(V108Section.NestedTypes), nestedTypesSize = Z(V108Section.NestedTypes),
                interfacesOffset = O(V108Section.Interfaces), interfacesSize = Z(V108Section.Interfaces),
                vtableMethodsOffset = O(V108Section.VtableMethods), vtableMethodsSize = Z(V108Section.VtableMethods),
                interfaceOffsetsOffset = (int)O(V108Section.InterfaceOffsets), interfaceOffsetsSize = Z(V108Section.InterfaceOffsets),
                typeDefinitionsOffset = O(V108Section.TypeDefinitions), typeDefinitionsSize = Z(V108Section.TypeDefinitions),
                imagesOffset = O(V108Section.Images), imagesSize = Z(V108Section.Images),
                assembliesOffset = O(V108Section.Assemblies), assembliesSize = Z(V108Section.Assemblies),
                fieldRefsOffset = O(V108Section.FieldRefs), fieldRefsSize = Z(V108Section.FieldRefs),
                referencedAssembliesOffset = (int)O(V108Section.ReferencedAssemblies), referencedAssembliesSize = Z(V108Section.ReferencedAssemblies),
                attributeDataOffset = O(V108Section.AttributeData), attributeDataSize = Z(V108Section.AttributeData),
                attributeDataRangeOffset = O(V108Section.AttributeDataRanges), attributeDataRangeSize = Z(V108Section.AttributeDataRanges),
                unresolvedVirtualCallParameterTypesOffset = (int)O(V108Section.UnresolvedIndirectCallParameterTypes), unresolvedVirtualCallParameterTypesSize = Z(V108Section.UnresolvedIndirectCallParameterTypes),
                unresolvedVirtualCallParameterRangesOffset = (int)O(V108Section.UnresolvedIndirectCallParameterRanges), unresolvedVirtualCallParameterRangesSize = Z(V108Section.UnresolvedIndirectCallParameterRanges),
                windowsRuntimeTypeNamesOffset = (int)O(V108Section.WindowsRuntimeTypeNames), windowsRuntimeTypeNamesSize = Z(V108Section.WindowsRuntimeTypeNames),
                windowsRuntimeStringsOffset = (int)O(V108Section.WindowsRuntimeStrings), windowsRuntimeStringsSize = Z(V108Section.WindowsRuntimeStrings),
                exportedTypeDefinitionsOffset = (int)O(V108Section.ExportedTypeDefinitions), exportedTypeDefinitionsSize = Z(V108Section.ExportedTypeDefinitions),
            };
        }
    }
}
