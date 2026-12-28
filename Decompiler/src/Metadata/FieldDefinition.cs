namespace Decompiler.Metadata;

public sealed record FieldDefinition(
    int Index,
    int TypeIndex,
    int CustomAttributeIndex,
    string Name);