using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Il2CppDumper.Game
{
    public enum LocateError { None, PathNotFound, NoBinary, NoMetadata, MonoGame }

    /// <summary>Result of <see cref="GameLocator.Locate"/>. Paths are null when not found.</summary>
    public sealed record GameLocation(string Root, string BinaryPath, string MetadataPath, string Name, string UnityVersion, LocateError Error)
    {
        /// <summary>Folder name of the chosen *_Data directory (used in messages), or null.</summary>
        public string DataFolderName { get; init; }

        /// <summary>What went wrong and what to do, in Korean; null when <see cref="Error"/> is None.</summary>
        public string Message => Error switch
        {
            LocateError.None => null,
            LocateError.PathNotFound => $"선택한 경로를 찾을 수 없습니다: {Root}",
            LocateError.NoBinary => "GameAssembly.dll을 찾지 못했습니다. 게임 폴더(게임 .exe가 있는 폴더)를 선택하세요.",
            LocateError.NoMetadata => "global-metadata.dat을 찾지 못했습니다. 이 게임은 메타데이터가 암호화되었거나 IL2CPP 게임이 아닐 수 있습니다. 파일을 직접 선택할 수도 있습니다.",
            LocateError.MonoGame => $"IL2CPP 게임이 아니라 Mono 게임이라 이 도구가 필요 없습니다. dnSpy 등으로 {DataFolderName}\\Managed\\Assembly-CSharp.dll을 바로 열 수 있습니다.",
            _ => throw new ArgumentOutOfRangeException(nameof(Error)),
        };
    }

    /// <summary>Finds GameAssembly.dll and global-metadata.dat from a game folder, its .exe, or any path inside its *_Data folder.</summary>
    public static class GameLocator
    {
        private const string DataSuffix = "_Data";

        public static GameLocation Locate(string path)
        {
            var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!File.Exists(full) && !Directory.Exists(full))
            {
                return new GameLocation(full, null, null, Path.GetFileName(full), null, LocateError.PathNotFound);
            }
            var root = FindRoot(File.Exists(full) ? Path.GetDirectoryName(full)! : full);
            var data = PickDataFolder(root);
            var binary = Path.Combine(root, "GameAssembly.dll");
            var name = ReadProductName(data) ?? Path.GetFileName(root);
            var unity = ReadUnityVersion(root);
            var dataName = data == null ? null : Path.GetFileName(data);

            if (!File.Exists(binary))
            {
                var mono = data != null && File.Exists(Path.Combine(data, "Managed", "Assembly-CSharp.dll"));
                return new GameLocation(root, null, null, name, unity, mono ? LocateError.MonoGame : LocateError.NoBinary) { DataFolderName = dataName };
            }
            var metadata = data == null ? null : Path.Combine(data, "il2cpp_data", "Metadata", "global-metadata.dat");
            if (metadata == null || !File.Exists(metadata))
            {
                return new GameLocation(root, binary, null, name, unity, LocateError.NoMetadata) { DataFolderName = dataName };
            }
            return new GameLocation(root, binary, metadata, name, unity, LocateError.None) { DataFolderName = dataName };
        }

        /// <summary>
        /// The nearest folder (going up from <paramref name="start"/>) that holds GameAssembly.dll, or the parent of a *_Data
        /// folder that pairs with a game .exe; otherwise the start folder. Unrelated "*_Data" folders higher up are ignored.
        /// </summary>
        private static string FindRoot(string start)
        {
            for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
            {
                if (File.Exists(Path.Combine(d.FullName, "GameAssembly.dll")))
                {
                    return d.FullName;
                }
                // "il2cpp_data" also ends with "_data" but lives inside the game's *_Data folder.
                if (d.Parent != null && d.Name.EndsWith(DataSuffix, StringComparison.OrdinalIgnoreCase)
                    && !d.Name.Equals("il2cpp_data", StringComparison.OrdinalIgnoreCase)
                    && File.Exists(Path.Combine(d.Parent.FullName, d.Name[..^DataSuffix.Length] + ".exe")))
                {
                    return d.Parent.FullName;
                }
            }
            return start;
        }

        /// <summary>The *_Data folder that pairs with a game .exe in the root; otherwise the only one, or the first that has metadata.</summary>
        private static string PickDataFolder(string root)
        {
            var dataDirs = Directory.GetDirectories(root, "*" + DataSuffix).Order(StringComparer.OrdinalIgnoreCase).ToArray();
            if (dataDirs.Length == 0)
            {
                return null;
            }
            foreach (var exe in Directory.GetFiles(root, "*.exe").Order(StringComparer.OrdinalIgnoreCase))
            {
                var match = Path.Combine(root, Path.GetFileNameWithoutExtension(exe) + DataSuffix);
                if (dataDirs.Contains(match, StringComparer.OrdinalIgnoreCase))
                {
                    return match;
                }
            }
            return dataDirs.FirstOrDefault(d => File.Exists(Path.Combine(d, "il2cpp_data", "Metadata", "global-metadata.dat"))) ?? dataDirs[0];
        }

        /// <summary>Second line of *_Data\app.info (company, then product).</summary>
        private static string ReadProductName(string data)
        {
            var info = data == null ? null : Path.Combine(data, "app.info");
            if (info == null || !File.Exists(info))
            {
                return null;
            }
            var lines = File.ReadAllLines(info);
            return lines.Length >= 2 && !string.IsNullOrWhiteSpace(lines[1]) ? lines[1].Trim() : null;
        }

        /// <summary>UnityPlayer.dll product version up to the first space (e.g. "2022.3.21f1").</summary>
        private static string ReadUnityVersion(string root)
        {
            var player = Path.Combine(root, "UnityPlayer.dll");
            if (!File.Exists(player))
            {
                return null;
            }
            var v = FileVersionInfo.GetVersionInfo(player).ProductVersion;
            return string.IsNullOrWhiteSpace(v) ? null : v.Split(' ')[0];
        }
    }
}
