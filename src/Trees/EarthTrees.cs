using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Linq;
using EarthMap.Core;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;

namespace EarthMap
{
    /// <summary>
    /// Natural tree/shrub composition in Earth worlds. Vanilla picks each tree's species from climate ranges only, so any
    /// temperate spot gets the same mix. Earth replaces that pick (a prefix on WgenTreeSupplier.GetRandomGenForClimate,
    /// scoped by prefixes/finalizers on GenVegetationAndPatches.genTrees/genShrubs; player planting stays outside it).
    /// The pick itself is the game-independent <see cref="RegionalTreePicker"/> (src/Core, unit-tested offline):
    ///  - without regional trees: the pre-0.9 Earth pick (forest types from the real climate: boreal, hemiboreal,
    ///    broadleaf, Mediterranean, montane, hot-dry; vanilla's rule for everything else);
    ///  - with regional trees (rules v2): (1) species native to the planting position's botanical country, with Earth
    ///    climate envelopes for non-vanilla species; (2) if none qualifies, designated regional analogues for the biome;
    ///    (3) if still none, the pre-0.9 climate pick among vanilla trees. Borders between botanical countries are
    ///    blended with smooth noise; aliases of one species share its weight.
    /// Any failure in the hook falls back to vanilla's pick (logged once) instead of breaking world generation.
    /// </summary>
    public static class EarthTrees
    {
        static readonly ConcurrentDictionary<string, long> testSelections = new();
        public static string SelectionReport() => "Regional tree selections (self-test only; t1 native, t2 analogue, t3 climate fallback):\n" +
            string.Join("\n", testSelections.OrderBy(p => p.Key).Select(p => p.Key + ": " + p.Value));
        /// <summary>/earth woods trace (EA-0054): counts every pick of this session's generation by species, with the
        /// attempts, until turned off (the self-test's trace without the self-test).</summary>
        internal static volatile bool TracePicks;
        static long traceTreeAttempts, traceTreePicks, traceShrubAttempts, traceShrubPicks, traceSiteGrids, traceSiteTicks;
        static readonly ConcurrentDictionary<string, long> tracePicks = new();
        internal static void ResetTrace() { tracePicks.Clear(); traceTreeAttempts = traceTreePicks = traceShrubAttempts = traceShrubPicks = traceSiteGrids = traceSiteTicks = 0; }
        internal static string TraceReport()
        {
            var sb = new StringBuilder();
            sb.AppendFormat(CultureInfo.InvariantCulture, "Picks this trace: trees {0} of {1} attempts, shrubs {2} of {3}",
                Interlocked.Read(ref traceTreePicks), Interlocked.Read(ref traceTreeAttempts), Interlocked.Read(ref traceShrubPicks), Interlocked.Read(ref traceShrubAttempts));
            long grids = Interlocked.Read(ref traceSiteGrids);
            if (grids > 0)
                sb.AppendFormat(CultureInfo.InvariantCulture, "; site grids {0}, {1:0.00} ms each", grids,
                    Interlocked.Read(ref traceSiteTicks) * 1000.0 / System.Diagnostics.Stopwatch.Frequency / grids);
            foreach (var e in tracePicks.OrderByDescending(e => e.Value)) sb.Append("; ").Append(e.Key).Append(' ').Append(e.Value);
            return sb.ToString();
        }
        [ThreadStatic] static bool ctxSet;
        [ThreadStatic] static GenVegetationAndPatches ctxOwner;
        [ThreadStatic] static int ctxX, ctxZ;
        // per-chunk climate (forest-type weights, coldest month, sea), per thread
        [ThreadStatic] static long cachedKey;
        [ThreadStatic] static float[] cachedFactors;
        [ThreadStatic] static bool cachedSea, cachedRegional;
        [ThreadStatic] static float cachedCold, cachedWarm, cachedDry, cachedRain;
        // the chunk's soil for the species' soil indicators (SoilNiche); cachedSoil.HasSoil false: none mapped
        [ThreadStatic] static TreeSite cachedSoil;
        [ThreadStatic] static double cachedAridity;
        // EA-0054 step 2 (site rules 1): the chunk's site grid (SiteGrid cells a side), from the water table and ground columns
        const int SiteGrid = 4;
        /// <summary>Trees keep at least this share of their size on the poorest sites (smaller sizes risk stumps in some
        /// generators); shrubs keep theirs.</summary>
        const float MinProductivity = 0.5f;
        [ThreadStatic] static SiteNiche.Column[] siteCells;
        [ThreadStatic] static long siteKey, siteModel;
        [ThreadStatic] static bool siteReady;
        [ThreadStatic] static long cachedModel;   // TerrainModel.CacheId (not the model: a thread would keep an unloaded world alive)
        // the chunk centre's climate, for its forest-type weights, worked out only for the attempts that use them (with local
        // alpine ecology every attempt has its own)
        [ThreadStatic] static EarthData.ClimateSample cachedClimate;
        [ThreadStatic] static double cachedLat, cachedLon, cachedElev;
        [ThreadStatic] static bool cachedFactorsReady;

