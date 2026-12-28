using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using EarthMap.Core;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;

namespace EarthMap
{
    /// <summary>
    /// The ranges of the ground plants: the game's own (the placement catalogue) and those of regional plant packs (Floral
    /// Zones). A patch generates where one of its plants lives (decision 0124: its natural regions and its climate at the
    /// ground there), and at the edges of its range in part of the places. Unrelated patches, wild crops and plants without a
    /// range keep their climate rules. Active in Earth worlds with regional trees while ModConfig RegionalPlants is on (read at every start, new
    /// chunks only). Hooks: a prefix on BlockPatch.Generate (all surface/underwater/under-tree patches; coexists with
    /// EarthWorldGen's reservation guard on the same method) and, for patches growing on tree trunks (which never call
    /// Generate), the IsPatchSuitableUnderTree call sites inside ForestFloorSystem.GenPatches (transpiler, with the tree
    /// position from a prefix). The place is looked up at the patch's own position (8-block cells). Missing data or hooks
    /// leave vanilla behaviour with a warning; nothing here throws into world generation.
    /// </summary>
    public sealed class EarthPlants : ModSystem
    {
        const string HarmonyId = "earth.regionalplants";
        const int Unset = int.MinValue;
        static volatile State state;
        static EarthPlants instance;
        static int hookErrors;

        ICoreServerAPI api;
        Harmony harmony;
        RegionalPlantCatalog catalog;
        PlacementCatalogue placement;
        bool treeHooks;
        string inactiveReason = "not initialised yet";
        /// <summary>The pack's own limits of the patches whose limits the catalogue's climate envelopes
        /// replaced (decision 0047), put back when the gates go (<see cref="Deactivate"/>): a failure leaves those patches the
        /// pack's rules, not none. Main thread only.</summary>
        readonly Dictionary<BlockPatch, (int MinTemp, int MaxTemp, float MinRain, float MaxRain, float MinY, float MaxY, float MinFertility, float MaxFertility, float MinForest, float MaxForest)> ownLimits = new(ReferenceEqualityComparer.Instance);

        /// <summary>Immutable once published; the gate table is keyed by patch object reference.</summary>
        sealed class State
        {
            public readonly BotanicalRegions Regions;
            public readonly EarthGeometry Geometry;
            public readonly TerrainModel Model;
            public readonly Dictionary<BlockPatch, PlantGate> Gates;
            /// <summary>Patches without limits of their own while gated (their envelopes replaced them): vetoed if a lookup fails.</summary>
            public readonly HashSet<BlockPatch> LimitsReplaced;
            /// <summary>Patches of plants that want poor soil (<see cref="Core.PoorGround"/>).</summary>
            public readonly HashSet<BlockPatch> PoorGround;
            public readonly int Covered, ClimateOnly, Unknown, OnTrees, Placement;
            public readonly SpeciesRanges Living;
            public readonly long Seed;
            /// <summary>This state's key in per-thread caches (a number, so an unloaded world is not kept alive by a thread).</summary>
            public readonly long CacheId = Interlocked.Increment(ref lastCacheId);
            static long lastCacheId;
            /// <summary>Patches refused since start (/earth plants).</summary>
            public readonly StripedCounter Vetoes = new();
            public State(BotanicalRegions regions, TerrainModel model, Dictionary<BlockPatch, PlantGate> gates, HashSet<BlockPatch> limitsReplaced, HashSet<BlockPatch> poorGround,
                int covered, int climateOnly, int unknown, int onTrees, int placement, SpeciesRanges living, long seed)
            {
                Living = living; Seed = seed;
                Regions = regions; Model = model; Geometry = model.Geometry; Gates = gates; LimitsReplaced = limitsReplaced; PoorGround = poorGround;
                Covered = covered; ClimateOnly = climateOnly; Unknown = unknown; OnTrees = onTrees; Placement = placement;
            }
            public int Region(double x, double z, bool water) => PlantSites.Region(Model, Regions, x, z, water);
        }

