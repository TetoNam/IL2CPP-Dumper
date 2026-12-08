using System.Collections.Generic;
using Il2CppDumper.Browse;

namespace Il2CppDumper.Mods
{
    /// <summary>
    /// A method's identity across game updates: type full name + dump.cs signature (+ generic instance name). Code edits are
    /// stored against this key and re-located by it, never by a raw address alone.
    /// </summary>
    public static class MethodKeys
    {
        public static string Of(TypeNode t, MethodNode m, GenericInstanceNode g = null)
        {
            var type = t.Namespace.Length > 0 ? $"{t.Namespace}.{t.Name}" : t.Name;
            var key = $"{type}::{m.Signature}";
            return g == null ? key : $"{key}::<{g.Name}>";
        }

        /// <summary>Key → code start RVAs (only methods and instances that have code). More than one RVA means the key is ambiguous.</summary>
        public static IReadOnlyDictionary<string, IReadOnlyList<ulong>> Index(GameModel model)
        {
            var index = new Dictionary<string, List<ulong>>();
            void Add(string key, ulong rva)
            {
                if (!index.TryGetValue(key, out var list))
                {
                    index[key] = list = [];
                }
                list.Add(rva);
            }
            foreach (var t in model.Types)
            {
                foreach (var m in t.Methods)
                {
                    if (m.Rva is { } rva)
                    {
                        Add(Of(t, m), rva);
                    }
                    foreach (var g in m.GenericInstances)
                    {
                        if (g.Rva is { } grva)
                        {
                            Add(Of(t, m, g), grva);
                        }
                    }
                }
            }
            var result = new Dictionary<string, IReadOnlyList<ulong>>(index.Count);
            foreach (var (k, v) in index)
            {
                result[k] = v;
            }
            return result;
        }
    }
}
