using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>
    /// EA-0350: the river basins each of the game's freshwater fish lives in (assets/earth/config/freshwater-fish.json, made by
    /// tools/fish/build.py). A basin is where a river fish can swim to, so it is the whole range: no climate is asked.
    /// </summary>
    public sealed class RiverFish
    {
        public const string Asset = "freshwater-fish.json";
        /// <summary>How the game's codes of freshwater fish begin: "fish-freshwater-perch-yellow-adult".</summary>
        public const string Family = "fish-freshwater-";

        readonly string[] fish;
        readonly int perDegree;
        /// <summary>Per land (the basins with the same fish): whether each fish lives there.</summary>
        readonly bool[][] lands;
        readonly ushort[] grid;
        readonly ConcurrentDictionary<string, int> byPath = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);

        public RiverFish(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.GetProperty("version").GetInt32() != 1) throw new FormatException(Asset + ": unsupported version");
            perDegree = root.GetProperty("perDegree").GetInt32();
            fish = root.GetProperty("fish").EnumerateArray().Select(f => f.GetString()).ToArray();
            lands = root.GetProperty("lands").EnumerateArray().Select(l =>
            {
                var lives = new bool[fish.Length];
                foreach (var f in l.EnumerateArray()) lives[f.GetInt32()] = true;
                return lives;
            }).ToArray();
            using var unpacked = new MemoryStream();
            using (var packed = new ZLibStream(new MemoryStream(root.GetProperty("grid").GetBytesFromBase64()), CompressionMode.Decompress)) packed.CopyTo(unpacked);
            var bytes = unpacked.ToArray();
            if (perDegree < 1 || bytes.Length != 180 * perDegree * 360 * perDegree * 2) throw new FormatException(Asset + ": the grid has a wrong size");
            grid = new ushort[bytes.Length / 2];
            for (int i = 0; i < grid.Length; i++)
                if ((grid[i] = (ushort)(bytes[2 * i] | bytes[2 * i + 1] << 8)) >= lands.Length) throw new FormatException(Asset + ": the grid names a land that isn't there");
        }

        /// <summary>The fish with a range, as the game's codes name them ("perch-yellow").</summary>
        public IReadOnlyList<string> Fish => fish;

        /// <summary>Whether this is one of those fish (entity code path).</summary>
        public bool Knows(string path) => IndexOf(path) >= 0;

        /// <summary>Whether such a fish lives in the rivers and lakes of a place; false for any other animal.</summary>
        public bool Lives(string path, double lat, double lon) => IndexOf(path) is >= 0 and var i && LandAt(lat, lon)[i];

        /// <summary>The fish of a place's rivers and lakes.</summary>
        public IEnumerable<string> At(double lat, double lon)
        {
            var land = LandAt(lat, lon);
            return fish.Where((_, i) => land[i]);
        }

        bool[] LandAt(double lat, double lon)
        {
            int cols = 360 * perDegree;
            int row = Math.Clamp((int)((90 - lat) * perDegree), 0, 180 * perDegree - 1), col = (int)Math.Floor((lon + 180) * perDegree) % cols;
            return lands[grid[row * cols + (col < 0 ? col + cols : col)]];
        }

        int IndexOf(string path) => byPath.TryGetValue(path, out int i) ? i : byPath.GetOrAdd(path, Resolve(path));

        int Resolve(string path) => Array.FindIndex(fish, f => path.StartsWith(Family + f, StringComparison.Ordinal)
            && (path.Length == Family.Length + f.Length || path[Family.Length + f.Length] == '-'));
    }
}