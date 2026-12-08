using System.Text.Json;
using System.Text.Json.Nodes;

namespace Il2CppDumper.App;

/// <summary>Dump options chosen in the GUI's settings window.</summary>
public sealed class SettingsStore(AppPaths paths)
{
    /// <summary>Same values as the CLI's shipped config.json (all outputs on).</summary>
    public static Config Defaults() => new()
    {
        DumpProperty = true,
        DumpAttribute = true,
        GenerateStruct = true,
        GenerateDummyDll = true,
        RequireAnyKey = false,
    };

    public Config Load()
    {
        try
        {
            if (File.Exists(paths.Settings))
            {
                var c = JsonSerializer.Deserialize<Config>(File.ReadAllText(paths.Settings));
                if (c != null)
                {
                    c.RequireAnyKey = false;
                    return c;
                }
            }
        }
        catch (JsonException)
        {
            // A broken file falls back to the defaults; the next Save rewrites it.
        }
        return Defaults();
    }

    public void Save(Config c)
    {
        Directory.CreateDirectory(paths.Root);
        var node = JsonSerializer.SerializeToNode(c)!.AsObject();
        node.Remove(nameof(Config.RequireAnyKey)); // a key wait has no meaning in the GUI
        File.WriteAllText(paths.Settings, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }
}