        /// <summary>
        /// A world generation thread's lookups for the chunk it works on, per 8x8-block cell, filled as cells are asked: the
        /// botanical region on land and in water (a land lookup takes the terrain column, ~0.2-2 µs), what the plants' ranges
        /// read there and whether the land is arable. Vanilla tries each patch at random positions
        /// across the chunk, so a cache of the last cell alone rarely held the next attempt's.
        /// </summary>
        sealed class ChunkCells
        {
            public const int Shift = 5 - RegionalPlantCatalog.CellShift, PerSide = 1 << Shift, Count = PerSide * PerSide;
            public long State = -1, Chunk;   // State.CacheId (a number, so an unloaded world is not kept alive by a thread)
            public readonly int[] Land = new int[Count], Water = new int[Count];
            public readonly PlantSite[] Site = new PlantSite[Count];
            public readonly bool[] HasSite = new bool[Count];
            /// <summary>-1 not looked up yet, 0 no, 1 yes.</summary>
            public readonly sbyte[] Arable = new sbyte[Count];

            /// <summary>This thread's cells for the chunk holding cell (cx, cz), and that cell's index.</summary>
            public static ChunkCells For(State s, int cx, int cz, out int i)
            {
                var c = cells ??= new ChunkCells();
                long chunk = ((long)(cx >> Shift) << 32) | (uint)(cz >> Shift);
                if (c.State != s.CacheId || c.Chunk != chunk)
                {
                    c.State = s.CacheId; c.Chunk = chunk;
                    Array.Fill(c.Land, Unset); Array.Fill(c.Water, Unset);
                    Array.Clear(c.HasSite);
                    Array.Fill(c.Arable, (sbyte)-1);
                }
                i = (cx & (PerSide - 1)) + PerSide * (cz & (PerSide - 1));
                return c;
            }
        }
        [ThreadStatic] static ChunkCells cells;
        // Tree position while ForestFloorSystem places its under-tree and on-trunk patches.
        [ThreadStatic] static bool treeScope;
        [ThreadStatic] static int treeX, treeZ;

        public bool Active => state != null;

        /// <summary>Whether this start's set-up meant the gates to run (regional trees with RegionalPlants, or plants as around
        /// 1318); they then count for EarthWorldGen's check (decision 0083).</summary>
        bool wanted;

        /// <summary>(Decision 0083; FP-02) The plant gates, meant to run this start, off: for EarthWorldGen's check before the
        /// first chunk.</summary>
        internal void FeaturesOff(System.Collections.Generic.List<string> off)
        {
            if (wanted && !Active) off.Add("the regional plant gates (" + (inactiveReason ?? "off") + ")");
        }
        public RegionalPlantCatalog Catalog => catalog;
        public override double ExecuteOrder() => 0.07;
        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI sapi)
        {
            api = sapi;
            instance = this;
            // a new server in this process says its first hook error again (CR-E4)
            Interlocked.Exchange(ref hookErrors, 0);
            api.Event.ServerRunPhase(EnumServerRunPhase.WorldReady, () =>
            {
                try { Initialize(); }
                catch (Exception e)
                {
                    Deactivate("startup failed (" + e.Message + ")");
                    Mod.Logger.Warning("Earth regional plants disabled, plant packs keep their climate rules: {0}", e);
                }
            });
        }

