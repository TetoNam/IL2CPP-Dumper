using System.Collections.Generic;
using System.Text;
using static Il2CppDumper.Il2CppConstants;

namespace Il2CppDumper
{
    /// <summary>
    /// The C#-style declaration strings written to dump.cs. Shared by <see cref="Il2CppDecompiler"/> and the browse model
    /// so both show exactly the same text. Strings exclude indentation, trailing ";", bodies and offset comments.
    /// </summary>
    public sealed class CSharpDeclarations
    {
        private readonly Il2CppExecutor executor;
        private readonly Metadata metadata;
        private readonly Il2Cpp il2Cpp;
        private readonly Dictionary<Il2CppMethodDefinition, string> methodModifiers = new();

        public CSharpDeclarations(Il2CppExecutor executor)
        {
            this.executor = executor;
            metadata = executor.metadata;
            il2Cpp = executor.il2Cpp;
        }

        /// <summary>e.g. "public sealed class SaveLoadWindow : UiWindowExt" (no TypeDefIndex comment, no brace).</summary>
        public string TypeHeader(int typeDefIndex)
        {
            var typeDef = metadata.typeDefs[typeDefIndex];
            var extends = new List<string>();
            if (typeDef.parentIndex >= 0)
            {
                var parent = il2Cpp.types[typeDef.parentIndex];
                var parentName = executor.GetTypeName(parent, false, false);
                if (!typeDef.IsValueType && !typeDef.IsEnum && parentName != "object")
                {
                    extends.Add(parentName);
                }
            }
            if (typeDef.interfaces_count > 0)
            {
                for (int i = 0; i < typeDef.interfaces_count; i++)
                {
                    var @interface = il2Cpp.types[metadata.interfaceIndices[typeDef.interfacesStart + i]];
                    extends.Add(executor.GetTypeName(@interface, false, false));
                }
            }
            var sb = new StringBuilder();
            var visibility = typeDef.flags & TYPE_ATTRIBUTE_VISIBILITY_MASK;
            switch (visibility)
            {
                case TYPE_ATTRIBUTE_PUBLIC:
                case TYPE_ATTRIBUTE_NESTED_PUBLIC:
                    sb.Append("public ");
                    break;
                case TYPE_ATTRIBUTE_NOT_PUBLIC:
                case TYPE_ATTRIBUTE_NESTED_FAM_AND_ASSEM:
                case TYPE_ATTRIBUTE_NESTED_ASSEMBLY:
                    sb.Append("internal ");
                    break;
                case TYPE_ATTRIBUTE_NESTED_PRIVATE:
                    sb.Append("private ");
                    break;
                case TYPE_ATTRIBUTE_NESTED_FAMILY:
                    sb.Append("protected ");
                    break;
                case TYPE_ATTRIBUTE_NESTED_FAM_OR_ASSEM:
                    sb.Append("protected internal ");
                    break;
            }
            if ((typeDef.flags & TYPE_ATTRIBUTE_ABSTRACT) != 0 && (typeDef.flags & TYPE_ATTRIBUTE_SEALED) != 0)
                sb.Append("static ");
            else if ((typeDef.flags & TYPE_ATTRIBUTE_INTERFACE) == 0 && (typeDef.flags & TYPE_ATTRIBUTE_ABSTRACT) != 0)
                sb.Append("abstract ");
            else if (!typeDef.IsValueType && !typeDef.IsEnum && (typeDef.flags & TYPE_ATTRIBUTE_SEALED) != 0)
                sb.Append("sealed ");
            if ((typeDef.flags & TYPE_ATTRIBUTE_INTERFACE) != 0)
                sb.Append("interface ");
            else if (typeDef.IsEnum)
                sb.Append("enum ");
            else if (typeDef.IsValueType)
                sb.Append("struct ");
            else
                sb.Append("class ");
            sb.Append(executor.GetTypeDefName(typeDef, false, true));
            if (extends.Count > 0)
                sb.Append($" : {string.Join(", ", extends)}");
            return sb.ToString();
        }

        public bool TypeIsSerializable(int typeDefIndex) => (metadata.typeDefs[typeDefIndex].flags & TYPE_ATTRIBUTE_SERIALIZABLE) != 0;

        public bool FieldIsConst(int fieldIndex) => (il2Cpp.types[metadata.fieldDefs[fieldIndex].typeIndex].attrs & FIELD_ATTRIBUTE_LITERAL) != 0;

