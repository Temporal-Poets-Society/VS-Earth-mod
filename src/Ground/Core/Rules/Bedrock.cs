using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace EarthMap.Core
{
    sealed class Bedrock
    {
        // Basement mixes keep their original body scale and draw.
        const int DefaultBasementBodyKm = 40, BasementMixSalt = 5311;
        const double BasementKmPerDegree = 111.0;
        sealed class Unit { public string Name; public GroundLayer[] Layers; public double FadeFrom = double.NaN, FadeTo; }
        sealed class Template
        {
            public string Name; public Unit[] Units; public bool HandOff; public double[] Area;
            public Dictionary<string, string> Eras;
            public (int Material, double Share)[] Basement;
        }

        readonly Dictionary<string, Template> templates = new(StringComparer.Ordinal);
        readonly Dictionary<string, Template> provinceTemplates = new(StringComparer.Ordinal);
        readonly Template defaultTemplate;
        readonly Template[] areaTemplates;
        readonly Dictionary<string, string> subcrop = new(StringComparer.Ordinal);
        readonly string defaultUnit;
        readonly Dictionary<string, int> basementRocks = new(StringComparer.Ordinal);
        readonly (int Material, double Share)[] basementMix;
        readonly double basementBodyDegrees;
        readonly int basementDefault;
        public readonly double DefaultBasementMetres;

        internal Bedrock(JsonElement root, GroundMaterials materials)
        {
            var bed = root.GetProperty("bedrock");
            (int, double)[] Mix(JsonElement arr) => arr.EnumerateArray().Select(e => (materials.Index(e.GetProperty("m").GetString()), e.GetProperty("share").GetDouble())).ToArray();
            foreach (var t in bed.GetProperty("templates").EnumerateObject())
                templates[t.Name] = new Template
                {
                    Name = t.Name,
                    HandOff = t.Value.TryGetProperty("handOff", out var ho) && ho.GetBoolean(),
                    Area = t.Value.TryGetProperty("area", out var ar) ? ar.EnumerateArray().Select(x => x.GetDouble()).ToArray() : null,
                    Units = !t.Value.TryGetProperty("units", out var units) ? Array.Empty<Unit>() : units.EnumerateArray().Select(u =>
                    {
                        var unit = new Unit { Name = u.GetProperty("name").GetString(), Layers = materials.ParseLayers(u.GetProperty("layers")) };
                        if (u.TryGetProperty("fadeLon", out var f)) { unit.FadeFrom = f[0].GetDouble(); unit.FadeTo = f[1].GetDouble(); }
                        return unit;
                    }).ToArray(),
                    Eras = t.Value.TryGetProperty("eras", out var eras) ? eras.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.GetString(), StringComparer.Ordinal) : null,
                    Basement = t.Value.TryGetProperty("basement", out var tb) ? Mix(tb) : null,
                };
            foreach (var t in bed.GetProperty("templates").EnumerateObject())
                if (t.Value.TryGetProperty("like", out var like))
                {
                    var src = templates.TryGetValue(like.GetString(), out var l) && l.Eras != null ? l
                        : throw new KeyNotFoundException($"template '{t.Name}' is like '{like.GetString()}', which is not a generic template");
                    templates[t.Name].Units = src.Units; templates[t.Name].Eras = src.Eras;
                }
            foreach (var t in templates.Values)
                if (t.Eras != null)
                    foreach (var u in t.Eras.Values)
                        if (u != "basement" && !t.Units.Any(x => x.Name == u))
                            throw new KeyNotFoundException($"template '{t.Name}' maps an era to unit '{u}', which it does not have");
            if (bed.TryGetProperty("provinces", out var provs))
                foreach (var p in provs.EnumerateObject())
                    provinceTemplates[p.Name] = templates.TryGetValue(p.Value.GetString(), out var pt) ? pt
                        : throw new KeyNotFoundException($"province '{p.Name}' maps to undefined template '{p.Value.GetString()}'");
            defaultTemplate = templates[bed.GetProperty("defaultTemplate").GetString()];
            areaTemplates = templates.Values.Where(t => t.Area is { Length: 4 }).ToArray();
            foreach (var s in bed.GetProperty("subcrop").EnumerateObject()) subcrop[s.Name] = s.Value.GetString();
            defaultUnit = bed.GetProperty("defaultUnit").GetString();
            DefaultBasementMetres = bed.GetProperty("defaultBasementMetres").GetDouble();
            foreach (var t in templates.Values)
                foreach (var u in subcrop.Values.Append(defaultUnit).Distinct())
                    if (u != "basement" && !t.HandOff && (t == defaultTemplate || t.Area != null) && !t.Units.Any(x => x.Name == u))
                        throw new KeyNotFoundException($"subcrop maps to unit '{u}', which template '{t.Name}' does not have");

            var bs = root.GetProperty("basement");
            basementDefault = materials.Index(bs.GetProperty("default").GetString());
            if (bs.TryGetProperty("rocks", out var rocks)) foreach (var r in rocks.EnumerateObject()) basementRocks[r.Name] = materials.Index(r.Value.GetString());
            basementMix = bs.TryGetProperty("mix", out var mix) ? Mix(mix) : Array.Empty<(int, double)>();
            basementBodyDegrees = (bs.TryGetProperty("bodyKm", out var bk) ? bk.GetDouble() : DefaultBasementBodyKm) / BasementKmPerDegree;
        }

        /// <summary>Lays the column's rock below <paramref name="depth"/> metres.</summary>
        public void Lay(GroundColumn col, LayerWriter writer, in GroundSample s, double depth, double basement, long seed, Action<string, string> unknown)
        {
            var template = TemplateAt(s);
            col.Template = template.Name;
            col.part = GroundPart.Bed;
            if (template.HandOff) { col.HandOff = true; return; }
            string unitName = defaultUnit;
            if (template.Eras != null)
            {
                if (s.Era == null || !template.Eras.TryGetValue(s.Era, out unitName))
                {
                    if (s.Era != null && !template.Eras.ContainsKey("*")) unknown(GroundFields.Era, s.Era);
                    unitName = template.Eras.TryGetValue("*", out var any) ? any : template.Units.Length > 0 ? template.Units[0].Name : "basement";
                }
            }
            else if (s.Subcrop != null && !subcrop.TryGetValue(s.Subcrop, out unitName)) { unknown(GroundFields.Subcrop, s.Subcrop); unitName = defaultUnit; }
            if (unitName != "basement")
            {
                int named = -1;
                for (int i = 0; i < template.Units.Length; i++) if (template.Units[i].Name == unitName) { named = i; break; }
                if (named < 0) { unknown("unit", template.Name + "/" + unitName); named = 0; }
                int first = named;
                while (first < template.Units.Length && Fade(template.Units[first], s.Lon) <= 0) first++;
                int k0 = 0;
                if (first == named && first < template.Units.Length && s.SubcropLith != null)
                {
                    var unitLayers = template.Units[first].Layers;
                    int hit = -1;
                    for (int i = 0; i < unitLayers.Length; i++) if (unitLayers[i].Lith == s.SubcropLith) { hit = i; break; }
                    if (hit > 0) k0 = hit;
                }
                double nominal = 0;
                for (int i = first; i < template.Units.Length; i++)
                {
                    double f = Fade(template.Units[i], s.Lon);
                    for (int k = i == first ? k0 : 0; k < template.Units[i].Layers.Length; k++) nominal += template.Units[i].Layers[k].Metres * f;
                }
                double scale = nominal > 0 ? Math.Max(0, basement - depth) / nominal : 0;
                // Cut generic templates at a shallow basement so a thin pile keeps its youngest beds.
                bool cut = template.Eras != null && scale < 1;
                if (cut) scale = 1;
                for (int i = first; i < template.Units.Length && !(cut && depth >= basement); i++)
                {
                    var u = template.Units[i];
                    double f = Fade(u, s.Lon);
                    if (f <= 0) continue;
                    col.source = u.Name;
                    for (int k = i == first ? k0 : 0; k < u.Layers.Length; k++)
                    {
                        double from = depth;
                        depth += u.Layers[k].Metres * f * scale;
                        if (cut && depth >= basement) { writer.AddLayer(col, u.Layers[k].Material, from, basement); depth = basement; break; }
                        writer.AddLayer(col, u.Layers[k].Material, from, depth);
                    }
                }
            }

            col.part = GroundPart.Basement; col.source = template.Name;
            col.Add(BasementAt(s, template, seed, unknown), int.MaxValue, double.PositiveInfinity, true);
        }

        // A hand-off with no regional rock falls back to a generic province template instead of vanilla strata.
        Template TemplateAt(in GroundSample s)
        {
            foreach (var t in areaTemplates)
                if (s.Lon >= t.Area[0] && s.Lat >= t.Area[1] && s.Lon < t.Area[2] && s.Lat < t.Area[3]) return t;
            if (defaultTemplate.HandOff && !s.RegionalRock
                && (s.Province != null && provinceTemplates.TryGetValue(s.Province, out var pt) || provinceTemplates.TryGetValue("*", out pt)))
                return pt;
            return defaultTemplate;
        }

        int BasementAt(in GroundSample s, Template template, long seed, Action<string, string> unknown)
        {
            if (s.BasementRock != null)
            {
                if (basementRocks.TryGetValue(s.BasementRock, out int m)) return m;
                unknown(GroundFields.BasementRock, s.BasementRock);
            }
            var mix = template.Basement ?? basementMix;
            if (mix.Length == 0) return basementDefault;
            double v = StableHash.Noise(s.NoiseLon * Math.Cos(s.Lat * Math.PI / 180) / basementBodyDegrees, s.Lat / basementBodyDegrees, seed, BasementMixSalt);
            double acc = 0, total = 0;
            foreach (var (_, share) in mix) total += share;   // in order, as Sum adds them
            foreach (var (material, share) in mix) { acc += share / total; if (v < acc) return material; }
            return mix[^1].Material;
        }

        static double Fade(Unit u, double lon)
            => double.IsNaN(u.FadeFrom) ? 1 : Math.Clamp((u.FadeTo - lon) / (u.FadeTo - u.FadeFrom), 0, 1);
    }
}
