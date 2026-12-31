using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Decompiler.Context;
using Decompiler.Elf;
using Decompiler.Lifting;
using Decompiler.Metadata;
using Iced.Intel;
using static System.Globalization.NumberStyles;
using static System.IO.Directory;
using static System.StringComparison;
using static System.Text.RegularExpressions.Regex;
using static System.Text.RegularExpressions.RegexOptions;
using static Decompiler.Metadata.MetadataUsage;
using Decoder = Iced.Intel.Decoder;

namespace Decompiler;

internal static class Program
{
    private const string SoPath = "files/libil2cpp.so";
    private const string MetaPath = "files/global-metadata.dat";
    private const string OutDir = "out";
    private const string ImageName = "Assembly-CSharp.dll";
    private const string NamespaceFilter = "Assets";
    private const uint KnownCodeRegVa = 0x0293A9DCu;
    private const uint KnownMetaRegVa = 0x0293AA14u;

    private static readonly Dictionary<byte, string> PrimitiveTypeEnums = new()
    {
        [0x01] = "void", [0x02] = "bool", [0x03] = "char", [0x04] = "sbyte",
        [0x05] = "byte", [0x06] = "short", [0x07] = "ushort", [0x08] = "int",
        [0x09] = "uint", [0x0A] = "long", [0x0B] = "ulong", [0x0C] = "float",
        [0x0D] = "double", [0x0E] = "string", [0x18] = "IntPtr", [0x19] = "UIntPtr",
        [0x1C] = "object"
    };

    private static readonly Dictionary<uint, string> RuntimeHelpers = new()
    {
        [0x01F45F78u] = "il2cpp_runtime_class_init",
        [0x01F2B85Cu] = "il2cpp_codegen_initialize_method",
        [0x01F44A28u] = "il2cpp_array_new",
        [0x01F44A50u] = "il2cpp_array_new_specific",
        [0x01F44A78u] = "il2cpp_array_new_full",
        [0x01F44BA2u] = "il2cpp_is_assignable_from",
        [0x01F45DA9u] = "il2cpp_object_unbox",
        [0x01F45DCAu] = "il2cpp_value_box",
        [0x01F637D2u] = "RaiseNullReferenceException",
        [0x01F637F8u] = "RaiseNullReferenceException",
        [0x01F64666u] = "new_InvalidCastException",
        [0x01F642B4u] = "new_InvalidCastException",
        [0x01F6469Cu] = "new_IndexOutOfRangeException",
        [0x01F646DEu] = "new_IndexOutOfRangeException",
        [0x01F6481Eu] = "new_ArrayTypeMismatchException",
        [0x01937D9Au] = "Int32.ToString",
        [0x0194BECBu] = "Int32.ToString",
        [0x01941767u] = "Int32.ToString",
        [0x0194BE2Eu] = "Int32.ToString",
        [0x01FFF7C0u] = "il2cpp_unwind",
        [0x01117CF0u] = "il2cpp_unwind",
        [0x01F1F61Cu] = "il2cpp_runtime_class_init",
        [0x01F1FC3Cu] = "il2cpp_is_assignable_from",
        [0x01F21EC6u] = "il2cpp_interface_method_lookup",
        [0x01F42FCCu] = "il2cpp_get_generic_virtual_method",
        [0x01F430AEu] = "il2cpp_raise_execution_engine_exception",
        [0x01F431B8u] = "il2cpp_raise_execution_engine_exception",
        [0x01F5BD5Cu] = "Thread.MemoryBarrier",
        [0x01F6268Cu] = "Thread.MemoryBarrier",
        [0x01F63694u] = "il2cpp_throw",
        [0x01F73598u] = "il2cpp_value_box",
        [0x01F7362Cu] = "il2cpp_codegen_object_new",
        [0x01F7381Eu] = "il2cpp_isinst",
        [0x01F73A16u] = "il2cpp_object_unbox",
        [0x01F73A1Eu] = "il2cpp_object_unbox_nullable",
        [0x01F7709Au] = "il2cpp_method_is_instance",
        [0x01F770AAu] = "il2cpp_method_get_param_count",
        [0x01F78388u] = "il2cpp_array_new_specific",
        [0x01F7845Au] = "il2cpp_array_new_full",
        [0x01F7F0C8u] = "Interlocked.CompareExchange",
        [0x01F7F0DAu] = "Interlocked.CompareExchange",
        [0x01F7F0ECu] = "Interlocked.CompareExchange",
        [0x01F7F0FEu] = "Interlocked.CompareExchange",
        [0x01F7F1BCu] = "Interlocked.CompareExchange",
        [0x01F7F1EAu] = "Interlocked.CompareExchange",
        [0x01F996DEu] = "Atomic.CompareExchange",
        [0x01F996F0u] = "Atomic.CompareExchange",
        [0x01F9970Eu] = "Atomic.CompareExchange",
        [0x01F99792u] = "Thread.MemoryBarrier"
    };

    private static readonly Dictionary<string, string> MangledHelperNames = new(StringComparer.Ordinal)
    {
        ["_ZN6il2cpp2vm13MetadataCache24InitializeMethodMetadataEj"] = "il2cpp_codegen_initialize_method",
        ["_ZN6il2cpp2vm6Object3NewEP11Il2CppClass"] = "il2cpp_codegen_object_new",
        ["_ZN6il2cpp2vm7Runtime9ClassInitEP11Il2CppClass"] = "il2cpp_runtime_class_init",
        ["_ZN6il2cpp2vm9Exception27RaiseNullReferenceExceptionEv"] = "RaiseNullReferenceException",
        ["_ZN6il2cpp2vm9Exception27RaiseNullReferenceExceptionERKNS_5utils10StringViewItEE"] = "RaiseNullReferenceException",
        ["_ZN6il2cpp2vm9Exception5RaiseEP15Il2CppException"] = "il2cpp_throw",
        ["_ZN6il2cpp2vm5Class40GetInterfaceInvokeDataFromVTableSlowPathEPK12Il2CppObjectPK11Il2CppClassj"] = "il2cpp_interface_method_lookup",
        ["_ZN6il2cpp2vm9Exception23GetInvalidCastExceptionEPKc"] = "new_InvalidCastException",
        ["_ZN6il2cpp2vm9Exception23GetInvalidCastExceptionERKNS_5utils10StringViewItEE"] = "new_InvalidCastException",
        ["_ZN6il2cpp2vm9Exception27GetIndexOutOfRangeExceptionEv"] = "new_IndexOutOfRangeException",
        ["_ZN6il2cpp2vm9Exception27GetIndexOutOfRangeExceptionERKNS_5utils10StringViewItEE"] = "new_IndexOutOfRangeException",
        ["_ZN6il2cpp2vm9Exception29GetArrayTypeMismatchExceptionEv"] = "new_ArrayTypeMismatchException",
        ["_ZN6il2cpp2vm5Array11NewSpecificEP11Il2CppClassj"] = "il2cpp_array_new_specific",
        ["_ZN6il2cpp2vm5Class16IsAssignableFromEP11Il2CppClassS3_"] = "il2cpp_class_is_assignable_from",
        ["_ZN6il2cpp2vm5Class4InitEP11Il2CppClass"] = "il2cpp_runtime_class_init",
        ["_ZN6il2cpp2vm6Object3BoxEP11Il2CppClassPv"] = "il2cpp_value_box",
        ["_ZN6il2cpp2vm6Object6IsInstEP12Il2CppObjectP11Il2CppClass"] = "il2cpp_isinst",
        ["_ZN6il2cpp2vm7Runtime23GetGenericVirtualMethodEPK10MethodInfoS4_"] = "il2cpp_get_generic_virtual_method",
        ["_ZN6il2cpp6icalls8mscorlib6System9Threading11Interlocked17CompareExchange_TEPPvS5_S5_"] = "Interlocked.CompareExchange",
        ["_ZN6il2cpp2vm7Runtime47RaiseExecutionEngineExceptionIfMethodIsNotFoundEPK10MethodInfo"] = "il2cpp_raise_execution_engine_exception",
        ["_ZN6il2cpp2vm6Method10IsInstanceEPK10MethodInfo"] = "il2cpp_method_is_instance",
        ["_ZN6il2cpp2vm10ThreadPool5QueueEP14Il2CppDelegatePPvS3_P12Il2CppObject"] = "il2cpp_thread_pool_queue",
        ["_ZN6il2cpp2vm10ThreadPool4WaitEP17Il2CppAsyncResultPPv"] = "il2cpp_thread_pool_wait",
        ["_ZN6il2cpp2vm6Thread13MemoryBarrierEv"] = "Thread.MemoryBarrier",
        ["_ZN6il2cpp2vm6Object5UnboxEP12Il2CppObject"] = "il2cpp_object_unbox",
        ["_ZN6il2cpp2vm6Method13GetParamCountEPK10MethodInfo"] = "il2cpp_method_get_param_count",
        ["_ZN6il2cpp2vm5Array7NewFullEP11Il2CppClassPjS4_"] = "il2cpp_array_new_full"
    };