        void Initialize()
        {
            wanted = false;
            var p = root?.Params;
            if (p?.Enabled != true || root.Model == null) { inactiveReason = "not an Earth world"; return; }
            // Plants as around 1318 (decision 0047): the placement catalogue gates the crops and berry bushes it maps, with
            // or without plant packs. EarthPlacement (earlier ExecuteOrder) has loaded it by now in such worlds.
            placement = placementCatalogue();
            var living = placement?.Living ?? RangeFile.Load(api);
            string packsOff = !p.RegionalTrees ? "this Earth world was created without regional trees"
                : root.Config?.RegionalPlants != true ? "RegionalPlants is off in earth.json" : null;
            if (packsOff != null && placement == null) { Inactive(packsOff); return; }
            wanted = true;
            if (packsOff == null)
            {
                var rules = api.Assets.TryGet(new AssetLocation("earth:config/regionalplants.json"));
                var regions = placement == null ? api.Assets.TryGet(new AssetLocation("earth:config/treeregions.json")) : null;
                if (placement != null)
                {
                    // with the placement catalogue, a missing or unreadable plant-pack file turns the packs' ranges off and
                    // nothing else: thrown, it left out the catalogue's crop, berry and flower gates too (CR-E3)
                    try
                    {
                        if (rules == null) throw new System.IO.FileNotFoundException("regionalplants.json is missing");
                        catalog = new RegionalPlantCatalog(rules.ToText(), placement.Geography, api.ModLoader.Mods.Select(m => m.Info.ModID), living);
                    }
                    catch (Exception e)
                    {
                        catalog = null;
                        Mod.Logger.Error("Earth regional plants: plant-pack ranges off ({0}); plant packs keep their climate rules, catalogue crops and berries keep their 1318 ranges.", e.Message);
                    }
                }
                else
                {
                    if (rules == null || regions == null) { Warn("regionalplants.json or treeregions.json is missing"); return; }
                    catalog = new RegionalPlantCatalog(rules.ToText(), BotanicalRegions.Shared(regions.ToText()), api.ModLoader.Mods.Select(m => m.Info.ModID), living);
                }
            }
            else Mod.Logger.Notification("Earth regional plants: plant-pack ranges off ({0}); catalogue crops and berries keep their 1318 ranges.", packsOff);
            foreach (var provider in catalog?.Providers ?? Array.Empty<RegionalPlantCatalog.ProviderInfo>())
            {
                string installed = api.ModLoader.Mods.FirstOrDefault(m => m.Info.ModID == provider.Id)?.Info?.Version;
                if (installed != provider.Version)
                    Mod.Logger.Warning("Earth regional plants: {0} is {1}, reviewed {2}; reviewed block codes keep their native ranges, new ones keep their climate rules.", provider.Id, installed, provider.Version);
            }
            // PatchVanilla's PlantsTable: the block patch hooks, and the forest floor's (off on its own, with its own line). Its
            // line names a member that is missing or changed and what stays vanilla's.
            harmony = new Harmony(HarmonyId);
            var (patches, onTrees) = bind(harmony);
            patches.Apply();
            if (!patches.On)
            {
                inactiveReason = "vanilla's block patch hooks changed on this game version (" + patches.StillInPlace() + ")";
                return;
            }
            treeHooks = onTrees.On;
            inactiveReason = "waiting for world generation to load the block patches";
            var vegetation = api.ModLoader.GetModSystem<GenVegetationAndPatches>();
            if (vegetation?.bpc?.Patches != null) BuildGates(vegetation.bpc);
        }

        void Inactive(string reason)
        {
            inactiveReason = reason;
            Mod.Logger.Notification("Earth regional plants inactive: {0}. Plant packs keep their climate rules.", reason);
        }

        void Warn(string reason)
        {
            inactiveReason = reason;
            Mod.Logger.Warning("Earth regional plants inactive: {0}. Plant packs keep their climate rules.", reason);
        }

        void Deactivate(string reason)
        {
            state = null;
            inactiveReason = reason;
            // the pack's own limits come back with the gates' going (the ranges stood in for them)
            foreach (var (patch, own) in ownLimits)
            {
                (patch.MinTemp, patch.MaxTemp, patch.MinRain, patch.MaxRain, patch.MinY, patch.MaxY, patch.MinFertility, patch.MaxFertility, patch.MinForest, patch.MaxForest) = own;
            }
            ownLimits.Clear();
        }

