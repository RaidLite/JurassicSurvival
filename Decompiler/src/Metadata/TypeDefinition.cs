namespace Decompiler.Metadata;

public sealed record TypeDefinition(
    int Index,
    int CustomAttributeIndex,
    int ByvalTypeIndex,
    int ByrefTypeIndex,
    int DeclaringTypeIndex,
    int ParentIndex,
    int ElementTypeIndex,
    int GenericContainerIndex,
    uint Flags,
    int FieldStart,
    int MethodStart,
    int EventStart,
    int NestedTypesStart,
    int InterfacesStart,
    ushort MethodCount,
    ushort FieldCount,
    ushort EventCount,
    ushort NestedTypeCount,
    ushort InterfacesCount,
    uint Bitfield,
    uint Token,
    string Name,
    string Namespace)
{
    public string FullName => string.IsNullOrEmpty(Namespace) ? Name : $"{Namespace}.{Name}";
    public bool IsValueType => (Bitfield & 0x1u) != 0;
    public bool IsEnum => ((Bitfield >> 1) & 0x1u) != 0;
    public bool IsInterface => (Flags & (uint)TypeAttributes.Interface) != 0;
    public bool IsAbstract => (Flags & (uint)TypeAttributes.Abstract) != 0;
    public bool IsSealed => (Flags & (uint)TypeAttributes.Sealed) != 0;
}