using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace EarthMap.Core
{
    /// <summary>The numbers to tune (assets/earth/config/ore-settings.json, changed by ModConfig/earth.json's RealOres): chances say
    /// how often there is ore, amounts how much lies there, and neither changes the other.</summary>
    public sealed class RealOreSettings
    {
        readonly JsonNode root;

        /// <summary>How far a body's edge goes in and out, as a part of its size; at most .9, so that no body vanishes.</summary>
        public double Uneven { get; }
        /// <summary>How far beds and veins wave to their thin side, as a part of their length.</summary>
        public double Bend { get; }
        public int Waves { get; }
        /// <summary>How much more often scattered spots lie in Greenland and Antarctica than on the same ground elsewhere. Worlds made before it have none: 1.</summary>
        public double IceLands { get; }
        /// <summary>The share of right rock a known place looks for before it takes the nearest ground.</summary>
        public double LeastRock { get; }

        RealOreSettings(JsonNode root)
        {
            this.root = root;
            Uneven = Math.Clamp(Number("shapes", "uneven"), 0, .9); Bend = Math.Clamp(Number("shapes", "bend"), 0, .5);
            Waves = (int)Math.Clamp(Number("shapes", "waves"), 1, 8); LeastRock = Math.Clamp(Number("leastRock"), 0, 1);
            IceLands = root?["chances"]?["iceLands"] == null ? 1 : Number("chances", "iceLands");
        }

        public static RealOreSettings Read(string json) => new(JsonNode.Parse(json));

        double Number(params string[] path)
        {
            var at = root;
            foreach (string key in path) at = at?[key];
            double value = at?.GetValue<double>() ?? throw new InvalidOperationException("ore settings: no " + string.Join(".", path));
            return double.IsFinite(value) && value >= 0 ? value : throw new InvalidOperationException("ore settings: " + string.Join(".", path) + " is " + value);
        }

        /// <summary>How often a scattered spot of a kind lies on this level of ground, against one ore map of vanilla's.</summary>
        public double Chance(RealOreKind kind, RealOreLevel level) => level == RealOreLevel.Cannot ? 0
            : Number("chances", "ground", level == RealOreLevel.Possible ? "possible" : level == RealOreLevel.Likely ? "likely" : "known") * Number("chances", "kinds", kind.Name);

        /// <summary>How much a scattered spot of a kind holds, against vanilla's spot.</summary>
        public double ScatteredAmount(RealOreKind kind) => Number("amounts", "scattered") * Number("amounts", "kinds", kind.Name, "scattered");

        /// <summary>The ore blocks of a kind at a known place of this size (1 small, 2 middle, 3 world class).</summary>
        public double KnownAmount(RealOreKind kind, int size)
            => Number("amounts", "known", size >= 3 ? "worldClass" : size == 2 ? "middle" : "small") * Number("amounts", "kinds", kind.Name, "known");

        /// <summary>The settings with a server's own numbers on top, as a world saves them. A name that is not a setting, or a value that
        /// is not a number of 0 or more, is left out and named in <paramref name="problems"/>.</summary>
        public static string Merge(string settings, string changes, List<string> problems)
        {
            var root = JsonNode.Parse(settings).AsObject();
            root.Remove("says");
            JsonNode own = null;
            try { own = string.IsNullOrWhiteSpace(changes) ? null : JsonNode.Parse(changes); }
            catch (JsonException e) { problems.Add("not read (" + e.Message + ")"); }
            if (own is JsonObject o) Lay(root, o, "", problems);
            return root.ToJsonString();
        }

        static void Lay(JsonObject under, JsonObject over, string path, List<string> problems)
        {
            foreach (var (key, value) in over)
            {
                if (!under.TryGetPropertyValue(key, out var old)) problems.Add(path + key + " is not a setting");
                else if (old is JsonObject part && value is JsonObject change) Lay(part, change, path + key + ".", problems);
                else if (old is JsonValue && value is JsonValue v && v.TryGetValue(out double number) && double.IsFinite(number) && number >= 0) under[key] = number;
                else problems.Add(path + key + " needs a number of 0 or more");
            }
        }
    }

    /// <summary>What a spot of vanilla's ore map holds (assets/earth/config/ore-vanilla-spots.json), and the deposits each ore replaces.</summary>
    public sealed class VanillaSpot
    {
        /// <summary>How many ore maps vanilla draws for the ore.</summary>
        public int Maps { get; init; }
        /// <summary>Ore blocks per chunk where the map is full and the rock is right.</summary>
        public double Blocks { get; init; }
        /// <summary>The deposits of today that a world with real ores leaves out.</summary>
        public string[] Deposits { get; init; }

        /// <summary>The ores that would be gone from the world: their deposits are to be taken out, but no kind lays them.</summary>
        public static string[] NotReplaced(IReadOnlyDictionary<string, VanillaSpot> spots, IEnumerable<RealOreKind> kindsWithBlocks)
        {
            var laid = new HashSet<string>(StringComparer.Ordinal);
            foreach (var kind in kindsWithBlocks) laid.Add(kind.Resource);
            return spots.Keys.Where(ore => !laid.Contains(ore)).OrderBy(ore => ore, StringComparer.Ordinal).ToArray();
        }

        public static Dictionary<string, VanillaSpot> Read(string json)
        {
            var spots = new Dictionary<string, VanillaSpot>(StringComparer.Ordinal);
            using var file = JsonDocument.Parse(json);
            foreach (var p in file.RootElement.GetProperty("spots").EnumerateObject())
            {
                var deposits = new List<string>();
                foreach (var d in p.Value.GetProperty("deposits").EnumerateArray()) deposits.Add(d.GetString());
                spots[p.Name] = new VanillaSpot { Maps = p.Value.GetProperty("maps").GetInt32(), Blocks = p.Value.GetProperty("blocks").GetDouble(), Deposits = deposits.ToArray() };
            }
            return spots;
        }
    }
}
