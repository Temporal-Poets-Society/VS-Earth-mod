using System;
using System.Collections.Generic;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>(EA-0467, wild fruit rules 1) The game's fruit trees that stand wild among the other trees of their own lands, as the olive in
    /// the evergreen scrub of the Mediterranean: a share of the trees there, so that they are as dense as the wood is. The game's
    /// rare fruit tree patch (one try in 25 chunks) goes on beside it, for every kind.</summary>
    public sealed class WildFruitTrees
    {
        /// <summary>The newest rules (EarthParams.WildFruitRules).</summary>
        public const int RulesVersion = 1;
        public const int FileVersion = 1;
        public const string Asset = "earth:config/wild-fruit-trees.json";
        /// <summary>The seed salt of the choice, by position (the tree generator's random stream is not used).</summary>
        public const int Salt = 9811;

        /// <summary>One kind in one land.</summary>
        public sealed class Kind
        {
            /// <summary>The game's fruit tree type (BlockEntityFruitTreeBranch.TreeType).</summary>
            public string Type { get; init; }
            /// <summary>Its share (0..1) of the trees where the place suits it fully.</summary>
            public double Share { get; init; }
            /// <summary>Whether it may stand on wet ground, as by a river.</summary>
            public bool Wet { get; init; }
            internal RegionSet Lands;
            internal Limit[] Limits;
        }

        internal struct Limit
        {
            public Func<TreeSite, double> Value;
            public double Min, Max, Soft;
        }

        static readonly Dictionary<string, Func<TreeSite, double>> Values = new(StringComparer.Ordinal)
        {
            ["coldMonth"] = s => s.ColdMonth, ["drySummer"] = s => s.DrySummer, ["rain"] = s => s.AmbientRain ?? s.Rain, ["elevation"] = s => s.Elevation,
        };

        public IReadOnlyList<Kind> Kinds { get; }

        public WildFruitTrees(string json, BotanicalRegions regions)
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var root = doc.RootElement;
            if (root.GetProperty("version").GetInt32() != FileVersion) throw new FormatException("wild-fruit-trees.json: unsupported version");
            var kinds = new List<Kind>();
            double sum = 0;
            foreach (var e in root.GetProperty("trees").EnumerateArray())
            {
                string type = e.GetProperty("type").GetString();
                var limits = new List<Limit>();
                foreach (var l in e.GetProperty("limits").EnumerateObject())
                {
                    if (!Values.TryGetValue(l.Name, out var value)) throw new FormatException("wild-fruit-trees.json: " + type + " has unknown limit " + l.Name);
                    limits.Add(new Limit
                    {
                        Value = value, Soft = l.Value.GetProperty("soft").GetDouble(),
                        Min = l.Value.TryGetProperty("min", out var min) ? min.GetDouble() : double.NegativeInfinity,
                        Max = l.Value.TryGetProperty("max", out var max) ? max.GetDouble() : double.PositiveInfinity,
                    });
                    if (!(limits[^1].Soft > 0)) throw new FormatException("wild-fruit-trees.json: " + type + "." + l.Name + " needs soft > 0");
                }
                var kind = new Kind
                {
                    Type = type, Share = e.GetProperty("share").GetDouble(), Wet = e.TryGetProperty("wet", out var wet) && wet.GetBoolean(),
                    Lands = regions.Set(Lands(e), code => throw new FormatException("wild-fruit-trees.json: " + type + " has unknown land " + code)), Limits = limits.ToArray(),
                };
                sum += kind.Share;
                if (!(kind.Share > 0) || sum > 1) throw new FormatException("wild-fruit-trees.json: " + type + " needs a share above 0, all shares together at most 1");
                kinds.Add(kind);
            }
            Kinds = kinds;
        }

        static IEnumerable<string> Lands(JsonElement e) { foreach (var land in e.GetProperty("lands").EnumerateArray()) yield return land.GetString(); }

        /// <summary>The share (0..1) of a place's trees that are this kind: its limits ease in over their softness.</summary>
        public static double ShareAt(Kind kind, in TreeSite site)
        {
            if (site.OutsideEarth || site.Underwater || site.InFlood || site.Wet && !kind.Wet || !kind.Lands.Contains(site.Region)) return 0;
            double share = kind.Share;
            foreach (var l in kind.Limits)
            {
                double x = l.Value(site);
                if (!double.IsNegativeInfinity(l.Min)) share *= Geo.SmoothStep((x - l.Min) / l.Soft + .5);
                if (!double.IsPositiveInfinity(l.Max)) share *= Geo.SmoothStep((l.Max - x) / l.Soft + .5);
            }
            return share;
        }

        /// <summary>The fruit tree that stands here in place of the picked tree, or null.</summary>
        /// <param name="roll">0..1, from the position.</param>
        public string Pick(in TreeSite site, double roll)
        {
            foreach (var kind in Kinds)
                if ((roll -= ShareAt(kind, site)) < 0) return kind.Type;
            return null;
        }
    }
}
