using System;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace EarthMap
{
    /// <summary>
    /// The regional strata pass, after vanilla's rock strata (PatchVanilla's GeologyStrata): every rock block vanilla laid that
    /// is not preserved becomes the rules' bed at that height, from the terrain top (or below glacier ice) down to y 1, in the
    /// columns with regional bedrock; the map chunk's top rock follows. Bed layout per rules version: <see cref="BedLayout"/>.
    /// Vanilla's bauxite strata are preserved rock, or ordinary rock where the world says so (<see cref="GeologySession.StrataBauxite"/>:
    /// ground rules 2, real bauxite).
    /// </summary>
    sealed class StrataPass
    {
        readonly GeologySession s;
        public StrataPass(GeologySession session) { s = session; }

        /// <summary>The pass's state for the columns of one chunk, kept per thread; its profiles are cleared at the end of each
        /// pass (Fable's overview low 11, 14 November 2026: only numbers stay between chunks).</summary>
        sealed class Columns
        {
            public readonly int[] Top = new int[1024], Beds = new int[1024], Bed = new int[1024], Rock = new int[1024];
            public readonly bool[] TopFound = new bool[1024];
            /// <summary>Deep ocean rules 1 (EA-0182): the one rock of a deep-ocean column with regional bedrock (its top bed's), 0
            /// for a column with its beds.</summary>
            public readonly int[] Single = new int[1024];
            public readonly GeologyProfile[] Profile = new GeologyProfile[1024];
            public readonly int[] Bounds = new int[1024 * BedLayout.MaxBeds];
        }
        [ThreadStatic] static Columns columns;

        public void Apply(IChunkColumnGenerateRequest request)
        {
            var st = columns ??= new Columns();
            try { Apply(request, st); }
            finally { Array.Clear(st.Profile); }
        }

        void Apply(IChunkColumnGenerateRequest request, Columns st)
        {
            var chunks = request.Chunks;
            var map = chunks[0].MapChunk;
            var cols = s.Columns(request.ChunkX, request.ChunkZ);
            int cx = request.ChunkX * 32, cz = request.ChunkZ * 32, maxY = chunks.Length * 32 - 1;
            int deepRules = s.Params.DeepOceanRules;
            // each column's top, beds and bed boundaries first (reads only: Top looks at the column's own ice)
            bool everyColumn = true;
            int floor = int.MaxValue;
            for (int z = 0; z < 32; z++) for (int x = 0; x < 32; x++)
            {
                int k = z * 32 + x;
                st.Top[k] = 0;
                var sample = cols.Samples[k];
                if (!sample.HasRegionalBedrock) { everyColumn = false; continue; }
                int top = Top(chunks, map.WorldGenTerrainHeightMap[k], x, z, cx + x, cz + z, maxY);
                if (top < 1) { everyColumn = false; continue; }
                bool deepOcean = deepRules >= 1 && ColumnStore.At(s.Model, cx + x, cz + z) is var col && DeepOcean.Plain(deepRules, col.Water, col.Elev);
                LayOutBeds(st, k, sample.Profile, top, cx + x, cz + z, cols.Lat[k], cols.Lon[k], deepOcean);
                floor = Math.Min(floor, top);
            }
            // (EA-0113, the Fable pass's FP-30) where every column has regional bedrock, the layers below the lowest top go a
            // layer at a time: read, and where all 1024 blocks are rock to replace and their bed is one material, written with
            // one SetBlockBulk instead of 1024 writes. Above them, and in a chunk where a column has none, block by block. The
            // blocks written are the same: each column's beds, its top rock and the skips are worked out as column by column (a
            // bed's search runs forward from the last bed; its answer doesn't depend on where it starts as long as that isn't
            // past it), only in another order.
            int deep = everyColumn ? floor : 0;
            for (int k = 0; k < 1024; k++)
                if (st.Top[k] >= 1) for (int y = st.Top[k]; y > deep; y--) Block(chunks, map, st, k, y);
            for (int y = deep; y >= 1; y--) Layer(chunks, map, st, y);
        }

        /// <summary>
        /// (EA-0344) The same rock in one column of the prospecting pick's simulated chunks, over vanilla's strata there. The
        /// simulation holds rock up to the ground, so what is glacier ice in the world is emptied here; its map chunk is the
        /// world's own, whose top rock stays. Called on any thread, so the terrain column is looked up, never stored.
        /// </summary>
        public void PickColumn(IServerChunk[] chunks, int x, int z)
        {
            var map = chunks[0].MapChunk;
            int k = (z & 31) * 32 + (x & 31);
            int ground = Math.Min(map.WorldGenTerrainHeightMap[k], chunks.Length * 32 - 1);
            var column = ColumnStore.Near(s.Model, x, z);
            int top = Math.Min(ground, column.IceBottom - 1);
            for (int y = ground; y > top; y--) chunks[y / 32].Data.SetBlockUnsafe((y % 32) * 1024 + k, 0);
            var sample = s.SampleAt(x, z, out var geo);
            if (!sample.HasRegionalBedrock || top < 1) return;
            var st = columns ??= new Columns();
            try
            {
                LayOutBeds(st, k, sample.Profile, top, x, z, geo.Lat, geo.Lon, DeepOcean.Plain(s.Params.DeepOceanRules, column.Water, column.Elev));
                st.TopFound[k] = true;
                for (int y = top; y >= 1; y--) Block(chunks, map, st, k, y);
            }
            finally { st.Profile[k] = null; }
        }

        /// <summary>Works out column k's beds under its top, ready to be written from the first bed.
        /// <paramref name="deepOcean"/> (EA-0182, decision 0117): one rock, the bed the top is in, all the way down (the open
        /// ocean, without regional bedrock, keeps the terrain pass's basalt).</summary>
        void LayOutBeds(Columns st, int k, GeologyProfile profile, int top, int x, int z, double lat, double lon, bool deepOcean)
        {
            var beds = s.Rock.Beds;
            var bounds = st.Bounds.AsSpan(k * BedLayout.MaxBeds, BedLayout.MaxBeds);
            st.Beds[k] = beds.Column(profile, top, x, z, lat, lon, bounds);
            st.Top[k] = top; st.Profile[k] = profile; st.Bed[k] = 0; st.TopFound[k] = false;
            st.Single[k] = deepOcean ? s.Blocks.Material[profile.MaterialOf(beds.Bed(top, top, bounds, st.Beds[k], 0))] : 0;
        }

        bool Replaceable(int id) => id > 0 && id < s.Blocks.ReplaceRock.Length && (s.Blocks.ReplaceRock[id] || id == s.StrataBauxite);

        /// <summary>One block of column k at height y.</summary>
        void Block(IServerChunk[] chunks, IMapChunk map, Columns st, int k, int y)
        {
            int index = (y % 32) * 1024 + k;
            var data = chunks[y / 32].Data;
            int existing = data.GetBlockIdUnsafe(index);
            if (existing <= 0 || existing >= s.Blocks.ReplaceRock.Length) return;
            if (!s.Blocks.ReplaceRock[existing] && existing != s.StrataBauxite)
            {
                if (!st.TopFound[k] && s.Blocks.IsRock[existing]) { map.TopRockIdMap[k] = existing; st.TopFound[k] = true; }
                return;
            }
            int rock = Rock(st, k, y);
            data.SetBlockUnsafe(index, rock);
            if (!st.TopFound[k]) { map.TopRockIdMap[k] = rock; st.TopFound[k] = true; }
        }

        /// <summary>Column k's rock at height y; moves its bed on (a deep-ocean column: its one rock).</summary>
        int Rock(Columns st, int k, int y)
        {
            if (st.Single[k] != 0) return st.Single[k];
            var bounds = st.Bounds.AsSpan(k * BedLayout.MaxBeds, BedLayout.MaxBeds);
            st.Bed[k] = s.Rock.Beds.Bed(y, st.Top[k], bounds, st.Beds[k], st.Bed[k]);
            return s.Blocks.Material[st.Profile[k].MaterialOf(st.Bed[k])];
        }

        /// <summary>(FP-30) One layer of all 1024 columns below every column's top.</summary>
        void Layer(IServerChunk[] chunks, IMapChunk map, Columns st, int y)
        {
            var data = chunks[y / 32].Data;
            int at = (y % 32) * 1024;
            for (int k = 0; k < 1024; k++)
                if (!Replaceable(data.GetBlockIdUnsafe(at + k)))
                {
                    for (int c = 0; c < 1024; c++) Block(chunks, map, st, c, y);
                    return;
                }
            int one = st.Rock[0] = Rock(st, 0, y);
            bool same = true;
            for (int k = 1; k < 1024; k++)
                if ((st.Rock[k] = Rock(st, k, y)) != one) same = false;
            if (same) data.SetBlockBulk(at, 32, 32, one);
            else for (int k = 0; k < 1024; k++) data.SetBlockUnsafe(at + k, st.Rock[k]);
            for (int k = 0; k < 1024; k++)
                if (!st.TopFound[k]) { map.TopRockIdMap[k] = st.Rock[k]; st.TopFound[k] = true; }
        }

        /// <summary>
        /// The highest block the pass rewrites: the terrain top, or just below glacier ice. Earth's terrain pass fills ice
        /// contiguously from the model's IceBottom to the top, so scanning the ice blocks equals IceBottom-1 without building
        /// the terrain column.
        /// </summary>
        int Top(IServerChunk[] chunks, int heightmap, int x, int z, double wx, double wz, int maxY)
        {
            int top = Math.Min(heightmap, maxY);
            if (s.Blocks.GlacierIce > 0)
            {
                while (top >= 1 && chunks[top / 32].Data.GetBlockIdUnsafe(((top % 32) * 32 + z) * 32 + x) == s.Blocks.GlacierIce) top--;
                return top;
            }
            return Math.Min(top, ColumnStore.At(s.Model, wx, wz).IceBottom - 1);
        }

        /// <summary>After the soil, cover and ground passes: each column's top rock is the first rock below its top again. Only
        /// glacier ice (never rock) lies between Earth's IceBottom and the top, so it is the same rock the strata pass found.</summary>
        public void RestoreTopRock(IChunkColumnGenerateRequest request)
        {
            var chunks = request.Chunks; var map = chunks[0].MapChunk;
            var isRock = s.Blocks.IsRock;
            int maxY = chunks.Length * 32 - 1;
            for (int z = 0; z < 32; z++) for (int x = 0; x < 32; x++)
            {
                int k = z * 32 + x;
                for (int y = Math.Min(map.WorldGenTerrainHeightMap[k], maxY); y > 0; y--)
                {
                    int id = chunks[y / 32].Data.GetBlockIdUnsafe(((y % 32) * 32 + z) * 32 + x);
                    if (id > 0 && id < isRock.Length && isRock[id]) { map.TopRockIdMap[k] = id; break; }
                }
            }
        }
    }
}
