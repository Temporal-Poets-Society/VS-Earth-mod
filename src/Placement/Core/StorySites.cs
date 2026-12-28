using System;
using System.Collections.Generic;
using System.Linq;

namespace EarthMap.Core
{
    /// <summary>
    /// Where a new world's story locations stand (decision 0016), one after the other: each on suitable land at about vanilla's
    /// distance from spawn and from its parent. The game's side of it is StoryPlacer.
    /// </summary>
    public sealed class StorySites
    {
        /// <summary>What ground a building asks for: Even is FlatLocal at any height, the last resort of both FlatLocal and Hill.</summary>
        public enum Kind { Underground, FlatLocal, Hill, Dry, Even }

        /// <summary>The levelled pad's blend beyond a building at most, in blocks: a site keeps it on the map and off rivers.</summary>
        internal const double MaxPadBlend = 96;
        /// <summary>The share of vanilla's distance from spawn and from its parent a site keeps at least. The smaller shares are
        /// for land that has no room for the first, such as New Zealand (EA-0446): a place nearer by on the same land is better
        /// than one over the sea.</summary>
        static readonly double[] DistanceShares = { 0.75, 0.5, 0.25 };
        /// <summary>Widening passes round vanilla's offset: the search radius, twice and four times it.</summary>
        const int Passes = 3;
        /// <summary>Beyond them the search is for any land at all, on a grid of this many steps from its middle to its edge:
        /// 375 blocks at first, which finds an island of a few hundred blocks.</summary>
        const int FarSteps = 64;

        readonly TerrainModel model;
        readonly double mapX, mapZ, spawnX, spawnZ, radius;
        readonly List<(double x, double z, double r)> taken = new();

        public StorySites(TerrainModel model, double mapX, double mapZ, double spawnX, double spawnZ, double searchRadius)
        {
            this.model = model;
            this.mapX = mapX;
            this.mapZ = mapZ;
            this.spawnX = spawnX;
            this.spawnZ = spawnZ;
            radius = searchRadius;
        }

        /// <summary>A place found. Share is the part of vanilla's distances it was held to, Far whether it is beyond every pass.</summary>
        public sealed class Site
        {
            public double X, Z, Score, Share;
            public Kind Kind;
            public bool Far;
        }

        /// <summary>Later sites keep clear of this one.</summary>
        public void Take(double x, double z, double r) => taken.Add((x, z, r));

        /// <summary>
        /// The best place for a building of this radius and relief: vanilla's own spot (x, z), its parent's place here, vanilla's
        /// offset (vx, vz) from the parent and its distance from spawn. Null only when the map has no land for it.
        /// </summary>
        public Site Find(Kind kind, int r, int relief, double x, double z, double parentX, double parentZ, double vx, double vz, double fromSpawn)
        {
            double fromParent = Math.Sqrt(vx * vx + vz * vz);
            foreach (double share in DistanceShares)
            {
                var site = Around(share);
                if (site == null) continue;
                site.Share = share;
                return site;
            }
            // any land, the nearest to the parent's place; a small map may have it only closer to spawn than all shares allow
            double all = Math.Sqrt(mapX * mapX + mapZ * mapZ);
            foreach (double share in DistanceShares.Append(0))
            {
                for (double reach = radius * (1 << Passes), last = 0; last < all; last = reach, reach *= 2)
                {
                    var site = Search(parentX, parentZ, r, Kinds(kind)[^1], relief, reach, Math.Max(Step(r), reach / FarSteps), Away(share));
                    if (site == null) continue;
                    site.Share = share;
                    site.Far = true;
                    return site;
                }
            }
            return null;

            // each site stays at least most of vanilla's distance from spawn and from its parent: free mirrors and the search
            // around them could otherwise fold the chain back (a Lisbon spawn got the village 615 blocks away, vanilla's was
            // 14 000)
            List<(double x, double z, double min)> Away(double share) => new() { (spawnX, spawnZ, share * fromSpawn), (parentX, parentZ, share * fromParent) };

            Site Around(double share)
            {
                var away = Away(share);
                Site best = null;
                if (kind == Kind.Dry)
                {
                    // vanilla's own spot when it is dry land, else the nearest dry land around it
                    best = Search(x, z, r, kind, relief, 0, Step(r), away);
                    for (double reach = 256; best == null && reach <= 4 * radius; reach *= 2)
                        best = Search(x, z, r, kind, relief, reach, Step(r), away);
                }
                // the mirror images that keep the distance floor from spawn (when none does, the farthest one)
                var targets = new List<(double x, double z)>();
                foreach (int sx in new[] { 1, -1 })
                    foreach (int sz in new[] { 1, -1 })
                        targets.Add((parentX + sx * vx, parentZ + sz * vz));
                double SpawnDist((double x, double z) t) => Math.Sqrt(Math.Pow(t.x - spawnX, 2) + Math.Pow(t.z - spawnZ, 2));
                double farthest = targets.Max(SpawnDist);
                targets = targets.Where(t => SpawnDist(t) >= Math.Min(share * fromSpawn, farthest)).ToList();
                // three widening passes: radius, 2x, 4x; a hill that finds no hilly site settles for an even one, and both for
                // even ground high up where there is no lowland (the American west, EA-0446); the devastation area searches here
                // only when its vanilla spot has no dry land near it (open sea)
                foreach (var tryKind in Kinds(kind))
                {
                    double reach = radius;
                    for (int pass = 0; pass < Passes && best == null; pass++, reach *= 2)
                    {
                        foreach (var t in targets)
                        {
                            var site = Search(t.x, t.z, r, tryKind, relief, reach, Step(r), away);
                            if (site != null && (best == null || site.Score < best.Score)) best = site;
                        }
                    }
                    if (best != null) break;
                }
                return best;
            }
        }