        public bool FieldIsStatic(int fieldIndex)
            => !FieldIsConst(fieldIndex) && (il2Cpp.types[metadata.fieldDefs[fieldIndex].typeIndex].attrs & FIELD_ATTRIBUTE_STATIC) != 0;

        /// <summary>e.g. "private int _slotIndex" or "public const int K = 42" (no ";" or offset comment).</summary>
        public string FieldDeclaration(int fieldIndex)
        {
            var fieldDef = metadata.fieldDefs[fieldIndex];
            var fieldType = il2Cpp.types[fieldDef.typeIndex];
            var sb = new StringBuilder();
            var access = fieldType.attrs & FIELD_ATTRIBUTE_FIELD_ACCESS_MASK;
            switch (access)
            {
                case FIELD_ATTRIBUTE_PRIVATE:
                    sb.Append("private ");
                    break;
                case FIELD_ATTRIBUTE_PUBLIC:
                    sb.Append("public ");
                    break;
                case FIELD_ATTRIBUTE_FAMILY:
                    sb.Append("protected ");
                    break;
                case FIELD_ATTRIBUTE_ASSEMBLY:
                case FIELD_ATTRIBUTE_FAM_AND_ASSEM:
                    sb.Append("internal ");
                    break;
                case FIELD_ATTRIBUTE_FAM_OR_ASSEM:
                    sb.Append("protected internal ");
                    break;
            }
            if ((fieldType.attrs & FIELD_ATTRIBUTE_LITERAL) != 0)
            {
                sb.Append("const ");
            }
            else
            {
                if ((fieldType.attrs & FIELD_ATTRIBUTE_STATIC) != 0)
                {
                    sb.Append("static ");
                }
                if ((fieldType.attrs & FIELD_ATTRIBUTE_INIT_ONLY) != 0)
                {
                    sb.Append("readonly ");
                }
            }
            sb.Append($"{executor.GetTypeName(fieldType, false, false)} {metadata.GetStringFromIndex(fieldDef.nameIndex)}");
            if (metadata.GetFieldDefaultValueFromIndex(fieldIndex, out var fieldDefaultValue) && fieldDefaultValue.dataIndex != -1)
            {
                if (executor.TryGetDefaultValue(fieldDefaultValue.typeIndex, fieldDefaultValue.dataIndex, out var value))
                {
                    sb.Append(" = ");
                    if (value is string str)
                    {
                        sb.Append($"\"{str.ToEscapedString()}\"");
                    }
                    else if (value is char c)
                    {
                        var v = (int)c;
                        sb.Append($"'\\x{v:x}'");
                    }
                    else if (value != null)
                    {
                        sb.Append($"{value}");
                    }
                    else
                    {
                        sb.Append("null");
                    }
                }
                else
                {
                    sb.Append($" /*Metadata offset 0x{value:X}*/");
                }
            }
            return sb.ToString();
        }

        /// <summary>e.g. "public int Count { get; set; }".</summary>
        public string PropertyDeclaration(int propertyIndex, int typeDefIndex)
        {
            var typeDef = metadata.typeDefs[typeDefIndex];
            var propertyDef = metadata.propertyDefs[propertyIndex];
            var sb = new StringBuilder();
            if (propertyDef.get >= 0)
            {
                var methodDef = metadata.methodDefs[typeDef.methodStart + propertyDef.get];
                sb.Append(GetModifiers(methodDef));
                var propertyType = il2Cpp.types[methodDef.returnType];
                sb.Append($"{executor.GetTypeName(propertyType, false, false)} {metadata.GetStringFromIndex(propertyDef.nameIndex)} {{ ");
            }
            else if (propertyDef.set >= 0)
            {
                var methodDef = metadata.methodDefs[typeDef.methodStart + propertyDef.set];
                sb.Append(GetModifiers(methodDef));
                var parameterDef = metadata.parameterDefs[methodDef.parameterStart];
                var propertyType = il2Cpp.types[parameterDef.typeIndex];
                sb.Append($"{executor.GetTypeName(propertyType, false, false)} {metadata.GetStringFromIndex(propertyDef.nameIndex)} {{ ");
            }
            if (propertyDef.get >= 0)
                sb.Append("get; ");
            if (propertyDef.set >= 0)
                sb.Append("set; ");
            sb.Append('}');
            return sb.ToString();
        }

