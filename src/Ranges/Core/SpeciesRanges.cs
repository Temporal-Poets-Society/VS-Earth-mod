using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace EarthMap.Core
{
    /// <summary>
    /// Where every species Earth knows lives (assets/earth/config/ranges.bin, tools/ranges, decision 0124): its part of the
    /// world, by natural regions, and the climate there. <see cref="PlaceAt"/> reads a place once; each species then answers
    /// from it (<see cref="SpeciesRange.Suits"/>). Immutable; safe on any thread.
    /// </summary>
    public sealed class SpeciesRanges
    {
        public const string Asset = "earth:config/ranges.bin";
        const string Magic = "ERG1";
        /// <summary>What an animal's key begins with.</summary>
        public const string AnimalKey = "animal/";
        const int Rows = 1800, Cols = 3600;
        const double CellsPerDegree = 10;

        readonly int block, blockCols;
        /// <summary>Per cell, which of its square's regions it is in (<see cref="Nowhere"/>: none).</summary>
        readonly byte[] local;
        const byte Nowhere = 255;
        /// <summary>Per square, where its pieces begin in <see cref="rank"/>.</summary>
        readonly int[] first;
        /// <summary>Per piece (a region inside a square), its place in the species' values.</summary>
        readonly int[] rank;
        readonly Dictionary<string, SpeciesRange> species = new Dictionary<string, SpeciesRange>(StringComparer.Ordinal);

        public IReadOnlyCollection<string> Keys => species.Keys;

        /// <summary>The species' range, or null when the file has none under this key ("plant/olea-europaea",
        /// "tree/game:scotspine", "animal/canis-lupus").</summary>
        public SpeciesRange Find(string key) => key != null && species.TryGetValue(key, out var s) ? s : null;

        public SpeciesRanges(byte[] file)
        {
            if (file == null || file.Length < 32 + SHA256.HashSizeInBytes || Encoding.ASCII.GetString(file, 0, 4) != Magic) throw new FormatException("not a range file (ERG1)");
            // the species are unpacked while land is made, where damage would come too late
            int end = file.Length - SHA256.HashSizeInBytes;
            if (!SHA256.HashData(file.AsSpan(0, end)).AsSpan().SequenceEqual(file.AsSpan(end))) throw new FormatException("range file is damaged");
            using var r = new BinaryReader(new MemoryStream(file, false));
            r.ReadInt32();
            block = r.ReadInt32();
            if (block <= 0 || Rows % block != 0 || Cols % block != 0 || block * block > Nowhere) throw new FormatException("range file has a bad header");
            blockCols = Cols / block;
            var soft = new float[SpeciesRange.Numbers];
            for (int i = 0; i < soft.Length; i++) soft[i] = r.ReadSingle();
            int count = r.ReadInt32(), mapLength = r.ReadInt32();
            int map = (int)r.BaseStream.Position;
            local = new byte[Rows * Cols];
            first = new int[Rows / block * blockCols];
            rank = Pieces(MemoryMarshal.Cast<byte, ushort>(Inflate(file, map, mapLength, Rows * Cols * sizeof(ushort))));
            r.BaseStream.Position = map + mapLength;
            var index = new (string Key, float[] Limits, int Parts, int Steps)[count];
            for (int i = 0; i < count; i++)
            {
                string key = Encoding.ASCII.GetString(r.ReadBytes(r.ReadByte()));
                var limits = new float[2 * SpeciesRange.Numbers];
                for (int k = 0; k < limits.Length; k++) limits[k] = r.ReadSingle();
                index[i] = (key, limits, r.ReadInt32(), r.ReadInt32());
            }
            int at = (int)r.BaseStream.Position;
            foreach (var (key, limits, parts, steps) in index)
            {
                int from = at;
                // unpacked when first asked: a world uses the plants and animals its mods bring
                species.Add(key, new SpeciesRange(limits, soft, key.StartsWith(AnimalKey, StringComparison.Ordinal), room => (Inflate(file, from, parts, (rank.Length + 1) / 2, room == null ? null : room.Parts),
                    steps == 0 ? null : Inflate(file, from + parts, steps, LivingPlace.StepRows * LivingPlace.StepCols, room == null ? null : room.Steps))));
                at += parts + steps;
            }
            if (at != end) throw new FormatException("range file is truncated");
        }

        /// <param name="room">Where to unpack, which may be longer; null: a new array.</param>
        static byte[] Inflate(byte[] file, int from, int length, int size, Func<int, byte[]> room = null)
        {
            if (length < 0 || from < 0 || (long)from + length > file.Length) throw new FormatException("range file is truncated");
            var data = room == null ? new byte[size] : room(size);
            using var z = new DeflateStream(new MemoryStream(file, from, length, false), CompressionMode.Decompress);
            z.ReadExactly(data, 0, size);
            return data;
        }

        /// <summary>Numbers the pieces of regions in the squares as tools/ranges/pack.py does: by region, then by square.</summary>
        int[] Pieces(ReadOnlySpan<ushort> regions)
        {
            var order = new List<long>();
            Span<ushort> here = stackalloc ushort[block * block];
            for (int b = 0; b < first.Length; b++)
            {
                int n = 0, top = b / blockCols * block, left = b % blockCols * block;
                first[b] = order.Count;
                for (int r = top; r < top + block; r++)
                    for (int c = left; c < left + block; c++)
                    {
                        ushort region = regions[r * Cols + c];
                        int k = region == 0 ? Nowhere : here.Slice(0, n).IndexOf(region);
                        if (k < 0)
                        {
                            here[k = n++] = region;
                            order.Add(((long)region << 32) | (uint)b);
                        }
                        local[r * Cols + c] = (byte)k;
                    }
            }
            var keys = order.ToArray();
            var pieces = new int[keys.Length];
            for (int i = 0; i < pieces.Length; i++) pieces[i] = i;
            Array.Sort(keys, pieces);
            var ranks = new int[pieces.Length];
            for (int i = 0; i < pieces.Length; i++) ranks[pieces[i]] = i;
            return ranks;
        }

        int Piece(int row, int col)
        {
            if ((uint)row >= Rows) return -1;
            col = ((col % Cols) + Cols) % Cols;
            byte k = local[row * Cols + col];
            return k == Nowhere ? -1 : rank[first[row / block * blockCols + col / block] + k];
        }

        /// <summary>What a place offers a species: where it lies, and its climate.</summary>
        public LivingPlace PlaceAt(EarthData data, double lat, double lon) => PlaceAt(data, data.SampleClimate(lat, lon), lat, lon);

        /// <summary><see cref="PlaceAt(EarthData, double, double)"/> with the place's climate already sampled.</summary>
        public LivingPlace PlaceAt(EarthData data, in EarthData.ClimateSample climate, double lat, double lon)
        {
            FireRegime.Summer(data.Weather, lat, lon, 0, out _, out double summerRain);
            var p = new LivingPlace(lat, lon, climate, summerRain);
            // between the middles of four cells, so that a region's edge is a belt and not a line; the sea has no say
            double r = (90 - lat) * CellsPerDegree - .5, c = (lon + 180) * CellsPerDegree - .5;
            int r0 = (int)Math.Floor(r), c0 = (int)Math.Floor(c);
            double tr = r - r0, tc = c - c0;
            p.Set(Piece(r0, c0), (1 - tr) * (1 - tc), Piece(r0, c0 + 1), (1 - tr) * tc, Piece(r0 + 1, c0), tr * (1 - tc), Piece(r0 + 1, c0 + 1), tr * tc);
            return p;
        }

        static readonly object sharedLock = new object();
        static WeakReference<SpeciesRanges> shared;
        static (int Length, ulong Hash) sharedOf;

        /// <summary>One reading of the same file for every mechanic that asks (plants, trees, animals).</summary>
        public static SpeciesRanges Shared(byte[] file)
        {
            var key = (file?.Length ?? 0, file == null ? 0 : WeatherNoise.Fnv1a(file));
            lock (sharedLock)
            {
                if (shared != null && sharedOf == key && shared.TryGetTarget(out var held)) return held;
                var read = new SpeciesRanges(file);
                shared = new WeakReference<SpeciesRanges>(read);
                sharedOf = key;
                return read;
            }
        }
    }
}