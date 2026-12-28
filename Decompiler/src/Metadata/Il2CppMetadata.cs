using System.Buffers.Binary;
using System.Text;

namespace Decompiler.Metadata;

public sealed class Il2CppMetadata
{
    private static readonly Dictionary<string, string> PrimitiveAliases = new()
    {
        ["System.Void"] = "void",
        ["System.Boolean"] = "bool",
        ["System.Char"] = "char",
        ["System.SByte"] = "sbyte",
        ["System.Byte"] = "byte",
        ["System.Int16"] = "short",
        ["System.UInt16"] = "ushort",
        ["System.Int32"] = "int",
        ["System.UInt32"] = "uint",
        ["System.Int64"] = "long",
        ["System.UInt64"] = "ulong",
        ["System.Single"] = "float",
        ["System.Double"] = "double",
        ["System.String"] = "string",
        ["System.Object"] = "object",
        ["System.Decimal"] = "decimal",
        ["System.IntPtr"] = "IntPtr",
        ["System.UIntPtr"] = "UIntPtr"
    };

    private List<CustomAttributeTypeRange>? _attributesInfo;
    private int[]? _attributeTypes;
    private Dictionary<int, TypeDefinition>? _byrefToTypeDef;
    private Dictionary<int, TypeDefinition>? _byvalToTypeDef;
    private List<EventDefinition>? _events;
    private Dictionary<int, DefaultValueEntry>? _fieldDefaultValues;
    private List<FieldRef>? _fieldRefs;
    private List<FieldDefinition>? _fields;
    private List<GenericContainer>? _genericContainers;
    private List<GenericParameter>? _genericParameters;
    private List<ImageDefinition>? _images;
    private int[]? _interfacesTable;
    private List<MetadataUsageList>? _metadataUsageLists;
    private List<MetadataUsagePair>? _metadataUsagePairs;
    private List<MethodDefinition>? _methods;
    private int[]? _nestedTypesTable;
    private List<ParameterDefinition>? _parameters;
    private List<string>? _stringLiterals;
    private List<TypeDefinition>? _typeDefinitions;

    private Il2CppMetadata(byte[] data)
    {
        Data = data;
        Header = MetadataHeader.Parse(data);
    }

    private byte[] Data { get; }
    private MetadataHeader Header { get; }
    public Func<int, string?>? ExternalTypeResolver { get; set; }

    private List<string> StringLiterals
    {
        get
        {
            if (_stringLiterals != null) return _stringLiterals;

            var span = Header.StringLiteral;
            var dataOff = (int)Header.StringLiteralData.Offset;
            var count = (int)(span.Size / 8);
            var list = new List<string>(count);

            for (var i = 0; i < count; i++)
            {
                var off = (int)span.Offset + i * 8;
                var length = ReadU32(off);
                var dataIdx = ReadI32(off + 4);
                list.Add(Encoding.UTF8.GetString(Data, dataOff + dataIdx, (int)length));
            }

            _stringLiterals = list;
            return list;
        }
    }

    public List<ImageDefinition> Images
    {
        get
        {
            if (_images != null) return _images;

            var span = Header.Images;
            var count = (int)(span.Size / 32);
            var list = new List<ImageDefinition>(count);

            for (var i = 0; i < count; i++)
            {
                var off = (int)span.Offset + i * 32;
                list.Add(new ImageDefinition(
                    ReadI32(off + 8),
                    ReadI32(off + 12),
                    ReadI32(off + 24),
                    ReadU32(off + 28),
                    GetString(ReadI32(off))));
            }

            _images = list;
            return list;
        }
    }

