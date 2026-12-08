using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Il2CppDumper.Game;

namespace Il2CppDumper.Live
{
    /// <param name="Process">Null when not attached (see <paramref name="Error"/>; both null = the user cancelled the choice).</param>
    public sealed record AttachResult(ILiveProcess Process, string Error);

    /// <summary>Finds and opens the opened game's running process, refusing anything that is not exactly that game.</summary>
    public static class LiveAttach
    {
        public const string NotRunning = "게임이 실행 중이 아닙니다. 게임을 켠 뒤 다시 연결하세요.";
        public const string Protected = "이 게임에는 보호 장치가 있어 연결하지 않습니다. 이 도구는 보호를 우회하지 않습니다.";
        public const string DifferentBinary = "실행 중인 게임이 분석한 파일과 다릅니다(게임이 업데이트되었으면 GUI에서 게임을 다시 여세요).";
        public const string Not64Bit = "64비트 게임만 지원합니다";
        public const string GameAssembly = "GameAssembly.dll";

        private static readonly string[] AntiCheat = ["EasyAntiCheat", "BEClient", "BattlEye", "GameGuard", "npggNT", "xigncode", "vgk", "nProtect"];

        /// <summary>&lt;game root&gt;\&lt;data folder without "_Data"&gt;.exe, or null.</summary>
        public static string ExePath(GameLocation game)
        {
            if (game.DataFolderName is not { } data || !data.EndsWith("_Data", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            var exe = Path.Combine(game.Root, data[..^5] + ".exe");
            return File.Exists(exe) ? exe : null;
        }

        /// <param name="analysed">The GameAssembly.dll header the GUI analysed when the game was opened.</param>
        /// <param name="choose">Picks one of several matching process ids, or null to cancel.</param>
        public static AttachResult Attach(GameLocation game, PeIdentity analysed, Func<IReadOnlyList<int>, int?> choose,
            Func<IEnumerable<(int Pid, string Path)>> processes = null, Func<int, ILiveProcess> open = null)
        {
            processes ??= RunningProcesses;
            open ??= pid => GameProcess.Open(pid);
            var exe = ExePath(game);
            if (exe == null)
            {
                return new AttachResult(null, NotRunning);
            }
            var full = Path.GetFullPath(exe);
            var matches = processes().Where(p => p.Path != null && string.Equals(Path.GetFullPath(p.Path), full, StringComparison.OrdinalIgnoreCase))
                .Select(p => p.Pid).ToList();
            if (matches.Count == 0)
            {
                return new AttachResult(null, NotRunning);
            }
            var pid = matches.Count == 1 ? matches[0] : choose(matches);
            if (pid is not { } chosen)
            {
                return new AttachResult(null, null);
            }

            ILiveProcess process;
            try
            {
                process = open(chosen);
            }
            catch (Win32Exception e)
            {
                return new AttachResult(null, $"게임에 연결하지 못했습니다: {e.Message}");
            }
            var error = Check(process, analysed);
            if (error != null)
            {
                process.Dispose();
                return new AttachResult(null, error);
            }
            return new AttachResult(process, null);
        }

        private static string Check(ILiveProcess process, PeIdentity analysed)
        {
            if (!process.Is64Bit)
            {
                return Not64Bit;
            }
            var modules = process.Modules();
            if (modules.Any(m => AntiCheat.Any(a => m.Name.StartsWith(a, StringComparison.OrdinalIgnoreCase))))
            {
                return Protected;
            }
            var header = process.ModuleHeader(GameAssembly, 4096);
            if (header == null || !PeIdentity.Of(header).SameCode(analysed))
            {
                return DifferentBinary;
            }
            return null;
        }

        private static IEnumerable<(int, string)> RunningProcesses()
        {
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    yield return (p.Id, GameProcess.ExePathOf(p.Id));
                }
            }
        }
    }
}