        /// <summary>Why the hooks are not active (null when <see cref="Patched"/>).</summary>
        public static string PatchError { get; private set; }
        public static bool Patched;
        /// <summary>Blocks beyond a river's water within which floodplain trees (black alder, poplars) grow.</summary>
        const double WetBelt = 16;
        /// <summary>Blocks between a bamboo root and river water (the grove's culms spread a few blocks from the root).</summary>
        const double BambooRiverClearance = 7;
        static int failureLogged;

        // vanilla's non-public fields the pick reads, bound by PatchVanilla (its TreeSpecies feature) at start-up, not in the type
        // initializer: a field a game update renamed leaves the hooks off (PatchError) instead of failing every use of this class
        internal static AccessTools.FieldRef<WgenTreeSupplier, TreeGeneratorsUtil> generatorsRef;
        internal static AccessTools.FieldRef<WgenTreeSupplier, TreeGenProperties> propsRef;
        internal static AccessTools.FieldRef<GenVegetationAndPatches, BlockPos> positionRef;
        internal static AccessTools.FieldRef<GenVegetationAndPatches, Vintagestory.API.Server.IWorldGenBlockAccessor> accessorRef;

        /// <summary>
        /// Forest rules 1's "Height to first branches": a forest tree grows as its generator makes it, then the leaves below the
        /// world's share of its height, within OpenLandRules.CrownBaseRadius of the trunk, are taken off (a dense stand's
        /// self-pruned crown base): crowns stay as they grew, with room to pass below. Logs stay, so no trunk or branch is cut,
        /// and only the leaves this tree grew go: a neighbour's crown already there keeps its own.
        /// </summary>
        sealed class CrownBase : ITreeGenerator
        {
            readonly ITreeGenerator inner;
            readonly int percent;
            public CrownBase(ITreeGenerator inner, int percent) { this.inner = inner; this.percent = percent; }

            /// <summary>The band a tree can clear: its crown base never reaches above this many blocks (80 % of a 40-block tree).</summary>
            const int Band = 32;
            [ThreadStatic] static bool[] before;

            public void GrowTree(IBlockAccessor blockAccessor, BlockPos pos, TreeGenParams treeGenParams, IRandom random)
            {
                // the ground block the tree stands on (its generator moves pos up by its offset as it grows)
                int x = pos.X, y = pos.Y, z = pos.Z, dim = pos.dimension;
                int r = OpenLandRules.CrownBaseRadius, w = 2 * r + 1;
                var at = new BlockPos(x, y, z, dim);
                // the leaves already there (a neighbour's crown): this tree clears only its own
                var had = before ??= new bool[w * w * Band];
                Array.Clear(had);
                for (int dy = 1; dy <= Band; dy++)
                    for (int dz = -r; dz <= r; dz++)
                        for (int dx = -r; dx <= r; dx++)
                        {
                            if (dx * dx + dz * dz > r * r) continue;
                            at.Set(x + dx, y + dy, z + dz);
                            var b = blockAccessor.GetBlock(at);
                            had[((dy - 1) * w + dz + r) * w + dx + r] = b != null && b.Id != 0 && b.BlockMaterial == EnumBlockMaterial.Leaves;
                        }
                inner.GrowTree(blockAccessor, pos, treeGenParams, random);
                // the tree's height: its blocks up the trunk's column
                int top = y;
                for (int dy = 1; dy <= 64; dy++)
                {
                    at.Set(x, y + dy, z);
                    var b = blockAccessor.GetBlock(at);
                    if (b == null || b.Id == 0 && dy > 2 || b.Id != 0 && b.BlockMaterial != EnumBlockMaterial.Wood && b.BlockMaterial != EnumBlockMaterial.Leaves) break;
                    if (b.Id != 0) top = y + dy;
                }
                int clear = Math.Min(Band, OpenLandRules.ClearHeight(top - y, percent));
                for (int dy = 1; dy <= clear; dy++)
                    for (int dz = -r; dz <= r; dz++)
                        for (int dx = -r; dx <= r; dx++)
                        {
                            if (dx * dx + dz * dz > r * r || had[((dy - 1) * w + dz + r) * w + dx + r]) continue;
                            at.Set(x + dx, y + dy, z + dz);
                            var b = blockAccessor.GetBlock(at);
                            if (Clearable(b)) blockAccessor.SetBlock(0, at);
                        }
            }

            /// <summary>Plain leaves. Not branchy leaves: they are the stem and branches of a young or thin tree (the generators'
            /// thin widths), and taking them off left its crown floating (headless check, 25 November 2026: 138 of 2,968 trees
            /// in central Finland).</summary>
            static bool Clearable(Block b)
                => b != null && b.Id != 0 && b.BlockMaterial == EnumBlockMaterial.Leaves
                && !(b.Code?.Path.StartsWith("leavesbranchy", StringComparison.Ordinal) ?? false);
        }

        // ------------------------------------------------------------------------------- compiled pickers
        // One picker per registered variant list (trees, shrubs) and catalogue, built once: generator codes, rules,
        // regions and populations are resolved here, never per tree attempt.
        sealed class PickerEntry
        {
            public TreeVariant[] Gens;
            /// <summary><see cref="Gens"/> and then the shrub list's generators that the flood's trees use: what the picker's index counts.</summary>
            public TreeVariant[] All;
            public int Length;
            public RegionalTreeCatalog Catalog;
            public RegionalTreePicker Picker;
        }
        static volatile PickerEntry[] pickers = Array.Empty<PickerEntry>();
        static readonly object pickerLock = new();
        [ThreadStatic] static PickerEntry lastPicker;

