using System.Reflection;
using EarthMap;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.ServerMods.NoObf;

static partial class Checks
{
    /// <summary>HY-0075: the game's rod finds a fish only where the block at the float is one the fish may spawn in, and the game compares that block's
    /// code letter by letter unless the list's entry ends in *. So the game's own question is asked here, with the list as fish-rivers.json leaves it,
    /// for every water block that can lie at the top of Earth's rivers.</summary>
    static void RunRiverFishing(string root)
    {
        PatchLoaderFake.Root = root;
        PatchLoaderFake.Game = Path.Combine(typeof(Checks).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "VintageStoryPath").Value, "assets");
        PatchLoaderFake.Side = EnumAppSide.Server;
        PatchLoaderFake.Mods = new[] { "game", "creative", "survival", "earth" }.Select(id => (Mod)new FakeMod(id)).ToArray();
        PatchLoaderFake.Patches = new[] { "patches/fish-rivers.json", "patches/fishing-line.json" };
        PatchLoaderFake.Log.Clear();
        PatchLoaderFake.Opened.Clear();
        new ModJsonPatchLoader().AssetsLoaded(DispatchProxy.Create<ICoreAPI, PatchLoaderFake>());
        Check(PatchLoaderFake.Log.Count == 0, "fish-rivers.json and fishing-line.json apply to the game's fish and float: " + string.Join(" | ", PatchLoaderFake.Log));

        var fish = JsonObject.FromJson(PatchLoaderFake.Open("game", "entities/animal/fish/freshwater-adult.json").ToText())["server"]["spawnconditions"];
        var server = DispatchProxy.Create<IServerWorldAccessor, WaterBlocksFake>();
        foreach (string when in new[] { "worldgen", "runtime" })
        {
            var codes = fish[when]["insideBlockCodes"].AsArray<string>();
            var conditions = new BaseSpawnConditions { InsideBlockCodes = codes.Select(c => new AssetLocation(c)).ToArray() };
            conditions.Initialise(new LCGRandom(1), server, "fish-freshwater-test", new Dictionary<AssetLocation, Block[]>());
            bool Lives(string water) => conditions.CanSpawnInside(WaterBlocksFake.Blocks.Single(b => b.Code.Path == water));

            Check(Lives("water-still-7"), when + ": the game's own still water has freshwater fish");
            foreach (string dir in WaterBlocksFake.FlowDirs)
                Check(Lives($"water-{dir}-7") && Lives($"rapidwater-{dir}-7"), $"{when}: HY-0075: freshwater fish in river water and rapids flowing {dir}");
            Check(Lives("rapidwater-still-7"), when + ": HY-0075: freshwater fish in the pools of rapids");
            Check(!Lives("water-d-7") && !Lives("rapidwater-d-7") && !Lives("water-n-1") && !Lives("water-n-6") && !Lives("saltwater-still-7"), when + ": none in falls, in thin water or in the sea");
        }

