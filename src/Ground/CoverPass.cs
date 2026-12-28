using System;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace EarthMap
{
    /// <summary>
    /// GUM's sand and gravel under the soil, outside ground columns (<see cref="SurfaceCover"/>): after vanilla's soil pass,
    /// the sand or gravel of each column's top rock replaces soil, sand, gravel or rock at the cover's depth. The gravel lies
    /// in lenses (rules 2 and later), and gravel left under a vanilla clay or peat patch joins the patch after the deposit pass.
    /// </summary>
    sealed class CoverPass
    {
        readonly GroundPass.ISession s;
        public CoverPass(GroundPass.ISession session) { s = session; }

        public void Apply(IChunkColumnGenerateRequest request, ChunkSamples cols)
        {
            var chunks = request.Chunks;
            var map = chunks[0].MapChunk;
            var b = s.Blocks;
            var cover = s.Rock.Cover;
            int cx = request.ChunkX * 32, cz = request.ChunkZ * 32, maxY = chunks.Length * 32 - 1;
            for (int z = 0; z < 32; z++) for (int x = 0; x < 32; x++)
            {
                int k = z * 32 + x;
                var sample = cols.Samples[k];
                if (s.GroundOwns(sample, cols.Lat[k], cols.Lon[k])) continue;
                int top = map.WorldGenTerrainHeightMap[k], rock = map.TopRockIdMap[k];
                var layer = cover.At(sample, cx + x, cz + z, top);
                if (layer.Kind == SurfaceCover.Kind.None || rock <= 0 || rock >= b.SandOf.Length) continue;
                int id = layer.Kind == SurfaceCover.Kind.Sand ? b.SandOf[rock] : b.GravelOf[rock];
                if (id <= 0) continue;
                // water columns carry Earth's water directly above the terrain top (exact, and cheaper than the terrain model)
                if (top + 1 <= maxY && chunks[(top + 1) / 32].Data.GetFluid((((top + 1) % 32) * 32 + z) * 32 + x) != 0) continue;
                var c = ColumnStore.At(s.Model, cx + x, cz + z);
                if (c.IceBottom <= c.Top || c.Water != TerrainColumns.WaterNone || c.Beach) continue;
                double lat = cols.Lat[k], lon = cols.Lon[k];
                int below = SurfaceCover.Below(layer.Kind, () => s.Model.Data.SampleClimate(lat, lon).Precip);
                for (int depth = below; depth < below + layer.Blocks; depth++)
                {
                    int y = top - depth, index = ((y % 32) * 32 + z) * 32 + x;
                    var data = chunks[y / 32].Data;
                    int old = data.GetBlockIdUnsafe(index);
                    if (old > 0 && old < b.SurfaceCover.Length && (b.SurfaceCover[old] || b.ReplaceRock[old])) data.SetBlockUnsafe(index, id);
                }
            }
        }

        /// <summary>Rules 2 and later, after the deposit pass: gravel directly below a vanilla clay or peat patch (within 8
        /// blocks of the top) becomes part of that patch, outside ground columns.</summary>
        public void ClearGravelUnderPatches(IChunkColumnGenerateRequest request)
        {
            var chunks = request.Chunks; var map = chunks[0].MapChunk;
            var b = s.Blocks;
            int maxY = chunks.Length * 32 - 1, cx = request.ChunkX * 32, cz = request.ChunkZ * 32;
            // the column's own latitude and longitude, as the ground pass reads them (this pass runs on another thread, where
            // the strata pass's column samples are not at hand, and needs nothing else of them)
            var geometry = s.Ground != null ? s.Model.Geometry : null;
            for (int z = 0; z < 32; z++) for (int x = 0; x < 32; x++)
            {
                if (geometry != null && geometry.ToGeo(cx + x, cz + z) is var g && s.Ground.Covers(g.Lat, g.Lon)) continue;
                int top = Math.Min(map.WorldGenTerrainHeightMap[z * 32 + x] + 1, maxY), patch = 0;
                for (int y = top; y > 0 && y >= top - 8; y--)
                {
                    int index = ((y % 32) * 32 + z) * 32 + x;
                    var data = chunks[y / 32].Data;
                    int id = data.GetBlockIdUnsafe(index);
                    if (id <= 0 || id >= b.ClayOrPeat.Length) { if (id != 0) patch = 0; continue; }
                    if (b.ClayOrPeat[id]) patch = id;
                    else if (patch != 0 && b.Gravel[id]) data.SetBlockUnsafe(index, patch);
                    else patch = 0;
                }
            }
        }
    }
}
