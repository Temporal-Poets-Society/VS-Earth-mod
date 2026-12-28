using System;

namespace EarthMap.Core
{
    /// <summary>
    /// The position hashes and the value noise that saved worlds depend on, bit for bit: each is part of generation in worlds
    /// already made (rock contacts, ground, ores, trees, ponds, turf), so none of them may ever change. New code takes one of
    /// these instead of writing another.
    /// </summary>
    public static class StableHash
    {
        /// <summary>[0,1) from a seed, a block and a salt (53 bits): the 0.12.2 ore hash, a splitmix64 finaliser. Ore placement,
        /// the rock contacts and much of the ground read it.</summary>
        public static double Unit(long seed, int x, int y, int z, int salt)
        {
            unchecked
            {
                ulong v = (ulong)seed ^ (uint)x * 0x9E3779B185EBCA87UL ^ (uint)y * 0xC2B2AE3D27D4EB4FUL ^ (uint)z * 0x165667B19E3779F9UL ^ (uint)salt;
                v ^= v >> 30; v *= 0xbf58476d1ce4e5b9UL; v ^= v >> 27; v *= 0x94d049bb133111ebUL; v ^= v >> 31;
                return (v >> 11) * (1.0 / 9007199254740992.0);
            }
        }
        /// <summary>[0,1) from a column alone (53 bits, no seed): tall grass kept by the ground cover rules (GroundCover.Keeps).</summary>
        public static double Column(int x, int z)
        {
            unchecked
            {
                ulong h = (ulong)(uint)x * 0x9E3779B97F4A7C15UL ^ (ulong)(uint)z * 0xC2B2AE3D27D4EB4FUL ^ 0x5A17D9A2E3C1B7F1UL;
                h ^= h >> 31; h *= 0xBF58476D1CE4E5B9UL; h ^= h >> 27; h *= 0x94D049BB133111EBUL; h ^= h >> 31;
                return (h >> 11) * (1.0 / (1UL << 53));
            }
        }
        /// <summary>[0,1) from two ints (24 bits, no seed): volcano ash edges and crater phases (geothermal rules 2, VolcanoPlan).</summary>
        public static double Unit24(int x, int z)
        {
            unchecked
            {
                uint h = (uint)x * 73856093u ^ (uint)z * 19349663u;
                h ^= h >> 13;
                h *= 0x5bd1e995u;
                h ^= h >> 15;
                return (h & 0xFFFFFF) / 16777216.0;
            }
        }

        static double Smooth(double t) => t * t * (3 - 2 * t);
        /// <summary>Smooth value noise in [0,1] on a unit lattice, from <see cref="Unit"/> at the lattice nodes (0.12.2's
        /// geology contact noise; the ground, turf and gravel masks read it too).</summary>
        public static double Noise(double x, double z, long seed, int salt)
        {
            int ix = (int)Math.Floor(x), iz = (int)Math.Floor(z);
            double tx = Smooth(x - ix), tz = Smooth(z - iz);
            double a = Unit(seed, ix, 0, iz, salt), b = Unit(seed, ix + 1, 0, iz, salt);
            double c = Unit(seed, ix, 0, iz + 1, salt), d = Unit(seed, ix + 1, 0, iz + 1, salt);
            return (a + (b - a) * tx) * (1 - tz) + (c + (d - c) * tx) * tz;
        }
    }
}
