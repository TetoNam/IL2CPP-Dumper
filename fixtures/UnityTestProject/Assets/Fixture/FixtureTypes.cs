// Ground-truth types for the dumper's v108 tests. Changing anything here changes test expectations.
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Fixture
{
    public class Calc
    {
        public int a;
        public long b;
        public string c;
        [MethodImpl(MethodImplOptions.NoInlining)]
        public int Add(int x, int y) => x + y;
        public static Calc Create() => new Calc();
    }

    public struct Vec3
    {
        public float x, y, z;
    }

    public enum Mode : byte
    {
        Off = 0,
        On = 7,
    }

    public interface IShape
    {
        float Area();
    }

    public sealed class Circle : IShape
    {
        public float r;
        public float Area() => 3.14f * r * r;
    }

    public class Box<T>
    {
        public T value;
        public T Get() => value;
    }

    public static class Generic
    {
        public static T Echo<T>(T v) => v;
    }

    public class Outer
    {
        public class Inner
        {
            public int q;
        }
    }

    public class WithDefaults
    {
        public const int K = 42;
        public void Opt(int v = 5, string s = "hi") { }
    }

    [System.Serializable]
    public class Attributed
    {
        [SerializeField] private int hidden;
        public int Hidden => hidden;
    }

    public static class Literals
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static string Get() => "fixture-literal-가나다";
    }
}