    private static readonly Dictionary<int, string> AccessNames = new()
    {
        [0] = "private ", [1] = "private ", [2] = "private protected ",
        [3] = "internal ", [4] = "protected ", [5] = "protected internal ", [6] = "public "
    };

    private static readonly Dictionary<int, string> TypeAccessNames = new()
    {
        [0] = "internal ", [1] = "public ", [2] = "public ", [3] = "private ",
        [4] = "protected ", [5] = "internal ", [6] = "private protected ", [7] = "protected internal "
    };

    public static readonly Dictionary<string, string> CondOps = new()
    {
        ["je"] = "==", ["jz"] = "==", ["jne"] = "!=", ["jnz"] = "!=",
        ["jl"] = "<", ["jnge"] = "<", ["jle"] = "<=", ["jng"] = "<=",
        ["jg"] = ">", ["jnle"] = ">", ["jge"] = ">=", ["jnl"] = ">=",
        ["jb"] = "<", ["jnae"] = "<", ["jc"] = "<", ["jbe"] = "<=", ["jna"] = "<=",
        ["ja"] = ">", ["jnbe"] = ">", ["jae"] = ">=", ["jnb"] = ">=", ["jnc"] = ">="
    };

    public static readonly HashSet<string> NoWrite =
        ["cmp", "test", "push", "call", "ret", "nop", "int3", "leave", "ucomiss", "ucomisd", "comiss", "comisd"];

