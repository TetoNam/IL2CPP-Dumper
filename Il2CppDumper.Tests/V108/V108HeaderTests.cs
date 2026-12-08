using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Il2CppDumper.Tests.Samples;

namespace Il2CppDumper.Tests.V108;

/// <summary>
/// il2cpp.h for metadata v108 (Unity 6000.6). Layouts are compared with what MSVC computes for the ground truth:
/// libil2cpp's own headers and IL2CPP's generated C++ for the fixture. Needs MSVC; skips without it.
/// </summary>
public class V108HeaderTests
{
    // il2cpp.h uses fixed-width and size types without including anything (IDA and Ghidra predefine them).
    private static readonly string[] HeaderForceIncludes = ["stdint.h", "stddef.h"];

    private const string Class1 = "image gc_desc name namespaze byval_arg this_arg element_class castClass declaringType parent generic_class typeMetadataHandle interopData klass fields methods interfaces";
    private const string ClassTop = "static_fields rgctx_data vtable";
    private const string Class2 = "typeHierarchy events properties nestedTypes unity_user_data initializationExceptionGCHandle cctor_started cctor_finished_or_no_cctor cctor_thread genericContainerHandle instance_size stack_slot_size actualSize element_size native_size static_fields_size thread_static_fields_size thread_static_fields_offset flags token method_count property_count field_count event_count nested_type_count vtable_count interfaces_count interface_offsets_count typeHierarchyDepth genericRecursionDepth rank minimumAlignment packingSize";

    /// <summary>(key, libil2cpp type, libil2cpp member, il2cpp.h type, il2cpp.h member)</summary>
    private static IEnumerable<(string Key, string UType, string UMember, string DType, string DMember)> RuntimeMembers()
    {
        foreach (var m in Class1.Split(' '))
        {
            yield return ($"Il2CppClass.{m}", "Il2CppClass", m, "Il2CppClass", "_1." + m);
        }
        foreach (var m in ClassTop.Split(' '))
        {
            yield return ($"Il2CppClass.{m}", "Il2CppClass", m, "Il2CppClass", m);
        }
        foreach (var m in Class2.Split(' '))
        {
            yield return ($"Il2CppClass.{m}", "Il2CppClass", m, "Il2CppClass", "_2." + m);
        }
        foreach (var m in "methodPointer virtualMethodPointer invoker_method name klass return_type parameters rgctx_data methodMetadataHandle genericMethod genericContainerHandle token flags iflags slot parameters_count".Split(' '))
        {
            yield return ($"MethodInfo.{m}", "MethodInfo", m, "MethodInfo", m);
        }
        foreach (var (type, members) in new[]
        {
            ("Il2CppObject", "klass monitor"),
            ("VirtualInvokeData", "methodPtr method"),
            ("Il2CppRuntimeInterfaceData", "interfaceType offset depth"),
            ("Il2CppArrayBounds", "length lower_bound"),
        })
        {
            foreach (var m in members.Split(' '))
            {
                yield return ($"{type}.{m}", type, m, type, m);
            }
        }
    }

    private static readonly string[] SizedTypes = ["Il2CppClass_vtable_entry", "MethodInfo", "Il2CppObject", "Il2CppType", "VirtualInvokeData", "Il2CppRGCTXData", "Il2CppRuntimeInterfaceData", "Il2CppArrayBounds"];

    private static string SizeOf(string type) => type == "Il2CppClass_vtable_entry" ? "sizeof(((Il2CppClass*)0)->vtable[0])" : $"sizeof({type})";

    private static string Print(string key, string expr) => $"    printf(\"{key} %zu\\n\", (size_t)({expr}));\n";

    // <cstdio> comes last: its stdin/stdout/stderr macros would rename fields such as System.Console's.
    private static string Program(string includes, IEnumerable<string> body) =>
        "#include <cstddef>\n" + includes + "\n#include <cstdio>\nint main()\n{\n" + string.Concat(body) + "    return 0;\n}\n";

    private static void AssertSame(Dictionary<string, long> expected, Dictionary<string, long> actual, string what)
    {
        var errors = new StringBuilder();
        foreach (var (key, value) in expected)
        {
            if (!actual.TryGetValue(key, out var got))
            {
                errors.AppendLine($"{key}: missing");
            }
            else if (got != value)
            {
                errors.AppendLine($"{key}: libil2cpp/IL2CPP {value}, il2cpp.h {got}");
            }
        }
        Assert.True(errors.Length == 0, $"{what}:\n{errors}");
        Assert.True(expected.Count > 0, $"{what}: nothing compared");
    }

