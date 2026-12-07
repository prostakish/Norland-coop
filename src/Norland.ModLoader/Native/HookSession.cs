using System.Buffers.Binary;

namespace Norland.ModLoader.Native;

/// <summary>
/// Redirects calls to a function into a small cave that counts hits and
/// keeps the first four integer arguments. Call sites are redirected with a
/// relative call, entries with a relative jump.
/// </summary>
public sealed class HookSession : IDisposable
{
    private const int CaveSize = 128;
    private const int CounterOffset = 64;
    private const int ArgumentsOffset = 72;
    private const int ArgumentCount = 4;

    private readonly RemoteProcess _process;
    private readonly IntPtr _site;
    private readonly IntPtr _cave;
    private readonly byte[] _original;
    private bool _installed;

    private HookSession(RemoteProcess process, IntPtr site, IntPtr cave, byte[] original)
    {
        _process = process;
        _site = site;
        _cave = cave;
        _original = original;
        _installed = true;
    }

    public IntPtr Site => _site;

    public IntPtr Cave => _cave;

    public long Count => _process.ReadInt64((IntPtr)(_cave.ToInt64() + CounterOffset));

    /// <summary>
    /// Last seen value of an integer argument register:
    /// 0 = rcx, 1 = rdx, 2 = r8, 3 = r9.
    /// </summary>
    public long Argument(int index)
    {
        if ((uint)index >= ArgumentCount)
        {
            throw new ArgumentOutOfRangeException(nameof(index), "Only the first four integer arguments are captured.");
        }

        return _process.ReadInt64((IntPtr)(_cave.ToInt64() + ArgumentsOffset + (index * 8)));
    }

    public long[] Arguments()
    {
        var values = new long[ArgumentCount];

        for (int i = 0; i < ArgumentCount; i++)
        {
            values[i] = Argument(i);
        }

        return values;
    }

    public static HookSession Install(RemoteProcess process, HookCandidate candidate)
    {
        return InstallAt(
            process,
            process.AddressOf(candidate.CallSiteRva),
            process.AddressOf(candidate.TargetRva));
    }

    /// <summary>
    /// Redirects one direct call, leaving the target function untouched.
    /// </summary>
    public static HookSession InstallAt(RemoteProcess process, IntPtr site, IntPtr target)
    {
        byte[] original = process.Read(site, 5);

        if (original[0] != 0xE8)
        {
            throw new InvalidOperationException(
                $"Call site 0x{site.ToInt64():X} is not a direct call in this build.");
        }

        long reaches = site.ToInt64() + 5 + BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(1));

        if (reaches != target.ToInt64())
        {
            throw new InvalidOperationException(
                "Call site does not point to the expected function. The game build differs from the executable on disk.");
        }

        IntPtr cave = process.AllocateNear(site.ToInt64(), CaveSize);

        if (cave == IntPtr.Zero)
        {
            throw new InvalidOperationException("Cannot reserve executable memory near the call site.");
        }

        try
        {
            process.WriteCode(cave, BuildCallCave(cave, target));
            byte[] patch = BuildRelative(0xE8, site, cave);

            ThreadFreezer.Freeze(process.Id, () => process.WriteCode(site, patch));
        }
        catch
        {
            process.Free(cave);
            throw;
        }