        internal static void InitWorldGenPostfix(GenVegetationAndPatches __instance)
        {
            var self = instance;
            if (self == null || self.catalog == null && self.placement == null) return;
            try { self.BuildGates(__instance.bpc); }
            catch (Exception e)
            {
                self.Deactivate("gate table failed (" + e.Message + ")");
                self.Mod.Logger.Warning("Earth regional plants disabled, plant packs keep their climate rules: {0}", e);
            }
        }

        void BuildGates(BlockPatchConfig bpc)
        {
            var patches = bpc?.Patches;
            if (patches == null) { Deactivate("no block patches loaded"); return; }
            var gates = new Dictionary<BlockPatch, PlantGate>(ReferenceEqualityComparer.Instance);
            var limitsReplaced = new HashSet<BlockPatch>(ReferenceEqualityComparer.Instance);
            var poorGround = new HashSet<BlockPatch>(ReferenceEqualityComparer.Instance);
            int covered = 0, climateOnly = 0, onTrees = 0;
            var unknown = new List<string>();
            var species = new HashSet<RegionalPlantCatalog.Rule>();
            var taxa = new HashSet<string>(StringComparer.Ordinal);
            int byPlacement = 0, packByPlacement = 0;
            // A plant's range (or its Earth climate envelope) replaces the patch's own climate limits: Veto checks it, at the
            // site's height. Patches on or under trees are checked by the forest floor's hook, so they keep theirs without it.
            void Replace(BlockPatch patch, PlantGate gate)
            {
                if (patch.Placement is EnumBlockPatchPlacement.OnTrees or EnumBlockPatchPlacement.UnderTrees && !(treeHooks && gate.Living)) return;
                if (!gate.Water && PoorGround.Wants(ownLimits.TryGetValue(patch, out var own) ? own.MaxFertility : patch.MaxFertility, patch.blockCodes is { Length: > 0 } codes ? codes[0].ToString() : null, root.Params.PlantLimitRules)) poorGround.Add(patch);
                LiftClimateLimits(patch, gate, root.Params.PlantLimitRules);
                limitsReplaced.Add(patch);
            }
            foreach (var patch in patches)
            {
                if (patch?.blockCodes == null) continue;
                var codes = patch.blockCodes.Where(c => c != null).Select(c => c.ToString()).ToArray();
                bool water = patch.Placement == EnumBlockPatchPlacement.NearWater || patch.Placement == EnumBlockPatchPlacement.NearSeaWater
                    || patch.Placement == EnumBlockPatchPlacement.UnderWater || patch.Placement == EnumBlockPatchPlacement.UnderSeaWater;
                if (placement != null)
                {
                    var placed = placement.CreateGate(codes, water, out _);
                    if (placed != null)
                    {
                        gates[patch] = placed;
                        byPlacement++;
                        Replace(patch, placed);
                        // A pack's wild crop (Floral Zones) counts for the pack's reviewed inventory as before.
                        if (catalog != null && codes.Any(catalog.Covers)) { covered++; packByPlacement++; }
                        foreach (string name in placed.Names) taxa.Add(name);
                        if (patch.Placement == EnumBlockPatchPlacement.OnTrees) onTrees++;
                        continue;
                    }
                }
                if (catalog == null) continue;
                var gate = catalog.CreateGate(codes, water, out var kind);
                if (kind == RegionalPlantCatalog.GateKind.Vanilla) continue;
                covered++;
                if (kind == RegionalPlantCatalog.GateKind.ClimateOnly) climateOnly++;
                else if (kind == RegionalPlantCatalog.GateKind.Unknown) unknown.Add(string.Join("+", codes.Take(2)));
                else
                {
                    gates[patch] = gate;
                    if (gate.Living) Replace(patch, gate);
                    foreach (var r in gate.Rules) species.Add(r);
                    if (patch.Placement == EnumBlockPatchPlacement.OnTrees) onTrees++;
                }
            }
            var next = new State(placement?.Geography ?? catalog.Geography, root.Model, gates, limitsReplaced, poorGround, covered, climateOnly, unknown.Count, onTrees, byPlacement,
                placement?.Living ?? catalog?.Living, root.Params.NoiseSeed);
            state = next;
            inactiveReason = null;
            if (placement != null)
                Mod.Logger.Notification("Earth regional plants: {0} patches of the game's plants and crops go by their range of 1318 ({1} plants of the placement catalogue); {2} patches go by range and climate instead of their own climate limits.", byPlacement, taxa.Count, limitsReplaced.Count);
            if (catalog == null) return;
            int expected = catalog.Inventory.Count;
            Mod.Logger.Notification("Earth regional plants: {0} of {1} regional pack block patches gated by native range ({2} species/pack-region rules), {3} climate-only (wild crops, plants without a range), {4} unmapped (climate rules kept). Providers: {5}.",
                gates.Count - byPlacement + packByPlacement, covered, species.Count, climateOnly, unknown.Count, string.Join(", ", catalog.Providers.Select(p => p.Id + " " + p.Version)));
            if (unknown.Count > 0)
                Mod.Logger.Warning("Earth regional plants: no reviewed native range for these pack patches; they keep their climate rules: {0}", string.Join(", ", unknown.Take(20)));
            if (covered != expected)
                Mod.Logger.Warning("Earth regional plants: found {0} pack patches, the reviewed inventory has {1} (a pack changed or another mod edits the patches).", covered, expected);
            if (!treeHooks && onTrees > 0)
                Mod.Logger.Warning("Earth regional plants: {0} gated patch(es) grow on tree trunks and keep their climate rules (forest-floor hook unavailable).", onTrees);
        }

