using System;
using System.Linq;
using System.Threading;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace EarthMap
{
    /// <summary>
    /// Real bauxite (bauxite rules 1, decision 0119, EA-0244): the deposit catalogue's bauxite bodies, each at its real place,
    /// depth and volume at the world's scale (<see cref="OreDepositPlan"/>, as the ore maps plan them, at the catalogue's own
    /// volume), laid as vanilla's bauxite rock into whatever stone, soil, sand or gravel lies there, after the deposit pass. Its
    /// grade and the host do not matter: bauxite is a rock. Part of a <see cref="GeologySession"/>, in regional-rock and
    /// ground-column worlds with real bauxite.
    /// </summary>
    sealed class BauxiteDeposits
    {
        public readonly OreDepositPlan Plan;
        readonly int bauxite;
        /// <summary>Per block id: ground a body may take (stone, soil, sand, gravel). Ore stays, and so do air, water and ice.</summary>
        readonly bool[] ground;
        long placed, chunkCount;

        readonly IPassState passes;

        BauxiteDeposits(OreDepositPlan plan, int bauxite, bool[] ground, IPassState passes) { Plan = plan; this.bauxite = bauxite; this.ground = ground; this.passes = passes; }

        /// <summary>The world's bodies from the rules' catalogue at the world's scale; null (with the reason) when the catalogue
        /// or vanilla's bauxite block is missing.</summary>
        public static BauxiteDeposits TryCreate(ICoreServerAPI api, EarthRoot core, IPassState passes, EarthParams p, RealBauxite rules, out string summary)
        {
            int bauxite = api.World.GetBlock(new AssetLocation("game:rock-bauxite"))?.Id ?? 0;
            if (bauxite <= 0) { summary = "vanilla's rock-bauxite block is missing"; return null; }
            var catalog = new OreDepositCatalog();
            string folder = OreDepositCatalog.FolderFor(rules.Catalogue);
            foreach (var asset in api.Assets.GetMany(folder, "earth").OrderBy(a => a.Location.Path, StringComparer.Ordinal))
                if (asset.Location.Path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) catalog.AddFile(asset.Location.ToString(), asset.ToText());
            int bodies = rules.KeepBauxite(catalog);
            if (bodies == 0) { summary = "no " + rules.Code + " bodies in earth:" + folder; return null; }
            // the world's depth scale: the ground columns' curve (the world's Ground depth), the same with regional rock alone
            var curve = DepthCurve.For(p.GroundDepth, 1 / core.Model.Vertical.Slope(0), core.Model.SeaLevel);
            var plan = new OreDepositPlan(catalog, new OreScale(core.Model.Geometry, curve), p.NoiseSeed ^ RealBauxite.SeedSalt, 1);
            var ground = new bool[api.World.Blocks.Count];
            foreach (var b in api.World.Blocks)
                if (b?.Code != null && b.Id > 0 && b.Id < ground.Length)
                    ground[b.Id] = b.BlockMaterial is EnumBlockMaterial.Stone or EnumBlockMaterial.Soil or EnumBlockMaterial.Sand or EnumBlockMaterial.Gravel;
            summary = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{0} bauxite bodies from earth:{1} ({2} left out at the world's seam), h = {3:0.#} m per block north-south, depth curve {4}",
                bodies - plan.OffRing.Count, folder, plan.OffRing.Count, plan.Scale.Hz, curve);
            return new BauxiteDeposits(plan, bauxite, ground, passes);
        }

        public long Placed => Interlocked.Read(ref placed);
        public long Chunks => Interlocked.Read(ref chunkCount);

        /// <summary>One column of the chunk column being generated.</summary>
        sealed class Column : IOreColumn
        {
            public BauxiteDeposits Owner;
            public IServerChunk[] Chunks;
            public int Lx, Lz, TopY, FloorY;
            public int Top => TopY;
            public int Floor => FloorY;
            int Index(int depth, out int y)
            {
                y = TopY - depth;
                if (y <= Math.Max(1, FloorY) || y >= Chunks.Length * 32) return -1;
                int index = ((y % 32) * 32 + Lz) * 32 + Lx;
                int id = Chunks[y / 32].Data.GetBlockIdUnsafe(index);
                return id > 0 && id < Owner.ground.Length && Owner.ground[id] ? index : -1;
            }
            public bool Allows(OreDepositCatalog.Ore ore, int depth, OreWhere where) => Index(depth, out _) >= 0;
            public bool Place(OreDepositCatalog.Ore ore, int depth, int tier, double roll, OreWhere where)
            {
                int index = Index(depth, out int y);
                if (index < 0) return false;
                Chunks[y / 32].Data.SetBlockUnsafe(index, Owner.bauxite);
                Chunks[y / 32].Data.SetFluid(index, 0);
                return true;
            }
        }
        [ThreadStatic] static Column columnCache;

        /// <summary>Lays the bodies that reach this chunk column (after the deposit pass and the ore layer pass).</summary>
        public void Place(IChunkColumnGenerateRequest request)
        {
            var chunks = request.Chunks;
            var map = chunks[0].MapChunk;
            int bx = request.ChunkX * 32, bz = request.ChunkZ * 32;
            var col = columnCache ??= new Column();
            col.Owner = this; col.Chunks = chunks;
            int floor = Math.Max(1, passes.RockFloorTop(bx, bz, map));
            long n = 0;
            foreach (var b in Plan.BodiesNear(bx, bz, bx + 31, bz + 31))
            {
                long here = 0;
                for (int z = Math.Max(bz, b.MinZ); z <= Math.Min(bz + 31, b.MaxZ); z++)
                    for (int x = Math.Max(bx, b.MinX); x <= Math.Min(bx + 31, b.MaxX); x++)
                    {
                        int top = Math.Min(chunks.Length * 32 - 1, (int)map.WorldGenTerrainHeightMap[(z - bz) * 32 + x - bx]);
                        if (top <= 2) continue;
                        col.Lx = x - bx; col.Lz = z - bz; col.TopY = top; col.FloorY = floor;
                        here += (long)Plan.PlaceBody(b, x, z, col);
                    }
                if (here > 0) { Interlocked.Add(ref b.Placed, here); n += here; }
            }
            if (n > 0) Interlocked.Add(ref placed, n);
            Interlocked.Increment(ref chunkCount);
        }
    }
}
