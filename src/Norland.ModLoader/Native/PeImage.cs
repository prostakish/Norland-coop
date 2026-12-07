using System.Buffers.Binary;

namespace Norland.ModLoader.Native;

public sealed class PeSection
{
    public required string Name { get; init; }

    public required uint VirtualAddress { get; init; }

    public required uint VirtualSize { get; init; }

    public required uint PointerToRawData { get; init; }

    public required uint SizeOfRawData { get; init; }

    public bool Contains(uint rva)
    {
        uint span = Math.Max(VirtualSize, SizeOfRawData);
        return rva >= VirtualAddress && rva < VirtualAddress + span;
    }
}

public sealed class PeImage
{
    private readonly byte[] _data;

    private PeImage(byte[] data, ulong imageBase, bool is64Bit, List<PeSection> sections)
    {
        _data = data;
        ImageBase = imageBase;
        Is64Bit = is64Bit;
        Sections = sections;
    }

    public ulong ImageBase { get; }

    public bool Is64Bit { get; }

    public IReadOnlyList<PeSection> Sections { get; }

    public ReadOnlySpan<byte> Data => _data;

    public static PeImage Load(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        return Parse(data);
    }

    public static PeImage Parse(byte[] data)
    {
        if (data.Length < 0x40 || data[0] != 'M' || data[1] != 'Z')
        {
            throw new InvalidDataException("Not a PE file: missing MZ signature.");
        }

        int peOffset = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(0x3C));

        if (peOffset < 0 || peOffset + 24 > data.Length)
        {
            throw new InvalidDataException("Not a PE file: bad header offset.");
        }

        if (data[peOffset] != 'P' || data[peOffset + 1] != 'E' || data[peOffset + 2] != 0 || data[peOffset + 3] != 0)
        {
            throw new InvalidDataException("Not a PE file: missing PE signature.");
        }

        int coff = peOffset + 4;
        int sectionCount = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(coff + 2));
        int optionalSize = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(coff + 16));

        int optional = coff + 20;
        ushort magic = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(optional));

        ulong imageBase;
        bool is64Bit;

        if (magic == 0x20B)
        {
            imageBase = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(optional + 24));
            is64Bit = true;
        }
        else if (magic == 0x10B)
        {
            imageBase = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(optional + 28));
            is64Bit = false;
        }
        else
        {
            throw new InvalidDataException($"Unknown optional header magic 0x{magic:X4}.");
        }

        int sectionTable = optional + optionalSize;
        var sections = new List<PeSection>(sectionCount);

        for (int i = 0; i < sectionCount; i++)
        {
            int at = sectionTable + (i * 40);

            if (at + 40 > data.Length)
            {
                break;
            }

            string name = ReadSectionName(data.AsSpan(at, 8));

            sections.Add(new PeSection
            {
                Name = name,
                VirtualSize = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 8)),
                VirtualAddress = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 12)),
                SizeOfRawData = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 16)),
                PointerToRawData = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 20)),
            });
        }

        return new PeImage(data, imageBase, is64Bit, sections);
    }

    public PeSection? FindSection(string name)
    {
        foreach (PeSection section in Sections)
        {
            if (string.Equals(section.Name, name, StringComparison.Ordinal))
            {
                return section;
            }
        }

        return null;
    }

    public bool TryGetRva(ulong address, out uint rva)
    {
        if (address < ImageBase)
        {
            rva = 0;
            return false;
        }

        ulong offset = address - ImageBase;

        if (offset > uint.MaxValue)
        {
            rva = 0;
            return false;
        }

        rva = (uint)offset;
        return true;
    }

    public int? ToOffset(uint rva)
    {
        foreach (PeSection section in Sections)
        {
            if (!section.Contains(rva))
            {
                continue;
            }

            long offset = section.PointerToRawData + (long)(rva - section.VirtualAddress);

            if (offset < 0 || offset >= _data.Length)
            {
                return null;
            }

            return (int)offset;
        }

        return null;
    }

    public string? ReadAsciiZ(uint rva, int maxLength)
    {
        int? offset = ToOffset(rva);

        if (offset is null)
        {
            return null;
        }

        int end = offset.Value;

        while (end < _data.Length && end - offset.Value < maxLength && _data[end] != 0)
        {
            end++;
        }

        if (end >= _data.Length || _data[end] != 0)
        {
            return null;
        }

        ReadOnlySpan<byte> bytes = _data.AsSpan(offset.Value, end - offset.Value);

        foreach (byte value in bytes)
        {
            if (value < 0x20 || value > 0x7E)
            {
                return null;
            }
        }

        return System.Text.Encoding.ASCII.GetString(bytes);
    }

    internal ReadOnlySpan<byte> RawBytes(uint rva, int length)
    {
        int? offset = ToOffset(rva);

        if (offset is null || offset.Value + length > _data.Length)
        {
            return ReadOnlySpan<byte>.Empty;
        }

        return _data.AsSpan(offset.Value, length);
    }

    internal int FileLength => _data.Length;

    private static string ReadSectionName(ReadOnlySpan<byte> raw)
    {
        int end = 0;

        while (end < raw.Length && raw[end] != 0)
        {
            end++;
        }

        return System.Text.Encoding.ASCII.GetString(raw[..end]);
    }
}
