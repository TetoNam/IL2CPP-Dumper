using System;
using System.Collections.Generic;
using System.Linq;

namespace Il2CppDumper.Browse
{
    /// <summary>Kinds in the order results are listed.</summary>
    public enum HitKind { Type, Method, Field, Property, String }

    /// <param name="TypeDefIndex">-1 for strings.</param>
    /// <param name="MemberIndex">-1 for types; field/method/property index for members; <see cref="StringLiteralNode.Index"/> for strings.</param>
    public sealed record SearchHit(HitKind Kind, string Text, int TypeDefIndex, int MemberIndex);

    /// <summary>Case-insensitive substring search over type and member names and string literal values.</summary>
    public sealed class SearchIndex
    {
        private readonly SearchHit[][] entries; // per HitKind, in model order

        private SearchIndex(SearchHit[][] entries) => this.entries = entries;

        public static SearchIndex Build(GameModel model)
        {
            var lists = Enum.GetValues<HitKind>().Select(_ => new List<SearchHit>()).ToArray();
            foreach (var t in model.Types)
            {
                lists[(int)HitKind.Type].Add(new SearchHit(HitKind.Type, t.Namespace.Length > 0 ? $"{t.Namespace}.{t.Name}" : t.Name, t.TypeDefIndex, -1));
                foreach (var m in t.Methods)
                {
                    lists[(int)HitKind.Method].Add(new SearchHit(HitKind.Method, m.Name, t.TypeDefIndex, m.MethodIndex));
                }
                foreach (var f in t.Fields)
                {
                    lists[(int)HitKind.Field].Add(new SearchHit(HitKind.Field, f.Name, t.TypeDefIndex, f.FieldIndex));
                }
                foreach (var p in t.Properties)
                {
                    lists[(int)HitKind.Property].Add(new SearchHit(HitKind.Property, p.Name, t.TypeDefIndex, p.PropertyIndex));
                }
            }
            foreach (var s in model.Strings)
            {
                lists[(int)HitKind.String].Add(new SearchHit(HitKind.String, s.Value, -1, s.Index));
            }
            return new SearchIndex(lists.Select(l => l.ToArray()).ToArray());
        }

        /// <summary>Per kind: exact matches, then prefix matches, then other matches, each in model order; at most <paramref name="limitPerKind"/>.</summary>
        public IReadOnlyList<SearchHit> Search(string query, int limitPerKind = 200)
        {
            var q = query?.Trim();
            if (string.IsNullOrEmpty(q))
            {
                return [];
            }
            var result = new List<SearchHit>();
            var buckets = new[] { new List<SearchHit>(), new List<SearchHit>(), new List<SearchHit>() };
            foreach (var kind in entries)
            {
                foreach (var b in buckets)
                {
                    b.Clear();
                }
                foreach (var e in kind)
                {
                    var at = e.Text.IndexOf(q, StringComparison.OrdinalIgnoreCase);
                    if (at < 0)
                    {
                        continue;
                    }
                    var rank = at > 0 ? 2 : e.Text.Length == q.Length ? 0 : 1;
                    buckets[rank].Add(e);
                }
                result.AddRange(buckets.SelectMany(b => b).Take(limitPerKind));
            }
            return result;
        }
    }
}
