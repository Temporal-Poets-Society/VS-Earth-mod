// Assembly metadata and IL decoding for the compiled comparison (Earth SU-0013, plan 13.4 / 13.9 point 2).
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

static class AssemblyReader
{
    public static AssemblyModel Read(string path)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        var md = pe.GetMetadataReader();
        if (!md.IsAssembly) throw new CompareFailure("not an assembly: " + path);
        var keys = MakeTypeKeys(md, out var rawAnonymousNames);
        var names = new Names(md, keys);
        var result = new AssemblyModel { RawAnonymousTypeNames = rawAnonymousNames, MethodCount = md.MethodDefinitions.Count };
        AssignMethodKeys(md, names, result);
        ReadPe(pe, md, names, result);
        ReadDefinitions(md, names, result);
        ReadReferences(md, result);
        ReadResources(pe, md, result);
        var rvaSizes = RvaSizes(md, pe, names);
        foreach (var handle in md.TypeDefinitions)
        {
            var type = ReadType(md, pe, names, handle, result, rvaSizes);
            result.Types.Add(type);
            result.TypesByKey.Add(type.Key, type);
        }
        return result;
    }

    static Dictionary<int, string> MakeTypeKeys(MetadataReader md, out List<string> rawAnonymousNames)
    {
        rawAnonymousNames = new List<string>();
        var shapeNames = new Names(md, null);
        var keys = new Dictionary<int, string>();
        var uniqueKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var handle in md.TypeDefinitions)
        {
            var type = md.GetTypeDefinition(handle);
            string raw = Names.RawTypeName(md, handle);
            string key = raw;
            if (Names.IsGlobalAnonymousType(md, type))
            {
                rawAnonymousNames.Add(raw);
                key = AnonymousShape(md, shapeNames, type, raw);
            }
            if (!uniqueKeys.Add(key)) throw new CompareFailure("two types have the same comparison key: " + key);
            keys.Add(MetadataTokens.GetRowNumber(handle), key);
        }
        return keys;
    }

    static string AnonymousShape(MetadataReader md, Names shapeNames, TypeDefinition type, string raw)
    {
        var parts = new List<string> { Names.ShapeTypeName(raw), "flags=" + type.Attributes, "base=" + shapeNames.Entity(type.BaseType) };
        foreach (var handle in type.GetGenericParameters())
        {
            var parameter = md.GetGenericParameter(handle);
            var constraints = parameter.GetConstraints().Select(h => shapeNames.Entity(md.GetGenericParameterConstraint(h).Type));
            parts.Add($"generic {parameter.Index} {md.GetString(parameter.Name)} {parameter.Attributes} {string.Join(",", constraints)}");
        }
        if (raw.StartsWith("<>f__AnonymousDelegate", StringComparison.Ordinal))
        {
            foreach (var handle in type.GetMethods())
            {
                var method = md.GetMethodDefinition(handle);
                if (md.GetString(method.Name) == "Invoke") parts.Add("Invoke " + shapeNames.MethodSignature(method));
            }
        }
        else
        {
            foreach (var handle in type.GetProperties())
            {
                var property = md.GetPropertyDefinition(handle);
                parts.Add(md.GetString(property.Name) + " " + shapeNames.Signature(property.DecodeSignature(shapeNames, null)));
            }
        }
        string shape = string.Join("|", parts);
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(shape))).ToLowerInvariant();
        return Names.ShapeTypeName(raw) + "[shape:" + hash + "]";
    }

    static void AssignMethodKeys(MetadataReader md, Names names, AssemblyModel result)
    {
        var collisions = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var typeHandle in md.TypeDefinitions)
        {
            foreach (var methodHandle in md.GetTypeDefinition(typeHandle).GetMethods())
            {
                string baseKey = names.Method(methodHandle);
                collisions.TryGetValue(baseKey, out int count);
                count++;
                collisions[baseKey] = count;
                if (baseKey == TreeBridgeMap.New && count > 1) throw new CompareFailure("ambiguous tree bridge identity map");
                result.MethodKeys.Add(MetadataTokens.GetRowNumber(methodHandle), count == 1 ? baseKey : baseKey + " #" + count);
            }
        }
    }

    static void ReadPe(PEReader pe, MetadataReader md, Names names, AssemblyModel result)
    {
        var headers = pe.PEHeaders;
        if (headers.CorHeader == null) throw new CompareFailure("assembly has no CLI header");
        result.PeDetails.Add("machine " + headers.CoffHeader.Machine);
        result.PeDetails.Add("characteristics " + headers.CoffHeader.Characteristics);
        result.PeDetails.Add("CorHeader flags " + headers.CorHeader.Flags);
        int entryPoint = headers.CorHeader.EntryPointTokenOrRelativeVirtualAddress;
        string entry = "(none)";
        if (entryPoint != 0)
        {
            var handle = MetadataTokens.EntityHandle(entryPoint);
            if (handle.Kind == HandleKind.MethodDefinition && result.MethodKeys.TryGetValue(MetadataTokens.GetRowNumber(handle), out string methodKey)) entry = methodKey;
            else entry = names.Entity(handle);
        }
        result.PeDetails.Add("entry point " + entry);
        foreach (var entryDebug in pe.ReadDebugDirectory())
        {
            string data = "no data";
            if (entryDebug.DataSize != 0)
            {
                byte[] bytes = pe.GetSectionData(entryDebug.DataRelativeVirtualAddress).GetContent(0, entryDebug.DataSize).ToArray();
                data = "SHA-256 " + Input.HashBytes(bytes);
                if (entryDebug.Type == DebugDirectoryEntryType.CodeView)
                {
                    var codeView = pe.ReadCodeViewDebugDirectoryData(entryDebug);
                    data += $" path={codeView.Path} pdb-id={codeView.Guid} age={codeView.Age}";
                }
                else if (entryDebug.Type == DebugDirectoryEntryType.PdbChecksum)
                {
                    var checksum = pe.ReadPdbChecksumDebugDirectoryData(entryDebug);
                    data += $" algorithm={checksum.AlgorithmName} checksum={Convert.ToHexString(checksum.Checksum.ToArray()).ToLowerInvariant()}";
                }
            }
            result.DebugEntries.Add(new DebugEntryModel { Type = entryDebug.Type.ToString(), Data = data });
        }
        result.Mvid = md.GetGuid(md.GetModuleDefinition().Mvid).ToString();
    }

    static void ReadDefinitions(MetadataReader md, Names names, AssemblyModel result)
    {
        var assembly = md.GetAssemblyDefinition();
        result.DefinitionDetails.Add("name " + md.GetString(assembly.Name));
        result.DefinitionDetails.Add("version " + assembly.Version);
        result.DefinitionDetails.Add("culture " + md.GetString(assembly.Culture));
        result.DefinitionDetails.Add("flags " + assembly.Flags);
        result.DefinitionDetails.Add("hash algorithm " + assembly.HashAlgorithm);
        result.DefinitionDetails.Add("public key " + Blob(md, assembly.PublicKey));
        result.AssemblyAttributes.AddRange(CustomAttributes(md, names, assembly.GetCustomAttributes()));
        var module = md.GetModuleDefinition();
        result.ModuleDetails.Add("name " + md.GetString(module.Name));
        result.ModuleAttributes.AddRange(CustomAttributes(md, names, module.GetCustomAttributes()));
    }

    static void ReadReferences(MetadataReader md, AssemblyModel result)
    {
        foreach (var handle in md.AssemblyReferences)
        {
            var reference = md.GetAssemblyReference(handle);
            result.AssemblyReferences.Add($"{md.GetString(reference.Name)} | {reference.Version} | {md.GetString(reference.Culture)} | {reference.Flags} | {Blob(md, reference.PublicKeyOrToken)}");
        }
        result.AssemblyReferences.Sort(StringComparer.Ordinal);
        for (int row = 1; row <= md.GetTableRowCount(TableIndex.ModuleRef); row++)
        {
            result.ModuleReferences.Add(md.GetString(md.GetModuleReference(MetadataTokens.ModuleReferenceHandle(row)).Name));
        }
        result.ModuleReferences.Sort(StringComparer.Ordinal);
    }

    static void ReadResources(PEReader pe, MetadataReader md, AssemblyModel result)
    {
        foreach (var handle in md.ManifestResources)
        {
            var resource = md.GetManifestResource(handle);
            string implementation;
            if (resource.Implementation.IsNil) implementation = "embedded";
            else if (resource.Implementation.Kind == HandleKind.AssemblyReference)
                implementation = "assembly " + md.GetString(md.GetAssemblyReference((AssemblyReferenceHandle)resource.Implementation).Name);
            else if (resource.Implementation.Kind == HandleKind.AssemblyFile)
                implementation = "file " + md.GetString(md.GetAssemblyFile((AssemblyFileHandle)resource.Implementation).Name);
            else implementation = resource.Implementation.Kind.ToString();
            string content = "(external)";
            if (resource.Implementation.IsNil)
            {
                int rva = checked(pe.PEHeaders.CorHeader.ResourcesDirectory.RelativeVirtualAddress + (int)resource.Offset);
                var bytes = pe.GetSectionData(rva).GetContent();
                if (bytes.Length < 4) throw new CompareFailure("short manifest resource " + md.GetString(resource.Name));
                int length = BitConverter.ToInt32(bytes.AsSpan(0, 4));
                if (length < 0 || length > bytes.Length - 4) throw new CompareFailure("invalid manifest resource length for " + md.GetString(resource.Name));
                content = "SHA-256 " + Input.HashBytes(bytes.AsSpan(4, length).ToArray());
            }
            string name = md.GetString(resource.Name);
            result.Resources.Add(new ResourceModel { Name = name, Description = $"{name} | {resource.Attributes} | {implementation} | {content}" });
        }
    }

    static TypeModel ReadType(MetadataReader md, PEReader pe, Names names, TypeDefinitionHandle handle, AssemblyModel assembly, Dictionary<string, int> rvaSizes)
    {
        var type = md.GetTypeDefinition(handle);
        string rawName = Names.RawTypeName(md, handle);
        var result = new TypeModel
        {
            Key = names.Type(handle),
            RawName = rawName,
            Row = MetadataTokens.GetRowNumber(handle),
            IsPrivateImplementationDetails = type.GetDeclaringType().IsNil && md.GetString(type.Name) == "<PrivateImplementationDetails>",
        };
        result.Details.Add("flags " + type.Attributes);
        result.Details.Add("base " + names.Entity(type.BaseType));
        foreach (var interfaceHandle in type.GetInterfaceImplementations())
        {
            var item = md.GetInterfaceImplementation(interfaceHandle);
            result.Details.Add("interface " + names.Entity(item.Interface) + " attributes " + string.Join(";", CustomAttributes(md, names, item.GetCustomAttributes())));
        }
        AddGenericParameters(md, names, type.GetGenericParameters(), result.Details);
        var layout = type.GetLayout();
        result.Details.Add($"layout pack={layout.PackingSize} size={layout.Size}");
        result.Details.AddRange(CustomAttributes(md, names, type.GetCustomAttributes()).Select(a => "attribute " + a));
        foreach (var implementationHandle in type.GetMethodImplementations())
        {
            var implementation = md.GetMethodImplementation(implementationHandle);
            result.Details.Add("methodimpl " + MethodEntity(md, names, assembly, implementation.MethodBody) + " => " + MethodEntity(md, names, assembly, implementation.MethodDeclaration)
                + " attributes " + string.Join(";", CustomAttributes(md, names, implementation.GetCustomAttributes())));
        }
        foreach (var nested in type.GetNestedTypes()) result.NestedTypes.Add(names.Type(nested));
        foreach (var fieldHandle in type.GetFields()) result.Fields.Add(ReadField(md, pe, names, fieldHandle, rvaSizes));
        foreach (var methodHandle in type.GetMethods()) result.Methods.Add(ReadMethod(md, pe, names, methodHandle, assembly));
        foreach (var propertyHandle in type.GetProperties()) result.Properties.Add(ReadProperty(md, names, propertyHandle, assembly));
        foreach (var eventHandle in type.GetEvents()) result.Events.Add(ReadEvent(md, names, eventHandle, assembly));
        return result;
    }

    static Dictionary<string, int> RvaSizes(MetadataReader md, PEReader pe, Names names)
    {
        var sizes = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["Boolean"] = 1, ["SByte"] = 1, ["Byte"] = 1,
            ["Char"] = 2, ["Int16"] = 2, ["UInt16"] = 2,
            ["Int32"] = 4, ["UInt32"] = 4, ["Single"] = 4,
            ["Int64"] = 8, ["UInt64"] = 8, ["Double"] = 8,
            ["IntPtr"] = pe.PEHeaders.PEHeader.Magic == PEMagic.PE32Plus ? 8 : 4,
            ["UIntPtr"] = pe.PEHeaders.PEHeader.Magic == PEMagic.PE32Plus ? 8 : 4,
        };
        foreach (var handle in md.TypeDefinitions)
        {
            var size = md.GetTypeDefinition(handle).GetLayout().Size;
            if (size > 0) sizes[names.Type(handle)] = size;
        }
        return sizes;
    }

    static MemberModel ReadField(MetadataReader md, PEReader pe, Names names, FieldDefinitionHandle handle, Dictionary<string, int> rvaSizes)
    {
        var field = md.GetFieldDefinition(handle);
        string signature = field.DecodeSignature(names, null);
        var result = new MemberModel { Key = md.GetString(field.Name) + " : " + signature };
        result.Details.Add("name " + md.GetString(field.Name));
        result.Details.Add("flags " + field.Attributes);
        result.Details.Add("signature " + signature);
        result.Details.Add("constant " + Constant(md, field.GetDefaultValue()));
        result.Details.Add("marshalling " + Blob(md, field.GetMarshallingDescriptor()));
        result.Details.Add("offset " + field.GetOffset());
        result.Details.AddRange(CustomAttributes(md, names, field.GetCustomAttributes()).Select(a => "attribute " + a));
        int rva = field.GetRelativeVirtualAddress();
        if (rva != 0)
        {
            if (!rvaSizes.TryGetValue(signature, out int size)) throw new CompareFailure("cannot determine RVA field size: " + result.Key);
            byte[] initial = pe.GetSectionData(rva).GetContent(0, size).ToArray();
            result.Details.Add("initial data " + Convert.ToHexString(initial).ToLowerInvariant());
        }
        return result;
    }

    static MethodModel ReadMethod(MetadataReader md, PEReader pe, Names names, MethodDefinitionHandle handle, AssemblyModel assembly)
    {
        var method = md.GetMethodDefinition(handle);
        int row = MetadataTokens.GetRowNumber(handle);
        var signature = method.DecodeSignature(names, null);
        var result = new MethodModel { Row = row, Key = assembly.MethodKeys[row] };
        result.Details.Add("name " + md.GetString(method.Name));
        result.Details.Add("flags " + method.Attributes);
        result.Details.Add("impl flags " + method.ImplAttributes);
        result.Details.Add("signature " + names.Signature(signature));
        AddGenericParameters(md, names, method.GetGenericParameters(), result.Details);
        foreach (var parameterHandle in method.GetParameters().OrderBy(h => md.GetParameter(h).SequenceNumber))
        {
            var parameter = md.GetParameter(parameterHandle);
            result.Details.Add($"parameter {parameter.SequenceNumber} {md.GetString(parameter.Name)} | {parameter.Attributes} | constant {Constant(md, parameter.GetDefaultValue())} | marshalling {Blob(md, parameter.GetMarshallingDescriptor())} | attributes {string.Join(";", CustomAttributes(md, names, parameter.GetCustomAttributes()))}");
        }
        result.Details.AddRange(CustomAttributes(md, names, method.GetCustomAttributes()).Select(a => "attribute " + a));
        if (method.RelativeVirtualAddress == 0) result.Body.Add("(no body)");
        else result.Body.AddRange(Decode(md, names, pe.GetMethodBody(method.RelativeVirtualAddress)));
        return result;
    }

    static MemberModel ReadProperty(MetadataReader md, Names names, PropertyDefinitionHandle handle, AssemblyModel assembly)
    {
        var property = md.GetPropertyDefinition(handle);
        string signature = names.Signature(property.DecodeSignature(names, null));
        var result = new MemberModel { Key = md.GetString(property.Name) + " : " + signature };
        result.Details.Add("name " + md.GetString(property.Name));
        result.Details.Add("flags " + property.Attributes);
        result.Details.Add("signature " + signature);
        var accessors = property.GetAccessors();
        result.Details.Add("getter " + MethodEntity(md, names, assembly, accessors.Getter));
        result.Details.Add("setter " + MethodEntity(md, names, assembly, accessors.Setter));
        result.Details.Add("other accessors " + string.Join(";", accessors.Others.Select(h => MethodEntity(md, names, assembly, h))));
        result.Details.Add("constant " + Constant(md, property.GetDefaultValue()));
        result.Details.AddRange(CustomAttributes(md, names, property.GetCustomAttributes()).Select(a => "attribute " + a));
        return result;
    }

    static MemberModel ReadEvent(MetadataReader md, Names names, EventDefinitionHandle handle, AssemblyModel assembly)
    {
        var item = md.GetEventDefinition(handle);
        string type = names.Entity(item.Type);
        var result = new MemberModel { Key = md.GetString(item.Name) + " : " + type };
        result.Details.Add("name " + md.GetString(item.Name));
        result.Details.Add("flags " + item.Attributes);
        result.Details.Add("type " + type);
        var accessors = item.GetAccessors();
        result.Details.Add("add " + MethodEntity(md, names, assembly, accessors.Adder));
        result.Details.Add("remove " + MethodEntity(md, names, assembly, accessors.Remover));
        result.Details.Add("fire " + MethodEntity(md, names, assembly, accessors.Raiser));
        result.Details.Add("other accessors " + string.Join(";", accessors.Others.Select(h => MethodEntity(md, names, assembly, h))));
        result.Details.AddRange(CustomAttributes(md, names, item.GetCustomAttributes()).Select(a => "attribute " + a));
        return result;
    }

    static string MethodEntity(MetadataReader md, Names names, AssemblyModel assembly, EntityHandle handle)
    {
        if (handle.IsNil) return "(nil)";
        if (handle.Kind == HandleKind.MethodDefinition && assembly.MethodKeys.TryGetValue(MetadataTokens.GetRowNumber(handle), out string key)) return key;
        return names.Entity(handle);
    }

    static void AddGenericParameters(MetadataReader md, Names names, GenericParameterHandleCollection handles, List<string> lines)
    {
        foreach (var handle in handles.OrderBy(h => md.GetGenericParameter(h).Index))
        {
            var parameter = md.GetGenericParameter(handle);
            var constraints = parameter.GetConstraints().Select(h =>
            {
                var constraint = md.GetGenericParameterConstraint(h);
                return names.Entity(constraint.Type) + " attributes " + string.Join(";", CustomAttributes(md, names, constraint.GetCustomAttributes()));
            });
            lines.Add($"generic {parameter.Index} {md.GetString(parameter.Name)} | {parameter.Attributes} | constraints {string.Join(",", constraints)} | attributes {string.Join(";", CustomAttributes(md, names, parameter.GetCustomAttributes()))}");
        }
    }

    static IEnumerable<string> CustomAttributes(MetadataReader md, Names names, CustomAttributeHandleCollection handles)
    {
        foreach (var handle in handles)
        {
            var attribute = md.GetCustomAttribute(handle);
            yield return names.Entity(attribute.Constructor) + " " + Blob(md, attribute.Value);
        }
    }

    static string Constant(MetadataReader md, ConstantHandle handle)
    {
        if (handle.IsNil) return "(nil)";
        var constant = md.GetConstant(handle);
        return constant.TypeCode + " " + Blob(md, constant.Value);
    }

    static string Blob(MetadataReader md, BlobHandle handle) => handle.IsNil ? "(nil)" : Convert.ToHexString(md.GetBlobBytes(handle)).ToLowerInvariant();

    static Dictionary<ushort, OpCode> opCodes;

    static List<string> Decode(MetadataReader md, Names names, MethodBodyBlock body)
    {
        opCodes ??= typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (OpCode)f.GetValue(null)).ToDictionary(o => (ushort)o.Value);
        byte[] il = body.GetILBytes();
        var starts = new List<int>();
        var raw = new List<(OpCode Op, int Offset, int Next, byte[] Operand)>();
        int position = 0;
        while (position < il.Length)
        {
            int at = position;
            ushort value = il[position++];
            if (value == 0xFE) value = (ushort)(0xFE00 | il[position++]);
            if (!opCodes.TryGetValue(value, out var op)) throw new CompareFailure("unknown IL opcode " + value.ToString("x4"));
            int size = op.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, position),
                _ => 4,
            };
            if (size < 0 || position + size > il.Length) throw new CompareFailure("truncated IL operand");
            raw.Add((op, at, position + size, il.AsSpan(position, size).ToArray()));
            starts.Add(at);
            position += size;
        }
        int Index(int offset)
        {
            int index = starts.BinarySearch(offset);
            return index >= 0 ? index : -1;
        }
        var lines = new List<string> { "maxstack " + body.MaxStack + " initlocals " + body.LocalVariablesInitialized };
        if (!body.LocalSignature.IsNil)
        {
            var signature = md.GetStandaloneSignature(body.LocalSignature);
            lines.Add("locals " + string.Join(", ", signature.DecodeLocalSignature(names, null)));
        }
        foreach (var region in body.ExceptionRegions)
        {
            lines.Add($"region {region.Kind} try {Index(region.TryOffset)}-{Index(region.TryOffset + region.TryLength)} handler {Index(region.HandlerOffset)}-{Index(region.HandlerOffset + region.HandlerLength)}"
                + (region.CatchType.IsNil ? "" : " catch " + names.Entity(region.CatchType)) + (region.Kind == ExceptionRegionKind.Filter ? " filter " + Index(region.FilterOffset) : ""));
        }
        foreach (var (op, offset, next, operand) in raw)
        {
            string argument = op.OperandType switch
            {
                OperandType.InlineNone => "",
                OperandType.ShortInlineBrTarget => "-> " + Index(next + (sbyte)operand[0]),
                OperandType.InlineBrTarget => "-> " + Index(next + BitConverter.ToInt32(operand, 0)),
                OperandType.ShortInlineI => ((sbyte)operand[0]).ToString(),
                OperandType.ShortInlineVar => operand[0].ToString(),
                OperandType.InlineVar => BitConverter.ToUInt16(operand, 0).ToString(),
                OperandType.InlineI => BitConverter.ToInt32(operand, 0).ToString(),
                OperandType.InlineI8 => BitConverter.ToInt64(operand, 0).ToString(),
                OperandType.ShortInlineR => "r4 " + BitConverter.ToInt32(operand, 0).ToString("x8"),
                OperandType.InlineR => "r8 " + BitConverter.ToInt64(operand, 0).ToString("x16"),
                OperandType.InlineSwitch => "switch " + string.Join(",", Enumerable.Range(0, BitConverter.ToInt32(operand, 0)).Select(k => Index(next + BitConverter.ToInt32(operand, 4 + 4 * k)))),
                OperandType.InlineString => JsonSerializer.Serialize(md.GetUserString(MetadataTokens.UserStringHandle(BitConverter.ToInt32(operand, 0) & 0xFFFFFF))),
                _ => names.Token(BitConverter.ToInt32(operand, 0)),
            };
            lines.Add(op.Name + (argument.Length > 0 ? " " + argument : ""));
        }
        return lines;
    }
}

