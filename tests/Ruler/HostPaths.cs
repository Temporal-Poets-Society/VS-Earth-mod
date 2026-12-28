using System.Collections.Concurrent;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using HarmonyLib;
using Vintagestory.API.Server;

namespace EarthRuler;

/// <summary>(SU-0013 O2, X3) The ground world's kept and rebuilt host-column contents and their hand-offs.</summary>
static class HostPaths
{
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    sealed class Mark
    {
        public int ChunkX, ChunkZ;
        public string Origin, Content;
    }

    static readonly ConcurrentDictionary<(int X, int Z), (bool Ok, string Content)> rebuiltColumns = new();
    static readonly ConcurrentDictionary<(int X, int Z, object Table), Mark> marks = new();
    static readonly ConcurrentQueue<string> deferredFailures = new();
    static readonly Dictionary<(int X, int Z), string> keptColumns = new();
    static readonly object keptLock = new();

    static Func<int, int, bool> recorded;
    static Type tableType;
    static FieldInfo rebuiltField, chunkXField, chunkZField, rebuildField, geologyInstance;
    static PropertyInfo layersProperty;
    static MethodInfo resetMethod;

    static Type T(string name) => AccessTools.TypeByName(name) ?? throw new TypeLoadException(name);
    static FieldInfo Field(Type type, string name) => type.GetField(name, Any) ?? throw new MissingFieldException(type.FullName, name);

    public static void Install(Harmony harmony, Func<int, int, bool> isRecorded)
    {
        recorded = isRecorded;
        Type layersType = T("EarthMap.EarthOreLayers");
        Type keepOwner = AccessTools.TypeByName("EarthMap.Core.GroundHostColumns") ?? layersType;
        MethodInfo tableFor = layersType.GetMethod("TableFor", Any, null,
            new[] { typeof(IServerChunk[]), typeof(int), typeof(int) }, null) ?? throw new MissingMethodException(layersType.FullName, "TableFor");
        tableType = tableFor.ReturnType;
        MethodInfo keep = keepOwner.GetMethod("Keep", Any, null, new[] { tableType }, null)
            ?? throw new MissingMethodException(keepOwner.FullName, "Keep");

        rebuiltField = Field(tableType, "Rebuilt");
        chunkXField = Field(tableType, "ChunkX");
        chunkZField = Field(tableType, "ChunkZ");
        resetMethod = tableType.GetMethod("Reset", Any, null, new[] { typeof(int), typeof(int) }, null)
            ?? throw new MissingMethodException(tableType.FullName, "Reset");
        rebuildField = Field(layersType, "rebuild");

        // the running geology system (its static `instance`, in the base and every O2 build) and its instance property Layers
        Type geologyType = T("EarthMap.EarthGeology");
        geologyInstance = geologyType.GetField("instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new MissingFieldException(geologyType.FullName, "instance");
        layersProperty = geologyType.GetProperty("Layers", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new MissingMemberException(geologyType.FullName, "Layers");

        harmony.Patch(keep, postfix: new HarmonyMethod(typeof(HostPaths), nameof(AfterKeep)));
        harmony.Patch(tableFor, postfix: new HarmonyMethod(typeof(HostPaths), nameof(AfterTableFor)));
    }

    static void AfterKeep(object[] __args)
    {
        try
        {
            object table = __args[0];
            if ((bool)rebuiltField.GetValue(table)) return;
            int x = (int)chunkXField.GetValue(table), z = (int)chunkZField.GetValue(table);
            if (!recorded(x, z)) return;
            string content = Content(table);
            lock (keptLock)
            {
                if (keptColumns.ContainsKey((x, z))) deferredFailures.Enqueue($"kept twice {x} {z}");
                keptColumns[(x, z)] = content;
            }
        }
        catch (Exception e) { deferredFailures.Enqueue("AfterKeep: " + e); }
    }

    static void AfterTableFor(object __instance, object[] __args, object __result)
    {
        // a postfix on the game's own call: never throw into it; with no live geology the call is not the game's hand-off
        try
        {
            int x = (int)__args[1], z = (int)__args[2];
            if (!recorded(x, z)) return;
            object geology = geologyInstance.GetValue(null);
            if (geology == null || !ReferenceEquals(__instance, layersProperty.GetValue(geology))) return;
            if (__result == null)
            {
                deferredFailures.Enqueue($"TableFor returned null for column {x} {z}");
                return;
            }
            string origin = (bool)rebuiltField.GetValue(__result) ? "rebuilt" : "kept";
            marks.GetOrAdd((x, z, __result), _ => new Mark { ChunkX = x, ChunkZ = z, Origin = origin, Content = Content(__result) });
        }
        catch (Exception e) { deferredFailures.Enqueue("AfterTableFor: " + e); }
    }

    static object LiveLayers()
    {
        object geology = geologyInstance.GetValue(null) ?? throw new InvalidOperationException("EarthGeology.instance is null");
        return layersProperty.GetValue(geology) ?? throw new InvalidOperationException("EarthGeology.Layers is null");
    }

    public static void Rebuild(IServerChunk[] chunks, int chunkX, int chunkZ)
    {
        object layers = LiveLayers();
        var rebuild = (Delegate)rebuildField.GetValue(layers);
        object table = Activator.CreateInstance(tableType, true);
        resetMethod.Invoke(table, new object[] { chunkX, chunkZ });
        bool ok = (bool)rebuild.DynamicInvoke(chunks, chunkX, chunkZ, table);
        rebuiltColumns[(chunkX, chunkZ)] = (ok, Content(table));
    }

    public static string Write(bool record, string dir, string outDir, IEnumerable<(int X, int Z)> columns, List<string> failures)
    {
        foreach (string failure in deferredFailures.OrderBy(f => f, StringComparer.Ordinal)) failures.Add(failure);
        var ordered = columns.OrderBy(c => c.X).ThenBy(c => c.Z).ToList();
        if (ordered.Count == 0) failures.Add("paths: no recorded column");

        Dictionary<(int X, int Z), string> kept;
        lock (keptLock) kept = new Dictionary<(int X, int Z), string>(keptColumns);
        // The same loaded EarthMap.dll that LevelB names through Program.Identity().
        string identity = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(EarthMap.EarthMapSystem).Assembly.Location)));
        var lines = new List<string> { "identity " + identity };
        var pathLines = new Dictionary<string, string>();
        foreach (var column in ordered)
        {
            if (kept.TryGetValue(column, out string content))
            {
                string line = $"kept {column.X} {column.Z} {content}";
                lines.Add(line);
                pathLines[$"kept {column.X} {column.Z}"] = line;
            }
            else failures.Add($"column {column.X} {column.Z} has no kept line");
        }
        foreach (var column in ordered)
        {
            if (rebuiltColumns.TryGetValue(column, out var rebuilt))
            {
                string line = $"rebuilt {column.X} {column.Z} {rebuilt.Ok} {rebuilt.Content}";
                lines.Add(line);
                pathLines[$"rebuilt {column.X} {column.Z}"] = line;
            }
            else failures.Add($"column {column.X} {column.Z} has no rebuilt line");
        }

