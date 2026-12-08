using System.Diagnostics;
using System.Text;

namespace Il2CppDumper.Tests.Samples;

public sealed record CliResult(int ExitCode, string StdOut, string StdErr, TimeSpan Elapsed);

/// <summary>Runs the built Il2CppDumper as a separate process with stdin redirected and closed.</summary>
public static class CliRunner
{
    public const int TimedOut = -999;

    public static CliResult Run(TimeSpan timeout, params string[] args)
    {
        var dll = typeof(Il2CppDumper.Program).Assembly.Location; // the CLI exe, not the engine library
        var exe = Path.ChangeExtension(dll, ".exe");
        var psi = OperatingSystem.IsWindows() && File.Exists(exe)
            ? new ProcessStartInfo(exe)
            : new ProcessStartInfo("dotnet") { ArgumentList = { dll } };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }
        psi.RedirectStandardInput = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.StandardOutputEncoding = Encoding.UTF8;
        psi.StandardErrorEncoding = Encoding.UTF8;
        psi.UseShellExecute = false;

        var sw = Stopwatch.StartNew();
        using var p = Process.Start(psi)!;
        p.StandardInput.Close();
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeout))
        {
            p.Kill(entireProcessTree: true);
            p.WaitForExit();
            return new CliResult(TimedOut, stdout.Result, stderr.Result, sw.Elapsed);
        }
        p.WaitForExit();
        return new CliResult(p.ExitCode, stdout.Result, stderr.Result, sw.Elapsed);
    }
}
