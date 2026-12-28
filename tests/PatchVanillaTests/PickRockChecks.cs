using System.Reflection;
using System.Runtime.CompilerServices;
using EarthMap;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;
using Feature = EarthMap.PatchVanilla.Feature;

// EA-0344: the prospecting pick's rock column in a world with regional rock and no ground columns. Vanilla's own strata
// generator and the pick's own work space run here, with Earth's patches bound as in the game: the world's chunk column is
// made by GenRockStrataNew.GenChunkColumn, the pick's by ProPickWorkSpace.GetRockColumn, and they must hold the same rock.
static partial class Checks
{
    /// <summary>A stand-in for a game interface: its values by method name (a generic method's by "Name&lt;Type&gt;" first), else the type's default.</summary>
    public class PickFake : DispatchProxy
    {
        internal readonly Dictionary<string, System.Func<object[], object>> Calls = new();
        internal static T Make<T>(params (string Name, System.Func<object[], object> Call)[] calls) where T : class
        {
            var made = Create<T, PickFake>();
            foreach (var (name, call) in calls) ((PickFake)(object)made).Calls[name] = call;
            return made;
        }
        protected override object Invoke(MethodInfo method, object[] args) => method.IsGenericMethod && Calls.TryGetValue($"{method.Name}<{method.GetGenericArguments()[0].Name}>", out var call) || Calls.TryGetValue(method.Name, out call) ? call(args)
            : method.ReturnType.IsValueType && method.ReturnType != typeof(void) ? Activator.CreateInstance(method.ReturnType) : null;
    }

    /// <summary>The pick's deposit pass, which only notes the rock it starts from.</summary>
    sealed class NotingDeposits : GenDeposits
    {
        internal int[] Seen;
        internal int Height, Column;
        public override void GeneratePartial(IServerChunk[] chunks, int chunkX, int chunkZ, int chunkdX, int chunkdZ)
        {
            Seen = new int[Height];
            for (int y = 0; y < Height; y++) Seen[y] = chunks[y / 32].Data.GetBlockIdUnsafe(y % 32 * 1024 + Column);
        }
    }

    const BindingFlags Member = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static void Put(object target, string field, object value)
    {
        for (var t = target.GetType(); t != null; t = t.BaseType)
            if (t.GetField(field, Member | BindingFlags.DeclaredOnly) is { } f) { f.SetValue(target, value); return; }
        throw new MissingFieldException(target.GetType().FullName, field);
    }

    /// <summary>A small regional-rock world without a server: Earth's terrain and rock rules, vanilla's strata generator with
    /// two layers (claystone from the top, phyllite from the bottom, granite between), the pick's work space.</summary>
    sealed class PickWorld
    {
        internal const int MapHeight = 512, IceId = 1;
        internal readonly TerrainModel Model;
        internal readonly GeologySession Session;
        internal readonly EarthGeology Geology = new();
        internal readonly GenRockStrataNew Strata = new();
        internal readonly ProPickWorkSpace Pick = new();
        internal readonly NotingDeposits Deposits = new() { };
        internal readonly Dictionary<string, int> Ids = new();
        internal readonly ICoreServerAPI Api;
        readonly Dictionary<(int, int), IMapChunk> maps = new();
        readonly IMapRegion region;

