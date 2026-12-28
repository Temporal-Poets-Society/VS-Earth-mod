using System;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace EarthMap
{
    /// <summary>
    /// The game side of ground columns (decision 0076): what the terrain and the climate know about a column
    /// (<see cref="Place"/>), the ground pass that rewrites every column inside the ground grid after the cover pass, the
    /// layer tables of ore-layer worlds (0060), and single columns for the water table and the queries.
    /// </summary>
    sealed class GroundPass
    {
        const int MinimumTop = 2, MinimumShoreRiseBlocks = 0, MaximumShoreRiseBlocks = 8, MetresPerDegree = 111320;
        internal interface ISession
        {
            int Id { get; }
            TerrainModel Model { get; }
            RockBlocks Blocks { get; }
            RockWorld Rock { get; }
            EarthGround Ground { get; }
            int GroundRules { get; }
            GroundHostColumns.IRecorder Recorder { get; }
            GeologySample SampleAt(double x, double z, out EarthGeometry.GeoPos original);
            bool GroundOwns(in GeologySample s, double lat, double lon);
            ChunkSamples Columns(int chunkX, int chunkZ);
        }

        readonly ISession s;
        readonly System.Func<int, int, bool> craterCarves;
        public GroundPass(ISession session, System.Func<int, int, bool> craterCarves) { s = session; this.craterCarves = craterCarves; }
        EarthGround Ground => s.Ground;

        public void Apply(IChunkColumnGenerateRequest request, ChunkSamples cols)
        {
            var table = s.Recorder?.Store.Begin(request.ChunkX, request.ChunkZ);
            Run(request.Chunks, request.ChunkX, request.ChunkZ, cols, true, table);
            if (table != null) s.Recorder.Store.Keep(table);
        }

        /// <summary>0060: the layer table of a chunk column whose ground pass ran in an earlier session.</summary>
        public bool RebuildLayerTable(IServerChunk[] chunks, int chunkX, int chunkZ, GroundHostColumns.Table table)
        {
            if (Ground == null) return false;
            Run(chunks, chunkX, chunkZ, s.Columns(chunkX, chunkZ), false, table);
            return true;
        }

        /// <summary>Builds every ground column of a chunk column; <paramref name="write"/>: rewrites its blocks (the ground pass).
        /// Records the columns' layers in <paramref name="table"/> when given (0060).</summary>
        void Run(IServerChunk[] chunks, int chunkX, int chunkZ, ChunkSamples cols, bool write, GroundHostColumns.Table table)
        {
            var map = chunks[0].MapChunk;
            int cx = chunkX * 32, cz = chunkZ * 32, maxY = chunks.Length * 32 - 1;
            // ore layers 6 (EA-0294): the ground pass keeps its view for a rebuild, which reads it when it is there
            var seen = table != null && s.Recorder.KeepsGroundInputs ? write ? new ushort[1024] : GroundSeen.Read(map) : null;
            bool replay = !write && seen != null;
            for (int z = 0; z < 32; z++) for (int x = 0; x < 32; x++)
            {
                int k = z * 32 + x;
                double lat = cols.Lat[k], lon = cols.Lon[k];
                if (!s.GroundOwns(cols.Samples[k], lat, lon)) continue;
                var c = ColumnStore.At(s.Model, cx + x, cz + z);
                // (W-L3, code review 14 November 2026) a table rebuilt in a later session reads the height map after the volcano
                // craters lowered it; the ground pass saw the terrain's own top there, which craters only ever lower. Elsewhere the
                // height map is what the ground pass saw: vanilla's caves (Terrain pass, before it) lower it at their mouths, and
                // the rebuild must read that too (Fable's review of ae8e89d).
                int hm = map.WorldGenTerrainHeightMap[k];
                int top = replay ? GroundSeen.Top(seen[k]) : Math.Min(!write && craterCarves(cx + x, cz + z) ? Math.Max(hm, c.Top) : hm, maxY);
                if (top < MinimumTop) continue;
                if (c.IceBottom <= c.Top) continue; // glacier ice keeps the strata below it
                // the pass reads the water from the chunk; the queries (SurfaceOf) from the terrain model
                bool water = replay ? GroundSeen.Water(seen[k]) : top + 1 <= maxY && chunks[(top + 1) / 32].Data.GetFluid((((top + 1) % 32) * 32 + z) * 32 + x) != 0;
                if (write && seen != null) seen[k] = GroundSeen.Pack(top, water);
                var surface = water ? (c.River ? GroundSurface.RiverBed : GroundSurface.Water) : c.Beach ? GroundSurface.Beach : GroundSurface.Land;
                var sample = Place(lat, lon, cx + x, cz + z, c, surface, cols.Samples[k].HasRegionalBedrock);
                var col = write ? Ground.Write(chunks, x, z, top, surface, sample) : Ground.Build(sample, surface);
                if (table != null) s.Recorder.Record(table, k, top, col, sample.Era, cols.Samples[k].HasRegionalBedrock ? cols.Samples[k].Profile?.Id : null, lat, lon);
            }
            if (write && seen != null) GroundSeen.Write(map, seen);
        }

        /// <summary>The surface of a column as the terrain model has it (the queries; the pass reads the chunk's water).</summary>
        public static GroundSurface SurfaceOf(in TerrainModel.Column c)
            => c.River ? GroundSurface.RiverBed : c.Water != TerrainColumns.WaterNone ? GroundSurface.Water : c.Beach ? GroundSurface.Beach : GroundSurface.Land;

        /// <summary>The ground sample with what the terrain knows about the place (elevation, lake or sea, river valley, shore),
        /// the climate the world's soil and ground rules read, the relief around it, and whether regional geology maps rock here.</summary>
        public GroundSample Place(double lat, double lon, double wx, double wz, in TerrainModel.Column c, GroundSurface surface, bool regionalRock)
        {
            var model = s.Model;
            var place = new GroundPlace{Elevation=c.Elev,Surface=surface,Lake=c.Water is 2 or 3,NearRiver=c.NearRiver||c.River,RegionalRock=regionalRock,Shore=c.Shore,ShoreRiseBlocks=c.Beach&&c.Shore!=0?Math.Clamp(c.Top-(c.NearLakeTop>=0?c.NearLakeTop:model.SeaLevel-1),MinimumShoreRiseBlocks,MaximumShoreRiseBlocks):0,ShoreRules=model.ShoreRules,Reach=ReachOf(c)};
            // 0048 soil rules 2: real deserts carry no topsoil; a river's green belt is counted in as the climate map has it
            place.GroundRules = s.GroundRules;
            EarthData.ClimateSample cs = default; bool sampled = false;
            // (EA-0062) the yearly mean at the place's own height, for rules such as warm karst's terra rossa
            if (surface != GroundSurface.Water)
            {
                cs = model.Data.SampleClimate(lat, lon); sampled = true;
                place.HasTemperature = !double.IsNaN(cs.TMean);
                double lapse = model.LapseOf(c.Elev, ClimateSampler.SeaLevelFloor);
                place.TMean = cs.TMean - lapse;
                place.TCold = cs.TCold - lapse;
            }
            if (surface == GroundSurface.Land)
            {
                if (!sampled) cs = model.Data.SampleClimate(lat, lon);
                place.Arid = AridGround.At(model, wx, wz, cs, out _);
                // soil rules 3: the natural flood of a river with dry-season water keeps its soil (FloodplainGrid), wind-blown
                // sand excepted (RecipeCover.WindSand, once the cover is known)
                // (flood green rules 4: and the belt where it ends)
                place.Floodplain = place.Arid && (model.FloodEdge is { } edge ? edge.SoilAt(wx, wz, edge.Distance(wx, wz, c.Top)) != FloodEdge.Soil.None
                    : model.Floodplains?.Floods(lat, lon, c.Elev) == true);
            }
            if (Ground.Model.ReliefRadiusMetres > 0)
            {
                int bx = (int)Math.Floor(wx), bz = (int)Math.Floor(wz);
                var r = ReliefFor(Math.DivRem(bx, 32, out int rx) - (rx < 0 ? 1 : 0), Math.DivRem(bz, 32, out int rz) - (rz < 0 ? 1 : 0));
                int k = ((bz % 32 + 32) % 32) * 32 + (bx % 32 + 32) % 32;
                place.HasRelief = !double.IsNaN(r.Mean[k]);
                place.Relief = c.Elev - r.Mean[k]; place.Slope = r.Slope[k]; place.ReliefNorm = r.Norm[k];
            }
            // ground rules 3's peat odds on dry land: GLWD's peatland in the 0.1° cell (decision 0108, EA-0176)
            if (GroundColumnFacts.Events(s.GroundRules) && surface == GroundSurface.Land && model.Wetlands != null)
                place.PeatShare = model.Wetlands.PeatlandShare(lat, lon);
            return Ground.Model.At(lat, lon, place);
        }

        /// <summary>A river column's reach from the terrain's flags (ground rules 3's river bed): slack in still water, rapid in
        /// rapids reaches, chutes, steps and falls, else flowing; Unknown off a river.</summary>
        static ReachWater ReachOf(in TerrainModel.Column c)
            => !c.River ? ReachWater.Unknown : c.Still ? ReachWater.Slack : c.Rapid || c.RapidsReach || c.Fall > 0 ? ReachWater.Rapid : ReachWater.Flowing;

        /// <summary>Mean ground around each column of a chunk and its slope (GroundRelief), once per chunk and thread. Metres per
        /// block from the chunk's corner, whichever column asks first, so the ground pass and later readings agree.</summary>
        sealed class Relief { const int ColumnCount = 1024; public int Session, ChunkX, ChunkZ; public readonly double[] Mean = new double[ColumnCount], Slope = new double[ColumnCount], Norm = new double[ColumnCount]; }
        [ThreadStatic] static Relief relief;
        Relief ReliefFor(int chunkX, int chunkZ)
        {
            var r = relief ??= new Relief();
            if (r.Session == s.Id && r.ChunkX == chunkX && r.ChunkZ == chunkZ) return r;
            r.Session = 0;
            var model = s.Model;
            var geometry = model.Geometry;
            double lat = geometry.ToGeo(chunkX * 32, chunkZ * 32).Lat;
            double mz = model.MetresPerBlock, mx = Math.Max(1e-3, MetresPerDegree * Math.Cos(lat * Math.PI / 180) / geometry.BlocksPerDegreeX);
            GroundRelief.Field(chunkX * 32, chunkZ * 32, 32, (x, z) => ColumnStore.Near(model, x, z).Elev, mx, mz, Ground.Model.ReliefRadiusMetres, r.Mean, r.Slope, Ground.Model.ReliefWeight, r.Norm);
            r.ChunkX = chunkX; r.ChunkZ = chunkZ; r.Session = s.Id;
            return r;
        }

        /// <summary>Water table (decision 0059): the ground column at a position built into <paramref name="col"/>, with its
        /// sample. False where ground columns do not own the ground (off, outside Earth, under glacier ice).</summary>
        public bool ColumnAt(double x, double z, GroundColumn col, out GroundSample sample)
        {
            sample = default;
            if (Ground == null) return false;
            var g = s.SampleAt(x, z, out var geo);
            if (!s.GroundOwns(g, geo.Lat, geo.Lon)) return false;
            var tc = ColumnStore.Near(s.Model, x, z);
            if (tc.IceBottom <= tc.Top) return false;
            var surface = SurfaceOf(tc);
            sample = Place(geo.Lat, geo.Lon, x, z, tc, surface, g.HasRegionalBedrock);
            Ground.Model.Build(sample, surface, col);
            return true;
        }

        /// <summary>Whether ground columns own this column's ground (and its beach sand).</summary>
        public bool Covers(double x, double z)
        {
            if (Ground == null) return false;
            var g = s.Model.Geometry.ToGeo(x, z);
            return !g.InGutter && !g.BeyondPole && Ground.Covers(g.Lat, g.Lon);
        }
    }
}
