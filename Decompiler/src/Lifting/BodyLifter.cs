using System.Globalization;
using Decompiler.Context;
using Decompiler.Metadata;
using static Decompiler.Program;

namespace Decompiler.Lifting;

public sealed class BodyLifter(DumpContext ctx)
{
    private readonly Dictionary<int, Dictionary<int, (string Name, int TypeIndex)>> _fieldCache = new();

    private string? ResolveAddress(uint address)
    {
        if (ctx.UsageMap.TryGetValue(address, out var name) && !string.IsNullOrEmpty(name)) return name;
        if (ctx.DataNames.TryGetValue(address, out var dn) && !string.IsNullOrEmpty(dn)) return PrettyDataName(dn);
        if (ctx.FuncNames.TryGetValue(address, out var fn) && !string.IsNullOrEmpty(fn)) return "&" + PrettyCallee(fn);
        return null;
    }

    private string? ResolvePicSlot(LiftState st, string mem)
    {
        if (st.PicBases.Count == 0 && st.PicReg != null)
            st.PicBases[st.PicReg] = st.PicBase;

        foreach (var (reg, pBase) in st.PicBases)
        {
            var disp = ParsePicDisp(mem, reg);
            if (!disp.HasValue) continue;
            var slotVa = unchecked((uint)(pBase + disp.Value));
            var direct = ResolveAddress(slotVa);
            if (direct != null) return direct;
            var deref = ctx.Elf.ReadU32(slotVa);
            if (deref is null or 0) continue;
            var resolved = ResolveAddress(deref.Value);
            if (resolved != null) return resolved;
            var deref2 = ctx.Elf.ReadU32(deref.Value);
            if (deref2 is null or 0) continue;
            var resolved2 = ResolveAddress(deref2.Value);
            if (resolved2 != null) return resolved2;
        }

        return null;
    }
    
    private string? ResolvePicFloat(LiftState st, string op, string mem)
    {
        if (st.PicBases.Count == 0 && st.PicReg != null)
            st.PicBases[st.PicReg] = st.PicBase;

        var isDouble = op.StartsWith("qword ptr ", StringComparison.OrdinalIgnoreCase);
        var isFloat = op.StartsWith("dword ptr ", StringComparison.OrdinalIgnoreCase);
        if (!isDouble && !isFloat &&
            !(op.Contains("[ebx", StringComparison.OrdinalIgnoreCase) && (op.Contains(" - 0x") || op.Contains(" + 0x"))))
            return null;

        foreach (var (reg, pBase) in st.PicBases)
        {
            var disp = ParsePicDisp(mem, reg);
            if (!disp.HasValue) continue;

            var va = unchecked((uint)(pBase + disp.Value));
            if (ctx.Elf.Sections.TryGetValue(".rodata", out var ro) &&
                (va < ro.Addr || va >= ro.Addr + ro.Size))
                continue;

            if (isDouble)
            {
                var off = ctx.Elf.VaToOffset(va);
                if (!off.HasValue || off.Value + 8 > ctx.Elf.Data.Length) continue;
                var dv = BitConverter.ToDouble(ctx.Elf.Data, off.Value);
                if (double.IsFinite(dv))
                    return dv.ToString("G10", CultureInfo.InvariantCulture);
            }
            else
            {
                var raw = ctx.Elf.ReadU32(va);
                if (!raw.HasValue) continue;
                var fv = BitConverter.UInt32BitsToSingle(raw.Value);
                if (float.IsFinite(fv))
                    return fv.ToString("G7", CultureInfo.InvariantCulture) + "f";
            }
        }

        return null;
    }