        internal PickWorld(string root, int geologyRules)
        {
            // the terrain of VolcanoTests and the composition tests: 1:25, 512 high, built-in heights
            double bpd = Geo.MetresPerDegree / 25;
            Model = new TerrainModel(EarthData.LoadFromFolder(root, true),
                new EarthGeometry { RingStart = 0, RingLength = 360 * bpd, Wraps = true, Gutter = 0, EquatorZ = 92 * bpd, BlocksPerDegreeZ = bpd },
                new VerticalTerrainOptions { Budget = "110", Curve = "linear" }.Build(MapHeight, 110, .0625, 200, 20, .43), 12345);
            string Config(string asset) => File.ReadAllText(Path.Combine(root, "assets", asset.Replace(':', '/')));
            var catalog = new RegionalGeologyCatalog(Config(RegionalGeologyCatalog.GridAsset), Config(RegionalGeologyCatalog.RulesAsset(geologyRules)));
            foreach (var m in catalog.Materials) Id(m.Vanilla);
            foreach (string vanilla in new[] { "granite", "claystone", "phyllite", "bauxite" }) Id("game:rock-" + vanilla);
            var blocks = new RockBlocks();
            void Table(string name, object value) => typeof(RockBlocks).GetProperty(name).SetValue(blocks, value);
            var preserved = catalog.Preserve.ToHashSet();
            Table("Material", catalog.Materials.Select(m => Ids[m.Vanilla]).ToArray());
            var rock = new bool[Ids.Values.Max() + 1];
            var replace = new bool[rock.Length];
            foreach (var (code, id) in Ids) { rock[id] = true; replace[id] = !preserved.Contains(code.Split(':')[^1]); }
            Table("IsRock", rock); Table("ReplaceRock", replace); Table("GlacierIce", IceId);

            var provinces = new IntDataMap2D { Size = 14, TopLeftPadding = 3, BottomRightPadding = 3, Data = new int[14 * 14] };
            IntDataMap2D Thick(int blocksThick) => new() { Size = 20, TopLeftPadding = 2, BottomRightPadding = 2, Data = Enumerable.Repeat(blocksThick, 400).ToArray() };
            region = PickFake.Make<IMapRegion>(("get_GeologicProvinceMap", _ => provinces), ("get_RockStrata", _ => layers));
            layers = new[] { Thick(90), Thick(40) };
            var accessor = PickFake.Make<IBlockAccessor>(("get_MapSizeY", _ => MapHeight), ("GetMapChunk", a => a[0] is Vec2i v ? Map(v.X, v.Y) : Map((int)a[0], (int)a[1])),
                ("GetTerrainMapheightAt", a => { var p = (BlockPos)a[0]; return (int)Map(p.X / 32, p.Z / 32).WorldGenTerrainHeightMap[p.Z % 32 * 32 + p.X % 32]; }));
            var world = PickFake.Make<IServerWorldAccessor>(("get_BlockAccessor", _ => accessor));
            var manager = PickFake.Make<IWorldManagerAPI>(("get_MapSizeY", _ => MapHeight), ("GetMapChunk", a => Map((int)a[0], (int)a[1])));
            Api = PickFake.Make<ICoreServerAPI>(("get_World", _ => world), ("get_WorldManager", _ => manager));
            Session = new GeologySession(Api, new EarthParams { Enabled = true, RegionalGeology = true, GeologyRulesVersion = geologyRules, DeepOceanRules = DeepOcean.RulesVersion },
                Model, new RockWorld(catalog, Model, 12345, 24), blocks, _ => null, (_, _) => false);
            Put(Geology, "session", Session);
            Put(Geology, "passes", PickFake.Make<IPassState>());

            // vanilla's strata generator as its initWorldGen leaves it, without its noise maps (the region's are given above)
            int granite = Strata.rockBlockId = Ids["game:rock-granite"];
            RockStratum Layer(string code, EnumRockGroup group, EnumStratumGenDir dir) => new() { BlockId = Ids["game:rock-" + code], RockGroup = group, GenDir = dir };
            Put(Strata, "strata", new RockStrataConfig { Variants = new[] { Layer("claystone", EnumRockGroup.Sedimentary, EnumStratumGenDir.TopDown), Layer("phyllite", EnumRockGroup.Metamorphic, EnumStratumGenDir.BottomUp) } });
            Put(Strata, "distort2dx", new SimplexNoise(new double[] { 1 }, new double[] { .01 }, 1));
            Put(Strata, "distort2dz", new SimplexNoise(new double[] { 1 }, new double[] { .01 }, 2));
            Put(Strata, "regionChunkSize", 16); Put(Strata, "regionMapSize", 1000);
            NoiseGeoProvince.provinces = new GeologicProvinces { Variants = new[] { new GeologicProvinceVariant
                { RockStrataIndexed = Enumerable.Range(0, 4).Select(_ => new GeologicProvinceRockStrata { ScaledMaxThickness = 200 }).ToArray() } } };

            Put(Pick, "sapi", Api); Put(Pick, "rockStrataGen", Strata); Put(Pick, "depositGen", Deposits);
        }
        readonly IntDataMap2D[] layers;

        int Id(string code) => Ids.TryGetValue(code, out int id) ? id : Ids[code] = Ids.Count + 2;