        var behaviors = JsonObject.FromJson(PatchLoaderFake.Open("game", "entities/nonliving/bobber.json").ToText())["server"]["behaviors"].AsArray().Select(b => b["code"].AsString()).ToArray();
        Check(behaviors.SequenceEqual(new[] { "passivephysics", LineHoldsFloat.Name }), "HY-0075: the game's float has Earth's rule beside its own physics: " + string.Join(", ", behaviors));
        foreach (var (water, push) in new[] { ("a calm river", .0017), ("rapids", .0045) })
        {
            var (free, held) = (Drift(push, false), Drift(push, true));
            Check(free > 40 && held > LineHoldsFloat.Slack && held < 1.5, $"HY-0075: in {water} a free float drifts {free:0} blocks in a minute, one on the line stays within {held:0.00}");
        }
        double x = 0, z = 0;
        LineHoldsFloat.Hold(.5, .5, ref x, ref z);
        Check(x == 0 && z == 0, "HY-0075: near where it fell the float is left alone");
        BaitLists();
    }

    /// <summary>HY-0075: another mod's fish without baitTags made the game's choice of a fish fail on every tick, in all water.</summary>
    static void BaitLists()
    {
        EntityProperties Animal(string code, string attributes, SpawnConditions spawn) => new()
        {
            Code = new AssetLocation("test", code),
            Attributes = attributes == null ? null : JsonObject.FromJson(attributes),
            Server = new EntityServerProperties(Array.Empty<JsonObject>(), null) { SpawnConditions = spawn },
        };
        SpawnConditions Mapped() => new() { Runtime = new RuntimeSpawnConditions { MapCode = "fish1" } };
        var types = new[]
        {
            Animal("untagged", "{ \"note\": 1 }", Mapped()), Animal("bare", null, Mapped()), Animal("word", "{ \"baitTags\": \"bait-worm\" }", new SpawnConditions { Climate = new ClimateSpawnCondition { MapCode = "fish2" } }),
            Animal("tagged", "{ \"baitTags\": [\"bait-worm\"] }", Mapped()), Animal("wolf", "{}", new SpawnConditions { Runtime = new RuntimeSpawnConditions() }), Animal("trader", "{}", null),
        };
        var tagged = types[3].Attributes;
        var completed = FishBaitLists.Complete(types).Select(c => c.Path).ToArray();
        Check(completed.SequenceEqual(new[] { "untagged", "bare", "word" }), "HY-0075: the animals the game asks for baits and that name none get a list: " + string.Join(", ", completed));
        Check(types.Take(3).All(t => t.Attributes["baitTags"].AsArray<string>() is { Length: 0 }) && types[0].Attributes["note"].AsInt() == 1, "HY-0075: the list is empty, and what else the animal says stays");
        Check(types[3].Attributes == tagged && !types[4].Attributes["baitTags"].Exists && !types[5].Attributes["baitTags"].Exists, "HY-0075: fish with baits and animals the game does not ask stay as they are");
        Check(FishBaitLists.Complete(types).Count == 0, "HY-0075: a second time there is nothing to do");
    }

    /// <summary>How far a float gets in a minute of a current along both axes, by EntityBehaviorPassivePhysics' numbers for water (drag, then the push, then
    /// the motion of two 60ths of a second), with Earth's rule before every second step.</summary>
    static double Drift(double push, bool held)
    {
        double x = 0, z = 0, mx = 0, mz = 0, most = 0, drag = Math.Pow(GlobalConstants.WaterDrag, 1.1);
        for (int step = 0; step < 1800; step++)
        {
            if (held && step % 2 == 0) LineHoldsFloat.Hold(x, z, ref mx, ref mz);
            (mx, mz) = (mx * drag + push * .6, mz * drag - push * .8);
            (x, z) = (x + 2 * mx, z + 2 * mz);
            most = Math.Max(most, Math.Sqrt(x * x + z * z));
        }
        return most;
    }
}

/// <summary>The game's water blocks by code, found as the server finds them.</summary>
public class WaterBlocksFake : DispatchProxy
{
    /// <summary>The ways river water flows (WorldGenBlocks.FlowDirs).</summary>
    internal static readonly string[] FlowDirs = { "n", "ne", "e", "se", "s", "sw", "w", "nw" };

    internal static readonly Block[] Blocks = (from kind in new[] { "water", "rapidwater", "saltwater" }
                                               from flow in FlowDirs.Concat(new[] { "d", "still" })
                                               from height in Enumerable.Range(1, 7)
                                               select new Block { Code = new AssetLocation($"{kind}-{flow}-{height}") }).ToArray();

    protected override object Invoke(MethodInfo method, object[] args) => method.Name == "SearchBlocks" ? Blocks.Where(b => WildcardUtil.Match((AssetLocation)args[0], b.Code)).ToArray() : null;
}

// from XSkillsChecks.cs of 2.3.0, which this line does not have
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
