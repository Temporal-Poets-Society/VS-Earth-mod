// Shared input, metadata and report models for the compiled comparison (Earth SU-0013, plan 13.4 / 13.9 point 2).
using System.Text;

enum DifferenceClass
{
    ExplainedDebugPaths,
    ExplainedCompileOrder,
    Unexplained,
}

sealed class Difference
{
    public DifferenceClass Class;
    public string Text;

    public Difference(DifferenceClass kind, string text)
    {
        Class = kind;
        Text = text;
    }

    public string Label => Class switch
    {
        DifferenceClass.ExplainedDebugPaths => "explained debug-paths",
        DifferenceClass.ExplainedCompileOrder => "explained compile-order",
        _ => "UNEXPLAINED",
    };
}

sealed class CompareReport
{
    public static readonly string[] SectionNames = { "A. Compile items", "B. Portable PDB", "C. Assembly", "D. Multi-file type fragments" };
    readonly List<Difference>[] sections = SectionNames.Select(_ => new List<Difference>()).ToArray();

    public IReadOnlyList<Difference> this[int section] => sections[section];
    public int UnexplainedCount => sections.Sum(s => s.Count(d => d.Class == DifferenceClass.Unexplained));
    public int CountUnexplained(int section) => sections[section].Count(d => d.Class == DifferenceClass.Unexplained);
    public void Add(int section, DifferenceClass kind, string text) => sections[section].Add(new Difference(kind, text));

    public string ResultLine()
    {
        int bad = UnexplainedCount;
        if (bad != 0) return "RESULT UNEXPLAINED " + bad;
        var classes = sections.SelectMany(s => s).Select(d => d.Class).Distinct().OrderBy(c => c).ToArray();
        if (classes.Length == 0) return "RESULT identical";
        return "RESULT explained: " + string.Join(", ", classes.Select(c => c == DifferenceClass.ExplainedDebugPaths ? "debug-paths" : "compile-order"));
    }

    public void Write(string path, SideInput left, SideInput right)
    {
        var text = new StringBuilder();
        text.AppendLine("Compiled comparison (Earth SU-0013, plan 13.4 / 13.9 point 2)");
        text.AppendLine($"base assembly SHA-256      {left.AssemblyHash}");
        text.AppendLine($"candidate assembly SHA-256 {right.AssemblyHash}");
        text.AppendLine($"base PDB SHA-256           {left.PdbHash}");
        text.AppendLine($"candidate PDB SHA-256      {right.PdbHash}");
        text.AppendLine($"base compile items         {left.Items.Count}");
        text.AppendLine($"candidate compile items    {right.Items.Count}");
        for (int i = 0; i < sections.Length; i++)
        {
            text.AppendLine();
            text.AppendLine(SectionNames[i]);
            text.AppendLine(new string('-', SectionNames[i].Length));
            if (sections[i].Count == 0) text.AppendLine("no differences");
            foreach (var difference in sections[i]) text.AppendLine($"{difference.Label}: {difference.Text}");
        }
        text.AppendLine();
        text.Append(ResultLine());
        File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
    }
}

sealed class CompileItem
{
    public int Index;
    public string FullPath;
    public string RelativePath;
    public string Hash;
}

sealed class SideInput
{
    public string Directory;
    public string Tree;
    public string AssemblyPath;
    public string PdbPath;
    public string AssemblyHash;
    public string PdbHash;
    public List<CompileItem> Items;
    public AssemblyModel Assembly;
    public PdbModel Pdb;
}

sealed class DebugEntryModel
{
    public string Type;
    public string Data;
}

sealed class ResourceModel
{
    public string Name;
    public string Description;
}

class MemberModel
{
    public string Key;
    public List<string> Details = new();
}

sealed class MethodModel : MemberModel
{
    public int Row;
    public List<string> Body = new();
}

sealed class TypeModel
{
    public string Key;
    public string RawName;
    public int Row;
    public bool IsPrivateImplementationDetails;
    public List<string> Details = new();
    public List<string> NestedTypes = new();
    public List<MemberModel> Fields = new();
    public List<MethodModel> Methods = new();
    public List<MemberModel> Properties = new();
    public List<MemberModel> Events = new();
}

sealed class AssemblyModel
{
    public List<string> PeDetails = new();
    public List<DebugEntryModel> DebugEntries = new();
    public string Mvid;
    public List<string> DefinitionDetails = new();
    public List<string> AssemblyAttributes = new();
    public List<string> ModuleDetails = new();
    public List<string> ModuleAttributes = new();
    public List<string> AssemblyReferences = new();
    public List<string> ModuleReferences = new();
    public List<ResourceModel> Resources = new();
    public List<TypeModel> Types = new();
    public Dictionary<string, TypeModel> TypesByKey = new(StringComparer.Ordinal);
    public Dictionary<int, string> MethodKeys = new();
    public List<string> RawAnonymousTypeNames = new();
    public int MethodCount;
}

sealed class DocumentModel
{
    public int Row;
    public string Name;
    public string HashAlgorithm;
    public string Checksum;
    public string Language;
}

sealed class PdbMethodModel
{
    public string Key;
    public List<string> Details = new();
    public List<string> DocumentChecksums = new();
}

sealed class PdbModel
{
    public List<DocumentModel> Documents = new();
    public Dictionary<string, PdbMethodModel> MethodsByKey = new(StringComparer.Ordinal);
}

sealed class CompareFailure : Exception
{
    public CompareFailure(string message) : base(message) { }
    public CompareFailure(string message, Exception inner) : base(message, inner) { }
}
