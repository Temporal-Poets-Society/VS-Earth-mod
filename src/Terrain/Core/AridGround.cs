namespace EarthMap.Core
{
    /// <summary>Whether a place's ground is arid, bare of soil: by its own rain and by that of the green belts (not of a flood, which the soil asks itself). One answer for the topsoil, the ground columns and the desert's ground.</summary>
    public static class AridGround
    {
        /// <param name="most">The best soil it has: Full, but where only a fresh lake's belt gives it soil, which thins out (<see cref="FloodEdge.OfBelt"/>), and, under desert edge rules 1,
        /// near the desert's border (<see cref="DesertEdge"/>); None where it is arid.</param>
        public static bool At(TerrainModel model, double x, double z, in EarthData.ClimateSample c, out FloodEdge.Soil most)
        {
            if (model.DesertEdge is { } border)
            {
                most = border.SoilAt(x, z, Index(c, c.Rain));
                if (most == FloodEdge.Soil.Full) return false;
                // what water near it gives raises the index, and the border draws back from it
                bool lakes = model.LakeBelt != null && c.Rain < TerrainModel.RiparianRainThreshold;
                double rain = lakes ? c.Rain + (TerrainModel.RiparianRainTarget - c.Rain) * model.RiverOrTerminalLakeBelt(x, z, c.Rain) : model.RiverBeltRain(x, z, c.Rain);
                if (rain > c.Rain) most = Better(most, border.SoilAt(x, z, Index(c, rain)));
                if (lakes && most != FloodEdge.Soil.Full) most = Better(most, FloodEdge.OfBelt(model.LakeBelt.SoilShare(x, z, model.LakeBeltWeight(x, z, c.Rain))));
                return most == FloodEdge.Soil.None;
            }
            bool arid = Arid(c, c.Rain);
            if (arid && model.LakeBelt is { } belt && c.Rain < TerrainModel.RiparianRainThreshold)
            {
                arid = Arid(c, c.Rain + (TerrainModel.RiparianRainTarget - c.Rain) * model.RiverOrTerminalLakeBelt(x, z, c.Rain));
                most = arid ? FloodEdge.OfBelt(belt.SoilShare(x, z, model.LakeBeltWeight(x, z, c.Rain))) : FloodEdge.Soil.Full;
                return most == FloodEdge.Soil.None;
            }
            arid = arid && Arid(c, model.RiverBeltRain(x, z, c.Rain));
            most = arid ? FloodEdge.Soil.None : FloodEdge.Soil.Full;
            return arid;
        }

        static bool Arid(in EarthData.ClimateSample c, double rain) => SoilFertility.AridGround(rain, c.DrySummer, c.PenmanFactor);
        static double Index(in EarthData.ClimateSample c, double rain) => SoilFertility.Index(rain, c.DrySummer, c.PenmanFactor);
        static FloodEdge.Soil Better(FloodEdge.Soil a, FloodEdge.Soil b) => a > b ? a : b;
    }
}
