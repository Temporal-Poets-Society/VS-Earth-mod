using System;
using System.Collections.Generic;
using EarthMap.Core;
using HarmonyLib;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;
using IMapChunk = Vintagestory.API.Common.IMapChunk;

namespace EarthMap
{
    /// <summary>
    /// Vanilla's water features in Earth worlds: the known hot springs marked for vanilla's hot spring generator (a terrain
    /// pass handler), and the guards on vanilla's ponds, springs and mountain-side streams (patches bound by PatchVanilla):
    /// none from frozen rock or a volcano's crater, ponds only in the mapped wetlands (pond rules), springs in cave walls only
    /// (springs rules). Each lets vanilla be while Earth is inactive.
    /// </summary>
    static class SpringsAndPonds
    {
        /// <summary>The cave radius a known hot spring is marked with: vanilla's GenHotSprings makes a pool of sludgy gravel and
        /// bacterial mats twice as wide (16 blocks across) with boiling water in its middle few blocks.</summary>
        const double KnownSpringRadius = 4;
        // Known springs keep 4 radii apart (vanilla's pool is twice as wide); a pond needs a warmest month of 0.5 °C at its
        // height and no reserved terrain within 16 blocks.
        const int SpringApartRadii = 4, PondReserveBlocks = 16;
        const double PondMinWarmC = 0.5;

        /// <summary>
        /// Geothermal rules 1: the only hot springs are the known ones (Core.Geothermal: OpenStreetMap's and GeoNames' hot
        /// springs and geysers). Each is marked in its chunk for vanilla's hot spring generator, as vanilla's caves mark theirs
        /// (map chunk moddata "hotspringlocations", read by GenHotSprings in the next pass); one that would overlap a pool
        /// already marked in the chunk is left out (at coarse scales a chunk holds whole spring fields). Vanilla still decides
        /// whether the ground takes one: dry land above sea level, less than 4 blocks of relief across the pool, no structure
        /// there. The place is the site's own (Geometry.FromGeo), not moved with a companion's expanded landscape.
        /// With roads rules 3 (<paramref name="keptOff"/>: the pool's centre and radius in blocks) no spring, known or
        /// vanilla's, whose pool comes near a road (EA-0235). From geothermal rules 6 a spring whose ground vanilla would
        /// refuse gets a small pool nearby (<see cref="MarkWherePoolsFit"/>).
        /// </summary>
        internal static void KnownHotSprings(TerrainModel model, IChunkColumnGenerateRequest request, Func<double, double, double, bool> keptOff = null)
        {
            if (model == null) return;
            int x0 = request.ChunkX * 32, z0 = request.ChunkZ * 32;
            var geo = model.Geometry;
            double latA = geo.ToGeo(x0, z0).Lat, latB = geo.ToGeo(x0, z0 + 32).Lat;
            var mc = request.Chunks[0].MapChunk;
            Dictionary<Vec3i, HotSpringGenData> springs = null;
            bool removed = false;
            if (keptOff != null)
            {
                springs = mc.GetModdata<Dictionary<Vec3i, HotSpringGenData>>("hotspringlocations");
                if (springs != null)
                    foreach (var p in new List<Vec3i>(springs.Keys))
                        if (keptOff(x0 + p.X + .5, z0 + p.Z + .5, PoolRadius(springs[p].horRadius))) removed |= springs.Remove(p);
            }
            int apart = (int)(SpringApartRadii * KnownSpringRadius);
            var here = new List<(int X, int Z)>();
            foreach (var s in Geothermal.SpringsBetween(Math.Min(latA, latB), Math.Max(latA, latB), model.GeothermalRules))
            {
                geo.FromGeo(s.Lat, s.Lon, out double x, out double z);
                int lx = (int)Math.Floor(x) - x0, lz = (int)Math.Floor(z) - z0;
                if (lx >= 0 && lx < 32 && lz >= 0 && lz < 32) here.Add((lx, lz));
            }
            if (model.GeothermalRules >= Geothermal.PoolsWhereTheyFit) MarkWherePoolsFit(model, mc, x0, z0, here, ref springs, keptOff);
            else foreach (var (lx, lz) in here)
            {
                if (keptOff != null && keptOff(x0 + lx + .5, z0 + lz + .5, PoolRadius(KnownSpringRadius))) continue;
                springs ??= mc.GetModdata<Dictionary<Vec3i, HotSpringGenData>>("hotspringlocations") ?? new();
                bool overlaps = false;
                foreach (var p in springs.Keys) overlaps |= (p.X - lx) * (p.X - lx) + (p.Z - lz) * (p.Z - lz) < apart * apart;
                if (!overlaps) springs[new Vec3i(lx, mc.WorldGenTerrainHeightMap[lz * 32 + lx], lz)] = new HotSpringGenData { horRadius = KnownSpringRadius };
            }
            if (springs != null && (springs.Count > 0 || removed)) mc.SetModdata("hotspringlocations", springs);
        }

