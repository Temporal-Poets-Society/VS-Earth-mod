using System;
using EarthMap.Core;

namespace EarthMap
{
    /// <summary>
    /// The rock of any column at any time, as the passes laid it (from the model, not the world's blocks): the ground column's
    /// blocks down to its hand-off, then the regional strata. World Map's ore heat maps (by reflection), the ore passes, the
    /// prospecting readings, the water table and the report ask here.
    /// </summary>
    sealed class RockQueries
    {
        readonly GeologySession s;
        public RockQueries(GeologySession session) { s = session; }

        /// <summary>One column as the passes made it; per thread, the last column asked (callers walk down one column at a time).</summary>
        internal sealed class Column
        {
            public int Session, Top = int.MinValue, StrataTop, Beds;
            public double X = double.NaN, Z = double.NaN;
            /// <summary>The regional profile below the ground (or the whole column), null where Earth leaves vanilla strata.</summary>
            public GeologyProfile Profile;
            public readonly int[] Bounds = new int[BedLayout.MaxBeds];
            /// <summary>Ground columns: the column lies in the ground grid; its blocks by depth below the top (0 = top).</summary>
            public bool Ground;
            /// <summary>Blocks from the top the ground column owns; below that, regional rock (hand-off) when Profile is set.</summary>
            public int GroundDepth;
            /// <summary>512 long (the top 512 blocks) before GenFixRules 4; from it as deep as the column (ER-20).</summary>
            public int[] GroundIds = new int[512];
            /// <summary>0060: the column's layer segments (ends, codes), the depth it owns (int.MaxValue unless it hands off), and
            /// the regional rock's age and evaporitic profile below a hand-off.</summary>
            public int Segs, Owned;
            public readonly int[] SegEnd = new int[GroundColumn.Max], SegCode = new int[GroundColumn.Max];
            public OreLayers.Age Age;
            public bool Evaporitic;
            /// <summary>Ore layers v5: the column lies in a real salt basin (OreLayers.InEvaporiteBasin).</summary>
            public bool SaltBasin;
        }
        [ThreadStatic] static Column column;

        /// <summary>
        /// The regional rock block the passes place at <paramref name="depth"/> below the terrain top <paramref name="top"/> (the
        /// height map), or 0 where Earth leaves vanilla strata (no regional profile, above the rock under glacier ice, outside
        /// Earth). Inside ground columns, the ground column's block down to its hand-off.
        /// </summary>
        public int RegionalRock(double x, double z, int depth, int top)
        {
            var c = At(x, z, top);
            int y = top - depth;
            if (c.Ground && depth < c.GroundDepth) return depth >= 0 && y >= 1 && depth < c.GroundIds.Length ? c.GroundIds[depth] : 0;
            if (c.Profile == null || y < 1 || y > c.StrataTop) return 0;
            return s.Blocks.Material[c.Profile.MaterialOf(StrataBed(c, y))];
        }

        /// <summary>The regional bed of block <paramref name="y"/> of the column (below its strata top).</summary>
        public int StrataBed(Column c, int y) => s.Rock.Beds.Bed(y, c.StrataTop, c.Bounds, c.Beds, 0);

        /// <summary>
        /// 0060: the layer code at <paramref name="depth"/> below the terrain top <paramref name="top"/> for a deposit about to
        /// replace <paramref name="hostBlock"/> there; <see cref="OreLayers.None"/> where ground columns do not own the column or
        /// ore layers are off. Same answer as the layer table, from the model.
        /// </summary>
        public int LayerCodeAt(double x, double z, int depth, int top, int hostBlock)
        {
            var layers = s.Layers;
            if (layers == null || depth < 0) return OreLayers.None;
            var c = At(x, z, top);
            if (!c.Ground || c.Segs == 0) return OreLayers.None;
            if (depth < c.Owned)
            {
                for (int i = 0; i < c.Segs; i++) if (depth < c.SegEnd[i]) return c.SegCode[i];
                return c.SegCode[c.Segs - 1];
            }
            return layers.Rules.RegionalCode(layers.RockName(hostBlock), c.Age, c.Evaporitic, c.SaltBasin);
        }

        /// <summary>The column at (<paramref name="x"/>, <paramref name="z"/>) under a top of <paramref name="top"/>.</summary>
        public Column At(double x, double z, int top)
        {
            var c = column ??= new Column();
            if (c.Session == s.Id && c.X == x && c.Z == z && c.Top == top) return c;
            c.Session = 0;
            var sample = s.SampleAt(x, z, out var geo);
            c.Profile = null;
            c.Ground = false; c.GroundDepth = 0; c.Segs = 0;
            // the terrain column, read once for both parts below (from the column store when its chunk is there; building it is
            // the expensive call)
            TerrainModel.Column tc = default;
            bool haveColumn = false;
            var ground = s.Ground;
            if (s.GroundOwns(sample, geo.Lat, geo.Lon))
            {
                tc = ColumnStore.Near(s.Model, x, z); haveColumn = true;
                if (tc.IceBottom > tc.Top)
                {
                    // ER-20: the whole ground column, not its top 512 blocks (a column whose top is above y 512 owns everything
                    // down to y 1, as EarthGround.Write places it)
                    if (c.GroundIds.Length < top + 1) c.GroundIds = new int[top + 1];
                    Array.Clear(c.GroundIds);
                    var surface = GroundPass.SurfaceOf(tc);
                    var gs = s.GroundPass.Place(geo.Lat, geo.Lon, x, z, tc, surface, sample.HasRegionalBedrock);
                    c.GroundDepth = ground.Column(gs, surface, c.GroundIds.AsSpan(), Math.Max(0, top), out var built);
                    c.Ground = true;
                    var layers = s.Layers;
                    if (layers != null)
                    {
                        c.Segs = built.Segments;
                        c.SaltBasin = layers.Rules.InEvaporiteBasin(geo.Lat, geo.Lon);
                        for (int i = 0; i < c.Segs; i++) { c.SegEnd[i] = built.SegEnd[i]; c.SegCode[i] = layers.Rules.CodeOf(built, i, c.SaltBasin); }
                        c.Owned = built.HandOff ? built.Depth : int.MaxValue;
                        c.Age = layers.Rules.AgeOfEra(gs.Era);
                        c.Evaporitic = sample.HasRegionalBedrock && layers.Rules.IsEvaporiteProfile(sample.Profile?.Id);
                    }
                }
            }
            if ((!c.Ground || c.GroundDepth < Math.Max(0, top)) && sample.HasRegionalBedrock)
            {
                if (!haveColumn) tc = ColumnStore.Near(s.Model, x, z);
                int strataTop = Math.Min(Math.Min(top, tc.IceBottom - 1), s.MapTop);
                if (strataTop >= 1)
                {
                    c.Profile = sample.Profile; c.StrataTop = strataTop;
                    c.Beds = s.Rock.Beds.Column(sample.Profile, strataTop, x, z, geo.Lat, geo.Lon, c.Bounds);
                }
            }
            c.X = x; c.Z = z; c.Top = top; c.Session = s.Id;
            return c;
        }
    }
}
