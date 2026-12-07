using System.Buffers.Binary;

namespace Norland.ModLoader.Native;

public static class CodeScan
{
    /// <summary>
    /// Returns addresses of direct <c>call rel32</c> instructions that target the given RVA.
    /// </summary>
    public static IReadOnlyList<uint> FindDirectCalls(PeImage image, uint targetRva)
    {
        PeSection? text = image.FindSection(".text");

        if (text is null)
        {
            return Array.Empty<uint>();
        }

        int length = (int)Math.Min(text.SizeOfRawData, text.VirtualSize);
        ReadOnlySpan<byte> raw = image.RawBytes(text.VirtualAddress, length);
        var sites = new List<uint>();

        for (int at = 0; at + 5 <= raw.Length; at++)
        {
            if (raw[at] != 0xE8)
            {
                continue;
            }

            int relative = BinaryPrimitives.ReadInt32LittleEndian(raw.Slice(at + 1, 4));
            uint site = text.VirtualAddress + (uint)at;
            long target = (long)site + 5 + relative;

            if (target == targetRva)
            {
                sites.Add(site);
            }
        }

        return sites;
    }
}
