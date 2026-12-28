using System;
using System.Collections.Generic;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>
    /// Where each kind of the game's reeds lives (src/Reeds/README.md, decision 0136): the botanical countries of the plants its block stands
    /// for and the warmth they need. Rain is not asked: a reed stands in water. From assets/earth/config/reeds.json; immutable.
    /// </summary>
    public sealed class ReedLands
    {
        public const string Asset = "earth:config/reeds.json";
        const int FileVersion = 1;

        /// <summary>One kind of reed, as the file has it.</summary>
        public sealed class Kind
        {
            public string Name { get; set; }
            /// <summary>What its blocks' codes begin with.</summary>
            public string Block { get; set; }
            /// <summary>The plants the block stands for.</summary>
            public string[] Plants { get; set; }
            public string[] Regions { get; set; }
            /// <summary>Warmest month (°C) from which its summer is warm enough, however short.</summary>
            public double? MinWarmMonth { get; set; }
            /// <summary>Yearly mean (°C) from which it grows without a warm month, its season being long.</summary>
            public double? OrMinMean { get; set; }
            /// <summary>Coldest month (°C) it survives.</summary>
            public double? MinColdMonth { get; set; }
            public string Reason { get; set; }
            internal RegionSet Lands;

            /// <summary>Whether it lives in a botanical country with this climate at the water's height.</summary>
            public bool Lives(int region, double mean, double cold, double warm)
                => region >= 0 && Lands.Contains(region) && !(cold < MinColdMonth) && !(warm < MinWarmMonth && !(mean >= OrMinMean));
        }
        sealed class File
        {
            public int Version { get; set; }
            public Kind[] Kinds { get; set; }
        }

        public BotanicalRegions Geography { get; }
        public IReadOnlyList<Kind> Kinds { get; }

        public ReedLands(string json, BotanicalRegions geography)
        {
            Geography = geography ?? throw new ArgumentNullException(nameof(geography));
            var file = JsonSerializer.Deserialize<File>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (file?.Version != FileVersion || file.Kinds is not { Length: > 0 }) throw new ArgumentException("Unsupported version of the reeds' lands");
            foreach (var k in file.Kinds)
            {
                if (string.IsNullOrEmpty(k.Block) || k.Regions is not { Length: > 0 }) throw new ArgumentException("A reed without a block or lands: " + k.Name);
                k.Lands = geography.Set(k.Regions, code => throw new ArgumentException("Unknown botanical region " + code + " of " + k.Name));
            }
            Kinds = file.Kinds;
        }

        /// <summary>The kind of a block ("game:tallplant-papyrus-land-normal-free"), its place in <see cref="Kinds"/>; -1: none.</summary>
        public int KindOf(string code)
        {
            for (int i = 0; i < Kinds.Count; i++)
                if (code != null && code.StartsWith(Kinds[i].Block, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>The botanical country of a bank, the nearest land's where its outline runs in the water; -1: none.</summary>
        public int RegionAt(in EarthGeometry.GeoPos g)
        {
            if (g.InGutter || g.BeyondPole) return -1;
            int land = Geography.At(g.Lat, g.Lon, BotanicalRegions.Surface.Land);
            return land >= 0 ? land : Geography.At(g.Lat, g.Lon, BotanicalRegions.Surface.Water);
        }
    }
}
