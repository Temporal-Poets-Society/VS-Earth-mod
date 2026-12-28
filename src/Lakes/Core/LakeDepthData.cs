using System;
using System.Collections.Generic;
using System.IO;

namespace EarthMap.Core
{
    /// <summary>
    /// Decision 0100 (EA-0184): each lake's real depth for lakes-glo90-5.bin's lakes (lake-depths-1.bin, in the mod;
    /// tools/bake_lake_depths.py). HydroLAKES (Messager et al. 2016, CC BY 4.0) gives every lake from 10 ha its mean depth;
    /// the bake joins lakes-glo90-5.bin's pieces into whole lakes and gives each piece of a lake that one of HydroLAKES' lakes
    /// from 1 km² lies on: its floor depth (far from the shore: the depth that, with the bed curve TerrainModel.LakeDepthAt
    /// draws, gives the lake its mean depth over its own distances to the shore), its size (area over shore length), and
    /// whether ETOPO 2022 holds its bed (then the 2′ grid's bathymetry stays). Other lakes take a depth by their area.
    /// Layout: "EMLD", int32 version, tiles across and down, int64 length and 32-byte SHA-256 of the lakes file it was made
    /// for, then a brotli block: varint tile count; per tile a varint step from the last tile index and a varint count; per
    /// entry a varint step from the last lake index, varint depth (dm), varint size (10 m), a flags byte, and in layout 2
    /// a varint outflow (0.1 m³/s).
    /// </summary>
    public sealed class LakeDepthData
    {
        public const string FileName = "lake-depths-1.bin";
        public const int FileVersion = 1;
        /// <summary>The newest layout this build reads: 1 (lake-depths-1.bin), 2 adding each lake's outflow (lake-depths-2.bin).</summary>
        public const int LayoutVersion = 2;
        /// <summary>Lake rules 1's file (the bake of 18 November 2026, in the mod); any other is refused.</summary>
        public const long FileBytes = 252_261;
        public const string FileSha256 = "81ba668e28ec519dce1fcfd7ff4017795417df6bbb1fd0cfcc4b1c84183575b2";
        /// <summary>Lake rules 2's file (EA-0228, decision 0111; in the mod): the same layout, its ETOPO test weighed by area (the
        /// Great Lakes keep ETOPO's beds) and the large natural lakes whose outlets lie beyond reach matched by level and size
        /// (Onega, Great Slave).</summary>
        public const string FileName2 = "lake-depths-2.bin";
        public const long FileBytes2 = 319_701;
        public const string FileSha2562 = "a63b4e57981aae53922ef88a990265e1d4c69745d6ff779cc0f94f1300e3b5f9";
        static readonly PinnedFile Pin1 = new(FileName, FileBytes, FileSha256), Pin2 = new(FileName2, FileBytes2, FileSha2562);
        static PinnedFile Pin(int lakeRules) => lakeRules >= 2 ? Pin2 : Pin1;

        /// <summary>Lake rules 1: a lake the depth file doesn't list (smaller than 1 km², or not found in HydroLAKES) takes
        /// HydroLAKES' median mean depth for its area class. Rows come from the embedded data/lake-area-depths-1.tsv and are the
        /// class's upper area bound in km² (exclusive) and its depth in m; the last row has no bound (NaN).</summary>
        public static readonly (double BelowKm2, double Metres)[] AreaDepths = ReadAreaDepths();

        /// <summary>Lake rules 1: the median mean depth (m) for a lake of this area (km²): the first class whose bound is
        /// none or above it; NaN falls to the last class.</summary>
        public static double MeanDepthForArea(double km2)
        {
            foreach (var row in AreaDepths)
                if (double.IsNaN(row.BelowKm2) || km2 < row.BelowKm2) return row.Metres;
            throw new InvalidOperationException("the last area class must have no bound");
        }

        /// <summary>The depth file lake rules <paramref name="lakeRules"/> read (1: lake-depths-1.bin; from 2: lake-depths-2.bin).</summary>
        public static string FileNameFor(int lakeRules) => Pin(lakeRules).Name;

        /// <summary>Whether these bytes are lake rules 1's pinned file (its size and SHA-256).</summary>
        public static bool IsExpected(byte[] bytes, out string why) => IsExpected(1, bytes, out why);
        /// <summary>Whether these bytes are the pinned file lake rules <paramref name="lakeRules"/> read.</summary>
        public static bool IsExpected(int lakeRules, byte[] bytes, out string why) => Pin(lakeRules).Matches(bytes, out why);
        /// <summary>Flag: ETOPO 2022 holds the lake's bed (the 2′ grid's lake bed is its bathymetry).</summary>
        public const byte FlagBathymetry = 1;

