using System.Reflection;
using System.Runtime.CompilerServices;
using EarthMap;
using EarthMap.Core;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;
using Feature = EarthMap.PatchVanilla.Feature;

static partial class Checks
{
    /// <summary>EA-0346: the game's own spawn tests, with Earth's guards bound, on the real ranges and climate: the limits of the
    /// animals Earth decides about are open while it is active, its range, climate, habitat and territories stand in for them at
    /// world generation and for later spawning, and everything comes back after.</summary>
    static void AnimalLimitsChecks()
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../..")), config = Path.Combine(root, "assets/earth/config");
        var data = EarthData.LoadFromFolder(root, true);
        var geo = new EarthGeometry { RingStart = 51200, RingLength = 409600, Wraps = true, EquatorZ = 102400, BlocksPerDegreeZ = 204800.0 / 180, SeamLon0 = -169 };
        var model = new TerrainModel(data, geo, new VerticalTerrainOptions().Build(512, 110, .0625, 200, 20, .43), 12345) { LocalAlpineEcology = true, ClimateRules = 3 };
        var ranges = new VanillaFaunaRanges(File.ReadAllText(Path.Combine(config, "fauna-vanilla.json")), BotanicalRegions.Shared(File.ReadAllText(Path.Combine(config, "treeregions.json"))));
        var rules = (WorldGenRules)RuntimeHelpers.GetUninitializedObject(typeof(WorldGenRules));
        typeof(WorldGenRules).GetField("<FaunaRanges>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(rules, ranges);

        // the game's limits as in its own files: no moose above -4 °C, wolves only in dense forest, horses on low warm steppe
        // (fewer wolves than the game's: the moose alone must feed them)
        var moose = Animal("deer-moose-adult-male", "neutral", .003f, l => (l.MaxTemp, l.MinForest, l.MaxY) = (-4, .25f, 1.3f));
        var cow = Animal("deer-moose-adult-female", "neutral", 0, l => (l.MaxTemp, l.MinForest, l.MaxY) = (-4, .25f, 1.3f));
        var wolf = Animal("wolf-eurasian-adult-male", "hostile", .002f, l => (l.MinTemp, l.MaxTemp, l.MinForest) = (-25, 15, .5f));
        var horse = Animal("horse-light-adult-male", "neutral", .008f, l => (l.MinTemp, l.MaxForest, l.MinY) = (5, .4f, 1));
        var chicken = Animal("chicken-rooster", "neutral", .05f, l => l.MinTemp = 11);
        var other = Animal("strangemod:wolf-eurasian-adult-male", "hostile", .07f, l => l.MinForest = .5f);
        moose.Server.SpawnConditions.Runtime.ClimateValueMode = EnumGetClimateMode.NowValues;   // not in the game: a seasonal limit stays
        var entities = new List<EntityProperties> { moose, cow, wolf, horse, chicken, other };

        int forest = 255, seedRegion = 512;
        IntDataMap2D Map(System.Func<int> value) { var d = new int[18 * 18]; Array.Fill(d, value()); return new IntDataMap2D { Data = d, Size = 18, TopLeftPadding = 1, BottomRightPadding = 1 }; }
        var region = FakeGame.Make<IMapRegion>(m => m == "get_ForestMap" ? Map(() => forest) : m == "get_ShrubMap" ? Map(() => 0) : null);
        var mapChunk = FakeGame.Make<IMapChunk>(m => m == "get_MapRegion" ? region : null);
        var chunk = FakeGame.Make<IWorldChunk>(_ => null);
        var ground = new Block { Code = new AssetLocation("air"), SideSolid = new SmallBoolArray(SmallBoolArray.OnAllSides), AllCreaturesAllowed = true };
        object Land(string m) => m switch { "GetMapChunkAtBlockPos" => mapChunk, "GetChunkAtBlockPos" => chunk, "GetBlock" => ground, "IsValidPos" => true, "GetLightLevel" => light, "get_MapSizeY" => 512, _ => null };
        var accessor = FakeGame.Make<IWorldGenBlockAccessor>(Land);
        var world = FakeGame.Make<IServerWorldAccessor>(m => m switch { "get_EntityTypes" => entities, "get_BlockAccessor" => accessor, "get_Blocks" => new List<Block> { new Block { CollisionBoxes = null } }, "SearchBlocks" => new[] { ground }, _ => null });
        var manager = FakeGame.Make<IWorldManagerAPI>(m => m == "get_RegionSize" ? seedRegion : m == "get_MapSizeY" ? 512 : null);
        var api = FakeGame.Make<ICoreServerAPI>(m => m == "get_World" ? world : m == "get_WorldManager" ? manager : null);
        var context = new WorldGenerationContext(api, model, new EarthParams { VanillaFaunaRanges = VanillaFaunaRanges.Version, NoiseSeed = 12345, CreationOptionsVersion = 1, RegionalFauna = true }, rules, null, null, null);

        var creatures = new GenCreatures();
        Field(typeof(GenCreatures), "api").SetValue(creatures, api);
        Field(typeof(GenCreatures), "wgenBlockAccessor").SetValue(creatures, accessor);
        foreach (var e in entities) foreach (var c in new BaseSpawnConditions[] { e.Server.SpawnConditions.Worldgen, e.Server.SpawnConditions.Runtime }) c.Initialise(null, world, "test", new Dictionary<AssetLocation, Block[]>());
        var atPosition = AccessTools.Method(typeof(GenCreatures), "CanSpawnAtPosition");
        var atConditions = AccessTools.Method(typeof(GenCreatures), "CanSpawnAtConditions");
        var offthread = AccessTools.Method(AccessTools.TypeByName("Vintagestory.Server.ServerSystemEntitySpawner"), "CanSpawnAt_offthread");
        var spawner = RuntimeHelpers.GetUninitializedObject(offthread.DeclaringType);

        // the game's two tests at world generation, as TrySpawnGroupAt asks them (its climate here: 6 °C, rain .55, the map's forest)
        bool Placed(EntityProperties type, BlockPos pos, double temp = 6)
        {
            var sc = type.Server.SpawnConditions.Worldgen;
            return (bool)atPosition.Invoke(creatures, new object[] { accessor, type, pos, sc })
                && (bool)atConditions.Invoke(creatures, new object[] { accessor, type, pos, pos.ToVec3d().Add(.5, .005, .5), sc, .55f, (float)temp, forest / 255f, 0f });
        }
        // the runtime spawner: refused before the game's own code runs, or let through to it (which fails here for want of a
        // server), and then the game's own test of the conditions
        bool Spawned(EntityProperties type, BlockPos pos)
        {
            var sc = type.Server.SpawnConditions.Runtime;
            try { offthread.Invoke(spawner, new object[] { type, pos, sc, null }); return false; }
            catch (TargetInvocationException e) when (e.InnerException is NullReferenceException inner && !inner.StackTrace.Contains("EarthMap.")) { }
            var climate = new ClimateCondition { WorldGenTemperature = 6, Rainfall = .55f, ForestDensity = forest / 255f };
            return sc.MatchesClimate(climate) && sc.MatchesForestation(climate) && sc.MinY <= 1.5 && sc.MaxY >= 1.5;
        }
        BlockPos Ground(double lat, double lon, int east = 0, double metres = double.NaN)
        {
            geo.FromGeo(lat, lon, out double x, out double z);
            return new BlockPos((int)x + east, (int)model.Vertical.Y(double.IsNaN(metres) ? Math.Max(0, data.ElevBilinear(lat, lon)) : metres) + 1, (int)z, 0);
        }

        var harmony = new Harmony("earth.animallimitstest");
        var bound = new PatchVanilla(harmony, "test", Game, _ => { }, _ => { });
        bound.Apply(PatchVanilla.Table(NewHandlers()).Where(s => s.Feature is Feature.WorldgenSpawnRanges or Feature.RuntimeSpawnRanges or Feature.WorldgenHerds));
        try
        {
            WorldGenerationContext.Publish(context);
            var latvia = Ground(56.9, 25.5);
            Check(!Placed(moose, latvia), "before: the game's own limits keep the moose out of Latvia");
            forest = 0;
            Check(!Spawned(wolf, Ground(49.5, 68)), "and the wolf off the steppe");
            forest = 255;
            string log = AnimalLimits.Lift(context, true, true, herds: true);
            Check(log?.StartsWith("3 kinds") == true && AnimalLimits.Territories.Covers("deer-moose-adult-female") && !AnimalLimits.Territories.Covers("chicken-rooster"), "moose, wolf and horse are Earth's to place, the chicken is not: " + log);
            Check(AnimalLimits.Territories.Kinds.Single(k => k.Key == "wolf-eurasian").Predator && !AnimalLimits.Territories.Kinds.Single(k => k.Key == "deer-moose").Predator, "the game's hostile group are the predators");

            // where each lives: some territory near by, the same one for world generation and later spawning
            bool Both(EntityProperties type, double lat, double lon, double metres = double.NaN)
            {
                int placed = 0;
                for (int i = 0; i < 12; i++)
                {
                    var pos = Ground(lat, lon, i * AnimalTerritories.TerritoryBlocks / 2, metres);
                    bool now = Placed(type, pos);
                    if (now) placed++;
                    if (type != moose) Check(now == Spawned(type, pos), type.Code + ": one answer for world generation and later spawning at " + pos);
                }
                return placed > 0;
            }
            Check(Both(moose, 56.9, 25.5) && Both(wolf, 56.9, 25.5) && !Both(horse, 56.9, 25.5), "Latvia's forest: moose and wolf, no horse");
            var home = Enumerable.Range(0, 12).Select(i => Ground(56.9, 25.5, i * AnimalTerritories.TerritoryBlocks / 2)).First(p => Placed(moose, p));
            Check(Placed(cow, home), "the cow lives where the bull does");
            forest = 0;
            Check(!Both(moose, 56.9, 25.5) && Both(wolf, 49.5, 68) && Both(horse, 49.5, 68) && !Both(moose, 49.5, 68), "the Kazakh steppe: wolf and horse, no moose");
            Check(!Both(wolf, -2.5, 34.9) && !Both(horse, -2.5, 34.9), "the Serengeti: outside their ranges");
            Check(Both(wolf, 43, 76, 800) && Both(horse, 43, 76, 800) && !Both(wolf, 43, 76, 5900) && !Both(horse, 43, 76, 4900), "the Tien Shan: wolf and horse in the valleys, not on the summits: the ground's own climate decides");
            model.LocalAlpineEcology = false;
            Check(Both(horse, 43, 76, 800) && !Both(horse, 43, 76, 4900), "also in a world without altitude limits, by the yearly mean alone");
            model.LocalAlpineEcology = true;
            forest = 255;
            light = 4;
            bool dark = Placed(moose, home);
            light = 20;
            Check(!dark && Placed(moose, home), "the game's light limits still count");
            // the same closed forest on the region's map, but a steppe stands there: not worked out yet in this session at first
            forest = 0;
            var steppe = Enumerable.Range(0, 12).Select(i => Ground(49.5, 68, i * AnimalTerritories.TerritoryBlocks / 2)).First(p => Placed(horse, p));
            forest = 255;
            var field = (OpenLandField)RuntimeHelpers.GetUninitializedObject(typeof(OpenLandField));
            Field(typeof(OpenLandField), "Spacing").SetValue(field, 4);
            Field(typeof(OpenLandField), "classes").SetValue(field, new TileCache<byte[]>(_ => Enumerable.Repeat(OpenLandRules.Steppe, OpenLandField.TileSamples * OpenLandField.TileSamples).ToArray(), 64));
            (model.ForestRules, model.OpenLand) = (OpenLandRules.RulesVersion, field);
            Check(!Spawned(horse, steppe) && SpinWait.SpinUntil(() => Spawned(horse, steppe), 10000), "later spawning waits for open land that isn't worked out yet, without working it out itself");
            Check(Placed(horse, steppe) && !Placed(moose, home), "the trees that stand count, not the region map's closed forest");
            (model.ForestRules, model.OpenLand) = (0, null);
            var kept = moose.Server.SpawnConditions.Runtime;
            Check(kept.MaxTemp == -4 && kept.MinForest == 0 && kept.MaxY == 2, "a limit on the weather of the day stays the game's");
            Check(chicken.Server.SpawnConditions.Worldgen.MinTemp == 11 && other.Server.SpawnConditions.Worldgen.MinForest == .5f, "chickens and another mod's wolf keep their limits");

            Herds();

            AnimalLimits.Restore(new WorldGenerationContext(api, model, context.Params, rules, null, null, null));
            Check(AnimalLimits.Territories != null && moose.Server.SpawnConditions.Worldgen.MaxTemp > 100, "a world that closes late leaves this one's limits open");
            AnimalLimits.Restore(context);
            Own("after Earth goes inactive");
            Check(AnimalLimits.Territories == null && !Placed(moose, latvia), "and the game decides again");
            AnimalLimits.Lift(context, true, false);
            Check(wolf.Server.SpawnConditions.Runtime.MinForest == .5f && wolf.Server.SpawnConditions.Worldgen.MinForest == 0, "a side without its guard keeps the game's limits");
            AnimalLimits.Restore(context);
            Own("after one side alone");
            foreach (var p in new[] { new EarthParams { VanillaFaunaRanges = 0 }, new EarthParams { VanillaFaunaRanges = 3, CreationOptionsVersion = 1, RegionalFauna = false } })
                Check(AnimalLimits.Lift(new WorldGenerationContext(api, model, p, rules, null, null, null), true, true) == null, "a world without ranges keeps the game's limits");
            Own("in a world without ranges");
            Guests();
            Fish();
        }
        finally { AnimalLimits.Restore(context); WorldGenerationContext.Publish(null); harmony.UnpatchAll(harmony.Id); light = 20; }
        AbundanceChecks();
        SaltLakeChecks();

        // EA-0385: the game tries four times as many herds of moose and horses, and Earth lets most go before they are drawn
        void Herds()
        {
            float Tries(EntityProperties type) => type.Server.SpawnConditions.Worldgen.TriesPerChunk.avg;
            Check(Math.Abs(Tries(moose) - .003 * AnimalTerritories.MostHerds) < 1e-6 && Math.Abs(Tries(horse) - .008 * .4 * AnimalTerritories.MostHerds) < 1e-6 && Tries(cow) == 0 && Math.Abs(Tries(wolf) - .002 * .6) < 1e-6 && Tries(chicken) == .05f && Tries(other) == .07f,
                "more herds of the animals that are not predators, and of no others; of horses two in five and of wolves three, as each alone outnumbers this game's temperate land, which has them in that part of it");
            var group = AccessTools.Method(typeof(GenCreatures), "TrySpawnGroupAt");
            // let through it reaches the game's own code, which fails here for want of its random numbers
            bool Comes(EntityProperties type, BlockPos pos)
            {
                try { group.Invoke(creatures, new object[] { region, pos, pos.ToVec3d(), type, new[] { type } }); return false; }
                catch (TargetInvocationException e) when (!e.InnerException.StackTrace.Contains("EarthMap.SpawnRangeGuards.HerdComes")) { return true; }
            }
            double Share(EntityProperties type, double lat, double lon) => Enumerable.Range(0, 400).Count(i => Comes(type, Ground(lat, lon, i))) / 400.0;
            // a chunk of this game's temperate land has .0064 animals (the horses, in two fifths of it); the moose settles 1 / share of Latvia with .006
            double few = Share(moose, 56.9, 25.5), moosePlaced = .006 / AnimalLimits.Territories.Kinds.Single(k => k.Key == "deer-moose").Share;
            double asked = AnimalTerritories.FullLand * .0064 / moosePlaced / AnimalTerritories.MostHerds;
            Check(asked is > .3 and < .9 && Math.Abs(few - asked) < .08, $"the moose alone doesn't fill Latvia's forest: more herds of it come ({few:0.00} of those tried; asked: {asked:0.00})");
            Check(Share(moose, -2.5, 34.9) == 0 && Share(wolf, 56.9, 25.5) == 1 && Share(chicken, 56.9, 25.5) == 1, "none outside their range; predators and animals without territories as the game means them");
            AnimalLimits.Lift(context, true, true);
            Check(Tries(moose) == .003f, "without the guard on the herds the game's number stays");
            AnimalLimits.Lift(context, true, true, herds: true);

            // a pack of its own: fewer tries, larger herds, as many animals; on each side whose guard is bound
            var hyena = Animal("hyena-spotted-adult-male", "hostile", .3f, _ => { });
            var (placed, later) = (hyena.Server.SpawnConditions.Worldgen, hyena.Server.SpawnConditions.Runtime);
            (later.Chance, later.HerdSize) = (.0008, NatFloat.createUniform(2, 0));
            HerdNumbers.Restore();
            var only = new AnimalTerritories(ranges, 1, new[] { new AnimalTerritories.Kind("hyena-spotted", true, 1) });
            HerdNumbers.Set(new[] { ("hyena-spotted", hyena.Server.SpawnConditions) }, only, ranges, true, true, true);
            Check(placed.HerdSize is { avg: 6, var: 2 } && later.HerdSize is { avg: 6, var: 2 } && Math.Abs(placed.TriesPerChunk.avg * 6 - .3 * 2) < .01 && Math.Abs(later.Chance * 6 - .0008 * 2) < 1e-5, $"hyenas in packs of four to eight, as many as before ({placed.TriesPerChunk.avg:0.000}, {later.Chance:0.00000})");
            HerdNumbers.Restore();
            Check(placed.HerdSize.avg == 2 && later.HerdSize.avg == 2 && placed.TriesPerChunk.avg == .3f && later.Chance == .0008, "and the game's own after");
            HerdNumbers.Set(new[] { ("hyena-spotted", hyena.Server.SpawnConditions) }, only, ranges, true, false, true);
            Check(placed.HerdSize.avg == 6 && later.HerdSize.avg == 2, "a side without its guard keeps the game's packs");
            HerdNumbers.Restore();
            AnimalLimits.Lift(context, true, true, herds: true);
        }

        // EA-0350: a river fish lives in its basins whatever the water's warmth, and keeps the game's depth
        void Fish()
        {
            typeof(WorldGenRules).GetField("<RiverFish>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(rules, new RiverFish(File.ReadAllText(Path.Combine(config, RiverFish.Asset))));
            var gar = Animal("fish-freshwater-gar-alligator-adult", "passive", .05f, l => (l.MinTemp, l.MaxTemp, l.MinY, l.MaxY) = (27, 40, .8f, 1));
            var sea = Animal("fish-saltwater-cod-adult", "passive", .05f, l => l.MaxTemp = 10);
            var added = new[] { gar, sea };
            entities.AddRange(added);
            var sides = added.SelectMany(t => new BaseSpawnConditions[] { t.Server.SpawnConditions.Worldgen, t.Server.SpawnConditions.Runtime }).ToArray();
            foreach (var c in sides) c.Initialise(null, world, "test", new Dictionary<AssetLocation, Block[]>());
            bool Own() => sides.Take(2).All(c => c is { MinTemp: 27, MaxTemp: 40, MinY: .8f, MaxY: 1 }) && sides.Skip(2).All(c => c.MaxTemp == 10);
            var (memphis, niger) = (Ground(35, -90), Ground(15, -4));
            Check(!Placed(gar, memphis, 16), "before: the game's own limits keep the alligator gar out of the Mississippi");
            string line = AnimalLimits.Lift(context, true, true);
            Check(line?.Contains("1 kinds of freshwater fish") == true && sides.Take(2).All(c => c is { MinTemp: < -100, MaxTemp: > 100, MinY: .8f, MaxY: 1 }) && sides.Skip(2).All(c => c.MaxTemp == 10), "its temperatures are open, its depth and the sea fish are the game's: " + line);
            gar.Server.SpawnConditions.Worldgen.MinY = 0; gar.Server.SpawnConditions.Worldgen.MaxY = 2;      // as WaterSpawnDepth does
            Check(Placed(gar, memphis, 16) && !Placed(gar, niger, 28), "Earth's basins stand in for them: the gar in the Mississippi, none in the Niger");
            gar.Server.SpawnConditions.Runtime.MinY = 0; gar.Server.SpawnConditions.Runtime.MaxY = 2;
            Check(Spawned(gar, memphis) && !Spawned(gar, niger), "for later spawning too");
            foreach (var c in sides.Take(2)) (c.MinY, c.MaxY) = (.8f, 1);
            AnimalLimits.Restore(context);
            Check(Own(), "and the game's own come back after");
            AnimalLimits.Lift(context, true, false);
            Check(sides[1].MinTemp == 27 && sides[0].MinTemp < -100, "a side without its guard keeps the game's temperatures");
            AnimalLimits.Restore(context);
            Check(AnimalLimits.Lift(new WorldGenerationContext(api, model, new EarthParams { VanillaFaunaRanges = 3, CreationOptionsVersion = 1, RegionalFauna = false }, rules, null, null, null), true, true) == null && Own(), "a world without ranges keeps the game's fish");
            foreach (var t in added) entities.Remove(t);
        }

        // decision 0124: with the species' ranges a pack's land animals take part of the same land, and their limits come back after
        void Guests()
        {
            var living = SpeciesRanges.Shared(File.ReadAllBytes(Path.Combine(config, "ranges.bin")));
            string regions = File.ReadAllText(Path.Combine(config, "treeregions.json"));
            typeof(WorldGenRules).GetField("<Living>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(rules, living);
            typeof(WorldGenRules).GetField("<FaunaRanges>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(rules,
                new VanillaFaunaRanges(File.ReadAllText(Path.Combine(config, "fauna-vanilla.json")), BotanicalRegions.Shared(regions), living: living));
            string packRules = File.ReadAllText(Path.Combine(config, "fauna-species.json"));
            var catalog = new RegionalFaunaCatalog(packRules, regions, RegionalFaunaCatalog.ProviderIds(packRules), RegionalFaunaCatalog.Profile1318, living);
            var rule = catalog.Rules.First(r => r.Taxon == "Lynx lynx");
            var lynx = Animal(rule.Provider + ":" + rule.Tokens[0] + "-male", "neutral", .003f, l => (l.MaxTemp, l.MinForest) = (2, .4f));
            // two of one genus, told apart by their second name only
            var dogs = catalog.Rules.Where(r => r.Taxon is "Canis aureus" or "Canis latrans").ToDictionary(r => r, r => Animal(r.Provider + ":" + string.Join("-", r.Tokens) + "-male", "neutral", .003f, _ => { }));
            var pack = dogs.Values.Append(lynx).ToArray();
            foreach (var type in pack) entities.Add(type);
            foreach (var c in pack.SelectMany(t => new BaseSpawnConditions[] { t.Server.SpawnConditions.Worldgen, t.Server.SpawnConditions.Runtime })) c.Initialise(null, world, "test", new Dictionary<AssetLocation, Block[]>());

            object Make(string nested, params (string Field, object Value)[] fields)
            {
                var made = RuntimeHelpers.GetUninitializedObject(typeof(EarthFaunaSystem).GetNestedType(nested, BindingFlags.NonPublic));
                foreach (var (field, value) in fields) Field(made.GetType(), field).SetValue(made, value);
                return made;
            }
            var mapping = Make("Mapping", ("Code", lynx.Code.ToString()), ("Rule", rule));
            var byCode = (System.Collections.IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(AssetLocation), mapping.GetType()));
            byCode.Add(lynx.Code, mapping);
            foreach (var (dog, type) in dogs) byCode.Add(type.Code, Make("Mapping", ("Code", type.Code.ToString()), ("Rule", dog)));
            var fauna = new EarthFaunaSystem();
            Field(typeof(EarthFaunaSystem), "api").SetValue(fauna, api);
            Field(typeof(EarthFaunaSystem), "state").SetValue(fauna, Make("State", ("Catalog", catalog), ("Model", model), ("Living", living), ("ByCode", byCode)));
            bool Taken() => (bool)Field(mapping.GetType(), "InTerritories").GetValue(mapping);

            forest = 255;
            Check(AnimalLimits.Lift(context, true, false, fauna) is { } one && !one.Contains("packs") && !Taken() && lynx.Server.SpawnConditions.Worldgen.MinForest == .4f, "with one side's guard alone the pack places its animals itself");
            var alone = AnimalLimits.Territories.Kinds.ToDictionary(k => k.Key, k => k.Share);
            string log = AnimalLimits.Lift(context, true, true, fauna);
            Check(log.StartsWith("3 kinds of land animals and 3 of animal packs") && Taken(), "the lynx, the jackal and the coyote join them: " + log);
            Check(Placed(dogs.Single(d => d.Key.Taxon == "Canis latrans").Value, Ground(-2.5, 34.9, 0)) == false && dogs.Keys.All(d => ReferenceEquals(d.Living, living.Find(d.RangeKey)) && d.Living != null)
                && dogs.Keys.Select(d => d.Living).Distinct().Count() == 2, "each with the range of its own species");
            Check(AnimalLimits.Territories.Kinds.Count == 6 && alone.All(k => Math.Abs(AnimalLimits.Territories.Kinds.Single(n => n.Key == k.Key).Share - k.Value) < 1e-9), "and adds nothing to what the game means there to be");
            int Homes(double lat, double lon, double metres = double.NaN) => Enumerable.Range(0, 12).Select(i => Ground(lat, lon, i * AnimalTerritories.TerritoryBlocks / 2, metres)).Count(p =>
            {
                bool placed = Placed(lynx, p);
                Check(placed == Spawned(lynx, p), "one answer for world generation and later spawning at " + p);
                return placed;
            });
            Check(Homes(56.9, 25.5) > 0 && Homes(40, -100) == 0 && Homes(-2.5, 34.9) == 0, "lynx in Latvia's forest at 6 °C, which the pack's own limit refuses; none in Nebraska or the Serengeti");
            forest = 60;
            Check(Homes(56.9, 25.5) == 0, "the forest the pack wants for it still counts");
            forest = 255;
            AnimalLimits.Restore(context);
            Check(!Taken() && lynx.Server.SpawnConditions.Worldgen is { MaxTemp: 2, MinForest: .4f } && lynx.Server.SpawnConditions.Runtime is { MaxTemp: 2, MinForest: .4f }, "the pack's limits and its animals are its own again");
            Own("after the packs");
            foreach (var type in pack) entities.Remove(type);
        }

        void Own(string when)
        {
            foreach (BaseSpawnConditions c in new BaseSpawnConditions[] { moose.Server.SpawnConditions.Worldgen, moose.Server.SpawnConditions.Runtime, cow.Server.SpawnConditions.Worldgen })
                Check((c as WorldGenSpawnConditions)?.TriesPerChunk.avg is null or .003f or 0 && c is { MinTemp: -40, MaxTemp: -4, MinRain: 0, MaxRain: 1, MinForest: .25f, MaxForest: 1, MinY: 0, MaxY: 1.3f }, "the moose has its own limits " + when);
            foreach (BaseSpawnConditions c in new BaseSpawnConditions[] { wolf.Server.SpawnConditions.Worldgen, wolf.Server.SpawnConditions.Runtime })
                Check(c is { MinTemp: -25, MaxTemp: 15, MinForest: .5f, MinY: 0, MaxY: 2 }, "the wolf has its own limits " + when);
        }
        static FieldInfo Field(Type type, string field) => type.GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) ?? throw new Exception("no field " + field);
    }

