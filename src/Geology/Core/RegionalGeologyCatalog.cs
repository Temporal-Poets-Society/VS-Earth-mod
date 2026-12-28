using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>
    /// The rock as the rules map it, at a latitude and longitude: one rules version (<see cref="GeologyRules"/>) over the 0.5°
    /// grid (<see cref="GeologyGrid"/>, filled as the version says) or, in rules 4, the 30″ rock set (<see cref="RockMap"/>),
    /// with the provinces on top. Immutable once its rock set is attached; the world's binding is <see cref="RockWorld"/>.
    /// </summary>
    public sealed class RegionalGeologyCatalog
    {
        /// <summary>Rules version stamped into new worlds.</summary>
        public const int RulesVersion = 7;
        /// <summary>The newest rules that read no 30″ rock set: a new world whose source lacks the set is saved with these
        /// (GeologyDownloads.RockSet).</summary>
        public const int GridRulesVersion = 3;
        /// <summary>Oldest rules version this code still reproduces exactly: 2, the oldest a world of Earth 2.0.0 or later can
        /// hold (decision 0122; rules 1 was 0.12's).</summary>
        public const int OldestRulesVersion = 2;
        /// <summary>Rules 6 were in test builds alone; their file held closed maps and is gone (decision 0133). The number is never used again.</summary>
        public const int WithdrawnRulesVersion = 6;
        public static bool IsSupportedRulesVersion(int version) => version >= OldestRulesVersion && version <= RulesVersion && version != WithdrawnRulesVersion;
        /// <summary>The categorical GLiM and GUM grid every version reads (rules 2 and later fill it at load).</summary>
        public const string GridAsset = "earth:config/geology-grids-v1.json";
        public static string RulesAsset(int version) => "earth:config/geology-rules-v" + version.ToString(CultureInfo.InvariantCulture) + ".json";

        static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };
        readonly GeologyRules rules;
        readonly GeologyGrid grid;
        readonly GeologyCells cells;
        readonly ConcurrentDictionary<string, GeologyProfile> codeProfile = new(StringComparer.Ordinal);
        RockMap rockMap;
        UnmappedRock unmapped;

        public RegionalGeologyCatalog(string gridJson, string rulesJson)
        {
            GeologyGrid.GridFile file;
            try { file = JsonSerializer.Deserialize<GeologyGrid.GridFile>(gridJson, Options); }
            catch (Exception e) when (e is JsonException or FormatException or NotSupportedException)
            { throw new ArgumentException("Unreadable regional geology dataset: " + e.Message, e); }
            rules = new GeologyRules(rulesJson);
            grid = new GeologyGrid(file);
            GeologyVersion.Fill(rules, grid);
            cells = GeologyVersion.Cells(rules);
            Fingerprint = GeologyFingerprint.Of(rules, grid, null, null);
        }

        public GeologyRules Rules => rules;
        public GeologyGrid Grid => grid;
        public int Version => rules.Version;
        public IReadOnlyList<GeologyMaterial> Materials => rules.Materials;
        public IReadOnlyList<GeologyProvince> Provinces => rules.Provinces;
        public IReadOnlyList<SaltSite> SaltSites => rules.SaltSites;
        public IReadOnlyList<string> Preserve => rules.Preserve;
        public GeologyGeneration Generation => rules.Generation;
        /// <summary><see cref="GeologyFingerprint"/> of the grid, the rules and the attached rock set.</summary>
        public string Fingerprint { get; private set; }
        public int MaterialIndex(string id) => rules.MaterialIndex(id);
        public GeologyProfile ProfileById(string id) => rules.ProfileById(id);
        public IEnumerable<GeologyProfile> AllProfiles => rules.Profiles.Values;

        /// <summary>Rules 4: the 30″ rock set this world reads (EarthGeology attaches it before the first chunk). It joins the
        /// fingerprint. Without one, a rules 4 catalogue answers from the 0.5° grid as rules 3 does (tools only; the game never
        /// generates rules 4 without its set).</summary>
        /// <param name="land">Rules 7: the plausible rock of unmapped land, required with the set; null in older rules.</param>
        public void AttachRocks(RockMap map, UnmappedRock land = null)
        {
            if (rules.Litho == null) throw new InvalidOperationException("rules v" + Version + " read no rock set");
            if (GeologyVersion.ReadsUnmappedRock(Version) != (land != null)) throw new ArgumentException("rules v" + Version + (land == null ? " need" : " read no") + " rock of unmapped land");
            rockMap = map ?? throw new ArgumentNullException(nameof(map));
            unmapped = land;
            Fingerprint = GeologyFingerprint.Of(rules, grid, map.Name, land?.Name);
        }
        public RockMap Rocks => rockMap;

        /// <summary>Rules 4: the profile of a GLiM code (first matching litho pattern, else its first level's class).</summary>
        public GeologyProfile ProfileOfCode(string code)
        {
            var litho = rules.Litho;
            if (code == null || code.Length < 2 || litho == null) return rules.Unknown;
            return codeProfile.GetOrAdd(code, c =>
            {
                foreach (var pat in litho.Patterns)
                {
                    string s = pat[0]; bool ok = c.Length == 6;
                    for (int k = 0; ok && k < 6; k++) ok = s[k] == '?' || s[k] == c[k];
                    if (ok) return rules.Profiles[pat[1]];
                }
                return litho.Classes.TryGetValue(c.Substring(0, 2), out var id) ? rules.Profiles[id] : rules.Unknown;
            });
        }

        /// <summary>The rules' answer at a point (unwarped; <see cref="RockWorld.Sample"/> warps world columns first).</summary>
        public GeologySample At(double lat, double lon, bool outsideEarth = false)
        {
            if (outsideEarth || !double.IsFinite(lat) || !double.IsFinite(lon) || lat < -90 || lat > 90)
                return new GeologySample(0, 0, rules.Unknown, null, "Outside mapped Earth", true);
            lon = WrapLongitude(lon);
            int i = cells.CellOf(lat, lon);
            byte cover = grid.Sediment[i];
            return rockMap != null ? AtFine(lat, lon, cover) : AtGrid(lat, lon, i, cover);
        }

        /// <summary>The 0.5° cell's class, or the province holding the point.</summary>
        GeologySample AtGrid(double lat, double lon, int i, byte cover)
        {
            byte rock = grid.Lithology[i];
            bool borrowed = grid.Filled != null && grid.Filled[i];
            if (ProvinceAt(rock, lat, lon) is { } p) return new GeologySample(rock, cover, rules.Profiles[p.Profile], p.Id, p.Source, false, borrowed);
            return new GeologySample(rock, cover, rules.ClassProfile(rock), null,
                borrowed ? "GLiM/GUM 0.5 degree, nearest mapped cell (coast/no-data fill); subsurface synthesized" : "GLiM/GUM 0.5 degree; subsurface synthesized", false, borrowed);
        }

        /// <summary>Rules 4: the rock from the 30″ set's cell; the cover class (clay, peat, gravel lenses) stays GUM's 0.5°
        /// class. Off the set (sea beyond its fill) the profile is unknown, as an unmapped 0.5° cell's.</summary>
        GeologySample AtFine(double lat, double lon, byte cover)
        {
            var c = rockMap.At(lat, lon);
            if (unmapped?.CodeAt(lat, lon, c) is string guess)
                return new GeologySample(ClassOf(guess), cover, ProfileOfCode(guess), null, $"nobody has mapped the rock here; {guess} as in mapped land of the same kind of crust ({unmapped.Name})");
            if (!c.Mapped) return new GeologySample(0, cover, rules.Unknown, null, "30\" rock set: no rock mapped here; subsurface synthesized");
            string code = c.Rock ?? c.Surface;
            byte rock = ClassOf(code);
            if (ProvinceAt(rock, lat, lon) is { } p) return new GeologySample(rock, cover, rules.Profiles[p.Profile], p.Id, p.Source, false, c.Borrowed);
            string from = c.Source == "glim" ? "GLiM full resolution (Hartmann & Moosdorf 2012)"
                : c.Source != null && c.Source.StartsWith("macrostrat", StringComparison.Ordinal) ? "Macrostrat " + c.Source.Substring("macrostrat".Length).TrimStart('-') + " (CC BY 4.0)" : c.Source;
            string what = c.Borrowed ? $"{c.Surface ?? "-"}, bedrock {code} from the nearest mapped rock" : code;
            return new GeologySample(rock, cover, ProfileOfCode(code), null, $"30\" rock set, {from}: {what}; subsurface synthesized", false, c.Borrowed);
        }

        static byte ClassOf(string code) => GlimClass.ByCode.TryGetValue(code.Substring(0, 2), out byte b) ? b : GlimClass.None;

        /// <summary>The first province whose outline holds the point and whose classes allow the rock, or null.</summary>
        GeologyProvince ProvinceAt(byte rock, double lat, double lon)
        {
            foreach (var p in rules.Provinces) if (p.Holds(rock, lat, lon)) return p;
            return null;
        }

        /// <summary>The reviewed salt kernel holding the point, or null (unknown, never absence).</summary>
        public SaltSite SaltOccurrence(double lat, double lon) => SurfaceDeposits.SaltOccurrence(rules.SaltSites, lat, lon);

        public static double WrapLongitude(double lon) => ((lon + 180) % 360 + 360) % 360 - 180;
    }
}
