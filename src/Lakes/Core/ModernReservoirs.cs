using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace EarthMap.Core
{
    /// <summary>
    /// (EA-0471, decision 0156) The lakes of the water mask's outlines that are reservoirs made after 1318: 13,800 that neither HydroLAKES nor Global Dam Watch has as reservoirs, so the outlines still hold them (London's in the
    /// Lee Valley, Voronezh's, Minsk's). A world with modern reservoir rules 1 leaves them out as if the outlines had none there; the land lies at GLO-90's height of the water. data/modern-reservoirs-1.bin (tools/ModernReservoirs)
    /// names them by tile and number in the one outlines file it was made for. Immutable, thread-safe.
    /// File: "EMMR", version, the outlines' version, the count of pieces; then a brotli stream of varints: per tile the gap from the tile before, the count, and each number's gap from the one before.
    /// </summary>
    public sealed class ModernReservoirs
    {
        /// <summary>The newest rules (EarthParams.ModernReservoirRules).</summary>
        public const int RulesVersion = 1;
        public const string FileName = "modern-reservoirs-1.bin";
        const string Magic = "EMMR";
        const int FileVersion = 1, HeaderBytes = 16;

        readonly Dictionary<int, HashSet<int>> byTile = new();
        /// <summary>The lake outlines (LakeOutlineData's version) whose numbers these are.</summary>
        public int OutlinesVersion { get; private set; }
        public int Count { get; private set; }

        /// <summary>The embedded list.</summary>
        public static ModernReservoirs Load()
        {
            using var s = typeof(ModernReservoirs).Assembly.GetManifestResourceStream("EarthMap." + FileName) ?? throw new FileNotFoundException(FileName + " is not in this build");
            return Read(EarthBinary.ReadAll(s));
        }

        public static ModernReservoirs Read(byte[] file)
        {
            EarthBinary.Expect(file, Magic, HeaderBytes, FileName);
            if (BitConverter.ToInt32(file, 4) != FileVersion) throw new InvalidDataException(FileName + ": version mismatch");
            var list = new ModernReservoirs { OutlinesVersion = BitConverter.ToInt32(file, 8), Count = BitConverter.ToInt32(file, 12) };
            byte[] b = EarthBinary.UnbrotliAll(file, HeaderBytes, FileName);
            int o = 0, tile = -1, read = 0;
            while (o < b.Length)
            {
                tile += 1 + (int)EarthBinary.ReadVarint(b, ref o);
                int n = (int)EarthBinary.ReadVarint(b, ref o), lake = -1;
                var here = list.byTile[tile] = new HashSet<int>(n);
                for (int i = 0; i < n; i++) here.Add(lake += 1 + (int)EarthBinary.ReadVarint(b, ref o));
                read += n;
            }
            if (read != list.Count) throw new InvalidDataException(FileName + ": " + read + " pieces, not " + list.Count);
            return list;
        }

        /// <summary>The list for these lake outlines; null for outlines it was not made for.</summary>
        public static ModernReservoirs For(LakeOutlineData lakes) => Load() is { } list && list.OutlinesVersion == lakes.Version ? list : null;

        /// <summary>The numbers of the lakes in a tile that are left out; null for none.</summary>
        public IReadOnlySet<int> In(int tile) => byTile.TryGetValue(tile, out var here) ? here : null;

        /// <summary>The file for a list of pieces (tools/ModernReservoirs).</summary>
        public static byte[] Write(int outlinesVersion, IEnumerable<(int Tile, int Lake)> pieces)
        {
            var body = new MemoryStream();
            void Varint(int v) { for (; v > 127; v >>= 7) body.WriteByte((byte)(v & 127 | 128)); body.WriteByte((byte)v); }
            int tile = -1, count = 0;
            foreach (var g in pieces.Distinct().GroupBy(p => p.Tile).OrderBy(g => g.Key))
            {
                Varint(g.Key - tile - 1); Varint(g.Count()); tile = g.Key;
                int lake = -1;
                foreach (int k in g.Select(p => p.Lake).OrderBy(k => k)) { Varint(k - lake - 1); lake = k; count++; }
            }
            var file = new MemoryStream();
            using (var w = new BinaryWriter(file, System.Text.Encoding.ASCII, true)) { w.Write(Magic.ToCharArray()); w.Write(FileVersion); w.Write(outlinesVersion); w.Write(count); }
            using (var packed = new BrotliStream(file, CompressionLevel.SmallestSize, true)) packed.Write(body.ToArray());
            return file.ToArray();
        }
    }
}
