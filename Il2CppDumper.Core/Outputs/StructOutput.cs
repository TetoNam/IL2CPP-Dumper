namespace Il2CppDumper
{
    /// <summary>Result of <see cref="StructGenerator.Build"/>: script.json data and il2cpp.h text (null when the version has no header).</summary>
    public sealed record StructOutput(ScriptJson Script, string Header)
    {
        /// <summary>Metadata string literal index of each <c>Script.ScriptString</c> entry, in the same order (not part of script.json).</summary>
        public System.Collections.Generic.IReadOnlyList<int> StringLiteralIndexes { get; init; } = [];
    }
}
