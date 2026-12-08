using System.Collections.Generic;

namespace Il2CppDumper.Browse
{
    /// <param name="MethodSpecIndex">Set for a generic instance.</param>
    /// <param name="Text">"Type.Method" for definitions, the dump.cs instance name for generic instances.</param>
    public sealed record MethodTarget(int TypeDefIndex, int MethodIndex, int? MethodSpecIndex, string Text, ulong Rva);

    /// <summary>
    /// Finds methods by code address. Lookup is by address only: overloads share a script.json name ("Type$$Method"),
    /// so a name cannot tell which method a call goes to.
    /// </summary>
    public sealed class MethodLookup
    {
        private static readonly IReadOnlyList<MethodTarget> None = [];
        private readonly Dictionary<ulong, List<MethodTarget>> byRva = new();

        public static MethodLookup Build(GameModel model)
        {
            var lookup = new MethodLookup();
            foreach (var t in model.Types)
            {
                var shownType = t.Namespace.Length > 0 ? $"{t.Namespace}.{t.Name}" : t.Name;
                foreach (var m in t.Methods)
                {
                    if (m.Rva is { } rva)
                    {
                        lookup.Add(new MethodTarget(t.TypeDefIndex, m.MethodIndex, null, $"{shownType}.{m.Name}", rva));
                    }
                    foreach (var g in m.GenericInstances)
                    {
                        if (g.Rva is { } grva && g.MethodSpecIndex >= 0)
                        {
                            lookup.Add(new MethodTarget(t.TypeDefIndex, m.MethodIndex, g.MethodSpecIndex, g.Name, grva));
                        }
                    }
                }
            }
            return lookup;
        }

        private void Add(MethodTarget target)
        {
            if (!byRva.TryGetValue(target.Rva, out var list))
            {
                byRva[target.Rva] = list = [];
            }
            list.Add(target);
        }

        /// <summary>Every method (and generic instance) whose code starts at <paramref name="rva"/>.</summary>
        public IReadOnlyList<MethodTarget> At(ulong rva) => byRva.TryGetValue(rva, out var list) ? list : None;
    }
}