        var handoffs = marks.Values.ToList();
        foreach (var column in ordered)
            if (!handoffs.Any(m => m.ChunkX == column.X && m.ChunkZ == column.Z))
                failures.Add($"column {column.X} {column.Z} has no hand-off");
        var handoffLines = new List<string>();
        foreach (Mark mark in handoffs)
        {
            string expected = mark.Origin == "kept"
                ? kept.TryGetValue((mark.ChunkX, mark.ChunkZ), out string keptContent) ? keptContent : null
                : rebuiltColumns.TryGetValue((mark.ChunkX, mark.ChunkZ), out var rebuiltContent) ? rebuiltContent.Content : null;
            bool same = expected == mark.Content;
            handoffLines.Add($"handoff {mark.Origin} {mark.ChunkX} {mark.ChunkZ} {(same ? "ok" : "DIFFERENT")}");
            if (!same) failures.Add($"hand-off of {mark.ChunkX} {mark.ChunkZ} ({mark.Origin}) is not that path's content");
        }
        lines.AddRange(handoffLines.OrderBy(line => line, StringComparer.Ordinal));
        lines.Add($"handoffs kept {handoffs.Count(m => m.Origin == "kept")} rebuilt {handoffs.Count(m => m.Origin == "rebuilt")}");
        File.WriteAllLines(Path.Combine(record ? dir : outDir, "paths.txt"), lines);

        if (record) return null;
        string recordedFile = Path.Combine(dir, "paths.txt");
        if (!File.Exists(recordedFile)) recordedFile = Environment.GetEnvironmentVariable("EARTH_X3_BASE");
        if (string.IsNullOrWhiteSpace(recordedFile)) return "paths: no reference (not measured)";

