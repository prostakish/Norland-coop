using System.Buffers.Binary;
using System.Diagnostics;
using System.Text.Json;

namespace Norland.ModLoader.Native;

public sealed class YycSymbolEntry
{
    public string Name { get; set; } = "";

    public uint Rva { get; set; }

    public uint? EndRva { get; set; }
}

public sealed class YycSymbolDocument
{
    public string Executable { get; set; } = "";

    public string? FileVersion { get; set; }

    public bool Is64Bit { get; set; }

    public string ImageBase { get; set; } = "";

    public int Count { get; set; }

    public int WithExtent { get; set; }

    public List<YycSymbolEntry> Functions { get; set; } = new();
}

/// <summary>
/// Reads the GameMaker YYC function table from a compiled executable.
/// The table is an array of { name, function, extra } records in .data;
/// the function pointer is checked against the .pdata unwind entries.
/// </summary>
public static class YycSymbols
{
    private const int EntrySize = 24;
    private const int MaxNameLength = 300;

    public static YycSymbolDocument Read(string executablePath)
    {
        PeImage image = PeImage.Load(executablePath);
        YycSymbolDocument document = Read(image, executablePath);

        try
        {
            document.FileVersion = FileVersionInfo.GetVersionInfo(executablePath).FileVersion;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            document.FileVersion = null;
        }

        return document;
    }

    public static YycSymbolDocument Read(PeImage image, string executablePath)
    {
        var document = new YycSymbolDocument
        {
            Executable = executablePath,
            Is64Bit = image.Is64Bit,
            ImageBase = $"0x{image.ImageBase:X}",
        };

        PeSection? text = image.FindSection(".text");
        PeSection? rdata = image.FindSection(".rdata");
        PeSection? data = image.FindSection(".data");
        PeSection? pdata = image.FindSection(".pdata");

        if (text is null || rdata is null || data is null)
        {
            return document;
        }

        Dictionary<uint, uint> extents = ReadExtents(image, text, pdata);
        List<RawEntry> entries = ScanTable(image, text, rdata, data);

        if (entries.Count == 0)
        {
            return document;
        }

        RawEntry[] main = LargestRun(entries);

        foreach (RawEntry entry in main)
        {
            var symbol = new YycSymbolEntry
            {
                Name = entry.Name,
                Rva = entry.Function,
            };

            if (extents.TryGetValue(entry.Function, out uint end))
            {
                symbol.EndRva = end;
                document.WithExtent++;
            }

            document.Functions.Add(symbol);
        }

        document.Count = document.Functions.Count;
        return document;
    }

    public static string Serialize(YycSymbolDocument document)
    {
        return JsonSerializer.Serialize(document, JsonFiles.WriterOptions);
    }

    private static Dictionary<uint, uint> ReadExtents(PeImage image, PeSection text, PeSection? pdata)
    {
        var extents = new Dictionary<uint, uint>();

        if (pdata is null)
        {
            return extents;
        }

        int length = (int)Math.Min(pdata.SizeOfRawData, pdata.VirtualSize);
        ReadOnlySpan<byte> raw = image.RawBytes(pdata.VirtualAddress, length);

        for (int at = 0; at + 12 <= raw.Length; at += 12)
        {
            uint begin = BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(at, 4));
            uint end = BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(at + 4, 4));

            if (begin == 0 && end == 0)
            {
                break;
            }

            if (!text.Contains(begin) || end <= begin || !text.Contains(end))
            {
                continue;
            }

            extents[begin] = end;
        }

        return extents;
    }

    private static List<RawEntry> ScanTable(PeImage image, PeSection text, PeSection rdata, PeSection data)
    {
        var entries = new List<RawEntry>();
        ReadOnlySpan<byte> raw = image.Data;

        long start = data.PointerToRawData;
        long stop = start + Math.Min(data.SizeOfRawData, data.VirtualSize) - EntrySize;

        for (long at = start; at <= stop; at += 8)
        {
            ulong namePointer = BinaryPrimitives.ReadUInt64LittleEndian(raw.Slice((int)at, 8));
            ulong functionPointer = BinaryPrimitives.ReadUInt64LittleEndian(raw.Slice((int)at + 8, 8));

            if (!image.TryGetRva(namePointer, out uint nameRva) || !rdata.Contains(nameRva))
            {
                continue;
            }

            if (!image.TryGetRva(functionPointer, out uint functionRva) || !text.Contains(functionRva))
            {
                continue;
            }

            string? name = image.ReadAsciiZ(nameRva, MaxNameLength);

            if (name is null || name.Length < 3)
            {
                continue;
            }

            entries.Add(new RawEntry(at, name, functionRva));
        }

        return entries;
    }

    private static RawEntry[] LargestRun(List<RawEntry> entries)
    {
        entries.Sort((left, right) => left.Offset.CompareTo(right.Offset));

        List<RawEntry> best = new();
        List<RawEntry> current = new();
        long previous = -EntrySize;

        foreach (RawEntry entry in entries)
        {
            if (entry.Offset != previous + EntrySize)
            {
                if (current.Count > best.Count)
                {
                    best = current;
                }

                current = new List<RawEntry>();
            }

            current.Add(entry);
            previous = entry.Offset;
        }

        if (current.Count > best.Count)
        {
            best = current;
        }

        return best.ToArray();
    }

    private readonly record struct RawEntry(long Offset, string Name, uint Function);
}