    private string Describe(LiftState st, string op)
    {
        op = op.Trim();
        if (st.Regs.TryGetValue(op, out var exact)) return exact;
        if (RegAliases.TryGetValue(op, out var baseReg) &&
            st.Regs.TryGetValue(baseReg, out var aliased)) return aliased;

        if (ImmRegex.IsMatch(op))
        {
            if (!TryParseFlexInt(op, out var val)) return op;
            return ResolveAddress(unchecked((uint)val)) ?? op;
        }

        if (!op.Contains('[')) return op;

        var mem = MemPrefixRegex.Replace(op, string.Empty);

        var picName = ResolvePicSlot(st, mem);
        if (picName != null) return picName;
        var picFloat = ResolvePicFloat(st, op, mem);
        if (picFloat != null) return picFloat;
        var absMatch = AbsMemRegex.Match(mem);
        if (absMatch.Success)
        {
            var address = Convert.ToUInt32(absMatch.Groups[1].Value, 16);
            var name = ResolveAddress(address);
            if (name != null) return name;
        }

        var rdMatch = RegDispRegex.Match(mem);
        if (!rdMatch.Success) return mem;

        var reg = rdMatch.Groups[1].Value;
        var sign = rdMatch.Groups[2].Value == "-" ? -1 : 1;
        var disp = rdMatch.Groups[3].Success && TryParseFlexInt(rdMatch.Groups[3].Value, out var dv)
            ? sign * (int)dv
            : 0;


        if (reg == "esp")
        {
            if (st.Stack.TryGetValue(disp, out var stackVal)) return stackVal;
            if (st.Locals.TryGetValue(disp + st.EspOffset, out var locVal)) return locVal;
            var entryDisp = disp + st.EspOffset;
            if (entryDisp >= 4 && st.ArgMap.TryGetValue(entryDisp, out var espArg)) return espArg;
            if (st.SavedArgSlots.TryGetValue(disp, out var savedEntry) &&
                st.ArgMap.TryGetValue(savedEntry, out var savedArg))
                return savedArg;
        }

        else if (st.HasFramePointer && reg is "ebp" or "ebp_old" && disp >= 8 && st.ArgMap.TryGetValue(disp - 4, out var ebpArg))
        {
            return ebpArg;
        }

        var baseVal = st.Regs.GetValueOrDefault(reg, reg);
        if (st.ExprTypes.TryGetValue(baseVal, out var ownerTi))
        {
            if (!_fieldCache.TryGetValue(ownerTi, out var fmap))
            {
                fmap = BuildFieldMap(ctx, ctx.Meta.GetTypeByTypeIndex(ownerTi));
                _fieldCache[ownerTi] = fmap;
            }

            if (fmap.TryGetValue(disp, out var fi))
            {
                var fullExpr = $"{baseVal}.{fi.Name}";
                st.ExprTypes[fullExpr] = fi.TypeIndex;
                return fullExpr;
            }
        }

        if (baseVal == reg) return mem;
        if (baseVal.StartsWith('&') && disp == 0) return baseVal[1..];
        return disp > 0 ? $"[{baseVal} + 0x{disp:x}]"
            : disp < 0 ? $"[{baseVal} - 0x{-disp:x}]"
            : $"[{baseVal}]";

    }

    private uint? ResolveTargetRealVa(uint targetVa)
    {
        return ctx.PltToRealVa.GetValueOrDefault(targetVa, targetVa);
    }