    [Theory]
    [InlineData("x64", false)]
    [InlineData("x86", true)]
    public void HeaderV108_runtime_structs_match_libil2cpp(string arch, bool is32Bit)
    {
        var lib = Msvc.RequireLibIl2Cpp();
        var dir = TempDir.Create("runtime-" + arch);
        var members = RuntimeMembers().ToArray();

        var unity = Msvc.RunProbe(arch, dir, "unity",
            Program("#include \"il2cpp-class-internals.h\"\n#include \"il2cpp-object-internals.h\"",
                members.Select(m => Print(m.Key, $"offsetof({m.UType}, {m.UMember})"))
                    .Concat(SizedTypes.Select(t => Print("sizeof." + t, SizeOf(t))))),
            includeDirs: [lib]);

        File.WriteAllText(Path.Combine(dir, "runtime.h"), HeaderConstants.HeaderV108(is32Bit));
        var dumper = Msvc.RunProbe(arch, dir, "dumper",
            Program("#include \"runtime.h\"",
                members.Select(m => Print(m.Key, $"offsetof({m.DType}, {m.DMember})"))
                    .Concat(SizedTypes.Select(t => Print("sizeof." + t, SizeOf(t))))),
            forceIncludes: HeaderForceIncludes);

        Assert.Equal(members.Length + SizedTypes.Length, unity.Count);
        AssertSame(unity, dumper, $"HeaderV108({is32Bit}) vs libil2cpp {arch}");
    }

    private static string FixtureHeader()
    {
        var d = FixtureDump.Get();
        Assert.True(d.Result.ExitCode == 0, d.Result.StdOut + d.Result.StdErr);
        var path = Path.Combine(d.OutDir, "il2cpp.h");
        Assert.True(File.Exists(path), "il2cpp.h not generated for fixture-v108:\n" + d.Result.StdOut);
        return path;
    }

    [Fact]
    public void Fixture_il2cpp_h_compiles_with_msvc()
    {
        var header = FixtureHeader();
        var dir = TempDir.Create("compile");
        File.Copy(header, Path.Combine(dir, "il2cpp.h"));
        var r = Msvc.Run("x64", dir, "cl /nologo /c /TP /W3 /wd4819 /FIstdint.h /FIstddef.h il2cpp.h");
        Assert.True(r.ExitCode == 0, $"cl /c il2cpp.h failed ({r.ExitCode}):\n{r.StdOut}\n{r.StdErr}");
    }

    /// <summary>The C++ struct IL2CPP generated for a managed type (fixture il2cppOutput/Assembly-CSharp.cpp).</summary>
    private static (string Name, string Text) GeneratedStruct(string cpp, string typeName)
    {
        var m = Regex.Match(cpp, @"^struct (" + typeName + @"_t[0-9A-F]{40}) *(?:: *public RuntimeObject *)?\r?\n\{[^{}]*\};", RegexOptions.Multiline);
        Assert.True(m.Success, $"{typeName} definition not found in Assembly-CSharp.cpp");
        return (m.Groups[1].Value, m.Value);
    }

