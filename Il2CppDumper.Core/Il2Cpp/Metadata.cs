using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace Il2CppDumper
{
    public sealed class Metadata : BinaryStream
    {
        public Il2CppGlobalMetadataHeader header;
        public Il2CppImageDefinition[] imageDefs;
        public Il2CppAssemblyDefinition[] assemblyDefs;
        public Il2CppTypeDefinition[] typeDefs;
        public Il2CppMethodDefinition[] methodDefs;
        public Il2CppParameterDefinition[] parameterDefs;
        public Il2CppFieldDefinition[] fieldDefs;
        private Dictionary<int, Il2CppFieldDefaultValue> fieldDefaultValuesDic;
        private Dictionary<int, Il2CppParameterDefaultValue> parameterDefaultValuesDic;
        public Il2CppPropertyDefinition[] propertyDefs;
        public Il2CppCustomAttributeTypeRange[] attributeTypeRanges;
        public Il2CppCustomAttributeDataRange[] attributeDataRanges;
        private Dictionary<Il2CppImageDefinition, Dictionary<uint, int>> attributeTypeRangesDic;
        public Il2CppStringLiteral[] stringLiterals;
        private readonly Il2CppMetadataUsageList[] metadataUsageLists;
        private readonly Il2CppMetadataUsagePair[] metadataUsagePairs;
        public int[] attributeTypes;
        public int[] interfaceIndices;
        public Dictionary<Il2CppMetadataUsage, SortedDictionary<uint, uint>> metadataUsageDic;
        public long metadataUsagesCount;
        public int[] nestedTypeIndices;
        public Il2CppEventDefinition[] eventDefs;
        public Il2CppGenericContainer[] genericContainers;
        public Il2CppFieldRef[] fieldRefs;
        public Il2CppGenericParameter[] genericParameters;
        public int[] constraintIndices;
        public uint[] vtableMethods;
        public Il2CppRGCTXDefinition[] rgctxEntries;
        /// <summary>Set only for metadata v108 (Unity 6000.6).</summary>
        public V108Tables V108;

        private readonly Dictionary<uint, string> stringCache = new();

        public Metadata(Stream stream) : base(stream)
        {
            var sanity = ReadUInt32();
            if (sanity != 0xFAB11BAF)
            {
                throw new InvalidDataException("ERROR: Metadata file supplied is not valid metadata file.");
            }
            var version = ReadInt32();
            if (version < 0 || version > 1000)
            {
                throw new InvalidDataException("ERROR: Metadata file supplied is not valid metadata file.");
            }
            if (version == MetadataV108Layout.Version)
            {
                Version = version;
                ReadV108(stream);
                return;
            }
            if (version < 16 || version > 31)
            {
                throw new NotSupportedException($"ERROR: Metadata file supplied is not a supported version[{version}].");
            }
            Version = version;
            header = ReadClass<Il2CppGlobalMetadataHeader>(0);
            if (version == 24)
            {
                if (header.stringLiteralOffset == 264)
                {
                    Version = 24.2;
                    header = ReadClass<Il2CppGlobalMetadataHeader>(0);
                }
                else
                {
                    imageDefs = ReadMetadataClassArray<Il2CppImageDefinition>(header.imagesOffset, header.imagesSize);
                    if (imageDefs.Any(x => x.token != 1))
                    {
                        Version = 24.1;
                    }
                }
            }
            imageDefs = ReadMetadataClassArray<Il2CppImageDefinition>(header.imagesOffset, header.imagesSize);
            if (Version == 24.2 && header.assembliesSize / 68 < imageDefs.Length)
            {
                Version = 24.4;
            }
            var v241Plus = false;
            if (Version == 24.1 && header.assembliesSize / 64 == imageDefs.Length)
            {
                v241Plus = true;
            }
            if (v241Plus)
            {
                Version = 24.4;
            }
            assemblyDefs = ReadMetadataClassArray<Il2CppAssemblyDefinition>(header.assembliesOffset, header.assembliesSize);
            if (v241Plus)
            {
                Version = 24.1;
            }
            typeDefs = ReadMetadataClassArray<Il2CppTypeDefinition>(header.typeDefinitionsOffset, header.typeDefinitionsSize);
            methodDefs = ReadMetadataClassArray<Il2CppMethodDefinition>(header.methodsOffset, header.methodsSize);
            parameterDefs = ReadMetadataClassArray<Il2CppParameterDefinition>(header.parametersOffset, header.parametersSize);
            fieldDefs = ReadMetadataClassArray<Il2CppFieldDefinition>(header.fieldsOffset, header.fieldsSize);
            var fieldDefaultValues = ReadMetadataClassArray<Il2CppFieldDefaultValue>(header.fieldDefaultValuesOffset, header.fieldDefaultValuesSize);
            var parameterDefaultValues = ReadMetadataClassArray<Il2CppParameterDefaultValue>(header.parameterDefaultValuesOffset, header.parameterDefaultValuesSize);
            fieldDefaultValuesDic = fieldDefaultValues.ToDictionary(x => x.fieldIndex);
            parameterDefaultValuesDic = parameterDefaultValues.ToDictionary(x => x.parameterIndex);
            propertyDefs = ReadMetadataClassArray<Il2CppPropertyDefinition>(header.propertiesOffset, header.propertiesSize);
            interfaceIndices = ReadClassArray<int>(header.interfacesOffset, header.interfacesSize / 4);
            nestedTypeIndices = ReadClassArray<int>(header.nestedTypesOffset, header.nestedTypesSize / 4);
            eventDefs = ReadMetadataClassArray<Il2CppEventDefinition>(header.eventsOffset, header.eventsSize);
            genericContainers = ReadMetadataClassArray<Il2CppGenericContainer>(header.genericContainersOffset, header.genericContainersSize);
            genericParameters = ReadMetadataClassArray<Il2CppGenericParameter>(header.genericParametersOffset, header.genericParametersSize);
            constraintIndices = ReadClassArray<int>(header.genericParameterConstraintsOffset, header.genericParameterConstraintsSize / 4);
            vtableMethods = ReadClassArray<uint>(header.vtableMethodsOffset, header.vtableMethodsSize / 4);
            stringLiterals = ReadMetadataClassArray<Il2CppStringLiteral>(header.stringLiteralOffset, header.stringLiteralSize);
            if (Version > 16)
            {
                fieldRefs = ReadMetadataClassArray<Il2CppFieldRef>(header.fieldRefsOffset, header.fieldRefsSize);
                if (Version < 27)
                {
                    metadataUsageLists = ReadMetadataClassArray<Il2CppMetadataUsageList>(header.metadataUsageListsOffset, header.metadataUsageListsCount);
                    metadataUsagePairs = ReadMetadataClassArray<Il2CppMetadataUsagePair>(header.metadataUsagePairsOffset, header.metadataUsagePairsCount);

                    ProcessingMetadataUsage();
                }
            }
            if (Version > 20 && Version < 29)
            {
                attributeTypeRanges = ReadMetadataClassArray<Il2CppCustomAttributeTypeRange>(header.attributesInfoOffset, header.attributesInfoCount);
                attributeTypes = ReadClassArray<int>(header.attributeTypesOffset, header.attributeTypesCount / 4);
            }
            if (Version >= 29)
            {
                attributeDataRanges = ReadMetadataClassArray<Il2CppCustomAttributeDataRange>(header.attributeDataRangeOffset, header.attributeDataRangeSize);
            }
            if (Version > 24)
            {
                attributeTypeRangesDic = new Dictionary<Il2CppImageDefinition, Dictionary<uint, int>>();
                foreach (var imageDef in imageDefs)
                {
                    var dic = new Dictionary<uint, int>();
                    attributeTypeRangesDic[imageDef] = dic;
                    var end = imageDef.customAttributeStart + imageDef.customAttributeCount;
                    for (int i = imageDef.customAttributeStart; i < end; i++)
                    {
                        if (Version >= 29)
                        {
                            dic.Add(attributeDataRanges[i].token, i);
                        }
                        else
                        {
                            dic.Add(attributeTypeRanges[i].token, i);
                        }
                    }
                }
            }
            if (Version <= 24.1)
            {
                rgctxEntries = ReadMetadataClassArray<Il2CppRGCTXDefinition>(header.rgctxEntriesOffset, header.rgctxEntriesCount);
            }
        }

        private void ReadV108(Stream stream)
        {
            byte[] data;
            if (stream is MemoryStream ms)
            {
                data = ms.ToArray();
            }
            else
            {
                stream.Position = 0;
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                data = copy.ToArray();
            }
            var info = MetadataProbe.Probe(data);
            if (info.Layout != HeaderLayout.OffsetSizeCount)
            {
                throw new InvalidDataException("ERROR: v108 metadata must use the (offset, size, count) header layout.");
            }
            var sec = info.Sections.ToArray();
            var w = MetadataV108Layout.ComputeWidths(sec);
            MetadataSection S(V108Section x) => sec[(int)x];

            header = V108Reader.LegacyHeader(info.Version, sec);
            stringLiterals = V108Reader.StringLiterals(data, S(V108Section.StringLiterals), S(V108Section.StringLiteralData));
            eventDefs = V108Reader.ReadTable(data, S(V108Section.Events), w, V108Reader.Event, "events");
            propertyDefs = V108Reader.ReadTable(data, S(V108Section.Properties), w, V108Reader.Property, "properties");
            methodDefs = V108Reader.ReadTable(data, S(V108Section.Methods), w, V108Reader.Method, "methods");
            var parameterDefaultValues = V108Reader.ReadTable(data, S(V108Section.ParameterDefaultValues), w, V108Reader.ParameterDefault, "parameterDefaultValues");
            var fieldDefaultValues = V108Reader.ReadTable(data, S(V108Section.FieldDefaultValues), w, V108Reader.FieldDefault, "fieldDefaultValues");
            parameterDefs = V108Reader.ReadTable(data, S(V108Section.Parameters), w, V108Reader.Parameter, "parameters");
            fieldDefs = V108Reader.ReadTable(data, S(V108Section.Fields), w, V108Reader.Field, "fields");
            genericParameters = V108Reader.ReadTable(data, S(V108Section.GenericParameters), w, V108Reader.GenericParameter, "genericParameters");
            constraintIndices = V108Reader.ReadIndices(data, S(V108Section.GenericParameterConstraints), w.TypeIndex, "genericParameterConstraints");
            genericContainers = V108Reader.ReadTable(data, S(V108Section.GenericContainers), w, V108Reader.GenericContainer, "genericContainers");
            nestedTypeIndices = V108Reader.ReadIndices(data, S(V108Section.NestedTypes), 4, "nestedTypes");
            interfaceIndices = V108Reader.ReadIndices(data, S(V108Section.Interfaces), w.TypeIndex, "interfaces");
            vtableMethods = Array.ConvertAll(V108Reader.ReadIndices(data, S(V108Section.VtableMethods), 4, "vtableMethods"), x => (uint)x);
            typeDefs = V108Reader.ReadTable(data, S(V108Section.TypeDefinitions), w, V108Reader.TypeDefinition, "typeDefinitions");
            imageDefs = V108Reader.ReadTable(data, S(V108Section.Images), w, V108Reader.Image, "images");
            assemblyDefs = V108Reader.ReadTable(data, S(V108Section.Assemblies), w, V108Reader.Assembly, "assemblies");
            fieldRefs = V108Reader.ReadTable(data, S(V108Section.FieldRefs), w, V108Reader.FieldRef, "fieldRefs");
            attributeDataRanges = V108Reader.ReadTable(data, S(V108Section.AttributeDataRanges), w, V108Reader.AttributeDataRange, "attributeDataRanges");

            // v108 has no elementTypeIndex: for enums parentIndex holds the underlying type and the runtime
            // sets the parent to System.Enum (libil2cpp GlobalMetadata.cpp FromTypeDefinition). Restore the v31 meaning.
            var systemEnum = Array.Find(typeDefs, t => GetStringFromIndex(t.namespaceIndex) == "System" && GetStringFromIndex(t.nameIndex) == "Enum");
            foreach (var typeDef in typeDefs)
            {
                if (typeDef.IsEnum)
                {
                    typeDef.elementTypeIndex = typeDef.parentIndex;
                    typeDef.parentIndex = systemEnum?.byvalTypeIndex ?? -1;
                }
            }

            fieldDefaultValuesDic = fieldDefaultValues.ToDictionary(x => x.fieldIndex);
            parameterDefaultValuesDic = parameterDefaultValues.ToDictionary(x => x.parameterIndex);
            attributeTypeRangesDic = new Dictionary<Il2CppImageDefinition, Dictionary<uint, int>>();
            foreach (var imageDef in imageDefs)
            {
                var dic = new Dictionary<uint, int>();
                attributeTypeRangesDic[imageDef] = dic;
                var end = imageDef.customAttributeStart + imageDef.customAttributeCount;
                for (int i = imageDef.customAttributeStart; i < end; i++)
                {
                    dic.Add(attributeDataRanges[i].token, i);
                }
            }

            V108 = new V108Tables
            {
                Widths = w,
                Sections = sec,
                Data = data,
                RgctxRanges = V108Reader.ReadTable(data, S(V108Section.RgctxRanges), w, V108Reader.RgctxRange, "rgctxRanges"),
                RgctxValues = V108Reader.ReadTable(data, S(V108Section.RgctxValues), w, V108Reader.RgctxValue, "rgctxValues"),
                InvokerIndices = V108Reader.ReadIndices(data, S(V108Section.InvokerIndices), MetadataV108Layout.Stride(S(V108Section.InvokerIndices)), "invokerIndices"),
            };
        }

        private T[] ReadMetadataClassArray<T>(uint addr, int count) where T : new()
        {
            return ReadClassArray<T>(addr, count / SizeOf(typeof(T)));
        }

        public bool GetFieldDefaultValueFromIndex(int index, out Il2CppFieldDefaultValue value)
        {
            return fieldDefaultValuesDic.TryGetValue(index, out value);
        }

        public bool GetParameterDefaultValueFromIndex(int index, out Il2CppParameterDefaultValue value)
        {
            return parameterDefaultValuesDic.TryGetValue(index, out value);
        }

        /// <summary>
        /// v108: method specs (3 categories, in generic-method-index order) and generic method function tables.
        /// Pointer and invoker index widths depend on CodeRegistration counts, so this runs after the binary is searched.
        /// </summary>
        public (Il2CppMethodSpec[] Specs, Il2CppGenericMethodFunctionsDefinitions[] Table) ReadGenericMethodTablesV108(long genericMethodPointersCount, long invokerPointersCount)
        {
            var v = V108 ?? throw new InvalidOperationException("Not v108 metadata.");
            var w = v.Widths;
            var specs = new List<Il2CppMethodSpec>();
            specs.AddRange(V108Reader.ReadTable(v.Data, v[V108Section.MethodSpecsOnGenericType], w, V108Reader.MethodSpecOnGenericType, "methodSpecsOnGenericType"));
            specs.AddRange(V108Reader.ReadTable(v.Data, v[V108Section.GenericMethodSpecsOnType], w, V108Reader.GenericMethodSpecOnType, "genericMethodSpecsOnType"));
            specs.AddRange(V108Reader.ReadTable(v.Data, v[V108Section.MethodSpecs], w, V108Reader.MethodSpec, "methodSpecs"));

            var pointerWidth = MetadataV108Layout.IndexSize(genericMethodPointersCount);
            var invokerWidth = MetadataV108Layout.IndexSize(invokerPointersCount);
            var table = new List<Il2CppGenericMethodFunctionsDefinitions>();
            table.AddRange(V108Reader.ReadTable(v.Data, v[V108Section.GenericMethodFunctionsDefinitions], w,
                V108Reader.GenericMethodFunctions(pointerWidth, invokerWidth, false), "genericMethodFunctionsDefinitions"));
            table.AddRange(V108Reader.ReadTable(v.Data, v[V108Section.GenericMethodFunctionsDefinitionsWithAdjustor], w,
                V108Reader.GenericMethodFunctions(pointerWidth, invokerWidth, true), "genericMethodFunctionsDefinitionsWithAdjustor"));
            return (specs.ToArray(), table.ToArray());
        }

        /// <summary>v108: RGCTX definitions per image (module) name and method/type token.</summary>
        public Dictionary<string, Dictionary<uint, Il2CppRGCTXDefinition[]>> BuildRgctxV108()
        {
            var v = V108 ?? throw new InvalidOperationException("Not v108 metadata.");
            var result = new Dictionary<string, Dictionary<uint, Il2CppRGCTXDefinition[]>>(imageDefs.Length, StringComparer.Ordinal);
            foreach (var image in imageDefs)
            {
                var byToken = new Dictionary<uint, Il2CppRGCTXDefinition[]>();
                result[GetStringFromIndex(image.nameIndex)] = byToken;
                for (var i = image.rgctxRangesStart; i < image.rgctxRangesStart + image.rgctxRangesCount; i++)
                {
                    var range = v.RgctxRanges[i];
                    var defs = new Il2CppRGCTXDefinition[range.range.length];
                    Array.Copy(v.RgctxValues, range.range.start, defs, 0, range.range.length);
                    byToken.Add(range.token, defs);
                }
            }
            return result;
        }

        public uint GetDefaultValueFromIndex(int index)
        {
            return (uint)(header.fieldAndParameterDefaultValueDataOffset + index);
        }

        public string GetStringFromIndex(uint index)
        {
            if (!stringCache.TryGetValue(index, out var result))
            {
                result = ReadStringToNull(header.stringOffset + index);
                stringCache.Add(index, result);
            }
            return result;
        }

        public int GetCustomAttributeIndex(Il2CppImageDefinition imageDef, int customAttributeIndex, uint token)
        {
            if (Version > 24)
            {
                if (attributeTypeRangesDic[imageDef].TryGetValue(token, out var index))
                {
                    return index;
                }
                else
                {
                    return -1;
                }
            }
            else
            {
                return customAttributeIndex;
            }
        }

        public string GetStringLiteralFromIndex(uint index)
        {
            var stringLiteral = stringLiterals[index];
            Position = (uint)(header.stringLiteralDataOffset + stringLiteral.dataIndex);
            return Encoding.UTF8.GetString(ReadBytes((int)stringLiteral.length));
        }

        private void ProcessingMetadataUsage()
        {
            metadataUsageDic = new Dictionary<Il2CppMetadataUsage, SortedDictionary<uint, uint>>();
            for (uint i = 1; i <= 6; i++)
            {
                metadataUsageDic[(Il2CppMetadataUsage)i] = new SortedDictionary<uint, uint>();
            }
            foreach (var metadataUsageList in metadataUsageLists)
            {
                for (int i = 0; i < metadataUsageList.count; i++)
                {
                    var offset = metadataUsageList.start + i;
                    if (offset >= metadataUsagePairs.Length)
                    {
                        continue;
                    }
                    var metadataUsagePair = metadataUsagePairs[offset];
                    var usage = GetEncodedIndexType(metadataUsagePair.encodedSourceIndex);
                    var decodedIndex = GetDecodedMethodIndex(metadataUsagePair.encodedSourceIndex);
                    metadataUsageDic[(Il2CppMetadataUsage)usage][metadataUsagePair.destinationIndex] = decodedIndex;
                }
            }
            //metadataUsagesCount = metadataUsagePairs.Max(x => x.destinationIndex) + 1;
            metadataUsagesCount = metadataUsageDic.Max(x => x.Value.Select(y => y.Key).DefaultIfEmpty().Max()) + 1;
        }

        /// <summary>
        /// Maps the 3-bit usage of an encoded index to the legacy enum. v108 dropped Il2CppType (libil2cpp
        /// GlobalMetadataFileInternals.h: 1 TypeInfo, 2 MethodDef, 3 FieldInfo, 4 StringLiteral, 5 MethodRef, 6 FieldRva).
        /// Returns null for kinds the legacy model has no slot for (v108 FieldRva).
        /// </summary>
        public Il2CppMetadataUsage? NormalizeUsage(uint usage)
        {
            if (Version < MetadataV108Layout.Version)
            {
                return (Il2CppMetadataUsage)usage;
            }
            return usage switch
            {
                0 => Il2CppMetadataUsage.kIl2CppMetadataUsageInvalid,
                1 => Il2CppMetadataUsage.kIl2CppMetadataUsageTypeInfo,
                2 => Il2CppMetadataUsage.kIl2CppMetadataUsageMethodDef,
                3 => Il2CppMetadataUsage.kIl2CppMetadataUsageFieldInfo,
                4 => Il2CppMetadataUsage.kIl2CppMetadataUsageStringLiteral,
                5 => Il2CppMetadataUsage.kIl2CppMetadataUsageMethodRef,
                _ => null,
            };
        }

        public static uint GetEncodedIndexType(uint index)
        {
            return (index & 0xE0000000) >> 29;
        }

        public uint GetDecodedMethodIndex(uint index)
        {
            if (Version >= 27)
            {
                return (index & 0x1FFFFFFEU) >> 1;
            }
            return index & 0x1FFFFFFFU;
        }

        public int SizeOf(Type type)
        {
            if (V108 != null)
            {
                // Serialized row size in the file (turns runtime handles of dumped binaries back into indexes).
                if (type == typeof(Il2CppTypeDefinition)) return V108.Stride(V108Section.TypeDefinitions);
                if (type == typeof(Il2CppGenericParameter)) return V108.Stride(V108Section.GenericParameters);
            }
            var size = 0;
            foreach (var i in type.GetFields())
            {
                var attr = (VersionAttribute)Attribute.GetCustomAttribute(i, typeof(VersionAttribute));
                if (attr != null)
                {
                    if (Version < attr.Min || Version > attr.Max)
                        continue;
                }
                var fieldType = i.FieldType;
                if (fieldType.IsPrimitive)
                {
                    size += GetPrimitiveTypeSize(fieldType.Name);
                }
                else if (fieldType.IsEnum)
                {
                    var e = fieldType.GetField("value__").FieldType;
                    size += GetPrimitiveTypeSize(e.Name);
                }
                else if (fieldType.IsArray)
                {
                    var arrayLengthAttribute = i.GetCustomAttribute<ArrayLengthAttribute>();
                    size += arrayLengthAttribute.Length;
                }
                else
                {
                    size += SizeOf(fieldType);
                }
            }
            return size;

            static int GetPrimitiveTypeSize(string name)
            {
                return name switch
                {
                    "Int32" or "UInt32" => 4,
                    "Int16" or "UInt16" => 2,
                    _ => 0,
                };
            }
        }
    }
}
