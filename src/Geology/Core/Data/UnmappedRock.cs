using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>
    /// Geology rules 7 (EA-0407, EA-0437): a plausible rock for land whose rock nobody has mapped, most of it under the ice of Greenland and
    /// Antarctica. It is no data: each piece of about 300 km copies mapped land elsewhere with the same kind of crust
    /// (tools/ore-maps/borrowed_land.py), and an island copies other islands (bare_islands.py), of its published rock where we know one. The ore maps copy the same land, so rock
    /// and ore agree. Cells of 0.1 degree.
    /// </summary>
    public sealed class UnmappedRock
    {
        /// <summary>The file by its bytes, made from open maps alone: worlds save its name alone (GeologyFingerprint), so other rock needs another name and other rules.</summary>
        static readonly PinnedFile Pinned = new(FileName, 102_017, "399ccac71e34397337823b0574bda6937906d1cb6dbbca7fab8c876473ba49a9");
        const string FileName = "rock-unmapped-3.bin";
        /// <summary>A constant: the ruler reads it by reflection.</summary>
        public const string Asset = "earth:config/" + FileName;
        /// <summary>Numbers of the grid that name no rock: all other land and the sea, and added land with mapped rock.</summary>
        const byte Elsewhere = 0, Mapped = 1, FirstCode = 2;
        /// <summary>GLiM's first levels that are no rock: loose ground, water, ice, no data.</summary>
        static readonly string[] NoRock = { "su", "wb", "ig", "nd" };
        const string Ice = "ig";
        /// <summary>The seeds that replace the square cells, so that contacts are irregular: how far they lie off the middle (cells), and their salts.</summary>
        const double Jitter = .45;
        const int SaltX = 7207, SaltZ = 7411, Around = 2;

        readonly int rows, cols;
        readonly string[] codes;
        readonly byte[] grid;
        public string Name { get; }

        public UnmappedRock(string name, byte[] file)
        {
            Name = name;
            if (name != Pinned.Name || !Pinned.Matches(file)) throw new InvalidDataException(name + " is not the unmapped rock this Earth reads (" + Pinned.Name + ", " + Pinned.Bytes + " bytes, SHA-256 " + Pinned.Sha256 + ")");
            if (Encoding.ASCII.GetString(file, 0, 4) != "ERU1") throw new FormatException(name + " is not a map of unmapped rock");
            int length = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4));
            using var head = JsonDocument.Parse(file.AsMemory(8, length));
            rows = head.RootElement.GetProperty("rows").GetInt32(); cols = head.RootElement.GetProperty("cols").GetInt32();
            codes = head.RootElement.GetProperty("codes").EnumerateArray().Select(c => c.GetString()).ToArray();
            grid = new byte[rows * cols];
            using var body = new BrotliStream(new MemoryStream(file, 8 + length, file.Length - 8 - length), CompressionMode.Decompress);
            body.ReadExactly(grid);
            if (grid.Max() >= FirstCode + codes.Length) throw new FormatException(name + " names a rock it does not list");
        }

        static bool IsRock(string code) => code != null && code.Length >= 2 && !NoRock.Contains(code.Substring(0, 2));

        /// <summary>The GLiM code of the rock this place borrows, or null where the rock map decides: on all land outside the added land and those islands,
        /// where rock shows, and under the edge of the ice, where the nearest bare rock goes on.</summary>
        public string CodeAt(double lat, double lon, in RockMap.Cell mapped)
        {
            double v = (90 - lat) * rows / 180, u = (lon + 180) * cols / 360;
            int row = Math.Clamp((int)Math.Floor(v), 0, rows - 1), col = (int)Math.Floor(u);
            if (grid[row * cols + Wrap(col)] == Elsewhere) return null;
            bool known = IsRock(mapped.Rock);
            if (known && mapped.Surface?.StartsWith(Ice, StringComparison.Ordinal) != true) return null;
            double nearest = double.MaxValue, nearestCode = double.MaxValue;
            byte code = Elsewhere;
            for (int r = Math.Max(0, row - Around); r <= Math.Min(rows - 1, row + Around); r++)
                for (int c = col - Around; c <= col + Around; c++)
                {
                    int at = Wrap(c);
                    byte own = grid[r * cols + at];
                    if (own == Elsewhere) continue;
                    double x = c + .5 + Jitter * (2 * StableHash.Unit(0, at, r, 0, SaltX) - 1) - u, z = r + .5 + Jitter * (2 * StableHash.Unit(0, at, r, 0, SaltZ) - 1) - v, away = x * x + z * z;
                    nearest = Math.Min(nearest, away);
                    if (own >= FirstCode && away < nearestCode) { nearestCode = away; code = own; }
                }
            return code == Elsewhere || known && nearest < nearestCode ? null : codes[code - FirstCode];
        }

        int Wrap(int col) => (col % cols + cols) % cols;
    }
}
