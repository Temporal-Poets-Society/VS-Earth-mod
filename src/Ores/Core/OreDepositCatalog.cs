using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>Reads and validates ore catalogue files without game dependencies.</summary>
    public sealed class OreDepositCatalog
    {
        const double CatalogueV1DefaultsMinimumDensity = .8;
        const int CatalogueV1DefaultsMaximumDensity = 8;
        const int CatalogueV1DefaultsMaximumDepthMetres = 20000;
        const int CatalogueV1DefaultsTopMetres = 50;
        const int CatalogueV1DefaultsSurfaceTopMetres = 0, CatalogueV1DefaultsBlanketDipDegrees = 0;
        const int CatalogueV1DefaultsBlanketDepthMetres = 10;
        const int CatalogueV1DefaultsVeinDepthMetres = 500;
        const int CatalogueV1DefaultsStockDepthMetres = 800;
        const int CatalogueV1DefaultsDomeDepthMetres = 3000;
        const int CatalogueV1DefaultsDepthMetres = 300;
        const double CatalogueV1DefaultsFootprintFill = .5;
        const int CatalogueV1DefaultsFootprintAspect = 2;
        const int CatalogueV1DefaultsEllipseDivisor = 4;
        const double CatalogueV1DefaultsMetresPerKm = 1e3;
        const double CatalogueV1DefaultsTonnesPerMt = 1e6;
        const int CatalogueV1DefaultsRightAngleDegrees = 90;
        const int CatalogueV1DefaultsLensDipDegrees = 45;
        const int CatalogueV1DefaultsVeinDipDegrees = 80;
        const int CatalogueV1DefaultsMaximumBedThicknessMetres = 5000;
        const int CatalogueV1DefaultsBedCover = 1;
        public const int SchemaVersion = 1;
        /// <summary>Newest catalogue version; a folder read by saved worlds is immutable.</summary>
        public const int NewestVersion = 1;
        public static string FolderFor(int version) => "config/ore-deposits-v" + version + "/";
        /// <summary>Rules 4 and later read catalogue version 1; earlier rules read none.</summary>
        public static int VersionFor(int oreRules) => OreBackground.CatalogueBodies(oreRules) ? 1 : 0;
        public enum Shape : byte { Stock, Lens, Veins, Blanket, Dome }
        static readonly string[] ShapeNames = { "stock", "lens", "veins", "blanket", "dome" };

        /// <summary>One ore's code, tonnage share and vertical zone; Slot is the resolved game block index (-1 means unavailable).</summary>
        public sealed class Ore
        {
            public string Code; public double Share; public sbyte Zone;
            public int Slot = -1;
            /// <summary>Optional metal whose grade sets this ore's tier; otherwise the body's grade and band apply.</summary>
            public string Metal; public double Grade = double.NaN;
            /// <summary>The metal's resolved grade band, populated during planning.</summary>
            public GradeBand Band;
            public override string ToString() => Code;
        }
        public sealed class GradeBand { public string Unit; public double Medium, Rich, Bountiful; }
        public sealed class Deposit
        {
            public string Id, Name, Group, Layer, Unit, Age, Src, Q, File;
            public double Lat, Lon, Mt, Grade = double.NaN, Density, TopM, BaseM, LenKm, WidKm, StrikeDeg, DipDeg;
            public Shape Shape;
            public Ore[] Ores;
            /// <summary>Layer-class bitmask the body may fill; 0 selects the ore-code table.</summary>
            public int Classes;
            public string[] Estimated = Array.Empty<string>();
            public override string ToString() => Id + " " + Name;
        }
        public sealed class Bed
        {
            public Ore Ore; public double TopM, ThickM, Cover, Grade = double.NaN;
            public string Unit;
        }
        public sealed class Area
        {
            public string Id, Name, Group, Layer, Age, Src, File;
            /// <summary>Rings as lon, lat pairs (closed or not), outer and holes alike (even-odd).</summary>
            public List<double[]> Rings = new();
            public Bed[] Beds;
            public double Mt = double.NaN, West, East, South, North;
            public override string ToString() => Id + " " + Name;
        }

        public readonly List<Deposit> Deposits = new();
        public readonly List<Area> Areas = new();
        public readonly Dictionary<string, GradeBand> Bands = new(StringComparer.Ordinal);
        public readonly List<string> Problems = new();
        public readonly List<string> Files = new();
        Dictionary<string, string[]> fileOreMetal;
        readonly HashSet<string> ids = new(StringComparer.Ordinal);
        readonly List<(string Name, string Text)> texts = new();
        /// <summary>Number of entries skipped by validation and logged in Problems.</summary>
        public int Skipped;

        /// <summary>Hash of every file read (names and text, by name): saved in the world's ore fingerprint.</summary>
        public string ContentHash
        {
            get
            {
                var sb = new StringBuilder();
                foreach (var (name, text) in texts.OrderBy(t => t.Name, StringComparer.Ordinal)) sb.Append(name).Append('\n').Append(text).Append('\n');
                return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()))).Substring(0, 16);
            }
        }

        void Problem(string file, string what) { if (Problems.Count < 500) Problems.Add(file + ": " + what); }

        /// <summary>Reads one catalogue file. Never throws: bad files or entries are logged in Problems and skipped.</summary>
        public void AddFile(string name, string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) { Problem(name, "not a JSON object; file skipped"); return; }
                if (!root.TryGetProperty("version", out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int version) || version != SchemaVersion) { Problem(name, "schema version is not " + SchemaVersion + "; file skipped"); return; }
                string group = Str(root, "group") ?? System.IO.Path.GetFileNameWithoutExtension(name);
                texts.Add((name, json));
                Files.Add(name);
                if (root.TryGetProperty("gradeBands", out var bands) && bands.ValueKind == JsonValueKind.Object)
                    foreach (var p in bands.EnumerateObject())
                    {
                        var b = new GradeBand { Unit = Str(p.Value, "unit") ?? "%", Medium = Num(p.Value, "medium"), Rich = Num(p.Value, "rich"), Bountiful = Num(p.Value, "bountiful") };
                        if (!(b.Medium > 0 && b.Rich > b.Medium && b.Bountiful > b.Rich)) { Problem(name, "grade band " + p.Name + " is not increasing (medium < rich < bountiful); ignored"); continue; }
                        // files that share a band (a co-product's oreMetal) repeat it; only a differing copy is a problem
                        if (!Bands.TryAdd(p.Name, b) && Bands[p.Name] is var first
                            && (first.Unit != b.Unit || first.Medium != b.Medium || first.Rich != b.Rich || first.Bountiful != b.Bountiful))
                            Problem(name, "grade band " + p.Name + " differs from an earlier file's; the first is kept");
                    }
                // optional: which metal's grade sets each ore code's tier ("Sb|Ag": the first the body has a grade for)
                fileOreMetal = null;
                if (root.TryGetProperty("oreMetal", out var om) && om.ValueKind == JsonValueKind.Object)
                {
                    fileOreMetal = new Dictionary<string, string[]>(StringComparer.Ordinal);
                    foreach (var p in om.EnumerateObject())
                        if (p.Value.ValueKind == JsonValueKind.String)
                            fileOreMetal[p.Name] = p.Value.GetString().Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                }
                if (root.TryGetProperty("deposits", out var deps) && deps.ValueKind == JsonValueKind.Array)
                    foreach (var e in deps.EnumerateArray())
                    {
                        string why = null;
                        Deposit d = null;
                        try { d = ReadDeposit(e, group, name, out why); }
                        catch (Exception ex) when (ex is InvalidOperationException or FormatException or KeyNotFoundException) { why = ex.Message; }
                        if (d == null) { Skipped++; Problem(name, "deposit " + (Str(e, "id") ?? "?") + " skipped: " + why); continue; }
                        if (!ids.Add(d.Id)) { Skipped++; Problem(name, "deposit id " + d.Id + " is used twice; the second is skipped"); continue; }
                        Deposits.Add(d);
                    }
                if (root.TryGetProperty("areas", out var areas) && areas.ValueKind == JsonValueKind.Array)
                    foreach (var e in areas.EnumerateArray())
                    {
                        string why = null;
                        Area a = null;
                        try { a = ReadArea(e, group, name, out why); }
                        catch (Exception ex) when (ex is InvalidOperationException or FormatException or KeyNotFoundException) { why = ex.Message; }
                        if (a == null) { Skipped++; Problem(name, "area " + (Str(e, "id") ?? "?") + " skipped: " + why); continue; }
                        if (!ids.Add(a.Id)) { Skipped++; Problem(name, "area id " + a.Id + " is used twice; the second is skipped"); continue; }
                        Areas.Add(a);
                    }
            }
            catch (JsonException e) { Problem(name, "invalid JSON (" + e.Message + "); file skipped"); }
        }

        static string Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        static double Num(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.NaN;
        static bool Ok(double v) => double.IsFinite(v);

        Ore[] ReadOres(JsonElement e, out string why)
        {
            why = null;
            if (!e.TryGetProperty("ores", out var arr) || arr.ValueKind != JsonValueKind.Array) { why = "no ores"; return null; }
            var list = new List<Ore>();
            foreach (var o in arr.EnumerateArray())
            {
                string code = Str(o, "code");
                double share = Num(o, "share");
                if (string.IsNullOrWhiteSpace(code)) { why = "an ore without a code"; return null; }
                if (!Ok(share)) share = 1;
                if (!(share > 0)) continue;
                string zone = Str(o, "zone");
                list.Add(new Ore { Code = code.Trim(), Share = share, Zone = (sbyte)(zone == "top" ? 1 : zone == "bottom" ? -1 : 0) });
            }
            if (list.Count == 0) { why = "no ore with a positive share"; return null; }
            double sum = list.Sum(o => o.Share);
            foreach (var o in list) o.Share /= sum;
            return list.ToArray();
        }

        Deposit ReadDeposit(JsonElement e, string group, string file, out string why)
        {
            why = null;
            var d = new Deposit { Id = Str(e, "id"), Name = Str(e, "name") ?? Str(e, "id"), Group = group, Layer = Str(e, "layer"), File = file,
                Lat = Num(e, "lat"), Lon = Num(e, "lon"), Mt = Num(e, "mt"), Grade = Num(e, "grade"), Unit = Str(e, "unit"), Density = Num(e, "density"),
                TopM = Num(e, "topM"), BaseM = Num(e, "baseM"), LenKm = Num(e, "lenKm"), WidKm = Num(e, "widKm"), StrikeDeg = Num(e, "strikeDeg"), DipDeg = Num(e, "dipDeg"),
                Age = Str(e, "age"), Src = Str(e, "src"), Q = Str(e, "q") };
            if (string.IsNullOrWhiteSpace(d.Id)) { why = "no id"; return null; }
            if (!(Ok(d.Lat) && Math.Abs(d.Lat) <= 90 && Ok(d.Lon) && Math.Abs(d.Lon) <= 180)) { why = "lat/lon missing or out of range"; return null; }
            if (!(Ok(d.Mt) && d.Mt > 0)) { why = "mt missing or not positive"; return null; }
            int shape = Array.IndexOf(ShapeNames, Str(e, "shape"));
            if (shape < 0) { why = "unknown shape '" + Str(e, "shape") + "'"; return null; }
            d.Shape = (Shape)shape;
            d.Ores = ReadOres(e, out why);
            if (d.Ores == null) return null;
            if (fileOreMetal != null && e.TryGetProperty("grades", out var grades) && grades.ValueKind == JsonValueKind.Object)
                foreach (var o in d.Ores)
                {
                    if (!fileOreMetal.TryGetValue(o.Code, out var metals)) continue;
                    foreach (string m in metals)
                    {
                        double g = Num(grades, m);
                        if (Ok(g) && g >= 0) { o.Metal = m; o.Grade = g; break; }
                    }
                }
            if (e.TryGetProperty("est", out var est) && est.ValueKind == JsonValueKind.Array) d.Estimated = est.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()).ToArray();
            if (e.TryGetProperty("layers", out var layers) && layers.ValueKind == JsonValueKind.Array)
                foreach (var l in layers.EnumerateArray())
                {
                    int c = l.ValueKind == JsonValueKind.String ? Array.IndexOf(OreLayers.ClassNames, l.GetString()) : -1;
                    if (c > 0) d.Classes |= 1 << c;
                    else Problem(file, d.Id + ": unknown layer " + l.GetRawText() + " ignored");
                }
            if (d.Classes == 0 && d.Shape == Shape.Blanket) d.Classes = BlanketLayers;
            var defaulted = new List<string>();
            if (!(Ok(d.Density) && d.Density >= CatalogueV1DefaultsMinimumDensity && d.Density <= CatalogueV1DefaultsMaximumDensity)) { if (Ok(d.Density)) Problem(file, d.Id + ": density " + d.Density + " out of 0.8..8; default used"); d.Density = DefaultDensity(d.Shape, d.Ores[0].Code); }
            if (!(Ok(d.TopM) && d.TopM >= CatalogueV1DefaultsSurfaceTopMetres && d.TopM < CatalogueV1DefaultsMaximumDepthMetres)) { d.TopM = d.Shape is Shape.Blanket or Shape.Stock ? CatalogueV1DefaultsSurfaceTopMetres : CatalogueV1DefaultsTopMetres; defaulted.Add("topM"); }
            if (!(Ok(d.BaseM) && d.BaseM > d.TopM && d.BaseM < CatalogueV1DefaultsMaximumDepthMetres))
            {
                d.BaseM = d.TopM + d.Shape switch { Shape.Blanket => CatalogueV1DefaultsBlanketDepthMetres, Shape.Veins => CatalogueV1DefaultsVeinDepthMetres, Shape.Stock => CatalogueV1DefaultsStockDepthMetres, Shape.Dome => CatalogueV1DefaultsDomeDepthMetres, _ => CatalogueV1DefaultsDepthMetres };
                defaulted.Add("baseM");
            }
            double volume = d.Mt * CatalogueV1DefaultsTonnesPerMt / d.Density;
            if (!(Ok(d.LenKm) && d.LenKm > 0) || !(Ok(d.WidKm) && d.WidKm > 0))
            {
                // half the footprint ellipse filled over the depth range, footprint twice as long as wide (one given: the other from it)
                double area = volume / (CatalogueV1DefaultsFootprintFill * (d.BaseM - d.TopM));
                if (Ok(d.LenKm) && d.LenKm > 0) d.WidKm = Math.Min(d.LenKm, area / (Math.PI / CatalogueV1DefaultsEllipseDivisor * d.LenKm * CatalogueV1DefaultsMetresPerKm) / CatalogueV1DefaultsMetresPerKm);
                else if (Ok(d.WidKm) && d.WidKm > 0) d.LenKm = Math.Max(d.WidKm, area / (Math.PI / CatalogueV1DefaultsEllipseDivisor * d.WidKm * CatalogueV1DefaultsMetresPerKm) / CatalogueV1DefaultsMetresPerKm);
                else { d.WidKm = Math.Sqrt(area / (Math.PI / CatalogueV1DefaultsEllipseDivisor * CatalogueV1DefaultsFootprintAspect)) / CatalogueV1DefaultsMetresPerKm; d.LenKm = CatalogueV1DefaultsFootprintAspect * d.WidKm; }
                defaulted.Add("lenKm/widKm");
            }
            if (d.LenKm < d.WidKm) { (d.LenKm, d.WidKm) = (d.WidKm, d.LenKm); d.StrikeDeg = (Ok(d.StrikeDeg) ? d.StrikeDeg : 0) + CatalogueV1DefaultsRightAngleDegrees; }
            if (!Ok(d.StrikeDeg)) d.StrikeDeg = 0;
            if (!(Ok(d.DipDeg) && d.DipDeg >= 0 && d.DipDeg <= CatalogueV1DefaultsRightAngleDegrees)) d.DipDeg = d.Shape is Shape.Lens ? CatalogueV1DefaultsLensDipDegrees : d.Shape is Shape.Blanket ? CatalogueV1DefaultsBlanketDipDegrees : d.Shape is Shape.Veins ? CatalogueV1DefaultsVeinDipDegrees : CatalogueV1DefaultsRightAngleDegrees;
            if (!Ok(d.Grade) || d.Grade < 0) d.Grade = double.NaN;
            if (string.IsNullOrWhiteSpace(d.Layer)) d.Layer = "?";
            if (defaulted.Count > 0) Problem(file, d.Id + ": " + string.Join(", ", defaulted) + " missing; runtime default used");
            return d;
        }

        Area ReadArea(JsonElement e, string group, string file, out string why)
        {
            why = null;
            var a = new Area { Id = Str(e, "id"), Name = Str(e, "name") ?? Str(e, "id"), Group = group, Layer = Str(e, "layer") ?? "?", Age = Str(e, "age"), Src = Str(e, "src"), Mt = Num(e, "mt"), File = file };
            if (string.IsNullOrWhiteSpace(a.Id)) { why = "no id"; return null; }
            if (!e.TryGetProperty("geometry", out var g) || g.ValueKind != JsonValueKind.Object) { why = "no geometry"; return null; }
            string type = Str(g, "type");
            if (!g.TryGetProperty("coordinates", out var coords) || coords.ValueKind != JsonValueKind.Array) { why = "geometry without coordinates"; return null; }
            void Ring(JsonElement ring)
            {
                var pts = new List<double>();
                foreach (var p in ring.EnumerateArray())
                {
                    if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() < 2) continue;
                    double lon = p[0].GetDouble(), lat = p[1].GetDouble();
                    if (!(Ok(lon) && Ok(lat) && Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180)) continue;
                    pts.Add(lon); pts.Add(lat);
                }
                if (pts.Count >= 6) a.Rings.Add(pts.ToArray());
            }
            if (type == "Polygon") foreach (var r in coords.EnumerateArray()) Ring(r);
            else if (type == "MultiPolygon") foreach (var poly in coords.EnumerateArray()) foreach (var r in poly.EnumerateArray()) Ring(r);
            else { why = "geometry type " + type + " (Polygon or MultiPolygon only)"; return null; }
            if (a.Rings.Count == 0) { why = "no ring with three points"; return null; }
            a.West = 180; a.East = -180; a.South = 90; a.North = -90;
            foreach (var r in a.Rings)
                for (int i = 0; i < r.Length; i += 2) { a.West = Math.Min(a.West, r[i]); a.East = Math.Max(a.East, r[i]); a.South = Math.Min(a.South, r[i + 1]); a.North = Math.Max(a.North, r[i + 1]); }
            if (a.East - a.West > 180) { why = "crosses the antimeridian (split it into two polygons)"; return null; }
            if (!e.TryGetProperty("beds", out var beds) || beds.ValueKind != JsonValueKind.Array) { why = "no beds"; return null; }
            var list = new List<Bed>();
            foreach (var b in beds.EnumerateArray())
            {
                string code = Str(b, "code");
                double top = Num(b, "topM"), thick = Num(b, "thickM"), cover = Num(b, "cover");
                if (string.IsNullOrWhiteSpace(code) || !(Ok(top) && top >= 0 && top < CatalogueV1DefaultsMaximumDepthMetres) || !(Ok(thick) && thick > 0 && thick < CatalogueV1DefaultsMaximumBedThicknessMetres)) { Problem(file, a.Id + ": a bed without code, topM or thickM; bed skipped"); continue; }
                if (!(Ok(cover) && cover > 0)) cover = CatalogueV1DefaultsBedCover;
                var bed = new Bed { Ore = new Ore { Code = code.Trim(), Share = 1 }, TopM = top, ThickM = thick, Cover = Math.Min(1, cover), Grade = Num(b, "grade"), Unit = Str(b, "unit") };
                if (Ok(bed.Grade) && fileOreMetal != null && fileOreMetal.TryGetValue(bed.Ore.Code, out var metals) && metals.Length > 0) { bed.Ore.Metal = metals[0]; bed.Ore.Grade = bed.Grade; }
                list.Add(bed);
            }
            if (list.Count == 0) { why = "no usable bed"; return null; }
            a.Beds = list.ToArray();
            return a;
        }

        /// <summary>Density (t/m³) when the source gives none: by the first ore, else by shape.</summary>
        public static double DefaultDensity(Shape shape, string code) => code switch
        {
            "lignite" => 1.2, "bituminouscoal" => 1.35, "anthracite" => 1.55, "peat" => 1.1,
            "halite" or "sylvite" or "earth-saltflat" or "earth-saltflat-sylvite" => 2.15, "earth-gypsum" or "gypsum" => 2.3,
            "earth-bauxite" => 2.2, "earth-placergold" or "earth-placertin" or "earth-placerplatinum" => 2.0, "earth-bogiron" => 1.6, "earth-kaolin" => 2.1,
            "hematite" or "magnetite" => 3.5, "limonite" => 3.0, "chromite" => 3.8, "ilmenite" => 3.6,
            "borax" or "kernite" => 1.8, "phosphorite" => 2.6, "sulfur" => 2.1,
            _ => shape switch { Shape.Lens => 3.2, Shape.Blanket => 2.0, Shape.Dome => 2.15, _ => 2.7 },
        };

        /// <summary>Default layers for blankets: alluvial, outwash, laterite and saprolite.</summary>
        public static readonly int BlanketLayers = 1 << (int)OreLayers.Class.Alluvial | 1 << (int)OreLayers.Class.Outwash
            | 1 << (int)OreLayers.Class.Laterite | 1 << (int)OreLayers.Class.Saprolite;

        /// <summary>Removes unavailable ore codes, redistributes their shares, and returns log lines for entries left without a provider.</summary>
        public List<string> DropOres(Func<string, bool> installed)
        {
            var gone = new List<string>();
            for (int i = Deposits.Count - 1; i >= 0; i--)
            {
                var d = Deposits[i];
                if (d.Ores.All(o => installed(o.Code))) continue;
                var keep = d.Ores.Where(o => installed(o.Code)).ToArray();
                if (keep.Length == 0)
                {
                    gone.Add(d.Id + " (" + d.Name + "): " + string.Join("/", d.Ores.Select(o => o.Code)));
                    Deposits.RemoveAt(i);
                    continue;
                }
                double sum = keep.Sum(o => o.Share);
                foreach (var o in keep) o.Share /= sum;
                d.Ores = keep;
            }
            for (int i = Areas.Count - 1; i >= 0; i--)
            {
                var a = Areas[i];
                if (a.Beds.All(b => installed(b.Ore.Code))) continue;
                var keep = a.Beds.Where(b => installed(b.Ore.Code)).ToArray();
                if (keep.Length == 0)
                {
                    gone.Add("area " + a.Id + " (" + a.Name + "): " + string.Join("/", a.Beds.Select(b => b.Ore.Code)));
                    Areas.RemoveAt(i);
                    continue;
                }
                a.Beds = keep;
            }
            gone.Reverse();
            return gone;
        }

        /// <summary>The tier (0 poor, 1 medium, 2 rich, 3 bountiful) of a grade in a band; medium without a grade or band.</summary>
        public static int Tier(GradeBand band, double grade)
        {
            if (band == null || !double.IsFinite(grade)) return 1;
            return grade < band.Medium ? 0 : grade < band.Rich ? 1 : grade < band.Bountiful ? 2 : 3;
        }
        public GradeBand BandFor(string layer, string unit)
        {
            if (layer == null || !Bands.TryGetValue(layer, out var b)) return null;
            return unit == null || b.Unit == null || string.Equals(b.Unit, unit, StringComparison.OrdinalIgnoreCase) ? b : null;
        }
    }
}
