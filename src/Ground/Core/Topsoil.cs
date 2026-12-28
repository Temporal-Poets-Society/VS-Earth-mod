using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>Mapped topsoil tiers from SoilGrids 2.0 soil classes, aridity, floods, temperature and dunes.</summary>
    public sealed class Topsoil
    {
        /// <summary>Mapped-topsoil rules; climate-only worlds use SoilFertility.RulesVersion.</summary>
        public const int RulesVersion = 5;
        /// <summary>The rules a world saved with these soil rules lays its topsoil by: 5, great rivers' floodplains and river silt are rich in warm land; 4, every world before.</summary>
        public static string RulesAsset(int soilRules) => "earth:config/soil-rules-v" + (soilRules >= 5 ? 5 : 4) + ".json";

        public const int ClimateOnly = 0, VanillaTiers = 1, RealisticTiers = 2;
        public static bool On(int topsoil) => topsoil is VanillaTiers or RealisticTiers;

        /// <summary>Vanilla keeps its rule; None means no topsoil; other values are fertility tiers, poorest first.</summary>
        public enum Tier : sbyte { Vanilla = -2, None = -1, Barren = 0, Low = 1, Medium = 2, High = 3, BlackEarth = 4 }

        public static readonly string[] TierNames = { "barren", "low", "medium", "high", "blackearth" };
        /// <summary>Vanilla fertility codes and nutrient values: very low 5, low 25, medium 50, compost 65, high 80.</summary>
        public static readonly string[] BlockCodes = { "verylow", "low", "medium", "compost", "high" };
        public static readonly string[] GrassCodes = { "none", "verysparse", "sparse", "normal" };

        /// <summary>What decides a column, besides its soil class.</summary>
        public struct Place
        {
            /// <summary>The WRB reference soil group (SoilGrids name), null where no soil map covers the place.</summary>
            public string Class;
            /// <summary>Arid on both ambient rainfall and rainfall with a river's green belt.</summary>
            public bool Arid;
            /// <summary>In a river's natural flood (FloodplainGrid.Floods at the column's real height).</summary>
            public bool Flood;
            /// <summary>On a great river's natural floodplain, in dry or wet land (<see cref="OnGreatFloodplain"/>).</summary>
            public bool GreatFloodplain;
            /// <summary>The best tier the ground has where a flood (<see cref="FloodEdge"/>) or a lake's green belt (<see cref="LakeBelt"/>) ends; null inside them and without one.</summary>
            public Tier? EdgeMost;
            /// <summary>Wind-blown sand by GUM's 0.5° surface unit (eolian, not loess).</summary>
            public bool Dune;
            /// <summary>The temperature (°C) vanilla's layers see at the column's surface.</summary>
            public double Temperature;
            /// <summary>The warmest month's mean (°C) at the column's height; NaN where unknown.</summary>
            public double WarmestMonth;
        }

        sealed class ClassRule
        {
            public Tier Vanilla, Realistic;
            /// <summary>Optional flood tiers; null uses the higher of FloodMinimum and the class tier.</summary>
            public Tier? FloodVanilla, FloodRealistic;
            public bool DuneBarrenVanilla, DuneBarrenRealistic;
            /// <summary>(Soil rules 5) The least tier in warm land, and that on a great river's floodplain; null: the class keeps its own.</summary>
            public Tier? Warm, GreatFloodplain;
        }

        readonly Dictionary<string, ClassRule> classes = new(StringComparer.Ordinal);
        readonly ClassRule fallback;
        readonly int[] fertility = new int[TierNames.Length];

        public int Version { get; }
        /// <summary>The lowest tier river silt in a flood has (fresh silt, at least medium).</summary>
        public Tier FloodMinimum { get; }
        /// <summary>Vanilla rain scale (0..1) for flooded arid columns; below 0.08 vanilla lays no soil.</summary>
        public double FloodRain { get; }
        /// <summary>Warmest-month threshold (°C) below which polar and alpine ground is barren.</summary>
        public double TundraWarmestBelow { get; }
        /// <summary>Fertility (0..255) for arid land without topsoil, forcing vanilla sand or gravel.</summary>
        public int NoneFertility { get; }
        /// <summary>(Soil rules 5) The least <see cref="Warmth"/> (°C) at which river silt is rich; infinite in rules 4.</summary>
        public double WarmFrom { get; } = double.PositiveInfinity;
        /// <summary>(Soil rules 5) The great rivers' natural floodplains in warm land; null in rules 4.</summary>
        public FloodReach GreatFloodplains { get; init; }
        /// <summary>Soil maps in descending priority.</summary>
        public GroundData Soils { get; }
        /// <summary>Optional tiles that were not found (their area falls back to the lower-priority maps).</summary>
        public IReadOnlyList<string> MissingTiles { get; private set; } = Array.Empty<string>();
        /// <summary>A soil class the rules don't name (the default rule answered); each name once.</summary>
        public event Action<string> UnknownClass;
        readonly HashSet<string> reported = new(StringComparer.Ordinal);
        readonly long seed;

        static JsonDocument Parse(string json) => JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

        public Topsoil(string rulesJson, GroundData soils, long seed)
        {
            Soils = soils ?? new GroundData();
            this.seed = seed;
            using var doc = Parse(rulesJson);
            var root = doc.RootElement;
            Version = root.GetProperty("version").GetInt32();
            if (Version is < 4 or > RulesVersion) throw new FormatException("soil rules declare version " + Version + ", expected 4 to " + RulesVersion);
            var fert = root.GetProperty("layerFertility");
            for (int t = 0; t < TierNames.Length; t++)
            {
                int v = fert.GetProperty(TierNames[t]).GetInt32();
                if (v < 0 || v > 255 || (t > 0 && v <= fertility[t - 1])) throw new FormatException("layerFertility must rise from barren to black earth within 0..255");
                fertility[t] = v;
            }
            NoneFertility = root.GetProperty("noneFertility").GetInt32();
            if (NoneFertility < 0 || NoneFertility >= fertility[0]) throw new FormatException("noneFertility must be below barren's");
            FloodMinimum = ParseTier(root.GetProperty("floodMinimum").GetString());
            FloodRain = root.GetProperty("floodRain").GetDouble();
            if (!(FloodRain >= 0 && FloodRain <= 1)) throw new FormatException("floodRain must be 0..1");
            TundraWarmestBelow = root.GetProperty("tundraWarmestBelow").GetDouble();
            if (root.TryGetProperty("warmFrom", out var w)) WarmFrom = w.GetDouble();
            fallback = ReadRule(root.GetProperty("default"));
            foreach (var c in root.GetProperty("classes").EnumerateObject()) classes[c.Name] = ReadRule(c.Value);
        }

        static ClassRule ReadRule(JsonElement e)
        {
            var r = new ClassRule { Vanilla = ParseTier(e.GetProperty("vanilla").GetString()), Realistic = ParseTier(e.GetProperty("realistic").GetString()) };
            if (r.Vanilla == Tier.BlackEarth) throw new FormatException("vanilla tiers have no black earth");
            if (e.TryGetProperty("flood", out var f))
            {
                r.FloodVanilla = ParseTier(f.GetProperty("vanilla").GetString());
                r.FloodRealistic = ParseTier(f.GetProperty("realistic").GetString());
                if (r.FloodVanilla == Tier.BlackEarth) throw new FormatException("vanilla tiers have no black earth");
            }
            if (e.TryGetProperty("duneBarren", out var d))
            {
                r.DuneBarrenVanilla = d.TryGetProperty("vanilla", out var dv) && dv.GetBoolean();
                r.DuneBarrenRealistic = d.TryGetProperty("realistic", out var dr) && dr.GetBoolean();
            }
            if (e.TryGetProperty("warm", out var warm)) r.Warm = ParseTier(warm.GetString());
            if (e.TryGetProperty("greatFloodplain", out var great)) r.GreatFloodplain = ParseTier(great.GetString());
            if (Tier.BlackEarth == r.Warm || Tier.BlackEarth == r.GreatFloodplain) throw new FormatException("vanilla tiers have no black earth");
            return r;
        }

        /// <summary>The mean of the year's and the warmest month's temperature (°C): 10 is about four months of 10 °C, where Köppen's boreal
        /// climate begins (a year's wave of temperature is above the middle of its mean and its top for a third of its length).</summary>
        public static double Warmth(double yearlyMean, double warmestMonth) => (yearlyMean + warmestMonth) / 2;

        public static Tier ParseTier(string name)
        {
            int i = Array.IndexOf(TierNames, name);
            if (i < 0) throw new FormatException("unknown soil tier '" + name + "'");
            return (Tier)i;
        }

        /// <summary>Rules-listed soil tiles with priority; optional tiles may be missing.</summary>
        public static List<(string Asset, string File, int Priority, bool Optional)> TileList(string rulesJson) => GroundColumns.TileList(rulesJson);

        /// <summary>Loads rules and priority-ordered maps; a missing non-optional tile throws.</summary>
        public static Topsoil Load(string rulesJson, Func<string, byte[]> readAsset, long seed, Func<string, string> dataFile = null, bool wandersAtEdges = false)
        {
            var data = new GroundData();
            var missing = new List<string>();
            foreach (var (asset, file, priority, optional) in TileList(rulesJson))
            {
                List<GroundTile> list = null;
                if (file != null)
                {
                    string path = dataFile?.Invoke(file);
                    if (path != null && File.Exists(path)) list = GroundTile.ReadAllFromFile(path);
                }
                else
                {
                    byte[] bytes = readAsset(asset);
                    if (bytes != null) list = GroundTile.ReadAll(bytes);
                }
                if (list == null)
                {
                    if (!optional) throw new FileNotFoundException("soil map " + (asset ?? file) + " is missing");
                    missing.Add(asset ?? file);
                    continue;
                }
                foreach (var tile in list) data.Add(tile, priority);
            }
            return new Topsoil(rulesJson, data, seed) { MissingTiles = missing, WandersAtEdges = wandersAtEdges, GreatFloodplains = ReadGreatFloodplains(rulesJson, readAsset) };
        }

        /// <summary>The map of great floodplains the rules name; null where they name none.</summary>
        static FloodReach ReadGreatFloodplains(string rulesJson, Func<string, byte[]> readAsset)
        {
            using var doc = Parse(rulesJson);
            if (!doc.RootElement.TryGetProperty("greatFloodplains", out var asset)) return null;
            return FloodReach.Read(readAsset(asset.GetString()) ?? throw new FileNotFoundException("floodplain map " + asset.GetString() + " is missing"));
        }

        /// <summary>The newest soil edge rules (EarthParams.SoilEdgeRules).</summary>
        public const int EdgeRulesVersion = 1;
        /// <summary>The borders between soils wander by blocks (soil edge rules 1); false: every world made before.</summary>
        public bool WandersAtEdges { get; init; }
        /// <summary>A soil map's cell of 30" is 37 blocks wide at 1:25, and the maps' own warp (GroundTile.Warp) bends its sides over almost two
        /// cells, so they stand as straight lines and corners. This wander is in blocks: slow bends of at most EdgeBend blocks, less where a cell
        /// is small, and a fine fringe of EdgeFringe.</summary>
        const double EdgeBend = 14, BendOfCell = .6, BendWave = 2, EdgeFringe = 3, FringeWave = 5, CellsPerDegree = 120;
        const int BendSaltX = 9821, BendSaltZ = 9822, FringeSaltX = 9823, FringeSaltZ = 9824;

        /// <summary>Where a block asks the soil maps: its own place, moved by the wander of the edges.</summary>
        public (double X, double Z) AskedAt(double x, double z, double blocksPerDegree)
        {
            if (!WandersAtEdges) return (x, z);
            double bend = Math.Min(EdgeBend, BendOfCell * blocksPerDegree / CellsPerDegree), wave = Math.Max(2 * FringeWave, BendWave * bend);
            double Move(int slow, int fine) => (StableHash.Noise(x / wave, z / wave, seed, slow) * 2 - 1) * bend + (StableHash.Noise(x / FringeWave, z / FringeWave, seed, fine) * 2 - 1) * EdgeFringe;
            return (x + Move(BendSaltX, FringeSaltX), z + Move(BendSaltZ, FringeSaltZ));
        }

        /// <summary>The soil class at a place (with the tiles' coherent warp at class edges), null where none is mapped.</summary>
        public string ClassAt(double lat, double lon)
            => Soils.TryCategory(GroundFields.Soil, lat, lon, seed, out string name, out _) ? name : null;

        /// <summary>(Soil rules 5) Whether a place lies on a great river's natural floodplain; false in rules 4.</summary>
        public bool OnGreatFloodplain(double lat, double lon) => GreatFloodplains?.Share(lat, lon) > 0;

        /// <summary>Whether GUM's 0.5° surface unit here is wind-blown sand (eolian, not loess).</summary>
        public bool DuneAt(double lat, double lon)
            => WindBlownSand(CoverAt(lat, lon));

        /// <summary>GUM's 0.5° surface unit at a place, null where none is mapped; R* is bare rock.</summary>
        public string CoverAt(double lat, double lon)
            => Soils.TryCategory(GroundFields.Cover, lat, lon, seed, out string unit, out _) ? unit : null;

        /// <summary>GUM's units of wind-blown sand.</summary>
        public static bool WindBlownSand(string unit) => unit is "Ea" or "Ed" or "Er" or "Eu";

        ClassRule RuleFor(string name)
        {
            if (classes.TryGetValue(name, out var r)) return r;
            lock (reported) if (reported.Add(name)) UnknownClass?.Invoke(name);
            return fallback;
        }

        /// <summary>Chooses vanilla, no soil, or a mapped tier for the column.</summary>
        public Tier Decide(int tiers, in Place p)
        {
            var tier = Inside(tiers, p);
            return p.EdgeMost is Tier most && tier > most ? most : tier;
        }

        Tier Inside(int tiers, in Place p)
        {
            if (!On(tiers)) return Tier.Vanilla;
            if (p.Temperature < SoilFertility.MinTemperature || string.IsNullOrEmpty(p.Class)) return Tier.Vanilla;
            if (p.Arid && !p.Flood) return Tier.None;
            var r = RuleFor(p.Class);
            var tier = OfClass(tiers, r, p);
            return RiverSilt(r, p) is Tier silt && silt > tier ? silt : tier;
        }

        /// <summary>(Soil rules 5) What river silt makes of a soil: rich on a great river's floodplain whatever common soil the map names there, and in warm land wherever it names silt.</summary>
        Tier? RiverSilt(ClassRule r, in Place p)
            => p.GreatFloodplain && r.GreatFloodplain is Tier great ? great : Warmth(p.Temperature, p.WarmestMonth) >= WarmFrom ? r.Warm : null;

        Tier OfClass(int tiers, ClassRule r, in Place p)
        {
            bool realistic = tiers == RealisticTiers;
            if (p.Flood)
            {
                var own = realistic ? r.FloodRealistic : r.FloodVanilla;
                if (own is Tier t) return t;
            }
            var tier = realistic ? r.Realistic : r.Vanilla;
            if (p.WarmestMonth < TundraWarmestBelow) tier = Tier.Barren;
            if (p.Dune && (realistic ? r.DuneBarrenRealistic : r.DuneBarrenVanilla)) tier = Tier.Barren;
            if (p.Flood && tier < FloodMinimum) tier = FloodMinimum;
            return tier;
        }

        /// <summary>Fertility (0..255) passed to vanilla's block layers for a tier.</summary>
        public int LayerFertility(Tier tier, int vanilla)
            => tier switch { Tier.Vanilla => vanilla, Tier.None => Math.Min(vanilla, NoneFertility), _ => fertility[(int)tier] };

        /// <summary>Whether the top block must replace the one vanilla lays.</summary>
        public static bool Swapped(Tier tier) => tier is Tier.Barren or Tier.High or Tier.BlackEarth;

        /// <summary>The fertility code of the top block vanilla's layers lay for a tier that is swapped afterwards.</summary>
        public static string LaidAs(Tier tier) => tier == Tier.Barren ? "low" : "medium";
    }
}
