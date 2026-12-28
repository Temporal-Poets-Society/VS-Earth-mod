using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.ServerMods.NoObf;

static partial class Checks
{
    /// <summary>EA-0387, EA-0389: the game's own patch loader on assets/earth/patches/xskills-ores.json and xskills-digging.json. With XSkills or its
    /// fork each of Earth's ore block files gets, once, what XSkills gives the game's file of the same name, and each of its loose grounds what XSkills
    /// gives soil, gravel and peat; without them, and on a client, nothing happens and nothing is logged.</summary>
    static void RunXSkills(string root)
    {
        // Earth's ore block files, found by their material, so a new one needs its patch too
        string blocks = Path.Combine(root, "assets", "earth", "blocktypes");
        var ores = Directory.GetFiles(blocks, "*.json", SearchOption.AllDirectories)
            .Where(f => JsonObject.FromJson(File.ReadAllText(f))["blockmaterial"].AsString() == "Ore")
            .Select(f => Path.GetRelativePath(blocks, f).Replace('\\', '/')).OrderBy(f => f, StringComparer.Ordinal).ToArray();
        Check(ores.SequenceEqual(new[] { "stone/ore-gem.json", "stone/ore-graded.json", "stone/ore-ungraded.json" }), "Earth's ore block files are the three this check knows: " + string.Join(", ", ores));
        // Earth's loose grounds, found by their material as well; hard laterite shares its file with the soft and gives nothing
        var loose = new[] { "Soil", "Gravel", "Sand" };
        var grounds = Directory.GetFiles(blocks, "*.json").Where(f => JsonObject.FromJson(File.ReadAllText(f)) is var b
                && (loose.Contains(b["blockmaterial"].AsString()) || b["blockmaterialByType"].Exists && b["blockmaterialByType"].ToString() is var by && loose.Any(m => by.Contains('"' + m + '"'))))
            .Select(f => Path.GetFileName(f)).OrderBy(f => f, StringComparer.Ordinal).ToArray();
        Check(grounds.Length == 14, "Earth's files of loose ground are the 14 this check knows: " + string.Join(", ", grounds));
        foreach (string mod in new[] { "xskills", "xskillsfork", "xskills+xskillsfork" })
        {
            var (files, log) = XSkillsPatched(root, EnumAppSide.Server, mod.Split('+'));
            Check(log.Count == 0, mod + ": the patch applies without a word in the log: " + string.Join(" | ", log));
            Check(files.Keys.OrderBy(f => f, StringComparer.Ordinal).SequenceEqual(ores.Concat(grounds).OrderBy(f => f, StringComparer.Ordinal)), mod + ": it changes every file of ore and of loose ground and no other: " + string.Join(", ", files.Keys));
            foreach (string grade in new[] { "poor", "medium", "rich", "bountiful" })
                XSkillsGives(mod, files, "stone/ore-graded.json", $"ore-{grade}-chalcopyrite-granite", "XSkillsOres", grade switch { "poor" => .5f, "medium" => .7f, "rich" => .9f, _ => 1 });
            XSkillsGives(mod, files, "stone/ore-ungraded.json", "ore-pyrite-shale", "XSkillsOres", .3f);
            foreach (string potential in new[] { "low", "medium", "high" }) XSkillsGives(mod, files, "stone/ore-gem.json", $"ore-{potential}-topaz-granite", "XSkillsGems", .7f);
            foreach (string file in grounds)
                XSkillsGives(mod, files, file, file switch { "laterite.json" => "laterite-mottled", "placer.json" => "placer-gravel-gold", _ => file[..^5] }, file == "bogpeat.json" ? "XSkillsPeat" : "XSkillsSoil", file == "bogpeat.json" ? .33f : .1f,
                    file is "placer.json" or "tephra.json" ? new[] { "UnstableFalling" } : Array.Empty<string>());
            XSkillsGives(mod, files, "laterite.json", "laterite-hard", "XSkillsSoil", 0, Array.Empty<string>());
        }
        foreach (var (side, mods) in new[] { (EnumAppSide.Server, Array.Empty<string>()), (EnumAppSide.Client, Array.Empty<string>()), (EnumAppSide.Client, new[] { "xskills", "xskillsfork" }) })
        {
            var (files, log) = XSkillsPatched(root, side, mods);
            Check(files.Count == 0 && log.Count == 0, $"{side}, mods '{string.Join(", ", mods)}': nothing is patched and nothing logged: " + string.Join(" | ", log));
        }
        Console.WriteLine("  XSkills: Earth's ores and loose grounds give its experience with the mod or its fork, and the patch is silent without them");
    }

