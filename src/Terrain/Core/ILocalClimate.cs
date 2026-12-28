namespace EarthMap.Core
{
    /// <summary>The model's local climate, read by the regional fauna climate (RegionalFaunaClimate.At). TerrainModel
    /// implements it explicitly, forwarding each call, so none of its own members becomes virtual.</summary>
    public interface ILocalClimate : IFinalColumns
    {
        void ClimateAt(double lat, double lon, out double temperature, out double rain, out double surfaceY);
        double RiparianRain(double x, double z, double rain);
    }
}