        /// <summary>
        /// e.g. "public int Add(int x, int y)" (no ";" or body). Keeps an upstream quirk byte for byte: a parameter whose
        /// default value is null writes "null" right after "(" and leaves " = " empty.
        /// </summary>
        public string MethodSignature(int methodIndex)
        {
            var methodDef = metadata.methodDefs[methodIndex];
            var sb = new StringBuilder();
            sb.Append(GetModifiers(methodDef));
            var methodReturnType = il2Cpp.types[methodDef.returnType];
            var methodName = metadata.GetStringFromIndex(methodDef.nameIndex);
            if (methodDef.genericContainerIndex >= 0)
            {
                var genericContainer = metadata.genericContainers[methodDef.genericContainerIndex];
                methodName += executor.GetGenericContainerParams(genericContainer);
            }
            if (methodReturnType.byref == 1)
            {
                sb.Append("ref ");
            }
            sb.Append($"{executor.GetTypeName(methodReturnType, false, false)} {methodName}(");
            var parameterStrs = new List<string>();
            for (var j = 0; j < methodDef.parameterCount; ++j)
            {
                var parameterStr = "";
                var parameterDef = metadata.parameterDefs[methodDef.parameterStart + j];
                var parameterName = metadata.GetStringFromIndex(parameterDef.nameIndex);
                var parameterType = il2Cpp.types[parameterDef.typeIndex];
                var parameterTypeName = executor.GetTypeName(parameterType, false, false);
                if (parameterType.byref == 1)
                {
                    if ((parameterType.attrs & PARAM_ATTRIBUTE_OUT) != 0 && (parameterType.attrs & PARAM_ATTRIBUTE_IN) == 0)
                    {
                        parameterStr += "out ";
                    }
                    else if ((parameterType.attrs & PARAM_ATTRIBUTE_OUT) == 0 && (parameterType.attrs & PARAM_ATTRIBUTE_IN) != 0)
                    {
                        parameterStr += "in ";
                    }
                    else
                    {
                        parameterStr += "ref ";
                    }
                }
                else
                {
                    if ((parameterType.attrs & PARAM_ATTRIBUTE_IN) != 0)
                    {
                        parameterStr += "[In] ";
                    }
                    if ((parameterType.attrs & PARAM_ATTRIBUTE_OUT) != 0)
                    {
                        parameterStr += "[Out] ";
                    }
                }
                parameterStr += $"{parameterTypeName} {parameterName}";
                if (metadata.GetParameterDefaultValueFromIndex(methodDef.parameterStart + j, out var parameterDefault) && parameterDefault.dataIndex != -1)
                {
                    if (executor.TryGetDefaultValue(parameterDefault.typeIndex, parameterDefault.dataIndex, out var value))
                    {
                        parameterStr += " = ";
                        if (value is string str)
                        {
                            parameterStr += $"\"{str.ToEscapedString()}\"";
                        }
                        else if (value is char c)
                        {
                            var v = (int)c;
                            parameterStr += $"'\\x{v:x}'";
                        }
                        else if (value != null)
                        {
                            parameterStr += $"{value}";
                        }
                        else
                        {
                            sb.Append("null"); // upstream quirk, see summary
                        }
                    }
                    else
                    {
                        parameterStr += $" /*Metadata offset 0x{value:X}*/";
                    }
                }
                parameterStrs.Add(parameterStr);
            }
            sb.Append(string.Join(", ", parameterStrs));
            sb.Append(')');
            return sb.ToString();
        }

        /// <summary>Name printed for a generic instance in dump.cs ("|-Box&lt;int&gt;.Get" without "|-").</summary>
        public string GenericInstanceName(Il2CppMethodSpec methodSpec)
        {
            (var methodSpecTypeName, var methodSpecMethodName) = executor.GetMethodSpecName(methodSpec);
            return $"{methodSpecTypeName}.{methodSpecMethodName}";
        }

        /// <summary>Attribute lines as dump.cs prints them (without padding and newline).</summary>
        public IReadOnlyList<string> Attributes(Il2CppImageDefinition imageDef, int customAttributeIndex, uint token)
        {
            var text = GetCustomAttribute(imageDef, customAttributeIndex, token);
            return text.Length == 0 ? [] : text.TrimEnd('\n').Split('\n');
        }