    /// <summary>The behaviors of one block as the game resolves them: those the file had (an ore's two), then XSkills' with this experience.</summary>
    static void XSkillsGives(string mod, Dictionary<string, string> files, string file, string block, string behavior, float xp, string[] had = null)
    {
        had ??= new[] { "BreakIfFloating", "UnstableRock" };
        var token = typeof(JsonObject).GetProperty("Token");
        var resolve = typeof(RegistryObjectType).GetMethod("Resolve", BindingFlags.Public | BindingFlags.Static);
        var resolved = resolve.Invoke(null, new[] { token.GetValue(JsonObject.FromJson(files[file])["behaviors"]), block, new Vintagestory.API.Datastructures.OrderedDictionary<string, string>() });
        var list = JsonObject.FromJson(resolved.ToString()).AsArray();
        Check(list.Select(b => b["name"].AsString()).SequenceEqual(had.Append(behavior)), $"{mod}: {block} keeps its behaviors and has {behavior} once: " + string.Join(", ", list.Select(b => b["name"].AsString())));
        Check(list[^1]["properties"]["xp"].AsFloat() == xp, $"{mod}: {block} gives {xp} (it gives {list[^1]["properties"]["xp"].AsFloat()})");
    }

    /// <summary>Runs the loader with these mods on this side: the block files it changed and the warnings and errors it logged.</summary>
    static (Dictionary<string, string> Files, List<string> Log) XSkillsPatched(string root, EnumAppSide side, string[] mods)
    {
        PatchLoaderFake.Root = root;
        PatchLoaderFake.Game = null;
        PatchLoaderFake.Patches = new[] { "patches/xskills-ores.json", "patches/xskills-digging.json" };
        PatchLoaderFake.Side = side;
        PatchLoaderFake.Mods = mods.Append("earth").Select(id => (Mod)new FakeMod(id)).ToArray();
        PatchLoaderFake.Log.Clear();
        PatchLoaderFake.Opened.Clear();
        new ModJsonPatchLoader().AssetsLoaded(DispatchProxy.Create<ICoreAPI, PatchLoaderFake>());
        return (PatchLoaderFake.Opened.Where(a => a.Value.IsPatched).ToDictionary(a => a.Key["blocktypes/".Length..], a => a.Value.ToText()), PatchLoaderFake.Log.ToList());
    }
}

sealed class FakeMod : Mod
{
    public FakeMod(string id) => typeof(Mod).GetProperty(nameof(Info)).SetValue(this, new ModInfo { ModID = id });
}

/// <summary>What the patch loader asks of the game: the side, the mods, some of Earth's patches, Earth's own files and, where asked for, the game's, a log.</summary>
public class PatchLoaderFake : DispatchProxy
{
    internal static string Root;
    /// <summary>The game's assets folder, or null: then no file of the game's is there.</summary>
    internal static string Game;
    internal static string[] Patches;
    internal static EnumAppSide Side;
    internal static Mod[] Mods;
    internal static readonly List<string> Log = new();
    /// <summary>The files that were asked for, by path; the game's with "game:" before it.</summary>
    internal static readonly Dictionary<string, IAsset> Opened = new();

    /// <summary>The folders that hold the files of a domain; the game's lie in three.</summary>
    internal static string[] Folders(string domain) => domain == "earth" ? new[] { Path.Combine(Root, "assets", "earth") }
        : Game == null || domain != "game" ? Array.Empty<string>() : new[] { "game", "survival", "creative" }.Select(f => Path.Combine(Game, f)).ToArray();

    /// <summary>A file as the game's own asset (a class of the engine, not of its API), as patched if it was; null if there is none.</summary>
    internal static IAsset Open(string domain, string path)
    {
        string key = domain == "earth" ? path : domain + ":" + path;
        if (Opened.TryGetValue(key, out var known)) return known;
        string file = Folders(domain).Select(f => Path.Combine(f, path)).FirstOrDefault(File.Exists);
        return file == null ? null : Opened[key] = (IAsset)Activator.CreateInstance(HarmonyLib.AccessTools.TypeByName("Vintagestory.Common.Asset"), File.ReadAllBytes(file), new AssetLocation(domain, path), null);
    }

    protected override object Invoke(MethodInfo method, object[] args)
    {
        switch (method.Name)
        {
            case "get_Side": return Side;
            case "get_Mods": return Mods;
            case "get_Config": return new TreeAttribute();
            case "GetMany": return Patches.Select(p => Open("earth", p)).ToList();
            case "TryGet":
                return Open(((AssetLocation)args[0]).Domain, ((AssetLocation)args[0]).Path);
            case "Error": case "Warning": case "Fatal":
                Log.Add(method.Name + ": " + (args is [string text, object[] values] ? string.Format(text, values) : args[0]));
                return null;
        }
        return method.ReturnType.IsInterface ? Create(method.ReturnType, typeof(PatchLoaderFake)) : null;
    }
}