        /// <summary>
        /// Opens a patch's own climate limits, which the plants' ranges replace: temperature, rain, height and lowest
        /// fertility, all tuned for vanilla's climate (EA-0348: height is a share of the world's height, so edelweiss wanted
        /// 3,500 m; fertility is worked out from rain and warmth, and the best raspberry climate gives 0.57 of its 0.6). The
        /// highest fertility opens too where it stands for the soil: the soil block answers instead (<see cref="PoorGround"/>).
        /// The forest limits stay.
        /// Plant limit rules 1 (EA-0348, new worlds): any other highest fertility goes as the lowest does (heliconia wanted less than 0.6 in rain
        /// forests that have 0.7), and so do the forest limits the catalogue names wrong for a plant (<see cref="RegionalPlantCatalog.Rule.Forest"/>:
        /// the bush tomato of Australia's deserts wanted a third of a forest round it).
        /// </summary>
        void LiftClimateLimits(BlockPatch patch, PlantGate gate, int rules)
        {
            // (kept the first time only: a second pass over the same patches finds the limits already open)
            ownLimits.TryAdd(patch, (patch.MinTemp, patch.MaxTemp, patch.MinRain, patch.MaxRain, patch.MinY, patch.MaxY, patch.MinFertility, patch.MaxFertility, patch.MinForest, patch.MaxForest));
            patch.MinTemp = -100; patch.MaxTemp = 100;
            patch.MinRain = 0; patch.MaxRain = 1;
            patch.MinY = -10; patch.MaxY = 10;
            patch.MinFertility = 0;
            if (rules >= 1 || PoorGround.MeantBy(patch.MaxFertility)) patch.MaxFertility = 1;
            if (rules < 1) return;
            if (gate.Forest(RegionalPlantCatalog.Rule.OpenLand)) patch.MinForest = 0;
            if (gate.Forest(RegionalPlantCatalog.Rule.ClosedForest)) patch.MaxForest = 1;
        }

