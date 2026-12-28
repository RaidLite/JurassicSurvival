using System.Buffers.Binary;

namespace Decompiler.Metadata;

public sealed record MetadataHeader(
    uint Version,
    int HeaderSize,
    SectionSpan StringLiteral,
    SectionSpan StringLiteralData,
    SectionSpan String,
    SectionSpan Events,
    SectionSpan Properties,
    SectionSpan Methods,
    SectionSpan FieldDefaultValues,
    SectionSpan FieldAndParameterDefaultValueData,
    SectionSpan Parameters,
    SectionSpan Fields,
    SectionSpan GenericParameters,
    SectionSpan GenericContainers,
    SectionSpan NestedTypes,
    SectionSpan Interfaces,
    SectionSpan VtableMethods,
    SectionSpan TypeDefinitions,
    SectionSpan Images,
    SectionSpan Assemblies,
    SectionSpan MetadataUsageLists,
    SectionSpan MetadataUsagePairs,
    SectionSpan FieldRefs,
    SectionSpan AttributesInfo,
    SectionSpan AttributeTypes)
{
    private const uint ExpectedMagic = 0xFAB11BAFu;
    private const uint SupportedVersion = 24u;

    public static MetadataHeader Parse(byte[] data)
    {
        if (data.Length < 0x100)
            throw new InvalidDataException($"File too small ({data.Length} bytes) for IL2CPP metadata header");

        var magic = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0, 4));
        var version = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4, 4));

        if (magic != ExpectedMagic)
            throw new InvalidDataException($"Invalid magic: 0x{magic:x8} (expected 0x{ExpectedMagic:x8})");

        if (version != SupportedVersion)
            throw new InvalidDataException($"Unsupported metadata version: {version} (expected {SupportedVersion})");

        var headerSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8, 4));
        if (headerSize is < 0x100 or > 0x200) headerSize = 0x110;
        if (data.Length < headerSize)
            throw new InvalidDataException($"File too small ({data.Length} bytes) for header size {headerSize}");

        SectionSpan Span(int index)
        {
            var off = index * 8;
            if (off + 8 > data.Length) return default;
            return new SectionSpan(
                BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(off, 4)),
                BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(off + 4, 4)));
        }

        return new MetadataHeader(
            version,
            headerSize,
            Span(1),
            Span(2),
            Span(3),
            Span(4),
            Span(5),
            Span(6),
            Span(8),
            Span(9),
            Span(11),
            Span(12),
            Span(13),
            Span(15),
            Span(16),
            Span(17),
            Span(18),
            Span(20),
            Span(22),
            Span(23),
            Span(24),
            Span(25),
            Span(26),
            Span(28),
            Span(29));
    }
}