        /// <summary>
        /// Geothermal rules 6 (EA-0454): each of the chunk's springs is marked where <see cref="SpringPools.Place"/> puts its pool,
        /// up to <see cref="SpringPools.Reach"/> blocks away and so maybe beside the chunk (vanilla lays a chunk's pools up to a
        /// chunk past its edge). A spring within a wide pool's width of one that has its pool stays out, as before rules 6: at
        /// coarse scales a chunk holds whole spring fields. The ground is the chunk's own, holes of caves included, and Earth's
        /// columns beside it, whose chunks may not be made yet.
        /// </summary>
        static void MarkWherePoolsFit(TerrainModel model, IMapChunk mc, int x0, int z0, List<(int X, int Z)> here,
            ref Dictionary<Vec3i, HotSpringGenData> springs, Func<double, double, double, bool> keptOff)
        {
            if (here.Count == 0) return;
            springs ??= mc.GetModdata<Dictionary<Vec3i, HotSpringGenData>>("hotspringlocations") ?? new();
            var pools = new List<SpringPool>();
            foreach (var (p, d) in springs) pools.Add(new(p.X, p.Z, (int)Math.Ceiling(PoolRadius(d.horRadius))));
            var served = new List<(int X, int Z)>();
            int? Ground(int lx, int lz)
            {
                var c = ColumnStore.Near(model, x0 + lx, z0 + lz);
                if (c.Water != TerrainColumns.WaterNone) return null;
                return lx >= 0 && lx < 32 && lz >= 0 && lz < 32 ? mc.WorldGenTerrainHeightMap[lz * 32 + lx] : c.Top;
            }
            bool Free(SpringPool p)
            {
                foreach (var o in pools) if (p.Overlaps(o)) return false;
                return keptOff == null || !keptOff(x0 + p.X + .5, z0 + p.Z + .5, p.Radius);
            }
            const int apart = 2 * SpringPools.WideRadius;
            foreach (var (lx, lz) in here)
            {
                bool crowded = false;
                foreach (var o in served) crowded |= (o.X - lx) * (o.X - lx) + (o.Z - lz) * (o.Z - lz) < apart * apart;
                if (crowded || SpringPools.Place(lx, lz, Ground, model.SeaLevel, model.Vertical.MapHeight, Free) is not { } pool) continue;
                served.Add((lx, lz));
                pools.Add(pool);
                springs[new Vec3i(pool.X, Ground(pool.X, pool.Z) ?? 0, pool.Z)] = new HotSpringGenData { horRadius = MarkedRadius(pool.Radius) };
            }
        }

        /// <summary>Vanilla's GenHotSprings lays its pool out to twice the marked radius.</summary>
        static double PoolRadius(double horRadius) => 2 * horRadius;
        static double MarkedRadius(double poolRadius) => poolRadius / 2;