        /// <summary>0..1: how well the place suits the patch's plants (per 8x8-block cell, at height y).</summary>
        static double Suits(State s, PlantGate gate, int x, int y, int z)
        {
            int cx = x >> RegionalPlantCatalog.CellShift, cz = z >> RegionalPlantCatalog.CellShift;
            var c = ChunkCells.For(s, cx, cz, out int i);
            ref var site = ref c.Site[i];
            if (!c.HasSite[i]) { double x0 = CellCentre(cx), z0 = CellCentre(cz); site = PlantSites.At(s.Model, s.Living, s.Geometry.ToGeo(x0, z0), x0, z0); c.HasSite[i] = true; }
            // the countries are looked up only where they decide: without the ranges, and on islands their map doesn't hold
            if (!gate.Living || site.Place is not { Known: true }) site.Region = RegionOf(s, c, i, cx, cz, gate.Water);
            site.Arable = !gate.HasCrop || Arable(s, c, i, cx, cz);
            return gate.Suits(site, TerrainModel.Lapse(s.Model.Vertical, y));
        }

        static int RegionOf(State s, ChunkCells c, int i, int cx, int cz, bool water)
        {
            if (c.Land[i] == Unset) c.Land[i] = s.Region(CellCentre(cx), CellCentre(cz), false);
            if (c.Land[i] >= 0 || !water) return c.Land[i];
            if (c.Water[i] == Unset) c.Water[i] = s.Region(CellCentre(cx), CellCentre(cz), true);
            return c.Water[i];
        }

        static double CellCentre(int cell) => PlantSites.CellCentre(cell);

        static bool Arable(State s, ChunkCells c, int i, int cx, int cz)
        {
            if (c.Arable[i] < 0) c.Arable[i] = PlantSites.Arable(s.Model, CellCentre(cx), CellCentre(cz), c.Site[i].Watered) ? (sbyte)1 : (sbyte)0;
            return c.Arable[i] > 0;
        }

        static bool Veto(State s, PlantGate gate, BlockPatch patch, int x, int y, int z)
        {
            try
            {
                // at the edge of its range a plant holds some cells and leaves others, the same ones at every try
                double suits = Suits(s, gate, x, y, z);
                if (suits >= 1 || suits > 0
                    && StableHash.Unit(s.Seed, x >> RegionalPlantCatalog.CellShift, 0, z >> RegionalPlantCatalog.CellShift, gate.Salt) < suits) return false;
                s.Vetoes.Increment();
                return true;
            }
            catch (Exception e)
            {
                // Never break world generation: fall back to the pack's own rules. A patch whose climate limits the
                // ranges replaced has none of its own left, so it is skipped rather than grown in any climate.
                if (Interlocked.Increment(ref hookErrors) == 1)
                    instance?.Mod.Logger.Warning("Earth regional plants lookup failed: patches keep their own climate rules, those whose limits the plants' ranges replace are skipped where it fails: {0}", e);
                return patch != null && s.LimitsReplaced.Contains(patch);
            }
        }

        internal static bool GeneratePrefix(BlockPatch __instance, int posX, int posY, int posZ)
        {
            // (FP-11, Fable's low 5 on ad56a74) a generation entry point inside vanilla's pass: this thread may wait for a missing tile
            using var fetch = Core.FineElevation.Generating();
            // decision 0070: land plants (ferns, flowers, bushes) stay off the shore strip; reeds and water plants keep the
            // water's edge
            if (__instance != null && __instance.Placement is EnumBlockPatchPlacement.OnSurface or EnumBlockPatchPlacement.OnSurfacePlusUnderTrees
                    or EnumBlockPatchPlacement.UnderTrees or EnumBlockPatchPlacement.ReplaceSurface
                && BlockLayerAdjustments.OnShoreStrip(WorldGenerationContext.Current, posX, posZ)) return false;
            var s = state;
            if (s == null || __instance == null || !s.Gates.TryGetValue(__instance, out var gate)) return true;
            return !Veto(s, gate, __instance, posX, posY, posZ);
        }

