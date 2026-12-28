namespace EarthMap.Core
{
    /// <summary>What the shore zones read of the model (ShoreZones.Keep): its scale, coasts, rivers and lake outlines.
    /// TerrainModel implements it explicitly, forwarding each read, so none of its own members becomes virtual.</summary>
    public interface IShoreZonesSource : IFinalColumns
    {
        double MetresPerBlock { get; }
        CoastLayer Coasts { get; }
        RiverNetwork Rivers { get; }
        LakeOutlineLayer LakeOutlines { get; }
    }
}
