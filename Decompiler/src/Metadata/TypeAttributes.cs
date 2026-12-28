namespace Decompiler.Metadata;

[Flags]
public enum TypeAttributes : uint
{
    Interface = 0x00000020,
    Abstract = 0x00000080,
    Sealed = 0x00000100
}