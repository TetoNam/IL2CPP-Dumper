using System.Globalization;

namespace Il2CppDumper.Tests.Browse;

/// <summary>What dump.cs says about one type block ("... // TypeDefIndex: N" up to the closing "}").</summary>
public sealed class DumpCsType
{
    public required string Header { get; init; }
    public List<string> Fields { get; } = [];                       // "decl; // 0xOFF" for fields that print an offset
    public List<(ulong Rva, string Signature)> Methods { get; } = []; // methods whose RVA line has an address
}

/// <summary>Minimal dump.cs reader for comparing the browse model against the real output.</summary>
public static class DumpCsIndex
{
    private const string IndexMarker = " // TypeDefIndex: ";

    public static Dictionary<int, DumpCsType> Parse(string dumpCs)
    {
        var result = new Dictionary<int, DumpCsType>();
        var lines = dumpCs.Split('\n');
        DumpCsType? current = null;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var marker = line.IndexOf(IndexMarker, StringComparison.Ordinal);
            if (current == null && marker >= 0 && !line.StartsWith('\t'))
            {
                var index = int.Parse(line[(marker + IndexMarker.Length)..], CultureInfo.InvariantCulture);
                current = new DumpCsType { Header = line[..marker] };
                result.Add(index, current);
                continue;
            }
            if (current == null)
            {
                continue;
            }
            if (line == "}" || line == "{}") // empty types print "{}" on one line
            {
                current = null;
            }
            else if (line.StartsWith("\t// RVA: 0x", StringComparison.Ordinal))
            {
                var hex = line["\t// RVA: 0x".Length..].Split(' ')[0];
                var sig = lines[i + 1].TrimStart('\t');
                sig = sig.EndsWith(" { }", StringComparison.Ordinal) ? sig[..^4] : sig.TrimEnd(';');
                current.Methods.Add((ulong.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture), sig));
            }
            else if (line.StartsWith('\t') && !line.StartsWith("\t//", StringComparison.Ordinal) && line.Contains("; // 0x", StringComparison.Ordinal))
            {
                current.Fields.Add(line[1..]);
            }
        }
        return result;
    }
}
