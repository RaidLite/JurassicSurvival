using Decompiler.Elf;
using Decompiler.Metadata;
using Iced.Intel;

namespace Decompiler.Context;

public sealed class DumpContext
{
    public required Elf32Binary Elf { get; init; }
    public required Il2CppMetadata Meta { get; init; }
    public required IntelFormatter Formatter { get; init; }
    public required uint[] MethodPtrs { get; init; }
    public required uint[] TypePtrs { get; init; }
    public required uint TextVa { get; init; }
    public required uint TextEnd { get; init; }
    public uint BssStart { get; init; }
    public uint BssEnd { get; init; }
    public required List<uint> SortedVas { get; init; }
    public required Dictionary<uint, string> FuncNames { get; init; }
    public required Dictionary<uint, string> PltNames { get; init; }
    public required Dictionary<uint, uint> PltToRealVa { get; init; }
    public required Dictionary<uint, string> UsageMap { get; init; }
    public required Dictionary<uint, string> DataNames { get; init; }
    public required HashSet<uint> VoidVas { get; init; }
    public required Dictionary<int, int> FieldOffsets { get; init; }
    public required HashSet<string> KnownNs { get; init; }
    public Dictionary<uint, int> RetTypes { get; init; } = new();
    public Dictionary<uint, MethodDefinition> MetaMethods { get; init; } = new();
}