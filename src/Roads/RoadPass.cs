using System;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace EarthMap
{
    // Lay after Earth's surface and vanilla caves so road shaping sees the resulting ground.
    sealed class RoadPass
    {
        // Frozen search bounds keep saved worlds' bridge materials.
        const int ModelRockSearchDepth = 160, ColumnRockSearchDepth = 96;

        // Vanilla names upside-down bridge stairs by the side of their lower half.
        sealed class Stone
        {
            public string Rock;
            public int Full, SlabDown, SlabUp;
            public readonly int[] Stairs = new int[4];
        }
        static readonly string[] Sides = { "north", "east", "south", "west" };

        readonly RoadCourses courses;
        internal RoadCourses Courses => courses;
        internal RoadMapRead MapRead { get; private set; }
        readonly RoadBridges bridges;
        readonly RoadBridges.ColumnAt column;
        readonly int fordDepth;
        // Vanilla names road stairs by the side of their higher half.
        readonly int[] stairsId = new int[4], stairsSnowId = new int[4];
        [ThreadStatic] static RoadCourses.Cell[] cellScratch;
        [ThreadStatic] static bool[] vergeScratch;
        [ThreadStatic] static long vergeKey;
        // The thread's scratch must belong to this world before its verge can be reused.
        [ThreadStatic] static RoadPass vergeOwner;
        readonly System.Collections.Concurrent.ConcurrentDictionary<string, Stone> stoneOf = new();
        readonly System.Collections.Concurrent.ConcurrentDictionary<RoadBridges.Bridge, Stone> bridgeStone = new();
        readonly int[] surfaceId = new int[3];
        readonly int pavedSnowId;
        readonly IWorldAccessor world;
        readonly EarthGeology geology;
        readonly BridgeRocks bridgeRocks;
        [ThreadStatic] static byte[] scratch;
        long columns, fords, deep, skipped, bridgeColumns, stairs, cut, raised, filledBelow, shoulders, underBridges, caveMouths;

        RoadPass(IWorldAccessor world, RoadCourses courses, RoadBridges bridges, RoadBridges.ColumnAt column, int[] ids, int pavedSnow, EarthGeology geology, BridgeRocks bridgeRocks)
        {
            this.world = world;
            this.courses = courses;
            this.bridges = bridges;
            this.column = column;
            this.geology = geology;
            this.bridgeRocks = bridgeRocks;
            fordDepth = courses.Rules.FordDepth;
            surfaceId = ids;
            pavedSnowId = pavedSnow;
        }

        /// <summary>Creates a road pass, refusing to start if pinned road data or required blocks are missing.</summary>
        public static RoadPass For(ICoreServerAPI sapi, EarthParams p, TerrainModel model, ILogger log)
        {
            var asset = sapi.Assets.TryGet(new AssetLocation(RoadRules.Asset(p.RoadRules)))
                ?? throw new InvalidOperationException(RoadRules.Asset(p.RoadRules) + " is missing (reinstall Earth)");
            var rules = new RoadRules(asset.ToText(), p.RoadRules);
            var data = RoadData.Load(EarthGround.DataFolder, p.RoadFile);
            var ids = new int[3];
            for (int s = RoadRules.Paved; s <= RoadRules.Trodden; s++)
                ids[s] = sapi.World.GetBlock(new AssetLocation(rules.Block[s]))?.Id ?? throw new InvalidOperationException("the road block " + rules.Block[s] + " is missing");
            int snow = sapi.World.GetBlock(new AssetLocation(rules.PavedSnow))?.Id ?? throw new InvalidOperationException("the road block " + rules.PavedSnow + " is missing");
            log.Notification("Earth roads rules v{0} (EXPERIMENTAL): {1} roads and {2} junctions of {3}; {4}.", p.RoadRules, data.Roads.Length, data.Nodes.Length, p.RoadFile, rules.Describe());
            RoadBridges.ColumnAt column = EarthModelBuilder.RoadColumn(model);
            var (courses, bridges, level) = EarthModelBuilder.RoadLayout(p, model, rules, data);
            if (p.RoadDensity > 0 && data.Levels.Length > 0)
                log.Notification("Earth roads: {0:0} % of the roads at {1:0.#} m a block, the road file's level {2} of {3} ({4:0.#} m).",
                    p.RoadDensity * 100, Geo.EquatorMetres / model.Geometry.RingLength, level, data.Levels.Length, data.Levels[level]);
            var pass = new RoadPass(sapi.World, courses, bridges, column, ids, snow, sapi.ModLoader.GetModSystem<EarthGeology>(),
                new BridgeRocks(sapi.WorldManager.SaveGame.GetData(BridgeRocks.SaveKey), b => sapi.WorldManager.SaveGame.StoreData(BridgeRocks.SaveKey, b)));
            // Keep map caches separate so map threads cannot populate generation tiles.
            var mapBridges = new RoadBridges(data, rules, model.Geometry, column, level);
            pass.MapRead = new RoadMapRead(new RoadCourses(data, rules, model.Geometry, column, (x, z) => EarthModelBuilder.ByBridge(mapBridges, x, z), level, mapBridges), mapBridges,
                (x, z) => { var c = model.GetColumn(x, z); return (c.Top, c.WaterTop, c.IceBottom <= c.Top); });
            for (int i = 0; i < 4; i++)
            {
                pass.stairsId[i] = sapi.World.GetBlock(new AssetLocation(rules.PavedStairs.Replace("{side}", Sides[i])))?.Id ?? throw new InvalidOperationException("the road block " + rules.PavedStairs.Replace("{side}", Sides[i]) + " is missing");
                pass.stairsSnowId[i] = sapi.World.GetBlock(new AssetLocation(rules.PavedStairsSnow.Replace("{side}", Sides[i])))?.Id ?? throw new InvalidOperationException("the road block " + rules.PavedStairsSnow.Replace("{side}", Sides[i]) + " is missing");
            }
            if (pass.StoneOf(rules.FallbackRock, false) == null)
                throw new InvalidOperationException("the bridge blocks of " + rules.FallbackRock + " (" + RoadRules.BridgeCode(rules.BridgeBlock, rules.FallbackRock) + " and its stairs and slabs) are missing");
            return pass;
        }

        /// <summary>Returns generation totals for the server log.</summary>
        public string Report()
        {
            var (tiles, segments, straightened, offWater) = courses.Loaded();
            var (_, built) = bridges.Loaded();
            var rocks = new System.Collections.Generic.SortedSet<string>();
            foreach (var s in bridgeStone.Values) rocks.Add(s.Rock);
            return string.Format("{0} road columns laid, {1} of them fords, {2} stairs; {3} cut down, {4} built up, {5} with air filled under them, {6} over a cave's mouth; {7} columns beside them shaped; {8} under deeper water, {9} on ice or other ground left as they were, {10} left to bridges; {11} tiles of the road file read ({12} segments, {13} vertices straightened out, {14} points moved off water); {15} bridges worked out, {16} bridge columns built ({17}); ponds kept off roads: {18}, structures: {19}; road blocks put back over deposits: {20}",
                columns, fords, stairs, cut, raised, filledBelow, caveMouths, shoulders, deep, skipped, underBridges, tiles, segments, straightened, offWater, built, bridgeColumns,
                rocks.Count > 0 ? "of " + string.Join(", ", rocks) : "none", System.Threading.Interlocked.Read(ref pondsKeptOff),
                System.Threading.Interlocked.Read(ref structuresKeptOff), System.Threading.Interlocked.Read(ref restored))
                + (courses.Rules.Rules >= RoadRules.RestoreRules ? string.Format("; hot springs kept off roads: {0}; bridge blocks put back: {1}",
                    System.Threading.Interlocked.Read(ref springsKeptOff), System.Threading.Interlocked.Read(ref bridgeBlocksRestored)) : "");
        }

        long pondsKeptOff, springsKeptOff;

        public bool KeepsPondOff(double x, double z)
        {
            if (!courses.Within(x, z, courses.Rules.PondsOff)) return false;
            System.Threading.Interlocked.Increment(ref pondsKeptOff);
            return true;
        }

        /// <summary>Whether a hot spring's pool of this radius in blocks, centred on the point, comes too near a road (roads
        /// rules 3, EA-0235).</summary>
        public bool KeepsSpringOff(double x, double z, double poolRadius)
        {
            double off = courses.Rules.SpringsOff;
            if (off < 0 || !courses.Within(x, z, poolRadius + off)) return false;
            System.Threading.Interlocked.Increment(ref springsKeptOff);
            return true;
        }

        public bool TreesOff(int x, int z)
        {
            int x0 = x & ~31, z0 = z & ~31;
            long key = ((long)x0 << 32) | (uint)z0;
            var near = vergeScratch ??= new bool[1024];
            if (vergeOwner != this || vergeKey != key)
            {
                courses.Near(x0, z0, courses.Rules.Verge, near);
                vergeKey = key;
                vergeOwner = this;
            }
            return near[(z & 31) * 32 + (x & 31)];
        }

        // Lay roads before bridges because bridge columns use the reshaped chunk heightmap.
        public void Lay(IChunkColumnGenerateRequest request)
        {
            int x0 = request.ChunkX * 32, z0 = request.ChunkZ * 32;
            LayRoads(request, x0, z0);
            LayBridges(request, x0, z0);
        }

        // Include a shoulder-wide margin so shaping can see road cells across chunk boundaries.
        void LayRoads(IChunkColumnGenerateRequest request, int x0, int z0)
        {
            var rules = courses.Rules;
            int m = rules.Shoulder + 1, size = 32 + 2 * m;
            if (cellScratch == null || cellScratch.Length < size * size) cellScratch = new RoadCourses.Cell[size * size];
            var cells = cellScratch;
            if (courses.Lay(x0 - m, z0 - m, size, cells) == 0) return;
            var chunks = request.Chunks;
            var map = chunks[0].MapChunk;
            var heights = map.WorldGenTerrainHeightMap;
            var rain = map.RainHeightMap;
            var all = world.Blocks;
            int top = chunks.Length * 32 - 1;
            var near = bridges.Near(x0, z0);
            for (int lz = 0; lz < 32; lz++)
                for (int lx = 0; lx < 32; lx++)
                {
                    var cell = cells[(lz + m) * size + lx + m];
                    if (cell.Surface == RoadRules.None) continue;
                    int i = lz * 32 + lx, x = x0 + lx, z = z0 + lz, y = heights[i];
                    if (y < 1 || y >= top - 2) continue;
                    var ground = BlockAt(all, chunks, lx, y, lz);
                    // Vanilla caves can leave air at the heightmap's surface; Shape must fill the mouth.
                    bool caveMouth = ground == null && Fluid(chunks, lx, y, lz) == 0;
                    if (!caveMouth && (ground == null || !Layable(ground.BlockMaterial)))
                    {
                        System.Threading.Interlocked.Increment(ref skipped);
                        continue;
                    }
                    int water = 0;
                    while (y + 1 + water <= top && Fluid(chunks, lx, y + 1 + water, lz) != 0) water++;
                    if (water > fordDepth)
                    {
                        System.Threading.Interlocked.Increment(ref deep);
                        continue;
                    }
                    int bridgeFloor = BridgeFloor(near, x, z, y, water > 0);
                    if (bridgeFloor == OnBridge)
                    {
                        System.Threading.Interlocked.Increment(ref underBridges);
                        continue;
                    }
                    if (water > 0)
                    {
                        chunks[y >> 5].Data.SetBlockUnsafe(Index(lx, y, lz), surfaceId[cell.Surface]);
                        System.Threading.Interlocked.Increment(ref fords);
                        System.Threading.Interlocked.Increment(ref columns);
                        continue;
                    }
                    // Keep the road above neighbouring water to prevent flooding.
                    int r = cell.Height >= 0 ? cell.Height : y;
                    r = Math.Min(Math.Max(Math.Max(r, WaterBeside(x, z)), bridgeFloor), top - 2);
                    bool snowy = BlockAt(all, chunks, lx, y + 1, lz)?.BlockMaterial == EnumBlockMaterial.Snow;
                    int id = surfaceId[cell.Surface];
                    if (cell.Surface == RoadRules.Paved)
                    {
                        int side = r == cell.Height ? StepSide(cells, size, m, lx, lz) : -1;
                        if (side >= 0) System.Threading.Interlocked.Increment(ref stairs);
                        id = PavedAt(side, snowy, id);
                    }
                    Shape(chunks, all, x, z, y, r, id, rules.SolidBelow);
                    Lift(heights, rain, i, y, r);
                    System.Threading.Interlocked.Increment(ref columns);
                }
            if (rules.Shoulder > 0) ShapeBeside(chunks, all, cells, size, m, x0, z0, heights, rain, near, top);
        }

        void ShapeBeside(IServerChunk[] chunks, System.Collections.Generic.IList<Block> all, RoadCourses.Cell[] cells, int size, int m,
            int x0, int z0, ushort[] heights, ushort[] rain, System.Collections.Generic.List<RoadBridges.Bridge> near, int top)
        {
            int s = courses.Rules.Shoulder;
            for (int lz = 0; lz < 32; lz++)
                for (int lx = 0; lx < 32; lx++)
                {
                    if (cells[(lz + m) * size + lx + m].Surface != RoadRules.None) continue;
                    int lo = int.MinValue, hi = int.MaxValue;
                    for (int dz = -s; dz <= s; dz++)
                        for (int dx = -s; dx <= s; dx++)
                        {
                            var n = cells[(lz + m + dz) * size + lx + m + dx];
                            if (n.Surface == RoadRules.None || n.Height < 0) continue;
                            int d = Math.Max(Math.Abs(dx), Math.Abs(dz));
                            lo = Math.Max(lo, n.Height - d);
                            hi = Math.Min(hi, n.Height + d);
                        }
                    if (lo == int.MinValue || lo > hi) continue;
                    int i = lz * 32 + lx, x = x0 + lx, z = z0 + lz, y = heights[i];
                    if (y < 1 || y >= top - 2 || Fluid(chunks, lx, y + 1, lz) != 0) continue;
                    var ground = BlockAt(all, chunks, lx, y, lz);
                    // Accept dry cave mouths so the shoulder cannot leave a hole beside the road.
                    if (ground == null ? Fluid(chunks, lx, y, lz) != 0 : !Layable(ground.BlockMaterial)) continue;
                    int r = Math.Min(Math.Max(Math.Clamp(y, lo, hi), WaterBeside(x, z)), top - 2);
                    if (r == y || BridgeFloor(near, x, z, y, false) == OnBridge) continue;
                    Shape(chunks, all, x, z, y, r, 0, 0);
                    Lift(heights, rain, i, y, r);
                    System.Threading.Interlocked.Increment(ref shoulders);
                }
        }

        static int StepSide(RoadCourses.Cell[] cells, int size, int m, int lx, int lz)
        {
            var c = cells[(lz + m) * size + lx + m];
            for (int pass = 0; pass < 2; pass++)
            {
                bool alongZ = c.AlongZ ^ (pass == 1);
                int dx = alongZ ? 0 : 1, dz = alongZ ? 1 : 0;
                bool back = Lower(cells, size, m, lx - dx, lz - dz, c.Height), fore = Lower(cells, size, m, lx + dx, lz + dz, c.Height);
                if (back && !fore) return Side(dx, dz);
                if (fore && !back) return Side(-dx, -dz);
            }
            return -1;
        }

        int PavedAt(int side, bool snowy, int id) => side >= 0 ? (snowy ? stairsSnowId[side] : stairsId[side]) : snowy ? pavedSnowId : id;

        static bool Lower(RoadCourses.Cell[] cells, int size, int m, int lx, int lz, short height)
        {
            var n = cells[(lz + m) * size + lx + m];
            return n.Surface != RoadRules.None && n.Height >= 0 && n.Height == height - 1;
        }

        int WaterBeside(int x, int z)
        {
            int w = -1;
            for (int k = 0; k < 4; k++)
            {
                var (t, water) = column(x + (k == 0 ? 1 : k == 1 ? -1 : 0), z + (k == 2 ? 1 : k == 3 ? -1 : 0));
                if (water > t) w = Math.Max(w, water);
            }
            return w;
        }

        const int OnBridge = int.MaxValue;

        static int BridgeFloor(System.Collections.Generic.List<RoadBridges.Bridge> near, int x, int z, int ground, bool wet)
        {
            int floor = -1;
            foreach (var b in near)
            {
                int k = RoadBridges.At(b, x + 0.5, z + 0.5, out bool outer, out _, out _);
                if (k < 0) continue;
                if (RoadBridges.Plan(b, k, outer, StraightBridge.DugTo(b, k, outer, ground, wet), wet).TopY >= 0) return OnBridge;
                floor = Math.Max(floor, RoadBridges.TopBlock(b.Surface[k], out _));
            }
            return floor;
        }

        void Shape(IServerChunk[] chunks, System.Collections.Generic.IList<Block> all, int x, int z, int y, int r, int topId, int fillBelow)
        {
            int lx = x & 31, lz = z & 31;
            int old = chunks[y >> 5].Data.GetBlockIdUnsafe(Index(lx, y, lz));
            if (old == 0)
            {
                int floor = y - 1;
                while (floor > Math.Max(0, y - courses.Rules.CaveFill) && chunks[floor >> 5].Data.GetBlockIdUnsafe(Index(lx, floor, lz)) == 0) floor--;
                old = chunks[floor >> 5].Data.GetBlockIdUnsafe(Index(lx, floor, lz));
                if (old == 0 || !Layable(all[old].BlockMaterial)) old = surfaceId[RoadRules.Paved];
                for (int yy = floor + 1; yy < y; yy++)
                    if (Fluid(chunks, lx, yy, lz) == 0) Set(chunks, all, x, yy, z, old);
                System.Threading.Interlocked.Increment(ref caveMouths);
            }
            int under = chunks[(y - 1) >> 5].Data.GetBlockIdUnsafe(Index(lx, y - 1, lz));
            if (under == 0 || !Layable(all[under].BlockMaterial)) under = old;
            var cover = BlockAt(all, chunks, lx, y + 1, lz);
            bool snowCover = cover?.BlockMaterial == EnumBlockMaterial.Snow;
            if (cover != null && (cover.BlockMaterial == EnumBlockMaterial.Plant || snowCover)) Remove(chunks, x, y + 1, z, cover);
            if (r < y)
            {
                for (int yy = r + 1; yy <= y; yy++) Set(chunks, all, x, yy, z, 0);
                System.Threading.Interlocked.Increment(ref cut);
            }
            else if (r > y)
            {
                for (int yy = y; yy < r; yy++) Set(chunks, all, x, yy, z, under);
                System.Threading.Interlocked.Increment(ref raised);
            }
            Set(chunks, all, x, r, z, topId > 0 ? topId : old);
            // No snow cover over a road block: a paved one takes its snowy form instead, a trodden one stays bare.
            if (snowCover && topId == 0) Set(chunks, all, x, r + 1, z, cover.Id);
            bool filled = false;
            for (int yy = r - 1; yy >= Math.Max(1, r - fillBelow); yy--)
                if (chunks[yy >> 5].Data.GetBlockIdUnsafe(Index(lx, yy, lz)) == 0 && Fluid(chunks, lx, yy, lz) == 0)
                {
                    Set(chunks, all, x, yy, z, under);
                    filled = true;
                }
            if (filled) System.Threading.Interlocked.Increment(ref filledBelow);
        }

        static void Lift(ushort[] heights, ushort[] rain, int i, int y, int r)
        {
            heights[i] = (ushort)r;
            if (rain != null && rain[i] >= y && rain[i] <= y + 1) rain[i] = (ushort)(r + rain[i] - y);
        }

        // Run after deposits: vanilla soil discs check only their first block; alluvial deposits check none. Volcano ash (gravel)
        // comes after the roads too. Before rules 3 a bridge's blocks are not put back, and a deck under gravel gets a road block.
        public void RestoreSurface(IChunkColumnGenerateRequest request)
        {
            var rules = courses.Rules;
            if (rules.RestoresBridges) RestoreBridges(request);
            int m = rules.Shoulder + 1, size = 32 + 2 * m;
            if (cellScratch == null || cellScratch.Length < size * size) cellScratch = new RoadCourses.Cell[size * size];
            var cells = cellScratch;
            int x0 = request.ChunkX * 32, z0 = request.ChunkZ * 32;
            if (courses.Lay(x0 - m, z0 - m, size, cells) == 0) return;
            var chunks = request.Chunks;
            var heights = chunks[0].MapChunk.WorldGenTerrainHeightMap;
            var all = world.Blocks;
            int top = chunks.Length * 32 - 1;
            for (int lz = 0; lz < 32; lz++)
                for (int lx = 0; lx < 32; lx++)
                {
                    var cell = cells[(lz + m) * size + lx + m];
                    if (cell.Surface == RoadRules.None) continue;
                    int y = heights[lz * 32 + lx];
                    if (y < 1 || y >= top - 1) continue;
                    var b = BlockAt(all, chunks, lx, y, lz);
                    if (b == null || IsRoadBlock(b.Id) || b.BlockMaterial is not (EnumBlockMaterial.Soil or EnumBlockMaterial.Gravel or EnumBlockMaterial.Sand)) continue;
                    int water = 0;
                    while (y + 1 + water <= top && Fluid(chunks, lx, y + 1 + water, lz) != 0) water++;
                    if (water > fordDepth) continue;
                    int id = surfaceId[cell.Surface];
                    if (cell.Surface == RoadRules.Paved && water == 0)
                    {
                        bool snowy = BlockAt(all, chunks, lx, y + 1, lz)?.BlockMaterial == EnumBlockMaterial.Snow;
                        int side = y == cell.Height ? StepSide(cells, size, m, lx, lz) : -1;
                        id = PavedAt(side, snowy, id);
                    }
                    chunks[y >> 5].Data.SetBlockUnsafe(Index(lx, y, lz), id);
                    var above = BlockAt(all, chunks, lx, y + 1, lz);
                    if (above?.BlockMaterial is EnumBlockMaterial.Plant or EnumBlockMaterial.Snow && water == 0) Remove(chunks, x0 + lx, y + 1, z0 + lz, above);
                    System.Threading.Interlocked.Increment(ref restored);
                }
        }

        long restored, bridgeBlocksRestored;

        /// <summary>The map chunk's record of the bridge blocks LayBridges set, from the terrain pass to RestoreSurface: per
        /// column its index, lowest y and count (ushorts), then the block ids up from there (ints).</summary>
        const string BridgeBlocksKey = "earth-road-bridge-blocks";

        static byte[] RecordBridges(IServerChunk[] chunks, int[] lo, int[] hi)
        {
            using var ms = new System.IO.MemoryStream();
            using var w = new System.IO.BinaryWriter(ms);
            for (int i = 0; i < 1024; i++)
            {
                if (hi[i] < lo[i]) continue;
                w.Write((ushort)i);
                w.Write((ushort)lo[i]);
                w.Write((ushort)(hi[i] - lo[i] + 1));
                for (int y = lo[i]; y <= hi[i]; y++) w.Write(chunks[y >> 5].Data.GetBlockIdUnsafe(Index(i & 31, y, i >> 5)));
            }
            w.Flush();
            return ms.ToArray();
        }

        // Put back a recorded bridge block where a later pass wrote soil, gravel or sand: deposits and ash (EA-0290).
        void RestoreBridges(IChunkColumnGenerateRequest request)
        {
            var mc = request.Chunks[0].MapChunk;
            byte[] record = mc.GetModdata(BridgeBlocksKey);
            if (record == null) return;
            mc.RemoveModdata(BridgeBlocksKey);
            var chunks = request.Chunks;
            var all = world.Blocks;
            int x0 = request.ChunkX * 32, z0 = request.ChunkZ * 32, top = chunks.Length * 32 - 1;
            using var r = new System.IO.BinaryReader(new System.IO.MemoryStream(record));
            while (r.BaseStream.Position < record.Length)
            {
                int i = r.ReadUInt16(), lo = r.ReadUInt16(), n = r.ReadUInt16(), lx = i & 31, lz = i >> 5;
                for (int y = lo; y < lo + n; y++)
                {
                    int id = r.ReadInt32();
                    if (id == 0 || y > top) continue;
                    var b = BlockAt(all, chunks, lx, y, lz);
                    if (b == null || b.Id == id || b.BlockMaterial is not (EnumBlockMaterial.Soil or EnumBlockMaterial.Gravel or EnumBlockMaterial.Sand)) continue;
                    Set(chunks, all, x0 + lx, y, z0 + lz, id);
                    System.Threading.Interlocked.Increment(ref bridgeBlocksRestored);
                }
            }
        }

        bool IsRoadBlock(int id) => id == surfaceId[RoadRules.Paved] || id == surfaceId[RoadRules.Trodden] || id == pavedSnowId
            || Array.IndexOf(stairsId, id) >= 0 || Array.IndexOf(stairsSnowId, id) >= 0;

        public bool BlocksStructure(double x0, double z0, double x1, double z1)
        {
            if (!courses.Touches(x0, z0, x1, z1, courses.Rules.StructuresOff)) return false;
            System.Threading.Interlocked.Increment(ref structuresKeptOff);
            return true;
        }

        long structuresKeptOff;

        // Run after every plant pass: vanilla patches check only their centre and can scatter onto roads.
        public void ClearPlants(IChunkColumnGenerateRequest request)
        {
            var surface = scratch ??= new byte[1024];
            int x0 = request.ChunkX * 32, z0 = request.ChunkZ * 32;
            if (courses.Lay(x0, z0, surface) == 0) return;
            var chunks = request.Chunks;
            var heights = chunks[0].MapChunk.WorldGenTerrainHeightMap;
            var all = world.Blocks;
            int top = chunks.Length * 32 - 1;
            for (int lz = 0; lz < 32; lz++)
                for (int lx = 0; lx < 32; lx++)
                {
                    if (surface[lz * 32 + lx] == RoadRules.None) continue;
                    int y = heights[lz * 32 + lx] + 1;
                    if (y < 1 || y > top || Fluid(chunks, lx, y, lz) != 0) continue;
                    int below = chunks[(y - 1) >> 5].Data.GetBlockIdUnsafe(Index(lx, y - 1, lz));
                    if (!IsRoadBlock(below)) continue;
                    var above = BlockAt(all, chunks, lx, y, lz);
                    if (above?.BlockMaterial == EnumBlockMaterial.Plant) Remove(chunks, x0 + lx, y, z0 + lz, above);
                }
        }

        void LayBridges(IChunkColumnGenerateRequest request, int x0, int z0)
        {
            var near = bridges.Near(x0, z0);
            if (near.Count == 0) return;
            var chunks = request.Chunks;
            var map = chunks[0].MapChunk;
            var heights = map.WorldGenTerrainHeightMap;
            var rain = map.RainHeightMap;
            var all = world.Blocks;
            int top = chunks.Length * 32 - 1;
            int[] lo = null, hi = null;
            if (courses.Rules.RestoresBridges)
            {
                lo = new int[1024];
                hi = new int[1024];
                Array.Fill(lo, int.MaxValue);
                Array.Fill(hi, -1);
            }
            foreach (var b in near)
            {
                Stone stone = null;
                for (int lz = 0; lz < 32; lz++)
                    for (int lx = 0; lx < 32; lx++)
                    {
                        int k = RoadBridges.At(b, x0 + lx + 0.5, z0 + lz + 0.5, out bool outer, out double dx, out double dz);
                        if (k < 0) continue;
                        int i = lz * 32 + lx, ground = heights[i];
                        // the fluid above the ground must be inside the column's chunks (EA-0265)
                        if (ground < 1 || ground >= top) continue;
                        bool wet = Fluid(chunks, lx, ground + 1, lz) != 0;
                        int floor = StraightBridge.DugTo(b, k, outer, ground, wet);
                        var plan = RoadBridges.Plan(b, k, outer, floor, wet);
                        if (plan.TopY < 0 || plan.Highest >= top) continue;
                        stone ??= StoneFor(b, chunks, lx, ground, lz);
                        int x = x0 + lx, z = z0 + lz;
                        if (floor < ground) Dig(chunks, all, x, z, floor, ground, heights, rain);
                        for (int y = plan.FillFrom; y <= plan.FillTo; y++) Set(chunks, all, x, y, z, stone.Full);
                        if (plan.SoffitY >= 0)
                            Set(chunks, all, x, plan.SoffitY, z, plan.Shape switch
                            {
                                RoadBridges.Soffit.SlabTop => stone.SlabUp,
                                RoadBridges.Soffit.StairBack => stone.Stairs[Side(-dx, -dz)],
                                RoadBridges.Soffit.StairFore => stone.Stairs[Side(dx, dz)],
                                _ => stone.Full,
                            });
                        Set(chunks, all, x, plan.TopY, z, plan.TopHalf ? stone.SlabDown : stone.Full);
                        if (plan.Parapet) Set(chunks, all, x, plan.TopY + 1, z, stone.Full);
                        int placed = plan.Highest;
                        var above = BlockAt(all, chunks, lx, placed + 1, lz);
                        if (above != null && (above.BlockMaterial == EnumBlockMaterial.Plant || plan.TopHalf && above.BlockMaterial == EnumBlockMaterial.Snow))
                            Remove(chunks, x, placed + 1, z, above);
                        if (!wet) heights[i] = (ushort)Math.Max(heights[i], placed);
                        if (rain != null) rain[i] = (ushort)Math.Max(rain[i], placed);
                        if (lo != null)
                        {
                            lo[i] = Math.Min(lo[i], plan.SoffitY >= 0 ? Math.Min(plan.SoffitY, plan.FillFrom) : Math.Min(plan.FillFrom, plan.TopY));
                            hi[i] = Math.Max(hi[i], placed);
                        }
                        System.Threading.Interlocked.Increment(ref bridgeColumns);
                    }
            }
            if (lo != null && Array.Exists(hi, h => h >= 0)) map.SetModdata(BridgeBlocksKey, RecordBridges(chunks, lo, hi));
        }

        // Takes the ground out of a bridge's road down to a floor, with the plant or snow on it.
        static void Dig(IServerChunk[] chunks, System.Collections.Generic.IList<Block> all, int x, int z, int floor, int ground, ushort[] heights, ushort[] rain)
        {
            int i = (z & 31) * 32 + (x & 31);
            if (BlockAt(all, chunks, x & 31, ground + 1, z & 31)?.BlockMaterial is EnumBlockMaterial.Plant or EnumBlockMaterial.Snow) ground++;
            for (int y = floor + 1; y <= ground; y++) Set(chunks, all, x, y, z, 0);
            heights[i] = (ushort)floor;
            if (rain != null && rain[i] <= ground) rain[i] = (ushort)floor;
        }

        static int Side(double dx, double dz) => Math.Abs(dx) >= Math.Abs(dz) ? (dx > 0 ? 1 : 3) : (dz > 0 ? 2 : 0);

        // Read the anchor's model rock so all chunks of a bridge use the same material.
        Stone StoneFor(RoadBridges.Bridge b, IServerChunk[] chunks, int lx, int ground, int lz)
        {
            return bridgeStone.GetOrAdd(b, _ =>
            {
                var all = world.Blocks;
                string rock = null;
                if (geology?.Active == true)
                    for (int d = 0; d < ModelRockSearchDepth && rock == null; d++)
                    {
                        int id = geology.RegionalRock(b.AnchorX, b.AnchorZ, d, b.AnchorTop);
                        rock = id > 0 && id < all.Count ? RockName(all[id]) : null;
                    }
                // The asking chunk's column differs between a bridge's chunks, so the first one's rock is kept (EA-0264); columnRock
                // false takes the fallback rock instead.
                if (rock == null && courses.Rules.ColumnRock) rock = bridgeRocks.Of(b.AnchorX, b.AnchorZ, () => ColumnRock() ?? courses.Rules.FallbackRock);
                return StoneOf(rock ?? courses.Rules.FallbackRock, true);

                string ColumnRock()
                {
                    string found = null;
                    for (int y = ground; found == null && y > Math.Max(0, ground - ColumnRockSearchDepth); y--) found = RockName(BlockAt(all, chunks, lx, y, lz));
                    return found;
                }
            });
        }

        static string RockName(Block b)
        {
            string path = b?.Code?.Path;
            return path != null && path.StartsWith("rock-", StringComparison.Ordinal) ? path.Substring(5) : null;
        }

        Stone StoneOf(string rock, bool substitute)
        {
            var own = stoneOf.GetOrAdd(rock, Resolve);
            if (own != null || !substitute) return own;
            var r = courses.Rules;
            if (r.RockSubstitutes.TryGetValue(rock, out string sub) && stoneOf.GetOrAdd(sub, Resolve) is { } s) return s;
            return stoneOf.GetOrAdd(r.FallbackRock, Resolve);
        }

        Stone Resolve(string rock)
        {
            var r = courses.Rules;
            int Id(string code) => world.GetBlock(new AssetLocation(code))?.Id ?? 0;
            var s = new Stone
            {
                Rock = rock, Full = Id(RoadRules.BridgeCode(r.BridgeBlock, rock)),
                SlabDown = Id(RoadRules.BridgeCode(r.BridgeSlab, rock, "down")), SlabUp = Id(RoadRules.BridgeCode(r.BridgeSlab, rock, "up")),
            };
            for (int i = 0; i < 4; i++) s.Stairs[i] = Id(RoadRules.BridgeCode(r.BridgeStairs, rock, Sides[i]));
            return s.Full == 0 || s.SlabDown == 0 || s.SlabUp == 0 || Array.IndexOf(s.Stairs, 0) >= 0 ? null : s;
        }

        // Vanilla stores fluids separately; clear them when replacing a block.
        static void Set(IServerChunk[] chunks, System.Collections.Generic.IList<Block> all, int x, int y, int z, int id)
        {
            var was = BlockAt(all, chunks, x & 31, y, z & 31);
            if (was?.EntityClass != null) chunks[y >> 5].RemoveBlockEntity(new BlockPos(x, y, z, 0));
            int idx = Index(x & 31, y, z & 31);
            chunks[y >> 5].Data.SetBlockUnsafe(idx, id);
            chunks[y >> 5].Data.SetFluid(idx, 0);
        }

        static bool Layable(EnumBlockMaterial m) =>
            m is EnumBlockMaterial.Soil or EnumBlockMaterial.Gravel or EnumBlockMaterial.Sand or EnumBlockMaterial.Stone;

        static int Index(int lx, int y, int lz) => ((y & 31) * 32 + lz) * 32 + lx;

        static Block BlockAt(System.Collections.Generic.IList<Block> all, IServerChunk[] chunks, int lx, int y, int lz)
        {
            int id = chunks[y >> 5].Data.GetBlockIdUnsafe(Index(lx, y, lz));
            return id > 0 && id < all.Count ? all[id] : null;
        }

        static int Fluid(IServerChunk[] chunks, int lx, int y, int lz) => chunks[y >> 5].Data.GetFluid(Index(lx, y, lz));

        // Wild fruiting bushes have block entities that must be removed with the block.
        static void Remove(IServerChunk[] chunks, int x, int y, int z, Block block)
        {
            if (block.EntityClass != null) chunks[y >> 5].RemoveBlockEntity(new BlockPos(x, y, z, 0));
            chunks[y >> 5].Data.SetBlockUnsafe(Index(x & 31, y, z & 31), 0);
        }
    }
}