    public List<TypeDefinition> TypeDefinitions
    {
        get
        {
            if (_typeDefinitions != null) return _typeDefinitions;

            var span = Header.TypeDefinitions;
            var count = (int)(span.Size / 104);
            var list = new List<TypeDefinition>(count);

            for (var i = 0; i < count; i++)
            {
                var off = (int)span.Offset + i * 104;
                list.Add(new TypeDefinition(
                    i,
                    ReadI32(off + 0x08),
                    ReadI32(off + 0x0C),
                    ReadI32(off + 0x10),
                    ReadI32(off + 0x14),
                    ReadI32(off + 0x18),
                    ReadI32(off + 0x1C),
                    ReadI32(off + 0x28),
                    ReadU32(off + 0x2C),
                    ReadI32(off + 0x30),
                    ReadI32(off + 0x34),
                    ReadI32(off + 0x38),
                    ReadI32(off + 0x40),
                    ReadI32(off + 0x44),
                    ReadU16(off + 0x50),
                    ReadU16(off + 0x54),
                    ReadU16(off + 0x56),
                    ReadU16(off + 0x58),
                    ReadU16(off + 0x5C),
                    ReadU32(off + 0x60),
                    ReadU32(off + 0x64),
                    GetString(ReadI32(off + 0x00)),
                    GetString(ReadI32(off + 0x04))));
            }

            _typeDefinitions = list;
            return list;
        }
    }

    public List<MethodDefinition> Methods
    {
        get
        {
            if (_methods != null) return _methods;

            var span = Header.Methods;
            var count = (int)(span.Size / 56);
            var list = new List<MethodDefinition>(count);

            for (var i = 0; i < count; i++)
            {
                var off = (int)span.Offset + i * 56;
                list.Add(new MethodDefinition(
                    i,
                    ReadI32(off + 0x04),
                    ReadI32(off + 0x08),
                    ReadI32(off + 0x0C),
                    ReadI32(off + 0x10),
                    ReadI32(off + 0x14),
                    ReadI32(off + 0x18),
                    ReadU32(off + 0x2C),
                    ReadU16(off + 0x30),
                    ReadU16(off + 0x36),
                    GetString(ReadI32(off + 0x00))));
            }

            _methods = list;
            return list;
        }
    }

    private List<ParameterDefinition> Parameters
    {
        get
        {
            if (_parameters != null) return _parameters;

            var span = Header.Parameters;
            var count = (int)(span.Size / 16);
            var list = new List<ParameterDefinition>(count);

            for (var i = 0; i < count; i++)
            {
                var off = (int)span.Offset + i * 16;
                list.Add(new ParameterDefinition(i, ReadI32(off + 12), GetString(ReadI32(off))));
            }

            _parameters = list;
            return list;
        }
    }

    public List<FieldDefinition> Fields
    {
        get
        {
            if (_fields != null) return _fields;

            var span = Header.Fields;
            var count = (int)(span.Size / 16);
            var list = new List<FieldDefinition>(count);

            for (var i = 0; i < count; i++)
            {
                var off = (int)span.Offset + i * 16;
                list.Add(new FieldDefinition(i, ReadI32(off + 4), ReadI32(off + 8), GetString(ReadI32(off))));
            }

            _fields = list;
            return list;
        }
    }

    private List<EventDefinition> Events
    {
        get
        {
            if (_events != null) return _events;

            var span = Header.Events;
            var count = (int)(span.Size / 28);
            var list = new List<EventDefinition>(count);

            for (var i = 0; i < count; i++)
            {
                var off = (int)span.Offset + i * 28;
                list.Add(new EventDefinition(ReadI32(off + 4), GetString(ReadI32(off))));
            }

            _events = list;
            return list;
        }
    }

    private Dictionary<int, DefaultValueEntry> FieldDefaultValues
    {
        get
        {
            if (_fieldDefaultValues != null) return _fieldDefaultValues;

            var span = Header.FieldDefaultValues;
            var count = (int)(span.Size / 12);
            var map = new Dictionary<int, DefaultValueEntry>(count);

            for (var i = 0; i < count; i++)
            {
                var off = (int)span.Offset + i * 12;
                map[ReadI32(off)] = new DefaultValueEntry(ReadI32(off + 4), ReadI32(off + 8));
            }

            _fieldDefaultValues = map;
            return map;
        }
    }

    public List<GenericParameter> GenericParameters
    {
        get
        {
            if (_genericParameters != null) return _genericParameters;

            var span = Header.GenericParameters;
            var count = (int)(span.Size / 16);
            var list = new List<GenericParameter>(count);

            for (var i = 0; i < count; i++)
            {
                var off = (int)span.Offset + i * 16;
                list.Add(new GenericParameter(GetString(ReadI32(off + 4))));
            }

            _genericParameters = list;
            return list;
        }
    }