    private string LiftCall(LiftState st, List<DisasmInsn> insns, int idx, string opStr, uint? target)
    {
        string name;
        bool isVoid;
        var lookupVa = target.HasValue ? ResolveTargetRealVa(target.Value) : null;

        if (target.HasValue)
        {
            string? raw = null;
            if (lookupVa.HasValue && ctx.FuncNames.TryGetValue(lookupVa.Value, out var rfn)) raw = rfn;
            else if (ctx.FuncNames.TryGetValue(target.Value, out var fn)) raw = fn;
            else if (ctx.PltNames.TryGetValue(target.Value, out var pn)) raw = pn;

            name = raw != null ? PrettyCallee(raw) : $"sub_{target.Value:X8}";
            isVoid = name.EndsWith(".ctor") || (lookupVa.HasValue && ctx.VoidVas.Contains(lookupVa.Value)) || ctx.VoidVas.Contains(target.Value);

        }
        else
        {
            var desc = Describe(st, opStr);
            name = desc.Contains("::") && !desc.StartsWith('\'') && !desc.StartsWith('"')
                ? PrettyCallee(desc)
                : $"(*{desc})";
            isVoid = false;
        }

        var rawArgs = CollectArgs(st, insns, idx);
        if (!target.HasValue && st.VCalls.TryResolveCall(opStr, rawArgs, out var vName, out var vArgs))
        {
            name = vName;
            rawArgs = vArgs;
            isVoid = false;
        }
        MethodDefinition? mDef = null;

        if (lookupVa.HasValue && ctx.MetaMethods.TryGetValue(lookupVa.Value, out var md1)) mDef = md1;
        else if (target.HasValue && ctx.MetaMethods.TryGetValue(target.Value, out var md2)) mDef = md2;

        if (mDef != null)
        {
            if (mDef.IsStatic && rawArgs.Count > 0 && rawArgs[0] == "0") rawArgs.RemoveAt(0);
            var expected = mDef.ParameterCount + (mDef.IsStatic ? 0 : 1);
            if (rawArgs.Count > expected) rawArgs.RemoveRange(expected, rawArgs.Count - expected);
        }

        rawArgs.RemoveAll(a => a == "?");

        var args = string.Join(", ", rawArgs);
        Kill(st, "eax");
        Kill(st, "ecx");
        Kill(st, "edx");
        for (var k = 0; k < 0x20; k += 4)
            st.Stack.Remove(k);
        
        if (name != "il2cpp_runtime_class_init" && name != "il2cpp_codegen_initialize_method")
            st.Floats.KillCallerSaved();

        st.Cmp = null;
        st.VCalls.OnHelperCall(name, rawArgs);
        var call = $"{name}({args})";
        if (isVoid) return $"{call};";
        st.RetN++;
        var ret = $"r{st.RetN}";
        st.Regs["eax"] = ret;

        if (lookupVa.HasValue && ctx.RetTypes.TryGetValue(lookupVa.Value, out var retTi))
        {
            st.ExprTypes[ret] = retTi;
            var rtName = ctx.Meta.ResolveTypeName(retTi);
            if (rtName is "float" or "double" or "System.Single" or "System.Double")
            {
                st.Floats.PushFpu(ret);
                st.Floats.Xmm["xmm0"] = ret;
            }
        }

        else if (name == "il2cpp_codegen_object_new" && rawArgs.Count > 0)
        {
            var cleanType = rawArgs[0].Replace("TypeInfo(", "").TrimEnd(')');
            var td = ctx.Meta.TypeDefinitions.FirstOrDefault(t => t.FullName == cleanType || t.Name == cleanType);
            if (td is { ByvalTypeIndex: >= 0 })
                st.ExprTypes[ret] = td.ByvalTypeIndex;
        }

        return $"{ret} = {call};";
    }

