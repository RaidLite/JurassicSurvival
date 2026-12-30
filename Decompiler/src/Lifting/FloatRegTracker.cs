namespace Decompiler.Lifting;

public sealed class FloatRegTracker
{
    private static readonly HashSet<string> XmmRegs = new(StringComparer.OrdinalIgnoreCase)
    {
        "xmm0", "xmm1", "xmm2", "xmm3", "xmm4", "xmm5", "xmm6", "xmm7"
    };

    private static readonly HashSet<string> HandledMnemonics = new(StringComparer.OrdinalIgnoreCase)
    {
        "movss", "movsd", "movaps", "movups", "movdqa", "movdqu", "movq", "movd", "movlps", "movhps",
        "xorps", "xorpd", "pxor",
        "addss", "subss", "mulss", "divss", "minss", "maxss", "sqrtss",
        "addsd", "subsd", "mulsd", "divsd", "minsd", "maxsd", "sqrtsd",
        "cvtsi2ss", "cvtsi2sd", "cvtss2sd", "cvtsd2ss", "cvttss2si", "cvttsd2si", "cvtss2si", "cvtsd2si",
        "comiss", "ucomiss", "comisd", "ucomisd",
        "fld", "fldz", "fld1", "fild", "fst", "fstp", "fistp", "fxch",
        "fadd", "faddp", "fiadd", "fsub", "fsubp", "fisub", "fsubr", "fsubrp",
        "fmul", "fmulp", "fimul", "fdiv", "fdivp", "fidiv", "fdivr", "fdivrp",
        "fchs", "fabs", "fsqrt",
        "fcom", "fcomp", "fcompp", "fcomi", "fcomip", "fucom", "fucomp", "fucompp", "fucomi", "fucomip",
        "fnstsw", "fstsw"
    };

