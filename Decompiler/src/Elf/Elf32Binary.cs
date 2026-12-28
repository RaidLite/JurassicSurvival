using System.Buffers.Binary;
using System.Text;

namespace Decompiler.Elf;

public sealed class Elf32Binary
{
    private Elf32Binary(byte[] data)
    {
        Data = data;
        if (data.Length < 52 ||
            data[0] != 0x7F || data[1] != (byte)'E' || data[2] != (byte)'L' || data[3] != (byte)'F' ||
            data[4] != 1 || data[5] != 1)
            throw new InvalidDataException("Not a valid 32-bit little-endian ELF");

        var phOff = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(28, 4));
        var shOff = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(32, 4));
        var phEntSize = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(42, 2));
        var phNum = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(44, 2));
        var shEntSize = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(46, 2));
        var shNum = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(48, 2));
        var shStrNdx = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(50, 2));

        Segments = ParsePhdrs(phOff, phEntSize, phNum);
        Sections = ParseShdrs(shOff, shEntSize, shNum, shStrNdx);
        ApplyRelDyn();
    }

    public byte[] Data { get; }
    private List<ElfSegment> Segments { get; }
    public Dictionary<string, ElfSection> Sections { get; }

    public static Elf32Binary FromFile(string path) => new(File.ReadAllBytes(path));

    private List<ElfSegment> ParsePhdrs(uint phOff, ushort phEntSize, ushort phNum)
    {
        List<ElfSegment> segs = [];
        for (var i = 0; i < phNum; i++)
        {
            var off = (int)phOff + i * phEntSize;
            var pType = BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(off, 4));
            var pOffset = BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(off + 4, 4));
            var pVaddr = BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(off + 8, 4));
            var pFilesz = BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(off + 16, 4));
            if (pType == 1) segs.Add(new ElfSegment(pVaddr, pOffset, pFilesz));
        }
        return segs;
    }

    private Dictionary<string, ElfSection> ParseShdrs(uint shOff, ushort shEntSize, ushort shNum, ushort shStrNdx)
    {
        var rawSh = new uint[shNum][];
        for (var i = 0; i < shNum; i++)
        {
            var off = (int)shOff + i * shEntSize;
            rawSh[i] = new uint[6];
            for (var j = 0; j < 6; j++)
                rawSh[i][j] = BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(off + j * 4, 4));
        }

        var strOff = (int)rawSh[shStrNdx][4];
        var result = new Dictionary<string, ElfSection>();
        foreach (var sh in rawSh)
        {
            var nameStart = strOff + (int)sh[0];
            var end = Array.IndexOf(Data, (byte)0, nameStart);
            var name = Encoding.UTF8.GetString(Data, nameStart, end - nameStart);
            result[name] = new ElfSection(sh[3], sh[4], sh[5]);
        }
        return result;
    }

    private void ApplyRelDyn()
    {
        if (!Sections.TryGetValue(".rel.dyn", out var relSec) ||
            !Sections.TryGetValue(".dynsym", out var symSec))
            return;

        var relOff = (int)relSec.Offset;
        var relCount = (int)(relSec.Size / 8);
        var symOff = (int)symSec.Offset;
        var symCount = (int)(symSec.Size / 16);

        for (var i = 0; i < relCount; i++)
        {
            var entryOff = relOff + i * 8;
            var rOffset = BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(entryOff, 4));
            var rInfo = BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(entryOff + 4, 4));
            var rType = rInfo & 0xFFu;
            var symIdx = (int)(rInfo >> 8);

            if (rType is not (1u or 6u) || symIdx <= 0 || symIdx >= symCount) continue;

            var targetOff = VaToOffset(rOffset);
            if (!targetOff.HasValue || targetOff.Value + 4 > Data.Length) continue;

            var stValue = BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(symOff + symIdx * 16 + 4, 4));
            if (stValue == 0) continue;

            var addend = rType == 1u
                ? BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(targetOff.Value, 4))
                : 0u;
            BinaryPrimitives.WriteUInt32LittleEndian(Data.AsSpan(targetOff.Value, 4), unchecked(stValue + addend));
        }
    }

    public int? VaToOffset(uint va)
    {
        foreach (var seg in Segments)
            if (va >= seg.VAddr && va < seg.VAddr + seg.FileSz)
                return (int)(seg.Offset + (va - seg.VAddr));
        return null;
    }

    public uint? ReadU32(uint va)
    {
        var off = VaToOffset(va);
        if (!off.HasValue || off.Value + 4 > Data.Length) return null;
        return BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(off.Value, 4));
    }

    public uint[] ReadU32Array(uint va, int count)
    {
        var off = VaToOffset(va);
        if (!off.HasValue || count <= 0) return [];

        var arr = new uint[count];
        var baseOff = off.Value;
        for (var i = 0; i < count; i++)
            arr[i] = BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(baseOff + i * 4, 4));
        return arr;
    }

    public Dictionary<uint, string> ParsePltSymbols()
    {
        Dictionary<uint, string> result = [];
        if (!Sections.TryGetValue(".plt", out var pltSec) ||
            !Sections.TryGetValue(".rel.plt", out var relSec) ||
            !Sections.TryGetValue(".dynsym", out var symSec) ||
            !Sections.TryGetValue(".dynstr", out var strSec))
            return result;

        var pltVa = pltSec.Addr;
        var relOff = (int)relSec.Offset;
        var relSz = (int)relSec.Size;
        var symOff = (int)symSec.Offset;
        var strOff = (int)strSec.Offset;
        var strSz = (int)strSec.Size;

        for (var i = 0; i < relSz / 8; i++)
        {
            var rInfo = BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(relOff + i * 8 + 4, 4));
            var stName = BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(symOff + (int)(rInfo >> 8) * 16, 4));
            if (stName < strSz)
            {
                var nameStart = strOff + (int)stName;
                var end = Array.IndexOf(Data, (byte)0, nameStart);
                var name = Encoding.UTF8.GetString(Data, nameStart, end - nameStart);
                result[pltVa + 0x10u + (uint)(i * 0x10)] = name;
            }
        }
        return result;
    }

    public (Dictionary<uint, string> Funcs, Dictionary<uint, string> Objects, Dictionary<string, uint> FuncByName) ParseDynsym()
    {
        Dictionary<uint, string> funcs = [];
        Dictionary<uint, string> objs = [];
        var byName = new Dictionary<string, uint>(StringComparer.Ordinal);

        if (!Sections.TryGetValue(".dynsym", out var symSec) ||
            !Sections.TryGetValue(".dynstr", out var strSec))
            return (funcs, objs, byName);

        var symOff = (int)symSec.Offset;
        var symSz = (int)symSec.Size;
        var strOff = (int)strSec.Offset;
        var strSz = (int)strSec.Size;

        for (var i = 0; i < symSz / 16; i++)
        {
            var off = symOff + i * 16;
            var stName = BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(off, 4));
            var stValue = BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(off + 4, 4));
            var stInfo = Data[off + 12];
            var stShndx = BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan(off + 14, 2));

            if (stValue == 0 || stShndx == 0 || stName >= strSz) continue;
            var nameStart = strOff + (int)stName;
            var end = Array.IndexOf(Data, (byte)0, nameStart);
            var name = Encoding.UTF8.GetString(Data, nameStart, end - nameStart);
            if (string.IsNullOrEmpty(name)) continue;

            var symType = stInfo & 0xF;
            switch (symType)
            {
                case 2:
                    funcs[stValue] = name;
                    byName.TryAdd(name, stValue);
                    break;
                case 1:
                    objs[stValue] = name;
                    break;
            }
        }
        return (funcs, objs, byName);
    }
}