namespace Decompiler.Metadata;

public sealed record ImageDefinition(
    int TypeStart,
    int TypeCount,
    int EntryPointIndex,
    uint Token,
    string Name);