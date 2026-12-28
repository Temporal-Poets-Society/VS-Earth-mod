using System;

namespace EarthMap.Core
{
    // Draw one value per warped patch so shares apply to land area rather than columns.
    static class Patches
    {
        const double WarpFrequency = .7, WarpAmplitude = .6;
        internal static double Unit(double lat, double lon, long seed, double cellDegrees, int warpSaltX, int warpSaltZ, int salt)
        {
            double x = lon * Math.Cos(lat * Math.PI / 180) / cellDegrees, z = lat / cellDegrees;
            double wx = x + (StableHash.Noise(x * WarpFrequency, z * WarpFrequency, seed, warpSaltX) * 2 - 1) * WarpAmplitude;
            double wz = z + (StableHash.Noise(x * WarpFrequency, z * WarpFrequency, seed, warpSaltZ) * 2 - 1) * WarpAmplitude;
            return StableHash.Unit(seed, (int)Math.Floor(wx), 0, (int)Math.Floor(wz), salt);
        }
    }
}
