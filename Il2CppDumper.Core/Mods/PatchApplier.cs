using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Il2CppDumper.Browse;
using Il2CppDumper.Code;
using Il2CppDumper.Game;

namespace Il2CppDumper.Mods
{
    public interface IModPrompts
    {
        /// <summary>The game files changed since the backup (an update): make the current files the new originals?</summary>
        bool ConfirmRebackup(string message);
    }

    public sealed record SkippedEdit(string What, string Reason);

    public sealed record ApplyReport(bool Written, int Applied, IReadOnlyList<SkippedEdit> Skipped, string Error);

    /// <summary>None: never applied. Original: both game files equal the backup. Applied: each file is either the backup or
    /// this tool's result. Changed: a file is neither (the game was updated). Corrupt: the backup is unreadable or no longer
    /// matches its record. BackupMissing: there is no backup record but there are traces of earlier edits, so the current
    /// files cannot be trusted as originals.</summary>
    public enum BackupState { None, Original, Applied, Changed, Corrupt, BackupMissing }

    /// <summary>
    /// Writes edits into the game folder. The originals are backed up on the first apply; every apply rebuilds both files
    /// from that backup (never on top of earlier edits), writes through temporary files, verifies them, and restores the
    /// previous files if anything fails. A file this tool wrote never becomes a backup. Saves are never touched.
    /// </summary>
    public static class PatchApplier
    {
        public const string Running = "게임이 실행 중입니다. 게임을 종료한 뒤 다시 시도하세요.";
        public const string Corrupt = "백업이 손상되었습니다. 게임 파일 무결성 검사 등으로 원본을 복구한 뒤 백업을 새로 만드세요.";
        public const string Cancelled = "적용을 취소했습니다.";
        public const string NoBackup = "백업이 없습니다. 아직 게임에 적용한 적이 없습니다.";
        public const string BackupMissing = "백업 기록이 없어 지금 게임 파일이 원본인지 알 수 없습니다. 원본을 덮어쓰지 않도록 멈췄습니다. 스팀 등의 '파일 무결성 검사'로 원본을 복구한 뒤 Il2CppDumper_mods 폴더를 지우고 다시 시도하세요.";
        public const string RevertChanged = "게임 파일이 백업 이후 바뀌었습니다(업데이트로 보임). 되돌리면 업데이트가 사라지므로 되돌리지 않았습니다. 다시 적용하면 새 파일을 원본으로 백업합니다.";
        public const string RebackupQuestion = "게임 파일이 바뀌었습니다(업데이트로 보임). 지금 파일을 새 원본으로 백업할까요?";
        public const string SkipOriginalText = "원문이 다릅니다";
        public const string SkipNotV108 = "메타데이터 버전이 v108이 아닙니다";
        public const string SkipNotPe = "PE 형식이 아닙니다";
        public const string SkipCodeUnreadable = "코드를 읽지 못했습니다";
        private const string TmpSuffix = ".il2cppdumper-tmp";

        /// <summary>Differing bytes up to which a same-size file still looks like an in-place code edit rather than an update.</summary>
        private const int EditLikeBytes = 4096;

        private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        /// <summary>Test seam: called with the target path right before each file is replaced.</summary>
        internal static Action<string> BeforeReplace { get; set; }

        private sealed record BackupInfo(string BinarySha256, string MetadataSha256, DateTime CreatedUtc);

        private sealed record FileHashes(string Binary, string Metadata);

        /// <summary>Current: the files the last apply wrote. Pending: the files an apply is about to write (recorded before
        /// the first replace, cleared after), so files left by an interrupted apply are still recognised as ours.</summary>
        private sealed record ApplyState(FileHashes Current, FileHashes Pending, DateTime AppliedUtc, int Applied, int Skipped);

        private enum FileClass { Original, Ours, Updated }

        private sealed record GameFile(byte[] Bytes, string Hash, FileClass Class);

        private sealed record Inspection(BackupState State, BackupInfo Info, ApplyState Applied, GameFile Binary, GameFile Metadata);

        public static BackupState Check(GameLocation game) => Inspect(game).State;

