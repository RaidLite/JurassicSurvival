namespace Decompiler.Elf;

public readonly record struct ElfSegment(uint VAddr, uint Offset, uint FileSz);