    private List<GenericContainer> GenericContainers
    {
        get
        {
            if (_genericContainers != null) return _genericContainers;

            var span = Header.GenericContainers;
            var count = (int)(span.Size / 16);
            var list = new List<GenericContainer>(count);

            for (var i = 0; i < count; i++)
            {
                var off = (int)span.Offset + i * 16;
                list.Add(new GenericContainer(ReadI32(off + 4), ReadI32(off + 12)));
            }

            _genericContainers = list;
            return list;
        }
    }

    private int[] NestedTypesTable => _nestedTypesTable ??= ReadIntArray(Header.NestedTypes);
    private int[] InterfacesTable => _interfacesTable ??= ReadIntArray(Header.Interfaces);

    private List<MetadataUsageList> MetadataUsageLists
    {
        get
        {
            if (_metadataUsageLists != null) return _metadataUsageLists;

            var span = Header.MetadataUsageLists;
            var count = (int)(span.Size / 8);
            var list = new List<MetadataUsageList>(count);

            for (var i = 0; i < count; i++)
            {
                var off = (int)span.Offset + i * 8;
                list.Add(new MetadataUsageList(ReadU32(off), ReadU32(off + 4)));
            }

            _metadataUsageLists = list;
            return list;
        }
    }

    private List<MetadataUsagePair> MetadataUsagePairs
    {
        get
        {
            if (_metadataUsagePairs != null) return _metadataUsagePairs;

            var span = Header.MetadataUsagePairs;
            var count = (int)(span.Size / 8);
            var list = new List<MetadataUsagePair>(count);

            for (var i = 0; i < count; i++)
            {
                var off = (int)span.Offset + i * 8;
                list.Add(new MetadataUsagePair(ReadU32(off), ReadU32(off + 4)));
            }

            _metadataUsagePairs = list;
            return list;
        }
    }

    private List<FieldRef> FieldRefs
    {
        get
        {
            if (_fieldRefs != null) return _fieldRefs;

            var span = Header.FieldRefs;
            var count = (int)(span.Size / 8);
            var list = new List<FieldRef>(count);

            for (var i = 0; i < count; i++)
            {
                var off = (int)span.Offset + i * 8;
                list.Add(new FieldRef(ReadI32(off), ReadI32(off + 4)));
            }

            _fieldRefs = list;
            return list;
        }
    }

    private List<CustomAttributeTypeRange> AttributesInfo
    {
        get
        {
            if (_attributesInfo != null) return _attributesInfo;

            var span = Header.AttributesInfo;
            var count = (int)(span.Size / 8);
            var list = new List<CustomAttributeTypeRange>(count);

            for (var i = 0; i < count; i++)
            {
                var off = (int)span.Offset + i * 8;
                list.Add(new CustomAttributeTypeRange(ReadI32(off), ReadI32(off + 4)));
            }

            _attributesInfo = list;
            return list;
        }
    }

    private int[] AttributeTypes => _attributeTypes ??= ReadIntArray(Header.AttributeTypes);

    private Dictionary<int, TypeDefinition> ByvalToTypeDef
    {
        get
        {
            if (_byvalToTypeDef != null) return _byvalToTypeDef;

            var map = new Dictionary<int, TypeDefinition>();
            foreach (var td in TypeDefinitions.Where(td => td.ByvalTypeIndex >= 0))
                map[td.ByvalTypeIndex] = td;

            _byvalToTypeDef = map;
            return map;
        }
    }

    private Dictionary<int, TypeDefinition> ByrefToTypeDef
    {
        get
        {
            if (_byrefToTypeDef != null) return _byrefToTypeDef;

            var map = new Dictionary<int, TypeDefinition>();
            foreach (var td in TypeDefinitions)
                if (td.ByrefTypeIndex >= 0)
                    map[td.ByrefTypeIndex] = td;

            _byrefToTypeDef = map;
            return map;
        }
    }

    public static Il2CppMetadata FromFile(string path) => new(File.ReadAllBytes(path));

    private int[] ReadIntArray(SectionSpan span)
    {
        var count = (int)(span.Size / 4);
        var arr = new int[count];
        var baseOff = (int)span.Offset;
        for (var i = 0; i < count; i++)
            arr[i] = BinaryPrimitives.ReadInt32LittleEndian(Data.AsSpan(baseOff + i * 4, 4));
        return arr;
    }

