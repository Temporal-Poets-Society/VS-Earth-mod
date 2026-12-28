using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EarthMap.Core
{
    /// <summary>A rock of the rules (its id names it in profiles) and the block it is generated as.</summary>
    public sealed class GeologyMaterial
    {
        public string Id { get; set; }
        /// <summary>The vanilla block, the stand-in when the provider's is missing.</summary>
        public string Vanilla { get; set; }
        /// <summary>The mod that provides <see cref="Asset"/> (Geology Additions), or null for Earth's own copy.</summary>
        public string Provider { get; set; }
        public string Asset { get; set; }
        public string Note { get; set; }
        /// <summary>Rules 5 (EA-0190, <see cref="GeologyFacts.RockLayers"/>): the material whose sand, gravel, beach and lake-bed
        /// layers this one takes where its block is not one of vanilla's strata rocks (its own where they exist); null: none.</summary>
        public string Layers { get; set; }
    }

    public sealed class GeologyBed
    {
        public string Material { get; set; }
        /// <summary>The bed's share of the thickness scale (rules 1: of the column's height; later: of the reference
        /// thickness), at least 2 blocks.</summary>
        public double Fraction { get; set; }
    }

    /// <summary>A stratigraphic sequence: beds top down, then the basement.</summary>
    public sealed class GeologyProfile
    {
        /// <summary>The profile of places without mapped rock (vanilla's strata stay), required in every rules file.</summary>
        public const string UnknownId = "unknown";
        /// <summary>Rules 1 and 2: GLiM's unconsolidated cover, which keeps vanilla's strata too (rules 3 fills it).</summary>
        public const string CoveredId = "covered";

        public string Id { get; set; }
        public string Label { get; set; }
        public GeologyBed[] Beds { get; set; }
        public string Basement { get; set; }
        /// <summary>Rules 5 (EA-0242, <see cref="GeologyFacts.AndalusiteProfiles"/>): rock heated at low pressure, where Earth's
        /// andalusite may form in the profile's slate, phyllite and schist.</summary>
        public bool Andalusite { get; set; }
        /// <summary>Material index (into the rules' materials) of each bed; resolved at load.</summary>
        [JsonIgnore] public int[] BedIndex { get; internal set; }
        [JsonIgnore] public int BasementIndex { get; internal set; }
        /// <summary>Whether Earth lays this profile's rock (not unknown or covered ground).</summary>
        [JsonIgnore] public bool Regional => Id is not (UnknownId or CoveredId);
        /// <summary>Material index of a bed number (the basement below the last bed).</summary>
        public int MaterialOf(int bed) => bed < BedIndex.Length ? BedIndex[bed] : BasementIndex;
    }

    /// <summary>A reviewed regional envelope that overrides the grid's class profile inside its polygon.</summary>
    public sealed class GeologyProvince
    {
        public string Id { get; set; }
        public string Profile { get; set; }
        public string Source { get; set; }
        public string Note { get; set; }
        /// <summary>Outline as [lon, lat] pairs.</summary>
        public double[][] Polygon { get; set; }
        /// <summary>Rules 2 and later: GLiM classes the province may override (null: any, as in rules 1).</summary>
        public int[] Lithology { get; set; }

        public bool Holds(byte rock, double lat, double lon) => (Lithology == null || Array.IndexOf(Lithology, (int)rock) >= 0) && Contains(Polygon, lon, lat);

        /// <summary>Even-odd point in polygon.</summary>
        public static bool Contains(double[][] ring, double x, double y)
        {
            bool inside = false;
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            {
                var a = ring[i]; var b = ring[j];
                if ((a[1] > y) != (b[1] > y) && x < (b[0] - a[0]) * (y - a[1]) / (b[1] - a[1]) + a[0]) inside = !inside;
            }
            return inside;
        }
    }

    /// <summary>A reviewed salt occurrence (positive evidence for surface salt beds).</summary>
    public sealed class SaltSite
    {
        public string Id { get; set; }
        public double Lat { get; set; }
        public double Lon { get; set; }
        public double RadiusKm { get; set; }
        public string Source { get; set; }
        public string Note { get; set; }
    }

    /// <summary>Rules 2 and later: the grid's fills, the cells' jitter and warp, the reference surface's scale and the
    /// gravel lenses. Every key a version reads is required (no defaults in code).</summary>
    public sealed class GeologyGeneration
    {
        /// <summary>Gap classes (sea 0, water 11, no data 15, ice 16) filled from the nearest mapped cell within this radius.</summary>
        public double? FillRadiusCells { get; set; }
        public int[] FillLithology { get; set; }
        /// <summary>Jitter of the seeds that replace the square 0.5-degree cells (cell units, below 0.5).</summary>
        public double? VoronoiJitter { get; set; }
        public double? WarpLowWavelengthCells { get; set; }
        public double? WarpLowAmplitudeCells { get; set; }
        /// <summary>Stratigraphic thickness scale in blocks per block of sea-level height (world-height independent).</summary>
        public double? StrataThicknessPerSeaLevel { get; set; }
        /// <summary>Radius of the low-passed reference surface the bed boundaries follow.</summary>
        public double? DatumRadiusCells { get; set; }
        /// <summary>Gentle regional dip and undulation of the beds as a share of the thickness scale.</summary>
        public double? DatumUndulation { get; set; }
        public double? ThicknessVariation { get; set; }
        /// <summary>Rules 3 and later (decision 0101): GLiM's unconsolidated cover takes the nearest mapped bedrock within this
        /// radius (cells); rules 2's file has none.</summary>
        public double? CoveredFillRadiusCells { get; set; }
        /// <summary>Share of coarse-sediment ground (by GUM class number) carrying a gravel lens.</summary>
        public Dictionary<string, double> GravelCoverage { get; set; }
    }

    /// <summary>Rules 4 (EA-0198): GLiM's 6-letter codes, as the 30″ rock set holds them, to profiles. The first pattern that
    /// matches wins ('?' any letter); other codes take their first two letters' profile from Classes.</summary>
    public sealed class LithoTable
    {
        public string Note { get; set; }
        public string[][] Patterns { get; set; }
        public Dictionary<string, string> Classes { get; set; }
        /// <summary>First levels that are not bedrock. Never read by generation (the rock set's own bedrock field answers under
        /// cover, water and ice); kept because rules 4 worlds' fingerprints include it.</summary>
        public string[] NotBedrock { get; set; }
    }

    /// <summary>
    /// One geology rules file (assets/earth/config/geology-rules-v<i>N</i>.json), parsed and checked: its materials,
    /// profiles, the grid classes' profiles, provinces, salt sites, preserved blocks, and the sections its version has
    /// (generation from rules 2, the oldest this build reads; litho from rules 4). Files are frozen once a world uses them
    /// (decision 0002).
    /// </summary>
    public sealed class GeologyRules
    {
        sealed class RuleFile
        {
            public LithoTable Litho { get; set; }
            public int Version { get; set; }
            public GeologyMaterial[] Materials { get; set; }
            public GeologyProfile[] Profiles { get; set; }
            public Dictionary<string, string> Classes { get; set; }
            public GeologyProvince[] Provinces { get; set; }
            public SaltSite[] SaltSites { get; set; }
            public string[] Preserve { get; set; }
            public GeologyGeneration Generation { get; set; }
        }
        static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

        public int Version { get; }
        public IReadOnlyList<GeologyMaterial> Materials { get; }
        public IReadOnlyDictionary<string, GeologyProfile> Profiles => profiles;
        /// <summary>The grid's GLiM class numbers to profile ids, as the file has them.</summary>
        public IReadOnlyDictionary<string, string> Classes { get; }
        public IReadOnlyList<GeologyProvince> Provinces { get; }
        public IReadOnlyList<SaltSite> SaltSites { get; }
        /// <summary>Block code paths the strata pass never replaces.</summary>
        public IReadOnlyList<string> Preserve { get; }
        /// <summary>Rules 2 and later; null in rules 1.</summary>
        public GeologyGeneration Generation { get; }
        /// <summary>Rules 4; null before.</summary>
        public LithoTable Litho { get; }
        public GeologyProfile Unknown { get; }
        readonly Dictionary<string, GeologyProfile> profiles;
        readonly GeologyProfile[] classProfile = new GeologyProfile[256];

        public GeologyRules(string json)
        {
            RuleFile f;
            try { f = JsonSerializer.Deserialize<RuleFile>(json, Options); }
            catch (Exception e) when (e is JsonException or FormatException or NotSupportedException)
            { throw new ArgumentException("Unreadable regional geology dataset: " + e.Message, e); }
            if (f == null || !RegionalGeologyCatalog.IsSupportedRulesVersion(f.Version)) throw new ArgumentException("Unsupported or incomplete regional geology dataset");
            Version = f.Version;
            Materials = f.Materials ?? throw new ArgumentException("No geology material mappings");
            if (Materials.Any(m => m == null || string.IsNullOrWhiteSpace(m.Id) || string.IsNullOrWhiteSpace(m.Vanilla))) throw new ArgumentException("Incomplete geology material mapping");
            var ids = new HashSet<string>(Materials.Select(m => m.Id));
            if (ids.Count != Materials.Count) throw new ArgumentException("Duplicate geological material");
            // rules 5's sections (EA-0190, EA-0242): the layer stand-ins and the andalusite profiles, only from rules 5 on
            if (Materials.Any(m => m.Layers != null) && !GeologyFacts.RockLayers(f.Version)) throw new ArgumentException($"rules v{f.Version} name no layer stand-ins");
            if (Materials.Any(m => m.Layers != null && (!ids.Contains(m.Layers) || m.Layers == m.Id))) throw new ArgumentException("A material's layers name an unknown material");
            if (f.Profiles == null || f.Classes == null) throw new ArgumentException("No geology profiles/classes");
            profiles = f.Profiles.ToDictionary(p => p.Id, StringComparer.Ordinal);
            if (GeologyFacts.AndalusiteProfiles(f.Version) != profiles.Values.Any(p => p.Andalusite))
                throw new ArgumentException($"rules v{f.Version} {(GeologyFacts.AndalusiteProfiles(f.Version) ? "need" : "have no")} andalusite profiles");
            foreach (var p in profiles.Values)
            {
                if (!ids.Contains(p.Basement) || p.Beds == null || p.Beds.Length > BedLayout.MaxBeds || p.Beds.Any(b => b == null || !ids.Contains(b.Material) || !(b.Fraction > 0)) || p.Beds.Sum(b => b.Fraction) > .95)
                    throw new ArgumentException("Invalid geological profile: " + p.Id);
                p.BedIndex = p.Beds.Select(b => MaterialIndex(b.Material)).ToArray();
                p.BasementIndex = MaterialIndex(p.Basement);
            }
            Classes = f.Classes;
            var classes = f.Classes.ToDictionary(p => byte.Parse(p.Key, CultureInfo.InvariantCulture), p => p.Value);
            Provinces = f.Provinces ?? Array.Empty<GeologyProvince>();
            SaltSites = f.SaltSites ?? Array.Empty<SaltSite>();
            if (SaltSites.Any(s => s == null || s.RadiusKm <= 0 || s.RadiusKm > 10 || Math.Abs(s.Lat) > 90 || Math.Abs(s.Lon) > 180 || string.IsNullOrWhiteSpace(s.Source)))
                throw new ArgumentException("Invalid salt occurrence kernel");
            if (!profiles.TryGetValue(GeologyProfile.UnknownId, out var unknown) || classes.Values.Any(p => !profiles.ContainsKey(p)))
                throw new ArgumentException("Unknown profile or unreferenced province");
            Unknown = unknown;
            foreach (var p in Provinces)
                if (p == null || !profiles.ContainsKey(p.Profile ?? "") || string.IsNullOrWhiteSpace(p.Source) || p.Polygon == null || p.Polygon.Length < 3
                   || p.Polygon.Any(v => v == null || v.Length < 2 || !double.IsFinite(v[0]) || !double.IsFinite(v[1]) || Math.Abs(v[1]) > 90 || Math.Abs(v[0]) > 360))
                    throw new ArgumentException("Invalid geological province: " + (p?.Id ?? "(null)"));
            foreach (var kv in classes) classProfile[kv.Key] = profiles[kv.Value];
            // each version's sections: every version this build reads (2 and later, decision 0122) has a generation block and
            // a preserve list, rules 4 and later the litho table
            if (f.Generation == null) throw new ArgumentException($"rules v{Version} need a generation block");
            Preserve = f.Preserve ?? throw new ArgumentException($"rules v{Version} need a preserve list");
            Generation = CheckGeneration(f.Generation, GeologyFacts.CoveredFill(Version));
            if (GeologyFacts.FineRock(Version) != (f.Litho != null)) throw new ArgumentException($"rules v{Version} {(f.Litho == null ? "need" : "have no")} a litho table");
            if (f.Litho != null) Litho = CheckLitho(f.Litho);
        }

        public int MaterialIndex(string id) { for (int i = 0; i < Materials.Count; i++) if (Materials[i].Id == id) return i; return -1; }
        public GeologyProfile ProfileById(string id) => profiles.TryGetValue(id ?? "", out var p) ? p : null;
        /// <summary>The profile of a grid class, or <see cref="Unknown"/>.</summary>
        public GeologyProfile ClassProfile(byte rock) => classProfile[rock] ?? Unknown;

        static GeologyGeneration CheckGeneration(GeologyGeneration g, bool coveredFill)
        {
            if (g.FillRadiusCells == null || g.FillLithology == null || g.VoronoiJitter == null || g.WarpLowWavelengthCells == null || g.WarpLowAmplitudeCells == null
                || g.StrataThicknessPerSeaLevel == null || g.DatumRadiusCells == null || g.DatumUndulation == null || g.ThicknessVariation == null || g.GravelCoverage == null
                || coveredFill && g.CoveredFillRadiusCells == null)
                throw new ArgumentException("Incomplete geology generation settings");
            if (!(g.FillRadiusCells >= 0 && g.FillRadiusCells <= 6) || !(g.VoronoiJitter >= 0 && g.VoronoiJitter < .5) || !(g.WarpLowWavelengthCells > 0) || !(g.WarpLowAmplitudeCells >= 0 && g.WarpLowAmplitudeCells <= 1)
               || !(g.StrataThicknessPerSeaLevel > 0 && g.StrataThicknessPerSeaLevel <= 2) || !((g.CoveredFillRadiusCells ?? 0) >= 0 && (g.CoveredFillRadiusCells ?? 0) <= 6)
               || !(g.DatumRadiusCells > 0 && g.DatumRadiusCells <= 3) || !(Math.Abs(g.DatumUndulation.Value) <= 1) || !(g.ThicknessVariation >= 0 && g.ThicknessVariation < .9))
                throw new ArgumentException("Invalid v2 geology generation settings");
            foreach (var s in g.GravelCoverage.Keys)
                if (!byte.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out byte b) || b >= 64) throw new ArgumentException("Invalid gravel coverage class");
            return g;
        }

        LithoTable CheckLitho(LithoTable l)
        {
            if (l.Patterns == null || l.Classes == null) throw new ArgumentException("Incomplete litho table");
            foreach (var pat in l.Patterns)
                if (pat == null || pat.Length != 2 || pat[0]?.Length != 6 || !profiles.ContainsKey(pat[1] ?? ""))
                    throw new ArgumentException("Invalid litho pattern: " + (pat == null ? "(null)" : string.Join(" ", pat)));
            foreach (var kv in l.Classes)
                if (kv.Key.Length != 2 || !GlimClass.ByCode.ContainsKey(kv.Key) || !profiles.ContainsKey(kv.Value ?? ""))
                    throw new ArgumentException("Invalid litho class: " + kv.Key);
            return l;
        }
    }
}
