using System.IO;

namespace Il2CppDumper.Mods
{
    /// <summary>Where game file edits keep their list, state and backups: &lt;game folder&gt;\Il2CppDumper_mods.</summary>
    public sealed record ModPaths(string GameRoot)
    {
        public const string FolderName = "Il2CppDumper_mods";

        public string Root => Path.Combine(GameRoot, FolderName);
        public string Patches => Path.Combine(Root, "patches.json");
        public string State => Path.Combine(Root, "state.json");
        public string BackupDir => Path.Combine(Root, "backup");
        public string BackupBinary => Path.Combine(BackupDir, "GameAssembly.dll");
        public string BackupMetadata => Path.Combine(BackupDir, "global-metadata.dat");
        public string BackupInfo => Path.Combine(BackupDir, "backup.json");
    }
}
