// Four-part comparison and explanation rules for the compiled comparison (Earth SU-0013, plan 13.4 / 13.9 point 2).
static class CompiledComparison
{
    public static int Run(string baseDirectory, string candidateDirectory, string assemblyName, string output)
    {
        var left = Input.Load(baseDirectory, assemblyName);
        var right = Input.Load(candidateDirectory, assemblyName);
        var report = new CompareReport();
        var orderPairs = CompareCompileItems(left.Items, right.Items, report, out bool identityClean);
        bool pdbPathsChanged = ComparePdb(left, right, report);
        bool fragmentsClean = CompareFragments(left, right, report);
        bool orderChanged = orderPairs.Count != 0;
        foreach (var pair in orderPairs)
        {
            report.Add(0, fragmentsClean ? DifferenceClass.ExplainedCompileOrder : DifferenceClass.Unexplained,
                $"compile item order base #{pair.Left.Index} candidate #{pair.Right.Index}: {pair.Left.RelativePath} -> {pair.Right.RelativePath}");
        }
        bool allowCompileOrder = identityClean && orderChanged && fragmentsClean;
        CompareAssembly(left, right, report, allowCompileOrder, pdbPathsChanged);
        string directory = Path.GetDirectoryName(Path.GetFullPath(output));
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        report.Write(output, left, right);
        Console.WriteLine(report.ResultLine());
        return report.UnexplainedCount == 0 ? 0 : 1;
    }

    static List<(CompileItem Left, CompileItem Right)> CompareCompileItems(List<CompileItem> left, List<CompileItem> right, CompareReport report, out bool identityClean)
    {
        identityClean = true;
        var remaining = new Dictionary<string, Queue<CompileItem>>(StringComparer.Ordinal);
        foreach (var item in right)
        {
            if (!remaining.TryGetValue(item.Hash, out var queue)) remaining.Add(item.Hash, queue = new Queue<CompileItem>());
            queue.Enqueue(item);
        }
        var order = new List<(CompileItem, CompileItem)>();
        foreach (var item in left)
        {
            if (!remaining.TryGetValue(item.Hash, out var queue) || queue.Count == 0)
            {
                identityClean = false;
                report.Add(0, DifferenceClass.Unexplained, $"compile item has no partner (added, removed or changed content): base #{item.Index} {item.RelativePath} SHA-256 {item.Hash}");
                continue;
            }
            var partner = queue.Dequeue();
            if (item.RelativePath != partner.RelativePath)
                report.Add(0, DifferenceClass.ExplainedDebugPaths, $"compile item renamed: base #{item.Index} {item.RelativePath} -> candidate #{partner.Index} {partner.RelativePath} SHA-256 {item.Hash}");
            if (item.Index != partner.Index) order.Add((item, partner));
        }
        foreach (var queue in remaining.Values)
        {
            foreach (var item in queue)
            {
                identityClean = false;
                report.Add(0, DifferenceClass.Unexplained, $"compile item has no partner (added, removed or changed content): candidate #{item.Index} {item.RelativePath} SHA-256 {item.Hash}");
            }
        }
        return order;
    }

