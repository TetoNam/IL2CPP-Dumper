using System.IO;

namespace Il2CppDumper.Game
{
    /// <summary>Where dump results go when the user does not pick a folder: next to the game binary, never in the program folder.</summary>
    public static class OutputLocation
    {
        public const string FolderName = "Il2CppDumper_output";

        /// <returns>Absolute path ending with a directory separator (output writers concatenate file names).</returns>
        public static string DefaultFor(string binaryPath)
            => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(binaryPath))!, FolderName)) + Path.DirectorySeparatorChar;
    }
}
