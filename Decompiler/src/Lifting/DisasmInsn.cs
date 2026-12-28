namespace Decompiler.Lifting;

public readonly record struct DisasmInsn(uint Address, int Size, string Mnemonic, string OpStr);