        internal IMapChunk Map(int cx, int cz)
        {
            if (maps.TryGetValue((cx, cz), out var map)) return map;
            var heights = new ushort[1024];
            for (int k = 0; k < 1024; k++) heights[k] = (ushort)Model.GetColumn(cx * 32 + k % 32, cz * 32 + k / 32).Top;
            var topRock = new int[1024];
            return maps[(cx, cz)] = PickFake.Make<IMapChunk>(("get_WorldGenTerrainHeightMap", _ => heights), ("get_TopRockIdMap", _ => topRock), ("get_MapRegion", _ => region));
        }

        /// <summary>The rock of a chunk column as the world generates it: the terrain pass's rock and glacier ice, then vanilla's
        /// strata pass with Earth's on it (without the terrain pass's basalt under the deep ocean, which the pick leaves out in
        /// every Earth world). By y * 1024 + column.</summary>
        internal int[] Generate(int cx, int cz)
        {
            var map = Map(cx, cz);
            var all = new int[MapHeight * 1024];
            for (int k = 0; k < 1024; k++)
            {
                int top = map.WorldGenTerrainHeightMap[k], ice = Model.GetColumn(cx * 32 + k % 32, cz * 32 + k / 32).IceBottom;
                for (int y = 1; y <= top; y++) all[y * 1024 + k] = y >= ice ? IceId : Strata.rockBlockId;
            }
            var chunks = new IServerChunk[MapHeight / 32];
            for (int c = 0; c < chunks.Length; c++)
            {
                int at = c * 32 * 1024;
                var data = PickFake.Make<IChunkBlocks>(("GetBlockIdUnsafe", a => all[at + (int)a[0]]), ("SetBlockUnsafe", a => { all[at + (int)a[0]] = (int)a[1]; return null; }),
                    ("SetBlockBulk", a => { Array.Fill(all, (int)a[3], at + (int)a[0], (int)a[1] * (int)a[2]); return null; }));
                chunks[c] = PickFake.Make<IServerChunk>(("get_Data", _ => data), ("get_MapChunk", _ => map));
            }
            var request = PickFake.Make<IChunkColumnGenerateRequest>(("get_Chunks", _ => chunks), ("get_ChunkX", _ => cx), ("get_ChunkZ", _ => cz));
            typeof(GenRockStrataNew).GetMethod("GenChunkColumn", Member).Invoke(Strata, new object[] { request });
            return all;
        }

        /// <summary>The pick's column, and what its deposit pass started from.</summary>
        internal int[] Column(int x, int z)
        {
            Deposits.Height = Map(x / 32, z / 32).WorldGenTerrainHeightMap[z % 32 * 32 + x % 32]; Deposits.Column = z % 32 * 32 + x % 32;
            return Pick.GetRockColumn(x, z);
        }

        /// <summary>The pick's factor for an ore in <paramref name="host"/> at any height, its ore map full.</summary>
        internal double Reading(int x, int z, int host, int[] column)
        {
            var variant = (DepositVariant)RuntimeHelpers.GetUninitializedObject(typeof(DepositVariant));
            variant.Code = "test"; variant.TriesPerChunk = 1;
            var ore = new AnywhereDiscGenerator(Api, variant, new LCGRandom(1), null) { YPosRel = NatFloat.createUniform(MapHeight / 2, MapHeight / 2) };
            Put(ore, "placeBlockByInBlockId", new Dictionary<int, ResolvedDepositBlock> { [host] = new ResolvedDepositBlock() });
            Put(ore, "absAvgQuantity", 100f);
            var pos = new BlockPos(x, column.Length, z, 0);
            ore.GetPropickReading(pos, 255, (int[])column.Clone(), out _, out double factor);
            return factor;
        }
    }

