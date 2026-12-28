using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace EarthMap
{
    /// <summary>
    /// <c>/earth geology</c> (decision 0109, point 7): where a column's rock comes from (the warped map position, the source,
    /// the profile and province) and the column top down, each run of blocks with what laid it (the ground column's part,
    /// source and event; the regional strata's bed; vanilla's strata; the GUM cover) and its material by name, then what the
    /// world holds where it differs (later passes: deposits, ore layers, caves, volcanoes; preserved blocks). Then the clay,
    /// peat and salt setting.
    /// </summary>
    sealed class GeologyReport
    {
        readonly GeologySession s;
        public GeologyReport(GeologySession session) { s = session; }

        /// <summary>One run of the model's column: depths [From, To) below the top, what laid it, the material and its block.</summary>
        readonly struct Run
        {
            public readonly int From, To, Block;
            public readonly string Writer, Material;
            public Run(int from, int to, string writer, string material, int block) { From = from; To = to; Writer = writer; Material = material; Block = block; }
        }

        public string Describe(double x, double z)
        {
            // the block column under the position, as the passes read it (its corner: the smoothed bed boundaries and the
            // warp differ by a block between a column's corner and a point inside it)
            x = Math.Floor(x); z = Math.Floor(z);
            var c = s.Catalog;
            var sample = s.SampleAt(x, z, out var geo);
            var site = s.Rock.Site(x, z, out var column);
            // the top the passes wrote from: the chunk's height map where it is generated (the ground and strata passes read
            // it; carving can leave it a block off the terrain model's), else the model's
            int ix = (int)Math.Floor(x), iz = (int)Math.Floor(z);
            var heights = s.Api.World.BlockAccessor.GetMapChunkAtBlockPos(new BlockPos(ix, 0, iz))?.WorldGenTerrainHeightMap;
            int top = heights != null ? Math.Min(heights[(iz & 31) * 32 + (ix & 31)], s.MapTop) : column.Top;
            var sb = new StringBuilder();
            sb.AppendFormat(CultureInfo.InvariantCulture, "Earth geology v{0} at {1:0.0000}, {2:0.0000} (block {3:0}, {4:0}); surface y={5}.", c.Version, geo.Lat, geo.Lon, x, z, top);
            if (sample.OutsideEarth) return sb.Append(" Outside the Earth: vanilla strata.").ToString();
            var blended = s.Rock.Blended(x, z);
            double km = Distance(geo.Lat, geo.Lon, blended.Lat, blended.Lon);
            sb.AppendFormat(CultureInfo.InvariantCulture, "\nRock map: read {0:0.00} km away after the contact warp (half-width {1:0.#} blocks); {2}. Profile {3} ({4}){5}; GLiM class {6}, GUM class {7}{8}.",
                km, s.Rock.ContactWidth, sample.Source, sample.Profile.Id, sample.Profile.Label, sample.Province != null ? ", province " + sample.Province : "", sample.Lithology, sample.Sediment,
                sample.Filled ? "; the rock class borrowed from the nearest mapped cell" : "");
            var runs = Runs(x, z, top, sample, geo, column);
            sb.Append("\nColumn, top down (depth below the surface; what laid it: material):");
            foreach (var r in runs)
                sb.AppendFormat(CultureInfo.InvariantCulture, "\n  {0}-{1} (y {2}-{3}): {4}: {5}", r.From, r.To - 1, top - r.From, top - r.To + 1, r.Writer, r.Material);
            sb.Append(InWorld(x, z, top, runs));
            sb.AppendFormat(CultureInfo.InvariantCulture, "\nDeposits: peat factor {0:0.00}; clay: {1}; slope {2:0} m/km, wetness {3:0.00}; mapped surface salt {4}; salt kernel {5}. Missing salt evidence means unknown. Depths are synthesized, not borehole data. Rock proxies: {6}.",
                SurfaceDeposits.PeatFactor(sample, site), SurfaceDeposits.ClayInterpretation(sample, site), site.Slope, site.Wetness, sample.MappedSalt,
                c.SaltOccurrence(geo.Lat, geo.Lon)?.Id ?? "none", s.Blocks.Proxies);
            return sb.ToString();
        }

        /// <summary>The model's column as the passes lay it, in runs of one writer and material.</summary>
        List<Run> Runs(double x, double z, int top, in GeologySample sample, EarthGeometry.GeoPos geo, in TerrainModel.Column column)
        {
            var runs = new List<Run>();
            int depth = 0;
            if (column.IceBottom <= column.Top)
            {
                runs.Add(new Run(0, top - column.IceBottom + 1, "glacier ice (the terrain)", "ice", s.Blocks.GlacierIce));
                depth = top - column.IceBottom + 1;
            }
            else if (s.GroundOwns(sample, geo.Lat, geo.Lon))
                depth = GroundRuns(x, z, top, sample, geo, column, runs);
            else if (s.Rock.Cover.At(sample, (int)Math.Floor(x), (int)Math.Floor(z), top) is { Kind: not SurfaceCover.Kind.None } cover
                && column.Water == TerrainColumns.WaterNone && !column.Beach)
            {
                int below = SurfaceCover.Below(cover.Kind, () => s.Model.Data.SampleClimate(geo.Lat, geo.Lon).Precip);
                if (below > 0) runs.Add(new Run(0, below, "vanilla's soil pass", "soil", 0));
                runs.Add(new Run(below, below + cover.Blocks, "the GUM cover (GUM class " + sample.Sediment + (cover.Kind == SurfaceCover.Kind.Gravel ? ", a lens" : "") + ")",
                    cover.Kind == SurfaceCover.Kind.Sand ? "sand of the top rock" : "gravel of the top rock", 0));
                depth = below + cover.Blocks;
            }
            if (depth >= top) return runs;
            if (!sample.HasRegionalBedrock)
            {
                runs.Add(new Run(depth, top, "vanilla's strata (" + (sample.Profile.Id == GeologyProfile.CoveredId ? "unconsolidated cover, no rock mapped" : "no rock mapped") + ")", "vanilla rock", 0));
                return runs;
            }
            var q = s.Queries.At(x, z, top);
            if (q.Profile == null) { runs.Add(new Run(depth, top, "vanilla's strata (above the strata's top)", "vanilla rock", 0)); return runs; }
            var p = q.Profile;
            int from = Math.Max(depth, top - q.StrataTop);
            if (from > depth) runs.Add(new Run(depth, from, "vanilla's strata (above the strata's top)", "vanilla rock", 0));
            if (from >= top) return runs;
            int start = from, bed = s.Queries.StrataBed(q, top - from);
            for (int d = from + 1; d <= top; d++)
            {
                int b = d < top ? s.Queries.StrataBed(q, top - d) : -1;
                if (b == bed) continue;
                int m = p.MaterialOf(bed);
                string what = bed < p.Beds.Length ? $"regional strata, profile {p.Id} bed {bed + 1} of {p.Beds.Length}" : $"regional strata, profile {p.Id} basement";
                runs.Add(new Run(start, d, what, s.Catalog.Materials[m].Id, s.Blocks.Material[m]));
                start = d; bed = b;
            }
            return runs;
        }

        /// <summary>The ground column's segments; returns the depth it owns (the regional rock follows below a hand-off).</summary>
        int GroundRuns(double x, double z, int top, in GeologySample sample, EarthGeometry.GeoPos geo, in TerrainModel.Column column, List<Run> runs)
        {
            var surface = GroundPass.SurfaceOf(column);
            var gs = s.GroundPass.Place(geo.Lat, geo.Lon, x, z, column, surface, sample.HasRegionalBedrock);
            var col = s.Ground.Build(gs, surface);
            var model = s.Ground.Model;
            int from = 0;
            for (int i = 0; i < col.Segments && from < top; i++)
            {
                int to = (int)Math.Min(col.SegEnd[i], (long)top);
                int m = col.SegMaterial[i];
                string material = model.Materials[m];
                if (m == model.Topsoil && col.TopsoilFertility >= 0) material += " (" + GroundSoils.Fertility[col.TopsoilFertility] + ")";
                string ev = col.SegEvent[i] > 0 ? ", event " + (GroundEventKind)(col.SegEvent[i] - 1) : "";
                runs.Add(new Run(from, to, $"ground columns v{s.GroundRules}, {GroundColumn.PartNames[(int)col.SegPart[i]]} ({col.SegSource[i]}{ev})", material, s.Ground.MaterialBlock(m)));
                from = to;
            }
            return col.HandOff ? Math.Min(col.Depth, top) : top;
        }

        /// <summary>Where the world's blocks differ from the model's runs: what holds them, by the block's kind.</summary>
        string InWorld(double x, double z, int top, List<Run> runs)
        {
            var world = s.Api.World.BlockAccessor;
            int ix = (int)Math.Floor(x), iz = (int)Math.Floor(z);
            var preserve = new HashSet<string>(s.Catalog.Preserve, StringComparer.Ordinal);
            var other = new SortedDictionary<string, (int Count, int First, int Last)>(StringComparer.Ordinal);
            int read = 0;
            foreach (var r in runs)
            {
                if (r.Block <= 0) continue;
                for (int d = r.From; d < r.To; d++)
                {
                    int y = top - d;
                    if (y < 1) break;
                    var block = world.GetBlock(new BlockPos(ix, y, iz));
                    if (block == null) return "\nIn the world: this column is not loaded.";
                    read++;
                    if (block.Id == r.Block) continue;
                    string path = block.Code?.Path ?? "air";
                    string why = block.Id == 0 ? "air: a cave or a volcano's crater" : block.IsLiquid() ? "liquid: water or lava" : path.StartsWith("ore-", StringComparison.Ordinal) ? "ore: deposits or ore layers"
                        : preserve.Contains(path) ? "kept vanilla block (preserve list)" : "another pass";
                    string key = path + " (" + why + ")";
                    other[key] = other.TryGetValue(key, out var v) ? (v.Count + 1, v.First, d) : (1, d, d);
                }
            }
            if (read == 0) return "";
            if (other.Count == 0) return "\nIn the world: every block of the runs above as laid.";
            return "\nIn the world, other blocks: " + string.Join("; ", other.OrderByDescending(kv => kv.Value.Count).Take(8)
                .Select(kv => string.Format(CultureInfo.InvariantCulture, "{0} x{1} at depth {2}-{3}", kv.Key, kv.Value.Count, kv.Value.First, kv.Value.Last)));
        }

        static double Distance(double lat1, double lon1, double lat2, double lon2)
        {
            double dy = (lat2 - lat1) * SurfaceDeposits.KilometresPerDegree, dx = RegionalGeologyCatalog.WrapLongitude(lon2 - lon1) * SurfaceDeposits.KilometresPerDegree * Math.Cos((lat1 + lat2) * Math.PI / 360);
            return Math.Sqrt(dx * dx + dy * dy);
        }
    }
}
