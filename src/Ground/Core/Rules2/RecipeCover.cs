using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>Rules 1 and 2 cover recipes, frozen so saved-world columns do not change.</summary>
    public sealed class RecipeCover
    {
        sealed class Recipe { public double TypicalMetres, MaxMetres; public GroundLayer[] Layers; }
        sealed class Region
        {
            public string Name; public GroundCondition When; public Dictionary<string, string> Units;
            public string Recipe(string unit)
                => unit == null ? (Units.TryGetValue("default", out var d) ? d : Units.GetValueOrDefault("*"))
                   : Units.TryGetValue(unit, out var r) ? r : Units.GetValueOrDefault("*");
        }
        sealed class ThicknessRule
        {
            public string Name; public GroundCondition When; public string[] Sources; public HashSet<string> Recipes;
            public double Scale = 1, MinMetres, MaxMetres = double.PositiveInfinity;
        }

        readonly GroundMaterials materials;
        readonly GroundFrost frost;
        readonly Func<int, int> frozenOf;
        readonly Dictionary<string, string> coverUnits = new(StringComparer.Ordinal);
        readonly string coverDefault;
        readonly Dictionary<string, Recipe> recipes = new(StringComparer.Ordinal);
        readonly List<ThicknessRule> thicknessRules = new();
        readonly List<Region> regions = new();
        readonly GroundReliefRules relief;
        readonly HashSet<string> reliefSkip;

        internal RecipeCover(JsonElement root, GroundMaterials materials, GroundReliefRules relief, GroundFrost frost)
        {
            this.materials = materials;
            this.frost = frost; this.frozenOf = frost.FrozenOf;
            this.relief = relief;
            var cover = root.GetProperty("cover");
            foreach (var u in cover.GetProperty("units").EnumerateObject()) coverUnits[u.Name] = u.Value.GetString();
            coverDefault = cover.GetProperty("default").GetString();
            foreach (var r in cover.GetProperty("recipes").EnumerateObject())
                recipes[r.Name] = new Recipe
                {
                    TypicalMetres = r.Value.GetProperty("typicalMetres").GetDouble(), Layers = materials.ParseLayers(r.Value.GetProperty("layers")),
                    MaxMetres = r.Value.TryGetProperty("maxMetres", out var mx) ? mx.GetDouble() : double.PositiveInfinity,
                };
            if (cover.TryGetProperty("thickness", out var ths))
                foreach (var t in ths.EnumerateArray())
                {
                    var p = GroundCondition.ParseThicknessRule(t, "recipes");
                    var rule = new ThicknessRule
                    {
                        Name = p.Name, When = p.When, Sources = p.Sources, Recipes = p.Filter,
                        Scale = p.Scale, MinMetres = p.MinMetres, MaxMetres = p.MaxMetres,
                    };
                    foreach (var r in rule.Recipes ?? Enumerable.Empty<string>()) if (!recipes.ContainsKey(r)) throw new KeyNotFoundException("thickness rule '" + rule.Name + "' names undefined recipe '" + r + "'");
                    thicknessRules.Add(rule);
                }
            if (cover.TryGetProperty("regions", out var regs))
                foreach (var r in regs.EnumerateArray())
                {
                    var units = new Dictionary<string, string>(StringComparer.Ordinal);
                    // a unit mapped to null: this region does not apply to it (the next region or the unit map decides)
                    foreach (var u in r.GetProperty("units").EnumerateObject()) units[u.Name] = u.Value.ValueKind == JsonValueKind.Null ? null : u.Value.GetString();
                    regions.Add(new Region { Name = r.TryGetProperty("name", out var rn) ? rn.GetString() : null, Units = units, When = GroundCondition.Parse(r) });
                }
            foreach (var v in coverUnits.Values.Append(coverDefault).Concat(regions.SelectMany(r => r.Units.Values)).Where(v => v != null))
                if (!recipes.ContainsKey(v)) throw new KeyNotFoundException("cover unit maps to undefined recipe '" + v + "'");

            if (root.TryGetProperty("relief", out var rf))
            {
                reliefSkip = new HashSet<string>(rf.GetProperty("skipRecipes").EnumerateArray().Select(x => x.GetString()), StringComparer.Ordinal);
                foreach (var r in reliefSkip) if (!recipes.ContainsKey(r)) throw new KeyNotFoundException("relief skips undefined recipe '" + r + "'");
            }
        }

        public bool HasRecipe(string name) => name != null && recipes.ContainsKey(name);
        internal GroundLayer[] LayersOf(string recipe) => recipes[recipe].Layers;

        /// <summary>Wind-blown sand keeps no topsoil in a desert river's flood.</summary>
        public static bool WindSand(string recipe) => recipe is "dune" or "dune-on-till" or "sand-sheet";

        internal void Choose(ref GroundSample s, GroundData data, long seed, in GroundPlace place, Action<string, string> unknown)
        {
            string unit = data.TryCategory(GroundFields.Cover, s.Lat, s.Lon, seed, out string u, out s.CoverSource) ? u : null;
            s.CoverUnit = unit;
            string chosen = null;
            foreach (var r in regions)
            {
                string recipe = r.Recipe(unit);
                if (recipe != null && r.When.Holds(data, seed, s.Lat, s.Lon, place, s.Soil)) { chosen = recipe; s.CoverRegion = r.Name; break; }
            }
            if (chosen != null) s.Cover = chosen;
            else if (unit == null) s.Cover = coverDefault;
            else if (!coverUnits.TryGetValue(unit, out s.Cover)) { unknown(GroundFields.Cover, unit); s.Cover = coverDefault; }
        }

        internal void Thickness(ref GroundSample s, GroundData data, long seed, in GroundPlace place)
        {
            double lat = s.Lat, lon = s.Lon;
            if (!data.TryNumber(GroundFields.Quaternary, lat, lon, out s.QuaternaryMetres, out s.QSource)) s.QuaternaryMetres = recipes[s.Cover].TypicalMetres;
            else
                foreach (var t in thicknessRules)
                {
                    if (t.Recipes != null && !t.Recipes.Contains(s.Cover)) continue;
                    if (t.When.TryThicknessCorrection(t.Name, t.Sources, t.Scale, t.MinMetres, t.MaxMetres,
                        data, seed, lat, lon, place, s.Soil, s.QSource, ref s.QuaternaryMetres, ref s.QRule)) break;
                }
            s.Relief = place.HasRelief ? place.Relief : double.NaN; s.Slope = place.HasRelief ? place.Slope : double.NaN; s.ReliefFactor = 1;
            if (reliefSkip != null && !reliefSkip.Contains(s.Cover) && relief.Applies(data, seed, lat, lon, place, s.Soil))
                s.ReliefFactor = relief.Factor(place);
        }

        internal void ApplyRelief(ref GroundSample s)
        {
            s.QuaternaryMetres *= s.ReliefFactor;
            s.QuaternaryMetres = Math.Min(s.QuaternaryMetres, recipes[s.Cover].MaxMetres);
        }

        internal void Lay(GroundColumn col, LayerWriter writer, in GroundSample s, double q, double top, long seed)
            => materials.WalkCover(recipes[s.Cover].Layers, s.Lat, s.Lon, 0, q, top, seed, 0, s.Frozen, frozenOf, frost.BelowMetres,
                (writer, col), static (st, m, a, b, compacted) => st.writer.PutCompacted(st.col, m, a, b, compacted));
    }
}
