using System.Reflection;
using EarthMap;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.ServerMods;

// EA-0414: all ores of a place in one question, in worlds with Earth's ore maps (ore rules 3 and 6 on regional rock). The
// game's and Earth's own deposit files are bound by OreBinder as in a world, on PickWorld's terrain and rock; at places over
// the whole world the one question must give, bit for bit, what each deposit's own generator gives the pick.
static partial class Checks
{
    sealed class OreMod : Mod { }

    /// <summary>An ore session without a server: every block the deposit files name, and the binder's own work on them.</summary>
    sealed class OreWorld
    {
        internal readonly EarthOres Ores = new();
        internal readonly OreSession Session;
        /// <summary>The mod system other mods ask.</summary>
        internal readonly EarthMapSystem Earth = new();
        internal readonly TerrainModel Model;
        internal readonly List<string> Errors = new();
        readonly List<Block> blocks = new();
        readonly Dictionary<string, Block> byCode = new();

        internal OreWorld(string root, string game, PickWorld w, int oreRules)
        {
            Model = w.Model;
            foreach (var (code, id) in w.Ids) Add(code, id);
            string survival = Path.Combine(game, "assets", "survival", "worldgen", "deposits"), own = Path.Combine(root, "assets", "earth", "worldgen", "deposits");
            var deposits = new List<DepositVariant>();
            foreach (var (folder, domain) in new[] { (own, "earth"), (survival, "game") })
                foreach (string file in Directory.GetFiles(folder, "*.json", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
                    foreach (var v in JsonUtil.FromString<DepositVariant[]>(File.ReadAllText(file)))
                    {
                        v.fromFile = domain + ":worldgen/deposits/" + Path.GetRelativePath(folder, file).Replace('\\', '/');
                        deposits.Add(v);
                    }
            foreach (var v in deposits) AddBlocksOf(v, null);
            foreach (string rock in w.Ids.Keys.Where(c => c.StartsWith("game:rock-")).Select(c => c[10..]).ToArray())
                foreach (string ore in new[] { "uranium" }) foreach (string grade in Grades) Add($"game:ore-{grade}-{ore}-{rock}");

            var log = PickFake.Make<ILogger>(("Error", a => { Errors.Add(string.Join(" | ", a.Select(o => o is object[] many ? string.Join(", ", many) : o))); return null; }));
            var accessor = PickFake.Make<IBlockAccessor>(("get_MapSizeY", _ => PickWorld.MapHeight));
            var world = PickFake.Make<IServerWorldAccessor>(("get_BlockAccessor", _ => accessor), ("get_Blocks", _ => blocks), ("get_Logger", _ => log), ("get_SeedWorldgen", _ => 12345),
                ("GetBlock", a => a[0] is int id ? blocks[id] : byCode.GetValueOrDefault(a[0].ToString())),
                ("SearchBlocks", a => blocks.Where(b => b.Code != null && WildcardUtil.Match((AssetLocation)a[0], b.Code)).ToArray()));
            var manager = PickFake.Make<IWorldManagerAPI>(("get_MapSizeY", _ => PickWorld.MapHeight), ("get_RegionSize", _ => 512));
            var assets = PickFake.Make<IAssetManager>(("GetMany", a => Directory.GetFiles(Path.Combine(root, "assets", "earth", (string)a[0])).Select(f => PickFake.Make<IAsset>(
                ("get_Location", _ => new AssetLocation("earth", (string)a[0] + Path.GetFileName(f))), ("ToText", _ => File.ReadAllText(f)))).ToList()));
            var mods = PickFake.Make<IModLoader>(("GetModSystem<EarthGeology>", _ => w.Geology), ("GetModSystem<EarthOres>", _ => Ores), ("GetModSystem<EarthRealOres>", _ => new EarthRealOres()));
            var api = PickFake.Make<ICoreServerAPI>(("get_World", _ => world), ("get_WorldManager", _ => manager), ("get_ModLoader", _ => mods), ("get_Assets", _ => assets), ("get_Logger", _ => log),
                ("get_Server", _ => PickFake.Make<IServerAPI>()));

            var p = new EarthParams { Enabled = true, RegionalGeology = true, RegionalOres = true, OreRules = oreRules, NoiseSeed = 12345 };
            var gen = new GenDeposits { Deposits = deposits.ToArray() };
            EarthOreLayers.PruneDeposits(api, gen, EarthOreLayers.EarthDeposits.Of(p, 0));
            foreach (var v in gen.Deposits) v.Init(api, new LCGRandom(34613), NormalizedSimplexNoise.FromDefaultOctaves(3, .1, .9, 1));

            var mod = new OreMod();
            typeof(Mod).GetProperty("Logger").GetSetMethod(true).Invoke(mod, new object[] { log });
            typeof(ModSystem).GetProperty("Mod").GetSetMethod(true).Invoke(Ores, new object[] { mod });
            // the rock floor's top, another in every chunk and none in some
            Ores.Wire(null, PickFake.Make<IPassState>(("RockFloorTop", a => Math.Max(0, ((int)a[0] >> 5) % 5 * 9 + ((int)a[1] >> 5) % 3 * 5 - 8))), null, new OreVanilla.Tables());
            var core = new EarthRoot { Params = p, Model = Model };
            string Config(string name) => File.ReadAllText(Path.Combine(root, "assets", "earth", "config", name));
            var catalog = new RegionalOreCatalog(Config(OreBackground.CatalogueBodies(oreRules) ? "ore-heatmaps-v2.json" : "ore-heatmaps-v1.json"));
            Session = OreBinder.Bind(Ores, api, core, gen, catalog, OreTuning.Load(null, catalog.Layers.Keys, out _), true);
            if (Session.RulesV4) Session.Deposits = EarthOreDeposits.TryCreate(api, Session, core, w.Geology, gen, log);
            Put(Ores, "current", Session);
            Put(Earth, "sapi", api);
        }

        static readonly string[] Grades = { "poor", "medium", "rich", "bountiful" };

        void Add(string code, int id = -1)
        {
            code = new AssetLocation(code).ToString();
            if (byCode.ContainsKey(code)) return;
            if (id < 0) id = Math.Max(1, blocks.Count);
            while (blocks.Count <= id) blocks.Add(new Block());
            blocks[id] = byCode[code] = new Block { BlockId = id, Code = new AssetLocation(code) };
        }

        /// <summary>The blocks a deposit and its children lie in and place, by the codes of its file.</summary>
        void AddBlocksOf(DepositVariant v, string[] hosts)
        {
            var a = v.Attributes;
            string[] Of(string block, string name, string[] values)
            {
                string code = a[block]["code"].AsString();
                if (code == null) return Array.Empty<string>();
                return (code.Contains('{') ? values.Select(x => code.Replace("{" + name + "}", x)) : new[] { code })
                    .SelectMany(c => c.Contains('*') ? (a[block]["allowedVariants"].AsArray<string>() ?? Grades).Select(g => c.Replace("*", g)) : new[] { c }).ToArray();
            }
            string key = a["inblock"]["name"].AsString("rock");
            var within = a["inblock"].Exists ? a["inblock"]["allowedVariants"].AsArray<string>() ?? (a["inblock"]["code"].AsString("").Contains("rock-*") ? byCode.Keys.Where(c => c.StartsWith("game:rock-")).Select(c => c[10..]).ToArray() : hosts) : hosts;
            if (a["inblock"].Exists) foreach (string c in Of("inblock", key, within ?? Array.Empty<string>())) Add(c);
            foreach (string block in new[] { "placeblock", "surfaceBlock" }) foreach (string c in Of(block, key, within ?? Array.Empty<string>())) Add(c);
            foreach (var child in v.ChildDeposits ?? Array.Empty<DepositVariant>()) AddBlocksOf(child, within);
        }
    }

    static bool CatalogueLays(OreSession s, string code, BlockPos pos)
    {
        int floor = s.Passes.RockFloorTop(pos.X, pos.Z, null);
        return s.Deposits.ColumnBlocks(code, pos.X, pos.Z, pos.Y, floor, s.Prospecting.EarthColumn(pos.X, pos.Z, pos.Y, floor, null)) > 0;
    }

    static void RunOreReadings(string root)
    {
        const int Places = 1500, Threads = 8;
        string game = typeof(Checks).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "VintageStoryPath").Value;
        static (long, long) Bits(double ppt, double factor) => (BitConverter.DoubleToInt64Bits(ppt), BitConverter.DoubleToInt64Bits(factor));
        foreach (int rules in new[] { 0, OreBackground.Rules6 })
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            string name = "ore maps, rules " + (rules == 0 ? 3 : rules);
            var w = new OreWorld(root, game, new PickWorld(root, RegionalGeologyCatalog.RulesVersion), rules);
            var ores = w.Session.ByCode.ToArray();
            string[] codes = ores.Select(o => o.Key).ToArray();

            // places by chance over all latitudes, sea and land, and with the deposit catalogue every third on one of its deposits
            var draw = new Random(1318);
            var known = w.Session.Deposits?.Catalog.Deposits;
            Check((known?.Count > 100) == w.Session.RulesV4, name + ": the deposit catalogue is there from rules 4 on");
            var places = new BlockPos[Places];
            for (int p = 0; p < Places; p++)
            {
                w.Model.Geometry.FromGeo(Math.Asin(draw.NextDouble() * 2 - 1) * 180 / Math.PI, draw.NextDouble() * 360 - 180, out double x, out double z);
                if (known != null && p % 3 == 0)
                {
                    var d = known[draw.Next(known.Count)];
                    w.Model.Geometry.FromGeo(d.Lat, d.Lon, out x, out z);
                    x += draw.Next(-12, 13); z += draw.Next(-12, 13);
                }
                int bx = (int)Math.Floor(x), bz = (int)Math.Floor(z);
                places[p] = new BlockPos(bx, w.Model.GetColumn(bx, bz).Top, bz, 0);
            }

            // the pick's question, one deposit after another
            var right = new (long, long)[Places][];
            int ore = 0, laid = 0;
            ulong sum = 14695981039346656037;
            for (int p = 0; p < Places; p++)
            {
                right[p] = new (long, long)[codes.Length];
                for (int k = 0; k < codes.Length; k++)
                {
                    ores[k].Value[0].Generator.GetPropickReading(places[p], 0, null, out double ppt, out double factor);
                    right[p][k] = Bits(ppt, factor);
                    if (ppt > 0) ore++;
                    if (known != null && p % 3 == 0 && CatalogueLays(w.Session, codes[k], places[p])) laid++;
                    sum = (sum ^ (ulong)right[p][k].Item1) * 1099511628211; sum = (sum ^ (ulong)right[p][k].Item2) * 1099511628211;
                }
            }
            Check(w.Errors.Count == 0, name + ": no reading failed: " + string.Join("; ", w.Errors.Take(2)));
            Check(codes.Length >= 30 && ore > Places && laid > 30 == w.Session.RulesV4, $"{name}: {codes.Length} deposits are bound, {ore} readings hold ore, {laid} of them with a deposit of the catalogue");
            Console.WriteLine($"  {name}: {codes.Length} deposits at {Places} places, {ore} readings with ore, {laid} with a deposit of the catalogue, checksum {sum:x16}");

            // all of them in one question, on one thread and on several, each in an order of its own; some threads ask one by one between
            int Wrong(int p)
            {
                double[] ppt = new double[codes.Length], factor = new double[codes.Length];
                return w.Earth.OresAt(places[p], null, codes, ppt, factor) ? Enumerable.Range(0, codes.Length).Count(k => Bits(ppt[k], factor[k]) != right[p][k]) : codes.Length;
            }
            int wrong = Enumerable.Range(0, Places).Sum(Wrong), threadWrong = 0;
            Check(wrong == 0, $"{name}: all deposits in one question read as one after another ({wrong} of {Places * codes.Length} differ)");
            var asking = Enumerable.Range(0, Threads).Select(t => new Thread(() =>
            {
                var mine = new Random(t);
                int differ = 0;
                foreach (int p in Enumerable.Range(0, Places).OrderBy(_ => mine.Next()).Take(400))
                {
                    if (t % 2 == 0) { differ += Wrong(p); continue; }
                    for (int n = 0; n < 8; n++)
                    {
                        int at = n % 2 == 0 ? p : (p + t) % Places, k = mine.Next(codes.Length);
                        ores[k].Value[0].Generator.GetPropickReading(places[at], 0, null, out double ppt, out double factor);
                        if (Bits(ppt, factor) != right[at][k]) differ++;
                    }
                }
                Interlocked.Add(ref threadWrong, differ);
            })).ToArray();
            foreach (var t in asking) t.Start();
            foreach (var t in asking) t.Join();
            Check(threadWrong == 0, $"{name}: {Threads} threads, one by one and all at once, read the same ({threadWrong} differ)");

            double[] some = new double[3], full = new double[3];
            w.Earth.OresAt(places[0], null, new[] { codes[2], "no such deposit", codes[0] }, some, full);
            Check(double.IsNaN(some[1]) && double.IsNaN(full[1]) && Bits(some[0], full[0]) == right[0][2] && Bits(some[2], full[2]) == right[0][0], name + ": a code Earth did not bind reads as no number, and leaves those beside it alone");
            Console.WriteLine($"  {name}: {watch.Elapsed.TotalSeconds:0.0} s");
            Put(w.Ores, "current", null);
            Check(!w.Earth.OresAt(places[0], null, codes, new double[codes.Length], new double[codes.Length]), name + ": without its ore maps Earth says it has no answer");
        }
    }
}
