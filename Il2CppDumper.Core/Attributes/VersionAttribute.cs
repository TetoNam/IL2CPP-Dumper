using System;

namespace Il2CppDumper
{
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = true)]
    class VersionAttribute : Attribute
    {
        public double Min { get; set; } = 0;
        // Upstream used 99, which silently dropped every Min-only field for metadata v108.
        public double Max { get; set; } = 1000;
    }
}
