using System.Diagnostics;
using System.Text;
using Il2CppDumper.Tests.Samples;

namespace Il2CppDumper.Tests.V108;

/// <summary>
/// Drives MSVC (cl) through vcvarsall. Tests that need it skip when no Visual C++ toolset is installed.
/// Prefers VS 2022 (Build Tools included); falls back to the newest install with the x86/x64 toolset.
/// </summary>
public static class Msvc
{
    private static readonly Lazy<string?> vcvarsall = new(FindVcvarsall);

    /// <summary>libil2cpp of the Unity editor the fixture is built with (see fixtures/build-fixture.ps1).</summary>
    public static string? LibIl2Cpp()
    {
        var dir = Environment.GetEnvironmentVariable("IL2CPP_LIBIL2CPP");
        if (string.IsNullOrEmpty(dir))
        {
            dir = @"C:\Program Files\Unity\Hub\Editor\6000.6.11f1\Editor\Data\il2cpp\libil2cpp";
        }
        return File.Exists(Path.Combine(dir, "il2cpp-class-internals.h")) ? dir : null;
    }

    public static string RequireLibIl2Cpp() =>
        LibIl2Cpp() ?? throw Skip("Unity 6000.6 libil2cpp not found (set IL2CPP_LIBIL2CPP)");

    private static Exception Skip(string reason)
    {
        Assert.Skip(reason);
        return new UnreachableException();
    }

    private static string? FindVcvarsall()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }
        var vswhere = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft Visual Studio", "Installer", "vswhere.exe");
        if (!File.Exists(vswhere))
        {
            return null;
        }
        foreach (var version in new[] { "[17.0,18.0)", "[17.0,)" })
        {
            var psi = new ProcessStartInfo(vswhere)
            {
                ArgumentList = { "-products", "*", "-version", version, "-requires", "Microsoft.VisualStudio.Component.VC.Tools.x86.x64", "-latest", "-property", "installationPath" },
                RedirectStandardOutput = true,
                UseShellExecute = false,
            };
            using var p = Process.Start(psi)!;
            var path = p.StandardOutput.ReadToEnd().Trim();
            p.WaitForExit();
            var bat = Path.Combine(path, "VC", "Auxiliary", "Build", "vcvarsall.bat");
            if (path.Length > 0 && File.Exists(bat))
            {
                return bat;
            }
        }
        return null;
    }

    /// <summary>Runs <paramref name="commandLine"/> (cl, link or a built exe) in <paramref name="dir"/> after vcvarsall <paramref name="arch"/>.</summary>
    public static CliResult Run(string arch, string dir, string commandLine)
    {
        var bat = vcvarsall.Value ?? throw Skip("MSVC (Visual Studio C++ build tools) not found");
        var script = Path.Combine(dir, $"run-{Guid.NewGuid():N}.cmd");
        File.WriteAllText(script, $"@echo off\r\ncall \"{bat}\" {arch} >nul 2>&1\r\ncd /d \"{dir}\"\r\n{commandLine}\r\n", Encoding.Default);
        var psi = new ProcessStartInfo("cmd.exe")
        {
            ArgumentList = { "/c", script },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = dir,
        };
        var sw = Stopwatch.StartNew();
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        p.WaitForExit();
        return new CliResult(p.ExitCode, stdout.Result, stderr.Result, sw.Elapsed);
    }

    /// <summary>
    /// Compiles and runs a C++ program that prints "key value" lines; returns them as a dictionary.
    /// <paramref name="forceIncludes"/> are passed as /FI (e.g. stdint.h for il2cpp.h, which relies on IDA's predefined types).
    /// </summary>
    public static Dictionary<string, long> RunProbe(string arch, string dir, string name, string source, IEnumerable<string>? includeDirs = null, IEnumerable<string>? forceIncludes = null)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, name + ".cpp"), source);
        var args = new StringBuilder($"cl /nologo /EHsc /std:c++17 /TP /W3 /wd4819 /Fe:{name}.exe /Fo:{name}.obj");
        foreach (var inc in includeDirs ?? [])
        {
            args.Append($" /I \"{inc}\"");
        }
        foreach (var fi in forceIncludes ?? [])
        {
            args.Append($" /FI{fi}");
        }
        args.Append($" {name}.cpp > {name}.build.log 2>&1 && .\\{name}.exe");
        var r = Run(arch, dir, args.ToString());
        var log = Path.Combine(dir, name + ".build.log");
        Assert.True(r.ExitCode == 0, $"{name} ({arch}) failed: exit {r.ExitCode}\n{(File.Exists(log) ? File.ReadAllText(log) : "")}\n{r.StdOut}\n{r.StdErr}");
        var result = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var line in r.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split(' ');
            if (parts.Length == 2 && long.TryParse(parts[1], out var v))
            {
                result[parts[0]] = v;
            }
        }
        return result;
    }
}