sealed class Names : ISignatureTypeProvider<string, object>
{
    readonly MetadataReader md;
    readonly Dictionary<int, string> typeKeys;

    public Names(MetadataReader md, Dictionary<int, string> typeKeys)
    {
        this.md = md;
        this.typeKeys = typeKeys;
    }

    public static bool IsGlobalAnonymousType(MetadataReader md, TypeDefinition type)
    {
        if (!type.GetDeclaringType().IsNil) return false;
        string name = md.GetString(type.Name);
        return Regex.IsMatch(name, "^<>f__Anonymous(?:Type|Delegate)\\d+(?:`\\d+)?$", RegexOptions.CultureInvariant);
    }

    public static string ShapeTypeName(string raw) => Regex.Replace(raw, "^(<>f__Anonymous(?:Type|Delegate))\\d+", "$1#", RegexOptions.CultureInvariant);

    public static string RawTypeName(MetadataReader md, TypeDefinitionHandle handle)
    {
        var type = md.GetTypeDefinition(handle);
        var outer = type.GetDeclaringType();
        string name = md.GetString(type.Name);
        if (!outer.IsNil) return RawTypeName(md, outer) + "+" + name;
        string ns = md.GetString(type.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }

    public string Entity(EntityHandle handle)
    {
        if (handle.IsNil) return "(nil)";
        return Token(MetadataTokens.GetToken(handle));
    }

    public string Token(int token)
    {
        var handle = MetadataTokens.EntityHandle(token);
        switch (handle.Kind)
        {
            case HandleKind.TypeDefinition: return Type((TypeDefinitionHandle)handle);
            case HandleKind.TypeReference: return TypeRef((TypeReferenceHandle)handle);
            case HandleKind.TypeSpecification: return md.GetTypeSpecification((TypeSpecificationHandle)handle).DecodeSignature(this, null);
            case HandleKind.FieldDefinition:
            {
                var field = md.GetFieldDefinition((FieldDefinitionHandle)handle);
                return Type(field.GetDeclaringType()) + "::" + md.GetString(field.Name) + " : " + field.DecodeSignature(this, null);
            }
            case HandleKind.MethodDefinition: return Method((MethodDefinitionHandle)handle);
            case HandleKind.MemberReference:
            {
                var reference = md.GetMemberReference((MemberReferenceHandle)handle);
                string parent = reference.Parent.Kind switch
                {
                    HandleKind.TypeDefinition => Type((TypeDefinitionHandle)reference.Parent),
                    HandleKind.TypeReference => TypeRef((TypeReferenceHandle)reference.Parent),
                    HandleKind.TypeSpecification => md.GetTypeSpecification((TypeSpecificationHandle)reference.Parent).DecodeSignature(this, null),
                    HandleKind.MethodDefinition => Method((MethodDefinitionHandle)reference.Parent),
                    _ => reference.Parent.Kind.ToString(),
                };
                string name = md.GetString(reference.Name);
                if (reference.GetKind() == MemberReferenceKind.Field) return parent + "::" + name + " : " + reference.DecodeFieldSignature(this, null);
                return Signature(reference.DecodeMethodSignature(this, null)) + " " + parent + "::" + name;
            }
            case HandleKind.MethodSpecification:
            {
                var specification = md.GetMethodSpecification((MethodSpecificationHandle)handle);
                return Entity(specification.Method) + "<" + string.Join(",", specification.DecodeSignature(this, null)) + ">";
            }
            case HandleKind.StandaloneSignature:
            {
                var signature = md.GetStandaloneSignature((StandaloneSignatureHandle)handle);
                var header = md.GetBlobReader(signature.Signature).ReadSignatureHeader();
                if ((header.RawValue & 0x0f) == 0x07) return "locals(" + string.Join(",", signature.DecodeLocalSignature(this, null)) + ")";
                return "signature " + Signature(signature.DecodeMethodSignature(this, null));
            }
            case HandleKind.AssemblyReference: return "assembly " + md.GetString(md.GetAssemblyReference((AssemblyReferenceHandle)handle).Name);
            case HandleKind.AssemblyFile: return "file " + md.GetString(md.GetAssemblyFile((AssemblyFileHandle)handle).Name);
            default: return handle.Kind + " " + token.ToString("x8");
        }
    }

    public string Method(MethodDefinitionHandle handle)
    {
        var method = md.GetMethodDefinition(handle);
        var signature = method.DecodeSignature(this, null);
        return TreeBridgeMap.Method(signature.ReturnType + " " + Type(method.GetDeclaringType()) + "::" + md.GetString(method.Name)
            + (signature.GenericParameterCount > 0 ? "`" + signature.GenericParameterCount : "") + "(" + string.Join(",", signature.ParameterTypes) + ")");
    }

    public string MethodSignature(MethodDefinition method) => Signature(method.DecodeSignature(this, null));

    public string Signature(MethodSignature<string> signature)
    {
        return $"{signature.Header} {signature.ReturnType}`{signature.GenericParameterCount}({string.Join(",", signature.ParameterTypes)})";
    }

    public string Type(TypeDefinitionHandle handle)
    {
        int row = MetadataTokens.GetRowNumber(handle);
        if (typeKeys != null && typeKeys.TryGetValue(row, out string key)) return key;
        string raw = RawTypeName(md, handle);
        return IsGlobalAnonymousType(md, md.GetTypeDefinition(handle)) ? ShapeTypeName(raw) : raw;
    }

    string TypeRef(TypeReferenceHandle handle)
    {
        var type = md.GetTypeReference(handle);
        string name = md.GetString(type.Name);
        if (type.ResolutionScope.Kind == HandleKind.TypeReference) return TypeRef((TypeReferenceHandle)type.ResolutionScope) + "+" + name;
        string ns = md.GetString(type.Namespace);
        string scope;
        switch (type.ResolutionScope.Kind)
        {
            case HandleKind.AssemblyReference:
            {
                var reference = md.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope);
                string culture = md.GetString(reference.Culture);
                byte[] token = reference.PublicKeyOrToken.IsNil ? Array.Empty<byte>() : md.GetBlobBytes(reference.PublicKeyOrToken);
                if (token.Length != 0 && (reference.Flags & System.Reflection.AssemblyFlags.PublicKey) != 0)
                    token = System.Security.Cryptography.SHA1.HashData(token).TakeLast(8).Reverse().ToArray();
                scope = $"[{md.GetString(reference.Name)}, Version={reference.Version}, Culture={(culture.Length == 0 ? "neutral" : culture)}, PublicKeyToken={(token.Length == 0 ? "null" : Convert.ToHexString(token).ToLowerInvariant())}]";
                break;
            }
            case HandleKind.ModuleReference:
                scope = "[module " + md.GetString(md.GetModuleReference((ModuleReferenceHandle)type.ResolutionScope).Name) + "]";
                break;
            case HandleKind.ModuleDefinition:
                scope = "[this module]";
                break;
            default:
                throw new CompareFailure("unsupported type reference resolution scope: " + type.ResolutionScope.Kind);
        }
        return scope + (ns.Length == 0 ? name : ns + "." + name);
    }

    public string GetArrayType(string elementType, ArrayShape shape) => elementType + "[" + new string(',', shape.Rank - 1) + "]";
    public string GetByReferenceType(string elementType) => elementType + "&";
    public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr " + Signature(signature);
    public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) => genericType + "<" + string.Join(",", typeArguments) + ">";
    public string GetGenericMethodParameter(object genericContext, int index) => "!!" + index;
    public string GetGenericTypeParameter(object genericContext, int index) => "!" + index;
    public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType + (isRequired ? " modreq(" : " modopt(") + modifier + ")";
    public string GetPinnedType(string elementType) => elementType + " pinned";
    public string GetPointerType(string elementType) => elementType + "*";
    public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode.ToString();
    public string GetSZArrayType(string elementType) => elementType + "[]";
    public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => Type(handle);
    public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => TypeRef(handle);
    public string GetTypeFromSpecification(MetadataReader reader, object genericContext, TypeSpecificationHandle handle, byte rawTypeKind) => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);
}