        static Kind[] Kinds(Kind kind) => kind switch
        {
            Kind.Hill => new[] { Kind.Hill, Kind.FlatLocal, Kind.Even },
            Kind.FlatLocal => new[] { Kind.FlatLocal, Kind.Even },
            _ => new[] { kind },
        };

        static double Step(int r) => Math.Max(96, r / 3.0);

        Site Search(double tx, double tz, int r, Kind kind, int relief, double reach, double step, List<(double x, double z, double min)> away)
        {
            // the candidates in grid order (rows north to south, each west to east), without those too close to a placed
            // site or a kept-away place, or whose site would leave the map (a map shorter than the Earth crops it)
            var candidates = new List<(double X, double Z, double D)>();
            for (double dz = -reach; dz <= reach; dz += step)
            {
                for (double dx = -reach; dx <= reach; dx += step)
                {
                    double d = Math.Sqrt(dx * dx + dz * dz);
                    if (d > reach) continue;
                    double x = tx + dx, z = tz + dz;
                    bool clash = false;
                    foreach (var t in taken)
                    {
                        if (Math.Sqrt((x - t.x) * (x - t.x) + (z - t.z) * (z - t.z)) < r + t.r + 300) { clash = true; break; }
                    }
                    if (clash) continue;
                    foreach (var a in away)
                    {
                        if (Math.Sqrt((x - a.x) * (x - a.x) + (z - a.z) * (z - a.z)) < a.min) { clash = true; break; }
                    }
                    if (clash) continue;
                    double edge = r + MaxPadBlend + 64;
                    if (x < edge || z < edge || x > mapX - edge || z > mapZ - edge) continue;
                    candidates.Add((x, z, d));
                }
            }
            // each candidate's ground on several cores (ParallelWork, from 2.0.0-rc.4; up to a few thousand candidates of 33 to
            // 81 columns a search): every worker reads the heights this thread reads (FineElevation.BuiltInOnly is per thread:
            // the caller's switch is set on each worker and the worker's own put back), then the best is picked in grid order,
            // the first of equal scores winning, as the single loop did
            var found = new (bool Ok, double Score)[candidates.Count];
            bool builtInOnly = FineElevation.BuiltInOnly;
            ParallelWork.For(candidates.Count,
                () => { bool own = FineElevation.BuiltInOnly; FineElevation.BuiltInOnly = builtInOnly; return own; },
                (i, own) =>
                {
                    var (x, z, _) = candidates[i];
                    bool ok = Evaluate(model, x, z, r, kind, relief, out double score);
                    found[i] = (ok, score);
                },
                own => FineElevation.BuiltInOnly = own);
            Site best = null;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (!found[i].Ok) continue;
                double score = found[i].Score;
                if (reach > 0) score += 25 * candidates[i].D / reach;
                if (best == null || score < best.Score) best = new Site { X = candidates[i].X, Z = candidates[i].Z, Score = score, Kind = kind };
            }
            return best;
        }

        static readonly (double f, int n)[] Rings = { (0, 1), (0.5, 8), (1.0, 12), (1.0, 12) };

        /// <summary>The mean column top over <see cref="Evaluate"/>'s rings, read with <paramref name="builtInOnly"/> as this
        /// thread's switch (the world's own heights when false: this thread may then wait for a GLO-90 tile as chunk generation
        /// does, so that the pad's height doesn't depend on which tiles happen to be here or on what the thread did before, CR-D1).</summary>
        internal static double GroundMean(TerrainModel model, double x, double z, int r, bool builtInOnly)
        {
            bool was = FineElevation.BuiltInOnly, fetch = FineElevation.FetchAllowed;
            FineElevation.BuiltInOnly = builtInOnly;
            if (!builtInOnly) FineElevation.FetchAllowed = true;
            try
            {
                double sum = 0;
                int count = 0;
                for (int k = 0; k < Rings.Length; k++)
                {
                    double rr = Rings[k].f * r + (k == 3 ? 64 : 0);
                    int n = Rings[k].n;
                    for (int i = 0; i < n; i++)
                    {
                        double a = 2 * Math.PI * (i + 0.5 * k) / n;
                        sum += model.GetColumn(x + rr * Math.Cos(a), z + rr * Math.Sin(a)).Top;
                        count++;
                    }
                }
                return sum / count;
            }
            finally
            {
                FineElevation.BuiltInOnly = was;
                FineElevation.FetchAllowed = fetch;
            }
        }