    private string GetString(int index)
    {
        if (index < 0 || index >= Header.String.Size) return string.Empty;

        var start = (int)Header.String.Offset + index;
        var limit = (int)(Header.String.Offset + Header.String.Size);
        var end = Array.IndexOf(Data, (byte)0, start, limit - start);
        if (end == -1) end = limit;

        return Encoding.UTF8.GetString(Data, start, end - start);
    }

    public string? GetStringLiteral(int index)
    {
        var lits = StringLiterals;
        return index >= 0 && index < lits.Count ? lits[index] : null;
    }

    public TypeDefinition? GetTypeDef(int typeDefIndex)
    {
        var tds = TypeDefinitions;
        return typeDefIndex >= 0 && typeDefIndex < tds.Count ? tds[typeDefIndex] : null;
    }

    public TypeDefinition? GetTypeByTypeIndex(int il2CppTypeIndex)
    {
        if (ByvalToTypeDef.TryGetValue(il2CppTypeIndex, out var td)) return td;
        return ByrefToTypeDef.TryGetValue(il2CppTypeIndex, out td) ? td : null;
    }

    public string ResolveTypeName(int il2CppTypeIndex, bool useAliases = true)
    {
        if (il2CppTypeIndex < 0) return "<none>";

        if (ByvalToTypeDef.TryGetValue(il2CppTypeIndex, out var td))
        {
            var full = td.FullName;
            return useAliases && PrimitiveAliases.TryGetValue(full, out var alias) ? alias : full;
        }

        if (ByrefToTypeDef.TryGetValue(il2CppTypeIndex, out td))
        {
            var full = td.FullName;
            var baseName = useAliases && PrimitiveAliases.TryGetValue(full, out var alias) ? alias : full;
            return $"ref {baseName}";
        }

        if (ExternalTypeResolver != null)
        {
            var ext = ExternalTypeResolver(il2CppTypeIndex);
            if (!string.IsNullOrEmpty(ext)) return ext;
        }

        return $"Il2CppType#{il2CppTypeIndex}";
    }

    public List<MethodDefinition> GetMethodsOfType(int typeDefIndex)
    {
        var td = GetTypeDef(typeDefIndex);
        if (td == null || td.MethodStart < 0 || td.MethodCount == 0) return [];
        return Methods.GetRange(td.MethodStart, td.MethodCount);
    }

    public List<FieldDefinition> GetFieldsOfType(int typeDefIndex)
    {
        var td = GetTypeDef(typeDefIndex);
        if (td == null || td.FieldStart < 0 || td.FieldCount == 0) return [];
        return Fields.GetRange(td.FieldStart, td.FieldCount);
    }

    public List<EventDefinition> GetEventsOfType(int typeDefIndex)
    {
        var td = GetTypeDef(typeDefIndex);
        if (td == null || td.EventStart < 0 || td.EventCount == 0) return [];
        return Events.GetRange(td.EventStart, td.EventCount);
    }

    public List<ParameterDefinition> GetParametersOfMethod(int methodIndex)
    {
        var m = Methods[methodIndex];
        if (m.ParameterStart < 0 || m.ParameterCount == 0) return [];
        return Parameters.GetRange(m.ParameterStart, m.ParameterCount);
    }

    public List<TypeDefinition> GetNestedTypes(int typeDefIndex)
    {
        var td = GetTypeDef(typeDefIndex);
        if (td == null || td.NestedTypesStart < 0 || td.NestedTypeCount == 0) return [];

        var table = NestedTypesTable;
        var tds = TypeDefinitions;
        var result = new List<TypeDefinition>(td.NestedTypeCount);
        for (var i = 0; i < td.NestedTypeCount; i++) result.Add(tds[table[td.NestedTypesStart + i]]);
        return result;
    }

    public List<int> GetInterfaces(int typeDefIndex)
    {
        var td = GetTypeDef(typeDefIndex);
        if (td == null || td.InterfacesStart < 0 || td.InterfacesCount == 0) return [];

        var table = InterfacesTable;
        var result = new List<int>(td.InterfacesCount);
        for (var i = 0; i < td.InterfacesCount; i++) result.Add(table[td.InterfacesStart + i]);
        return result;
    }

