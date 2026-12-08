using System.IO;

namespace Il2CppDumper.Game
{
    /// <summary>A running game holds GameAssembly.dll and its metadata open: neither can be opened exclusively.</summary>
    public static class GameRunning
    {
        public static bool IsRunning(GameLocation game)
        {
            foreach (var path in new[] { game.BinaryPath, game.MetadataPath })
            {
                try
                {
                    using var _ = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                }
                catch (IOException)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
