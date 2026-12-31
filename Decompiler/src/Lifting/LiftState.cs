namespace Decompiler.Lifting;

public sealed class LiftState
{
    public string? PicReg { get; set; }
    public uint PicBase { get; set; }
    public Dictionary<string, uint> PicBases { get; } = new(StringComparer.Ordinal);
    public int EspOffset { get; set; }
    public Dictionary<string, string> Regs { get; private set; } = new();
    public Dictionary<int, string> Stack { get; } = new();
    public Dictionary<int, string> Locals { get; } = new();
    public List<string> Pushes { get; } = [];
    public (int Idx, string A, string B, string Kind)? Cmp { get; set; }
    public int RetN { get; set; }
    public bool SkipPop { get; set; }
    public Dictionary<int, string> ArgMap { get; init; } = new();
    public bool IsVoid { get; init; }
    public bool HasFramePointer { get; init; }
    public Dictionary<string, int> ExprTypes { get; init; } = new();
    public Dictionary<int, int> SavedArgSlots { get; } = new();
    public FloatRegTracker Floats { get; } = new();
    public VirtualCallTracker VCalls { get; } = new();

    
    public void Reset()
    {
        Dictionary<string, string> newRegs = [];
        foreach (var kv in Regs.Where(kv => kv.Key is "edi" or "esi" or "ebx" or "ebp"))
            newRegs[kv.Key] = kv.Value;

        Regs = newRegs;
        Stack.Clear();
        Pushes.Clear();
        Cmp = null;
        Floats.FpuStack.Clear();
        VCalls.Reset();

    }
}