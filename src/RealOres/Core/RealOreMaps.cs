using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace EarthMap.Core
{
    /// <summary>What the ground is for one ore: it cannot hold it, its rock could, its geology makes it likely, or it is known there.</summary>
    public enum RealOreLevel { Cannot, Possible, Likely, Known }

    /// <summary>The files real ores are made from. Worlds save the rules number alone (<see cref="EarthParams.RealOres"/>), so other files need another number.</summary>
    public sealed record RealOreFiles(PinnedFile Levels, string Directions, string Places)
    {
        /// <summary>Rules 4 (EA-0438): from open maps alone, with Argentina's own and a few guessed belts (decision 0134). The files of rules 1 to 3 are gone
        /// (<see cref="EarthParams.RulesWithdrawn"/>, decision 0133).</summary>
        public static readonly RealOreFiles Shipped = new(new("ore-levels-7.bin", 4_351_052, "bce2ece84c18415e0ddbaf117c6a1e0066e331d157c3ee4ac68109dbd120d199"), "ore-directions-3.bin", "ore-places-2.json");
    }

    /// <summary>Where: the four levels of ground of each map, in cells of 0.1 degrees (ore-levels-7.bin, made by tools/ore-types/pack_for_game.py).
    /// Only the server reads it, so it is in Earth's data store and not in the mod, which the Mod DB lets be 40 MB (decision 0066).</summary>
    public sealed class RealOreLevels
    {
        /// <summary>The map from the data store. Not in EarthDataStore.Files, which every new world needs whole, until the data release has it.</summary>
        public static RealOreLevels Load(string earthFolder)
        {
            var file = RealOreFiles.Shipped.Levels;
            string path = EarthDataStore.PathOf(earthFolder, file.Name);
            if (!File.Exists(path)) throw new FileNotFoundException(file.Name + " is not in " + EarthDataStore.Folder(earthFolder), path);
            byte[] bytes = File.ReadAllBytes(path);
            if (!file.Matches(bytes)) throw new InvalidDataException(path + " is not the map of ores this Earth reads (" + file.Bytes + " bytes, SHA-256 " + file.Sha256 + ")");
            return new RealOreLevels(bytes);
        }

        readonly int rows, cols;
        readonly Dictionary<string, int> maps = new(StringComparer.Ordinal);
        /// <summary>One bit a cell: is it land? And the land cells before each 64, so that only land is kept.</summary>
        readonly ulong[] land;
        readonly int[] before;
        /// <summary>One bit a cell: does it belong to Greenland or Antarctica? Null in a file that names no ice lands.</summary>
        readonly byte[] iceLands;
        /// <summary>For each map the levels of the land cells, four in a byte.</summary>
        readonly byte[][] levels;

        public RealOreLevels(byte[] file)
        {
            if (Encoding.ASCII.GetString(file, 0, 4) != "EOL1") throw new InvalidDataException("not a map of ore levels");
            int length = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4));
            using var head = JsonDocument.Parse(file.AsMemory(8, length));
            rows = head.RootElement.GetProperty("rows").GetInt32(); cols = head.RootElement.GetProperty("cols").GetInt32();
            int cells = head.RootElement.GetProperty("land").GetInt32();
            foreach (var name in head.RootElement.GetProperty("maps").EnumerateArray()) maps[name.GetString()] = maps.Count;

            using var body = new BrotliStream(new MemoryStream(file, 8 + length, file.Length - 8 - length), CompressionMode.Decompress);
            var bits = new byte[(rows * cols + 7) / 8];
            body.ReadExactly(bits);
            land = new ulong[(rows * cols + 63) / 64]; before = new int[land.Length];
            Buffer.BlockCopy(bits, 0, land, 0, bits.Length);
            if (head.RootElement.TryGetProperty("iceLands", out _)) body.ReadExactly(iceLands = new byte[bits.Length]);
            for (int i = 1; i < land.Length; i++) before[i] = before[i - 1] + BitOperations.PopCount(land[i - 1]);
            levels = new byte[maps.Count][];
            for (int m = 0; m < levels.Length; m++) body.ReadExactly(levels[m] = new byte[(cells + 3) / 4]);
            Parallel.ForEach(levels, FromNeighbours);
        }

        bool IsLand(int cell) => (land[cell >> 6] >> (cell & 63) & 1) != 0;
        static int Two(byte[] packed, int i) => packed[i >> 2] >> (i & 3) * 2 & 3;

        /// <summary>The file holds how each cell differs from what its left, upper and upper left neighbours say.</summary>
        void FromNeighbours(byte[] packed)
        {
            var grid = new byte[rows * cols];
            for (int row = 0, cell = 0, n = 0; row < rows; row++)
                for (int col = 0; col < cols; col++, cell++)
                {
                    if (!IsLand(cell)) continue;
                    int left = col > 0 ? grid[cell - 1] : 0, up = row > 0 ? grid[cell - cols] : 0, corner = row > 0 && col > 0 ? grid[cell - cols - 1] : 0;
                    int level = (left == corner ? up : left) + Two(packed, n) & 3;
                    grid[cell] = (byte)level;
                    packed[n >> 2] = (byte)(packed[n >> 2] & ~(3 << (n & 3) * 2) | level << (n & 3) * 2);
                    n++;
                }
        }

        /// <summary>The number of a map, -1 when the file has none of this name.</summary>
        public int Map(string name) => maps.TryGetValue(name, out int m) ? m : -1;

        int CellOf(double lat, double lon)
        {
            int row = Math.Clamp((int)Math.Floor((90 - lat) * rows / 180), 0, rows - 1), col = (int)Math.Floor((lon + 180) * cols / 360) % cols;
            return row * cols + (col < 0 ? col + cols : col);
        }

        /// <summary>Is this ground on the maps at all?</summary>
        public bool IsLand(double lat, double lon) => IsLand(CellOf(lat, lon));

        /// <summary>Does this ground belong to Greenland or Antarctica?</summary>
        public bool IsIceLand(double lat, double lon) => iceLands != null && CellOf(lat, lon) is var cell && (iceLands[cell >> 3] >> (cell & 7) & 1) != 0;

        public RealOreLevel At(int map, double lat, double lon)
        {
            int cell = CellOf(lat, lon);
            if (!IsLand(cell)) return RealOreLevel.Cannot;
            return (RealOreLevel)Two(levels[map], before[cell >> 6] + BitOperations.PopCount(land[cell >> 6] & (1UL << (cell & 63)) - 1));
        }
    }

    /// <summary>Which way the land runs, in cells of 0.25 degrees (ore-directions-3.bin): along mountain chains and bands of rock.</summary>
    public sealed class RealOreDirections
    {
        const byte None = 255;
        const double Step = .75;
        readonly int rows, cols;
        readonly byte[] grid;

        public RealOreDirections(byte[] file)
        {
            if (Encoding.ASCII.GetString(file, 0, 4) != "EOD1") throw new InvalidDataException("not a map of directions");
            rows = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(4)); cols = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(6));
            grid = new byte[rows * cols];
            using var body = new BrotliStream(new MemoryStream(file, 8, file.Length - 8), CompressionMode.Decompress);
            body.ReadExactly(grid);
        }

        /// <summary>Compass degrees, 0 to 180; null where the land has no clear direction.</summary>
        public double? At(double lat, double lon)
        {
            int row = Math.Clamp((int)Math.Floor((90 - lat) * rows / 180), 0, rows - 1), col = ((int)Math.Floor((lon + 180) * cols / 360) % cols + cols) % cols;
            byte value = grid[row * cols + col];
            return value == None ? null : value * Step;
        }
    }

    /// <summary>One known place: a mine or a district, or a coalfield that only tells which coal its land holds.</summary>
    public sealed record RealOrePlace(string Name, double Lat, double Lon, double Km, int Size, double? Direction, bool IsKnown);

    /// <summary>The known places (ore-places-2.json), by the map they belong to, and the coalfields by their coal.</summary>
    public sealed class RealOrePlaces
    {
        public Dictionary<string, RealOrePlace[]> ByMap { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, RealOrePlace[]> Coalfields { get; } = new(StringComparer.Ordinal);

        public RealOrePlaces(string json)
        {
            using var file = JsonDocument.Parse(json);
            foreach (var map in file.RootElement.GetProperty("places").EnumerateObject()) ByMap[map.Name] = map.Value.EnumerateArray().Select(Read).ToArray();
            foreach (var coal in file.RootElement.GetProperty("coal").EnumerateObject()) Coalfields[coal.Name] = coal.Value.EnumerateArray().Select(Read).ToArray();
        }

        static RealOrePlace Read(JsonElement p)
        {
            int n = p.GetArrayLength();
            return new RealOrePlace(p[0].GetString(), p[1].GetDouble(), p[2].GetDouble(), p[3].GetDouble(), p[4].GetInt32(), n > 5 && p[5].ValueKind == JsonValueKind.Number ? p[5].GetDouble() : null, n < 7);
        }
    }

    /// <summary>Which coal: a basin holds the kind of coal of its nearest coalfield.</summary>
    public sealed class CoalOfBasin
    {
        readonly (double X, double Y, double Z, string Coal)[] fields;

        public CoalOfBasin(RealOrePlaces places)
            => fields = places.Coalfields.SelectMany(c => c.Value.Select(p => { var (x, y, z) = OnSphere(p.Lat, p.Lon); return (x, y, z, c.Key); })).ToArray();

        static (double, double, double) OnSphere(double lat, double lon)
        {
            double a = lat * Math.PI / 180, o = lon * Math.PI / 180;
            return (Math.Cos(a) * Math.Cos(o), Math.Cos(a) * Math.Sin(o), Math.Sin(a));
        }

        public string At(double lat, double lon)
        {
            var (x, y, z) = OnSphere(lat, lon);
            double nearest = -2; string coal = null;
            foreach (var f in fields)
            {
                double near = f.X * x + f.Y * y + f.Z * z;
                if (near > nearest) { nearest = near; coal = f.Coal; }
            }
            return coal;
        }
    }
}