    public Dictionary<string, string> Xmm { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> FpuStack { get; } = [];

    public static bool IsHandled(string mnemonic) => HandledMnemonics.Contains(mnemonic);

    public static bool IsXmmReg(string op) => XmmRegs.Contains(op.Trim());

    public void Reset()
    {
        Xmm.Clear();
        FpuStack.Clear();
    }

    public void KillCallerSaved()
    {
        Xmm.Clear();
    }

    public string Resolve(string op, Func<string, string> describe)
    {
        var clean = op.Trim();
        if (Xmm.TryGetValue(clean, out var xv))
            return xv;

        var stIdx = ParseStIndex(clean);
        if (stIdx.HasValue)
            return PeekFpu(stIdx.Value);

        return describe(clean);
    }

    public string PeekFpu(int index = 0)
    {
        var pos = FpuStack.Count - 1 - index;
        if (pos >= 0 && pos < FpuStack.Count)
            return FpuStack[pos];
        return $"st({index})";
    }

    public void SetFpu(int index, string value)
    {
        var pos = FpuStack.Count - 1 - index;
        if (pos >= 0 && pos < FpuStack.Count)
            FpuStack[pos] = value;
    }

    public void PushFpu(string value)
    {
        if (FpuStack.Count >= 8)
            FpuStack.RemoveAt(0);
        FpuStack.Add(value);
    }

    public string PopFpu()
    {
        if (FpuStack.Count == 0)
            return "st(0)";
        var top = FpuStack[^1];
        FpuStack.RemoveAt(FpuStack.Count - 1);
        return top;
    }

    public bool TryStep(
        LiftState st,
        int idx,
        string mnemonic,
        string opStr,
        Func<string, string> describe,
        Func<string, int?> stackSlot,
        Action<string, string> assignReg,
        Action<string> killReg,
        out string emitted)
    {
        emitted = string.Empty;
        var mn = mnemonic.ToLowerInvariant();
        if (!HandledMnemonics.Contains(mn))
            return false;

        var (dst, src) = SplitOps(opStr);

        switch (mn)
        {
            case "movss":
            case "movsd":
            case "movaps":
            case "movups":
            case "movdqa":
            case "movdqu":
            case "movq":
            case "movlps":
            case "movhps":
            {
                var val = Resolve(src, describe);
                if (IsXmmReg(dst))
                {
                    Xmm[dst] = val;
                    return true;
                }

                return WriteMemOrStack(st, dst, val, describe, stackSlot, out emitted);
            }

            case "movd":
            {
                var val = Resolve(src, describe);
                if (IsXmmReg(dst))
                    Xmm[dst] = val;
                else if (!dst.Contains('['))
                    assignReg(dst, val);
                else
                    return WriteMemOrStack(st, dst, val, describe, stackSlot, out emitted);
                return true;
            }

            case "xorps":
            case "xorpd":
            case "pxor":
            {
                if (IsXmmReg(dst) && dst.Equals(src, StringComparison.OrdinalIgnoreCase))
                    Xmm[dst] = "0f";
                else if (IsXmmReg(dst))
                    Xmm[dst] = $"({Resolve(dst, describe)} ^ {Resolve(src, describe)})";
                return true;
            }

            case "addss":
            case "addsd":
                BinaryXmm(dst, src, "+", describe);
                return true;

            case "subss":
            case "subsd":
                BinaryXmm(dst, src, "-", describe);
                return true;

            case "mulss":
            case "mulsd":
                BinaryXmm(dst, src, "*", describe);
                return true;

            case "divss":
            case "divsd":
                BinaryXmm(dst, src, "/", describe);
                return true;

            case "minss":
            case "minsd":
                if (IsXmmReg(dst))
                    Xmm[dst] = $"Mathf.Min({Resolve(dst, describe)}, {Resolve(src, describe)})";
                return true;

            case "maxss":
            case "maxsd":
                if (IsXmmReg(dst))
                    Xmm[dst] = $"Mathf.Max({Resolve(dst, describe)}, {Resolve(src, describe)})";
                return true;

            case "sqrtss":
            case "sqrtsd":
                if (IsXmmReg(dst))
                    Xmm[dst] = $"Math.Sqrt({Resolve(src, describe)})";
                return true;

            case "cvtsi2ss":
            case "cvtsi2sd":
                if (IsXmmReg(dst))
                    Xmm[dst] = mn == "cvtsi2ss" ? $"(float)({Resolve(src, describe)})" : $"(double)({Resolve(src, describe)})";
                return true;

            case "cvtss2sd":
                if (IsXmmReg(dst))
                    Xmm[dst] = $"(double)({Resolve(src, describe)})";
                return true;

            case "cvtsd2ss":
                if (IsXmmReg(dst))
                    Xmm[dst] = $"(float)({Resolve(src, describe)})";
                return true;

            case "cvttss2si":
            case "cvttsd2si":
            case "cvtss2si":
            case "cvtsd2si":
            {
                var val = $"(int)({Resolve(src, describe)})";
                if (!string.IsNullOrEmpty(dst) && !dst.Contains('['))
                    assignReg(dst, val);
                return true;
            }

            case "comiss":
            case "ucomiss":
            case "comisd":
            case "ucomisd":
            {
                st.Cmp = (idx, Resolve(dst, describe), Resolve(src, describe), "cmp");
                return true;
            }

            case "fld":
            case "fild":
                PushFpu(Resolve(dst, describe));
                return true;

            case "fldz":
                PushFpu("0f");
                return true;

            case "fld1":
                PushFpu("1f");
                return true;

            case "fst":
            {
                var val = PeekFpu(0);
                var stIdx = ParseStIndex(dst);
                if (stIdx.HasValue)
                {
                    SetFpu(stIdx.Value, val);
                    return true;
                }

                return WriteMemOrStack(st, dst, val, describe, stackSlot, out emitted);
            }

            case "fstp":
            case "fistp":
            {
                var val = PopFpu();
                if (mn == "fistp")
                    val = $"(int)({val})";

                var stIdx = ParseStIndex(dst);
                if (stIdx.HasValue)
                {
                    SetFpu(stIdx.Value, val);
                    return true;
                }

                return WriteMemOrStack(st, dst, val, describe, stackSlot, out emitted);
            }

            case "fxch":
            {
                var i = ParseStIndex(dst) ?? 1;
                if (FpuStack.Count > i)
                {
                    var a = FpuStack[^1];
                    var b = FpuStack[^(i + 1)];
                    FpuStack[^1] = b;
                    FpuStack[^(i + 1)] = a;
                }

                return true;
            }

            case "fadd":
            case "fiadd":
                BinaryFpu(dst, src, "+", false, describe);
                return true;

            case "faddp":
                BinaryFpu(dst, src, "+", true, describe);
                return true;

            case "fsub":
            case "fisub":
                BinaryFpu(dst, src, "-", false, describe);
                return true;

            case "fsubp":
                BinaryFpu(dst, src, "-", true, describe);
                return true;

            case "fsubr":
                BinaryFpuRev(dst, src, "-", false, describe);
                return true;

            case "fsubrp":
                BinaryFpuRev(dst, src, "-", true, describe);
                return true;

            case "fmul":
            case "fimul":
                BinaryFpu(dst, src, "*", false, describe);
                return true;

            case "fmulp":
                BinaryFpu(dst, src, "*", true, describe);
                return true;

            case "fdiv":
            case "fidiv":
                BinaryFpu(dst, src, "/", false, describe);
                return true;

            case "fdivp":
                BinaryFpu(dst, src, "/", true, describe);
                return true;

            case "fdivr":
                BinaryFpuRev(dst, src, "/", false, describe);
                return true;

            case "fdivrp":
                BinaryFpuRev(dst, src, "/", true, describe);
                return true;

            case "fchs":
                SetFpu(0, $"-({PeekFpu(0)})");
                return true;

            case "fabs":
                SetFpu(0, $"Math.Abs({PeekFpu(0)})");
                return true;

            case "fsqrt":
                SetFpu(0, $"Math.Sqrt({PeekFpu(0)})");
                return true;

            case "fcom":
            case "fcomp":
            case "fcompp":
            case "fcomi":
            case "fcomip":
            case "fucom":
            case "fucomp":
            case "fucompp":
            case "fucomi":
            case "fucomip":
            {
                var lhs = PeekFpu(0);
                var rhs = string.IsNullOrEmpty(dst) ? PeekFpu(1) : Resolve(dst, describe);
                st.Cmp = (idx, lhs, rhs, "cmp");
                if (mn.EndsWith("pp", StringComparison.Ordinal))
                {
                    PopFpu();
                    PopFpu();
                }
                else if (mn.EndsWith("p", StringComparison.Ordinal))
                {
                    PopFpu();
                }

                return true;
            }

            case "fnstsw":
            case "fstsw":
                if (!string.IsNullOrEmpty(dst) && !dst.Contains('['))
                    killReg(dst);
                return true;

            default:
                return false;
        }
    }

    private void BinaryXmm(string dst, string src, string op, Func<string, string> describe)
    {
        if (!IsXmmReg(dst)) return;
        var a = Resolve(dst, describe);
        var b = Resolve(src, describe);
        Xmm[dst] = $"({a} {op} {b})";
    }

    private void BinaryFpu(string dst, string src, string op, bool pop, Func<string, string> describe)
    {
        if (!string.IsNullOrEmpty(src))
        {
            var dIdx = ParseStIndex(dst) ?? 0;
            var a = Resolve(dst, describe);
            var b = Resolve(src, describe);
            SetFpu(dIdx, $"({a} {op} {b})");
            if (pop) PopFpu();
            return;
        }

        if (pop)
        {
            var dIdx = ParseStIndex(dst) ?? 1;
            var rhs = PopFpu();
            var target = Math.Max(0, dIdx - 1);
            var lhs = PeekFpu(target);
            SetFpu(target, $"({lhs} {op} {rhs})");
            return;
        }

        var rhsVal = string.IsNullOrEmpty(dst) ? PeekFpu(1) : Resolve(dst, describe);
        SetFpu(0, $"({PeekFpu(0)} {op} {rhsVal})");
    }

    private void BinaryFpuRev(string dst, string src, string op, bool pop, Func<string, string> describe)
    {
        if (!string.IsNullOrEmpty(src))
        {
            var dIdx = ParseStIndex(dst) ?? 0;
            var a = Resolve(dst, describe);
            var b = Resolve(src, describe);
            SetFpu(dIdx, $"({b} {op} {a})");
            if (pop) PopFpu();
            return;
        }

        if (pop)
        {
            var dIdx = ParseStIndex(dst) ?? 1;
            var rhs = PopFpu();
            var target = Math.Max(0, dIdx - 1);
            var lhs = PeekFpu(target);
            SetFpu(target, $"({rhs} {op} {lhs})");
            return;
        }

        var rhsVal = string.IsNullOrEmpty(dst) ? PeekFpu(1) : Resolve(dst, describe);
        SetFpu(0, $"({rhsVal} {op} {PeekFpu(0)})");
    }

    private static bool WriteMemOrStack(
        LiftState st,
        string dst,
        string val,
        Func<string, string> describe,
        Func<string, int?> stackSlot,
        out string emitted)
    {
        emitted = string.Empty;
        var slot = stackSlot(dst);
        if (slot.HasValue)
        {
            st.Stack[slot.Value] = val;
            var key = slot.Value + st.EspOffset;
            if (!string.IsNullOrEmpty(val) && !val.StartsWith("[esp", StringComparison.Ordinal) && val != "?")
                st.Locals[key] = val;
            return true;
        }

        if (dst.Contains('['))
            emitted = $"{describe(dst)} = {val};";

        return true;
    }

    private static int? ParseStIndex(string op)
    {
        var s = op.Trim().ToLowerInvariant();
        if (s == "st") return 0;
        if (s.Length == 3 && s.StartsWith("st", StringComparison.Ordinal) && char.IsDigit(s[2]))
            return s[2] - '0';
        if (s.Length == 5 && s.StartsWith("st(", StringComparison.Ordinal) && s.EndsWith(')') && char.IsDigit(s[3]))
            return s[3] - '0';
        return null;
    }

    private static (string Dst, string Src) SplitOps(string opStr)
    {
        var idx = opStr.IndexOf(',');
        if (idx < 0) return (opStr.Trim(), string.Empty);
        return (opStr[..idx].Trim(), opStr[(idx + 1)..].Trim());
    }
}
