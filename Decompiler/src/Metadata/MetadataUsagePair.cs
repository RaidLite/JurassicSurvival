namespace Decompiler.Metadata;

public readonly record struct MetadataUsagePair(uint DestinationIndex, uint EncodedSourceIndex)
{
    public MetadataUsage Usage => (MetadataUsage)((EncodedSourceIndex >> 29) & 0x7u);
    public int RawIndex => (int)(EncodedSourceIndex & 0x1FFFFFFFu);
}