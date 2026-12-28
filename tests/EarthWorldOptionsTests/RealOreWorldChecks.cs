using System.Reflection;
using System.Text.Json.Nodes;
using EarthMap;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;

/// <summary>(EA-0407) A world with real ores, made and laid by the game's own classes (RealOreWorld, RealOreGround,
/// RealOrePlacer) in stand-in chunks on the real terrain: it reads its files, and its depths count from the rock below an ice sheet.</summary>
static class RealOreWorldChecks
{
    /// <summary>The height is that of ParamsBuilderChecks.NewParams.</summary>
    const int Side = 32, Height = 384, Ice = 1, Water = 2, RockFloor = 3;

    /// <summary>A game object of which a test needs a few methods.</summary>
    public class StandIn : DispatchProxy
    {
        Dictionary<string, System.Func<object[], object>> does;
        public static T Make<T>(params (string Name, System.Func<object[], object> Does)[] methods) where T : class
        { var made = Create<T, StandIn>(); ((StandIn)(object)made).does = methods.ToDictionary(m => m.Name, m => m.Does); return made; }
        protected override object Invoke(MethodInfo method, object[] args) => does.TryGetValue(method.Name, out var act) ? act(args) : throw new NotImplementedException(method.Name);
    }

    public static void Run(string root, Action<bool, string> checks)
    {
        // the game's interfaces name types of its other libraries
        string game = typeof(RealOreWorldChecks).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "VintageStoryPath").Value;
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) => Path.Combine(game, "Lib", new AssemblyName(e.Name).Name + ".dll") is var file && File.Exists(file) ? Assembly.LoadFrom(file) : null;
        Make(root, checks);
    }

    static void Make(string root, Action<bool, string> checks)
    {
        void check(bool ok, string what) { checks(ok, what); Console.WriteLine("  " + what); }
        string config = Path.Combine(root, "assets", "earth", "config"), store = Directory.CreateTempSubdirectory("earth-real-ores-").FullName;
        IAsset Asset(string name) => StandIn.Make<IAsset>(("get_Data", _ => File.ReadAllBytes(Path.Combine(config, name))), ("ToText", _ => File.ReadAllText(Path.Combine(config, name))));
        void Store()
        {
            string file = RealOreFiles.Shipped.Levels.Name, to = EarthDataStore.PathOf(store, file);
            Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(Path.Combine(root, "earthdata", file), to);
        }
        try
        {
            var kinds = Directory.GetFiles(Path.Combine(config, "ore-types"), "*.json").Select(f => RealOreKind.Read(Path.GetFileNameWithoutExtension(f), File.ReadAllText(f))).ToArray();
            var vanilla = VanillaSpot.Read(Asset("ore-vanilla-spots.json").ToText());
            var settings = JsonNode.Parse(Asset("ore-settings.json").ToText());
            foreach (string level in new[] { "known", "likely", "possible" }) settings["chances"]["ground"][level] = 8;       // much ore, so that a few chunks tell
            var (blocks, world) = Blocks(kinds);
            int granite = blocks["game:rock-granite"].Id;

            var tab = new TreeAttribute(); tab.SetString("earthRocks", "regional"); tab.SetString("earthOreDeposits", "real");
            var data = EarthData.LoadFromFolder(root, true);
            var p = ParamsBuilderChecks.NewParams(tab, new EarthMapConfig(), data, realOreSettings: settings.ToJsonString());
            var model = p.BuildModel(data); var g = model.Geometry;
            // granite under the ice and everywhere else
            RealOreWorld World(TerrainModel of = null) => new(p.RealOreSettings, p.NoiseSeed, of ?? model, kinds, vanilla, store, Asset, world,
                (x, z, depth, top) => depth < IceOn(of ?? model, x, z) ? 0 : granite, (_, _, _) => RockFloor);

            bool refused = false; try { World(); } catch (FileNotFoundException) { refused = true; }
            Store();
            var made = World();
            check(refused && made != null, "real ores: a world starts with its levels file in the store, and does not without it");
            g.FromGeo(-13.64, -76.4, out double guanoX, out double guanoZ); string nearest = made.Plan.Fields.Nearest(guanoX, guanoZ, 1).First().Place.Name;
            check(nearest == "Chincha Islands guano", $"real ores at the Chincha Islands: the nearest known place is {nearest}");
            const double Corner = 256; g.FromGeo(72, -40, out double iceX, out double iceZ);
            int full = Enumerable.Range(0, kinds.Length).Sum(k => Enumerable.Range(0, 100).Count(n => made.Plan.Spots.MapAt(k, (Math.Floor(iceX / Corner) + n % 10) * Corner, (Math.Floor(iceZ / Corner) + n / 10) * Corner) > 0));
            check(full > 100, $"real ores in the middle of Greenland: the map is not empty ({full})");

            // the depths: the ice caps of Canada's far north and the land round them
            foreach (bool ice in new[] { true, false })
            {
                var chunks = Chunks(model, ice, 12);
                // a plan keeps the bodies it made, with the ground it made them on: each way of counting has its own
                long ore = 0, wrong = 0, other = 0; RealOrePlan plan = World().Plan, otherPlan = World().Plan;
                foreach (var (cx, cz) in chunks)
                {
                    var laid = Lay(made, model, cx, cz, granite); var right = Expected(plan, model, cx, cz, true, blocks, granite); var not = Expected(otherPlan, model, cx, cz, false, blocks, granite);
                    for (int i = 0; i < laid.Length; i++) { if (laid[i] > Water && laid[i] != granite) ore++; if (laid[i] != right[i]) wrong++; if (laid[i] != not[i]) other++; }
                }
                check(chunks.Count == 12 && ore > 1000 && wrong == 0 && (ice ? other > 1000 : other == 0),
                    $"real ores, {chunks.Count} chunks {(ice ? "under an ice cap" : "without ice")}: {ore:N0} blocks laid as deep below the rock's top as their bodies say ({wrong} not; counted from the ice's top {other:N0} would differ)");
            }
            Lakes(data, p, model, World, blocks, granite, check);
            // Earth's own settings, and all rocks by turns, in layers of 7 blocks that change every 400 blocks along the ground
            var rocks = kinds.SelectMany(k => k.Hosts).Distinct().OrderBy(r => r, StringComparer.Ordinal).Select(r => blocks["game:rock-" + r].Id).ToArray();
            string own = Asset("ore-settings.json").ToText();
            RealOreReadingChecks.Run(model, () => new RealOreWorld(own, p.NoiseSeed, model, kinds, vanilla, store, Asset, world,
                (x, z, depth, top) => rocks[(int)(StableHash.Unit(414, (int)(x / 400), depth / 7, (int)(z / 400), 1) * rocks.Length)], (_, _, _) => RockFloor), RockFloor, check);
        }
        finally { Directory.Delete(store, true); }
    }

    /// <summary>(EA-0406, EA-0407) Ore on the shore and under the grid's lakes: as deep below the bed as elsewhere below the ground, whatever the depth of the lake, and nothing in the water.</summary>
    static void Lakes(EarthData data, EarthParams p, TerrainModel model, System.Func<TerrainModel, RealOreWorld> make, Dictionary<string, Block> blocks, int granite, Action<bool, string> check)
    {
        int own = p.GridLakeRules; p.GridLakeRules = 0; var shallow = p.BuildModel(data); p.GridLakeRules = own;
        RealOreWorld now = make(model), before = make(shallow); var plan = make(model).Plan;
        var shores = Shores(model, 24);
        long shore = 0, under = 0, wet = 0, above = 0, wrong = 0, apart = 0; int lakes = 0, moved = 0;
        foreach (var (cx, cz) in shores)
        {
            var empty = Empty(model, cx, cz, granite, out var tops); var laid = Lay(now, model, cx, cz, granite); var right = Expected(plan, model, cx, cz, true, blocks, granite);
            var old = Lay(before, shallow, cx, cz, granite); Empty(shallow, cx, cz, granite, out var oldTops);
            for (int i = 0; i < Side * Side; i++)
            {
                bool lake = IsLake(model.GetColumn(cx * Side + i % Side, cz * Side + i / Side)); if (lake) { lakes++; if (tops[i] != oldTops[i]) moved++; }
                for (int y = 0; y < Height; y++)
                {
                    int at = y * Side * Side + i, block = laid[at];
                    if (block != right[at]) wrong++;
                    if (empty[at] == Water && block != Water) wet++;
                    if (block <= Water || block == granite) continue;
                    if (y > tops[i]) above++; else if (lake) under++; else shore++;
                }
                for (int depth = 0; Math.Min(tops[i], oldTops[i]) - depth > RockFloor; depth++) if (laid[(tops[i] - depth) * Side * Side + i] != old[(oldTops[i] - depth) * Side * Side + i]) apart++;
            }
        }
        check(own == 1 && shores.Count == 24 && moved > lakes / 4 && under > 1000 && shore > 1000 && wrong == 0 && wet == 0 && above == 0,
            $"real ores at {shores.Count} shores of the grid's lakes: {under:N0} blocks under {lakes:N0} columns of lake, {shore:N0} on the land beside, as deep below the bed or the ground as their bodies say ({wrong} not), {wet} in the water, {above} above the bed");
        check(apart == 0, $"with the lakes' own depths ({moved:N0} columns of bed moved) the ore moved with the bed ({apart} blocks did not)");
        var ground = new Granite(model, plan.Kinds, true); var begun = new List<RealOreBody>();
        foreach (var (cx, cz) in shores) plan.Spots.Reaching(cx, cz, ground, begun);
        int inWater = begun.Count(body => !ground.IsLand(body.X, body.Z));
        check(begun.Count > 24 && inWater == 0, $"of {begun.Count:N0} scattered bodies that reach these shores none begins in the water ({inWater})");
    }

    // (TerrainColumns.WaterLake and WaterSaltLake)
    static bool IsLake(in TerrainModel.Column c) => c.Water is 2 or 3 && !c.River;

    /// <summary>Chunks with a fifth of lake and a fifth of land or more, at lakes of every size and depth.</summary>
    static List<(int X, int Z)> Shores(TerrainModel model, int count)
    {
        var found = new List<(int X, int Z)>(); var draw = new Random(406);
        var lakes = new[] { (-1.0, 33.0, 2.5), (-6.5, 29.6, 2.5), (62.0, -114.0, 2.0), (60.9, 31.5, 1.2), (42.45, 77.2, .8), (52.5, -97.8, 1.5), (47.7, -87.5, 2.0), (53.5, 108.5, 2.0) };
        for (int n = 0; n < 40000 && found.Count < count; n++)
        {
            var (lat, lon, far) = lakes[found.Count % lakes.Length];
            model.Geometry.FromGeo(lat + (draw.NextDouble() - .5) * 2 * far, lon + (draw.NextDouble() - .5) * 3 * far, out double x, out double z);
            int cx = (int)Math.Floor(x / Side), cz = (int)Math.Floor(z / Side), lake = 0, land = 0;
            if (found.Contains((cx, cz)) || !IsLake(model.GetColumn((int)Math.Floor(x), (int)Math.Floor(z)))) continue;
            for (int i = 0; i < Side * Side; i++) { var c = model.GetColumn(cx * Side + i % Side, cz * Side + i / Side); if (IsLake(c)) lake++; else if (c.Water == 0 && !c.Gutter) land++; }
            if (lake > Side * Side / 5 && land > Side * Side / 5) found.Add((cx, cz));
        }
        return found;
    }

    static int IceOn(TerrainModel model, double x, double z) { var c = model.GetColumn((int)Math.Floor(x), (int)Math.Floor(z)); return c.IceBottom <= c.Top ? c.Top - c.IceBottom + 1 : 0; }

    /// <summary>Chunks of land on Ellesmere, Axel Heiberg and Devon Island, with at least 3 blocks of ice on a third of the columns or more, or with none.</summary>
    static List<(int X, int Z)> Chunks(TerrainModel model, bool ice, int count)
    {
        var found = new List<(int X, int Z)>(); var draw = new Random(407);
        for (int n = 0; n < 100000 && found.Count < count; n++)
        {
            model.Geometry.FromGeo(75 + draw.NextDouble() * 8, -95 + draw.NextDouble() * 20, out double x, out double z);
            int cx = (int)Math.Floor(x / Side), cz = (int)Math.Floor(z / Side), bx = (int)Math.Floor(x), bz = (int)Math.Floor(z);
            if (model.GetColumn(bx, bz).Water != 0 || ice && IceOn(model, bx, bz) < 3 || found.Contains((cx, cz))) continue;
            int iced = 0; bool land = true;
            for (int i = 0; i < Side * Side && land; i++)
            {
                bx = cx * Side + i % Side; bz = cz * Side + i / Side; var c = model.GetColumn(bx, bz); int own = IceOn(model, bx, bz);
                land = c.Water == 0 && !c.Gutter && (ice || own == 0); if (own >= 3) iced++;
            }
            if (land && (!ice || iced > Side * Side / 3)) found.Add((cx, cz));
        }
        return found;
    }

    /// <summary>Every block of a chunk's columns: granite, ice on it where the model has an ice sheet, water in lakes and rivers, air above.</summary>
    static int[] Empty(TerrainModel model, int cx, int cz, int granite, out ushort[] tops)
    {
        var all = new int[Height * Side * Side]; tops = new ushort[Side * Side];
        for (int i = 0; i < Side * Side; i++)
        {
            int x = cx * Side + i % Side, z = cz * Side + i / Side, ice = IceOn(model, x, z); var c = model.GetColumn(x, z); int top = c.Top; tops[i] = (ushort)top;
            for (int y = 0; y <= top; y++) all[y * Side * Side + i] = y > top - ice ? Ice : granite;
            for (int y = top + 1; c.Water != 0 && y <= c.WaterTop; y++) all[y * Side * Side + i] = Water;
        }
        return all;
    }

    /// <summary>The chunk as the game's placer leaves it.</summary>
    static int[] Lay(RealOreWorld world, TerrainModel model, int cx, int cz, int granite)
    {
        var all = Empty(model, cx, cz, granite, out var tops);
        var map = StandIn.Make<IMapChunk>(("get_WorldGenTerrainHeightMap", _ => tops));
        var chunks = Enumerable.Range(0, all.Length / (Side * Side * Side)).Select(n =>
        {
            int from = n * Side * Side * Side;
            var data = StandIn.Make<IChunkBlocks>(("GetBlockIdUnsafe", a => all[from + (int)a[0]]), ("SetBlockUnsafe", a => { all[from + (int)a[0]] = (int)a[1]; return null; }));
            return StandIn.Make<IServerChunk>(("get_MapChunk", _ => map), ("get_Data", _ => data));
        }).ToArray();
        world.Placer.Place(StandIn.Make<IChunkColumnGenerateRequest>(("get_Chunks", _ => chunks), ("get_ChunkX", _ => cx), ("get_ChunkZ", _ => cz)));
        return all;
    }

    /// <summary>The ground of this test, on its own: granite below the ice, depth 0 at the rock's top or at the column's.</summary>
    sealed class Granite(TerrainModel model, RealOreKind[] kinds, bool belowIce) : IRockBelow
    {
        public bool IsLand(double x, double z) => model.GetColumn((int)Math.Floor(x), (int)Math.Floor(z)) is { Water: 0, Gutter: false };
        public bool IsRight(int kind, double x, double z, int depth) => kinds[kind].Hosts.Contains("granite") && (belowIce || depth >= IceOn(model, x, z));
    }

    /// <summary>The same chunk by the page's words: each body in turn, by its depth, where there is still granite.</summary>
    static int[] Expected(RealOrePlan plan, TerrainModel model, int cx, int cz, bool belowIce, Dictionary<string, Block> blocks, int granite)
    {
        var all = Empty(model, cx, cz, granite, out var tops);
        foreach (var body in plan.Reaching(cx, cz, new Granite(model, plan.Kinds, belowIce)))
        {
            var kind = plan.Kinds[body.Kind]; if (!kind.Hosts.Contains("granite")) continue;
            var grades = kind.Grades.Length == 0 ? new[] { "" } : kind.Grades; string grade = grades[Math.Min(grades.Length - 1, (int)(body.Grade * grades.Length))];
            for (int i = 0; i < Side * Side; i++)
            {
                int x = cx * Side + i % Side, z = cz * Side + i / Side, from = tops[i] - (belowIce ? IceOn(model, x, z) : 0);
                for (int y = tops[i]; y > RockFloor; y--)
                {
                    if (from - y < body.Top || from - y > body.Bottom || all[y * Side * Side + i] != granite) continue;
                    string block = body.At(x, z, from - y) switch { RealOreBody.Part.Ore => kind.Ore, RealOreBody.Part.Rest => kind.Rest, _ => null };
                    if (block != null) all[y * Side * Side + i] = blocks[Code(block, "granite", grade)].Id;
                }
            }
        }
        return all;
    }

    static string Code(string block, string rock, string grade) => block.Replace("{rock}", rock).Replace("*", grade);

    /// <summary>A game with every rock and every ore block the kinds name.</summary>
    static (Dictionary<string, Block> ByCode, IWorldAccessor World) Blocks(RealOreKind[] kinds)
    {
        var all = new List<Block> { new() { Code = new AssetLocation("game:air") }, new() { Code = new AssetLocation("game:glacierice") }, new() { Code = new AssetLocation("game:water-still-7") } }; var codes = new Dictionary<string, Block>();
        void Add(string code) { if (codes.ContainsKey(code)) return; var block = new Block { BlockId = all.Count, Code = new AssetLocation(code) }; all.Add(block); codes[code] = block; }
        foreach (string rock in kinds.SelectMany(k => k.Hosts).Distinct()) Add("game:rock-" + rock);
        foreach (var k in kinds) foreach (string rock in k.Hosts) foreach (string grade in k.Grades.Length == 0 ? new[] { "" } : k.Grades) { Add(Code(k.Ore, rock, grade)); if (k.Rest != null) Add(Code(k.Rest, rock, grade)); }
        var byLocation = codes.Values.ToDictionary(b => b.Code.ToString());
        return (codes, StandIn.Make<IWorldAccessor>(("get_Blocks", _ => all), ("GetBlock", a => byLocation.GetValueOrDefault(((AssetLocation)a[0]).ToString()))));
    }
}
