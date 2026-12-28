namespace Decompiler.Metadata;

public sealed record ParameterDefinition(
    int Index,
    int TypeIndex,
    string Name);