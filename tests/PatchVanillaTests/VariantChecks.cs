using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.ServerMods.NoObf;

static partial class Checks
{
    /// <summary>EA-0443: all of Earth's patches on the installed game's files and Earth's own, by the game's own patch loader. Afterwards no list of
    /// variants of a block, item or entity holds an entry twice. The game does not drop a repeated state: it makes the block again, refuses it and logs
    /// an error, at every start. What the game's files repeat before the patches is the game's own and only counted.</summary>
    static void RunVariants(string root)
    {
        PatchLoaderFake.Root = root;
        PatchLoaderFake.Game = Path.Combine(typeof(Checks).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "VintageStoryPath").Value, "assets");
        PatchLoaderFake.Side = EnumAppSide.Server;
        PatchLoaderFake.Mods = new[] { "game", "creative", "survival", "earth" }.Select(id => (Mod)new FakeMod(id)).ToArray();

        PatchLoaderFake.Patches = Array.Empty<string>();
        var (before, _) = RepeatedVariants();
        PatchLoaderFake.Patches = Directory.GetFiles(Path.Combine(root, "assets", "earth", "patches"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(f => "patches/" + Path.GetFileName(f)).ToArray();
        var (after, lists) = RepeatedVariants();
        int patched = PatchLoaderFake.Opened.Values.Count(a => a.IsPatched);
        Check(PatchLoaderFake.Log.Count == 0, "Earth's patches apply to the game's files without a word in the log: " + string.Join(" | ", PatchLoaderFake.Log.Take(5)));
        Check(patched > 50 && lists > 1000, $"the patches changed the game's files and their variant lists were read: {patched} files, {lists} lists");
        Check(Repeated("a", new[] { "granite", "whitemarble", "basalt", "whitemarble" }).SequenceEqual(new[] { "a: whitemarble" }), "a state that is listed twice is found");
        var added = after.Except(before).ToList();
        Check(added.Count == 0, $"no variant list holds an entry twice after Earth's patches: {added.Count} do, " + string.Join(" | ", added.Take(8)));
        Console.WriteLine($"  variants: {patched} files patched, {lists} lists of states and allowed variants, none with an entry twice through Earth ({before.Count} of the game's own)");
    }

    /// <summary>Applies the patches to fresh files, then reads every type of the game and of Earth: "file, list: entry" for each entry that a list
    /// holds more than once, and how many lists there are.</summary>
    static (HashSet<string> Repeated, int Lists) RepeatedVariants()
    {
        PatchLoaderFake.Log.Clear();
        PatchLoaderFake.Opened.Clear();
        new ModJsonPatchLoader().AssetsLoaded(DispatchProxy.Create<ICoreAPI, PatchLoaderFake>());
        var found = new HashSet<string>();
        int lists = 0;
        foreach (string domain in new[] { "game", "earth" })
            foreach (string folder in PatchLoaderFake.Folders(domain))
                foreach (string kind in new[] { "blocktypes", "itemtypes", "entities" }.Where(k => Directory.Exists(Path.Combine(folder, k))))
                    foreach (string file in Directory.GetFiles(Path.Combine(folder, kind), "*.json", SearchOption.AllDirectories))
                    {
                        string path = Path.GetRelativePath(folder, file).Replace('\\', '/');
                        var type = JsonObject.FromJson(PatchLoaderFake.Open(domain, path).ToText());
                        var groups = type["variantgroups"].Exists ? type["variantgroups"].AsArray() : Array.Empty<JsonObject>();
                        for (int i = 0; i < groups.Length; i++) Add($"{domain}:{path} group {i}", States(groups[i]));
                        Add($"{domain}:{path} allowedVariants", type["allowedVariants"].AsArray<string>() ?? Array.Empty<string>());
                    }
        return (found, lists);

        void Add(string list, string[] entries)
        {
            if (entries.Length == 0) return;
            lists++;
            found.UnionWith(Repeated(list, entries));
        }
    }

    /// <summary>The states of a group: its own, and those of the property list it names.</summary>
    static string[] States(JsonObject group)
    {
        var states = group["states"].AsArray<string>() ?? Array.Empty<string>();
        if (group["loadFromProperties"].AsString() is not { } name) return states;
        var at = new AssetLocation(name);
        var asset = PatchLoaderFake.Open(at.Domain, "worldproperties/" + at.Path + ".json");
        Check(asset != null, "the property list " + name + " is there");
        return states.Concat(JsonObject.FromJson(asset.ToText())["variants"].AsArray().Select(v => v["code"].AsString())).ToArray();
    }

    static IEnumerable<string> Repeated(string list, string[] entries) => entries.GroupBy(e => e).Where(g => g.Count() > 1).Select(g => list + ": " + g.Key);
}
