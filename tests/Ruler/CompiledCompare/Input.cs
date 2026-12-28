// Build-input loading and source hashing for the compiled comparison (Earth SU-0013, plan 13.4 / 13.9 point 2).
using System.Security.Cryptography;
using System.Text.Json;

static class Input
{
    public static SideInput Load(string directory, string assemblyName)
    {
        if (string.IsNullOrWhiteSpace(assemblyName) || assemblyName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new CompareFailure("the assembly name must be one file name");
        string dir = Path.GetFullPath(directory);
        string dll = Path.Combine(dir, assemblyName);
        string pdb = Path.Combine(dir, Path.GetFileNameWithoutExtension(assemblyName) + ".pdb");
        string itemsPath = Path.Combine(dir, "compile-items.json");
        string treePath = Path.Combine(dir, "tree.txt");
        RequireFile(dll);
        RequireFile(pdb);
        RequireFile(itemsPath);
        RequireFile(treePath);
        string tree = File.ReadAllText(treePath).Trim();
        if (tree.Length == 0) throw new CompareFailure("empty tree.txt in " + dir);
        tree = Path.GetFullPath(tree);
        if (!Directory.Exists(tree)) throw new CompareFailure("source tree does not exist: " + tree);

        var side = new SideInput
        {
            Directory = dir,
            Tree = tree,
            AssemblyPath = dll,
            PdbPath = pdb,
            AssemblyHash = HashFile(dll),
            PdbHash = HashFile(pdb),
            Items = ReadCompileItems(itemsPath, tree),
        };
        if (side.Items.Count == 0) throw new CompareFailure("no compile items in " + itemsPath);
        side.Assembly = AssemblyReader.Read(dll);
        side.Pdb = PdbReader.Read(pdb, side.Assembly);
        return side;
    }

    static List<CompileItem> ReadCompileItems(string path, string tree)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("Items", out var items) || items.ValueKind != JsonValueKind.Object ||
            !items.TryGetProperty("Compile", out var compile) || compile.ValueKind != JsonValueKind.Array)
            throw new CompareFailure("compile-items.json has no Items.Compile array: " + path);
        var result = new List<CompileItem>();
        foreach (var item in compile.EnumerateArray())
        {
            if (!item.TryGetProperty("FullPath", out var fullPathValue)) throw new CompareFailure("a compile item has no FullPath: " + path);
            string fullPath = fullPathValue.GetString();
            if (string.IsNullOrWhiteSpace(fullPath)) throw new CompareFailure("a compile item has an empty FullPath: " + path);
            fullPath = Path.GetFullPath(fullPath);
            RequireFile(fullPath);
            string relative = Path.GetRelativePath(tree, fullPath).Replace('\\', '/');
            result.Add(new CompileItem { Index = result.Count, FullPath = fullPath, RelativePath = relative, Hash = HashFile(fullPath) });
        }
        return result;
    }

    public static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    public static string HashBytes(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    static void RequireFile(string path)
    {
        if (!File.Exists(path)) throw new CompareFailure("missing file: " + path);
    }
}