    public List<int> GetCustomAttributes(int customAttributeIndex)
    {
        var info = AttributesInfo;
        if (customAttributeIndex < 0 || customAttributeIndex >= info.Count) return [];

        var rng = info[customAttributeIndex];
        if (rng.Start < 0 || rng.Count <= 0) return [];

        var attrTypes = AttributeTypes;
        var result = new List<int>(rng.Count);
        for (var i = 0; i < rng.Count; i++) result.Add(attrTypes[rng.Start + i]);
        return result;
    }

    public List<GenericParameter> GetGenericParameters(int genericContainerIndex)
    {
        var containers = GenericContainers;
        if (genericContainerIndex < 0 || genericContainerIndex >= containers.Count) return [];

        var gc = containers[genericContainerIndex];
        return GenericParameters.GetRange(gc.GenericParameterStart, gc.TypeArgc);
    }

    private string GetMethodSignature(int methodIndex, bool includeDeclaringType = true)
    {
        var m = Methods[methodIndex];
        var ret = ResolveTypeName(m.ReturnType);
        var pStrs = (from p in GetParametersOfMethod(methodIndex) let pName = string.IsNullOrEmpty(p.Name) ? $"arg{p.Index}" : p.Name select $"{ResolveTypeName(p.TypeIndex)} {pName}").ToList();

        var genSuffix = string.Empty;
        if (m.GenericContainerIndex >= 0)
        {
            var gps = GetGenericParameters(m.GenericContainerIndex);
            if (gps.Count > 0) genSuffix = "<" + string.Join(", ", gps.Select(gp => gp.Name)) + ">";
        }

        var decl = string.Empty;
        if (includeDeclaringType && m.DeclaringType >= 0 && m.DeclaringType < TypeDefinitions.Count)
            decl = TypeDefinitions[m.DeclaringType].FullName + "::";

        return $"{ret} {decl}{m.Name}{genSuffix}({string.Join(", ", pStrs)})";
    }

    private object? DecodeDefaultValue(DefaultValueEntry entry)
    {
        if (entry.DataIndex < 0) return null;

        var baseOff = (int)Header.FieldAndParameterDefaultValueData.Offset + entry.DataIndex;
        var td = GetTypeByTypeIndex(entry.TypeIndex);
        var full = td != null ? td.FullName : string.Empty;

