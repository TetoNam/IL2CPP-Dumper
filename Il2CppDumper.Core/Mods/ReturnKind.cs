namespace Il2CppDumper.Mods
{
    public enum ReturnKind { Void, Bool, Int32, Int64, Single, Double, Reference, Unsupported }

    /// <summary>How a method returns its value on x64 (eax / rax / xmm0), for "always return" edits.</summary>
    public static class ReturnKinds
    {
        public static ReturnKind Of(LoadedGame game, int methodIndex)
        {
            var methodDef = game.Metadata.methodDefs[methodIndex];
            return Of(game, game.Il2Cpp.types[methodDef.returnType], 0);
        }

        private static ReturnKind Of(LoadedGame game, Il2CppType type, int depth)
        {
            if (type.byref == 1 || depth > 4)
            {
                return ReturnKind.Unsupported;
            }
            switch (type.type)
            {
                case Il2CppTypeEnum.IL2CPP_TYPE_VOID:
                    return ReturnKind.Void;
                case Il2CppTypeEnum.IL2CPP_TYPE_BOOLEAN:
                    return ReturnKind.Bool;
                case Il2CppTypeEnum.IL2CPP_TYPE_CHAR:
                case Il2CppTypeEnum.IL2CPP_TYPE_I1:
                case Il2CppTypeEnum.IL2CPP_TYPE_U1:
                case Il2CppTypeEnum.IL2CPP_TYPE_I2:
                case Il2CppTypeEnum.IL2CPP_TYPE_U2:
                case Il2CppTypeEnum.IL2CPP_TYPE_I4:
                case Il2CppTypeEnum.IL2CPP_TYPE_U4:
                    return ReturnKind.Int32;
                case Il2CppTypeEnum.IL2CPP_TYPE_I8:
                case Il2CppTypeEnum.IL2CPP_TYPE_U8:
                case Il2CppTypeEnum.IL2CPP_TYPE_I:
                case Il2CppTypeEnum.IL2CPP_TYPE_U:
                    return ReturnKind.Int64;
                case Il2CppTypeEnum.IL2CPP_TYPE_R4:
                    return ReturnKind.Single;
                case Il2CppTypeEnum.IL2CPP_TYPE_R8:
                    return ReturnKind.Double;
                case Il2CppTypeEnum.IL2CPP_TYPE_STRING:
                case Il2CppTypeEnum.IL2CPP_TYPE_CLASS:
                case Il2CppTypeEnum.IL2CPP_TYPE_OBJECT:
                case Il2CppTypeEnum.IL2CPP_TYPE_SZARRAY:
                case Il2CppTypeEnum.IL2CPP_TYPE_ARRAY:
                    return ReturnKind.Reference;
                case Il2CppTypeEnum.IL2CPP_TYPE_VALUETYPE:
                {
                    var typeDef = game.Executor.GetTypeDefinitionFromIl2CppType(type);
                    return typeDef.IsEnum && typeDef.elementTypeIndex >= 0
                        ? Of(game, game.Il2Cpp.types[typeDef.elementTypeIndex], depth + 1)
                        : ReturnKind.Unsupported; // structs come back through a hidden pointer
                }
                case Il2CppTypeEnum.IL2CPP_TYPE_GENERICINST:
                {
                    var genericClass = game.Il2Cpp.MapVATR<Il2CppGenericClass>(type.data.generic_class);
                    var typeDef = game.Executor.GetGenericClassTypeDefinition(genericClass);
                    return typeDef.IsValueType ? ReturnKind.Unsupported : ReturnKind.Reference;
                }
                default:
                    return ReturnKind.Unsupported; // generic parameters, pointers, typed references
            }
        }
    }
}