    private string Step(LiftState st, List<DisasmInsn> insns, int idx, string opStr, uint? target)
    {
        var mn = insns[idx].Mnemonic;

        switch (mn)
        {
            case "call" when opStr == "$+5":
                st.SkipPop = true;
                st.EspOffset -= 4;
                return string.Empty;
            case "call":
                return LiftCall(st, insns, idx, opStr, target);
            case "push":
                st.Pushes.Add(Describe(st, opStr));
                st.EspOffset -= 4;
                return string.Empty;
            case "pop":
            {
                if (st.SkipPop)
                    st.SkipPop = false;
                else if (st.Pushes.Count > 0) st.Pushes.RemoveAt(st.Pushes.Count - 1);
                st.EspOffset += 4;
                Kill(st, opStr);
                return string.Empty;
            }
            case "cmp":
            case "test":
                var (a, b) = SplitOps(opStr);
                st.Cmp = (idx, Describe(st, a), Describe(st, b), mn);
                return string.Empty;
            case "ret":
            {
                var val = st.IsVoid ? null : (st.Floats.FpuStack.Count > 0 ? st.Floats.PeekFpu() : st.Regs.GetValueOrDefault("eax"));
                var text = val != null ? $"return {val};" : "return;";
                st.Reset();
                return text;
            }
            case "jmp":
            {
                var text = $"goto {opStr};";
                st.Reset();
                return text;
            }
        }

        if (CondOps.ContainsKey(mn) || mn == "js" || mn == "jns") return LiftCond(st, idx, mn, opStr);
        if (st.Floats.TryStep(
                st, idx, mn, opStr,
                op => Describe(st, op),
                StackSlot,
                (r, v) => Assign(st, r, v),
                r => Kill(st, r),
                out var floatEmitted))
            return floatEmitted;

        if (mn.StartsWith('j') || mn.StartsWith("loop") || mn.StartsWith('f') || NoWrite.Contains(mn))
            return string.Empty;

        var (dst, src) = SplitOps(opStr);
        RegAliases.TryGetValue(dst, out var baseReg);

        if (dst == "esp" && (mn == "sub" || mn == "add") && TryParseFlexInt(src, out var spImm))
        {
            st.EspOffset += mn == "sub" ? -(int)spImm : (int)spImm;
            return string.Empty;
        }
        
        if (dst == "esp" && mn == "and")
            return string.Empty;


        switch (mn)
        {
            case "mov":
            {
                var val = Describe(st, src);
                if (baseReg == dst)
                {
                    if (st.PicBases.TryGetValue(src, out var copiedPicBase))
                        st.PicBases[dst] = copiedPicBase;
                    else
                        st.PicBases.Remove(dst);
                    Assign(st, dst, val);
                    st.VCalls.OnMov(dst, src, null, StackSlot(src));
                }
                else if (baseReg != null)
                {
                    if (dst is "al" or "cl" or "dl" or "bl" && (val is "0" or "1" || st.ArgMap.ContainsValue(val)))
                        Assign(st, baseReg, val);
                    else
                        Kill(st, dst);
                }

                else
                {
                    var slot = StackSlot(dst);
                    if (slot.HasValue)
                    {
                        st.Stack[slot.Value] = val;
                        st.VCalls.OnMov(dst, src, slot.Value, null);

                        var key = slot.Value + st.EspOffset;
                        var isUnresolvedStack = val.StartsWith("[esp", StringComparison.Ordinal);
                        var keepLocal = val.Length > 0 && !isUnresolvedStack && val != "?";
                        if (keepLocal)
                        {
                            st.Locals[key] = val;
                            if (val == "this")
                                st.SavedArgSlots[slot.Value] = 4;
                        }
                    }
                    else if (dst.Contains('['))
                    {
                        if (val != "1" || !dst.StartsWith("byte ptr ", StringComparison.OrdinalIgnoreCase) ||
                            ctx.BssEnd <= ctx.BssStart) return $"{Describe(st, dst)} = {val};";
                        var memClean = MemPrefixRegex.Replace(dst, string.Empty);
                        foreach (var (pReg, pBase) in st.PicBases)
                        {
                            var pDisp = ParsePicDisp(memClean, pReg);
                            if (!pDisp.HasValue) continue;
                            var flagVa = unchecked((uint)(pBase + pDisp.Value));
                            if (flagVa >= ctx.BssStart && flagVa < ctx.BssEnd)
                                return string.Empty;
                        }
                        return $"{Describe(st, dst)} = {val};";
                    }
                }
                return string.Empty;
            }
            case "lea" when baseReg == dst:
            {
                var mem = MemPrefixRegex.Replace(src, string.Empty);
                var picName = ResolvePicSlot(st, mem);
                if (picName != null)
                {
                    Assign(st, dst, picName);
                }
                else if (mem.Contains("esp", StringComparison.Ordinal))
                {
                    var stackVal = Describe(st, src);
                    if (stackVal != mem)
                        Assign(st, dst, stackVal);
                    else
                        Kill(st, dst);
                    st.VCalls.OnLea(dst, mem, null);
                }
                else
                {
                    Kill(st, dst);
                    st.VCalls.OnLea(dst, mem, null);
                }
                return string.Empty;
            }

            case "movzx" when baseReg == dst:
            case "movsx" when baseReg == dst:
                var zVal = Describe(st, src);
                if (!RegAliases.ContainsKey(zVal))
                    Assign(st, dst, zVal);
                else
                    Kill(st, dst);
                return string.Empty;

            case "xor" when baseReg == dst && dst == src:
                Assign(st, dst, "0");
                return string.Empty;
            case "xchg":
                Kill(st, dst);
                Kill(st, src);
                return string.Empty;
            default:
                Kill(st, dst);
                return string.Empty;
        }
    }

