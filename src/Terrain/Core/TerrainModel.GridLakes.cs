using System;

namespace EarthMap.Core
{
    // TerrainModel, part: grid lake rules 1, the depth of the 2′ grid's lakes (decision 0126, EA-0406).
    public sealed partial class TerrainModel
    {
        /// <summary>The newest grid lake rules (EarthParams.GridLakeRules): 1 = the grid's lakes at their own depths.</summary>
        public const int GridLakeRulesVersion = 1;

        /// <summary>Grid lake rules 1: the depths of the grid's lakes with an invented bed (grid-lake-depths-1.bin); null
        /// in a world without them, whose lakes keep terrain.bin's beds on the land's vertical scale.</summary>
        public GridLakeDepths GridLakeDepths;

        /// <summary>Salt lake rules (EarthParams.SaltLakeRules, decision 0150, EA-0206): from 1 the slightly salty lakes of
        /// <see cref="SaltLakes"/> are fresh water. 0: every salt lake is the sea's water.</summary>
        public int SaltLakeRules;

        /// <summary>The water of a lake that the data call salt.</summary>
        public byte SaltWaterAt(double lat, double lon)
            => SaltLakeRules >= 1 && SaltLakes.At(lat, lon) == SaltLakes.Water.Fresh ? TerrainColumns.WaterLake : TerrainColumns.WaterSaltLake;

        /// <summary>Whether nothing of the sea lives in the salt lake here (salt lake rules 1).</summary>
        public bool BareSaltLakeAt(double lat, double lon) => SaltLakeRules >= 1 && SaltLakes.At(lat, lon) != SaltLakes.Water.Sea;

        /// <summary>
        /// Grid lake rules 1: a grid lake's bed, as the outlined lakes' (LakeBedTop: as deep in blocks as a sea of that depth, deeper
        /// than its river, no steeper from the shore than LakeShoreSlope). The depth is the file's, or terrain.bin's in a lake whose
        /// floor ETOPO has. terrain.bin's bed (<paramref name="oldDepth"/> metres below the level here) still says where the water
        /// ends, so the shores are those of older worlds.
        /// </summary>
        int GridLakeBedTop(double x, double z, double lat, double lon, in EarthData.TerrainSample s, int lakeTop, double oldDepth, out double depth)
        {
            depth = GridLakeDepths.At(lat, lon, out double outflow);
            if (depth <= 0) depth = oldDepth;
            depth += Math.Min(0.25 * depth, 3) * SeamNoise(n2, x, z, LakeFloorWavelength, FineOctaves);
            // the furthest shore that still holds a bed up: the deepest sea's blocks over the slope
            double reach = (Vertical.SeaLevel - Vertical.Y(-VerticalScale.Trench)) / LakeShoreSlope;
            return LakeBedTop(lakeTop, depth, GridLakeShore.Blocks(Data, Geometry, x, z, lat, lon, in s, reach), LakeRiverBlocks(outflow));
        }
    }
}
