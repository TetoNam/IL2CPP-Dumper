using UnityEngine;

namespace Fixture
{
    /// <summary>References every fixture type so IL2CPP keeps them (stripping is also set to Minimal).</summary>
    public class FixtureEntry : MonoBehaviour
    {
        public static object Sink;

        private void Start()
        {
            var calc = Calc.Create();
            Sink = calc.Add(1, 2) + calc.a + calc.b + calc.c;
            Sink = new Vec3 { x = 1, y = 2, z = 3 };
            Sink = Mode.On;
            IShape shape = new Circle { r = 2 };
            Sink = shape.Area();
            Sink = new Box<int> { value = 3 }.Get();
            Sink = new Box<string> { value = "s" }.Get();
            Sink = Generic.Echo(5);
            Sink = Generic.Echo("e");
            Sink = new Outer.Inner { q = 1 }.q;
            new WithDefaults().Opt();
            Sink = new Attributed().Hidden;
            Sink = Literals.Get();
            Sink = Fillers.All;
            Sink = typeof(UnusedHold); // kept for the live memory tests, never instantiated
        }
    }
}
