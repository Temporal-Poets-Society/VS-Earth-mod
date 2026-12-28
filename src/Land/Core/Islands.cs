using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace EarthMap.Core
{
    /// <summary>
    /// islands.bin (tools/bake_earth.py): the islands smaller than the grid's big land (1000 km²) as GSHHG full-resolution
    /// outlines, and the 2' grid cells that change when their land is taken out of the grid. In the grid those islands were
    /// ETOPO's 1' blobs (a 0.05 km² cay as a 15 km², 50 m hill) and ETOPO had false islands on reef rims besides (the Great
    /// Bahama Bank's southern rim, the Tongue of the Ocean); with the patches those are shallow reef, and the islands come
    /// back from their outlines where they are wide enough in blocks for the world's scale (IslandLayer).
    /// </summary>
    public sealed class IslandData
    {
        public const int FileVersion = 1;

        public sealed class Island
        {
            public float AreaKm2;
            /// <summary>Highest point (m): ETOPO's, at most 3 + 100·sqrt(area).</summary>
            public float Height;
            /// <summary>Twice the distance (km) from the coast to the innermost point.</summary>
            public float WidthKm;
            public double[] Lon, Lat;
            public double MinLon, MaxLon, MinLat, MaxLat;
        }

        public struct Patch
        {
            public int Row, Col;
            public short ElevCode, Level;
            public byte Flags;
        }

        public Island[] Islands { get; private set; }
        public Patch[] Patches { get; private set; }

        /// <summary>Island data from its parts (SeaRefereeData.ApplyTo).</summary>
        internal static IslandData Create(Island[] islands, Patch[] patches) => new IslandData { Islands = islands, Patches = patches };

        /// <summary>Grid patches as the baker writes them (islands.bin, lakes.bin): cell index deltas (varint), elevation codes
        /// (i16), levels (i16), flags (u8).</summary>
        internal static Patch[] ReadPatches(byte[] b, ref int o, int nPatch, int w)
        {
            var patches = new Patch[nPatch];
            long cell = 0;
            for (int i = 0; i < nPatch; i++)
            {
                cell += (long)EarthBinary.ReadVarint(b, ref o);
                patches[i].Row = (int)(cell / w);
                patches[i].Col = (int)(cell % w);
            }
            for (int i = 0; i < nPatch; i++) patches[i].ElevCode = BitConverter.ToInt16(b, o + 2 * i);
            o += 2 * nPatch;
            for (int i = 0; i < nPatch; i++) patches[i].Level = BitConverter.ToInt16(b, o + 2 * i);
            o += 2 * nPatch;
            for (int i = 0; i < nPatch; i++) patches[i].Flags = b[o + i];
            o += nPatch;
            return patches;
        }

        public static IslandData Read(Stream s, int gridWidth)
        {
            byte[] file = EarthBinary.ReadAll(s);
            EarthBinary.Expect(file, "EMIS", 20, "islands.bin");
            int version = BitConverter.ToInt32(file, 4), w = BitConverter.ToInt32(file, 8);
            int nPatch = BitConverter.ToInt32(file, 12), nIsland = BitConverter.ToInt32(file, 16);
            if (version != FileVersion || w != gridWidth) throw new InvalidDataException("islands.bin: layout mismatch");
            byte[] b = EarthBinary.UnbrotliAll(file, 20, "islands.bin");
            int o = 0;
            var d = new IslandData { Patches = ReadPatches(b, ref o, nPatch, w), Islands = new Island[nIsland] };

            for (int i = 0; i < nIsland; i++) d.Islands[i] = new Island { AreaKm2 = BitConverter.ToSingle(b, o + 4 * i) };
            o += 4 * nIsland;
            for (int i = 0; i < nIsland; i++) d.Islands[i].Height = BitConverter.ToSingle(b, o + 4 * i);
            o += 4 * nIsland;
            for (int i = 0; i < nIsland; i++) d.Islands[i].WidthKm = BitConverter.ToSingle(b, o + 4 * i);
            o += 4 * nIsland;
            var count = new int[nIsland];
            for (int i = 0; i < nIsland; i++) count[i] = BitConverter.ToInt32(b, o + 4 * i);
            o += 4 * nIsland;
            long qx = 0, qy = 0;
            for (int i = 0; i < nIsland; i++)
            {
                var isl = d.Islands[i];
                int n = count[i];
                isl.Lon = new double[n];
                isl.Lat = new double[n];
                isl.MinLon = isl.MinLat = double.MaxValue;
                isl.MaxLon = isl.MaxLat = double.MinValue;
                for (int k = 0; k < n; k++)
                {
                    qx += EarthBinary.UnZigzag(EarthBinary.ReadVarint(b, ref o));
                    qy += EarthBinary.UnZigzag(EarthBinary.ReadVarint(b, ref o));
                    double lon = qx * 1e-5, lat = qy * 1e-5;
                    isl.Lon[k] = lon;
                    isl.Lat[k] = lat;
                    if (lon < isl.MinLon) isl.MinLon = lon;
                    if (lon > isl.MaxLon) isl.MaxLon = lon;
                    if (lat < isl.MinLat) isl.MinLat = lat;
                    if (lat > isl.MaxLat) isl.MaxLat = lat;
                }
            }
            return d;
        }
    }
}
