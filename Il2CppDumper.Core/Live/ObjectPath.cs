using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppDumper.Saves;

namespace Il2CppDumper.Live
{
    public abstract record PathStep;

    /// <param name="Field">A static reference to follow; null keeps the class's static block itself as the current place.</param>
    public sealed record StaticField(string Class, string Field) : PathStep;

    /// <summary>Follows a reference field of the current object.</summary>
    public sealed record Field(string Name) : PathStep;

    /// <summary>In the current place: the value of dictionary field <paramref name="Dictionary"/> under the key held by
    /// field <paramref name="KeyField"/> (an integer or a Nullable integer).</summary>
    public sealed record DictionaryValue(string Dictionary, string KeyField) : PathStep;

    /// <summary>Follows a chain of static fields, reference fields and dictionary lookups to an object.</summary>
    public static class ObjectPath
    {
        /// <returns>The object reached, or null and the step that failed (its record text).</returns>
        public static (ulong? Address, string FailedStep) Follow(LiveRuntime runtime, LiveObjects objects, IReadOnlyList<PathStep> steps)
        {
            IReadOnlyList<LiveValue> here = null;
            ulong? address = null;
            foreach (var step in steps)
            {
                try
                {
                    ulong next;
                    switch (step)
                    {
                        case StaticField s:
                            if (runtime.FindClass(s.Class, out var cls) != null)
                            {
                                return (null, step.ToString());
                            }
                            var statics = objects.ReadStatics(cls);
                            if (s.Field == null)
                            {
                                here = statics;
                                address = null;
                                continue;
                            }
                            next = Reference(statics, s.Field);
                            break;
                        case Field f:
                            next = Reference(here, f.Name);
                            break;
                        case DictionaryValue d:
                            var key = here?.FirstOrDefault(v => v.Field.Name == d.KeyField)?.Text;
                            var entry = here?.FirstOrDefault(v => v.Field.Name == d.Dictionary)?.Children?.FirstOrDefault(c => c.Field.Name == key);
                            next = key == null || key == "(없음)" ? 0 : entry?.Reference ?? 0;
                            break;
                        default:
                            return (null, step.ToString());
                    }
                    if (next == 0)
                    {
                        return (null, step.ToString());
                    }
                    address = next;
                    here = objects.ReadObject(next);
                }
                catch (Exception e) when (e is StructureMismatchException or GameExitedOrGoneException)
                {
                    return (null, step.ToString());
                }
            }
            return address is { } a ? (a, null) : (null, steps.LastOrDefault()?.ToString());
        }

        private static ulong Reference(IReadOnlyList<LiveValue> values, string name)
            => values?.FirstOrDefault(v => v.Field.Name == name)?.Reference ?? 0;
    }

    /// <summary>The save data of the slot being played, found by the game profile's <see cref="ProgressPath"/>.</summary>
    public static class ProgressData
    {
        public const string NoSlot = "진행 중인 슬롯이 없습니다(게임에서 슬롯을 불러온 뒤 새로 고침)";

        /// <returns>Null on success, else <see cref="NoSlot"/> (with the failed step when the path broke midway).</returns>
        public static string Find(LiveRuntime runtime, LiveObjects objects, ProgressPath path, out ulong address)
        {
            address = 0;
            if (path.Steps[0] is StaticField first && runtime.FindClass(first.Class, out _) != null)
            {
                return NoSlot;
            }
            var (found, failed) = ObjectPath.Follow(runtime, objects, path.Steps);
            if (found is not { } a)
            {
                return $"{NoSlot} — 실패한 단계: {failed}";
            }
            if (runtime.Memory.U64(a) is not { } klass || runtime.TypeName(klass) != path.RootType)
            {
                return $"{NoSlot} — 결과가 {path.RootType}가 아닙니다";
            }
            address = a;
            return null;
        }

        /// <summary>Save [Key(n)] numbers by field name, to label the live fields of the progress data.</summary>
        public static IReadOnlyDictionary<string, int> KeysByName(SaveSchema schema)
            => schema.Fields.Values.GroupBy(f => f.Name).ToDictionary(g => g.Key, g => g.First().Key);
    }
}
