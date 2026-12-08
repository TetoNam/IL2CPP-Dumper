// Targets for the dumper's game file edit tests (phase 2) and a probe that reports their results.
// Run the built player with: Fixture.exe -batchmode -nographics -fixtureProbe <file>
using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine;

namespace Fixture
{
    /// <summary>A real conditional branch with work on both sides (so the compiler cannot use cmov): target for the
    /// "branch always / never" run tests.</summary>
    public static class Branches
    {
        public static int Hits;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int Pick(int x)
        {
            if (x > 5)
            {
                Hits += 10;
                return 1;
            }
            Hits += 1;
            return 2;
        }
    }

    public static class Toggles
    {
        public static int Counter;

        /// <summary>Always true at run time (TickCount is never int.MinValue in practice) but not a compile-time constant.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool IsLocked() => Environment.TickCount != int.MinValue;

        /// <summary>A compare against 100 and a conditional branch: targets for "change number" and "branch" edits.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int Limit(int x)
        {
            if (x > 100)
            {
                return 100;
            }
            return x;
        }

        /// <summary>Compiles to "cmp ecx,0Ah" (8-bit immediate): raising 10 past 127 needs a code cave.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool Over(int x) => x > 10;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static float Speed() => 1.5f;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Tick() { Counter++; }

        /// <summary>Returns a reference type (target for "always return null").</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static string Name() => "toggles";

        /// <summary>Returns a struct (must be refused by "always return").</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Vec3 Origin() => new Vec3 { x = 1 };
    }

    public static class Probe
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Run()
        {
            var path = Arg("-fixtureProbe");
            if (path == null)
            {
                return;
            }
            Toggles.Tick();
            Toggles.Tick();
            var c = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append("literal=").Append(Literals.Get()).Append('\n');
            sb.Append("add=").Append(new Calc().Add(1, 2).ToString(c)).Append('\n');
            sb.Append("locked=").Append(Toggles.IsLocked() ? "True" : "False").Append('\n');
            sb.Append("limit150=").Append(Toggles.Limit(150).ToString(c)).Append('\n');
            sb.Append("limit50=").Append(Toggles.Limit(50).ToString(c)).Append('\n');
            sb.Append("over50=").Append(Toggles.Over(50) ? "True" : "False").Append('\n');
            sb.Append("speed=").Append(Toggles.Speed().ToString(c)).Append('\n');
            sb.Append("counter=").Append(Toggles.Counter.ToString(c)).Append('\n');
            sb.Append("name=").Append(Toggles.Name() ?? "null").Append('\n');
            sb.Append("origin=").Append(Toggles.Origin().x.ToString(c)).Append('\n');
            sb.Append("pick7=").Append(Branches.Pick(7).ToString(c)).Append('\n');
            sb.Append("pick3=").Append(Branches.Pick(3).ToString(c)).Append('\n');
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            Application.Quit(0);
        }

        private static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == name)
                {
                    return args[i + 1];
                }
            }
            return null;
        }
    }
}
