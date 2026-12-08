using System;
using System.Collections.Generic;

namespace Il2CppDumper.Code
{
    /// <summary>
    /// Address → name lookups taken from script.json data, so the code view uses exactly the names script.json has.
    /// All addresses are RVAs.
    /// </summary>
    public sealed class SymbolMap
    {
        private static readonly IReadOnlyList<string> None = [];
        private readonly Dictionary<ulong, List<string>> methods = new();
        private readonly Dictionary<ulong, string> data = new();
        private readonly ulong[] starts;

        private SymbolMap(ulong[] starts) => this.starts = starts;

        public static SymbolMap Build(ScriptJson script)
        {
            var addresses = (ulong[])(script.Addresses ?? []).Clone();
            Array.Sort(addresses);
            var map = new SymbolMap(addresses);
            foreach (var m in script.ScriptMethod)
            {
                if (!map.methods.TryGetValue(m.Address, out var list))
                {
                    map.methods[m.Address] = list = [];
                }
                if (!list.Contains(m.Name))
                {
                    list.Add(m.Name);
                }
            }
            foreach (var d in script.ScriptMetadata)
            {
                map.data.TryAdd(d.Address, d.Name);
            }
            foreach (var d in script.ScriptMetadataMethod)
            {
                map.data.TryAdd(d.Address, d.Name);
            }
            foreach (var s in script.ScriptString)
            {
                map.data.TryAdd(s.Address, $"\"{s.Value}\"");
            }
            return map;
        }

        /// <summary>Every managed method that starts at this RVA, in script.json order; empty when none (never a guess).</summary>
        public IReadOnlyList<string> MethodNamesAt(ulong rva) => methods.TryGetValue(rva, out var list) ? list : None;

        /// <summary>Name of the metadata usage slot at this RVA (type info, method, field, or a quoted string literal), or null.</summary>
        public string DataNameAt(ulong rva) => data.TryGetValue(rva, out var name) ? name : null;

        /// <summary>First known function start after <paramref name="rva"/>, or null.</summary>
        public ulong? NextFunctionStart(ulong rva)
        {
            var i = Array.BinarySearch(starts, rva);
            i = i >= 0 ? i + 1 : ~i;
            return i < starts.Length ? starts[i] : null;
        }

        /// <summary>All distinct managed method start RVAs, ascending.</summary>
        public IEnumerable<ulong> MethodStarts
        {
            get
            {
                var list = new List<ulong>(methods.Keys);
                list.Sort();
                return list;
            }
        }
    }
}
