using Il2CppDumper.Browse;
using Il2CppDumper.Code;
using Il2CppDumper.Game;

namespace Il2CppDumper.App;

/// <summary>An opened game: browse model, search, code view, and cross-references being built in the background.</summary>
public sealed record GameSession(GameLocation Location, GameModel Model, SearchIndex Search, CodeReader Code, SymbolMap Symbols,
    MethodLookup Methods, Task<XrefIndex> Xrefs)
{
    /// <summary>The settings the game was opened with; edits re-read the game the same way.</summary>
    public Config? Config { get; init; }

    /// <summary>The first 4 KB of GameAssembly.dll as analysed when the game was opened (the live editor checks the
    /// running game against it).</summary>
    public byte[]? BinaryHeader { get; init; }
}
