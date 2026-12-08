using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Il2CppDumper.Game;

namespace Il2CppDumper
{
    internal sealed record RunOutcome(int ExitCode, bool DumpAttempted);

    class Program
    {
        public const int ExitOk = 0;
        public const int ExitDumpFailed = 1;
        public const int ExitUsage = 2;

        private static Config config;

        [STAThread]
        static int Main(string[] args)
        {
            var outcome = Run(args);
            // Like the original: wait only after a dump was attempted (not on help or usage errors).
            if (outcome.DumpAttempted && config.RequireAnyKey && !Console.IsInputRedirected)
            {
                Console.WriteLine("Press any key to exit...");
                Console.ReadKey(true);
            }
            return outcome.ExitCode;
        }

        internal static RunOutcome Run(string[] args)
        {
            config ??= JsonSerializer.Deserialize<Config>(File.ReadAllText(AppDomain.CurrentDomain.BaseDirectory + @"config.json"));
            string il2cppPath = null;
            string metadataPath = null;
            string outputDir = null;

            if (args.Length == 1)
            {
                if (args[0] == "-h" || args[0] == "--help" || args[0] == "/?" || args[0] == "/h")
                {
                    ShowHelp();
                    return new RunOutcome(ExitOk, false);
                }
            }
            if (args.Length > 3)
            {
                ShowHelp();
                return new RunOutcome(ExitUsage, false);
            }
            if (args.Length > 1)
            {
                for (var i = 0; i < args.Length; i++)
                {
                    var arg = args[i];
                    if (File.Exists(arg))
                    {
                        if (ReadMagic(arg) == 0xFAB11BAF)
                        {
                            metadataPath = arg;
                        }
                        else
                        {
                            il2cppPath = arg;
                        }
                    }
                    else if (Directory.Exists(arg) || i == 2)
                    {
                        // The third argument is the output directory; create it when missing.
                        Directory.CreateDirectory(arg);
                        outputDir = Path.GetFullPath(arg).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    }
                    else
                    {
                        Console.WriteLine($"ERROR: File not found: {arg}");
                        return new RunOutcome(ExitUsage, false);
                    }
                }
            }
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && args.Length < 2 && !Console.IsInputRedirected)
            {
                if (il2cppPath == null)
                {
                    var ofd = new OpenFileDialog
                    {
                        Filter = "Il2Cpp binary file|*.*"
                    };
                    if (ofd.ShowDialog())
                    {
                        il2cppPath = ofd.FileName;
                        ofd.Filter = "global-metadata|global-metadata.dat";
                        if (ofd.ShowDialog())
                        {
                            metadataPath = ofd.FileName;
                        }
                        else
                        {
                            return new RunOutcome(ExitUsage, false);
                        }
                    }
                    else
                    {
                        return new RunOutcome(ExitUsage, false);
                    }
                }
            }
            if (il2cppPath == null)
            {
                ShowHelp();
                return new RunOutcome(ExitUsage, false);
            }
            if (metadataPath == null)
            {
                Console.WriteLine($"ERROR: Metadata file not found or encrypted.");
                return new RunOutcome(ExitDumpFailed, false);
            }
            if (outputDir == null)
            {
                // Default: next to the game binary (not the program folder), see OutputLocation.
                outputDir = OutputLocation.DefaultFor(il2cppPath);
                try
                {
                    Directory.CreateDirectory(outputDir);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    Console.WriteLine($"ERROR: Cannot create output folder {outputDir}: {e.Message}");
                    Console.WriteLine("Pass an output folder as the third argument.");
                    return new RunOutcome(ExitDumpFailed, true); // true: keep the window open so the message can be read
                }
            }
            var result = DumpPipeline.Run(new DumpOptions(il2cppPath, metadataPath, outputDir, config, CreatePrompts()));
            return new RunOutcome(result.Success ? ExitOk : ExitDumpFailed, true);
        }

                /// <summary>Prompts used by the CLI. Piped answers are honored; end of input never blocks.</summary>
        internal static IDumpPrompts CreatePrompts() => new ConsolePrompts();

private static uint ReadMagic(string path)
        {
            using var fs = File.OpenRead(path);
            var buf = new byte[4];
            return fs.Read(buf, 0, 4) == 4 ? BitConverter.ToUInt32(buf, 0) : 0;
        }

        static void ShowHelp()
        {
            Console.WriteLine($"usage: {AppDomain.CurrentDomain.FriendlyName} <executable-file> <global-metadata> [output-directory]  (default: Il2CppDumper_output next to the executable file)");
        }
    }
}
