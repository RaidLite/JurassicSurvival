using System.Globalization;
using System.Text.RegularExpressions;

namespace Decompiler.Lifting;

public sealed class VirtualCallTracker
{
    public readonly record struct VCallSlot(
        string? Receiver,
        string? InterfaceOrType,
        int? Slot,
        int? Offset
    );

    private static readonly Regex DerefRegRegex = new(
        @"^(?:dword ptr\s+)?\[(\w+)(?:_old)?(?:\s*\+\s*(0x[0-9a-fA-F]+|\d+))?\]$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex TrailingMethodInfoRegex = new(
        @"^\[(\w+)(?:_old)?\s*\+\s*(?:0x)?4\]$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex VtableLeaRegex = new(
        @"\[(\w+)(?:\s*\+\s*\w+\s*\*\s*8)?(?:\s*\+\s*(0x[0-9a-fA-F]+|\d+))?\]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly Dictionary<string, VCallSlot> _regSlots = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, VCallSlot> _stackSlots = new();

    public void Reset()
    {
        _regSlots.Clear();
        _stackSlots.Clear();
    }

    public void KillReg(string reg)
    {
        _regSlots.Remove(reg.Trim());
    }

    public void OnMov(string dst, string src, int? dstStackSlot, int? srcStackSlot)
    {
        dst = dst.Trim();
        src = src.Trim();

        if (dstStackSlot.HasValue)
        {
            if (_regSlots.TryGetValue(src, out var fromReg))
                _stackSlots[dstStackSlot.Value] = fromReg;
            else
                _stackSlots.Remove(dstStackSlot.Value);
            return;
        }

        if (srcStackSlot.HasValue)
        {
            if (_stackSlots.TryGetValue(srcStackSlot.Value, out var fromStack))
                _regSlots[dst] = fromStack;
            else
                _regSlots.Remove(dst);
            return;
        }

        if (_regSlots.TryGetValue(src, out var copied))
            _regSlots[dst] = copied;
        else
            _regSlots.Remove(dst);
    }

    public void OnLea(string dst, string srcMem, string? describedBase)
    {
        dst = dst.Trim();
        var m = VtableLeaRegex.Match(srcMem);
        if (!m.Success)
        {
            _regSlots.Remove(dst);
            return;
        }

        int? offset = m.Groups[2].Success && TryParseInt(m.Groups[2].Value, out var parsed)
            ? parsed
            : null;

        _regSlots[dst] = new VCallSlot(
            Receiver: describedBase,
            InterfaceOrType: null,
            Slot: null,
            Offset: offset);
    }

    public void OnHelperCall(string calleeName, List<string> args)
    {
        if (calleeName is "il2cpp_interface_lookup" or "il2cpp_interface_method_lookup")
        {
            var iface = args.Count > 1 ? CleanTypeName(args[1]) : null;
            int? slot = args.Count > 2 && TryParseInt(args[2], out var s) ? s : null;

            _regSlots["eax"] = new VCallSlot(
                Receiver: args.Count > 0 ? args[0] : null,
                InterfaceOrType: iface,
                Slot: slot,
                Offset: null);
            return;
        }

        _regSlots.Remove("eax");
    }

    public bool TryResolveCall(
        string opStr,
        List<string> rawArgs,
        out string callName,
        out List<string> cleanArgs)
    {
        callName = string.Empty;
        cleanArgs = rawArgs;

        var m = DerefRegRegex.Match(opStr.Trim());
        if (!m.Success) return false;

        var reg = m.Groups[1].Value;
        int? directOff = m.Groups[2].Success && TryParseInt(m.Groups[2].Value, out var d) ? d : null;

        var hasTrailingMethodInfo = rawArgs.Count > 0 && IsTrailingMethodInfo(rawArgs[^1], reg);
        var hasTracked = _regSlots.TryGetValue(reg, out var info);

        if (!hasTracked && !hasTrailingMethodInfo)
            return false;

        cleanArgs = new List<string>(rawArgs);
        if (hasTrailingMethodInfo)
            cleanArgs.RemoveAt(cleanArgs.Count - 1);

        string? receiver = null;
        if (cleanArgs.Count > 0)
        {
            receiver = cleanArgs[0];
            cleanArgs.RemoveAt(0);
        }
        else if (hasTracked && !string.IsNullOrEmpty(info.Receiver))
        {
            receiver = info.Receiver;
        }

        var prefix = !string.IsNullOrEmpty(receiver) ? receiver : "obj";

        if (hasTracked && !string.IsNullOrEmpty(info.InterfaceOrType))
        {
            var slotPart = info.Slot.HasValue ? $"slot{info.Slot.Value}" : "call";
            callName = $"{prefix}.({info.InterfaceOrType}).v{slotPart}";
            return true;
        }

        var off = directOff ?? (hasTracked ? info.Offset : null);
        callName = off.HasValue
            ? $"{prefix}.vcall_{off.Value:x}"
            : $"{prefix}.vcall";
        return true;
    }

    private static bool IsTrailingMethodInfo(string arg, string callReg)
    {
        var m = TrailingMethodInfoRegex.Match(arg.Trim());
        return m.Success && string.Equals(m.Groups[1].Value, callReg, StringComparison.OrdinalIgnoreCase);
    }

    private static string CleanTypeName(string raw)
    {
        var t = raw.Trim();
        return t.Length > 2 && t[0] == '[' && t[^1] == ']' ? t[1..^1] : t;
    }

    private static bool TryParseInt(string s, out int value)
    {
        s = s.Trim();
        return s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? int.TryParse(s[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value)
            : int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }
}