        static PickerEntry GetPicker(TreeVariant[] gens, RegionalTreeCatalog catalog, TreeVariant[] shrubGens, RegionalTreeCatalog deserts)
        {
            var last = lastPicker;
            if (last != null && last.Gens == gens && last.Catalog == catalog && last.Length == gens.Length) return last;
            foreach (var p in pickers)
                if (p.Gens == gens && p.Catalog == catalog && p.Length == gens.Length) { lastPicker = p; return p; }
            lock (pickerLock)
            {
                foreach (var p in pickers)
                    if (p.Gens == gens && p.Catalog == catalog && p.Length == gens.Length) { lastPicker = p; return p; }
                bool shrubs = gens == shrubGens;
                var variants = shrubs || catalog == null || shrubGens == null ? gens
                    : gens.Concat(shrubGens.Where(s => s?.Generator != null && catalog.FloodTreeOf(s.Generator.ToString()) && !gens.Any(g => s.Generator.Equals(g?.Generator)))).ToArray();
                var infos = new TreeVariantInfo[variants.Length];
                for (int i = 0; i < infos.Length; i++)
                {
                    var v = variants[i];
                    infos[i] = v == null ? new TreeVariantInfo { Generator = "", TempRange = 1, RainRange = 1, FertRange = 1, ForestRange = 1, HeightRange = 1 } : new TreeVariantInfo
                    {
                        Generator = v.Generator?.ToString() ?? "", Weight = v.Weight, Habitat = (int)v.Habitat,
                        TempMid = v.TempMid, TempRange = v.TempRange, RainMid = v.RainMid, RainRange = v.RainRange,
                        FertMid = v.FertMid, FertRange = v.FertRange, ForestMid = v.ForestMid, ForestRange = v.ForestRange,
                        HeightMid = v.HeightMid, HeightRange = v.HeightRange,
                    };
                }
                var entry = new PickerEntry { Gens = gens, All = variants, Length = gens.Length, Catalog = catalog, Picker = new RegionalTreePicker(catalog, infos, shrubs, variants.Length - gens.Length, deserts) };
                // keep the current catalogue's lists only (a few entries: trees and shrubs)
                pickers = pickers.Where(p => p.Catalog == catalog).Take(7).Append(entry).ToArray();
                lastPicker = entry;
                return entry;
            }
        }

        static readonly VerticalScale heightBandReference = VerticalScale.ForWorld(384, 165);
        [ThreadStatic] static float[] localFactors;
        [ThreadStatic] static BlockPos probePos;
        static Block FluidAbove(Vintagestory.API.Server.IWorldGenBlockAccessor accessor, BlockPos pos)
        {
            var p = probePos ??= new BlockPos(0);
            p.Set(pos.X, pos.Y + 1, pos.Z);
            p.dimension = pos.dimension;
            return accessor.GetBlock(p, BlockLayersAccess.Fluid);
        }

        struct LcgSource : ITreeRandom
        {
            readonly LCGRandom rnd;
            public LcgSource(LCGRandom rnd) { this.rnd = rnd; }
            public double NextDouble() => rnd.NextDouble();
        }

        /// <summary>Replaces vanilla's species pick in Earth worlds (see the class summary).</summary>
        public static bool PickPrefix(WgenTreeSupplier __instance, LCGRandom rnd, TreeVariant[] gens, int climate, int forest, int y, bool isUnderwater, ref TreeGenInstance __result)
        {
            // (FP-11, Fable's low 5 on ad56a74) a generation entry point inside vanilla's pass: this thread may wait for a missing tile
            using var fetch = Core.FineElevation.Generating();
            var gen = WorldGenerationContext.Current?.Passes.Current;
            if (!ctxSet || ctxOwner == null || gen == null || !gen.Active || gens == null || rnd == null) return true;
            try
            {
                return Pick(gen, __instance, rnd, gens, climate, forest, y, isUnderwater, ref __result);
            }
            catch (Exception e)
            {
                if (System.Threading.Interlocked.Exchange(ref failureLogged, 1) == 0)
                    gen.Logger.Error("Earth tree pick failed; vanilla's pick is used for this tree (further failures are not logged): {0}", e);
                __result = null;
                return true;
            }
        }

        /// <summary>A fruit tree on the ground at <paramref name="pos"/>, as vanilla's patches place it (BlockFruitTreeBranch.TryPlaceBlockForWorldGen); none
        /// on ground too poor for it or without room.</summary>
        static void PlantFruitTree(IBlockAccessor accessor, BlockPos pos, string type, LCGRandom rnd)
        {
            var at = accessor.GetBlock(pos).Replaceable >= OpenBlock ? pos.Copy() : pos.UpCopy();
            if (accessor.GetBlock(BranchCode) is not BlockFruitTreeBranch branch || accessor.GetBlock(at).Replaceable < OpenBlock || accessor.GetBlock(at.DownCopy()).Fertility <= PoorGround) return;
            accessor.SetBlock(branch.BlockId, at);
            accessor.SpawnBlockEntity(branch.EntityClass, at);
            if (accessor.GetBlockEntity(at) is BlockEntityFruitTreeBranch tree) (tree.TreeType, tree.FastForwardGrowth) = (type, .2f + .8f * rnd.NextFloat());
        }