    public static readonly Dictionary<string, string> RegAliases = BuildRegAliases();
    public static readonly Regex MemPrefixRegex = new(@"\b(?:byte|word|dword|qword|xmmword|tbyte) ptr ", Compiled);
    public static readonly Regex ImmRegex = new(@"^-?(?:0x[0-9a-fA-F]+|\d+)$", Compiled);
    public static readonly Regex AbsMemRegex = new(@"^\[(0x[0-9a-fA-F]+)]$", Compiled);
    public static readonly Regex RegDispRegex = new(@"^\[(\w+)(?:\s*([+-])\s*(0x[0-9a-fA-F]+|\d+))?]$", Compiled);
    public static readonly Regex TypeChainRegex = new(@"\b((?:[A-Za-z_]\w*\.)+)([A-Za-z_]\w*)", Compiled);
    public static readonly Regex GenericArityRegex = new(@"`\d+", Compiled);
    private static readonly Regex StackRegex = new(@"^\[esp(?:\s*\+\s*(0x[0-9a-fA-F]+|\d+))?]$", Compiled);
    private static readonly Regex SanitizeRegex = new(@"[<>:\""/\\|?*\x00-\x1f`]", Compiled);
    private static readonly Regex NewObjRegex = new(@"^(r\d+) = il2cpp_codegen_object_new\((.+)\);$", Compiled);
    private static readonly Regex GotoLocRegex = new(@"\bgoto (loc_\d+)\b", Compiled);
    private static readonly Regex BaseCtorRegex = new(@"^(\s*)(?:(?:MonoBehaviour|ScriptableObject|Component|Behaviour|Object)\.ctor\((?:this(?:, 0)?)?\)|[A-Za-z_]\w*\.ctor\(this(?:, 0)?\));$", Compiled);
    private static readonly Regex MangledMethodSuffixRegex = new(@"_m\d+(?:_gshared)?$", Compiled);
    private static readonly Regex TypeInfoVarRegex = new(@"_t\d+_il2cpp_TypeInfo_var$", Compiled);
    private static readonly Regex DataMethodVarRegex = new(@"_m\d+_(?:MethodInfo_var|MetadataUsageId|RuntimeMethod_var)$", Compiled);

    private static Dictionary<string, string> BuildRegAliases()
    {
        Dictionary<string, string> map = [];
        (string Base, string[] Subs)[] defs =
        [
            ("eax", ["ax", "al", "ah"]), ("ebx", ["bx", "bl", "bh"]),
            ("ecx", ["cx", "cl", "ch"]), ("edx", ["dx", "dl", "dh"]),
            ("esi", ["si"]), ("edi", ["di"]), ("ebp", ["bp"])
        ];
        foreach (var (baseReg, subs) in defs)
        {
            map[baseReg] = baseReg;
            foreach (var s in subs) map[s] = baseReg;
        }
        return map;
    }

    public static bool TryParseFlexInt(string s, out long value)
    {
        s = s.Trim();
        var neg = s.StartsWith('-');
        if (neg) s = s[1..];
        var ok = s.StartsWith("0x", OrdinalIgnoreCase)
            ? long.TryParse(s[2..], HexNumber, CultureInfo.InvariantCulture, out value)
            : long.TryParse(s, Integer, CultureInfo.InvariantCulture, out value);
        if (ok && neg) value = -value;
        return ok;
    }

    public static List<DisasmInsn> Disassemble(byte[] raw, uint va, IntelFormatter formatter)
    {
        var reader = new ByteArrayCodeReader(raw);
        var decoder = Decoder.Create(32, reader);
        decoder.IP = va;
        var endIp = va + (ulong)raw.Length;
        var output = new StringOutput();
        List<DisasmInsn> list = [];

        while (decoder.IP < endIp)
        {
            decoder.Decode(out var insn);
            if (insn.IsInvalid) break;
            formatter.Format(in insn, output);
            var formatted = output.ToStringAndReset();
            var sp = formatted.IndexOf(' ');
            var mnemonic = sp >= 0 ? formatted[..sp] : formatted;
            var opStr = sp >= 0 ? formatted[(sp + 1)..].Trim() : string.Empty;
            list.Add(new DisasmInsn((uint)insn.IP, insn.Length, mnemonic, opStr));
        }
        return list;
    }

    private static string SanitizeName(string name)
    {
        var res = SanitizeRegex.Replace(name, "_").Trim(' ', '.');
        return string.IsNullOrEmpty(res) ? "_" : res;
    }

    private static string MethodLabel(Il2CppMetadata meta, MethodDefinition m)
    {
        var td = meta.GetTypeDef(m.DeclaringType);
        var tName = td != null ? td.FullName : "?";
        var ps = string.Join(", ", meta.GetParametersOfMethod(m.Index).Select(p => meta.ResolveTypeName(p.TypeIndex)));
        return $"{tName}::{m.Name}({ps})";
    }

    public static string PrettyDataName(string name)
    {
        if (TypeInfoVarRegex.IsMatch(name))
            return TypeInfoVarRegex.Replace(name, string.Empty);
        if (DataMethodVarRegex.IsMatch(name))
            return DataMethodVarRegex.Replace(name, string.Empty).Replace("__ctor", ".ctor").Replace('_', '.');
        return name;
    }

    public static string PrettyCallee(string name)
    {
        if (name.EndsWith("@plt", Ordinal)) name = name[..^4];
        if (MangledHelperNames.TryGetValue(name, out var helper)) return helper;
        name = MangledMethodSuffixRegex.Replace(name, string.Empty);
        var p = name.IndexOf('(');
        var head = p >= 0 ? name[..p] : name;
        return head.Replace("::.", ".").Replace("::", ".").Replace("__ctor", ".ctor").Replace("__cctor", ".cctor");
    }

    public static (string Dst, string Src) SplitOps(string opStr)
    {
        var comma = opStr.IndexOf(',');
        return comma < 0 ? (opStr.Trim(), string.Empty) : (opStr[..comma].Trim(), opStr[(comma + 1)..].Trim());
    }

    private static (Func<int, string?> Resolver, Func<uint, int, string?> ResolveVa, uint[] TypePtrs)
        BuildIl2CppTypeResolver(Elf32Binary elf, Il2CppMetadata meta, uint metaRegVa)
    {
        var vals = elf.ReadU32Array(metaRegVa, 16);
        var typePtrs = elf.ReadU32Array(vals[7], (int)vals[6]);
        return (Resolve, ResolveVa, typePtrs);

        string? Resolve(int typeIdx)
        {
            if (typeIdx < 0 || typeIdx >= typePtrs.Length) return null;
            return ResolveVa(typePtrs[typeIdx], 0);
        }

        string? ResolveVa(uint tVa, int depth)
        {
            if (depth > 6) return null;
            var off = elf.VaToOffset(tVa);
            if (!off.HasValue) return null;

            var dataVal = BinaryPrimitives.ReadUInt32LittleEndian(elf.Data.AsSpan(off.Value, 4));
            var attrs = BinaryPrimitives.ReadUInt32LittleEndian(elf.Data.AsSpan(off.Value + 4, 4));
            var tEnum = (byte)((attrs >> 16) & 0xFFu);
            var prefix = ((attrs >> 29) & 1u) != 0 ? "ref " : string.Empty;

            if (PrimitiveTypeEnums.TryGetValue(tEnum, out var prim)) return $"{prefix}{prim}";

            switch (tEnum)
            {
                case 0x11:
                case 0x12:
                {
                    var td = meta.GetTypeDef((int)dataVal);
                    return td != null ? $"{prefix}{td.FullName}" : null;
                }
                case 0x0F:
                {
                    var inner = ResolveVa(dataVal, depth + 1);
                    return inner != null ? $"{prefix}{inner}*" : $"{prefix}void*";
                }
                case 0x10:
                {
                    var inner = ResolveVa(dataVal, depth + 1);
                    return inner != null ? $"ref {inner}" : "ref object";
                }
                case 0x1D:
                {
                    var inner = ResolveVa(dataVal, depth + 1);
                    return inner != null ? $"{prefix}{inner}[]" : $"{prefix}Array";
                }
                case 0x14:
                {
                    var subOff = elf.VaToOffset(dataVal);
                    if (subOff.HasValue)
                    {
                        var elemVa = BinaryPrimitives.ReadUInt32LittleEndian(elf.Data.AsSpan(subOff.Value, 4));
                        var rank = elf.Data[subOff.Value + 4];
                        var inner = ResolveVa(elemVa, depth + 1) ?? "object";
                        return $"{prefix}{inner}[{new string(',', Math.Max(rank - 1, 0))}]";
                    }
                    return $"{prefix}Array";
                }
                case 0x15:
                {
                    var gcOff = elf.VaToOffset(dataVal);
                    if (gcOff.HasValue)
                    {
                        var gTdIdx = BinaryPrimitives.ReadUInt32LittleEndian(elf.Data.AsSpan(gcOff.Value, 4));
                        var classInst = BinaryPrimitives.ReadUInt32LittleEndian(elf.Data.AsSpan(gcOff.Value + 4, 4));
                        var td = meta.GetTypeDef((int)gTdIdx);
                        var baseName = td != null ? td.FullName.Split('`')[0] : $"Generic#{gTdIdx}";
                        if (classInst == 0) return $"{prefix}{baseName}";
                        var ciOff = elf.VaToOffset(classInst);
                        if (!ciOff.HasValue) return $"{prefix}{baseName}";
                        var argc = BinaryPrimitives.ReadUInt32LittleEndian(elf.Data.AsSpan(ciOff.Value, 4));
                        var argv = BinaryPrimitives.ReadUInt32LittleEndian(elf.Data.AsSpan(ciOff.Value + 4, 4));
                        if (argc is <= 0 or > 16) return $"{prefix}{baseName}";
                        var argVas = elf.ReadU32Array(argv, (int)argc);
                        return $"{prefix}{baseName}<{string.Join(", ", argVas.Select(a => ResolveVa(a, depth + 1) ?? "object"))}>";
                    }
                    break;
                }
                case 0x13:
                case 0x1E:
                {
                    var gpIdx = (int)dataVal;
                    return gpIdx >= 0 && gpIdx < meta.GenericParameters.Count
                        ? $"{prefix}{meta.GenericParameters[gpIdx].Name}"
                        : $"{prefix}T";
                }
            }
            return null;
        }
    }

    private static (Dictionary<int, string> SpecNames, Dictionary<uint, string> VaNames) BuildGenericMethodMaps(
        Elf32Binary elf, Il2CppMetadata meta, uint codeRegVa, uint metaRegVa, Func<uint, int, string?> resolveVa)
    {
        var cVals = elf.ReadU32Array(codeRegVa, 12);
        var mVals = elf.ReadU32Array(metaRegVa, 16);
        var genPtrs = elf.ReadU32Array(cVals[5], (int)cVals[4]);

        var genInstsCnt = (int)mVals[2];
        var genInstsPtr = mVals[3];
        var gmtCnt = (int)mVals[4];
        var gmtPtr = mVals[5];
        var msCnt = (int)mVals[8];
        var msPtr = mVals[9];

        var genInstPtrs = elf.ReadU32Array(genInstsPtr, genInstsCnt);
        Dictionary<int, string> specNames = [];
        var msOff = elf.VaToOffset(msPtr);
        if (msOff.HasValue)
            for (var i = 0; i < msCnt; i++)
            {
                var off = msOff.Value + i * 12;
                var mdefIdx = BinaryPrimitives.ReadInt32LittleEndian(elf.Data.AsSpan(off, 4));
                var clsInstIdx = BinaryPrimitives.ReadInt32LittleEndian(elf.Data.AsSpan(off + 4, 4));
                var methInstIdx = BinaryPrimitives.ReadInt32LittleEndian(elf.Data.AsSpan(off + 8, 4));
                if (mdefIdx < 0 || mdefIdx >= meta.Methods.Count) continue;

                var m = meta.Methods[mdefIdx];
                var td = meta.GetTypeDef(m.DeclaringType);
                var tName = td != null ? td.FullName.Split('`')[0] : string.Empty;
                var clsArgs = clsInstIdx >= 0 ? FormatInst(clsInstIdx) : string.Empty;
                if (!string.IsNullOrEmpty(clsArgs)) tName = $"{tName}<{clsArgs}>";

                var mArgs = methInstIdx >= 0 ? FormatInst(methInstIdx) : string.Empty;
                var mName = !string.IsNullOrEmpty(mArgs) ? $"{m.Name}<{mArgs}>" : m.Name;
                var ps = string.Join(", ", meta.GetParametersOfMethod(m.Index).Select(p => meta.ResolveTypeName(p.TypeIndex)));
                specNames[i] = $"{tName}::{mName}({ps})";
            }

        Dictionary<uint, string> vaNames = [];
        var gmtOff = elf.VaToOffset(gmtPtr);
        if (!gmtOff.HasValue) return (specNames, vaNames);
        {
            for (var i = 0; i < gmtCnt; i++)
            {
                var off = gmtOff.Value + i * 12;
                var gmIdx = BinaryPrimitives.ReadInt32LittleEndian(elf.Data.AsSpan(off, 4));
                var mIdx = BinaryPrimitives.ReadInt32LittleEndian(elf.Data.AsSpan(off + 4, 4));
                if (mIdx < 0 || mIdx >= genPtrs.Length || !specNames.TryGetValue(gmIdx, out var sName)) continue;
                var va = genPtrs[mIdx];
                if (va != 0) vaNames.TryAdd(va, sName);
            }
        }

        return (specNames, vaNames);

        string FormatInst(int instIdx)
        {
            if (instIdx < 0 || instIdx >= genInstPtrs.Length) return string.Empty;
            var off = elf.VaToOffset(genInstPtrs[instIdx]);
            if (!off.HasValue) return string.Empty;
            var argc = BinaryPrimitives.ReadUInt32LittleEndian(elf.Data.AsSpan(off.Value, 4));
            var argv = BinaryPrimitives.ReadUInt32LittleEndian(elf.Data.AsSpan(off.Value + 4, 4));
            if (argc is 0 or > 16) return string.Empty;
            var argVas = elf.ReadU32Array(argv, (int)argc);
            return string.Join(", ", argVas.Select(a => resolveVa(a, 0) ?? "object"));
        }
    }

    private static Dictionary<uint, string> BuildMetadataUsageVaMap(
        Elf32Binary elf, Il2CppMetadata meta, uint metaRegVa, Dictionary<int, string> specNames)
    {
        var vals = elf.ReadU32Array(metaRegVa, 16);
        var destVas = elf.ReadU32Array(vals[15], (int)vals[14]);
        Dictionary<uint, string> vaMap = [];

        foreach (var pair in meta.EnumerateUsages())
        {
            if (pair.DestinationIndex >= destVas.Length) continue;
            var va = destVas[pair.DestinationIndex];
            if (va == 0 || vaMap.ContainsKey(va)) continue;

            var u = pair.Usage;
            var idx = pair.RawIndex;

            switch (u)
            {
                case StringLiteral:
                {
                    var sl = meta.GetStringLiteral(idx);
                    if (sl != null) vaMap[va] = $"\"{Il2CppMetadata.EscapeLiteral(sl)}\"";
                    break;
                }
                case TypeInfo or Il2CppType:
                    vaMap[va] = meta.ResolveTypeName(idx);
                    break;
                case MethodDef when idx >= 0 && idx < meta.Methods.Count:
                    vaMap[va] = MethodLabel(meta, meta.Methods[idx]);
                    break;
                case MethodRef when specNames.TryGetValue(idx, out var sName):
                    vaMap[va] = sName;
                    break;
                default:
                    vaMap[va] = meta.ResolveMetadataUsage(pair);
                    break;
            }
        }
        return vaMap;
    }

    private static Dictionary<int, int> BuildFieldOffsets(Elf32Binary elf, Il2CppMetadata meta, uint metaRegVa)
    {
        var vals = elf.ReadU32Array(metaRegVa, 16);
        var count = (int)vals[10];
        var ptr = vals[11];
        Dictionary<int, int> result = [];
        if (count == 0 || ptr == 0) return result;

        var table = elf.ReadU32Array(ptr, count);
        if (count == meta.Fields.Count)
        {
            for (var i = 0; i < table.Length; i++)
                if (table[i] < 0x100000u)
                    result[i] = (int)table[i];
        }
        else if (count == meta.TypeDefinitions.Count)
        {
            for (var i = 0; i < count; i++)
            {
                var td = meta.TypeDefinitions[i];
                var p = table[i];
                if (p == 0 || td.FieldCount <= 0) continue;
                var offsets = elf.ReadU32Array(p, td.FieldCount);
                for (var j = 0; j < offsets.Length; j++)
                    if (offsets[j] < 0x100000u)
                        result[td.FieldStart + j] = (int)offsets[j];
            }
        }
        return result;
    }

    public static List<DisasmInsn> TrimTrailingPadding(List<DisasmInsn> insns)
    {
        var end = insns.Count;
        while (end > 0)
        {
            var (_, _, m, op) = insns[end - 1];
            var isPad = m == "nop" || m == "int3" ||
                        (m == "xchg" && op is "ax, ax" or "eax, eax") ||
                        (m == "lea" && op is "esi, [esi]" or "edi, [edi]" or "esi, [esi + 0]" or "edi, [edi + 0]");
            if (!isPad) break;
            end--;
        }
        return end > 0 ? insns.GetRange(0, end) : insns;
    }

    public static int? ParsePicDisp(string opStr, string? picReg)
    {
        if (string.IsNullOrEmpty(picReg) || !opStr.Contains('[')) return null;
        var m = Match(opStr, $@"\[{Escape(picReg)}(?:_old)?(?:\s*([+-])\s*(0x[0-9a-fA-F]+|\d+))?]");

        if (!m.Success) return null;
        if (!m.Groups[1].Success) return 0;
        var sign = m.Groups[1].Value == "+" ? 1 : -1;
        var numStr = m.Groups[2].Value;
        var val = numStr.StartsWith("0x", OrdinalIgnoreCase)
            ? Convert.ToInt32(numStr[2..], 16)
            : int.Parse(numStr, CultureInfo.InvariantCulture);
        return sign * val;
    }

    public static int? StackSlot(string operand)
    {
        var cleaned = MemPrefixRegex.Replace(operand.Trim(), string.Empty);
        var m = StackRegex.Match(cleaned);
        if (!m.Success) return null;
        if (!m.Groups[1].Success) return 0;
        return TryParseFlexInt(m.Groups[1].Value, out var val) ? (int)val : 0;
    }

    public static List<string> CollectArgs(LiftState st, List<DisasmInsn> insns, int idx)
    {
        if (idx + 1 < insns.Count)
        {
            var nxt = insns[idx + 1];
            if (nxt.Mnemonic == "add" && nxt.OpStr.StartsWith("esp, ", Ordinal))
            {
                var immStr = nxt.OpStr.Split(',')[1].Trim();
                var n = TryParseFlexInt(immStr, out var bytes) ? (int)(bytes / 4) : 0;
                if (n is > 0 and <= 16)
                {
                    var take = Math.Min(n, st.Pushes.Count);
                    var start = st.Pushes.Count - take;
                    var got = new List<string>(n);
                    for (var i = st.Pushes.Count - 1; i >= start; i--) got.Add(st.Pushes[i]);
                    st.Pushes.RemoveRange(start, take);
                    return got;
                }
            }
        }

        List<string> args = [];
        var off = 0;
        while (st.Stack.TryGetValue(off, out var val) && args.Count < 16)
        {
            args.Add(val);
            off += 4;
        }
        return args;
    }

    public static void Kill(LiftState st, string operand)
    {
        if (!RegAliases.TryGetValue(operand.Trim(), out var baseReg)) return;
        st.Regs.Remove(baseReg);
        st.VCalls.KillReg(baseReg);
        var rx = new Regex($@"\b{Escape(baseReg)}\b");
        var repl = $"{baseReg}_old";
        foreach (var k in st.Regs.Keys.ToList()) st.Regs[k] = rx.Replace(st.Regs[k], repl);
        foreach (var k in st.Stack.Keys.ToList()) st.Stack[k] = rx.Replace(st.Stack[k], repl);
        for (var i = 0; i < st.Pushes.Count; i++) st.Pushes[i] = rx.Replace(st.Pushes[i], repl);
    }

    public static string LiftCond(LiftState st, int idx, string mn, string label)
    {
        if (!st.Cmp.HasValue || st.Cmp.Value.Idx != idx - 1) return string.Empty;
        var (_, a, b, kind) = st.Cmp.Value;
        var lhs = kind == "test" ? (a == b ? a : $"({a} & {b})") : a;
        var rhs = kind == "test" ? "0" : b;

        string op;
        if (CondOps.TryGetValue(mn, out var mapped)) op = mapped;
        else if (kind == "test" && a == b && (mn == "js" || mn == "jns")) op = mn == "js" ? "<" : ">=";
        else return string.Empty;

        return $"if ({lhs} {op} {rhs}) goto {label};";
    }

    public static void Assign(LiftState st, string reg, string val)
    {
        Kill(st, reg);
        var rx = new Regex($@"\b{Escape(reg)}\b");
        st.Regs[reg] = rx.Replace(val, $"{reg}_old");
    }

    private static Dictionary<int, string> BuildArgMap(Il2CppMetadata meta, MethodDefinition m)
    {
        Dictionary<int, string> result = [];
        var off = 4;
        if (!m.IsStatic)
        {
            result[off] = "this";
            off += 4;
        }
        foreach (var p in meta.GetParametersOfMethod(m.Index))
        {
            result[off] = string.IsNullOrEmpty(p.Name) ? $"arg{p.Index}" : p.Name;
            var tName = meta.ResolveTypeName(p.TypeIndex);
            off += tName is "long" or "ulong" or "double" ? 8 : 4;
        }
        return result;
    }

    public static Dictionary<int, (string Name, int TypeIndex)> BuildFieldMap(DumpContext ctx, TypeDefinition? td)
    {
        Dictionary<int, (string Name, int TypeIndex)> result = [];
        while (td != null)
        {
            foreach (var f in ctx.Meta.GetFieldsOfType(td.Index))
                if (ctx.FieldOffsets.TryGetValue(f.Index, out var off) && off >= 8 && !result.ContainsKey(off))
                {
                    result[off] = (f.Name, f.TypeIndex);
                }
            td = td.ParentIndex >= 0 ? ctx.Meta.GetTypeByTypeIndex(td.ParentIndex) : null;
        }
        return result;
    }

    private static int FieldAttrs(DumpContext ctx, FieldDefinition f)
    {
        if (f.TypeIndex < 0 || f.TypeIndex >= ctx.TypePtrs.Length) return 0;
        var off = ctx.Elf.VaToOffset(ctx.TypePtrs[f.TypeIndex]);
        if (!off.HasValue) return 0;
        return (int)(BinaryPrimitives.ReadUInt32LittleEndian(ctx.Elf.Data.AsSpan(off.Value + 4, 4)) & 0xFFFFu);
    }

    private static string FieldModifiers(int attrs)
    {
        var result = AccessNames.GetValueOrDefault(attrs & 7, "private ");
        if ((attrs & 0x40) != 0) result += "const ";
        else
        {
            if ((attrs & 0x10) != 0) result += "static ";
            if ((attrs & 0x20) != 0) result += "readonly ";
        }
        return result;
    }

    private static string MethodModifiers(MethodDefinition m, bool inInterface)
    {
        if (inInterface) return string.Empty;
        var result = AccessNames.GetValueOrDefault(m.Flags & 7, "private ");
        if ((m.Flags & 0x10) != 0) result += "static ";
        if ((m.Flags & 0x400) != 0) result += "abstract ";
        else if ((m.Flags & 0x40) != 0)
            result += (m.Flags & 0x100) != 0 ? "virtual " : ((m.Flags & 0x20) != 0 ? "sealed override " : "override ");
        return result;
    }

    private static List<string> RenderAttributes(DumpContext ctx, Imports imp, int attrIndex, string ind)
    {
        List<string> result = [];
        foreach (var t in ctx.Meta.GetCustomAttributes(attrIndex))
        {
            var name = imp.AttrName(ctx.Meta.ResolveTypeName(t, false));
            if (name != "CompilerGenerated" && name != "DebuggerBrowsable") result.Add($"{ind}[{name}]");
        }
        return result;
    }

    private static string FormatFieldValue(object dv) => dv switch
    {
        string s => $"\"{Il2CppMetadata.EscapeLiteral(s)}\"",
        char c => $"'{c}'",
        bool b => b ? "true" : "false",
        byte[] bytes => "new byte[] { " + string.Join(", ", bytes.Select(b => $"0x{b:x2}")) + " }",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => dv.ToString() ?? "null"
    };

    private static List<string> RenderMethod(
        DumpContext ctx, Imports imp, BodyLifter lifter, MethodDefinition m,
        string clsName, bool inInterface, int depth)
    {
        var meta = ctx.Meta;
        var ind = new string(' ', depth * 4);
        var result = RenderAttributes(ctx, imp, m.CustomAttributeIndex, ind);

        List<string> ps = [];
        ps.AddRange(from p in meta.GetParametersOfMethod(m.Index) let pType = imp.TypeName(meta.ResolveTypeName(p.TypeIndex)) let pName = string.IsNullOrEmpty(p.Name) ? $"arg{p.Index}" : p.Name select $"{pType} {pName}");

        var paramStr = string.Join(", ", ps);
        var gen = string.Empty;
        if (m.GenericContainerIndex >= 0)
        {
            var gps = meta.GetGenericParameters(m.GenericContainerIndex);
            if (gps.Count > 0) gen = "<" + string.Join(", ", gps.Select(gp => gp.Name)) + ">";
        }

        var mods = MethodModifiers(m, inInterface);
        var header = m.Name switch
        {
            ".ctor" => $"{ind}{mods}{clsName}({paramStr})",
            ".cctor" => $"{ind}static {clsName}()",
            _ => $"{ind}{mods}{imp.TypeName(meta.ResolveTypeName(m.ReturnType))} {m.Name}{gen}({paramStr})"
        };

        uint? va = null;
        if (m.MethodIndex >= 0 && m.MethodIndex < ctx.MethodPtrs.Length)
        {
            var v = ctx.MethodPtrs[m.MethodIndex];
            if (v >= ctx.TextVa && v < ctx.TextEnd) va = v;
        }

        if (!va.HasValue)
        {
            result.Add($"{header};");
            return result;
        }

        var pos = ctx.SortedVas.BinarySearch(va.Value);
        pos = pos >= 0 ? pos + 1 : ~pos;
        var endVa = pos < ctx.SortedVas.Count ? ctx.SortedVas[pos] : ctx.TextEnd;

        result.Add(header);
        result.Add($"{ind}{{");

        var td = meta.GetTypeDef(m.DeclaringType);
        var argMap = BuildArgMap(meta, m);
        var exprTypes = td != null
            ? new Dictionary<string, int> { ["this"] = td.ByvalTypeIndex }
            : new();

        foreach (var p in meta.GetParametersOfMethod(m.Index))
        {
            var pName = string.IsNullOrEmpty(p.Name) ? $"arg{p.Index}" : p.Name;
            if (p.TypeIndex >= 0)
                exprTypes[pName] = p.TypeIndex;
        }

        var isVoid = ctx.VoidVas.Contains(va.Value);
        var lines = lifter.Lift(va.Value, endVa, argMap, exprTypes, isVoid);

        List<string> cleaned = [];
        var skip = 0;
        var skipUntilLabel = false;

        for (var i = 0; i < lines.Count; i++)
        {
            var s = lines[i].Trim();

            if (skipUntilLabel)
            {
                if (s.StartsWith("loc_", Ordinal) && s.EndsWith(':'))
                    skipUntilLabel = false;
                else
                    continue;
            }

            if (skip > 0) { skip--; continue; }

            if (s.Contains("il2cpp_codegen_initialize_method("))
            {
                if (i + 1 < lines.Count && lines[i + 1].Trim().EndsWith("= 1;", Ordinal) && lines[i + 1].Contains(".field_"))
                    skip = 1;
                continue;
            }

            if (IsMatch(s, @"^(?:ebx|edi|esi)\.(?:field_[0-9a-fA-F]+)\s*=\s*1;$")) continue;

            if (i + 2 < lines.Count &&
                (s.Contains("+ 0xb2]") || s.Contains("+ 0xb1]") || s.Contains("+ 0xaa]") || s.Contains(".field_b2]") || s.Contains(".field_b1]") || s.Contains(".field_aa]")) &&
                lines[i + 1].Trim().StartsWith("if (", Ordinal) && lines[i + 1].Contains(" goto ") &&
                lines[i + 2].Contains("il2cpp_runtime_class_init("))
            {
                skip = 2;
                continue;
            }
            
            if (s.Contains("+ 0xb2]") || s.Contains("+ 0xb1]") || s.Contains("+ 0xaa]"))
            {
                continue;
            }

            if (i + 1 < lines.Count && (s.Contains("+ 0x60]") || s.Contains("+ 0x5c]")) &&
                lines[i + 1].Contains("il2cpp_runtime_class_init("))
            {
                skip = 1;
                continue;
            }

            if (s.Contains("RaiseNullReferenceException("))
            {
                cleaned.Add("    throw new NullReferenceException();");
                skipUntilLabel = true;
                continue;
            }

            if (i + 4 < lines.Count &&
                (s.Contains("+ 0xb2]") || s.Contains("+ 0xb1]") || s.Contains("+ 0xaa]")) &&
                lines[i + 1].Trim().StartsWith("goto loc_", Ordinal) &&
                lines[i + 2].Trim().StartsWith("loc_", Ordinal) && lines[i + 2].Trim().EndsWith(':') &&
                lines[i + 3].Contains("il2cpp_runtime_class_init("))
            {
                skip = 3;
                continue;
            }

            if (i + 2 < lines.Count &&
                s.Contains("il2cpp_isinst(") && s.Contains("+ 0x18]]") &&
                lines[i + 1].Trim().StartsWith("if (", Ordinal) && lines[i + 1].Contains(" goto ") &&
                lines[i + 2].Trim().StartsWith("il2cpp_throw(", Ordinal))
            {
                if (cleaned.Count > 0 && cleaned[^1].Trim().EndsWith(" goto " + lines[i + 1].Trim().Split(" goto ")[1], Ordinal))
                    cleaned.RemoveAt(cleaned.Count - 1);
                skip = 2;
                continue;
            }

            if (s.Contains("il2cpp_throw("))
            {
                skipUntilLabel = true;
                continue;
            }

            if (i + 3 < lines.Count &&
                IsMatch(s, @"^if \((?:dx|bp|cx|ax) == 0\) goto loc_\d+;$") &&
                lines[i + 1].Trim().StartsWith("loc_", Ordinal) && lines[i + 1].Trim().EndsWith(':') &&
                lines[i + 2].Contains("*8]") &&
                lines[i + 3].Contains(" goto "))
            {
                skip = 3;
                continue;
            }

            if (s.StartsWith("if (", Ordinal) && s.Contains("+ 0xac]")) continue;
            if (s.StartsWith("if (", Ordinal) && s.Contains("*4 - 4]")) continue;
            if (s.StartsWith("if ([edx + ") && s.Contains("*8]")) continue;
            if (s.StartsWith("if ([") && s.Contains("*8] == ")) continue;

            if (s.Contains("il2cpp_type_init(")) continue;
            if (s.Contains("il2cpp_interface_lookup(")) continue;
            if (s.Contains("il2cpp_interface_method_lookup(")) continue;
            if (s.StartsWith("sub_01FFF7C0(")) continue;
            if (s.StartsWith("sub_01117CF0(")) continue;
            if (s.Contains("il2cpp_get_generic_virtual_method(")) continue;
            if (s == "System.Object.ctor();") continue;
            if (i + 2 < lines.Count &&
                IsMatch(s, @"^if \((?:di|si|dx|bp|cx|ax) == 0\) goto loc_\d+;$") &&
                lines[i + 1].Trim().StartsWith("loc_", Ordinal) && lines[i + 1].Trim().EndsWith(':'))
            {
                var selfLbl = lines[i + 1].Trim()[..^1];
                if (lines[i + 2].Trim().EndsWith($"goto {selfLbl};", Ordinal))
                {
                    skip = 2;
                    continue;
                }
            }
            if (s.Contains("il2cpp_unwind") || s.Contains("_Unwind_Resume") || s.Contains("__cxa_")) continue;
            if (s.Contains("il2cpp_is_assignable_from") || s.Contains("il2cpp_cast_check")) continue;
            if (s.Contains("ArrayTypeMismatchException") || s.Contains("IndexOutOfRangeException") || s.Contains("InvalidCastException")) continue;
            if (s.StartsWith("if (-1 > 0) goto ")) continue;
            if (s.Contains("[ebx - 0x120]")) continue;
            cleaned.Add(lines[i]);
        }

        if (isVoid && cleaned.Count > 0 && cleaned[^1].Trim() == "return;") cleaned.RemoveAt(cleaned.Count - 1);

        List<string> merged = [];
        var idx = 0;
        while (idx < cleaned.Count)
        {
            var mNew = NewObjRegex.Match(cleaned[idx].Trim());
            if (mNew.Success && idx + 1 < cleaned.Count)
            {
                var vName = mNew.Groups[1].Value;
                var tName = mNew.Groups[2].Value.Trim();
                if (tName.StartsWith('[') && tName.EndsWith(']') && !tName.Contains('+'))
                    tName = tName[1..^1];
                var ctorRx = new Regex($@"^(?:r\d+ = )?[\w\.<>, ]+\.ctor\({Escape(vName)}(?:,\s*(.*))?\);$");
                var mCtor = ctorRx.Match(cleaned[idx + 1].Trim());
                if (mCtor.Success)
                {
                    var ctorArgs = mCtor.Groups[1].Success ? mCtor.Groups[1].Value : string.Empty;
                    merged.Add($"    {vName} = new {tName}({ctorArgs});");
                    idx += 2;
                    continue;
                }
            }
            merged.Add(cleaned[idx]);
            idx++;
        }

        cleaned = merged;
        HashSet<string> nreLocs = [];
        
        for (var i = 0; i < cleaned.Count - 1; i++)
        {
            var t = cleaned[i].Trim();
            if (!t.StartsWith("loc_", Ordinal) || !t.EndsWith(':')) continue;
            for (var j = i + 1; j < cleaned.Count; j++)
            {
                var next = cleaned[j].Trim();
                if (next.StartsWith("loc_", Ordinal) && next.EndsWith(':')) continue;
                if (next == "throw new NullReferenceException();") nreLocs.Add(t[..^1]);
                break;
            }
        }
        cleaned.RemoveAll(l =>
        {
            var t = l.Trim();
            if (t == "throw new NullReferenceException();") return true;
            var mt = Match(t, @"^if \(.+ == 0\) goto (loc_\d+);$");
            return mt.Success && nreLocs.Contains(mt.Groups[1].Value);
        });

        for (var i = cleaned.Count - 2; i >= 0; i--)
        {
            var cur = cleaned[i].Trim();
            var next = cleaned[i + 1].Trim();
            var mt = Match(cur, @"^(?:if \(.+\) )?goto (loc_\d+);$");
            if (mt.Success && next == mt.Groups[1].Value + ":")
                cleaned.RemoveAt(i);
        }
        if (isVoid)
            while (cleaned.Count > 0 && cleaned[^1].Trim() == "return;")
                cleaned.RemoveAt(cleaned.Count - 1);

        HashSet<string> usedBeforeDead = [];
        foreach (Match gm in GotoLocRegex.Matches(string.Join("\n", cleaned))) usedBeforeDead.Add(gm.Groups[1].Value);
        cleaned.RemoveAll(l =>
        {
            var t = l.Trim();
            return t.StartsWith("loc_", Ordinal) && t.EndsWith(':') && !usedBeforeDead.Contains(t[..^1]);
        });

        for (var i = cleaned.Count - 3; i >= 0; i--)
        {
            if (i + 2 >= cleaned.Count) continue;
            var a = cleaned[i].Trim();
            var b = cleaned[i + 1].Trim();
            var c = cleaned[i + 2].Trim();
            if (IsMatch(a, @"^if \((?:di|si|dx|bp|cx|ax) == 0\) goto loc_\d+;$") &&
                b.StartsWith("loc_", Ordinal) && b.EndsWith(':') &&
                c.EndsWith($"goto {b[..^1]};", Ordinal))
                cleaned.RemoveRange(i, 3);
        }

        
        var dead = false;
        cleaned.RemoveAll(l =>
        {
            var t = l.Trim();
            if (t.StartsWith("loc_", Ordinal) && t.EndsWith(':')) { dead = false; return false; }
            if (dead) return true;
            if ((t.StartsWith("return", Ordinal) && t.EndsWith(';')) || IsMatch(t, @"^goto loc_\d+;$"))
                dead = true;
            return false;
        });
        
        HashSet<string> usedLocs = [];
        foreach (Match gm in GotoLocRegex.Matches(string.Join("\n", cleaned))) usedLocs.Add(gm.Groups[1].Value);

        var thisFieldMap = BuildFieldMap(ctx, td);

        List<string> bodyLines = [];
        
        HashSet<string> thisAliases = [];
        if (td != null && thisFieldMap.Count > 0)
        {
            Dictionary<string, HashSet<int>> localOffs = [];
            foreach (var ln in cleaned)
            {
                foreach (Match lm in Matches(ln, @"\[esp \+ 0x([0-9a-fA-F]+)\](?:\s*\+\s*0x([0-9a-fA-F]+))?"))
                {
                    if (!lm.Groups[2].Success) continue;
                    var key = "local_" + lm.Groups[1].Value;
                    var off = Convert.ToInt32(lm.Groups[2].Value, 16);
                    if (!localOffs.TryGetValue(key, out var set))
                        localOffs[key] = set = [];
                    set.Add(off);
                }
            }
            foreach (var (k, offs) in localOffs)
            {
                var hits = offs.Count(o => thisFieldMap.ContainsKey(o));
                if (hits >= 1 && hits == offs.Count && offs.Any(o => o >= 0x40))
                    thisAliases.Add(k);
            }
        }

        
        foreach (var ln in cleaned)
        {
            var trimmed = ln.Trim();
            if (trimmed.StartsWith("loc_", Ordinal) && trimmed.EndsWith(':') && !usedLocs.Contains(trimmed[..^1]))
                continue;

            var replaced = ln.Replace("0xffffffff", "-1", OrdinalIgnoreCase);
            replaced = Replace(replaced, "<([^>]+)>k__BackingField", "$1");
            replaced = BaseCtorRegex.Replace(replaced, "$1base();");
            replaced = Replace(replaced, @"\bil2cpp_codegen_object_new\(\[([^\]]+)\]\)", "new $1()");
            replaced = Replace(replaced, @"\bil2cpp_array_new_specific\(\[([^\]]+)\],\s*([^)]+)\)", "new $1[$2]");
            replaced = Replace(replaced, @"\[esp \+ 0x([0-9a-fA-F]+)\]", "local_$1");
            foreach (var alias in thisAliases)
                replaced = Replace(replaced, $@"\b{Escape(alias)}\b", "this");

            replaced = Replace(replaced, @"\(\*\[\w+ \+ \w+\*8 \+ 0x([0-9a-fA-F]+)\]\)\((.*)\);", "icall_$1($2);");
            replaced = Replace(replaced, @"\bthis \+ 0x([0-9a-fA-F]+)\b", match =>
            {
                var off = Convert.ToInt32(match.Groups[1].Value, 16);
                return thisFieldMap.TryGetValue(off, out var fi) ? $"this.{fi.Name}" : $"this.field_{match.Groups[1].Value}";
            });

            replaced = Replace(replaced, @"\[\[\[([^\]]+)\] \+ 0x50\]\]", "$1.static_fields");
            replaced = Replace(replaced, @"\[\[([^\]]+)\] \+ 0x50\]", "$1.static_fields");

            replaced = Replace(replaced,
                @"\(\*\[\[([^\]]+)\] \+ 0x([0-9a-fA-F]+)\]\)\(\1(?:,\s*(.*?))?,\s*\[\[\1\] \+ 0x[0-9a-fA-F]+\]\);",
                match => match.Groups[3].Success
                    ? $"{match.Groups[1].Value}.vcall_{match.Groups[2].Value}({match.Groups[3].Value});"
                    : $"{match.Groups[1].Value}.vcall_{match.Groups[2].Value}();");

            replaced = Replace(replaced,
                @"\(\*\[\[([^\]]+)\] \+ 0x([0-9a-fA-F]+)\]\)\((?:\1(?:,\s*([^)]*))?)?\);",
                match => match.Groups[3].Success && match.Groups[3].Value.Length > 0
                    ? $"{match.Groups[1].Value}.vcall_{match.Groups[2].Value}({match.Groups[3].Value});"
                    : $"{match.Groups[1].Value}.vcall_{match.Groups[2].Value}();");

            for (var pass = 0; pass < 3; pass++)
                replaced = Replace(replaced, @"\[([^\[\]]+) \+ 0x([0-9a-fA-F]+)\]", "$1.field_$2");

            replaced = Replace(replaced, @"\[([A-Za-z_][\w\.]*\.field_[0-9a-fA-F]+)\]", "$1");
            replaced = Replace(replaced, @"\b([A-Za-z_][\w\.]*)\.field_50\b", "$1.static_fields");
            replaced = Replace(replaced,
                @"(\b[A-Za-z_][\w\.]*\.)([A-Za-z_]\w*)<object>\(([^;]*?),\s*\[[A-Za-z_<>][\w\.<>, ]*::\2<([^>]+)>\([^\]]*\)\]\)",
                "$1$2<$4>($3)");

            replaced = Replace(replaced, @",\s*\[[A-Za-z_<>][\w\.<>, ]*::[A-Za-z_\.]\w*\([^\]]*\)\](?=\))", string.Empty);
            replaced = Replace(replaced, @"(<[^>()]*>\.\w+\([^;]*),\s*\[\[(?:ebx|esi|edi|ebp)(?:_old)?\s*[+-]\s*0x[0-9a-fA-F]+\]\](?=\))", "$1");
            replaced = Replace(replaced, @"\[(""[^""]*"")\]", "$1");
            replaced = Replace(replaced, @"\bnew \[([A-Za-z_<>\w., ]+)\]\(", "new $1(");
            replaced = Replace(replaced, @"(?<=[=!<>]=?\s*|\(|,\s*)\[([A-Za-z_][\w<>\.,]*)\](?=[\s;,\)])", "$1");
            replaced = Replace(replaced, @"(?:[A-Za-z_]\w*\.)*String\.op_Equality\(([^,]+),\s*([^)]+)\)", "($1 == $2)");
            replaced = Replace(replaced, @"(?:[A-Za-z_]\w*\.)*Object\.op_Inequality\(([^,]+),\s*([^)]+)\)", "($1 != $2)");
            replaced = Replace(replaced, @"(?:[A-Za-z_]\w*\.)*Object\.op_Equality\(([^,]+),\s*([^)]+)\)", "($1 == $2)");
            replaced = Replace(replaced, @"(?:[A-Za-z_]\w*\.)*String\.Concat\(([^,]+),\s*([^,)]+)\)", "$1 + $2");

            replaced = Replace(replaced, $@"\b{Escape(clsName)}\.(\w+)\(this(?:,\s*)?", "this.$1(");
            replaced = Replace(replaced, @"\bnew ([A-Za-z_][\w<>, .]*)\((?:\[[^\]]+::\.ctor\(\)\]|[A-Za-z_][\w<>, .]*::\.ctor\(\))\)", "new $1()");
            replaced = Replace(replaced, @"\[([A-Za-z_<>][\w<>, .]*::[A-Za-z_<>\.]\w*\([^\]]*\))\]", "$1");
            replaced = Replace(replaced, @"\b(?:System\.)?Type\.GetTypeFromHandle\(([^)]+)\)", "typeof($1)");

            replaced = Replace(replaced, @"\b(?:[A-Za-z_]\w*(?:<[^>()]*>)?\.)*get_Item\(([^,]+),\s*([^,)]+)(?:,\s*[^)]+)?\)", "$1[$2]");
            replaced = Replace(replaced, @"\b(?:[A-Za-z_]\w*(?:<[^>()]*>)?\.)*set_Item\(([^,]+),\s*([^,]+),\s*([^,)]+)(?:,\s*[^)]+)?\);", "$1[$2] = $3;");
            replaced = Replace(replaced, @"\b((?:[A-Za-z_]\w*(?:<[^>()]*>)?\.)+)get_(\w+)\(\)", "$1$2");
            replaced = Replace(replaced, @"\b(?:[A-Za-z_]\w*(?:<[^>()]*>)?\.)*get_(\w+)\(([^,)]+)(?:,\s*[^)]+)?\)", "$2.$1");
            replaced = Replace(replaced, @"\b((?:[A-Za-z_]\w*(?:<[^>()]*>)?\.)+)set_(\w+)\(([^,)]+)\);", "$1$2 = $3;");
            replaced = Replace(replaced, @"\b(?:[A-Za-z_]\w*(?:<[^>()]*>)?\.)*set_(\w+)\(([^,]+),\s*([^)]+)\);", "$2.$1 = $3;");
            replaced = Replace(replaced, @"(?<=[=<>!,\(]\s*)0x([0-9a-fA-F]{1,4})(?=[\s;,\)])", match => Convert.ToInt32(match.Groups[1].Value, 16).ToString(CultureInfo.InvariantCulture));
            replaced = Replace(replaced, @"\bthis\.(\w+)\s*=\s*(0x[0-9a-fA-F]{8});", match =>
            {
                var fName = match.Groups[1].Value;
                var fInfo = thisFieldMap.Values.FirstOrDefault(v => v.Name == fName);
                if (fInfo.Name == null || meta.ResolveTypeName(fInfo.TypeIndex) != "float" ||
                    !int.TryParse(match.Groups[2].Value[2..], HexNumber, CultureInfo.InvariantCulture, out var bits))
                    return match.Value;
                var fv = BitConverter.Int32BitsToSingle(bits);
                return float.IsFinite(fv) ? $"this.{fName} = {fv.ToString("G7", CultureInfo.InvariantCulture)}f;" : match.Value;
            });

            bodyLines.Add(imp.Shorten(replaced.TrimStart()));
        }

        for (var i = bodyLines.Count - 2; i >= 0; i--)
        {
            var mDef = Match(bodyLines[i], @"^(r\d+) = (typeof\([^;]+\));$");
            if (!mDef.Success) continue;
            var rName = mDef.Groups[1].Value;
            var rExpr = mDef.Groups[2].Value;
            var rx = new Regex($@"\b{Escape(rName)}\b");
            if (rx.Matches(bodyLines[i + 1]).Count == 1 && !bodyLines.Skip(i + 2).Any(l => rx.IsMatch(l)))
            {
                bodyLines[i + 1] = rx.Replace(bodyLines[i + 1], rExpr);
                bodyLines.RemoveAt(i);
            }
        }

        result.AddRange(CfgStructurizer.Structurize(bodyLines, ind + "    "));
        result.Add($"{ind}}}");
        return result;
    }

    private static List<string> RenderType(DumpContext ctx, TypeDefinition td, int depth, Imports imp, BodyLifter lifter)
    {
        var meta = ctx.Meta;
        var ind = new string(' ', depth * 4);
        var inner = new string(' ', (depth + 1) * 4);
        var clsName = td.Name.Split('`')[0];
        var lines = RenderAttributes(ctx, imp, td.CustomAttributeIndex, ind);

        var gen = string.Empty;
        if (td.GenericContainerIndex >= 0)
        {
            var gps = meta.GetGenericParameters(td.GenericContainerIndex);
            if (gps.Count > 0) gen = "<" + string.Join(", ", gps.Select(gp => gp.Name)) + ">";
        }

        var vis = TypeAccessNames.GetValueOrDefault((int)(td.Flags & 7u), "internal ");
        var mods = string.Empty;
        string kind;
        if (td.IsInterface) kind = "interface";
        else if (td.IsEnum) kind = "enum";
        else if (td.IsValueType) kind = "struct";
        else
        {
            kind = "class";
            mods = td is { IsAbstract: true, IsSealed: true } ? "static "
                : td.IsAbstract ? "abstract "
                : td.IsSealed ? "sealed " : string.Empty;
        }

        List<string> bases = [];
        if (td.ParentIndex >= 0 && td is { IsValueType: false, IsEnum: false })
        {
            var pName = meta.ResolveTypeName(td.ParentIndex, false);
            if (pName != "System.Object") bases.Add(imp.TypeName(pName));
        }

        bases.AddRange(meta.GetInterfaces(td.Index).Select(ifaceTi => imp.TypeName(meta.ResolveTypeName(ifaceTi, false))));

        lines.Add($"{ind}{vis}{mods}{kind} {clsName}{gen}{(bases.Count > 0 ? " : " + string.Join(", ", bases) : string.Empty)}");
        lines.Add($"{ind}{{");

                List<List<string>> sections = [];
        var typeFields = meta.GetFieldsOfType(td.Index);
        var typeMethods = meta.GetMethodsOfType(td.Index);
        var methodByName = typeMethods
            .GroupBy(m => m.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        List<string> fLines = [];
        List<string> pLines = [];
        HashSet<string> skipMethods = new(StringComparer.Ordinal);

        foreach (var f in typeFields)
        {
            var dv = meta.GetFieldDefaultValue(f.Index);
            if (td.IsEnum)
            {
                if (f.Name != "value__")
                    fLines.Add($"{inner}{f.Name} = {(dv != null ? FormatFieldValue(dv) : "0")},");
                continue;
            }

            var bfMatch = Match(f.Name, @"^<([^>]+)>k__BackingField$");
            if (bfMatch.Success)
            {
                var propName = bfMatch.Groups[1].Value;
                methodByName.TryGetValue($"get_{propName}", out var getter);
                methodByName.TryGetValue($"set_{propName}", out var setter);

                var mainAccessor = getter ?? setter;
                if (mainAccessor != null)
                {
                    var propVis = AccessNames.GetValueOrDefault(mainAccessor.Flags & 7, "private ");
                    var propStatic = mainAccessor.IsStatic ? "static " : string.Empty;
                    var propType = imp.TypeName(meta.ResolveTypeName(f.TypeIndex));

                    List<string> acc = [];
                    if (getter != null)
                    {
                        var gVis = AccessNames.GetValueOrDefault(getter.Flags & 7, "private ");
                        acc.Add(gVis != propVis ? $"{gVis}get;" : "get;");
                        skipMethods.Add(getter.Name);
                    }
                    if (setter != null)
                    {
                        var sVis = AccessNames.GetValueOrDefault(setter.Flags & 7, "private ");
                        acc.Add(sVis != propVis ? $"{sVis}set;" : "set;");
                        skipMethods.Add(setter.Name);
                    }

                    var dvStrBf = dv != null ? $" = {FormatFieldValue(dv)};" : string.Empty;
                    pLines.Add($"{inner}{propVis}{propStatic}{propType} {propName} {{ {string.Join(" ", acc)} }}{dvStrBf}");
                    continue;
                }
            }

            var attrs = FieldAttrs(ctx, f);
            fLines.AddRange(RenderAttributes(ctx, imp, f.CustomAttributeIndex, inner));
            var dvStr = dv != null ? $" = {FormatFieldValue(dv)}" : string.Empty;
            fLines.Add($"{inner}{FieldModifiers(attrs)}{imp.TypeName(meta.ResolveTypeName(f.TypeIndex))} {f.Name}{dvStr};");
        }
        if (fLines.Count > 0) sections.Add(fLines);
        if (pLines.Count > 0) sections.Add(pLines);

        var eLines = meta.GetEventsOfType(td.Index)
            .Select(e => $"{inner}event {imp.TypeName(meta.ResolveTypeName(e.TypeIndex))} {e.Name};").ToList();
        if (eLines.Count > 0) sections.Add(eLines);

        foreach (var m in typeMethods)
        {
            if (skipMethods.Contains(m.Name)) continue;
            sections.Add(RenderMethod(ctx, imp, lifter, m, clsName, td.IsInterface, depth + 1));
        }


        foreach (var nested in meta.GetNestedTypes(td.Index))
            sections.Add(RenderType(ctx, nested, depth + 1, imp, lifter));

        for (var i = 0; i < sections.Count; i++)
        {
            if (i > 0) lines.Add(string.Empty);
            lines.AddRange(sections[i]);
        }

        lines.Add($"{ind}}}");
        return lines;
    }

    private static void WriteTypeFile(DumpContext ctx, BodyLifter lifter, TypeDefinition td, string asmDir)
    {
        var ownNs = td.Namespace;
        var imp = new Imports(ctx.KnownNs, ownNs, td.Name.Split('`')[0]);
        var body = RenderType(ctx, td, string.IsNullOrEmpty(ownNs) ? 0 : 1, imp, lifter);

        var usings = imp.Used.OrderBy(n => !(n == "System" || n.StartsWith("System.", Ordinal))).ThenBy(n => n, StringComparer.Ordinal).ToList();
        List<string> result = [];
        foreach (var u in usings) result.Add($"using {u};");
        if (usings.Count > 0) result.Add(string.Empty);
        if (!string.IsNullOrEmpty(ownNs))
        {
            result.Add($"namespace {ownNs}");
            result.Add("{");
            result.AddRange(body);
            result.Add("}");
        }
        else result.AddRange(body);

        var nsParts = ownNs.Split('.', StringSplitOptions.RemoveEmptyEntries).Select(SanitizeName).ToArray();
        var targetDir = nsParts.Length > 0 ? Path.Combine([asmDir, .. nsParts]) : asmDir;
        CreateDirectory(targetDir);
        File.WriteAllText(Path.Combine(targetDir, $"{SanitizeName(td.Name)}.cs"), string.Join("\n", result) + "\n", Encoding.UTF8);
    }

    private static bool NamespaceAllowed(string ns) =>
        string.IsNullOrEmpty(NamespaceFilter) || ns == NamespaceFilter || ns.StartsWith(NamespaceFilter + ".", Ordinal);

    public static void Main()
    {
        var elf = Elf32Binary.FromFile(SoPath);
        var meta = Il2CppMetadata.FromFile(MetaPath);

        var (typeResolver, resolveVa, typePtrs) = BuildIl2CppTypeResolver(elf, meta, KnownMetaRegVa);
        meta.ExternalTypeResolver = typeResolver;

        var codeVals = elf.ReadU32Array(KnownCodeRegVa, 12);
        var methodCnt = (int)codeVals[0];
        var methodPtrsVa = codeVals[1];
        var genCnt = (int)codeVals[4];
        var genPtrsVa = codeVals[5];
        var methodPtrs = elf.ReadU32Array(methodPtrsVa, methodCnt);
        var genPtrs = elf.ReadU32Array(genPtrsVa, genCnt);

        var (specNames, genVaNames) = BuildGenericMethodMaps(elf, meta, KnownCodeRegVa, KnownMetaRegVa, resolveVa);
        var pltNames = elf.ParsePltSymbols();
        var (dynFuncs, dynObjs, dynFuncByName) = elf.ParseDynsym();

        Dictionary<uint, uint> pltToRealVa = [];
        foreach (var kv in pltNames)
            if (dynFuncByName.TryGetValue(kv.Value, out var realVa))
                pltToRealVa[kv.Key] = realVa;

        var usageMap = BuildMetadataUsageVaMap(elf, meta, KnownMetaRegVa, specNames);
        var fieldOffsets = BuildFieldOffsets(elf, meta, KnownMetaRegVa);
        var textSec = elf.Sections[".text"];
        var textVa = textSec.Addr;
        var textEnd = textVa + textSec.Size;
        var bssStart = 0u;
        var bssEnd = 0u;
        if (elf.Sections.TryGetValue(".bss", out var bssSec))
        {
            bssStart = bssSec.Addr;
            bssEnd = bssSec.Addr + bssSec.Size;
        }

        var funcNames = new Dictionary<uint, string>(RuntimeHelpers);
        foreach (var kv in dynFuncs)
        {
            if (funcNames.ContainsKey(kv.Key)) continue;
            funcNames[kv.Key] = MangledHelperNames.TryGetValue(kv.Value, out var helper) ? helper : kv.Value;
        }
        foreach (var kv in genVaNames) funcNames[kv.Key] = kv.Value;

        HashSet<uint> voidVas = [];
        Dictionary<uint, int> retTypes = [];
        Dictionary<uint, MethodDefinition> metaMethods = [];

        foreach (var m in meta.Methods)
            if (m.MethodIndex >= 0 && m.MethodIndex < methodPtrs.Length)
            {
                var va = methodPtrs[m.MethodIndex];
                if (va < textVa || va >= textEnd) continue;
                funcNames[va] = MethodLabel(meta, m);
                if (meta.ResolveTypeName(m.ReturnType) == "void") voidVas.Add(va);
                retTypes.TryAdd(va, m.ReturnType);
                metaMethods.TryAdd(va, m);
            }

        HashSet<uint> allVas = [];
        foreach (var va in methodPtrs) if (va >= textVa && va < textEnd) allVas.Add(va);
        foreach (var va in genPtrs) if (va >= textVa && va < textEnd) allVas.Add(va);
        foreach (var va in funcNames.Keys) if (va >= textVa && va < textEnd) allVas.Add(va);

        var sortedVas = allVas.OrderBy(v => v).ToList();
        sortedVas.Add(textEnd);

        var formatter = new IntelFormatter
        {
            Options =
            {
                HexPrefix = "0x",
                HexSuffix = null,
                SmallHexNumbersInDecimal = true,
                LeadingZeros = false,
                UppercaseHex = false,
                SpaceAfterOperandSeparator = true,
                SpaceBetweenMemoryAddOperators = true,
                AddLeadingZeroToHexNumbers = true
            }
        };

        var knownNs = new HashSet<string>(meta.TypeDefinitions.Where(td => !string.IsNullOrEmpty(td.Namespace)).Select(td => td.Namespace));
        var ctx = new DumpContext
        {
            Elf = elf, Meta = meta, Formatter = formatter,
            MethodPtrs = methodPtrs, TypePtrs = typePtrs,
            TextVa = textVa, TextEnd = textEnd, BssStart = bssStart, BssEnd = bssEnd, SortedVas = sortedVas,
            FuncNames = funcNames, PltNames = pltNames, PltToRealVa = pltToRealVa,
            UsageMap = usageMap, DataNames = dynObjs,
            VoidVas = voidVas, FieldOffsets = fieldOffsets, KnownNs = knownNs,
            RetTypes = retTypes, MetaMethods = metaMethods
        };

        var lifter = new BodyLifter(ctx);
        CreateDirectory(OutDir);
        var asmFolder = ImageName.EndsWith(".dll", Ordinal) ? ImageName[..^4] : ImageName;
        foreach (var img in meta.Images)
        {
            if (img.Name != ImageName) continue;
            var asmDir = Path.Combine(OutDir, asmFolder);
            for (var tdIdx = img.TypeStart; tdIdx < img.TypeStart + img.TypeCount; tdIdx++)
            {
                var td = meta.GetTypeDef(tdIdx);
                if (td is not { DeclaringTypeIndex: < 0 }) continue;
                if (!NamespaceAllowed(td.Namespace)) continue;
                if (td is { MethodCount: 0, FieldCount: 0, NestedTypeCount: 0 }) continue;
                WriteTypeFile(ctx, lifter, td, asmDir);
            }
        }
    }
}