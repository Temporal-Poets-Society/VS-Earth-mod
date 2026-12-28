using System;

namespace EarthMap.Core
{
    /// <summary>Pure helpers over terrain columns (TerrainModel.Column).</summary>
    internal static class TerrainColumns
    {
        public const byte WaterNone = 0, WaterSea = 1, WaterLake = 2, WaterSaltLake = 3;
        /// <summary>Column.RiverOutline: inside the river outline.</summary>
        public const byte RiverInOutline = 1;
        /// <summary>Column.RiverOutline: beside the river outline.</summary>
        public const byte RiverBesideOutline = 2;
        public const byte EdgeStep = 1, EdgeChute = 2, EdgeLip = 3;
        /// <summary>A fixed pseudo-random number per column (the rocks in rapids).</summary>
        internal static uint Hash(int x, int z)
        {
            unchecked
            {
                uint h = (uint)x * 0x8da6b343u ^ (uint)z * 0xd8163841u ^ 0x52a91du;
                h ^= h >> 13; h *= 0x85ebca6bu; h ^= h >> 16;
                return h;
            }
        }

        internal static bool RapidRockAt(double x, double z)
            => (Hash((int)Math.Floor(x), (int)Math.Floor(z)) & 7) == 0;

        internal static void LakeRing(ref TerrainModel.Column c)
        {
            c.LakeRingTop = c.WaterTop;
            c.LakeHoldTop = c.Top = c.WaterTop + 1;
            c.NearLakeTop = c.WaterTop;
            c.Water = WaterNone;
            c.WaterTop = -1;
            c.IceBottom = int.MaxValue;
            c.Beach = false;
        }

        /// <summary>The glacier ice on a column (blocks), 0 without.</summary>
        internal static double IceThickness(in TerrainModel.Column c) => c.IceBottom <= c.Top ? c.Top - c.IceBottom + 1 : 0;
    }
}
