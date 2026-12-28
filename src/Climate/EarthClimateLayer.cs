using EarthMap.Core;
using Vintagestory.ServerMods;

namespace EarthMap
{
    /// <summary>The climate map: real temperature and rainfall; geologic activity kept from the wrapped (vanilla) layer.</summary>
    public class EarthClimateLayer : MapLayerBase
    {
        readonly MapLayerBase inner;
        readonly TerrainModel model;
        readonly double blocksPerPixel;
        readonly float tempMul, rainMul;
        readonly IPassState passes;

        internal EarthClimateLayer(long seed, MapLayerBase inner, TerrainModel model, double blocksPerPixel, float tempMul, float rainMul, IPassState passes) : base(seed)
        {
            this.inner = inner;
            this.model = model;
            this.blocksPerPixel = blocksPerPixel;
            this.tempMul = tempMul;
            this.rainMul = rainMul;
            this.passes = passes;
        }

        public override int[] GenLayer(int xCoord, int zCoord, int sizeX, int sizeZ)
        {
            // (FP-11) map generation may wait for GLO-90 tiles: the pixels read the surface's height
            using var fetch = FineElevation.Generating();
            int[] result = inner.GenLayer(xCoord, zCoord, sizeX, sizeZ);
            try
            {
                for (int z = 0; z < sizeZ; z++)
                {
                    for (int x = 0; x < sizeX; x++)
                    {
                        int i = z * sizeX + x;
                        result[i] = model.ClimatePixel((xCoord + x) * blocksPerPixel, (zCoord + z) * blocksPerPixel, result[i] & 0xFF, tempMul, rainMul);
                    }
                }
            }
            // (FP-01) the server stops before its game runs: nothing is saved, the start ends without this map
            catch (ServerStoppingException) when (passes.StoppingBeforeRunning) { }
            return result;
        }
    }
}
