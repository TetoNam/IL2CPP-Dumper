using System.Text.Json;
using Il2CppDumper.Tests.V108;

namespace Il2CppDumper.Tests.Samples;

/// <summary>PDB function symbols of the fixture build (ground truth that does not come from the dumper).</summary>
public static class FixturePdb
{
    private static readonly Lazy<IReadOnlyDictionary<string, ulong>> nameToRva = new(() =>
    {
        var s = TestFiles.FixtureOrSkip();
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(s.Dir, "sample.json")));
        var raw = PdbSymbols.LoadRvas(json.RootElement.GetProperty("pdb").GetString()!, s.Binary);
        // dbghelp's NameLen counts the terminating NUL; strip it so names compare exactly.
        var clean = new Dictionary<string, ulong>();
        foreach (var (name, rva) in raw)
        {
            clean.TryAdd(name.TrimEnd('\0'), rva);
        }
        return clean;
    });

    private static readonly Lazy<ILookup<ulong, string>> rvaToNames = new(() => NameToRva.ToLookup(kv => kv.Value, kv => kv.Key));

    public static IReadOnlyDictionary<string, ulong> NameToRva => nameToRva.Value;

    /// <summary>All symbol names at an RVA (identical-code folding puts several functions at one address).</summary>
    public static ILookup<ulong, string> RvaToNames => rvaToNames.Value;
}