    [Fact]
    public void Fixture_layouts_match_il2cpp_generated_cpp()
    {
        var lib = Msvc.RequireLibIl2Cpp();
        var header = FixtureHeader();
        var sample = FixtureDump.Get().Sample;
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(sample.Dir, "sample.json")));
        var backup = Path.GetDirectoryName(json.RootElement.GetProperty("pdb").GetString()!)!;
        var cpp = File.ReadAllText(Path.Combine(backup, "il2cppOutput", "Assembly-CSharp.cpp"));
        var calc = GeneratedStruct(cpp, "Calc");
        var vec3 = GeneratedStruct(cpp, "Vec3");

        var dir = TempDir.Create("layout");
        File.Copy(header, Path.Combine(dir, "il2cpp.h"));
        var h = File.ReadAllText(header);
        var methodInfo = Regex.Match(h, @"^struct (MethodInfo_[0-9A-F]+) \{", RegexOptions.Multiline);
        Assert.True(methodInfo.Success, "no generic MethodInfo_<rva> struct in il2cpp.h");

        // Ground truth: libil2cpp runtime types + the structs IL2CPP emitted (RuntimeObject is Il2CppObject in codegen).
        var unity = Msvc.RunProbe("x64", dir, "unity",
            Program("#include \"il2cpp-class-internals.h\"\n#include \"il2cpp-object-internals.h\"\n" +
                    "typedef Il2CppObject RuntimeObject;\nstruct String_t;\n" + calc.Text + "\n" + vec3.Text + "\n",
            [
                Print("Calc.size", $"sizeof({calc.Name})"),
                Print("Calc.a", $"offsetof({calc.Name}, ___a)"),
                Print("Calc.b", $"offsetof({calc.Name}, ___b)"),
                Print("Calc.c", $"offsetof({calc.Name}, ___c)"),
                Print("Vec3.size", $"sizeof({vec3.Name})"),
                Print("Vec3.x", $"offsetof({vec3.Name}, ___x)"),
                Print("Vec3.y", $"offsetof({vec3.Name}, ___y)"),
                Print("Vec3.z", $"offsetof({vec3.Name}, ___z)"),
                Print("class.static_fields", "offsetof(Il2CppClass, static_fields)"),
                Print("class.rgctx_data", "offsetof(Il2CppClass, rgctx_data)"),
                Print("class.typeHierarchy", "offsetof(Il2CppClass, typeHierarchy)"),
                Print("class.vtable", "offsetof(Il2CppClass, vtable)"),
                Print("array.bounds", "offsetof(Il2CppArraySize, bounds)"),
                Print("array.max_length", "offsetof(Il2CppArraySize, max_length)"),
                Print("array.items", "offsetof(Il2CppArraySize, vector)"),
                Print("method.size", "sizeof(MethodInfo)"),
                Print("method.rgctx_data", "offsetof(MethodInfo, rgctx_data)"),
            ]),
            includeDirs: [lib]);

        // il2cpp.h: Calc_o / Vec3_o, the per-class Il2CppClass view, a reference array and a generated MethodInfo.
        var dumper = Msvc.RunProbe("x64", dir, "dumper",
            Program("#include \"il2cpp.h\"",
            [
                Print("Calc.size", "sizeof(Fixture_Calc_o)"),
                Print("Calc.a", "offsetof(Fixture_Calc_o, fields.a)"),
                Print("Calc.b", "offsetof(Fixture_Calc_o, fields.b)"),
                Print("Calc.c", "offsetof(Fixture_Calc_o, fields.c)"),
                Print("Vec3.size", "sizeof(Fixture_Vec3_o)"),
                Print("Vec3.x", "offsetof(Fixture_Vec3_o, fields.x)"),
                Print("Vec3.y", "offsetof(Fixture_Vec3_o, fields.y)"),
                Print("Vec3.z", "offsetof(Fixture_Vec3_o, fields.z)"),
                Print("class.static_fields", "offsetof(Fixture_Calc_c, static_fields)"),
                Print("class.rgctx_data", "offsetof(Fixture_Calc_c, rgctx_data)"),
                Print("class.typeHierarchy", "offsetof(Fixture_Calc_c, _2.typeHierarchy)"),
                Print("class.vtable", "offsetof(Fixture_Calc_c, vtable)"),
                Print("array.bounds", "offsetof(System_String_array, bounds)"),
                Print("array.max_length", "offsetof(System_String_array, max_length)"),
                Print("array.items", "offsetof(System_String_array, m_Items)"),
                Print("method.size", $"sizeof({methodInfo.Groups[1].Value})"),
                Print("method.rgctx_data", $"offsetof({methodInfo.Groups[1].Value}, rgctx_data)"),
            ]),
            forceIncludes: HeaderForceIncludes);

        AssertSame(unity, dumper, "fixture il2cpp.h vs IL2CPP output");
    }

    [Fact]
    public void Fixture_header_uses_v108_runtime_structs()
    {
        var h = File.ReadAllText(FixtureHeader());
        Assert.StartsWith(HeaderConstants.HeaderV108(false), h);
        Assert.DoesNotContain("Il2CppRuntimeInterfaceOffsetPair", h);
        Assert.Contains("struct __declspec(align(8)) Fixture_Calc_Fields {\n\tint32_t a;\n\tint64_t b;\n\tstruct System_String_o* c;\n};", h);
    }

    /// <summary>
    /// rgctx_data slot numbers as IL2CPP's generated code uses them: Lazy&lt;T&gt; has field-offset pairs (two definitions,
    /// one slot) before these methods, so a definition-indexed struct would put them at the wrong offsets.
    /// </summary>
    [Theory]
    [InlineData("CreateViaDefaultConstructor")]
    [InlineData("ViaConstructor")]
    [InlineData("ViaFactory")]
    public void Fixture_rgctx_slots_match_il2cpp_generated_cpp(string method)
    {
        var h = File.ReadAllText(FixtureHeader());
        var sample = FixtureDump.Get().Sample;
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(sample.Dir, "sample.json")));
        var output = Path.Combine(Path.GetDirectoryName(json.RootElement.GetProperty("pdb").GetString()!)!, "il2cppOutput");
        var slots = Directory.GetFiles(output, "Generics*.cpp")
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"Lazy_1_" + method + @"_m[0-9A-F]{40}\([^;]*il2cpp_rgctx_method\(il2cpp_codegen_method_rgctx\(method\), (\d+)\)\)"))
            .Select(m => m.Groups[1].Value)
            .Distinct()
            .ToArray();
        Assert.True(slots.Length == 1, $"Lazy<T>.{method}: rgctx slots in generated C++: [{string.Join(", ", slots)}]");

        var rgctx = Regex.Match(h, @"struct System_Lazy_T__RGCTXs \{\n(?:\t[^\n]*\n)*?\};");
        Assert.True(rgctx.Success, "System_Lazy_T__RGCTXs not in il2cpp.h");
        Assert.Contains($"\tMethodInfo* _{slots[0]}_System_Lazy_T__{method};\n", rgctx.Value);
    }
}
