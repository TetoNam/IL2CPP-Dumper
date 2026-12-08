using System.Runtime.InteropServices;

namespace Il2CppDumper.Tests.Samples;

/// <summary>Reads function symbol RVAs from a PDB with dbghelp.dll (ships with Windows).</summary>
public static class PdbSymbols
{
    private const ulong LoadBase = 0x10000000;
    private static readonly object gate = new();

    public static IReadOnlyDictionary<string, ulong> LoadRvas(string pdbPath, string dllPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("PDB symbols need dbghelp.dll (Windows)");
        }
        lock (gate) // dbghelp is single-threaded
        {
            var process = new IntPtr(0x5D1B); // any unique pseudo handle works for file-only use
            if (!SymInitializeW(process, Path.GetDirectoryName(pdbPath)!, false))
            {
                throw new InvalidOperationException($"SymInitialize failed: {Marshal.GetLastWin32Error()}");
            }
            try
            {
                var size = (uint)new FileInfo(dllPath).Length;
                var mod = SymLoadModuleExW(process, IntPtr.Zero, dllPath, null, LoadBase, size, IntPtr.Zero, 0);
                if (mod == 0)
                {
                    throw new InvalidOperationException($"SymLoadModuleEx failed: {Marshal.GetLastWin32Error()}");
                }
                var result = new Dictionary<string, ulong>(StringComparer.Ordinal);
                SymEnumSymbolsW(process, mod, "*", (info, _, _) =>
                {
                    // SYMBOL_INFOW: Address at 56, NameLen at 76, Name at 84 (x64 layout).
                    var address = (ulong)Marshal.ReadInt64(info, 56);
                    var nameLen = Marshal.ReadInt32(info, 76);
                    var name = Marshal.PtrToStringUni(info + 84, nameLen);
                    result.TryAdd(name, address - mod);
                    return true;
                }, IntPtr.Zero);
                return result;
            }
            finally
            {
                SymCleanup(process);
            }
        }
    }

    private delegate bool EnumCallback(IntPtr symbolInfo, uint symbolSize, IntPtr context);

    [DllImport("dbghelp.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SymInitializeW(IntPtr process, string searchPath, bool invadeProcess);

    [DllImport("dbghelp.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern ulong SymLoadModuleExW(IntPtr process, IntPtr file, string imageName, string? moduleName, ulong baseOfDll, uint dllSize, IntPtr data, uint flags);

    [DllImport("dbghelp.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SymEnumSymbolsW(IntPtr process, ulong baseOfDll, string mask, EnumCallback callback, IntPtr context);

    [DllImport("dbghelp.dll", SetLastError = true)]
    private static extern bool SymCleanup(IntPtr process);
}