    static int light = 20;

    static EntityProperties Animal(string code, string group, float tries, System.Action<ClimateSpawnCondition> limits, int max = 2)
    {
        var worldgen = new WorldGenSpawnConditions { Group = group, TriesPerChunk = NatFloat.createUniform(tries, 0), HerdSize = NatFloat.createUniform(2, 0), TryOnlySurface = true, MinLightLevel = 10 };
        var runtime = new RuntimeSpawnConditions { Group = group, MaxQuantity = max, TryOnlySurface = true, MinLightLevel = 10 };
        limits(worldgen); limits(runtime);
        return new EntityProperties { Code = new AssetLocation(code), CollisionBoxSize = new Vec2f(.8f, 1), Server = new EntityServerProperties(Array.Empty<JsonObject>(), new Dictionary<string, JsonObject>()) { SpawnConditions = new SpawnConditions { Worldgen = worldgen, Runtime = runtime } } };
    }

    /// <summary>The game's own numbers, on animals made up so that the answer is plain.</summary>
    static void AbundanceChecks()
    {
        (string, AssetLocation Code, SpawnConditions Conditions) Kind(string key, string group, float tries, System.Action<ClimateSpawnCondition> limits, int max = 2, string code = null) => (key, new AssetLocation(code ?? key), Animal(key, group, tries, limits, max).Server.SpawnConditions);
        var sow = Kind("pig", "neutral", 0, _ => { });
        var boar = Kind("pig", "neutral", .1f, _ => { });
        foreach (var (_, _, c) in new[] { sow, boar }) c.Runtime.MaxQuantityByGroup = new QuantityByGroup { Code = new AssetLocation("pig-*"), MaxQuantity = 3 };
        var kinds = GameAbundance.Measure(new[] { sow, boar, Kind("hare", "neutral", .2f, l => l.MinForest = .6f, max: 5), Kind("camel", "neutral", .4f, l => l.MinTemp = 20), Kind("wolf", "hostile", .05f, _ => { }) }, out var prey, out var predators);
        // temperate land: the pigs everywhere (.1 x 2, three at most), the hares in the two fifths of it with forest over .6
        Check(Math.Abs(prey.Placed - (.2 + .4 * .4)) < 1e-6 && Math.Abs(prey.Kept - (3 + .4 * 5)) < 1e-6, $"the game's temperate land ({prey})");
        Check(Math.Abs(predators.Placed - .1) < 1e-6 && Math.Abs(predators.Kept - 2) < 1e-6, $"its predators apart ({predators})");
        var more = GameAbundance.Measure(new[] { boar, Kind("wolf", "hostile", .05f, _ => { }) }, out var before, out _, new[] { Kind("elephant", "neutral", .2f, _ => { }), Kind("leopard", "hostile", .2f, _ => { }) });
        Check(Math.Abs(before.Placed - .2) < 1e-6 && more.Count == 4 && more[0].Key == "pig" && Math.Abs(more.Single(k => k.Key == "elephant").Share - (1 + 2 / 2.0) / 2) < 1e-6 && more.Single(k => k.Key == "elephant") is { Placed: > .199 and < .201, Herds: > .499 and < .501 } && more.Single(k => k.Key == "leopard").Predator,
            $"a pack's animals are measured against the game's number and don't add to it, and one that outnumbers it comes in fewer herds ({before}; {string.Join(", ", more)})");
        var stalker = Kind("leopard", "hostile", .2f, _ => { });
        stalker.Conditions.Runtime = null;
        Check(GameAbundance.Measure(new[] { boar, Kind("wolf", "hostile", .05f, _ => { }) }, out _, out _, new[] { stalker }).Single(k => k.Key == "leopard") is { Predator: true } once && Math.Abs(once.Share - 1) < 1e-6 && Math.Abs(once.Herds - .1 / .4) < 1e-6,
            "a predator that only comes with new land is a predator, measured by that alone");
        double Share(string key) => kinds.Single(k => k.Key == key).Share;
        Check(Math.Abs(Share("pig") - (.2 / .36 + 3 / 5.0) / 2) < 1e-6 && Math.Abs(Share("camel") - (1 + 2 / 5.0) / 2) < 1e-6 && Math.Abs(Share("wolf") - 1) < 1e-6,
            "each kind's share: what it has where nothing limits it, placed and kept, against its budget");

        // a herd of "2, give or take 3" is drawn again until there is an animal: 12.5/4.5 of them, not 2
        double drawn = GameAbundance.Herd(new RuntimeSpawnConditions { HerdSize = NatFloat.createUniform(2, 3) });
        Check(Math.Abs(drawn - 12.5 / 4.5) < .05 && GameAbundance.Herd(new RuntimeSpawnConditions { HerdSize = NatFloat.createUniform(2, 0) }) == 2, $"the herd the game really draws ({drawn:0.00})");
        // a stag leads two herds of two: the hinds are counted under their own code, which never leads; one that does fills its own number
        double Kept(float hindLeads)
        {
            var stag = Kind("deer", "neutral", .1f, _ => { }, code: "deer-male");
            var hind = Kind("deer", "neutral", 0, _ => { }, code: "deer-female");
            hind.Conditions.Runtime.Chance = hindLeads;
            (stag.Conditions.Runtime.Companions, stag.Conditions.Runtime.HerdSize) = (new[] { hind.Code }, NatFloat.createUniform(2, 0));
            GameAbundance.Measure(new[] { stag, hind }, out var deer, out _);
            return deer.Kept;
        }
        Check(Math.Abs(Kept(0) - 4) < 1e-6 && Math.Abs(Kept(.1f) - 4) < 1e-6, $"a herd's companions count with it, once ({Kept(0)}, {Kept(.1f)})");
    }
}