        /// <summary>
        /// The state, and the files new edits must be made against: per file, the backup, or the current file when there
        /// is no backup yet or that file was updated (it becomes the new backup on the next apply). Null paths when the
        /// backup cannot be trusted (Corrupt, BackupMissing).
        /// </summary>
        public static (BackupState State, string Binary, string Metadata) Originals(GameLocation game)
        {
            var paths = new ModPaths(game.Root);
            var i = Inspect(game);
            return i.State switch
            {
                BackupState.Corrupt or BackupState.BackupMissing => (i.State, null, null),
                BackupState.None => (i.State, game.BinaryPath, game.MetadataPath),
                _ => (i.State,
                    i.Binary.Class == FileClass.Updated ? game.BinaryPath : paths.BackupBinary,
                    i.Metadata.Class == FileClass.Updated ? game.MetadataPath : paths.BackupMetadata),
            };
        }

        public static ApplyReport Apply(GameLocation game, PatchSet set, IModPrompts prompts, Func<string, string, CodePatcher> codeContext = null)
        {
            var paths = new ModPaths(game.Root);
            if (GameRunning.IsRunning(game))
            {
                return Fail(Running);
            }

            var skipped = new List<SkippedEdit>();
            var applied = 0;
            var expected = new Dictionary<int, string>();
            Inspection inspection;
            byte[] newMetadata, newBinary;
            try
            {
                inspection = Inspect(game);
                switch (inspection.State)
                {
                    case BackupState.Corrupt:
                        return Fail(Corrupt);
                    case BackupState.BackupMissing:
                        return Fail(BackupMissing);
                    case BackupState.None:
                        MakeBackup(paths, null, inspection.Binary, inspection.Metadata);
                        break;
                    case BackupState.Changed:
                        if (!prompts.ConfirmRebackup(RebackupQuestion))
                        {
                            return Fail(Cancelled);
                        }
                        // Only files that are neither the backup nor ours become the new originals.
                        MakeBackup(paths, inspection.Info,
                            inspection.Binary.Class == FileClass.Updated ? inspection.Binary : null,
                            inspection.Metadata.Class == FileClass.Updated ? inspection.Metadata : null);
                        break;
                }

                var originalBinary = File.ReadAllBytes(paths.BackupBinary);
                var originalMetadata = File.ReadAllBytes(paths.BackupMetadata);
                newMetadata = BuildStrings(set, originalMetadata, expected, skipped, ref applied);
                newBinary = BuildCode(set, originalBinary, paths, codeContext, skipped, ref applied);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e);
                return new ApplyReport(false, 0, skipped, $"적용하지 못했습니다: {e.Message}. 게임 파일은 바뀌지 않았습니다.");
            }

