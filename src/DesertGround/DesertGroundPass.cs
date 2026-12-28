using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace EarthMap
{
    /// <summary>EA-0251: lays a desert's yellow sand and bare rock (<see cref="DesertGround"/>) after the surface pass of a chunk
    /// column. See src/DesertGround/README.md.</summary>
    sealed class DesertGroundPass
    {
        // The border of rock and sand wavers over about this many blocks.
        const double RoughBlocks = 5;
        const int RoughSalt = 0x4445;
        // No desert's sand is deeper in vanilla's layers and Earth's cover.
        const int Deepest = 12;

        readonly TerrainModel model;
        readonly Topsoil soils;
        readonly EarthGeology geology;
        readonly int[] sandOf;
        readonly byte[] rockKind;
        readonly long seed;
        readonly int yellow, bauxite;
        /// <summary>Per block id: the game's own full sand and gravel.</summary>
        readonly bool[] loose;

        public DesertGroundPass(ICoreServerAPI sapi, TerrainModel model, Topsoil soils, WorldGenBlocks blocks, long seed)
        {
            this.model = model;
            this.soils = soils;
            this.seed = seed;
            sandOf = blocks.SandOf;
            rockKind = blocks.RockKind;
            geology = sapi.ModLoader.GetModSystem<EarthGeology>();
            yellow = sapi.World.GetBlock(new AssetLocation("game:sand-sandstone"))?.Id ?? 0;
            bauxite = sapi.World.GetBlock(new AssetLocation("game:rock-bauxite"))?.Id ?? 0;
            loose = new bool[blocks.RockKind.Length];
            for (int rock = 0; rock < loose.Length; rock++)
            {
                if (blocks.SandOf[rock] > 0) loose[blocks.SandOf[rock]] = true;
                if (blocks.GravelOf[rock] > 0) loose[blocks.GravelOf[rock]] = true;
            }
        }

        /// <summary>Every desert column of the chunk column.</summary>
        public void Columns(AlpineSurfacePass.SurfaceChunk s)
        {
            if (yellow <= 0) return;
            for (int lz = 0; lz < 32; lz++)
            for (int lx = 0; lx < 32; lx++)
            {
                int k = lz * 32 + lx, h = s.Heights[k], rock = s.TopRock[k];
                if (h <= 0 || h >= s.MapHeight - 1 || rock == bauxite || s.Rain[k] != h || !Loose(s.Chunks, lx, h, lz) || s.BeachAt(k) || s.DryRiverAt(lx, lz)) continue;
                int x = s.Cx + lx, z = s.Cz + lz;
                var geo = model.TerrainGeoAt(x, z);
                if (geo.InGutter || geo.BeyondPole || !Desert(x, z, geo.Lat, geo.Lon, model.Vertical.Elevation(h)) || geology?.GroundCovers(x, z) == true) continue;
                var asked = BlockLayerAdjustments.SoilPlace(model, soils, x, z);   // the soil's own borders
                var kind = DesertGround.KindAt(soils.ClassAt(asked.Lat, asked.Lon), soils.CoverAt(asked.Lat, asked.Lon));
                bool bare = rock > 0 && rock < sandOf.Length && sandOf[rock] > 0
                    && DesertGround.BareRock(kind, StandingAt(geo.Lat, geo.Lon), Edge(s, lx, lz, h), StableHash.Noise(x / RoughBlocks, z / RoughBlocks, seed, RoughSalt));
                Lay(s.Chunks, lx, h, lz, bare ? rock : yellow);
                if (bare) ClearPlant(s.Chunks, lx, h + 1, lz);
            }
        }

        /// <summary>Arid with and without a river's green belt, below the tree line, not on a young volcano's loose ground.</summary>
        bool Desert(int x, int z, double lat, double lon, double elevation)
        {
            var c = model.Data.SampleClimate(lat, lon);
            double rain = model.RiparianRain(x, z, c.Rain);
            return AridGround.At(model, x, z, c, out _)
                && (rain <= c.Rain || SoilFertility.AridGround(rain, c.DrySummer, c.PenmanFactor))
                && c.TWarm - ClimateSampler.Lapse(elevation) >= soils.TundraWarmestBelow
                && MountainEcology.LooseVolcanicGround(lat, lon, elevation) <= 0;
        }

        double StandingAt(double lat, double lon)
            => model.Fine != null && LocalRelief.TryAt(model.Fine, lat, lon, out var land) ? DesertGround.Standing(land) : double.NaN;

        /// <summary>Whether a column stands at the top of a step.</summary>
        static bool Edge(AlpineSurfacePass.SurfaceChunk s, int lx, int lz, int h)
            => s.H(lx - 1, lz) < h || s.H(lx + 1, lz) < h || s.H(lx, lz - 1) < h || s.H(lx, lz + 1) < h;

        bool Loose(IServerChunk[] chunks, int lx, int y, int lz)
        {
            int id = chunks[y / 32].Data.GetBlockIdUnsafe(((y % 32) * 32 + lz) * 32 + lx);
            return id > 0 && id < loose.Length && loose[id];
        }

        /// <summary>A tuft that stood on the sand goes with it.</summary>
        void ClearPlant(IServerChunk[] chunks, int lx, int y, int lz)
        {
            var data = chunks[y / 32].Data;
            int i = ((y % 32) * 32 + lz) * 32 + lx, id = data.GetBlockIdUnsafe(i);
            if (id > 0 && id < rockKind.Length && rockKind[id] == 2) data.SetBlockUnsafe(i, 0);
        }

        /// <summary>The column's sand and gravel from the top down, as one block.</summary>
        void Lay(IServerChunk[] chunks, int lx, int top, int lz, int block)
        {
            for (int y = top; y > 0 && y > top - Deepest && Loose(chunks, lx, y, lz); y--)
                chunks[y / 32].Data.SetBlockUnsafe(((y % 32) * 32 + lz) * 32 + lx, block);
        }
    }
}
