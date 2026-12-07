namespace Norland.ModLoader.Native;

/// <summary>
/// Copies the first whole instructions of a function so a detour can run them
/// and jump back. Only position-independent prologue instructions are accepted.
/// </summary>
public static class Prologue
{
    public const int MinimumLength = 5;
    public const int MaximumLength = 20;

    public static byte[] CopyPrefix(ReadOnlySpan<byte> code, out int length)
    {
        var buffer = code.ToArray();
        int total = 0;

        while (total < MinimumLength)
        {
            int size = InstructionSize(buffer, total);

            if (size <= 0)
            {
                throw new InvalidOperationException(
                    "Cannot relocate the function prologue automatically. The first instructions are not a supported pattern.");
            }

            total += size;

            if (total > MaximumLength || total > buffer.Length)
            {
                throw new InvalidOperationException("The function prologue is too long to relocate.");
            }
        }

        length = total;
        return buffer.AsSpan(0, total).ToArray();
    }

    private static int InstructionSize(byte[] code, int at)
    {
        int i = at;

        if (i >= code.Length)
        {
            return 0;
        }

        if (code[i] >= 0x40 && code[i] <= 0x4F)
        {
            i++;
        }

        if (i >= code.Length)
        {
            return 0;
        }

        byte opcode = code[i++];

        switch (opcode)
        {
            case >= 0x50 and <= 0x57:
            case 0x90:
            case 0xC3:
            case 0xCC:
                return i - at;

            case 0x89:
            case 0x8B:
            case 0x8D:
            {
                int modrm = ModRmSize(code, i);
                return modrm <= 0 ? 0 : i - at + modrm;
            }

            case 0x83:
            {
                int modrm = ModRmSize(code, i);
                return modrm <= 0 ? 0 : i - at + modrm + 1;
            }

            case 0x81:
            {
                int modrm = ModRmSize(code, i);
                return modrm <= 0 ? 0 : i - at + modrm + 4;
            }

            default:
                return 0;
        }
    }

    private static int ModRmSize(byte[] code, int at)
    {
        if (at >= code.Length)
        {
            return 0;
        }

        byte modrm = code[at];
        int mod = modrm >> 6;
        int rm = modrm & 7;
        int size = 1;

        if (mod != 3 && rm == 4)
        {
            if (at + 1 >= code.Length)
            {
                return 0;
            }

            byte sib = code[at + 1];
            int baseRegister = sib & 7;
            size++;

            if (mod == 0 && baseRegister == 5)
            {
                return size + 4;
            }
        }

        if (mod == 0)
        {
            return rm == 5 ? 0 : size;
        }

        return mod == 1 ? size + 1 : size + 4;
    }
}
