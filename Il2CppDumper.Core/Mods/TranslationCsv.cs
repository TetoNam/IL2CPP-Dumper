using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Il2CppDumper.Mods
{
    /// <summary>Tells game dialogue from internal identifiers (asset paths, UI object names, log formats) among string literals.</summary>
    public static class LiteralClassifier
    {
        private static readonly Regex AsciiIdentifier = new(@"^[A-Za-z0-9_.:/\-\[\]{}]+$", RegexOptions.Compiled);
        private static readonly Regex NumberedPrefix = new(@"^p\d+_", RegexOptions.Compiled);
        private static readonly Regex LogFormat = new(@"^[A-Za-z][^\s]*: \{\d+", RegexOptions.Compiled);
        private const string SentencePunctuation = "。、！？…「」『』!?";

        public static bool IsInternalName(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return true;
            }
            if (NumberedPrefix.IsMatch(s) || AsciiIdentifier.IsMatch(s) || LogFormat.IsMatch(s))
            {
                return true;
            }
            return s.Contains('_') && !s.Contains(' ') && s.IndexOfAny(SentencePunctuation.ToCharArray()) < 0;
        }
    }

    /// <summary>Format placeholders ({0}, {1:N0}), game tags ([r]) and rich-text tags (&lt;color=red&gt;) that a translation must keep.</summary>
    public static class Placeholders
    {
        private static readonly Regex Pattern = new(@"\{\d+(,[^}]*)?(:[^}]*)?\}|\[[a-z]+\]|</?[a-zA-Z]+(=[^>]*)?>", RegexOptions.Compiled);

        public static IReadOnlyList<string> Of(string s) => Pattern.Matches(s ?? "").Select(m => m.Value).ToList();

        public static bool Differ(string a, string b) => !Of(a).Order(StringComparer.Ordinal).SequenceEqual(Of(b).Order(StringComparer.Ordinal));
    }

    public sealed record CsvRow(int Index, bool IsInternal, string Original, string Translation, string UsedBy);

    public sealed record ImportResult(IReadOnlyList<StringEdit> Edits, IReadOnlyList<int> SkippedMismatch, IReadOnlyList<int> PlaceholderWarnings);

    /// <summary>Translation table: UTF-8 with BOM (Excel), CRLF, RFC 4180 quoting. Columns: index, 구분, 원문, 번역, 쓰는 곳.</summary>
    public static class TranslationCsv
    {
        public static readonly string[] Header = ["index", "구분", "원문", "번역", "쓰는 곳"];
        private const string Dialogue = "대사";
        private const string Internal = "내부 이름";

        public static void Export(string path, IReadOnlyList<string> originals, Func<int, string> currentEdit, Func<int, string> usedBy, bool includeInternal)
        {
            var sb = new StringBuilder(string.Join(",", Header)).Append("\r\n");
            for (var i = 0; i < originals.Count; i++)
            {
                var isInternal = LiteralClassifier.IsInternalName(originals[i]);
                if (isInternal && !includeInternal)
                {
                    continue;
                }
                sb.Append(i.ToString(CultureInfo.InvariantCulture)).Append(',')
                  .Append(isInternal ? Internal : Dialogue).Append(',')
                  .Append(Quote(originals[i])).Append(',')
                  .Append(Quote(currentEdit(i) ?? "")).Append(',')
                  .Append(Quote(usedBy(i) ?? "")).Append("\r\n");
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }

        /// <summary>Only rows whose index and original text both match the current originals become edits; empty translations are ignored.</summary>
        public static ImportResult Import(string path, IReadOnlyList<string> originals)
        {
            var source = Path.GetFileName(path);
            var edits = new List<StringEdit>();
            var mismatch = new List<int>();
            var warnings = new List<int>();
            foreach (var row in ReadRows(path))
            {
                if (string.IsNullOrEmpty(row.Translation))
                {
                    continue;
                }
                if (row.Index < 0 || row.Index >= originals.Count || originals[row.Index] != row.Original)
                {
                    mismatch.Add(row.Index);
                    continue;
                }
                if (row.Translation == row.Original)
                {
                    continue;
                }
                if (Placeholders.Differ(row.Original, row.Translation))
                {
                    warnings.Add(row.Index);
                }
                edits.Add(new StringEdit(row.Index, row.Original, row.Translation, source, true, DateTime.UtcNow));
            }
            return new ImportResult(edits, mismatch, warnings);
        }

        public static IReadOnlyList<CsvRow> ReadRows(string path)
        {
            var records = Parse(Decode(File.ReadAllBytes(path)));
            if (records.Count == 0 || !records[0].Take(Header.Length).SequenceEqual(Header))
            {
                throw new InvalidDataException("번역 CSV 형식이 아닙니다");
            }
            var rows = new List<CsvRow>();
            foreach (var r in records.Skip(1))
            {
                if (r.Count == 1 && r[0].Length == 0)
                {
                    continue; // blank line
                }
                if (r.Count < 4 || !int.TryParse(r[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
                {
                    throw new InvalidDataException("번역 CSV 형식이 아닙니다");
                }
                rows.Add(new CsvRow(index, r[1] == Internal, r[2], r[3], r.Count > 4 ? r[4] : ""));
            }
            return rows;
        }

        public static string Quote(string s)
        {
            s ??= "";
            return s.IndexOfAny([',', '"', '\r', '\n']) >= 0 || s != s.Trim() ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
        }

        private static string Decode(byte[] bytes)
        {
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            }
            try
            {
                return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                throw new InvalidDataException("CSV가 UTF-8이 아닙니다. 엑셀에서 'CSV UTF-8(쉼표로 분리)'로 저장하세요.");
            }
        }

        /// <summary>RFC 4180: quoted fields may hold commas, quotes ("") and line breaks; records end at CRLF or LF.</summary>
        private static List<List<string>> Parse(string text)
        {
            var records = new List<List<string>>();
            var record = new List<string>();
            var field = new StringBuilder();
            var quoted = false;
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (quoted)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"')
                        {
                            field.Append('"');
                            i++;
                        }
                        else
                        {
                            quoted = false;
                        }
                    }
                    else
                    {
                        field.Append(c);
                    }
                    continue;
                }
                switch (c)
                {
                    case '"':
                        quoted = true;
                        break;
                    case ',':
                        record.Add(field.ToString());
                        field.Clear();
                        break;
                    case '\r':
                        break;
                    case '\n':
                        record.Add(field.ToString());
                        field.Clear();
                        records.Add(record);
                        record = [];
                        break;
                    default:
                        field.Append(c);
                        break;
                }
            }
            if (field.Length > 0 || record.Count > 0)
            {
                record.Add(field.ToString());
                records.Add(record);
            }
            return records;
        }
    }
}
