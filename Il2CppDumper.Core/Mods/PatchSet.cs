using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Il2CppDumper.Mods
{
    public enum CodePatchKind { ReturnConstant, ChangeImmediate, BranchAlways, BranchNever }

    /// <param name="Original">The literal's text in the backed-up original metadata; the edit is skipped when it differs.</param>
    /// <param name="Source">"직접" or the translation CSV file name.</param>
    public sealed record StringEdit(int LiteralIndex, string Original, string NewText, string Source, bool Enabled, DateTime CreatedUtc);

    /// <summary>
    /// A code edit stored as intent: which method (key), where in it (offset), the original instruction bytes there, and the
    /// value. Bytes are rebuilt from the original binary at every apply, and the method is looked up again by key.
    /// </summary>
    /// <param name="OriginalHex">Original bytes of the target instruction (ReturnConstant: of the range the new code covers).</param>
    /// <param name="Value">Invariant-culture value ("99", "false", "3", "null"; empty for branch edits).</param>
    public sealed record CodePatch(CodePatchKind Kind, string MethodKey, int Offset, string OriginalHex, string Value, string Description,
        IReadOnlyList<string> MethodNames, bool Enabled, DateTime CreatedUtc)
    {
        [JsonIgnore]
        public int Length => OriginalHex.Length / 2;
    }

    /// <summary>The list of game file edits, saved as &lt;game&gt;\Il2CppDumper_mods\patches.json.</summary>
    public sealed class PatchSet
    {
        private const int FormatVersion = 1;

        private static readonly JsonSerializerOptions Json = new()
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Converters = { new JsonStringEnumConverter() },
        };

        private readonly List<StringEdit> strings = [];
        private readonly List<CodePatch> code = [];

        public IReadOnlyList<StringEdit> Strings => strings;
        public IReadOnlyList<CodePatch> Code => code;

        /// <summary>Adds an edit; an earlier edit of the same literal is replaced.</summary>
        public void SetString(StringEdit e)
        {
            var i = strings.FindIndex(x => x.LiteralIndex == e.LiteralIndex);
            if (i >= 0)
            {
                strings[i] = e;
            }
            else
            {
                strings.Add(e);
            }
        }

        public void AddCode(CodePatch p)
        {
            if (code.Any(x => x.MethodKey == p.MethodKey && x.Offset < p.Offset + p.Length && p.Offset < x.Offset + x.Length))
            {
                throw new InvalidOperationException("이미 수정한 코드와 겹칩니다");
            }
            code.Add(p);
        }

        public void Remove(StringEdit e) => strings.RemoveAll(x => x.LiteralIndex == e.LiteralIndex);

        public void Remove(CodePatch p) => code.RemoveAll(x => x.MethodKey == p.MethodKey && x.Offset == p.Offset);

        public void SetEnabled(StringEdit e, bool enabled)
        {
            var i = strings.FindIndex(x => x.LiteralIndex == e.LiteralIndex);
            if (i >= 0)
            {
                strings[i] = strings[i] with { Enabled = enabled };
            }
        }

        public void SetEnabled(CodePatch p, bool enabled)
        {
            var i = code.FindIndex(x => x.MethodKey == p.MethodKey && x.Offset == p.Offset);
            if (i >= 0)
            {
                code[i] = code[i] with { Enabled = enabled };
            }
        }

        /// <summary>Loads the list. A missing file is an empty list; a broken file is moved aside and reported in <paramref name="warning"/>.</summary>
        /// <summary>An independent copy (the entries are immutable records), e.g. for applying on a worker thread.</summary>
        public PatchSet Clone()
        {
            var copy = new PatchSet();
            copy.strings.AddRange(strings);
            copy.code.AddRange(code);
            return copy;
        }

        public static PatchSet Load(ModPaths paths, out string warning)
        {
            warning = null;
            var set = new PatchSet();
            if (!File.Exists(paths.Patches))
            {
                return set;
            }
            try
            {
                var file = JsonSerializer.Deserialize<FileFormat>(File.ReadAllText(paths.Patches), Json)
                    ?? throw new JsonException("empty");
                if (file.Version != FormatVersion)
                {
                    throw new JsonException($"unknown version {file.Version}");
                }
                set.strings.AddRange(file.Strings ?? []);
                set.code.AddRange(file.Code ?? []);
                if (set.strings.Any(s => s == null || s.Original == null || s.NewText == null || s.Source == null)
                    || set.code.Any(c => c == null || c.MethodKey == null || c.OriginalHex == null || c.Value == null || c.Description == null))
                {
                    throw new JsonException("missing entries");
                }
                for (var i = 0; i < set.code.Count; i++)
                {
                    if (set.code[i].MethodNames == null)
                    {
                        set.code[i] = set.code[i] with { MethodNames = [] };
                    }
                }
                return set;
            }
            catch (Exception e) when (e is JsonException or NotSupportedException)
            {
                var aside = $"{paths.Patches}.bad-{DateTime.Now:yyyyMMdd-HHmmss}";
                File.Move(paths.Patches, aside);
                warning = $"수정 목록 파일이 손상되어 {Path.GetFileName(aside)}(으)로 옮기고 빈 목록으로 시작합니다.";
                return new PatchSet();
            }
        }

        /// <summary>Saves through a temporary file so a crash mid-write never leaves a half-written list.</summary>
        public void Save(ModPaths paths)
        {
            Directory.CreateDirectory(paths.Root);
            var tmp = paths.Patches + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new FileFormat(FormatVersion, strings, code), Json));
            File.Move(tmp, paths.Patches, overwrite: true);
        }

        private sealed record FileFormat(int Version, List<StringEdit> Strings, List<CodePatch> Code);
    }
}
