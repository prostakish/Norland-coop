using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Norland.ModLoader.Native;

/// <summary>
/// Handle to a running process with the rights needed for reading code,
/// writing a cave and patching a call instruction.
/// </summary>
public sealed class RemoteProcess : IDisposable
{
    private const uint ProcessVmOperation = 0x0008;
    private const uint ProcessVmRead = 0x0010;
    private const uint ProcessVmWrite = 0x0020;
    private const uint ProcessQueryInformation = 0x0400;

    private const uint MemCommit = 0x1000;
    private const uint MemReserve = 0x2000;
    private const uint MemRelease = 0x8000;
    private const uint PageExecuteReadWrite = 0x40;

    private IntPtr _handle;
    private Process? _process;

    private RemoteProcess(IntPtr handle, Process process, IntPtr moduleBase, int moduleSize)
    {
        _handle = handle;
        _process = process;
        Id = process.Id;
        Name = process.ProcessName;
        ModuleBase = moduleBase;
        ModuleSize = moduleSize;
    }

    public int Id { get; }

    public string Name { get; }

    public IntPtr ModuleBase { get; }

    public int ModuleSize { get; }

    public static RemoteProcess? Find(string processName)
    {
        Process[] processes = Process.GetProcessesByName(processName);

        if (processes.Length == 0)
        {
            return null;
        }

        Process process = processes[0];
        return Open(process);
    }

    public static RemoteProcess Open(int processId)
    {
        return Open(Process.GetProcessById(processId));
    }

    private static RemoteProcess Open(Process process)
    {
        try
        {
            uint access = ProcessVmOperation | ProcessVmRead | ProcessVmWrite | ProcessQueryInformation;
            IntPtr handle = OpenProcess(access, false, process.Id);

            if (handle == IntPtr.Zero)
            {
                int code = Marshal.GetLastWin32Error();
                throw new InvalidOperationException(
                    $"Cannot open {process.ProcessName} (pid {process.Id}): " +
                    $"{new Win32Exception(code).Message}. Run the tool as administrator.");
            }

            ProcessModule? module = process.MainModule;

            if (module is null)
            {
                CloseHandle(handle);
                throw new InvalidOperationException("Cannot read the main module of the process.");
            }

            return new RemoteProcess(handle, process, module.BaseAddress, module.ModuleMemorySize);
        }
        catch
        {
            process.Dispose();
            throw;
        }
    }

