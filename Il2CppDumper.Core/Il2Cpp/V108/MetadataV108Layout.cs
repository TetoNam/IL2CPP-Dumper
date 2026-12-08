using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Il2CppDumper
{
    /// <summary>Sections of the v108 header, in header order (libil2cpp GlobalMetadataFileInternals.h).</summary>
    public enum V108Section
    {
        StringLiterals, StringLiteralData, Strings, Events, Properties, Methods, ParameterDefaultValues,
        FieldDefaultValues, FieldAndParameterDefaultValueData, FieldMarshaledSizes, Parameters, Fields,
        GenericParameters, GenericParameterConstraints, GenericContainers, NestedTypes, Interfaces,
        VtableMethods, InterfaceOffsets, TypeDefinitions, TypeInlineArrays, Images, Assemblies, FieldRefs,
        ReferencedAssemblies, AttributeData, AttributeDataRanges, UnresolvedIndirectCallParameterTypes,
        UnresolvedIndirectCallParameterRanges, WindowsRuntimeTypeNames, WindowsRuntimeStrings,
        ExportedTypeDefinitions, MethodSpecsOnGenericType, GenericMethodSpecsOnType, MethodSpecs,
        GenericMethodFunctionsDefinitions, GenericMethodFunctionsDefinitionsWithAdjustor, InvokerIndices,
        RgctxRanges, RgctxValues, StaticConstructorTypeIndices,
    }

    /// <summary>Serialized byte widths of variable-size indexes (libil2cpp SerializedIndexSizes).</summary>
    public sealed record IndexWidths(
        int TypeIndex, int GenericParameterIndex, int GenericContainerIndex, int TypeDefinitionIndex,
        int ParameterIndex, int InterfacesIndex, int EventIndex, int PropertyIndex, int NestedTypeIndex,
        int FieldIndex, int DefaultValueDataIndex, int MethodIndex, int GenericInstIndex,
        int GenericMethodIndex, int AdjustorThunkIndex);

    public static class MetadataV108Layout
    {
        public const int Version = 108;
        public const int SectionCount = 41;

        /// <summary>libil2cpp GetIndexSize: 1, 2 or 4 bytes depending on the element count.</summary>
        public static int IndexSize(long count) => count <= byte.MaxValue ? 1 : count <= ushort.MaxValue ? 2 : 4;

        /// <summary>
        /// Widths derived from metadata strides must agree with the binary's MetadataRegistration counts; a mismatch
        /// means the wrong registration was found and every type name would be silently wrong. Returns the error or null.
        /// </summary>
        public static string CheckBinaryCounts(IndexWidths w, long typesCount, long genericInstsCount, bool genericInstFromStrides = true)
        {
            if (w.TypeIndex != IndexSize(typesCount))
            {
                return $"ERROR: v108 typeIndex width mismatch: metadata strides say {w.TypeIndex} bytes, binary typesCount {typesCount} needs {IndexSize(typesCount)}. Wrong MetadataRegistration?";
            }
            if (genericInstFromStrides && w.GenericInstIndex != IndexSize(genericInstsCount))
            {
                return $"ERROR: v108 genericInstIndex width mismatch: metadata strides say {w.GenericInstIndex} bytes, binary genericInstsCount {genericInstsCount} needs {IndexSize(genericInstsCount)}. Wrong MetadataRegistration?";
            }
            return null;
        }

        public static int Stride(MetadataSection s) => s.Count == 0 ? 0 : (int)(s.Size / s.Count);

        /// <summary>
        /// Widths that depend on binary counts (typesCount, genericInstsCount) are derived from section strides:
        /// fields = StringIndex(4) + TypeIndex + token(4); method specs = MethodIndex + GenericInstIndex [+ GenericInstIndex].
        /// </summary>
        public static IndexWidths ComputeWidths(IReadOnlyList<MetadataSection> sections)
        {
            if (sections.Count != SectionCount)
            {
                throw new InvalidDataException($"ERROR: v108 metadata must have {SectionCount} sections, found {sections.Count}.");
            }
            MetadataSection S(V108Section s) => sections[(int)s];
            long C(V108Section s) => S(s).Count;

            var methodIndex = IndexSize(C(V108Section.Methods));
            var fields = S(V108Section.Fields);
            var typeIndex = fields.Count > 0 ? Stride(fields) - 8 : 4;

            int genericInst;
            if (C(V108Section.MethodSpecsOnGenericType) > 0)
                genericInst = Stride(S(V108Section.MethodSpecsOnGenericType)) - methodIndex;
            else if (C(V108Section.GenericMethodSpecsOnType) > 0)
                genericInst = Stride(S(V108Section.GenericMethodSpecsOnType)) - methodIndex;
            else if (C(V108Section.MethodSpecs) > 0)
                genericInst = (Stride(S(V108Section.MethodSpecs)) - methodIndex) / 2;
            else
                genericInst = 4;

            foreach (var (name, w) in new[] { ("typeIndex", typeIndex), ("genericInstIndex", genericInst) })
            {
                if (w != 1 && w != 2 && w != 4)
                {
                    throw new InvalidDataException($"ERROR: v108 {name} width {w} derived from section strides is invalid.");
                }
            }

            return new IndexWidths(
                TypeIndex: typeIndex,
                GenericParameterIndex: IndexSize(C(V108Section.GenericParameters)),
                GenericContainerIndex: IndexSize(C(V108Section.GenericContainers)),
                TypeDefinitionIndex: IndexSize(C(V108Section.TypeDefinitions)),
                ParameterIndex: IndexSize(C(V108Section.Parameters)),
                InterfacesIndex: IndexSize(C(V108Section.InterfaceOffsets)), // sic: libil2cpp uses interfaceOffsets.count
                EventIndex: IndexSize(C(V108Section.Events)),
                PropertyIndex: IndexSize(C(V108Section.Properties)),
                NestedTypeIndex: IndexSize(C(V108Section.NestedTypes)),
                FieldIndex: IndexSize(C(V108Section.Fields)),
                DefaultValueDataIndex: IndexSize(C(V108Section.FieldAndParameterDefaultValueData)),
                MethodIndex: methodIndex,
                GenericInstIndex: genericInst,
                GenericMethodIndex: IndexSize(C(V108Section.MethodSpecsOnGenericType) + C(V108Section.GenericMethodSpecsOnType) + C(V108Section.MethodSpecs)),
                AdjustorThunkIndex: IndexSize(C(V108Section.GenericMethodFunctionsDefinitionsWithAdjustor)));
        }
    }

    /// <summary>Little-endian reader over the metadata file with libil2cpp's variable-width index rule.</summary>
    public ref struct V108Cursor
    {
        private readonly ReadOnlySpan<byte> data;

        public V108Cursor(ReadOnlySpan<byte> data, int position)
        {
            this.data = data;
            Position = position;
        }

        public int Position { get; set; }

        public byte U8() => data[Position++];

        public ushort U16()
        {
            var v = BinaryPrimitives.ReadUInt16LittleEndian(data[Position..]);
            Position += 2;
            return v;
        }

        public short I16() => (short)U16();

        public uint U32()
        {
            var v = BinaryPrimitives.ReadUInt32LittleEndian(data[Position..]);
            Position += 4;
            return v;
        }

        public int I32() => (int)U32();

        /// <summary>Reads a 1/2/4-byte index; the all-ones value of that width means -1.</summary>
        public int Index(int width)
        {
            switch (width)
            {
                case 1:
                    var b = U8();
                    return b == byte.MaxValue ? -1 : b;
                case 2:
                    var s = U16();
                    return s == ushort.MaxValue ? -1 : s;
                case 4:
                    var i = U32();
                    return i == uint.MaxValue ? -1 : (int)i;
                default:
                    throw new ArgumentOutOfRangeException(nameof(width), width, "index width must be 1, 2 or 4");
            }
        }
    }
}