    static bool ComparePdb(SideInput left, SideInput right, CompareReport report)
    {
        bool pathsChanged = false;
        var remaining = new Dictionary<string, Queue<DocumentModel>>(StringComparer.Ordinal);
        foreach (var document in right.Pdb.Documents)
        {
            if (!remaining.TryGetValue(document.Checksum, out var queue)) remaining.Add(document.Checksum, queue = new Queue<DocumentModel>());
            queue.Enqueue(document);
        }
        foreach (var document in left.Pdb.Documents)
        {
            if (!remaining.TryGetValue(document.Checksum, out var queue) || queue.Count == 0)
            {
                report.Add(1, DifferenceClass.Unexplained, $"PDB document has no partner: base {document.Name} checksum {document.Checksum}");
                continue;
            }
            var partner = queue.Dequeue();
            if (document.Name != partner.Name)
            {
                pathsChanged = true;
                report.Add(1, DifferenceClass.ExplainedDebugPaths, $"PDB document path: {document.Name} -> {partner.Name} checksum {document.Checksum}");
            }
            if (document.HashAlgorithm != partner.HashAlgorithm)
                report.Add(1, DifferenceClass.Unexplained, $"PDB document hash algorithm {document.Name}: {document.HashAlgorithm} -> {partner.HashAlgorithm}");
            if (document.Language != partner.Language)
                report.Add(1, DifferenceClass.Unexplained, $"PDB document language {document.Name}: {document.Language} -> {partner.Language}");
        }
        foreach (var queue in remaining.Values)
            foreach (var document in queue)
                report.Add(1, DifferenceClass.Unexplained, $"PDB document has no partner: candidate {document.Name} checksum {document.Checksum}");

        foreach (string key in left.Pdb.MethodsByKey.Keys.Union(right.Pdb.MethodsByKey.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            bool hasLeft = left.Pdb.MethodsByKey.TryGetValue(key, out var a);
            bool hasRight = right.Pdb.MethodsByKey.TryGetValue(key, out var b);
            if (!hasLeft || !hasRight)
            {
                report.Add(1, DifferenceClass.Unexplained, $"PDB method {(hasLeft ? "removed from candidate" : "added in candidate")}: {key}");
                continue;
            }
            int difference = FirstDifference(a.Details, b.Details, out string x, out string y);
            if (difference >= 0) report.Add(1, DifferenceClass.Unexplained, $"PDB method {key} first difference at {difference}: base {x} | candidate {y}");
        }
        return pathsChanged;
    }

    static bool CompareFragments(SideInput left, SideInput right, CompareReport report)
    {
        int before = report.CountUnexplained(3);
        foreach (string key in left.Assembly.TypesByKey.Keys.Intersect(right.Assembly.TypesByKey.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            var a = TypeDocuments(left, key);
            var b = TypeDocuments(right, key);
            if (a.Count < 2 && b.Count < 2) continue;
            var orderedA = OrderDocuments(left, a, key, report);
            var orderedB = OrderDocuments(right, b, key, report);
            if (!orderedA.Select(d => d.Checksum).SequenceEqual(orderedB.Select(d => d.Checksum), StringComparer.Ordinal))
            {
                report.Add(3, DifferenceClass.Unexplained,
                    $"partial type {key}: fragment order {string.Join(", ", orderedA.Select(d => d.Path))} -> {string.Join(", ", orderedB.Select(d => d.Path))}");
            }
        }
        return report.CountUnexplained(3) == before;
    }

    static HashSet<string> TypeDocuments(SideInput side, string typeKey)
    {
        var documents = new HashSet<string>(StringComparer.Ordinal);
        foreach (var method in side.Assembly.TypesByKey[typeKey].Methods)
            if (side.Pdb.MethodsByKey.TryGetValue(method.Key, out var debug))
                documents.UnionWith(debug.DocumentChecksums);
        return documents;
    }

    static List<(string Checksum, string Path)> OrderDocuments(SideInput side, HashSet<string> documents, string typeKey, CompareReport report)
    {
        var itemsByHash = new Dictionary<string, CompileItem>(StringComparer.Ordinal);
        foreach (var item in side.Items)
            if (!itemsByHash.ContainsKey(item.Hash)) itemsByHash.Add(item.Hash, item);
        var result = new List<(string Checksum, string Path, int Index)>();
        foreach (string checksum in documents)
        {
            if (itemsByHash.TryGetValue(checksum, out var item)) result.Add((checksum, item.RelativePath, item.Index));
            else
            {
                report.Add(3, DifferenceClass.Unexplained, $"partial type {typeKey}: document checksum {checksum} has no compile item");
                result.Add((checksum, "<unmapped " + checksum + ">", int.MaxValue));
            }
        }
        return result.OrderBy(d => d.Index).ThenBy(d => d.Checksum, StringComparer.Ordinal).Select(d => (d.Checksum, d.Path)).ToList();
    }

    static void CompareAssembly(SideInput left, SideInput right, CompareReport report, bool allowCompileOrder, bool pdbPathsChanged)
    {
        var a = left.Assembly;
        var b = right.Assembly;
        var debugClass = pdbPathsChanged
            ? (report.CountUnexplained(1) == 0 ? DifferenceClass.ExplainedDebugPaths : DifferenceClass.Unexplained)
            : (allowCompileOrder ? DifferenceClass.ExplainedCompileOrder : DifferenceClass.Unexplained);
        CompareLines(report, 2, "PE/COFF", a.PeDetails, b.PeDetails);
        int debugCount = Math.Max(a.DebugEntries.Count, b.DebugEntries.Count);
        if (a.DebugEntries.Count != b.DebugEntries.Count)
            report.Add(2, DifferenceClass.Unexplained, $"debug directory entry count {a.DebugEntries.Count} -> {b.DebugEntries.Count}");
        for (int i = 0; i < debugCount; i++)
        {
            if (i >= a.DebugEntries.Count || i >= b.DebugEntries.Count)
            {
                report.Add(2, DifferenceClass.Unexplained, $"debug directory entry #{i} {(i >= a.DebugEntries.Count ? "added" : "removed")}");
                continue;
            }
            if (a.DebugEntries[i].Type != b.DebugEntries[i].Type)
                report.Add(2, DifferenceClass.Unexplained, $"debug directory entry #{i} type {a.DebugEntries[i].Type} -> {b.DebugEntries[i].Type}");
            else if (a.DebugEntries[i].Data != b.DebugEntries[i].Data)
                report.Add(2, debugClass,
                    $"debug directory entry #{i} {a.DebugEntries[i].Type}: base {a.DebugEntries[i].Data} | candidate {b.DebugEntries[i].Data}");
        }
        if (a.Mvid != b.Mvid)
            report.Add(2, debugClass, $"module MVID {a.Mvid} -> {b.Mvid}");
        CompareLines(report, 2, "assembly definition", a.DefinitionDetails, b.DefinitionDetails);
        CompareLines(report, 2, "assembly custom attributes", a.AssemblyAttributes, b.AssemblyAttributes);
        CompareLines(report, 2, "module definition", a.ModuleDetails, b.ModuleDetails);
        CompareLines(report, 2, "module custom attributes", a.ModuleAttributes, b.ModuleAttributes);
        CompareSet(report, "assembly reference", a.AssemblyReferences, b.AssemblyReferences);
        CompareSet(report, "module reference", a.ModuleReferences, b.ModuleReferences);
        for (int i = 0; i < Math.Max(a.Resources.Count, b.Resources.Count); i++)
        {
            if (i >= a.Resources.Count || i >= b.Resources.Count)
                report.Add(2, DifferenceClass.Unexplained, $"manifest resource #{i} {(i >= a.Resources.Count ? "added" : "removed")}");
            else if (a.Resources[i].Description != b.Resources[i].Description)
                report.Add(2, DifferenceClass.Unexplained, $"manifest resource #{i}: base {a.Resources[i].Description} | candidate {b.Resources[i].Description}");
        }

        foreach (var key in a.TypesByKey.Keys.Except(b.TypesByKey.Keys).OrderBy(k => k, StringComparer.Ordinal))
            report.Add(2, DifferenceClass.Unexplained, "TypeDef removed: " + key);
        foreach (var key in b.TypesByKey.Keys.Except(a.TypesByKey.Keys).OrderBy(k => k, StringComparer.Ordinal))
            report.Add(2, DifferenceClass.Unexplained, "TypeDef added: " + key);
        var commonOrderA = a.Types.Select(t => t.Key).Where(b.TypesByKey.ContainsKey).ToList();
        var commonOrderB = b.Types.Select(t => t.Key).Where(a.TypesByKey.ContainsKey).ToList();
        if (!commonOrderA.SequenceEqual(commonOrderB, StringComparer.Ordinal))
        {
            int at = FirstDifference(commonOrderA, commonOrderB, out string x, out string y);
            report.Add(2, allowCompileOrder ? DifferenceClass.ExplainedCompileOrder : DifferenceClass.Unexplained,
                $"TypeDef order first difference at {at}: base {x} | candidate {y}");
        }
        bool memberOrdersClean = true;
        foreach (string key in a.TypesByKey.Keys.Intersect(b.TypesByKey.Keys).OrderBy(k => k, StringComparer.Ordinal))
            memberOrdersClean &= CompareType(report, a.TypesByKey[key], b.TypesByKey[key], allowCompileOrder);
        // PDB fragments miss field-only partials. Any unexplained member-order fault (any type) vetoes
        // every compile-order explanation, including part A, the TypeDef order and the debug identities.
        if (!memberOrdersClean)
            for (int section = 0; section < CompareReport.SectionNames.Length; section++)
                foreach (var difference in report[section])
                    if (difference.Class == DifferenceClass.ExplainedCompileOrder) difference.Class = DifferenceClass.Unexplained;
    }

    internal static bool CompareType(CompareReport report, TypeModel a, TypeModel b, bool allowCompileOrder)
    {
        CompareLines(report, 2, "type " + a.Key, a.Details, b.Details);
        bool privateDetails = a.IsPrivateImplementationDetails && b.IsPrivateImplementationDetails;
        bool reorderable = privateDetails && allowCompileOrder;
        bool memberOrdersClean = CompareOrder(report, "type " + a.Key + " nested types", a.NestedTypes, b.NestedTypes, reorderable);
        memberOrdersClean &= CompareMembers(report, a.Key, "field", a.Fields, b.Fields, reorderable);
        memberOrdersClean &= CompareMembers(report, a.Key, "method", a.Methods.Cast<MemberModel>().ToList(), b.Methods.Cast<MemberModel>().ToList(), reorderable);
        memberOrdersClean &= CompareMembers(report, a.Key, "property", a.Properties, b.Properties, reorderable);
        memberOrdersClean &= CompareMembers(report, a.Key, "event", a.Events, b.Events, reorderable);
        var rightMethods = b.Methods.ToDictionary(m => m.Key, StringComparer.Ordinal);
        foreach (var method in a.Methods)
        {
            if (!rightMethods.TryGetValue(method.Key, out var other)) continue;
            int difference = FirstDifference(method.Body, other.Body, out string x, out string y);
            if (difference >= 0)
                report.Add(2, DifferenceClass.Unexplained, $"type {a.Key} method {method.Key} first differing instruction {difference}: base {x} | candidate {y}");
        }
        return memberOrdersClean;
    }

    static bool CompareMembers(CompareReport report, string type, string kind, List<MemberModel> left, List<MemberModel> right, bool reorderable)
    {
        var rightByKey = new Dictionary<string, MemberModel>(StringComparer.Ordinal);
        foreach (var member in right)
        {
            if (!rightByKey.TryAdd(member.Key, member)) throw new CompareFailure($"duplicate {kind} comparison key in {type}: {member.Key}");
        }
        var leftKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in left)
        {
            if (!leftKeys.Add(member.Key)) throw new CompareFailure($"duplicate {kind} comparison key in {type}: {member.Key}");
            if (!rightByKey.ContainsKey(member.Key)) report.Add(2, DifferenceClass.Unexplained, $"type {type} {kind} removed: {member.Key}");
        }
        foreach (var member in right)
            if (!leftKeys.Contains(member.Key)) report.Add(2, DifferenceClass.Unexplained, $"type {type} {kind} added: {member.Key}");
        bool orderClean = CompareOrder(report, $"type {type} {kind} order", left.Select(m => m.Key).ToList(), right.Select(m => m.Key).ToList(), reorderable);
        foreach (var member in left)
        {
            if (!rightByKey.TryGetValue(member.Key, out var other)) continue;
            int difference = FirstDifference(member.Details, other.Details, out string x, out string y);
            if (difference >= 0)
                report.Add(2, DifferenceClass.Unexplained, $"type {type} {kind} {member.Key} first metadata difference at {difference}: base {x} | candidate {y}");
        }
        return orderClean;
    }

    static bool CompareOrder(CompareReport report, string subject, List<string> left, List<string> right, bool reorderable)
    {
        if (left.SequenceEqual(right, StringComparer.Ordinal)) return true;
        bool sameSet = left.Count == right.Count && new HashSet<string>(left, StringComparer.Ordinal).SetEquals(right);
        var kind = reorderable && sameSet ? DifferenceClass.ExplainedCompileOrder : DifferenceClass.Unexplained;
        int at = FirstDifference(left, right, out string x, out string y);
        report.Add(2, kind, $"{subject} first difference at {at}: base {x} | candidate {y}");
        return kind != DifferenceClass.Unexplained;
    }

    static void CompareSet(CompareReport report, string subject, List<string> left, List<string> right)
    {
        var a = new HashSet<string>(left, StringComparer.Ordinal);
        var b = new HashSet<string>(right, StringComparer.Ordinal);
        foreach (string item in a.Except(b).OrderBy(x => x, StringComparer.Ordinal)) report.Add(2, DifferenceClass.Unexplained, $"{subject} removed: {item}");
        foreach (string item in b.Except(a).OrderBy(x => x, StringComparer.Ordinal)) report.Add(2, DifferenceClass.Unexplained, $"{subject} added: {item}");
    }

    static void CompareLines(CompareReport report, int section, string subject, IReadOnlyList<string> left, IReadOnlyList<string> right)
    {
        for (int i = 0; i < Math.Max(left.Count, right.Count); i++)
        {
            string a = i < left.Count ? left[i] : "(none)";
            string b = i < right.Count ? right[i] : "(none)";
            if (a != b) report.Add(section, DifferenceClass.Unexplained, $"{subject} difference at {i}: base {a} | candidate {b}");
        }
    }

    static int FirstDifference(IReadOnlyList<string> left, IReadOnlyList<string> right, out string a, out string b)
    {
        for (int i = 0; i < Math.Max(left.Count, right.Count); i++)
        {
            a = i < left.Count ? left[i] : "(none)";
            b = i < right.Count ? right[i] : "(none)";
            if (a != b) return i;
        }
        a = b = null;
        return -1;
    }
}