        string[] reference;
        try
        {
            string referencePath = ResolvedPath(recordedFile), outputPath = ResolvedPath(outDir);
            if (referencePath.Equals(outputPath, StringComparison.OrdinalIgnoreCase)
                || referencePath.StartsWith(Path.TrimEndingDirectorySeparator(outputPath) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return "paths: reference is in the replay's output folder: " + referencePath;
            if (!File.Exists(referencePath)) return "paths: reference file is missing: " + referencePath;
            reference = File.ReadAllLines(referencePath);
        }
        catch (Exception e) { return "paths: cannot read reference: " + e.Message; }
        if (reference.Length == 0 || !reference[0].StartsWith("identity ", StringComparison.Ordinal))
            return "paths: reference has no identity line: " + recordedFile;
        string referenceIdentity = reference[0]["identity ".Length..];
        if (referenceIdentity.Length != 64 || !referenceIdentity.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F' or >= 'a' and <= 'f'))
            return "paths: reference has an invalid SHA-256 identity: " + recordedFile;

        // A reference, including EARTH_X3_BASE, must come from the build that made this record.
        string recordIdentity;
        try
        {
            string levelbFile = Path.Combine(dir, "levelb.txt");
            if (!File.Exists(levelbFile)) return "paths: the record names no build";
            string earthLine = File.ReadLines(levelbFile).FirstOrDefault(line => line.StartsWith("earth ", StringComparison.Ordinal));
            recordIdentity = Regex.Match(earthLine ?? "", @" sha256 ([0-9A-Fa-f]{64}) mvid ").Groups[1].Value;
        }
        catch (Exception e) { return "paths: cannot read the record's build: " + e.Message; }
        if (recordIdentity.Length == 0) return "paths: the record names no build";
        if (!referenceIdentity.Equals(recordIdentity, StringComparison.OrdinalIgnoreCase))
            return $"paths: reference identity {referenceIdentity} is not the record's build {recordIdentity}";

        var recordedLines = new Dictionary<string, string>();
        foreach (string line in reference.Skip(1))
        {
            string key = PathKey(line);
            if (key != null) recordedLines[key] = line;
        }
        foreach (string key in pathLines.Keys.Union(recordedLines.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            pathLines.TryGetValue(key, out string line);
            recordedLines.TryGetValue(key, out string recordedLine);
            if (line != recordedLine) failures.Add($"paths: {line ?? recordedLine} differs from the reference");
        }
        return null;
    }

    // Resolve parent junctions/symlinks too, so an alias cannot put a replay-owned reference outside the path check.
    static string ResolvedPath(string path)
    {
        string full = Path.GetFullPath(path), resolved = Path.GetPathRoot(full);
        foreach (string part in full[resolved.Length..].Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries))
        {
            resolved = Path.Combine(resolved, part);
            FileSystemInfo entry = Directory.Exists(resolved) ? new DirectoryInfo(resolved) : new FileInfo(resolved);
            resolved = entry.ResolveLinkTarget(true)?.FullName ?? resolved;
        }
        return Path.TrimEndingDirectorySeparator(resolved);
    }

    static string PathKey(string line)
    {
        var parts = line.Split(' ');
        return parts.Length >= 4 && (parts[0] == "kept" || parts[0] == "rebuilt")
            ? parts[0] + " " + parts[1] + " " + parts[2]
            : null;
    }

    static string Content(object table)
    {
        if (table == null) return "null";
        Type type = table.GetType();
        var top = (int[])Field(type, "Top").GetValue(table);
        var depth = (int[])Field(type, "Depth").GetValue(table);
        var start = (int[])Field(type, "Start").GetValue(table);
        var length = (int[])Field(type, "Length").GetValue(table);
        var regionalAge = (byte[])Field(type, "RegionalAge").GetValue(table);
        var regionalEvaporite = (bool[])Field(type, "RegionalEvaporite").GetValue(table);
        var saltBasin = (bool[])Field(type, "SaltBasin").GetValue(table);
        var surface = (byte[])Field(type, "Surface").GetValue(table);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        for (int k = 0; k < 1024; k++)
        {
            writer.Write(top[k]);
            if (top[k] == -1) continue;
            writer.Write(depth[k]);
            writer.Write(start[k]);
            writer.Write(length[k]);
            writer.Write(regionalAge[k]);
            writer.Write(regionalEvaporite[k]);
            writer.Write(saltBasin[k]);
            writer.Write(surface[k]);
        }
        int count = (int)Field(type, "Count").GetValue(table);
        writer.Write(count);
        foreach (string name in new[] { "End", "Code" })
        {
            var values = (int[])Field(type, name).GetValue(table);
            for (int i = 0; i < count; i++) writer.Write(values[i]);
        }
        writer.Flush();
        return Convert.ToHexString(SHA256.HashData(stream.ToArray()));
    }
}
