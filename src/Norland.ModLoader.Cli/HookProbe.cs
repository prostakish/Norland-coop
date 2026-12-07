using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Norland.ModLoader.Cli;

/// <summary>
/// Internal test loop for the native hook. It allocates a page with machine
/// code: a caller keeps calling a small target with fixed arguments in
/// rcx, rdx, r8 and r9. SelfTest starts it as a child process, hooks the call
/// from another process and checks the counter and the captured arguments.
/// </summary>
internal static class HookProbe
{
    private const uint MemCommit = 0x1000;
    private const uint MemReserve = 0x2000;
    private const uint PageExecuteReadWrite = 0x40;
    private const int TargetOffset = 0x100;
    private const int CallOffset = 0x16;

    public static int Run()
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("error: the hook probe only runs on Windows.");
            return 2;
        }

        IntPtr block = VirtualAlloc(IntPtr.Zero, 0x1000, MemCommit | MemReserve, PageExecuteReadWrite);

        if (block == IntPtr.Zero)
        {
            Console.Error.WriteLine("error: cannot allocate executable memory.");
            return 1;
        }

        IntPtr target = (IntPtr)(block.ToInt64() + TargetOffset);

        // Five nops and a ret. The prologue reader can relocate the nops and
        // the target still returns cleanly, so both hook modes can be tested.
        byte[] targetCode = { 0x90, 0x90, 0x90, 0x90, 0x90, 0xC3 };
        Marshal.Copy(targetCode, 0, target, targetCode.Length);

        byte[] caller = BuildCaller(block, target);
        Marshal.Copy(caller, 0, block, caller.Length);

        Console.WriteLine($"pid={Environment.ProcessId}");
        Console.WriteLine($"target=0x{target.ToInt64():X}");
        Console.WriteLine($"site=0x{(block.ToInt64() + CallOffset):X}");
        Console.Out.Flush();

        try
        {
            var loop = Marshal.GetDelegateForFunctionPointer<Action>(block);
            loop();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("probe stopped: " + ex.Message);
            return 1;
        }

        return 0;
    }

    private static byte[] BuildCaller(IntPtr block, IntPtr target)
    {
        byte[] code = new byte[CallOffset + 7];
        int at = 0;

        // mov ecx, 7
        code[at++] = 0xB9;
        BinaryPrimitives.WriteInt32LittleEndian(code.AsSpan(at), 7);
        at += 4;

        // mov edx, 9
        code[at++] = 0xBA;
        BinaryPrimitives.WriteInt32LittleEndian(code.AsSpan(at), 9);
        at += 4;

        // mov r8d, 11
        code[at++] = 0x41;
        code[at++] = 0xB8;
        BinaryPrimitives.WriteInt32LittleEndian(code.AsSpan(at), 11);
        at += 4;

        // mov r9d, 13
        code[at++] = 0x41;
        code[at++] = 0xB9;
        BinaryPrimitives.WriteInt32LittleEndian(code.AsSpan(at), 13);
        at += 4;

        if (at != CallOffset)
        {
            throw new InvalidOperationException("Unexpected probe layout.");
        }

        // call target
        code[at++] = 0xE8;
        int call = (int)(target.ToInt64() - (block.ToInt64() + at + 4));
        BinaryPrimitives.WriteInt32LittleEndian(code.AsSpan(at), call);
        at += 4;

        // jmp block
        code[at++] = 0xEB;
        sbyte back = (sbyte)(block.ToInt64() - (block.ToInt64() + at + 1));
        code[at++] = (byte)back;

        return code;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint type, uint protect);
}