        /// <summary>
        /// Vanilla digs small ponds into the surface; none on the ice sheets or in the permanent snow (frozen ponds on top
        /// of Greenland's ice), nor in rivers, nor in a volcano's crater (geothermal rules 2). With pond rules 1
        /// a surface pond only where the mapped wetlands keep it (WetlandGrid.PondShare): elsewhere the hollows it would
        /// fill are the terrain's noise, not real ponds. Vanilla's ponds in caves start below the surface and stay.
        /// </summary>
        internal static bool PondGuard(int dx, int pondYPos, int dz, int chunkX, int chunkZ)
        {
            // Inside vanilla's generation pass, this thread may wait for a missing tile.
            using var fetch = Core.FineElevation.Generating();
            var w = WorldGenerationContext.Current;
            if (w == null) return true;
            var model = w.Model;
            double x = chunkX * 32 + dx, z = chunkZ * 32 + dz;
            if (model.IntersectsReservedTerrain(x - PondReserveBlocks, z - PondReserveBlocks, x + PondReserveBlocks, z + PondReserveBlocks)) return false;
            // Keep the pond and its gravel or sand shore off roads.
            if (w.KeepsPondOff(x, z)) return false;
            if (w.InCrater(chunkX * 32 + dx + .5, chunkZ * 32 + dz + .5)) return false;
            var c = ColumnStore.Near(model, x, z);
            if (c.IceBottom <= c.Top || c.River) return false;
            // vanilla's surface tries start a block above the rain height (Top + 1 on bare ground), its cave tries below Top
            if (model.PondRules >= 1)
            {
                if (pondYPos < c.Top) System.Threading.Interlocked.Increment(ref pondsInCaves);
                else if (model.PondRules >= EarthParams.PondRulesNone)
                {
                    System.Threading.Interlocked.Increment(ref pondsOutsideWetlands);
                    return false;
                }
                else
                {
                    var g0 = model.TerrainGeoAt(x, z);
                    double share = model.Wetlands?.PondShare(g0.Lat, g0.Lon) ?? 0;
                    if (!WetlandGrid.KeepsPond(share, w.Params.NoiseSeed, chunkX * 32 + dx, chunkZ * 32 + dz))
                    {
                        System.Threading.Interlocked.Increment(ref pondsOutsideWetlands);
                        return false;
                    }
                    System.Threading.Interlocked.Increment(ref pondsInWetlands);
                }
            }
            var g = model.TerrainGeoAt(x, z);
            double warm = model.Data.SampleClimate(g.Lat, g.Lon).TWarm - model.LapseOf(model.Vertical.Elevation(pondYPos), ClimateSampler.NoFloor);
            return warm >= PondMinWarmC;
        }

        static long pondsOutsideWetlands, pondsInWetlands, pondsInCaves;
        /// <summary>Vanilla's pond tries the pond rules saw since the server started (for the self-test): each try that reached
        /// the wetland check, not each pond placed (vanilla still needs a closed hollow).</summary>
        public static string PondReport() => string.Format("surface pond tries turned away (outside the mapped wetlands, or all with surface ponds off): {0}, " +
            "let through in the wetlands: {1}; cave pond tries left to vanilla: {2}", System.Threading.Interlocked.Read(ref pondsOutsideWetlands),
            System.Threading.Interlocked.Read(ref pondsInWetlands), System.Threading.Interlocked.Read(ref pondsInCaves));

        /// <summary>The random generator of vanilla's rivulets (GenRivulets.rnd, not public), bound by PatchVanilla with the
        /// spring guards (the guards replay its draws).</summary>
        internal static AccessTools.FieldRef<GenRivulets, LCGRandom> RivuletRandom;

        /// <summary>
        /// No water coming out of rock that is frozen all year (TerrainModel.FrozenAllYear). Vanilla only asks for -15 °C
        /// at sea level, which puts springs and rapids into Antarctica's and the Himalaya's cliffs.
        /// </summary>
        static bool FrozenRock(TerrainModel model, int x, int y, int z) => model.FrozenAllYear(x + .5, z + .5, y);

