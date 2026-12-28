namespace Decompiler.Metadata;

public sealed record MethodDefinition(
    int Index,
    int DeclaringType,
    int ReturnType,
    int ParameterStart,
    int CustomAttributeIndex,
    int GenericContainerIndex,
    int MethodIndex,
    uint Token,
    ushort Flags,
    ushort ParameterCount,
    string Name)
{
    public bool IsStatic => (Flags & (ushort)MethodAttributes.Static) != 0;
}