    static void RunPickRock(string root)
    {
        var provinces = NoiseGeoProvince.provinces;
        var instance = EarthGeology.instance;
        // the pick's reading of vanilla's discs (the main table) and regional geology's hooks, as the game binds them
        var reading = Bind(PatchVanilla.Table(null).Where(s => s.Feature == Feature.Prospecting));
        var geology = Bind(PatchVanilla.GeologyTable());
        try
        {
            var w = new PickWorld(root, RegionalGeologyCatalog.RulesVersion);
            EarthGeology.instance = w.Geology;
            string Name(int id) => w.Ids.FirstOrDefault(e => e.Value == id).Key ?? "block " + id;
            int compared = 0, absent = 0, missed = 0, iced = 0, untouched = 0;
            // the Paris Basin, the Baltic shield, the Deccan, the Appalachians, Greenland's ice sheet, the mid Atlantic
            foreach (var (place, lat, lon) in new[] { ("Paris Basin", 48.9, 3.1), ("Finland", 62.3, 26.4), ("Deccan", 18.9, 75.6), ("Appalachians", 38.6, -79.6), ("Greenland", 72.4, -39.2), ("Atlantic", 30.2, -41.3) })
            {
                w.Model.Geometry.FromGeo(lat, lon, out double gx, out double gz);
                int cx = (int)gx >> 5, cz = (int)gz >> 5;
                var laid = w.Generate(cx, cz);
                var map = w.Map(cx, cz);
                var topRock = (int[])map.TopRockIdMap.Clone();
                for (int k = 5; k < 1024; k += 97)
                {
                    int x = cx * 32 + k % 32, z = cz * 32 + k / 32, height = map.WorldGenTerrainHeightMap[k];
                    var column = w.Column(x, z);
                    Check(column.Length == height, place + ": the pick's column ends at the ground");
                    var world = Enumerable.Range(0, height).Select(y => laid[y * 1024 + k] is var id && id == PickWorld.IceId ? 0 : id).ToArray();
                    if (world.Length > 1 && world[^1] == 0) iced++;
                    if (!w.Session.SampleAt(x, z, out _).HasRegionalBedrock) untouched++;
                    int wrong = Enumerable.Range(1, height - 1).Count(y => column[y] != world[y]);
                    Check(wrong == 0, $"{place}: the pick reads the rock the world has (EA-0344): {wrong} of {height - 1} blocks differ; the pick: "
                        + string.Join(", ", column.Skip(1).Distinct().Select(Name)) + "; the world: " + string.Join(", ", world.Skip(1).Distinct().Select(Name)));
                    // the ores the pick simulates (the hosts of silver and gold) start from the same rock
                    Check(w.Deposits.Seen.AsSpan(1).SequenceEqual(column.AsSpan(1)), place + ": the pick's deposit pass starts from Earth's rock");
                    compared++;
                    foreach (int rock in w.Ids.Values)
                    {
                        bool there = world.Contains(rock), vanilla = Name(rock) is "game:rock-granite" or "game:rock-claystone" or "game:rock-phyllite";
                        double factor = w.Reading(x, z, rock, column);
                        Check(factor > 0 == there, $"{place}: an ore in {Name(rock)} reads {factor:0.###}, its rock is {(there ? "" : "not ")}there");
                        if (vanilla && !there) absent++;
                        if (!vanilla && there) missed++;
                    }
                }
                Check(map.TopRockIdMap.SequenceEqual(topRock), place + ": a reading leaves the map chunk's top rock alone");
            }
            Check(absent > 0 && missed > 0 && iced > 0 && untouched > 0, $"the places show every case: ores vanilla's rock would invent ({absent}) and miss ({missed}), ice ({iced}), columns Earth leaves to vanilla ({untouched})");
            // a world without regional rock, and one with ground columns (its ore layers make the column), keep vanilla's simulation
            w.Model.Geometry.FromGeo(48.9, 3.1, out double px, out double pz);
            var regional = w.Column((int)px, (int)pz);
            EarthGeology.instance = null;
            var vanillas = w.Column((int)px, (int)pz);
            EarthGeology.instance = w.Geology;
            w.Session.SetGround((EarthGround)RuntimeHelpers.GetUninitializedObject(typeof(EarthGround)), 0);
            Check(w.Column((int)px, (int)pz).SequenceEqual(vanillas) && !vanillas.SequenceEqual(regional), "the pick's simulated rock stays vanilla's without regional rock and with ground columns");
            Console.WriteLine($"  the pick's rock (EA-0344): {compared} columns as the world has them; {absent} ores not invented, {missed} not missed, {iced} under ice, {untouched} vanilla's");
        }
        finally
        {
            EarthGeology.instance = instance;
            NoiseGeoProvince.provinces = provinces;
            geology.Harmony.UnpatchAll(geology.Harmony.Id);
            reading.Harmony.UnpatchAll(reading.Harmony.Id);
        }
    }
}
