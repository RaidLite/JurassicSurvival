namespace Decompiler.Context;

public sealed class Imports(HashSet<string> knownNs, string ownNs, string ownName)
{
    private readonly Dictionary<string, string> _owner = new() { [ownName] = ownNs };
    public HashSet<string> Used { get; } = [];

    public string Shorten(string text)
    {
        text = Program.GenericArityRegex.Replace(text, string.Empty);

        return Program.TypeChainRegex.Replace(text, m =>
        {
            var ns = m.Groups[1].Value[..^1];
            var shortName = m.Groups[2].Value;
            var suffix = string.Empty;

            while (!knownNs.Contains(ns) && ns.Contains('.'))
            {
                var dot = ns.LastIndexOf('.');
                var tail = ns[(dot + 1)..];
                ns = ns[..dot];
                suffix = "." + shortName + suffix;
                shortName = tail;
            }

            if (!knownNs.Contains(ns)) return m.Value;
            if (!_owner.TryGetValue(shortName, out var existingOwner))
                _owner[shortName] = ns;
            else if (existingOwner != ns) return m.Value;

            if (ns != ownNs) Used.Add(ns);
            return shortName + suffix;
        });
    }

    public string TypeName(string il2CppTypeName) => Shorten(il2CppTypeName);

    public string AttrName(string il2CppTypeName)
    {
        var name = Shorten(il2CppTypeName);
        return name.EndsWith("Attribute", StringComparison.Ordinal) && name.Length > 9 ? name[..^9] : name;
    }
}