        static readonly AssetLocation BranchCode = new("game:fruittree-branch");
        /// <summary>Vanilla's own numbers: from this "replaceable" on a block gives way to a tree; fruit trees want ground above this fertility.</summary>
        const int OpenBlock = 6000, PoorGround = 20;

        static bool Pick(IPassState.ICurrent gen, WgenTreeSupplier supplier, LCGRandom rnd, TreeVariant[] gens, int climate, int forest, int y, bool isUnderwater, ref TreeGenInstance __result)
        {
            var model = gen.Model;
            // Keep worldgen trunks and their neighbouring crowns out of companion architecture. tmpPos is set
            // immediately before the supplier call, including for shrubs.
            var pos = positionRef(ctxOwner);
            if (pos != null && model.IntersectsReservedTerrain(pos.X - 16, pos.Z - 16, pos.X + 16, pos.Z + 16))
            { __result = null; return false; }
            var catalog = gen.RegionalTrees;
            var entry = GetPicker(gens, catalog, propsRef(supplier)?.ShrubGens, gen.DesertTreeRanges);
            var picker = entry.Picker;
            // decision 0110, EA-0214: no tree within the roads rules' verge of a road (a cleared lane through forest); shrubs stay
            if (pos != null && !picker.Shrubs && gen.TreesOff(pos.X, pos.Z))
            { __result = null; return false; }
            var openLand = ForestFacts.OpenLand(model.ForestRules) ? model.OpenLand : null;
            // decision 0069 rule 7: the shore zones (no trees or shrubs on a beach, the open belts of a low sea coast, a
            // river's low bank, a lake's sedge shore; the forest thinning in beyond). A position hash, so the plants that
            // stay keep their places.
            if (pos != null && !isUnderwater)
            {
                var sc = ColumnStore.Near(model, pos.X, pos.Z);
                double keepShore = ShoreZones.Keep(model, pos.X, pos.Z, in sc, picker.Shrubs);
                if (keepShore < 1 && StableHash.Unit(gen.NoiseSeed, pos.X, pos.Y, pos.Z, RegionalTreePicker.ShoreZoneSalt) >= keepShore)
                { __result = null; return false; }
            }
            // zone rules 2: vanilla kept this try with at least its floor of 0.0025; keep only the share f² asks for (open
            // steppe had dozens of trees in sight at 1:10). A position hash, not rnd, so the trees that stay keep their shapes.
            // Shrubs have no floor in vanilla.
            if (model.NoTreeFloor && !picker.Shrubs && pos != null && ClimateZones.TreeKeep(forest) < 1
                && StableHash.Unit(gen.NoiseSeed, pos.X, pos.Y, pos.Z, RegionalTreePicker.TreeFloorSalt) >= ClimateZones.TreeKeep(forest))
            { __result = null; return false; }
            bool regional = catalog != null;
            long key = ((long)ctxX << 32) | (uint)ctxZ;
            if (cachedFactors == null || cachedKey != key || cachedModel != model.CacheId || cachedRegional != regional)
            {
                var chunk = TreeSites.Chunk.At(model, ctxX, ctxZ);
                var (g, cs, elev) = (chunk.Centre, chunk.Climate, chunk.Elevation);
                cachedFactors ??= new float[RegionalTreePicker.Groups];
                cachedClimate = cs; cachedLat = g.Lat; cachedLon = g.Lon; cachedElev = elev;
                cachedFactorsReady = false;
                cachedCold = chunk.Cold;
                cachedWarm = chunk.Warm;
                cachedDry = (float)cs.DrySummer;
                cachedRain = (float)cs.Rain;
                cachedSea = g.InGutter || model.Data.SampleTerrain(g.Lat, g.Lon).Ocean > RegionalTreePicker.ChunkSeaThreshold;
                cachedSoil = default;
                if (regional && model.Soils != null)
                {
                    cachedAridity = cs.Aridity;   // (the zone drivers' aridity is the climate's own)
                    SoilNiche.Fill(ref cachedSoil, model.Soils, g.Lat, g.Lon, cachedAridity, false);
                    SoilNiche.AddWetlands(ref cachedSoil, model.Wetlands, g.Lat, g.Lon, elev, model.DeltaTreetops(g.Lat, g.Lon));
                }
                cachedKey = key;
                cachedModel = model.CacheId;
                cachedRegional = regional;
            }
            // Vanilla tests for water only at the attempt block; on a river bed or lake floor the block above can be water
            // although that block is not. Such a site is underwater: only water-habitat trees, never shrubs, and never in a
            // river channel (trees there block boats). Lakes, swamps and coastal shallows keep their water trees.
            var accessor = accessorRef(ctxOwner);
            Block fluidAbove = null;
            bool fluidRead = false, flooded = isUnderwater;
            if (!flooded && pos != null && accessor != null)
            {
                fluidAbove = FluidAbove(accessor, pos);
                fluidRead = true;
                flooded = fluidAbove?.IsLiquid() == true;
            }
            TerrainModel.Column column = default;
            bool haveColumn = false;
            if (flooded && pos != null)
            {
                if (picker.Shrubs) { __result = null; return false; }
                column = ColumnStore.Near(model, pos.X, pos.Z);
                haveColumn = true;
                if (column.River || (column.NearRiver && column.Water == TerrainColumns.WaterNone)) { __result = null; return false; }
                isUnderwater = true;
            }
            // pre-0.9 Earth: no trees standing in the sea (swamp trees only in fresh water)
            if (!regional && isUnderwater && cachedSea) { __result = null; return false; }
            // forest rules 1 (EA-0231): the forest map is the closed forest's; keep the try by its column's class (open
            // farmland of 1318, valley floors and gullies, burns, gaps). A position hash, so the trees that stay keep their places.
            if (openLand != null && !picker.Shrubs && pos != null && !isUnderwater)
            {
                double keep = model.TreeKeep(pos.X, pos.Z);   // as World Map predicts it (WM-0063)
                if (keep < 1 && StableHash.Unit(gen.NoiseSeed, pos.X, pos.Y, pos.Z, RegionalTreePicker.OpenLandSalt) >= keep)
                { __result = null; return false; }
            }

            int sea = TerraGenConfig.seaLevel;
            float mapHeight = model.Vertical.MapHeight;
            int rain = Climate.GetRainFall((climate >> 8) & 0xFF, y);
            int temp = Climate.GetScaledAdjustedTemperature((climate >> 16) & 0xFF, y - sea);
            float yRel = (y - sea) / (mapHeight - sea);
            var site = new TreeSite
            {
                Temp = temp, Rain = rain, Fert = Climate.GetFertility(rain, temp, yRel), Forest = forest, HeightRel = y / mapHeight,
                Factors = cachedFactors, ColdMonth = cachedCold, WarmMonth = cachedWarm, DrySummer = cachedDry, Region = -1, Underwater = isUnderwater,
                AmbientRain = cachedRain,
            };
            // Geography is required even with regional selection and local alpine ecology disabled.
            var plantingGeo=model.Geometry.ToGeo(pos?.X ?? ctxX*RegionalTreePicker.ChunkSize+RegionalTreePicker.ChunkCentre,pos?.Z ?? ctxZ*RegionalTreePicker.ChunkSize+RegionalTreePicker.ChunkCentre);
            site.Lat=plantingGeo.Lat; site.Lon=plantingGeo.Lon;
            site.Elevation=model.Vertical.Elevation(y);
            site.OutsideEarth=plantingGeo.InGutter || plantingGeo.BeyondPole;
            if (regional && pos != null)
            {
                TreeSites.AddCountry(ref site, model, catalog, pos.X, pos.Z, cachedRain);
                // floodplain/lake-shore and beach trees: only computed where such a species is native
                bool wet = picker.NeedsWet(site), shore = picker.NeedsShore(site);
                if (wet || shore)
                {
                    var tg = model.TerrainGeoAt(pos.X, pos.Z);
                    var t = model.Data.SampleTerrain(tg.Lat, tg.Lon);
                    site.Shore = t.Ocean > RegionalTreePicker.LocalShoreOceanThreshold;
                    site.Wet = t.Lake > RegionalTreePicker.LocalWetLakeThreshold && (!t.SaltLake || model.SaltWaterAt(tg.Lat, tg.Lon) == TerrainColumns.WaterLake);
                    if (wet && !site.Wet && model.Rivers != null)
                    {
                        model.ProjectTerrain(pos.X, pos.Z, out double sx, out double sz);
                        site.Wet = model.Rivers.Nearest(sx, sz, out var hit) && hit.Dist <= hit.HalfWidth + WetBelt;
                        if(site.Wet && model.WetSourceFlow!=null && hit.Reach<model.WetSourceFlow.Length)
                            site.Wet=!AridHydrology.Dry(site.AmbientRain??site.Rain,site.WarmMonth,hit.Q,model.WetSourceFlow[hit.Reach]) || model.MaskKeepsWet(in hit);
                    }
                }
                if (isUnderwater || picker.NeedsShoreOnLand)
                {
                    // water type and depth only where a rule depends on them (the terrain column is comparatively costly)
                    var c = haveColumn ? column : ColumnStore.Near(model, pos.X, pos.Z);
                    bool saltLake = c.Water == TerrainColumns.WaterSaltLake;
                    bool marine = c.Water == TerrainColumns.WaterSea;
                    if (isUnderwater)
                    {
                        var fluid = fluidRead ? fluidAbove : accessor == null ? null : FluidAbove(accessor, pos);
                        if (fluid?.Code?.Path.StartsWith("saltwater", StringComparison.Ordinal) == true && !saltLake) marine = true;
                    }
                    else if (c.Beach && c.NearLakeTop < 0 && !c.River)
                        marine = model.Data.SampleTerrain(c.Lat, c.Lon).Ocean > RegionalTreePicker.BeachOceanThreshold;
                    site.Marine = marine;
                    site.SalineLake = saltLake;
                    site.Depth = Math.Max(0, c.WaterTop - pos.Y);
                    site.Elevation = c.Elev;
                    site.OutsideEarth |= c.Gutter;
                    if (site.OutsideEarth) site.Region = -1;
                }
            }
            double bushShare = -1;
            if (model.LocalAlpineEcology && pos != null)
            {
                var g = model.TerrainGeoAt(pos.X, pos.Z);
                var cs = model.Data.SampleClimate(g.Lat, g.Lon);
                double elevation = Math.Max(TerrainModel.MinLandElevation, model.Vertical.Elevation(y));
                site.Lat = g.Lat; site.Lon = g.Lon;
                site.Elevation = elevation;
                site.ColdMonth = (float)(cs.TCold - ZoneDrivers.LapseRate * elevation);
                site.WarmMonth = (float)(cs.TWarm - ZoneDrivers.LapseRate * elevation);
                site.Temp = (int)Math.Round(cs.TMean - ZoneDrivers.LapseRate * elevation);
                site.Rain = (int)Math.Round(model.RiparianRain(pos.X, pos.Z, cs.Rain));
                TreeSites.AddWater(ref site, model, pos.X, pos.Z, cs.Rain);
                site.AmbientRain = (float)cs.Rain;
                site.Fert = Climate.GetFertility(site.Rain, site.Temp, yRel);
                // Keep provider height bands in the original 384-high frame so a new datum does not change their ecology.
                site.HeightRel = (float)(heightBandReference.Y(elevation) / 384);
                site.Factors = localFactors ??= new float[RegionalTreePicker.Groups];
                if (model.Zones != null) model.Zones.TreeFactors(ZoneDrivers.From(model.Data, cs, g.Lat, g.Lon, ZoneDrivers.LapseRate * elevation), site.Factors);
                else RegionalTreePicker.ForestTypeFactors(cs.TMean, cs.TCold, cs.TWarm, cs.DrySummer, cs.Rain, elevation, site.Factors, regional);
                double suitability = TreeSites.Planting(site, cs.Rain, cs.DrySummer, picker.Shrubs);
                // (TR-0030) a hot desert's own bushes stand as dense as its zone and its rain say; whether the pick is one is known after it
                // (not in a desert river's flood, whose plain stays open)
                if (picker.HasBushes && !site.InFlood && ClimateSampler.HotDesert(cs.Rain, site.WarmMonth, cs.DrySummer)) (suitability, bushShare) = (suitability / MountainEcology.DesertShrubFactor, MountainEcology.DesertBushShare(cs.Rain));
                if (suitability <= 0 || rnd.NextDouble() >= suitability) { __result = null; return false; }
            }
            if (site.InFlood && !picker.Shrubs) site.Wet = true;
            if (site.Factors == cachedFactors && !cachedFactorsReady)
            {
                // habitats: in zone worlds the zones' tree mixes, the same zones that set the forest density
                if (model.Zones != null) model.Zones.TreeFactors(ZoneDrivers.From(model.Data, cachedClimate, cachedLat, cachedLon, ZoneDrivers.LapseRate * cachedElev), cachedFactors);
                else RegionalTreePicker.ForestTypeFactors(cachedClimate.TMean, cachedClimate.TCold, cachedClimate.TWarm, cachedClimate.DrySummer, cachedClimate.Rain,
                    cachedElev, cachedFactors, regional);
                cachedFactorsReady = true;
            }
            if (cachedSoil.HasSoil)
            {
                site.HasSoil = true;
                site.WetShare = cachedSoil.WetShare; site.PoorShare = cachedSoil.PoorShare;
                site.GrassShare = cachedSoil.GrassShare; site.SoilPh = cachedSoil.SoilPh;
                site.SoilMoisture = site.Wet ? SoilNiche.DrainedMoisture(cachedAridity, true) : cachedSoil.SoilMoisture;
            }
            // EA-0054 step 2 (site rules 1): this column's own site (water table, ground column) instead of the 2' soil grid's
            // shares, and a tree's size by the site's productivity. Not under water: water trees keep their own rules.
            float productivity = 1f;
            if (model.SiteRules >= 1 && pos != null && !isUnderwater)
            {
                var cell = ColumnSiteAt(gen, model, pos.X, pos.Z);
                if (cell.Ok && !cell.OpenWater)
                {
                    productivity = cell.Productivity;
                    // wet and waterlogged ground (the table within 1 m) suits the floodplain trees too: alder carr and
                    // willow scrub stand in mires and wet hollows away from any river
                    if (cell.Wetness >= SiteNiche.WetGround) site.Wet = true;
                    if (regional)
                    {
                        site.HasSoil = true;
                        site.ColumnSite = true;
                        site.SiteMoisture = cell.Moisture;
                        site.SiteNutrients = cell.Nutrients;
                        site.SoilPh = !float.IsNaN(cell.Ph) ? cell.Ph : cachedSoil.HasSoil ? cachedSoil.SoilPh : float.NaN;
                    }
                }
            }
            var random = new LcgSource(rnd);
            int index = picker.Pick(site, ref random, out float sizeWeight, out int tier);
            if (bushShare >= 0 && index >= 0 && StableHash.Unit(gen.NoiseSeed, pos.X, pos.Y, pos.Z, RegionalTreePicker.DesertShrubSalt) >= (picker.IsBush(index) ? bushShare : MountainEcology.DesertShrubFactor)) index = -1;
            if (TracePicks)
            {
                if (picker.Shrubs) { Interlocked.Increment(ref traceShrubAttempts); if (index >= 0) Interlocked.Increment(ref traceShrubPicks); }
                else { Interlocked.Increment(ref traceTreeAttempts); if (index >= 0) Interlocked.Increment(ref traceTreePicks); }
                if (index >= 0) tracePicks.AddOrUpdate((picker.Shrubs ? "shrub " : "") + entry.All[index]?.Generator?.Path, 1, (_, n) => n + 1);
            }
            __result = null;
            if (index < 0) return false;
            // (EA-0467) some of the trees of the olive's and the mango's own lands are the game's fruit trees
            if (regional && !picker.Shrubs && catalog.WildFruits is { } fruits && pos != null && accessor != null
                && fruits.Pick(site, StableHash.Unit(gen.NoiseSeed, pos.X, pos.Y, pos.Z, WildFruitTrees.Salt)) is { } fruit)
            { PlantFruitTree(accessor, pos, fruit, rnd); return false; }
            var v = entry.All[index];
            if (!regional && ClimateSampler.HotDesert(site.AmbientRain ?? site.Rain,site.WarmMonth,site.DrySummer))
            {
                // Even the legacy picker must not export its generic acacia to another native range.
                var ranges=gen.DesertTreeRanges;
                if(ranges?.NativeAt(v?.Generator?.ToString(),site)!=true) return false;
            }
            var treeGen = v?.Generator == null ? null : generatorsRef(supplier).GetGenerator(v.Generator);
            if (treeGen == null) return false;
            // Bamboo grows as a grove of culms around the root; rooted on a river bank (flush with the water) the culms
            // spread into the channel and block boats. Keep groves a grove's width away from river water.
            if (pos != null && model.Rivers != null && v.Generator.Path.StartsWith("bamboo", StringComparison.Ordinal))
            {
                model.ProjectTerrain(pos.X, pos.Z, out double rx, out double rz);
                if (model.Rivers.DistanceToWater(rx, rz, BambooRiverClearance) <= BambooRiverClearance) return false;
            }
            var props = propsRef(supplier);
            float sizeBonus = Math.Clamp(0.7f - sizeWeight, 0f, 0.7f) / 0.7f * v.SuitabilitySizeBonus;
            float tUnscaled = Climate.DescaleTemperature(temp);
            float vineRain = Math.Max(0f, (rain / 255f - props.vinesMinRain) / (1f - props.vinesMinRain));
            float vineTemp = Math.Max(0f, (tUnscaled / 255f - props.descVineMinTempRel) / (1f - props.descVineMinTempRel));
            float rainRel = rain / 255f, tempRel = tUnscaled / 255f;
            __result = new TreeGenInstance
            {
                // forest rules 1: forest trees with their crown base cleared (Height to first branches); shrubs and our Trees mod's shapes as they grow
                treeGen = openLand != null && !picker.Shrubs && OpenLandRules.RaisesBranches(v.Generator.Domain, openLand.ClearTrunkPercent) ? new CrownBase(treeGen, openLand.ClearTrunkPercent) : treeGen,
                // forest rules 1: the site trims a tree's size by at most 15 % (site rules 1 alone: up to half, shorter than Earth 1.0's)
                size = (v.MinSize + (float)rnd.NextDouble() * (v.MaxSize - v.MinSize) + sizeBonus)
                    * (picker.Shrubs ? 1f : openLand != null ? OpenLandRules.SizeFromProductivity(productivity) : Math.Max(MinProductivity, productivity)),
                vinesGrowthChance = 1.5f * vineRain * vineTemp + 0.5f * vineRain * Math.Clamp((vineTemp + 0.33f) / 1.33f, 0f, 1f),
                mossGrowthChance = (float)Math.Clamp(2.25 * rainRel - 0.5 + Math.Sqrt(tempRel) * 3.0 * Math.Max(-0.5, 0.5 - tempRel), 0, 1),
            };
            if (regional && gen.TraceTreeSelections)
                testSelections.AddOrUpdate((catalog.Geography.Code(site.Region) ?? "unmapped") + " " + v.Generator + " t" + tier, 1, (_, n) => n + 1);
            return false;
        }

