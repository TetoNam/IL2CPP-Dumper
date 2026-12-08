using System.Collections.Generic;

namespace Il2CppDumper.Browse
{
    /// <summary>
    /// Everything the browser shows, built from the engine (not by re-reading output files). Identifiers are metadata
    /// indexes (TypeDefIndex, field/property/method index, method spec index) so later phases can point at members.
    /// </summary>
    /// <param name="Types">Index = TypeDefIndex.</param>
    public sealed record GameModel(IReadOnlyList<ImageNode> Images, IReadOnlyList<TypeNode> Types,
        IReadOnlyList<StringLiteralNode> Strings, StructOutput Symbols, LoadedGame Game);

    public sealed record ImageNode(int Index, string Name, IReadOnlyList<NamespaceNode> Namespaces);

    /// <param name="Name">"" is the global namespace (the UI shows "(전역)").</param>
    /// <param name="TopLevelTypes">TypeDefIndexes of non-nested types, sorted by name.</param>
    public sealed record NamespaceNode(string Name, IReadOnlyList<int> TopLevelTypes);

    public enum TypeKind { Class, Struct, Enum, Interface }

    /// <param name="Name">As dump.cs names it without namespace: nested types include the declaring type ("Outer.Inner").</param>
    /// <param name="Header">The dump.cs declaration line without the TypeDefIndex comment.</param>
    public sealed record TypeNode(int TypeDefIndex, int ImageIndex, string Namespace, string Name, TypeKind Kind, string Header,
        IReadOnlyList<string> Attributes, int? DeclaringTypeDefIndex, IReadOnlyList<int> NestedTypes,
        IReadOnlyList<FieldNode> Fields, IReadOnlyList<PropertyNode> Properties, IReadOnlyList<MethodNode> Methods);

    /// <param name="Offset">Null for const fields (dump.cs prints none).</param>
    public sealed record FieldNode(int FieldIndex, string Name, string Declaration, bool IsStatic, bool IsConst, int? Offset, IReadOnlyList<string> Attributes);

    public sealed record PropertyNode(int PropertyIndex, string Name, string Declaration, IReadOnlyList<string> Attributes);

    /// <param name="Rva">Null when dump.cs prints "RVA: -1" (abstract, or no code).</param>
    public sealed record MethodNode(int MethodIndex, string Name, string Signature, ulong? Rva, ulong? Va, ulong? FileOffset, int? Slot,
        IReadOnlyList<GenericInstanceNode> GenericInstances, IReadOnlyList<string> Attributes);

    /// <param name="Rva">Null when the instance has no code pointer (dump.cs "RVA: -1").</param>
    public sealed record GenericInstanceNode(int MethodSpecIndex, string Name, ulong? Rva);

    /// <param name="Index">Position in script.json ScriptString (one entry per metadata usage slot).</param>
    /// <param name="LiteralIndex">Index in the metadata stringLiterals table (what game file edits address).</param>
    public sealed record StringLiteralNode(int Index, string Value, ulong UsageRva, int LiteralIndex);
}
