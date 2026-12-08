// Targets for the dumper's live memory tests (phase 4). Run the built player with:
//   Fixture.exe -batchmode -nographics -fixtureHold <file>
// It creates known objects, writes "ready" to <file>, keeps running (HoldRoot.ticking counts frames), and when
// <file>.stop appears (or after 120 s) appends the values it then sees as key=value lines and quits.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Fixture
{
    public enum HoldKind { Zero = 0, One = 1, Two = 2, Big = 1000 }

    public struct HoldPoint
    {
        public int x;
        public float y;
    }

    public class HoldItem
    {
        public int id;
        public int? maybe;
        public double ratio;
        public HoldKind kind;
        public bool flag;
        public long big;
        public string label;
        public HoldPoint point;
        public List<int> list;
        public Dictionary<int, int> map;
        public int[] arr;
    }

    public static class HoldRoot
    {
        public static int number;
        public static int ticking;
        public static int? currentId;
        public static HoldItem first;
        public static HoldItem[] all;
        public static Dictionary<int, HoldItem> byId;
        /// <summary>A boxed struct and a nested-class object, for the live editor's boxing and nested-name checks.</summary>
        public static object boxed;
        public static Outer.Inner nested;
    }

    /// <summary>Never instantiated: the live editor must report it as not used yet (or find no objects).</summary>
    public class UnusedHold
    {
        public int never;
    }

    public class HoldRunner : MonoBehaviour
    {
        private static string path;
        private float started;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Begin()
        {
            path = Arg("-fixtureHold");
            if (path == null)
            {
                return;
            }
            var a = new HoldItem
            {
                id = 101, maybe = 7, ratio = 0.25, kind = HoldKind.One, flag = true, big = 5000000000L, label = "alpha",
                point = new HoldPoint { x = 3, y = 1.5f }, list = new List<int> { 1, 2, 3 },
                map = new Dictionary<int, int> { { 1, 10 }, { 2, 20 } }, arr = new[] { 4, 5 },
            };
            var b = new HoldItem { id = 102, maybe = null, kind = HoldKind.Two, label = "beta", list = new List<int>(), map = new Dictionary<int, int>(), arr = new int[0] };
            var c = new HoldItem { id = 103, maybe = 3, kind = HoldKind.Big, label = "gamma", list = new List<int>(), map = new Dictionary<int, int>(), arr = new int[0] };
            HoldRoot.number = 1234567;
            HoldRoot.currentId = 102;
            HoldRoot.first = a;
            HoldRoot.all = new[] { a, b, c };
            HoldRoot.byId = new Dictionary<int, HoldItem> { { 101, a }, { 102, b }, { 103, c } };
            HoldRoot.boxed = new HoldPoint { x = 31, y = 4.5f };
            HoldRoot.nested = new Outer.Inner { q = 77 };
            File.WriteAllText(path, "ready\n", new UTF8Encoding(false));
            var go = new GameObject("HoldRunner");
            DontDestroyOnLoad(go);
            go.AddComponent<HoldRunner>();
        }

        private void Start() => started = Time.realtimeSinceStartup;

        private void Update()
        {
            HoldRoot.ticking++;
            if (!File.Exists(path + ".stop") && Time.realtimeSinceStartup - started < 120f)
            {
                return;
            }
            var c = CultureInfo.InvariantCulture;
            var f = HoldRoot.first;
            var second = HoldRoot.byId[102];
            var sb = new StringBuilder();
            void Line(string key, string value) => sb.Append(key).Append('=').Append(value).Append('\n');
            Line("number", HoldRoot.number.ToString(c));
            Line("ticking", HoldRoot.ticking.ToString(c));
            Line("currentId", HoldRoot.currentId.HasValue ? HoldRoot.currentId.Value.ToString(c) : "null");
            Line("first.id", f.id.ToString(c));
            Line("first.maybe", f.maybe.HasValue ? f.maybe.Value.ToString(c) : "null");
            Line("first.ratio", f.ratio.ToString(c));
            Line("first.kind", f.kind.ToString());
            Line("first.flag", f.flag ? "True" : "False");
            Line("first.big", f.big.ToString(c));
            Line("first.label", f.label);
            Line("first.point.x", f.point.x.ToString(c));
            Line("first.point.y", f.point.y.ToString(c));
            Line("first.list", string.Join(",", f.list.Select(x => x.ToString(c))));
            Line("first.map", string.Join(",", f.map.Select(kv => kv.Key.ToString(c) + ":" + kv.Value.ToString(c))));
            Line("first.arr", string.Join(",", f.arr.Select(x => x.ToString(c))));
            Line("second.maybe", second.maybe.HasValue ? second.maybe.Value.ToString(c) : "null");
            Line("boxed.x", ((HoldPoint)HoldRoot.boxed).x.ToString(c));
            Line("nested.q", HoldRoot.nested.q.ToString(c));
            File.AppendAllText(path, sb.ToString(), new UTF8Encoding(false));
            Application.Quit(0);
            enabled = false;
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