        /// <summary>The site of the cell of the chunk's <see cref="SiteGrid"/> x <see cref="SiteGrid"/> grid this column lies in
        /// (computed once per chunk and thread; not Ok where the water table is off).</summary>
        static SiteNiche.Column ColumnSiteAt(IPassState.ICurrent gen, TerrainModel model, int x, int z)
        {
            long key = ((long)(x >> 5) << 32) | (uint)(z >> 5);
            if (siteCells == null || siteKey != key || siteModel != model.CacheId)
            {
                siteCells ??= new SiteNiche.Column[SiteGrid * SiteGrid];
                siteKey = key; siteModel = model.CacheId;
                var water = gen.WaterTable;
                siteReady = false;
                long t0 = TracePicks ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                try { siteReady = water != null && water.SiteGrid(x >> 5, z >> 5, SiteGrid, siteCells); }
                catch (Exception e)
                {
                    if (System.Threading.Interlocked.Increment(ref siteErrors) == 1) gen.Logger.Error("Earth trees: the column site failed; trees use the soil grid. {0}", e);
                }
                if (t0 != 0)   // timed from the start (the trace may have been switched on meanwhile)
                {
                    Interlocked.Increment(ref traceSiteGrids);
                    Interlocked.Add(ref traceSiteTicks, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
                }
            }
            if (!siteReady) return default;
            int cellSize = 32 / SiteGrid;
            return siteCells[((z & 31) / cellSize) * SiteGrid + (x & 31) / cellSize];
        }
        /// <summary>This world's binding says its first column-site failure (reset in <see cref="BeginBinding"/>).</summary>
        static int siteErrors;

        /// <summary>(C-R2 of the Fable pass) The compiled pickers let go when the world closes (EarthWorldGen.Dispose): they held
        /// the closed world's tree catalogue and vanilla's variant arrays until the next world's trees loaded.</summary>
        internal static void ReleasePickers() => pickers = Array.Empty<PickerEntry>();

        /// <summary>From so many rules on a mod's missing trees are told as a number, not by name.</summary>
        const int MostRules = 5;

        /// <summary>The adapter's coverage report on vanilla's tree list (called by the host's LoadTrees bridge, which has
        /// released the pickers and found this world's catalogue).</summary>
        internal static void ReportCoverage(WgenTreeSupplier supplier, RegionalTreeCatalog catalog, ILogger logger)
        {
            try
            {
                var props = propsRef(supplier);
                var registered = props.TreeGens.Concat(props.ShrubGens).Where(v => v?.Generator != null).Select(v => v.Generator.ToString()).Distinct().ToHashSet();
                // (EA-0458) a mod may take nearly all trees of the game, or of another mod, out of the list: one line, not every name
                var gone = catalog.Rules.GroupBy(r => r.Provider).Where(g => g.Count() >= MostRules && 2 * g.Count(r => !r.Generators.Any(registered.Contains)) > g.Count()).ToDictionary(g => g.Key, g => (Gone: g.Count(r => !r.Generators.Any(registered.Contains)), All: g.Count()));
                // (a mod's rule names its range map first, which need not be a generator)
                var missing = catalog.Rules.Where(r => !gone.ContainsKey(r.Provider)).SelectMany(r => r.Provider != "vanilla" && r.Generators.Skip(1).Any(registered.Contains) ? r.Generators.Skip(1) : r.Generators).Where(g => !registered.Contains(g)).ToArray();
                var unknown = registered.Where(g => catalog.Find(g) == null).ToArray();
                logger.Notification("Earth tree adapter coverage: {0}/{1} registered natural generators mapped; {2} regional analogue rules.",
                    registered.Count - unknown.Length, registered.Count, catalog.Analogues.Count);
                if (gone.Count > 0) logger.Notification("Earth trees: most kinds of tree of these are not in this world's list, as a mod took them out or grows its own for them: {0}.", string.Join(", ", gone.Select(g => (g.Key == "vanilla" ? "the game" : g.Key) + " " + g.Value.Gone + " of " + g.Value.All)));
                if (missing.Length > 0) logger.Warning("Earth tree rules reference absent generators (provider may have changed): {0}", string.Join(", ", missing));
                if (unknown.Length > 0) logger.Warning("Earth has no geographic adapter for these generators; their provider rules remain active: {0}", string.Join(", ", unknown));
                foreach (string w in catalog.WarningsAmong(registered)) logger.Warning("Earth tree data: {0}", w);
            }
            catch (Exception e)
            {
                logger.Warning("Earth tree adapter coverage could not be checked: {0}", e.Message);
            }
        }

        public readonly struct Scope
        {
            internal readonly GenVegetationAndPatches Owner;
            internal readonly int X,Z;
            internal readonly bool Set;
            internal Scope(GenVegetationAndPatches owner,int x,int z,bool set) { Owner=owner;X=x;Z=z;Set=set; }
        }
        public static void ChunkPrefix(GenVegetationAndPatches __instance, [HarmonyArgument(0)] int chunkX, [HarmonyArgument(1)] int chunkZ, out Scope __state)
        {
            __state=new Scope(ctxOwner,ctxX,ctxZ,ctxSet);
            ctxOwner=__instance;
            ctxSet=true;
            ctxX=chunkX;
            ctxZ=chunkZ;
        }
        public static void ChunkFinalizer(Scope __state)
        {
            ctxOwner=__state.Owner; ctxX=__state.X; ctxZ=__state.Z; ctxSet=__state.Set;
        }

        /// <summary>
        /// The hooks are bound by PatchVanilla (its TreeSpecies feature: the pick, the tree and shrub scopes and the fields the pick
        /// reads, all or none). Before binding: a fresh session's selections and pickers. Never throws: a missing or changed game
        /// member leaves <see cref="Patched"/> false with the reason in <see cref="PatchError"/>, and the game keeps vanilla's
        /// species pick (without the scopes the pick prefix never acts: ctxSet stays false).
        /// </summary>
        internal static void BeginBinding()
        {
            testSelections.Clear();
            pickers = Array.Empty<PickerEntry>();
            // EA-0054 (review of step 2): a new world starts without the last one's trace and says its first site failure
            TracePicks = false; ResetTrace(); siteErrors = 0;
            Patched = false;
            PatchError = null;
            // a new binding (a new world in this process) says its first failure again (CR-E4)
            System.Threading.Interlocked.Exchange(ref failureLogged, 0);
        }

        internal static void Bound() { Patched = true; PatchError = null; }

        internal static void Unbound(string why) { Patched = false; PatchError = why; }
    }
}