        return new HookSession(process, site, cave, original);
    }

    /// <summary>
    /// Replaces the first instruction of a function with a jump into the cave.
    /// This also catches indirect calls made by the engine.
    /// </summary>
    public static HookSession InstallEntry(RemoteProcess process, uint targetRva)
    {
        return InstallEntryAt(process, process.AddressOf(targetRva));
    }

    public static HookSession InstallEntryAt(RemoteProcess process, IntPtr target)
    {
        byte[] head = process.Read(target, 24);
        byte[] prefix = Prologue.CopyPrefix(head, out int length);
        byte[] original = head.AsSpan(0, 5).ToArray();
        IntPtr cave = process.AllocateNear(target.ToInt64(), CaveSize);

        if (cave == IntPtr.Zero)
        {
            throw new InvalidOperationException("Cannot reserve executable memory near the function.");
        }

        try
        {
            process.WriteCode(cave, BuildEntryCave(cave, target, prefix, length));
            byte[] patch = BuildRelative(0xE9, target, cave);

            ThreadFreezer.Freeze(process.Id, () => process.WriteCode(target, patch));
        }
        catch
        {
            process.Free(cave);
            throw;
        }

        return new HookSession(process, target, cave, original);
    }

    /// <summary>
    /// Puts the original bytes back but keeps the cave so the counter can still be read.
    /// </summary>
    public void Restore()
    {
        if (!_installed)
        {
            return;
        }

        _installed = false;

        if (!_process.HasExited)
        {
            try
            {
                ThreadFreezer.Freeze(_process.Id, () => _process.WriteCode(_site, _original));
            }
            catch (InvalidOperationException) when (_process.HasExited)
            {
            }
        }
    }

    public void Dispose()
    {
        try
        {
            Restore();
        }
        finally
        {
            _process.Free(_cave);
        }
    }

    private static byte[] BuildCallCave(IntPtr cave, IntPtr target)
    {
        byte[] code = new byte[CaveSize];
        int at = 0;

        // mov [rip + args], rcx; rdx; r8; r9
        AppendArguments(code, ref at);

        // inc qword ptr [rip + (counter - next)]
        WriteRip(code, ref at, 0x48, 0xFF, 0x05, CounterOffset);

        // jmp target
        code[at++] = 0xE9;
        WriteRelative(code, ref at, cave, target);

        Pad(code, at);

        return code;
    }

    private static byte[] BuildEntryCave(IntPtr cave, IntPtr target, byte[] prefix, int length)
    {
        byte[] code = new byte[CaveSize];
        int at = 0;

        // Arguments are saved before the relocated prologue can change them.
        AppendArguments(code, ref at);
        WriteRip(code, ref at, 0x48, 0xFF, 0x05, CounterOffset);

        // copied prologue
        Array.Copy(prefix, 0, code, at, length);
        at += length;

        // jmp target + length
        code[at++] = 0xE9;

        if (at + 4 > CounterOffset)
        {
            throw new InvalidOperationException("The function prologue is too long for the cave.");
        }

        WriteRelative(code, ref at, cave, (IntPtr)(target.ToInt64() + length));

        Pad(code, at);

        return code;
    }

    private static void AppendArguments(byte[] code, ref int at)
    {
        // mov qword ptr [rip + offset], rcx / rdx / r8 / r9
        WriteRip(code, ref at, 0x48, 0x89, 0x0D, ArgumentsOffset);
        WriteRip(code, ref at, 0x48, 0x89, 0x15, ArgumentsOffset + 8);
        WriteRip(code, ref at, 0x4C, 0x89, 0x05, ArgumentsOffset + 16);
        WriteRip(code, ref at, 0x4C, 0x89, 0x0D, ArgumentsOffset + 24);
    }

    /// <summary>
    /// Appends a seven byte instruction that addresses a cave slot through RIP.
    /// </summary>
    private static void WriteRip(byte[] code, ref int at, byte rex, byte opcode, byte modRm, int targetOffset)
    {
        int start = at;
        code[at++] = rex;
        code[at++] = opcode;
        code[at++] = modRm;

        int displacement = targetOffset - (start + 7);
        BinaryPrimitives.WriteInt32LittleEndian(code.AsSpan(at), displacement);
        at += 4;
    }

    private static void WriteRelative(byte[] code, ref int at, IntPtr cave, IntPtr destination)
    {
        int jumpAt = at;
        at += 4;

        long relative = destination.ToInt64() - (cave.ToInt64() + at);

        if (relative < int.MinValue || relative > int.MaxValue)
        {
            throw new InvalidOperationException("Target function is out of reach for a relative jump.");
        }

        BinaryPrimitives.WriteInt32LittleEndian(code.AsSpan(jumpAt), (int)relative);
    }

    private static byte[] BuildRelative(byte opcode, IntPtr site, IntPtr destination)
    {
        byte[] patch = new byte[5];
        patch[0] = opcode;
        long relative = destination.ToInt64() - (site.ToInt64() + 5);

        if (relative < int.MinValue || relative > int.MaxValue)
        {
            throw new InvalidOperationException("Cave is out of reach for a relative jump.");
        }

        BinaryPrimitives.WriteInt32LittleEndian(patch.AsSpan(1), (int)relative);
        return patch;
    }

    private static void Pad(byte[] code, int from)
    {
        for (int i = from; i < CounterOffset; i++)
        {
            code[i] = 0xCC;
        }
    }
}