        /// <summary>
        /// Vanilla's springs in cliff faces and cave walls (GenRivulets.tryGenRivulet): the spot comes from the generator's
        /// random numbers, so the same draws are made here first; a frozen spot, or one in a volcano's crater, is
        /// skipped with those draws used up.
        /// No lava springs: open lava belongs to real volcanoes. Vanilla tries lava last in each chunk, so skipping its
        /// draws does not move water springs. Worlds made before geothermal rules 1 keep them.
        /// </summary>
        internal static bool SpringGuard(GenRivulets __instance, [HarmonyArgument(0)] IServerChunk[] chunks, [HarmonyArgument(1)] int chunkX,
            [HarmonyArgument(2)] int chunkZ, [HarmonyArgument(3)] float geoActivityYThreshold, [HarmonyArgument(4)] bool lava)
        {
            using var fetch = Core.FineElevation.Generating();
            var w = WorldGenerationContext.Current;
            if (w == null) return true;
            if (lava) return false;
            var rnd = RivuletRandom(__instance);
            int mapHeight = w.MapHeight;
            int low = (int)(TerraGenConfig.seaLevel * 1.1f), high = mapHeight - low;
            long seed = rnd.currentSeed;
            // Preserve vanilla's draw order so accepted springs stay in the same places.
            int lx = 1 + rnd.NextInt(30);
            int y = Math.Min(1 + rnd.NextInt(low) + rnd.NextInt(high) * rnd.NextInt(high), mapHeight - 2);
            int lz = 1 + rnd.NextInt(30);
            // Vanilla rejects this spot after the same draws; skip climate and crater lookups without changing its random state.
            if (y < geoActivityYThreshold && y <= chunks[0].MapChunk.WorldGenTerrainHeightMap[lz * 32 + lx]) return false;
            // Check neighbours too so an open cliff face cannot count as a cave wall.
            int rules = w.Params.SpringRules;
            if (rules >= EarthParams.SpringRulesCaves)
            {
                var hm = chunks[0].MapChunk.WorldGenTerrainHeightMap;
                int ground = Math.Min(Math.Min(hm[lz * 32 + lx], hm[lz * 32 + lx - 1]), Math.Min(hm[lz * 32 + lx + 1], Math.Min(hm[(lz - 1) * 32 + lx], hm[(lz + 1) * 32 + lx])));
                if (y >= ground - 2)
                {
                    System.Threading.Interlocked.Increment(ref springsAtSurface);
                    return false;
                }
            }
            // last: it works out the terrain's column at the spot, and most tries are above the ground
            if (FrozenRock(w.Model, chunkX * 32 + lx, y, chunkZ * 32 + lz) || w.InCrater(chunkX * 32 + lx + .5, chunkZ * 32 + lz + .5)) return false;
            rnd.currentSeed = seed;
            return true;
        }

        /// <summary>
        /// Vanilla's streams breaking out of mountain sides, 5 % of them rapids (GenRivulets.tryGenMountainSideRivers),
        /// skipped where the rock is frozen or in a crater like SpringGuard.
        /// </summary>
        internal static bool SideRiverGuard(GenRivulets __instance, [HarmonyArgument(0)] IServerChunk[] chunks, [HarmonyArgument(1)] int chunkX,
            [HarmonyArgument(2)] int chunkZ)
        {
            using var fetch = Core.FineElevation.Generating();
            var w = WorldGenerationContext.Current;
            if (w == null) return true;
            if (w.Params.SpringRules >= EarthParams.SpringRulesCaves)
            {
                System.Threading.Interlocked.Increment(ref sideStreamsSkipped);
                return false;
            }
            var rnd = RivuletRandom(__instance);
            long seed = rnd.currentSeed;
            int lx = 4 + rnd.NextInt(24), lz = 4 + rnd.NextInt(24);
            int y = chunks[0].MapChunk.WorldGenTerrainHeightMap[lz * 32 + lx] - 2;
            if (FrozenRock(w.Model, chunkX * 32 + lx, y, chunkZ * 32 + lz) || w.InCrater(chunkX * 32 + lx + .5, chunkZ * 32 + lz + .5)) return false;
            rnd.currentSeed = seed;
            return true;
        }

        static long springsAtSurface, sideStreamsSkipped;

        /// <summary>Resets counters for a new server so single-player sessions do not include earlier worlds.</summary>
        internal static void ResetCounters()
        {
            System.Threading.Interlocked.Exchange(ref pondsOutsideWetlands, 0);
            System.Threading.Interlocked.Exchange(ref pondsInWetlands, 0);
            System.Threading.Interlocked.Exchange(ref pondsInCaves, 0);
            System.Threading.Interlocked.Exchange(ref springsAtSurface, 0);
            System.Threading.Interlocked.Exchange(ref sideStreamsSkipped, 0);
        }

        /// <summary>Spring and mountain-side stream tries rejected since server start, for the self-test and shutdown log.
        /// Those at the surface count wherever they are, in frozen ground and craters too. Excludes springs vanilla rejects itself
        /// (under the activity line, at or below the ground).</summary>
        public static string SpringReport() => string.Format("springs at the surface turned away (also in frozen ground and craters, not counting vanilla's own refusals): {0}, mountain-side streams turned away: {1}",
            System.Threading.Interlocked.Read(ref springsAtSurface), System.Threading.Interlocked.Read(ref sideStreamsSkipped));
    }
}
