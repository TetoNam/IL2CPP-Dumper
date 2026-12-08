using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Il2CppDumper.Game;
using Il2CppDumper.Live;

namespace Il2CppDumper.Saves
{
    /// <summary>The save encryption key: PBKDF2-SHA1(password, UTF-8 salt, iterations) → 16-byte AES key, then 16-byte IV.</summary>
    public sealed record SaveKey(string Password, string Salt, int Iterations);

    /// <param name="Folder">The save folder, relative to the game folder.</param>
    /// <param name="Key">The AES key, or null for files that are only compressed.</param>
    /// <param name="RootType">The [MessagePackObject] class serialized at the top level (model type name).</param>
    public sealed record SaveFileSpec(string Folder, string FileName, SaveKey Key, string RootType)
    {
        public bool Aes => Key != null;

        public string PathIn(GameLocation game) => Path.Combine(game.Root, Folder, FileName);
    }

    /// <summary>[Key(n)] numbers of the slot fields shown above the editor (save time in Unix seconds, day, save count, thumbnail bytes).</summary>
    public sealed record SaveSummaryKeys(int? SavedAt, int? Day, int? SaveCount, int? Thumbnail);

    /// <param name="Summary">Which fields to show as the slot summary, or null for none.</param>
    public sealed record SaveProfile(string Folder, IReadOnlyList<SaveFileSpec> Files, SaveSummaryKeys Summary = null);

    /// <summary>Where the game keeps the save data of the slot being played, as a path from a static field.</summary>
    public sealed record ProgressPath(string RootType, IReadOnlyList<PathStep> Steps);

    public sealed class GameProfileException(string message) : Exception(message);

    /// <summary>
    /// What one game needs beyond its metadata: how its saves are stored and where its live progress data is.
    /// Kept per game in &lt;game&gt;\Il2CppDumper_mods\game-profile.json, never in this repository.
    /// </summary>
    public sealed record GameProfile(SaveProfile Saves, ProgressPath Progress)
    {
        public const string FileName = "game-profile.json";

        private const string Error = "게임 프로필(game-profile.json)을 읽지 못했습니다";

        public static string PathFor(GameLocation game) => Path.Combine(game.Root, "Il2CppDumper_mods", FileName);

        /// <returns>(null, null) when the game has no profile; (null, Korean error) when it cannot be read.</returns>
        public static (GameProfile Profile, string Error) Load(GameLocation game)
        {
            var path = PathFor(game);
            if (!File.Exists(path))
            {
                return (null, null);
            }
            try
            {
                return (Parse(File.ReadAllText(path)), null);
            }
            catch (GameProfileException e)
            {
                return (null, e.Message);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return (null, $"{Error}: {e.Message}");
            }
        }

        public static GameProfile Parse(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    throw Bad("맨 바깥은 { } 이어야 합니다");
                }
                return new GameProfile(
                    root.TryGetProperty("saves", out var s) ? ReadSaves(s) : null,
                    root.TryGetProperty("progressData", out var p) ? ReadProgress(p) : null);
            }
            catch (JsonException e)
            {
                throw Bad(e.Message);
            }
            catch (InvalidOperationException e) // a value of the wrong JSON kind
            {
                throw Bad(e.Message);
            }
        }

        private static SaveProfile ReadSaves(JsonElement e)
        {
            var folder = Text(e, "folder");
            if (Path.IsPathRooted(folder) || folder.Split('/', '\\').Any(part => part == ".."))
            {
                throw Bad($"saves.folder는 게임 폴더 안이어야 합니다: {folder}");
            }
            SaveKey key = null;
            if (e.TryGetProperty("key", out var k))
            {
                key = new SaveKey(Text(k, "password"), Text(k, "salt"), k.TryGetProperty("iterations", out var i) ? i.GetInt32() : 1000);
            }
            var files = new List<SaveFileSpec>();
            foreach (var f in Array(e, "files"))
            {
                var name = Text(f, "name");
                var encrypted = f.TryGetProperty("encrypted", out var x) && x.GetBoolean();
                if (encrypted && key == null)
                {
                    throw Bad($"{name}: encrypted 파일에는 saves.key가 필요합니다");
                }
                files.Add(new SaveFileSpec(folder, name, encrypted ? key : null, Text(f, "rootType")));
            }
            SaveSummaryKeys summary = null;
            if (e.TryGetProperty("summary", out var m))
            {
                int? Key(string name) => m.TryGetProperty(name, out var v) ? v.GetInt32() : null;
                summary = new SaveSummaryKeys(Key("savedAt"), Key("day"), Key("saveCount"), Key("thumbnail"));
            }
            return new SaveProfile(folder, files, summary);
        }

        private static ProgressPath ReadProgress(JsonElement e)
        {
            var steps = new List<PathStep>();
            foreach (var s in Array(e, "path"))
            {
                steps.Add(s.TryGetProperty("static", out var c) ? new StaticField(c.GetString(), s.TryGetProperty("field", out var f) ? f.GetString() : null)
                    : s.TryGetProperty("dictionary", out var d) ? new DictionaryValue(d.GetString(), Text(s, "key"))
                    : s.TryGetProperty("field", out var n) ? new Field(n.GetString())
                    : throw Bad($"알 수 없는 경로 단계: {s.GetRawText()}"));
            }
            if (steps.Count == 0)
            {
                throw Bad("progressData.path가 비어 있습니다");
            }
            return new ProgressPath(Text(e, "rootType"), steps);
        }

        private static string Text(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.GetString() is { Length: > 0 } s ? s : throw Bad($"'{name}' 값이 없습니다");

        private static JsonElement.ArrayEnumerator Array(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) ? v.EnumerateArray() : throw Bad($"'{name}' 목록이 없습니다");

        private static GameProfileException Bad(string detail) => new($"{Error}: {detail}");
    }
}