    public bool HasExited
    {
        get
        {
            try
            {
                return _process?.HasExited ?? true;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
        }
    }

    public IntPtr AddressOf(uint rva)
    {
        return (IntPtr)(ModuleBase.ToInt64() + rva);
    }

    public byte[] Read(IntPtr address, int size)
    {
        byte[] buffer = new byte[size];
        UIntPtr read;

        if (!ReadProcessMemory(_handle, address, buffer, (UIntPtr)(uint)size, out read) || (int)read != size)
        {
            throw Failure("read", address, size);
        }

        return buffer;
    }

    public long ReadInt64(IntPtr address)
    {
        return BinaryPrimitives.ReadInt64LittleEndian(Read(address, 8));
    }

    /// <summary>
    /// Writes code and flushes the instruction cache, restoring page protection afterwards.
    /// </summary>
    public void WriteCode(IntPtr address, byte[] data)
    {
        UIntPtr written;

        if (!VirtualProtectEx(_handle, address, (UIntPtr)(uint)data.Length, PageExecuteReadWrite, out uint previous))
        {
            throw Failure("protect", address, data.Length);
        }

        try
        {
            if (!WriteProcessMemory(_handle, address, data, (UIntPtr)(uint)data.Length, out written)
                || (int)written != data.Length)
            {
                throw Failure("write", address, data.Length);
            }

            FlushInstructionCache(_handle, address, (UIntPtr)(uint)data.Length);
        }
        finally
        {
            VirtualProtectEx(_handle, address, (UIntPtr)(uint)data.Length, previous, out _);
        }
    }

    /// <summary>
    /// Reserves executable memory within reach of a rel32 jump from <paramref name="nearAddress"/>.
    /// </summary>
    public IntPtr AllocateNear(long nearAddress, int size)
    {
        IntPtr direct = VirtualAllocEx(
            _handle,
            (IntPtr)nearAddress,
            (UIntPtr)(uint)size,
            MemCommit | MemReserve,
            PageExecuteReadWrite);

        if (direct != IntPtr.Zero && IsReachable(direct.ToInt64(), nearAddress))
        {
            return direct;
        }

        if (direct != IntPtr.Zero)
        {
            VirtualFreeEx(_handle, direct, UIntPtr.Zero, MemRelease);
        }

        for (long step = 0x10000; step <= 0x10000000L; step += 0x10000)
        {
            IntPtr found = TryNear(nearAddress + step, size);

            if (found == IntPtr.Zero)
            {
                found = TryNear(nearAddress - step, size);
            }

            if (found != IntPtr.Zero)
            {
                return found;
            }
        }

        for (long step = 0x2000000; step <= 0x70000000L; step += 0x2000000)
        {
            IntPtr found = TryNear(nearAddress + step, size);

            if (found == IntPtr.Zero)
            {
                found = TryNear(nearAddress - step, size);
            }

            if (found != IntPtr.Zero)
            {
                return found;
            }
        }

        return IntPtr.Zero;
    }

    public void Free(IntPtr address)
    {
        if (address != IntPtr.Zero)
        {
            VirtualFreeEx(_handle, address, UIntPtr.Zero, MemRelease);
        }
    }

    public void Dispose()
    {
        if (_handle != IntPtr.Zero)
        {
            CloseHandle(_handle);
            _handle = IntPtr.Zero;
        }

        _process?.Dispose();
        _process = null;
    }

    private IntPtr TryNear(long candidate, int size)
    {
        if (candidate < 0x10000)
        {
            return IntPtr.Zero;
        }

        IntPtr address = VirtualAllocEx(
            _handle,
            (IntPtr)candidate,
            (UIntPtr)(uint)size,
            MemCommit | MemReserve,
            PageExecuteReadWrite);

        if (address != IntPtr.Zero && IsReachable(address.ToInt64(), candidate))
        {
            return address;
        }

        if (address != IntPtr.Zero)
        {
            VirtualFreeEx(_handle, address, UIntPtr.Zero, MemRelease);
        }

        return IntPtr.Zero;
    }

    private static bool IsReachable(long target, long origin)
    {
        long delta = target - origin;

        return delta >= int.MinValue && delta <= int.MaxValue;
    }

    private InvalidOperationException Failure(string operation, IntPtr address, int size)
    {
        int code = Marshal.GetLastWin32Error();

        return new InvalidOperationException(
            $"Cannot {operation} {size} bytes at 0x{address.ToInt64():X} in {Name} (pid {Id}): " +
            new Win32Exception(code).Message);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAllocEx(
        IntPtr process,
        IntPtr address,
        UIntPtr size,
        uint type,
        uint protect);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualFreeEx(IntPtr process, IntPtr address, UIntPtr size, uint type);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadProcessMemory(
        IntPtr process,
        IntPtr address,
        [Out] byte[] buffer,
        UIntPtr size,
        out UIntPtr read);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualProtectEx(
        IntPtr process,
        IntPtr address,
        UIntPtr size,
        uint protect,
        out uint previous);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteProcessMemory(
        IntPtr process,
        IntPtr address,
        byte[] buffer,
        UIntPtr size,
        out UIntPtr written);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
}

/// <summary>
/// Stops every thread of a process while code is written, then resumes them.
/// </summary>
public static class ThreadFreezer
{
    private const uint SnapshotThreads = 0x0004;
    private const uint ThreadSuspendResume = 0x0002;
    private const uint InvalidResult = 0xFFFFFFFF;

    public static void Freeze(int processId, Action action)
    {
        var handles = new List<IntPtr>();
        IntPtr snapshot = CreateToolhelp32Snapshot(SnapshotThreads, 0);

        if (snapshot != IntPtr.Zero && snapshot != new IntPtr(-1))
        {
            var entry = new ThreadEntry { Size = (uint)Marshal.SizeOf<ThreadEntry>() };

            if (Thread32First(snapshot, ref entry))
            {
                do
                {
                    if (entry.OwnerProcessId != (uint)processId)
                    {
                        continue;
                    }

                    IntPtr thread = OpenThread(ThreadSuspendResume, false, entry.ThreadId);

                    if (thread == IntPtr.Zero)
                    {
                        continue;
                    }

                    if (SuspendThread(thread) != InvalidResult)
                    {
                        handles.Add(thread);
                    }
                    else
                    {
                        CloseHandle(thread);
                    }
                }
                while (Thread32Next(snapshot, ref entry));
            }

            CloseHandle(snapshot);
        }

        try
        {
            action();
        }
        finally
        {
            foreach (IntPtr thread in handles)
            {
                ResumeThread(thread);
                CloseHandle(thread);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ThreadEntry
    {
        public uint Size;

        public uint Usage;

        public uint ThreadId;

        public uint OwnerProcessId;

        public int BasePriority;

        public int DeltaPriority;

        public uint Flags;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool Thread32First(IntPtr snapshot, ref ThreadEntry entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool Thread32Next(IntPtr snapshot, ref ThreadEntry entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenThread(uint access, bool inherit, uint threadId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SuspendThread(IntPtr thread);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(IntPtr thread);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