        /// <summary>What a patch asks of the ground at each of its blocks: a crop's loose fruit wants soil, a plant of poor ground no good soil.</summary>
        internal static void GroundPrefix(BlockPatch __instance, IBlockAccessor blockAccessor, ref ActionBoolReturn<int, int> intersectsWith)
        {
            var s = state;
            if (s == null || blockAccessor == null || __instance?.Blocks == null || !s.Gates.TryGetValue(__instance, out var gate) || gate.Water) return;
            var original = intersectsWith;
            var ground = new BlockPos(0, 0, 0, 0);
            if (s.PoorGround.Contains(__instance))
            {
                bool sour = __instance.blockCodes is { Length: > 0 } codes && PoorGround.SourWillDo(codes[0].ToString());
                intersectsWith = (x, z) => original?.Invoke(x, z) == true
                    || PoorGround.TooRich(blockAccessor.GetBlock(ground.Set(x, blockAccessor.GetTerrainMapheightAt(ground.Set(x, 0, z)), z)).Fertility) && !(sour && s.Model != null && PoorGround.Sour(s.Model.SoilPhAt(x, z)));
            }
            // A crop's loose ripe fruit (the melons of vine-crops.json) lies only where its plant could grow. The plant checks the
            // soil itself; a fruit is an ordinary block, which vanilla would lay on rock, sand and a lake's surface too.
            else if (gate.HasCrop && Array.Exists(__instance.Blocks, b => b is Vintagestory.GameContent.BlockCrop) && !Array.TrueForAll(__instance.Blocks, b => b is Vintagestory.GameContent.BlockCrop))
                intersectsWith = (x, z) => original?.Invoke(x, z) == true
                    || blockAccessor.GetBlock(ground.Set(x, blockAccessor.GetRainMapHeightAt(x, z), z)).Fertility <= 0;
        }

        public readonly struct TreeScope
        {
            internal readonly bool Set;
            internal readonly int X, Z;
            internal TreeScope(bool set, int x, int z) { Set = set; X = x; Z = z; }
        }

        internal static void ForestFloorPrefix([HarmonyArgument(1)] BlockPos pos, out TreeScope __state)
        {
            __state = new TreeScope(treeScope, treeX, treeZ);
            if (pos == null) { treeScope = false; return; }
            treeScope = true;
            treeX = pos.X;
            treeZ = pos.Z;
        }

        internal static void ForestFloorFinalizer(TreeScope __state)
        {
            treeScope = __state.Set;
            treeX = __state.X;
            treeZ = __state.Z;
        }

        static readonly MethodInfo SuitableUnderTreeTarget = AccessTools.Method(typeof(BlockPatchConfig), nameof(BlockPatchConfig.IsPatchSuitableUnderTree));
        /// <summary>The forest floor's suitability calls the transpiler rewrote (PatchVanilla turns the feature off without one).</summary>
        internal static int TreeCallSites;