        if (td is not { IsEnum: true } || td.ElementTypeIndex < 0)
            return full switch
            {
                "System.Boolean" => Data[baseOff] != 0,
                "System.Char" => (char)BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan(baseOff, 2)),
                "System.String" => DecodeDefaultString(baseOff),
                "System.SByte" => unchecked((sbyte)Data[baseOff]),
                "System.Byte" => Data[baseOff],
                "System.Int16" => BinaryPrimitives.ReadInt16LittleEndian(Data.AsSpan(baseOff, 2)),
                "System.UInt16" => BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan(baseOff, 2)),
                "System.Int32" => BinaryPrimitives.ReadInt32LittleEndian(Data.AsSpan(baseOff, 4)),
                "System.UInt32" => BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(baseOff, 4)),
                "System.Int64" => BinaryPrimitives.ReadInt64LittleEndian(Data.AsSpan(baseOff, 8)),
                "System.UInt64" => BinaryPrimitives.ReadUInt64LittleEndian(Data.AsSpan(baseOff, 8)),
                "System.Single" => BinaryPrimitives.ReadSingleLittleEndian(Data.AsSpan(baseOff, 4)),
                "System.Double" => BinaryPrimitives.ReadDoubleLittleEndian(Data.AsSpan(baseOff, 8)),
                _ => Data.AsSpan(baseOff, Math.Min(8, Data.Length - baseOff)).ToArray()
            };
        var elemTd = GetTypeByTypeIndex(td.ElementTypeIndex);
        if (elemTd != null) full = elemTd.FullName;

        return full switch
        {
            "System.Boolean" => Data[baseOff] != 0,
            "System.Char" => (char)BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan(baseOff, 2)),
            "System.String" => DecodeDefaultString(baseOff),
            "System.SByte" => unchecked((sbyte)Data[baseOff]),
            "System.Byte" => Data[baseOff],
            "System.Int16" => BinaryPrimitives.ReadInt16LittleEndian(Data.AsSpan(baseOff, 2)),
            "System.UInt16" => BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan(baseOff, 2)),
            "System.Int32" => BinaryPrimitives.ReadInt32LittleEndian(Data.AsSpan(baseOff, 4)),
            "System.UInt32" => BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(baseOff, 4)),
            "System.Int64" => BinaryPrimitives.ReadInt64LittleEndian(Data.AsSpan(baseOff, 8)),
            "System.UInt64" => BinaryPrimitives.ReadUInt64LittleEndian(Data.AsSpan(baseOff, 8)),
            "System.Single" => BinaryPrimitives.ReadSingleLittleEndian(Data.AsSpan(baseOff, 4)),
            "System.Double" => BinaryPrimitives.ReadDoubleLittleEndian(Data.AsSpan(baseOff, 8)),
            _ => Data.AsSpan(baseOff, Math.Min(8, Data.Length - baseOff)).ToArray()
        };
    }

    private string? DecodeDefaultString(int baseOff)
    {
        var slen = BinaryPrimitives.ReadInt32LittleEndian(Data.AsSpan(baseOff, 4));
        return slen < 0 ? null : Encoding.UTF8.GetString(Data, baseOff + 4, slen);
    }

    public object? GetFieldDefaultValue(int fieldIndex) =>
        FieldDefaultValues.TryGetValue(fieldIndex, out var entry) ? DecodeDefaultValue(entry) : null;

    public string ResolveMetadataUsage(MetadataUsagePair pair)
    {
        var u = pair.Usage;
        var idx = pair.RawIndex;

        switch (u)
        {
            case MetadataUsage.TypeInfo:
            case MetadataUsage.Il2CppType:
                return $"{u}({ResolveTypeName(idx)})";
            case MetadataUsage.MethodDef when idx >= 0 && idx < Methods.Count:
                return $"MethodDef({GetMethodSignature(idx)})";
            case MetadataUsage.MethodDef:
                return $"MethodDef#{idx}";
            case MetadataUsage.FieldInfo when idx >= 0 && idx < FieldRefs.Count:
            {
                var fr = FieldRefs[idx];
                var tname = ResolveTypeName(fr.TypeIndex);
                var td = GetTypeByTypeIndex(fr.TypeIndex);
                if (td != null && td.FieldStart + fr.FieldIndex >= 0 && td.FieldStart + fr.FieldIndex < Fields.Count)
                    return $"FieldInfo({tname}.{Fields[td.FieldStart + fr.FieldIndex].Name})";
                return $"FieldInfo({tname}.field#{fr.FieldIndex})";
            }
            case MetadataUsage.FieldInfo:
                return $"FieldInfo#{idx}";
            case MetadataUsage.StringLiteral:
            {
                var sl = GetStringLiteral(idx);
                return sl != null ? $"StringLiteral(\"{EscapeLiteral(sl)}\")" : $"StringLiteral#{idx}";
            }
            case MetadataUsage.MethodRef:
                return $"MethodRef#{idx}";
            default:
                return $"{u}#{idx}";
        }
    }

    public IEnumerable<MetadataUsagePair> EnumerateUsages()
    {
        var lists = MetadataUsageLists;
        var pairs = MetadataUsagePairs;
        if (lists.Count == 0) return pairs;

        HashSet<uint> seen = [];
        var result = new List<MetadataUsagePair>(pairs.Count);
        foreach (var ul in lists)
        {
            for (var i = 0u; i < ul.Count; i++)
            {
                var idx = (int)(ul.Start + i);
                if (idx < 0 || idx >= pairs.Count) continue;
                var pair = pairs[idx];
                if (seen.Add(pair.DestinationIndex))
                    result.Add(pair);
            }
        }

        return result.Count > 0 ? result : pairs;
    }

    public static string EscapeLiteral(string s) => s
        .Replace("\\", "\\\\")
        .Replace("\"", "\\\"")
        .Replace("\n", "\\n")
        .Replace("\r", "\\r")
        .Replace("\t", "\\t");

    private ushort ReadU16(int off) => BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan(off, 2));
    private int ReadI32(int off) => BinaryPrimitives.ReadInt32LittleEndian(Data.AsSpan(off, 4));
    private uint ReadU32(int off) => BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(off, 4));
}