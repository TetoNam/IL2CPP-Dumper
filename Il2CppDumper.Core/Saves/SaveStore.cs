using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Il2CppDumper.Game;

namespace Il2CppDumper.Saves
{
    public sealed record SaveBackup(string Path, DateTime Time);

    /// <param name="NewHash">The file's SHA-256 after writing (the expected hash for the next save).</param>
    public sealed record SaveResult(bool Written, string Error, string NewHash);

    /// <summary>
    /// Writes save files safely: refuses while the game runs or when the file changed since it was opened, backs the
    /// current file up to &lt;game&gt;\Il2CppDumper_mods\saves, writes a temporary file, checks that it decodes to exactly the
    /// intended MessagePack, then replaces the original. Nothing is created in the game's SaveData folder.
    /// </summary>
    public static class SaveStore
    {
        public const string GameIsRunning = "게임이 실행 중입니다. 게임을 종료한 뒤 저장하세요.";
        public const string ChangedSinceOpen = "세이브 파일이 열린 뒤에 바뀌었습니다. 다시 열어 주세요.";
        private const string TmpSuffix = ".il2cppdumper-tmp";
        private const string StampFormat = "yyyyMMdd-HHmmss";

        /// <summary>Test seam: is the game running?</summary>
        internal static Func<GameLocation, bool> Running { get; set; } = GameRunning.IsRunning;

        /// <summary>Test seam: called with the target path right before it is replaced.</summary>
        internal static Action<string> BeforeReplace { get; set; }

        public static string BackupDir(GameLocation game) => Path.Combine(game.Root, "Il2CppDumper_mods", "saves");

        public static string Hash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

        public static SaveResult Save(GameLocation game, SaveFileSpec spec, string expectedHash, byte[] msgPack)
        {
            var target = spec.PathIn(game);
            if (Running(game))
            {
                return new SaveResult(false, GameIsRunning, null);
            }
            try
            {
                if (!File.Exists(target) || Hash(target) != expectedHash)
                {
                    return new SaveResult(false, ChangedSinceOpen, null);
                }
                return Write(game, spec, target, SaveCodec.Encode(msgPack, spec.Key), msgPack);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e);
                return Failed(e);
            }
        }

        /// <summary>Newest first.</summary>
        public static IReadOnlyList<SaveBackup> Backups(GameLocation game, string fileName)
        {
            var dir = BackupDir(game);
            if (!Directory.Exists(dir))
            {
                return [];
            }
            var list = new List<SaveBackup>();
            foreach (var path in Directory.GetFiles(dir, fileName + ".*"))
            {
                var stamp = Path.GetFileName(path)[(fileName.Length + 1)..];
                var main = stamp.Length >= StampFormat.Length ? stamp[..StampFormat.Length] : stamp;
                if (DateTime.TryParseExact(main, StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
                    && (stamp.Length == StampFormat.Length || stamp[StampFormat.Length] == '-'))
                {
                    list.Add(new SaveBackup(path, time));
                }
            }
            return list.OrderByDescending(b => b.Time).ThenByDescending(b => b.Path, StringComparer.Ordinal).ToList();
        }

        /// <summary>Puts a backup back (the current file is backed up first).</summary>
        public static SaveResult Restore(GameLocation game, SaveFileSpec spec, SaveBackup backup)
        {
            var target = spec.PathIn(game);
            if (Running(game))
            {
                return new SaveResult(false, GameIsRunning, null);
            }
            try
            {
                var bytes = File.ReadAllBytes(backup.Path);
                var msgPack = SaveCodec.Decode(bytes, spec.Key).MsgPack; // only restore what reads as a save
                return Write(game, spec, target, bytes, msgPack);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e);
                return Failed(e);
            }
        }

        private static SaveResult Write(GameLocation game, SaveFileSpec spec, string target, byte[] file, byte[] msgPack)
        {
            if (File.Exists(target))
            {
                MakeBackup(game, spec.FileName, target);
            }
            var tmp = target + TmpSuffix;
            try
            {
                File.WriteAllBytes(tmp, file);
                if (!SaveCodec.Decode(File.ReadAllBytes(tmp), spec.Key).MsgPack.AsSpan().SequenceEqual(msgPack))
                {
                    throw new IOException("verification failed");
                }
                BeforeReplace?.Invoke(target);
                if (File.Exists(target))
                {
                    File.Replace(tmp, target, null);
                }
                else
                {
                    File.Move(tmp, target);
                }
            }
            finally
            {
                if (File.Exists(tmp))
                {
                    File.Delete(tmp);
                }
            }
            return new SaveResult(true, null, Hash(target));
        }

        private static void MakeBackup(GameLocation game, string fileName, string source)
        {
            var dir = BackupDir(game);
            Directory.CreateDirectory(dir);
            var stamp = DateTime.Now.ToString(StampFormat, CultureInfo.InvariantCulture);
            var path = Path.Combine(dir, $"{fileName}.{stamp}");
            for (var n = 2; File.Exists(path); n++)
            {
                path = Path.Combine(dir, $"{fileName}.{stamp}-{n}");
            }
            File.Copy(source, path);
            if (Hash(path) != Hash(source))
            {
                File.Delete(path);
                throw new IOException("backup copy does not match the save file");
            }
        }

        private static SaveResult Failed(Exception e) => new(false, $"저장하지 못했습니다: {e.Message}. 세이브 파일은 그대로입니다.", null);
    }
}