    public List<string> Lift(
        uint va, uint endVa,
        Dictionary<int, string>? argMap = null,
        Dictionary<string, int>? exprTypes = null,
        bool isVoid = false)
    {
        var off = ctx.Elf.VaToOffset(va);
        if (!off.HasValue) return [$"    ; unmapped 0x{va:x8}"];

        var size = (int)Math.Min(Math.Max((long)endVa - va, 1L), 0x80000L);
        var available = Math.Min(size, ctx.Elf.Data.Length - off.Value);
        var raw = new byte[available];
        Buffer.BlockCopy(ctx.Elf.Data, off.Value, raw, 0, available);

        var insns = TrimTrailingPadding(Disassemble(raw, va, ctx.Formatter));
        if (insns.Count == 0) return [];

        var insnAddrs = new HashSet<uint>(insns.Select(i => i.Address));
        Dictionary<uint, string> localTargets = [];

        foreach (var insn in insns)
        {
            var bOp = insn.OpStr.Replace("short ", "").Replace("near ", "").Trim();
            if ((!insn.Mnemonic.StartsWith('j') && !insn.Mnemonic.StartsWith("loop")) ||
                !bOp.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ||
                !uint.TryParse(bOp[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var t)) continue;
            if (insnAddrs.Contains(t) && !localTargets.ContainsKey(t) && t != va)
                localTargets[t] = $"loc_{localTargets.Count + 1}";
        }

        var hasFp = insns is [{ Mnemonic: "push" } _, _, ..] && insns[0].OpStr.Trim() == "ebp" &&
                    insns[1].Mnemonic == "mov" && insns[1].OpStr.Replace(" ", string.Empty) == "ebp,esp";
        var st = new LiftState
        {
            ArgMap = argMap ?? new Dictionary<int, string>(),
            ExprTypes = exprTypes ?? new Dictionary<string, int>(),
            IsVoid = isVoid,
            HasFramePointer = hasFp
        };

        Dictionary<uint, int> labelEsp = [];
        int? prologueEsp = null;

        List<string> lines = [];
        for (var idx = 0; idx < insns.Count; idx++)
        {
            var insn = insns[idx];
            if (localTargets.TryGetValue(insn.Address, out var lbl))
            {
                lines.Add($"{lbl}:");
                st.Reset();
                if (labelEsp.TryGetValue(insn.Address, out var savedEsp))
                    st.EspOffset = savedEsp;
                else if (prologueEsp.HasValue)
                    st.EspOffset = prologueEsp.Value;
            }


            var mn = insn.Mnemonic;
            var opStr = insn.OpStr;
            uint? target = null;

            if (mn == "call" &&
                opStr.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                idx + 2 < insns.Count &&
                insns[idx + 1].Mnemonic == "pop" &&
                insns[idx + 2].Mnemonic == "add")
                if (uint.TryParse(opStr[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var t))
                {
                    var nextIp = insn.Address + (uint)insn.Size;
                    if (t == nextIp)
                    {
                        var popReg = insns[idx + 1].OpStr.Trim();
                        var addParts = insns[idx + 2].OpStr.Split(',');
                        if (addParts.Length == 2 && addParts[0].Trim() == popReg &&
                            TryParseFlexInt(addParts[1].Trim(), out var imm))
                        {
                            var pBase = unchecked((uint)(nextIp + imm));
                            st.PicReg = popReg;
                            st.PicBase = pBase;
                            st.PicBases[popReg] = pBase;
                            opStr = "$+5";
                        }
                    }
                }

            var cleanOp = opStr.Replace("short ", "").Replace("near ", "").Trim();
            if (opStr != "$+5" &&
                (mn.StartsWith('j') || mn == "call" || mn == "loop" || mn == "loope" || mn == "loopne") &&
                cleanOp.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                if (uint.TryParse(cleanOp[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var t))
                {
                    target = t;
                    var realVa = ResolveTargetRealVa(t);
                    if (localTargets.TryGetValue(t, out var localLbl))
                        opStr = localLbl;
                    else if (realVa.HasValue && ctx.FuncNames.TryGetValue(realVa.Value, out var rfn))
                        opStr = rfn;
                    else if (ctx.FuncNames.TryGetValue(t, out var fn))
                        opStr = fn;
                    else if (ctx.PltNames.TryGetValue(t, out var pn))
                        opStr = pn;
                    else if (mn == "call") opStr = $"sub_{t:X8}";
                }

            if (!prologueEsp.HasValue && (mn == "call" || mn.StartsWith('j')))
                prologueEsp = st.EspOffset;

            if (target.HasValue && localTargets.ContainsKey(target.Value) && !labelEsp.ContainsKey(target.Value))
                labelEsp[target.Value] = st.EspOffset;

            var lifted = Step(st, insns, idx, opStr, target);
            if (!string.IsNullOrEmpty(lifted)) lines.Add($"    {lifted}");
        }

        return lines;
    }
}