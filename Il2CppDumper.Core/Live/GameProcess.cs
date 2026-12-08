using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Il2CppDumper.Live
{
    /// <summary>A running process opened for memory reading and writing (Win32, same user, no elevation).</summary>
    public sealed partial class GameProcess : ILiveProcess
    {
        private const uint ProcessVmRead = 0x0010;
        private const uint ProcessVmWrite = 0x0020;
        private const uint ProcessVmOperation = 0x0008;
        private const uint ProcessQueryInformation = 0x0400;
        private const uint MemCommit = 0x1000;
        private const uint MemPrivate = 0x20000;
        private const uint PageReadWrite = 0x04;
        private const uint PageGuard = 0x100;
        private const uint ListModules64Bit = 0x02;
        private const ushort ImageFileMachineUnknown = 0;
        private const uint StillActive = 259;

        private readonly IntPtr handle;

        private GameProcess(int pid, IntPtr handle)
        {
            Pid = pid;
            this.handle = handle;
        }

        public int Pid { get; }

        public static GameProcess Open(int pid)
        {
            var h = OpenProcess(ProcessVmRead | ProcessVmWrite | ProcessVmOperation | ProcessQueryInformation, false, (uint)pid);
            if (h == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            return new GameProcess(pid, h);
        }

        /// <summary>The full path of a process's executable, or null when it cannot be queried.</summary>
        public static string ExePathOf(int pid)
        {
            var h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, (uint)pid);
            if (h == IntPtr.Zero)
            {
                return null;
            }
            try
            {
                var buffer = new StringBuilder(1024);
                var size = buffer.Capacity;
                return QueryFullProcessImageNameW(h, 0, buffer, ref size) ? buffer.ToString(0, size) : null;
            }
            finally
            {
                CloseHandle(h);
            }
        }

        public bool Is64Bit
        {
            get
            {
                if (!IsWow64Process2(handle, out var processMachine, out _))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                return processMachine == ImageFileMachineUnknown && Environment.Is64BitOperatingSystem;
            }
        }

        public bool HasExited => !GetExitCodeProcess(handle, out var code) || code != StillActive;

        public unsafe bool TryRead(ulong address, Span<byte> buffer)
        {
            if (buffer.Length == 0)
            {
                return true;
            }
            fixed (byte* p = buffer)
            {
                return ReadProcessMemory(handle, (IntPtr)(long)address, (IntPtr)p, (IntPtr)buffer.Length, out var read) && (long)read == buffer.Length;
            }
        }

        public unsafe bool TryWrite(ulong address, ReadOnlySpan<byte> data)
        {
            fixed (byte* p = data)
            {
                return WriteProcessMemory(handle, (IntPtr)(long)address, (IntPtr)p, (IntPtr)data.Length, out var written) && (long)written == data.Length;
            }
        }

        public IReadOnlyList<MemoryRegion> Regions()
        {
            var list = new List<MemoryRegion>();
            ulong address = 0;
            var size = (IntPtr)Marshal.SizeOf<MemoryBasicInformation>();
            while (VirtualQueryEx(handle, (IntPtr)(long)address, out var info, size) != IntPtr.Zero)
            {
                var regionSize = (ulong)info.RegionSize;
                var protect = info.Protect & 0xFF;
                var readable = protect is 0x02 or 0x04 or 0x08 or 0x20 or 0x40 or 0x80; // READONLY, READWRITE, WRITECOPY, EXECUTE_*
                if (info.State == MemCommit && (info.Protect & PageGuard) == 0 && readable)
                {
                    var writable = protect is PageReadWrite or 0x08 or 0x40 or 0x80;
                    list.Add(new MemoryRegion((ulong)info.BaseAddress, regionSize, writable, info.Type == MemPrivate));
                }
                var next = (ulong)info.BaseAddress + regionSize;
                if (next <= address)
                {
                    break;
                }
                address = next;
            }
            return list;
        }

        public IReadOnlyList<ModuleInfo> Modules()
        {
            var modules = new IntPtr[1024];
            if (!EnumProcessModulesEx(handle, modules, modules.Length * IntPtr.Size, out var needed, ListModules64Bit))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            var count = Math.Min(needed / IntPtr.Size, modules.Length);
            var list = new List<ModuleInfo>(count);
            for (var i = 0; i < count; i++)
            {
                var path = new StringBuilder(1024);
                if (GetModuleFileNameExW(handle, modules[i], path, path.Capacity) == 0
                    || !GetModuleInformation(handle, modules[i], out var info, Marshal.SizeOf<ModuleInformation>()))
                {
                    continue;
                }
                var full = path.ToString();
                list.Add(new ModuleInfo(Path.GetFileName(full), (ulong)info.BaseOfDll, info.SizeOfImage, full));
            }
            return list;
        }

        public byte[] ModuleHeader(string moduleName, int size)
        {
            foreach (var m in Modules())
            {
                if (m.Name.Equals(moduleName, StringComparison.OrdinalIgnoreCase))
                {
                    return this.Bytes(m.Base, (int)Math.Min((uint)size, m.Size));
                }
            }
            return null;
        }

        public void Dispose() => CloseHandle(handle);

        // ---------------------------------------------------------------- Win32

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryBasicInformation
        {
            public IntPtr BaseAddress;
            public IntPtr AllocationBase;
            public uint AllocationProtect;
            public ushort PartitionId;
            public IntPtr RegionSize;
            public uint State;
            public uint Protect;
            public uint Type;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ModuleInformation
        {
            public IntPtr BaseOfDll;
            public uint SizeOfImage;
            public IntPtr EntryPoint;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, IntPtr buffer, IntPtr size, out IntPtr read);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool WriteProcessMemory(IntPtr process, IntPtr address, IntPtr buffer, IntPtr size, out IntPtr written);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr VirtualQueryEx(IntPtr process, IntPtr address, out MemoryBasicInformation info, IntPtr length);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool IsWow64Process2(IntPtr process, out ushort processMachine, out ushort nativeMachine);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetExitCodeProcess(IntPtr process, out uint exitCode);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder name, ref int size);

        [DllImport("psapi.dll", SetLastError = true)]
        private static extern bool EnumProcessModulesEx(IntPtr process, [Out] IntPtr[] modules, int size, out int needed, uint filter);

        [DllImport("psapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern uint GetModuleFileNameExW(IntPtr process, IntPtr module, StringBuilder name, int size);

        [DllImport("psapi.dll", SetLastError = true)]
        private static extern bool GetModuleInformation(IntPtr process, IntPtr module, out ModuleInformation info, int size);
    }
}
