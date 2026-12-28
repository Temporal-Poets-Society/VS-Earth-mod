namespace EarthMap.Core
{
    /// <summary>A chunk's grid of column sites (the water table's, EarthWaterTable.SiteGrid), read by the tree pick.</summary>
    public interface IColumnSites
    {
        bool SiteGrid(int chunkX, int chunkZ, int n, SiteNiche.Column[] into);
    }
}