        internal static IEnumerable<CodeInstruction> ForestFloorTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var replacement = AccessTools.Method(typeof(EarthPlants), nameof(SuitableUnderTree));
            foreach (var ins in instructions)
            {
                if ((ins.opcode == OpCodes.Callvirt || ins.opcode == OpCodes.Call) && ins.operand is MethodInfo m && m == SuitableUnderTreeTarget)
                {
                    ins.opcode = OpCodes.Call;
                    ins.operand = replacement;
                    TreeCallSites++;
                }
                yield return ins;
            }
        }

        /// <summary>Replaces bpc.IsPatchSuitableUnderTree(...) inside ForestFloorSystem.GenPatches (same stack shape).</summary>
        public static bool SuitableUnderTree(BlockPatchConfig config, BlockPatch patch, int mapSizeY, ClimateCondition climate, int y)
        {
            using var fetch = Core.FineElevation.Generating();
            if (!config.IsPatchSuitableUnderTree(patch, mapSizeY, climate, y)) return false;
            if (!treeScope) return true;
            var s = state;
            if (s == null || patch == null || !s.Gates.TryGetValue(patch, out var gate)) return true;
            return !Veto(s, gate, patch, treeX, y, treeZ);
        }

        /// <summary>Short summary for /earth plants at a world position (evaluated like generation, per 8-block cell).</summary>
        public string Describe(double x, double z)
        {
            var s = state;
            if (s == null) return "Regional ground plants inactive: " + (inactiveReason ?? "unknown") + ". Plant packs keep their climate rules.";
            double px = CellCentre((int)Math.Floor(x) >> RegionalPlantCatalog.CellShift), pz = CellCentre((int)Math.Floor(z) >> RegionalPlantCatalog.CellShift);
            var g = s.Geometry.ToGeo(px, pz);
            int land = s.Region(px, pz, false);
            int water = land >= 0 ? land : s.Region(px, pz, true);
            int allowed = 0, blocked = 0, ground = (int)ColumnStore.Near(s.Model, px, pz).Top;
            var natives = new SortedDictionary<string, double>(StringComparer.Ordinal);
            foreach (var gate in s.Gates.Values)
            {
                double suits = Suits(s, gate, (int)px, ground, (int)pz);
                if (suits <= 0) { blocked++; continue; }
                allowed++;
                // (a patch of several plants names them all, with the best one's share)
                foreach (string name in gate.Names) natives[name] = Math.Max(suits, natives.GetValueOrDefault(name));
            }
            var geo = s.Regions;
            string where = land >= 0 ? geo.Name(land) + " (" + geo.Code(land) + ")"
                : water >= 0 ? "open water; nearest botanical country " + geo.Name(water) + " (" + geo.Code(water) + ") for aquatic plants"
                : "open ocean / outside the botanical countries";
            string list = natives.Count == 0 ? "No gated plant lives here."
                : "Plants that live here, with the share of places they take at the edge of their range: " + string.Join(", ", natives.OrderByDescending(n => n.Value).Take(25)
                    .Select(n => n.Value >= 1 ? n.Key : $"{n.Key} {100 * n.Value:F0}%")) + (natives.Count > 25 ? " and " + (natives.Count - 25) + " more" : "") + ".";
            return $"Regional ground plants at {g.Lat:F3}, {g.Lon:F3}: {where}.\n" +
                (s.Placement > 0 ? $"{s.Placement} of the gated patches are the game's plants and crops of the placement catalogue (1318 ranges). " : "") +
                $"{s.Gates.Count} patches gated by range and climate: {allowed} allowed here, {blocked} blocked. {s.ClimateOnly} climate-only, {s.Unknown} unmapped (climate rules). " +
                $"Patches vetoed since start: {s.Vetoes.Value}.\n" + list;
        }

        public override void Dispose()
        {
            harmony?.UnpatchAll(HarmonyId);
            if (instance == this) { state = null; instance = null; }
            base.Dispose();
        }

        // (declared last: members declared before the methods would renumber their compiler-generated closures)
        EarthRoot root;
        System.Func<Harmony, (IBoundTable Plants, IBoundTable OnTrees)> bind;
        System.Func<PlacementCatalogue> placementCatalogue;
        /// <summary>The host's wiring (EarthMapSystem.Start): this side's root, read when the world is ready; the plants
        /// table's binder, two views of one table (only the first applies it), invoked where the patches are applied; and the
        /// placement catalogue's lookup, called when the plants initialise (EarthPlacement has loaded it by then).</summary>
        internal void Wire(EarthRoot root, System.Func<Harmony, (IBoundTable Plants, IBoundTable OnTrees)> bind, System.Func<PlacementCatalogue> placement)
        { this.root = root; this.bind = bind; placementCatalogue = placement; }
    }
}