        static bool Evaluate(TerrainModel model, double x, double z, int r, Kind kind, int relief, out double score)
        {
            score = 0;
            var g = model.Geometry.ToGeo(x, z);
            if (g.InGutter || Math.Abs(g.Lat) > MaxSiteLatitude || model.Geometry.DistToRingEnd(x) < RingEndClearance + r) return false;
            int sea = model.SeaLevel;
            int min = int.MaxValue, max = int.MinValue, count = 0;
            double sum = 0;
            for (int k = 0; k < Rings.Length; k++)
            {
                double rr = Rings[k].f * r + (k == 3 ? 64 : 0);
                int n = Rings[k].n;
                for (int i = 0; i < n; i++)
                {
                    double a = 2 * Math.PI * (i + 0.5 * k) / n;
                    var c = model.GetColumn(x + rr * Math.Cos(a), z + rr * Math.Sin(a));
                    if (c.Water != TerrainColumns.WaterNone || c.Gutter || c.IceBottom <= c.Top) return false;
                    min = Math.Min(min, c.Top);
                    max = Math.Max(max, c.Top);
                    sum += c.Top;
                    count++;
                }
            }
            double mean = sum / count;
            // a flattened site must not touch a river anywhere in its blend zone (it would dam the river with a cliff:
            // the treasure hunter's site cut the Rhine at Düsseldorf)
            if (kind != Kind.Underground && model.Rivers != null)
            {
                double zone = r + MaxPadBlend + RiverZoneMargin;
                if (model.Rivers.DistanceToWater(x, z, zone) < zone) return false;
            }
            int range = max - min;
            switch (kind)
            {
                case Kind.Underground:
                    if (min < sea + UndergroundMinAboveSea) return false;
                    score = range * UndergroundRangeWeight + Math.Abs(mean - (sea + UndergroundMeanAboveSea)) * UndergroundMeanWeight;
                    return true;
                case Kind.Dry:
                    // any dry land will do (the pad levels the building's footprint); evener is a little better
                    score = range * DryRangeWeight;
                    return true;
                case Kind.Hill:
                    if (max > sea + HillFlatMaxAboveSea || min < sea) return false;
                    // hills around it about as high as the building's own, so it looks like one more of them
                    double hills = Hills(model, x, z, r, mean);
                    if (hills < HillsMinShare * relief) return false;
                    score = range * HillRangeWeight + Math.Abs(hills - HillsTargetShare * relief);
                    return true;
                case Kind.Even:
                    if (min < sea) return false;
                    score = range * FlatRangeWeight;
                    return true;
                default:
                    if (max > sea + HillFlatMaxAboveSea || min < sea) return false;
                    score = range * FlatRangeWeight + (mean - sea) * FlatHeightWeight;
                    return true;
            }
        }

        /// <summary>How high the surroundings rise above a site: upper quartile of two rings at 1.6 and 2.4 site radii
        /// (water counts as no rise).</summary>
        static double Hills(TerrainModel model, double x, double z, int r, double mean)
        {
            var rises = new List<double>();
            foreach (double f in new[] { 1.6, 2.4 })
            {
                for (int i = 0; i < 24; i++)
                {
                    double a = 2 * Math.PI * (i + (f > 2 ? 0.5 : 0)) / 24;
                    var c = model.GetColumn(x + f * r * Math.Cos(a), z + f * r * Math.Sin(a));
                    rises.Add(c.Water != TerrainColumns.WaterNone ? 0 : c.Top - mean);
                }
            }
            rises.Sort();
            return rises[3 * rises.Count / 4];
        }

        // sites: latitude (degrees), clearance from the ring's end beyond the radius, river margin beyond radius and largest blend
        const int MaxSiteLatitude = 70, RingEndClearance = 3000, RiverZoneMargin = 12;
        // underground: lowest ground and target mean above sea; hill and flat: highest ground above sea (none below it)
        const int UndergroundMinAboveSea = 6, UndergroundMeanAboveSea = 25, HillFlatMaxAboveSea = 45;
        // scores (lower is better): range weights, distance from the underground mean, flat height; hills' share of the relief
        const double UndergroundRangeWeight = 0.3, UndergroundMeanWeight = 0.2, DryRangeWeight = 0.5, HillRangeWeight = 1.5,
            FlatRangeWeight = 1.5, FlatHeightWeight = 0.3, HillsMinShare = 0.4, HillsTargetShare = 0.7;
    }
}
