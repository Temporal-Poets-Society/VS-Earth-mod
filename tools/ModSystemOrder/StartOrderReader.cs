using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace ModSystemOrder
{
    /// <summary>
    /// The start order of the mod systems in one built assembly, read from its metadata (no assembly is loaded). A mod
    /// system is a concrete class whose base chain reaches Vintagestory.API.Common.ModSystem, through the assembly's own
    /// types or the game's (followed in <see cref="SearchDirs"/>). Its ExecuteOrder is the nearest override of the game's
    /// virtual slot on that chain, ModSystem's own declaration included, read from its IL (one double constant and ret).
    /// <para>Problems (each fails a run): a base that cannot be resolved (the type might be a system); on a system's chain, a
    /// parameterless ExecuteOrder that hides the game's (<c>new</c>, <c>new virtual</c>, static, or another return type),
    /// since the game then calls another method than the one in the source; an ExecuteOrder that is not one constant.
    /// Types that are not mod systems are not judged, whatever methods they have (gate G3 round 4, Codex). A generic
    /// ExecuteOrder&lt;T&gt;() or one with parameters is an overload, another method: not read, not a problem. An explicit
    /// interface implementation has another metadata name and is not seen.</para>
    /// </summary>
    public sealed class StartOrderReader : IDisposable
    {
        public readonly List<string> Problems = new List<string>();
        public readonly string[] SearchDirs;
        readonly Dictionary<string, Asm> assemblies = new Dictionary<string, Asm>(StringComparer.OrdinalIgnoreCase);

        sealed class Asm
        {
            public FileStream Stream;
            public PEReader Pe;
            public MetadataReader Md;
        }

        /// <param name="gameFolder">The game folder; its Mods and Lib folders are searched too.</param>
        public StartOrderReader(string gameFolder) =>
            SearchDirs = new[] { gameFolder, Path.Combine(gameFolder, "Mods"), Path.Combine(gameFolder, "Lib") };

        public void Dispose()
        {
            foreach (var a in assemblies.Values) { a.Pe.Dispose(); a.Stream.Dispose(); }
            assemblies.Clear();
        }

        /// <summary>Two start orders are the same when they list the same systems in the same order with bit-equal orders.</summary>
        public static bool Same(IReadOnlyList<(string name, double? order)> a, IReadOnlyList<(string name, double? order)> b) =>
            a.Count == b.Count && a.Zip(b).All(p => p.First.name == p.Second.name && Exact(p.First.order) == Exact(p.Second.order));

        static long? Exact(double? d) => d == null ? null : BitConverter.DoubleToInt64Bits(d.Value);

        /// <summary>A declared order change (SU-0013 B2, target.md 19): the system, the base's double and the candidate's.
        /// Lines "type old new", doubles in invariant round-trip form; # starts a comment. A line "type old moved" (B2-Probe)
        /// declares a system that left Earth's assembly for a test mod; its new double is NaN.</summary>
        public static List<(string name, double old, double next)> ReadDeclared(string path)
        {
            var list = new List<(string, double, double)>();
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                var f = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                if (f.Length == 3 && f[2] == "moved" && double.TryParse(f[1], System.Globalization.NumberStyles.Float, inv, out double gone) && double.IsFinite(gone))
                {
                    if (list.Exists(d => d.Item1 == f[0])) throw new FormatException($"{path}: {f[0]} is declared twice");
                    list.Add((f[0], gone, double.NaN));
                    continue;
                }
                if (f.Length != 3 || !double.TryParse(f[1], System.Globalization.NumberStyles.Float, inv, out double old)
                    || !double.TryParse(f[2], System.Globalization.NumberStyles.Float, inv, out double next))
                    throw new FormatException($"{path}: not \"type old new\": {raw}");
                if (!double.IsFinite(old) || !double.IsFinite(next) || old == next)
                    throw new FormatException($"{path}: the doubles must be finite and differ: {raw}");
                if (list.Exists(d => d.Item1 == f[0])) throw new FormatException($"{path}: {f[0]} is declared twice");
                list.Add((f[0], old, next));
            }
            return list;
        }

        /// <summary>The base's start order with each declared change applied: every declared system must be in the base
        /// once, at its declared old double, else a problem. The result keeps the base's order, so <see cref="Same"/> on it and
        /// the candidate passes only when the candidate has the new doubles and every system in the same relative order. A
        /// moved system leaves the base, so a candidate that still holds it differs.</summary>
        public static List<(string name, double? order)> Declare(IReadOnlyList<(string name, double? order)> start,
            IReadOnlyList<(string name, double old, double next)> declared, List<string> problems)
        {
            var result = start.ToList();
            foreach (var (name, old, next) in declared)
            {
                var at = Enumerable.Range(0, result.Count).Where(i => result[i].name == name).ToList();
                if (at.Count != 1) { problems.Add($"declared order change for {name}: {at.Count} such systems in the base, not one"); continue; }
                if (Exact(result[at[0]].order) != Exact(old))
                {
                    problems.Add($"declared order change for {name}: the base has {Show(result[at[0]].order)}, not the declared {Show(old)}");
                    continue;
                }
                if (!double.IsNaN(next)) result[at[0]] = (name, next);
                else result.RemoveAt(at[0]);
            }
            return result;
        }

        /// <summary>The shortest text that round-trips the double (so 0.06 and 0.06001 print apart).</summary>
        public static string Show(double? order) => order?.ToString("R", System.Globalization.CultureInfo.InvariantCulture) ?? "?";

        Asm Open(string path, string name)
        {
            if (assemblies.TryGetValue(name, out var a)) return a;
            var stream = File.OpenRead(path);
            var pe = new PEReader(stream);
            a = new Asm { Stream = stream, Pe = pe, Md = pe.GetMetadataReader() };
            assemblies[name] = a;
            return a;
        }

        /// <summary>A referenced assembly from the game's folders, or null.</summary>
        Asm Find(string name)
        {
            if (assemblies.TryGetValue(name, out var a)) return a;
            foreach (string dir in SearchDirs)
            {
                string path = Path.Combine(dir, name + ".dll");
                if (File.Exists(path)) return Open(path, name);
            }
            return null;
        }

        static string FullName(Asm a, TypeDefinition t)
        {
            string name = a.Md.GetString(t.Name);
            if (t.GetDeclaringType().IsNil) return a.Md.GetString(t.Namespace) + "." + name;
            return FullName(a, a.Md.GetTypeDefinition(t.GetDeclaringType())) + "+" + name;
        }

        (Asm asm, TypeDefinitionHandle handle)? Resolve(Asm a, EntityHandle handle, string of)
        {
            if (handle.IsNil) return null;
            switch (handle.Kind)
            {
                case HandleKind.TypeDefinition:
                    return (a, (TypeDefinitionHandle)handle);
                case HandleKind.TypeSpecification:
                {
                    // a generic instantiation: GENERICINST (0x15), CLASS or VALUETYPE, then the generic type itself
                    var blob = a.Md.GetBlobReader(a.Md.GetTypeSpecification((TypeSpecificationHandle)handle).Signature);
                    if (blob.ReadByte() != 0x15) { Problems.Add($"{of}: a base type of an unknown shape"); return null; }
                    blob.ReadByte();
                    return Resolve(a, blob.ReadTypeHandle(), of);
                }
                case HandleKind.TypeReference:
                {
                    var r = a.Md.GetTypeReference((TypeReferenceHandle)handle);
                    string ns = a.Md.GetString(r.Namespace), name = a.Md.GetString(r.Name);
                    if (r.ResolutionScope.Kind != HandleKind.AssemblyReference)
                    {
                        if (ns.StartsWith("System", StringComparison.Ordinal)) return null;
                        Problems.Add($"{of}: base {ns}.{name} is a nested or module-scoped reference the tool does not follow");
                        return null;
                    }
                    string asmName = a.Md.GetString(a.Md.GetAssemblyReference((AssemblyReferenceHandle)r.ResolutionScope).Name);
                    if (ns.StartsWith("System", StringComparison.Ordinal) && (asmName == "System.Runtime" || asmName == "mscorlib" || asmName == "netstandard" || asmName.StartsWith("System.", StringComparison.Ordinal)))
                        return null;   // a runtime type: no mod system below it
                    var target = Find(asmName);
                    if (target == null) { Problems.Add($"{of}: base {ns}.{name} is in {asmName}, not found in {string.Join("; ", SearchDirs)}"); return null; }
                    foreach (var th in target.Md.TypeDefinitions)
                    {
                        var td = target.Md.GetTypeDefinition(th);
                        if (td.GetDeclaringType().IsNil && target.Md.GetString(td.Name) == name && target.Md.GetString(td.Namespace) == ns) return (target, th);
                    }
                    Problems.Add($"{of}: base {ns}.{name} not found in {asmName}");
                    return null;
                }
            }
            Problems.Add($"{of}: a base handle of kind {handle.Kind}");
            return null;
        }

        static bool IsModSystem(Asm a, TypeDefinition t) =>
            a.Md.GetString(t.Name) == "ModSystem" && a.Md.GetString(t.Namespace) == "Vintagestory.API.Common" && t.GetDeclaringType().IsNil;

        /// <summary>A method's parameter count, whether it is generic, and whether it returns double, from its signature.</summary>
        static (int parameters, bool generic, bool returnsDouble) Signature(Asm a, MethodDefinition m)
        {
            var blob = a.Md.GetBlobReader(m.Signature);
            var header = blob.ReadSignatureHeader();
            if (header.IsGeneric) blob.ReadCompressedInteger();
            int parameters = blob.ReadCompressedInteger();
            var ret = blob.ReadSignatureTypeCode();
            return (parameters, header.IsGeneric, ret == SignatureTypeCode.Double);
        }

        /// <summary>The assembly's mod systems in the order the game starts them (stable by ExecuteOrder, type order kept).</summary>
        public List<(string name, double? order)> Read(string path)
        {
            var main = Open(Path.GetFullPath(path), "candidate:" + Path.GetFullPath(path));
            var list = new List<(string name, double? order)>();
            foreach (var h in main.Md.TypeDefinitions)
            {
                var t = main.Md.GetTypeDefinition(h);
                if ((t.Attributes & System.Reflection.TypeAttributes.Abstract) != 0) continue;
                // walk the base chain; what is found about ExecuteOrder is kept aside until the chain reaches ModSystem
                var found = new List<string>();
                double? order = null; bool orderFound = false, system = false;
                var at = ((Asm asm, TypeDefinitionHandle handle)?)(main, h);
                for (int depth = 0; at != null && depth < 64; depth++)
                {
                    var (asm, th) = at.Value;
                    var td = asm.Md.GetTypeDefinition(th);
                    bool isBase = IsModSystem(asm, td);
                    foreach (var mh in td.GetMethods())
                    {
                        var m = asm.Md.GetMethodDefinition(mh);
                        if (asm.Md.GetString(m.Name) != "ExecuteOrder") continue;
                        var (parameters, generic, returnsDouble) = Signature(asm, m);
                        if (parameters != 0 || generic) continue;   // an overload: another method, not the game's slot
                        var attributes = m.Attributes;
                        bool isStatic = (attributes & System.Reflection.MethodAttributes.Static) != 0;
                        bool isVirtual = (attributes & System.Reflection.MethodAttributes.Virtual) != 0;
                        bool newSlot = (attributes & System.Reflection.MethodAttributes.NewSlot) != 0;
                        // only the game's virtual slot counts: an override (virtual, no new slot, instance, returning
                        // double; sealed allowed), or ModSystem's own declaration of it
                        bool slot = !isStatic && isVirtual && returnsDouble && (isBase ? newSlot : !newSlot);
                        if (!slot)
                        {
                            found.Add($"{FullName(main, t)}: {FullName(asm, td)}.ExecuteOrder hides ModSystem.ExecuteOrder ({(isStatic ? "static" : isVirtual ? (newSlot ? "new virtual" : "virtual") : "new, not virtual")}{(returnsDouble ? "" : ", not double")}): the game calls another method than this one");
                            continue;
                        }
                        if (orderFound) continue;   // a nearer override was taken
                        orderFound = true;
                        if (m.RelativeVirtualAddress == 0) { found.Add($"{FullName(asm, td)}.ExecuteOrder has no body"); continue; }
                        var il = asm.Pe.GetMethodBody(m.RelativeVirtualAddress).GetILBytes();
                        // ldc.r8 <8 bytes>; ret
                        if (il.Length == 10 && il[0] == 0x23 && il[9] == 0x2A) order = BitConverter.ToDouble(il, 1);
                        else found.Add($"{FullName(asm, td)}.ExecuteOrder is not one constant ({il.Length} bytes of IL)");
                    }
                    if (isBase) { system = true; break; }
                    var b = asm.Md.GetTypeDefinition(th).BaseType;
                    at = Resolve(asm, b, FullName(asm, td));
                }
                if (!system) continue;   // not a mod system: its methods are not judged
                Problems.AddRange(found);
                if (!orderFound) Problems.Add($"{FullName(main, t)}: no ExecuteOrder found on its chain");
                list.Add((FullName(main, t), order));
            }
            // the game's sort: stable, by ExecuteOrder (OrderBy is stable)
            return list.OrderBy(s => s.order ?? double.MaxValue).ToList();
        }
    }
}
