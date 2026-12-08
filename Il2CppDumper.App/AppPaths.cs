namespace Il2CppDumper.App;

/// <summary>Where the GUI keeps its own files (separate from the CLI's config.json).</summary>
public sealed record AppPaths(string Root)
{
    public static AppPaths Default { get; } =
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Il2CppDumper"));

    public string Settings => Path.Combine(Root, "settings.json");

    public string Recent => Path.Combine(Root, "recent.json");
}
