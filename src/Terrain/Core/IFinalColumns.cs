namespace EarthMap.Core
{
    /// <summary>TerrainModel implements this explicitly, so none of its own members becomes virtual.</summary>
    public interface IFinalColumns
    {
        EarthGeometry Geometry { get; }
        VerticalScale Vertical { get; }
        int SeaLevel { get; }
        EarthData Data { get; }
        TerrainModel.Column GetColumn(double x, double z);
        /// <summary>Grid lake rules 1 (decision 0126): the rock layers' reference surface (GeologyReference) reads a lake at its
        /// level, not at terrain.bin's bed.</summary>
        bool RockReadsLakeLevel { get; }
    }
}