        /// <summary>One lake's depth: its floor depth (m, far from the shore), its size (m: area over shore length), whether
        /// ETOPO holds its bed, and (layout 2, lake-depths-2.bin) its outflow (m³/s: the largest HydroLAKES Dis_avg on it, 0
        /// in layout 1), the river the lake is made deeper than (decision 0111).</summary>
        public readonly struct Lake
        {
            public readonly float FloorMetres, SizeMetres, OutflowM3s;
            public readonly bool Bathymetry;
            public Lake(float floor, float size, bool bathymetry, float outflow = 0)
            {
                FloorMetres = floor; SizeMetres = size; Bathymetry = bathymetry; OutflowM3s = outflow;
            }
        }

        readonly Dictionary<int, (int[] Index, Lake[] Lakes)> tiles = new();
        /// <summary>The lakes file this one was made for (its length and SHA-256).</summary>
        public long LakesLength { get; private set; }
        public byte[] LakesSha256 { get; private set; }
        /// <summary>Lakes (pieces) listed.</summary>
        public int Count { get; private set; }

        public static LakeDepthData Read(byte[] file)
        {
            if (file.Length < 60 || file[0] != (byte)'E' || file[1] != (byte)'M' || file[2] != (byte)'L' || file[3] != (byte)'D')
                throw new InvalidDataException(FileName + ": not a lake depth file");
            int version = BitConverter.ToInt32(file, 4);
            if (version < 1 || version > LayoutVersion) throw new InvalidDataException("lake depth file: layout " + version + ", this build reads 1 to " + LayoutVersion);
            var d = new LakeDepthData { LakesLength = BitConverter.ToInt64(file, 16), LakesSha256 = file.AsSpan(24, 32).ToArray() };
            byte[] body;
            using (var ms = new MemoryStream(file, 56, file.Length - 56))
            using (var br = new System.IO.Compression.BrotliStream(ms, System.IO.Compression.CompressionMode.Decompress))
            using (var o = new MemoryStream())
            {
                br.CopyTo(o);
                body = o.ToArray();
            }
            int i = 0;
            int nTiles = (int)Varint(body, ref i);
            int tile = 0;
            for (int k = 0; k < nTiles; k++)
            {
                tile += (int)Varint(body, ref i);
                int n = (int)Varint(body, ref i);
                var idx = new int[n];
                var lakes = new Lake[n];
                int lake = 0;
                for (int e = 0; e < n; e++)
                {
                    lake += (int)Varint(body, ref i);
                    float depth = Varint(body, ref i) / 10f, size = Varint(body, ref i) * 10f;
                    byte flags = body[i++];
                    float outflow = version >= 2 ? Varint(body, ref i) / 10f : 0;
                    idx[e] = lake;
                    lakes[e] = new Lake(depth, size, (flags & FlagBathymetry) != 0, outflow);
                }
                d.tiles[tile] = (idx, lakes);
                d.Count += n;
            }
            return d;
        }

        static long Varint(byte[] s, ref int i)
        {
            long v = 0;
            for (int sh = 0; ; sh += 7)
            {
                byte c = s[i++];
                v |= (long)(c & 0x7F) << sh;
                if (c < 0x80) return v;
            }
        }

        /// <summary>The depth of lake <paramref name="lake"/> of tile <paramref name="tile"/> (the lakes file's numbering), or false.</summary>
        public bool TryGet(int tile, int lake, out Lake depth)
        {
            depth = default;
            if (!tiles.TryGetValue(tile, out var t)) return false;
            int k = Array.BinarySearch(t.Index, lake);
            if (k < 0) return false;
            depth = t.Lakes[k];
            return true;
        }

        static (double BelowKm2, double Metres)[] ReadAreaDepths()
        {
            var table = TsvTable.Open("lake-area-depths-1.tsv", "below_km2\tdepth_m");
            double previous = double.NegativeInfinity;
            return table.Rows(f =>
            {
                if ((f[0].Length == 0) != table.LastRow) throw table.Error("the last row, and only it, has no bound");
                double bound = table.LastRow ? double.NaN : table.Number(f[0]), depth = table.Number(f[1]);
                if (bound <= previous) throw table.Error("area bounds must be strictly rising");
                if (!(depth > 0)) throw table.Error("depth must be above 0");
                previous = bound;
                return (bound, depth);
            });
        }
    }
}