        public string GetCustomAttribute(Il2CppImageDefinition imageDef, int customAttributeIndex, uint token, string padding = "")
        {
            if (il2Cpp.Version < 21)
                return string.Empty;
            var attributeIndex = metadata.GetCustomAttributeIndex(imageDef, customAttributeIndex, token);
            if (attributeIndex >= 0)
            {
                if (il2Cpp.Version < 29)
                {
                    var methodPointer = executor.customAttributeGenerators[attributeIndex];
                    var fixedMethodPointer = il2Cpp.GetRVA(methodPointer);
                    var attributeTypeRange = metadata.attributeTypeRanges[attributeIndex];
                    var sb = new StringBuilder();
                    for (var i = 0; i < attributeTypeRange.count; i++)
                    {
                        var typeIndex = metadata.attributeTypes[attributeTypeRange.start + i];
                        sb.AppendFormat("{0}[{1}] // RVA: 0x{2:X} Offset: 0x{3:X} VA: 0x{4:X}\n",
                            padding,
                            executor.GetTypeName(il2Cpp.types[typeIndex], false, false),
                            fixedMethodPointer,
                            il2Cpp.MapVATR(methodPointer),
                            methodPointer);
                    }
                    return sb.ToString();
                }
                else
                {
                    var startRange = metadata.attributeDataRanges[attributeIndex];
                    var endRange = metadata.attributeDataRanges[attributeIndex + 1];
                    metadata.Position = metadata.header.attributeDataOffset + startRange.startOffset;
                    var buff = metadata.ReadBytes((int)(endRange.startOffset - startRange.startOffset));
                    var reader = new CustomAttributeDataReader(executor, buff);
                    if (reader.Count == 0)
                    {
                        return string.Empty;
                    }
                    var sb = new StringBuilder();
                    for (var i = 0; i < reader.Count; i++)
                    {
                        sb.Append(padding);
                        sb.Append(reader.GetStringCustomAttributeData());
                        sb.Append('\n');
                    }
                    return sb.ToString();
                }
            }
            else
            {
                return string.Empty;
            }
        }

        public string GetModifiers(Il2CppMethodDefinition methodDef)
        {
            if (methodModifiers.TryGetValue(methodDef, out string str))
                return str;
            var access = methodDef.flags & METHOD_ATTRIBUTE_MEMBER_ACCESS_MASK;
            switch (access)
            {
                case METHOD_ATTRIBUTE_PRIVATE:
                    str += "private ";
                    break;
                case METHOD_ATTRIBUTE_PUBLIC:
                    str += "public ";
                    break;
                case METHOD_ATTRIBUTE_FAMILY:
                    str += "protected ";
                    break;
                case METHOD_ATTRIBUTE_ASSEM:
                case METHOD_ATTRIBUTE_FAM_AND_ASSEM:
                    str += "internal ";
                    break;
                case METHOD_ATTRIBUTE_FAM_OR_ASSEM:
                    str += "protected internal ";
                    break;
            }
            if ((methodDef.flags & METHOD_ATTRIBUTE_STATIC) != 0)
                str += "static ";
            if ((methodDef.flags & METHOD_ATTRIBUTE_ABSTRACT) != 0)
            {
                str += "abstract ";
                if ((methodDef.flags & METHOD_ATTRIBUTE_VTABLE_LAYOUT_MASK) == METHOD_ATTRIBUTE_REUSE_SLOT)
                    str += "override ";
            }
            else if ((methodDef.flags & METHOD_ATTRIBUTE_FINAL) != 0)
            {
                if ((methodDef.flags & METHOD_ATTRIBUTE_VTABLE_LAYOUT_MASK) == METHOD_ATTRIBUTE_REUSE_SLOT)
                    str += "sealed override ";
            }
            else if ((methodDef.flags & METHOD_ATTRIBUTE_VIRTUAL) != 0)
            {
                if ((methodDef.flags & METHOD_ATTRIBUTE_VTABLE_LAYOUT_MASK) == METHOD_ATTRIBUTE_NEW_SLOT)
                    str += "virtual ";
                else
                    str += "override ";
            }
            if ((methodDef.flags & METHOD_ATTRIBUTE_PINVOKE_IMPL) != 0)
                str += "extern ";
            methodModifiers.Add(methodDef, str);
            return str;
        }
    }
}