            // Record what is about to be written, then write both files verified, with rollback to the files as they were.
            var targets = new[] { game.MetadataPath, game.BinaryPath };
            var contents = new[] { newMetadata, newBinary };
            var previous = new[] { inspection.Metadata.Bytes, inspection.Binary.Bytes };
            var pending = new FileHashes(Sha256(newBinary), Sha256(newMetadata));
            var last = inspection.Applied?.Current;
            var replaced = new List<int>();
            try
            {
                WriteJson(paths.State, new ApplyState(last, pending, DateTime.UtcNow, applied, skipped.Count));
                for (var i = 0; i < targets.Length; i++)
                {
                    var tmp = targets[i] + TmpSuffix;
                    File.WriteAllBytes(tmp, contents[i]);
                    if (!File.ReadAllBytes(tmp).AsSpan().SequenceEqual(contents[i]))
                    {
                        throw new IOException($"verification failed for {Path.GetFileName(targets[i])}");
                    }
                    if (i == 0 && expected.Count > 0)
                    {
                        var check = MetadataStringWriter.ReadAll(File.ReadAllBytes(tmp));
                        if (expected.Any(kv => check[kv.Key] != kv.Value))
                        {
                            throw new IOException("verification failed for global-metadata.dat strings");
                        }
                    }
                    BeforeReplace?.Invoke(targets[i]);
                    File.Replace(tmp, targets[i], null);
                    replaced.Add(i);
                }
                WriteJson(paths.State, new ApplyState(pending, null, DateTime.UtcNow, applied, skipped.Count));
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e);
                if (!Restore(targets, previous, replaced))
                {
                    // Pending stays recorded, so whatever is left is still recognised as this tool's files.
                    return new ApplyReport(false, 0, skipped, $"적용하지 못했고 게임 파일도 되돌리지 못했습니다: {e.Message}. '원본으로 되돌리기'를 누르세요.");
                }
                TryWriteState(paths, last == null ? null : inspection.Applied with { Pending = null });
                return new ApplyReport(false, 0, skipped, $"적용하지 못했습니다: {e.Message}. 게임 파일은 적용 전 상태로 되돌렸습니다.");
            }
            return new ApplyReport(true, applied, skipped, null);
        }

        public static ApplyReport Revert(GameLocation game)
        {
            var paths = new ModPaths(game.Root);
            if (GameRunning.IsRunning(game))
            {
                return Fail(Running);
            }
            Inspection inspection;
            try
            {
                inspection = Inspect(game);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e);
                return Fail($"되돌리지 못했습니다: {e.Message}. 게임 파일은 그대로입니다.");
            }
            switch (inspection.State)
            {
                case BackupState.Corrupt:
                    return Fail(Corrupt);
                case BackupState.None:
                    return Fail(NoBackup);
                case BackupState.BackupMissing:
                    return Fail(BackupMissing);
                case BackupState.Changed:
                    return Fail(RevertChanged);
            }
            var targets = new[] { game.MetadataPath, game.BinaryPath };
            var backups = new[] { paths.BackupMetadata, paths.BackupBinary };
            var hashes = new[] { inspection.Info.MetadataSha256, inspection.Info.BinarySha256 };
            var previous = new[] { inspection.Metadata.Bytes, inspection.Binary.Bytes };
            var replaced = new List<int>();
            try
            {
                for (var i = 0; i < targets.Length; i++)
                {
                    var tmp = targets[i] + TmpSuffix;
                    File.Copy(backups[i], tmp, overwrite: true);
                    if (Sha256(File.ReadAllBytes(tmp)) != hashes[i])
                    {
                        throw new IOException($"verification failed for {Path.GetFileName(targets[i])}");
                    }
                    BeforeReplace?.Invoke(targets[i]);
                    File.Replace(tmp, targets[i], null);
                    replaced.Add(i);
                }
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e);
                Restore(targets, previous, replaced);
                return new ApplyReport(false, 0, [], $"되돌리지 못했습니다: {e.Message}. 게임 파일은 그대로입니다.");
            }
            TryWriteState(paths, null);
            return new ApplyReport(true, 0, [], null);
        }

        /// <summary>Loads the engine on the given (backup) files and builds a code patcher; null when the binary is not PE x64.
        /// Uses the same settings and prompts as opening the game, so the code is located the same way.</summary>
        public static CodePatcher LoadCodePatcher(string binaryPath, string metadataPath, Config config = null, IDumpPrompts prompts = null)
        {
            var bytes = File.ReadAllBytes(binaryPath);
            if (bytes.Length < 2 || bytes[0] != 'M' || bytes[1] != 'Z' || !PeCodeSection.Read(bytes).IsX64)
            {
                return null;
            }
            var load = DumpPipeline.Load(binaryPath, metadataPath, config ?? new Config(), prompts ?? new NoPrompts());
            if (load.Error != null)
            {
                throw new InvalidOperationException(load.Error);
            }
            var symbols = new StructGenerator(load.Game.Executor).Build();
            var model = GameModelBuilder.Build(load.Game, symbols);
            return new CodePatcher(model, SymbolMap.Build(symbols.Script), bytes);
        }

        // ---------------------------------------------------------------- building

        private static byte[] BuildStrings(PatchSet set, byte[] originalMetadata, Dictionary<int, string> expected, List<SkippedEdit> skipped, ref int applied)
        {
            var strings = set.Strings.Where(s => s.Enabled).ToList();
            if (strings.Count == 0)
            {
                return originalMetadata;
            }
            IReadOnlyList<string> originals;
            try
            {
                originals = MetadataStringWriter.ReadAll(originalMetadata);
            }
            catch (NotSupportedException)
            {
                skipped.AddRange(strings.Select(s => new SkippedEdit(What(s), SkipNotV108)));
                return originalMetadata;
            }
            foreach (var s in strings)
            {
                if (s.LiteralIndex < 0 || s.LiteralIndex >= originals.Count || originals[s.LiteralIndex] != s.Original)
                {
                    skipped.Add(new SkippedEdit(What(s), SkipOriginalText));
                    continue;
                }
                expected[s.LiteralIndex] = s.NewText;
            }
            applied += expected.Count;
            return MetadataStringWriter.Rewrite(originalMetadata, expected);
        }

        private static byte[] BuildCode(PatchSet set, byte[] originalBinary, ModPaths paths, Func<string, string, CodePatcher> codeContext, List<SkippedEdit> skipped, ref int applied)
        {
            var code = set.Code.Where(c => c.Enabled).ToList();
            if (code.Count == 0)
            {
                return originalBinary;
            }
            CodePatcher patcher = null;
            var reason = SkipNotPe;
            try
            {
                patcher = codeContext != null ? codeContext(paths.BackupBinary, paths.BackupMetadata) : LoadCodePatcher(paths.BackupBinary, paths.BackupMetadata);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e);
                reason = SkipCodeUnreadable;
            }
            if (patcher == null)
            {
                skipped.AddRange(code.Select(c => new SkippedEdit(c.Description, reason)));
                return originalBinary;
            }
            var result = patcher.Build(code, out var codeSkipped);
            skipped.AddRange(codeSkipped.Select(s => new SkippedEdit(s.Patch.Description, s.Reason)));
            applied += code.Count - codeSkipped.Count;
            return result;
        }

        // ---------------------------------------------------------------- classifying the game files

        /// <summary>
        /// Classifies each game file on its own: the backup (Original), something this tool wrote (Ours: a recorded result,
        /// or a file carrying this tool's marks when the record is lost), or anything else (Updated). Only Updated files
        /// may ever become a new backup.
        /// </summary>
        private static Inspection Inspect(GameLocation game)
        {
            var paths = new ModPaths(game.Root);
            var bin = File.ReadAllBytes(game.BinaryPath);
            var meta = File.ReadAllBytes(game.MetadataPath);
            var binHash = Sha256(bin);
            var metaHash = Sha256(meta);
            var binMarked = HasBinaryMark(bin);
            var metaMarked = MetadataStringWriter.IsRewritten(meta);

            if (!File.Exists(paths.BackupInfo))
            {
                // An interrupted first backup leaves exact copies of the current files; anything else is a trace of
                // earlier edits whose originals are no longer known.
                var traces = binMarked || metaMarked || File.Exists(paths.State)
                    || (File.Exists(paths.BackupBinary) && Sha256(File.ReadAllBytes(paths.BackupBinary)) != binHash)
                    || (File.Exists(paths.BackupMetadata) && Sha256(File.ReadAllBytes(paths.BackupMetadata)) != metaHash);
                return new Inspection(traces ? BackupState.BackupMissing : BackupState.None, null, null,
                    new GameFile(bin, binHash, FileClass.Updated), new GameFile(meta, metaHash, FileClass.Updated));
            }

            var info = ReadJson<BackupInfo>(paths.BackupInfo, out var infoUnreadable);
            if (infoUnreadable || info?.BinarySha256 == null || info.MetadataSha256 == null
                || !File.Exists(paths.BackupBinary) || !File.Exists(paths.BackupMetadata))
            {
                return new Inspection(BackupState.Corrupt, null, null, null, null);
            }
            var backupBin = File.ReadAllBytes(paths.BackupBinary);
            var backupMeta = File.ReadAllBytes(paths.BackupMetadata);
            if (Sha256(backupBin) != info.BinarySha256 || Sha256(backupMeta) != info.MetadataSha256)
            {
                return new Inspection(BackupState.Corrupt, null, null, null, null);
            }

            var state = ReadJson<ApplyState>(paths.State, out _); // unreadable: the marks below still recognise our files
            var binary = new GameFile(bin, binHash, Classify(bin, binHash, backupBin, info.BinarySha256, binMarked, state?.Current?.Binary, state?.Pending?.Binary));
            var metadata = new GameFile(meta, metaHash, Classify(meta, metaHash, backupMeta, info.MetadataSha256, metaMarked, state?.Current?.Metadata, state?.Pending?.Metadata));
            var overall = binary.Class == FileClass.Updated || metadata.Class == FileClass.Updated ? BackupState.Changed
                : binary.Class == FileClass.Original && metadata.Class == FileClass.Original ? BackupState.Original
                : BackupState.Applied;
            return new Inspection(overall, info, state, binary, metadata);
        }

        private static FileClass Classify(byte[] current, string hash, byte[] backup, string backupHash, bool marked, params string[] ours)
        {
            if (hash == backupHash)
            {
                return FileClass.Original;
            }
            return marked || ours.Contains(hash) || LooksLikeInPlaceEdit(current, backup) ? FileClass.Ours : FileClass.Updated;
        }

        /// <summary>Same size and only a few bytes apart: what an in-place code edit looks like. A game update rebuilds the
        /// file and differs far more.</summary>
        private static bool LooksLikeInPlaceEdit(byte[] current, byte[] backup)
        {
            if (current.Length != backup.Length)
            {
                return false;
            }
            var differing = 0;
            for (var i = 0; i < current.Length; i++)
            {
                if (current[i] != backup[i] && ++differing > EditLikeBytes)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool HasBinaryMark(byte[] binary)
        {
            try
            {
                return binary.Length > 2 && binary[0] == 'M' && binary[1] == 'Z' && PeCodeSection.Read(binary).SectionNames.Contains(CodePatcher.CaveSectionName);
            }
            catch (Exception)
            {
                return false; // not a PE we can read: it carries no cave
            }
        }

        // ---------------------------------------------------------------- files

        /// <summary>Puts back the replaced files and removes temporary files; false when a file could not be restored.</summary>
        private static bool Restore(string[] targets, byte[][] previous, List<int> replaced)
        {
            var ok = true;
            foreach (var i in replaced)
            {
                try
                {
                    File.WriteAllBytes(targets[i] + TmpSuffix, previous[i]);
                    File.Replace(targets[i] + TmpSuffix, targets[i], null);
                }
                catch (Exception e)
                {
                    Console.Error.WriteLine(e);
                    ok = false;
                }
            }
            foreach (var t in targets)
            {
                try
                {
                    File.Delete(t + TmpSuffix);
                }
                catch (Exception e)
                {
                    Console.Error.WriteLine(e);
                }
            }
            return ok;
        }

        private static void TryWriteState(ModPaths paths, ApplyState state)
        {
            try
            {
                if (state == null)
                {
                    File.Delete(paths.State);
                }
                else
                {
                    WriteJson(paths.State, state);
                }
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e);
            }
        }

        private static string What(StringEdit s) => $"문자열 #{s.LiteralIndex}";

        private static ApplyReport Fail(string error) => new(false, 0, [], error);

        /// <summary>Backs up the given files (null keeps that file's existing backup) through temporary copies, then writes
        /// the record last, so an interrupted backup never leaves a record pointing at a partial copy.</summary>
        private static void MakeBackup(ModPaths paths, BackupInfo old, GameFile binary, GameFile metadata)
        {
            Directory.CreateDirectory(paths.BackupDir);
            foreach (var (file, target) in new[] { (binary, paths.BackupBinary), (metadata, paths.BackupMetadata) })
            {
                if (file == null)
                {
                    continue;
                }
                var tmp = target + TmpSuffix;
                File.WriteAllBytes(tmp, file.Bytes);
                if (Sha256(File.ReadAllBytes(tmp)) != file.Hash)
                {
                    File.Delete(tmp);
                    throw new IOException("backup copy does not match the game files");
                }
                File.Move(tmp, target, overwrite: true);
            }
            WriteJson(paths.BackupInfo, new BackupInfo(binary?.Hash ?? old.BinarySha256, metadata?.Hash ?? old.MetadataSha256, DateTime.UtcNow));
        }

        private static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

        private static T ReadJson<T>(string path, out bool unreadable) where T : class
        {
            unreadable = false;
            if (!File.Exists(path))
            {
                return null;
            }
            try
            {
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json);
            }
            catch (JsonException)
            {
                unreadable = true;
                return null;
            }
        }

        /// <summary>Atomic: a crash leaves the old file or the new one, never half of it.</summary>
        private static void WriteJson<T>(string path, T value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + TmpSuffix;
            File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json));
            File.Move(tmp, path, overwrite: true);
        }

        private sealed class NoPrompts : IDumpPrompts
        {
            public ulong? AskDumpAddress() => null;
            public (ulong CodeRegistration, ulong MetadataRegistration)? AskRegistrations() => null;
            public int? AskFatIndex(IReadOnlyList<string> choices) => null;
        }
    }
}
