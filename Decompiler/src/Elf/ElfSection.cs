namespace Decompiler.Elf;

public readonly record struct ElfSection(uint Addr, uint Offset, uint Size);