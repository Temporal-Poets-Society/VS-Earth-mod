using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>
    /// Native ranges for the ground-plant block patches of regional plant packs (Floral Zones). Pure and immutable after
    /// construction: providers supply only block codes, the game adapter (EarthPlants) supplies positions.
    /// A patch is either outside the catalogue (vanilla/unrelated mods: unchanged), climate-only (wild crops, plants
    /// without an identifiable range) or gated: it may only generate in the WGSRPD level-3 botanical countries of its
    /// species (WCVP native range) or, where no species range exists, of its pack's floristic region.
    /// </summary>
    public sealed class RegionalPlantCatalog
    {
        public const int RulesVersion = 1;
        /// <summary>The newest rules of what a plant's range replaces (EarthParams.PlantLimitRules, EA-0348): 1 = the highest fertility too, and the
        /// forest limits a rule names wrong (<see cref="Rule.Forest"/>); 2 = plants of poor ground whose mod does not say so ask the soil too (EA-0489, <see cref="PoorGround"/>).</summary>
        public const int LimitRulesVersion = 2;
        /// <summary>Plant-gate lookups share one 8x8-block cell; the centre is four blocks from its origin.</summary>
        public const int CellShift = 3;
        public const double CellCentreOffset = 4.0;
        public const double MinimumArableShare = 0.5, MinimumRiparianWeight = 0.5;
        /// <summary>Farthest (degrees) an aquatic patch in open water looks for the nearest botanical country.</summary>
        public const double WaterSearchDegrees = BotanicalRegions.WaterSearchDegrees;

        public sealed class Rule
        {
            public string Id { get; set; }
            public string Provider { get; set; }
            /// <summary>species (WCVP native range), packRegion (pack's floristic region) or climateOnly.</summary>
            public string Basis { get; set; }
            public string Name { get; set; }
            public string PackTaxon { get; set; }
            public string[] Taxa { get; set; }
            public string[] TaxonIds { get; set; }
            public string[] Regions { get; set; }
            public string PackRegion { get; set; }
            public string Reason { get; set; }
            /// <summary>Aquatic block: may stand in open water outside the botanical polygons.</summary>
            public bool Water { get; set; }
            public string[] Codes { get; set; }
            public string Note { get; set; }
            /// <summary>Set by hand, with <see cref="ForestWhy"/>, where the pack's forest limits contradict the plant's real ground:
            /// <see cref="OpenLand"/> it needs no trees round it, <see cref="ClosedForest"/> no forest is too dense for it; null: the pack's limits.</summary>
            public string Forest { get; set; }
            public string ForestWhy { get; set; }
            public const string OpenLand = "open", ClosedForest = "closed";
            public bool ClimateOnly => Basis == "climateOnly";
        }
        public sealed class InventoryEntry
        {
            public string Provider { get; set; }
            public string File { get; set; }
            public int Index { get; set; }
            public string Comment { get; set; }
            public string Placement { get; set; }
            public string[] Codes { get; set; }
            public string[] Rules { get; set; }
            public string Basis { get; set; }
        }
        public sealed class ProviderInfo
        {
            public string Id { get; set; }
            public string Version { get; set; }
            public string Sha256 { get; set; }
            public int Patches { get; set; }
            public string FloristicRegion { get; set; }
        }
        public sealed class RuleFile
        {
            public int Version { get; set; }
            public ProviderInfo[] Providers { get; set; }
            public Dictionary<string, string[]> PackRegions { get; set; }
            public Rule[] Rules { get; set; }
            public InventoryEntry[] Inventory { get; set; }
        }
        public enum GateKind { Vanilla, Unknown, ClimateOnly, Gated }

        public BotanicalRegions Geography { get; }
        /// <summary>The species' ranges the rules live by; null: lists of countries alone.</summary>
        public SpeciesRanges Living { get; }
        /// <summary>Rules of installed providers.</summary>
        public IReadOnlyList<Rule> Rules { get; }
        /// <summary>Reviewed patch inventory of installed providers.</summary>
        public IReadOnlyList<InventoryEntry> Inventory { get; }
        /// <summary>Reviewed provider releases that are installed.</summary>
        public IReadOnlyList<ProviderInfo> Providers { get; }
        public IReadOnlyDictionary<string, string[]> PackRegions { get; }

        readonly Dictionary<string, Rule> byCode = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<Rule, PlantRange> ranges = new(ReferenceEqualityComparer.Instance);
        readonly HashSet<string> domains = new(StringComparer.OrdinalIgnoreCase);
        static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

        public RegionalPlantCatalog(string rulesJson, string regionsJson, IEnumerable<string> installedProviders, SpeciesRanges living = null)
            : this(rulesJson, BotanicalRegions.Shared(regionsJson), installedProviders, living) { }

        /// <param name="living">The species' ranges the rules live by (key "plant/" and the rule's id); null: the lists and the
        /// pack's own climate limits.</param>
        public RegionalPlantCatalog(string rulesJson, BotanicalRegions geography, IEnumerable<string> installedProviders, SpeciesRanges living = null)
        {
            var file = JsonSerializer.Deserialize<RuleFile>(rulesJson, JsonOptions);
            if (file?.Version != RulesVersion || file.Rules == null || file.Providers == null)
                throw new ArgumentException("Unsupported regional plant rules version");
            Geography = geography ?? throw new ArgumentNullException(nameof(geography));
            Living = living;
            var installed = new HashSet<string>(installedProviders ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            Providers = file.Providers.Where(p => installed.Contains(p.Id)).ToArray();
            foreach (var p in Providers) domains.Add(p.Id);
            var rules = new List<Rule>();
            foreach (var r in file.Rules)
            {
                if (r?.Provider == null || r.Codes == null || r.Codes.Length == 0 || r.Taxa == null || r.Regions == null)
                    throw new ArgumentException("Invalid regional plant rule " + r?.Id);
                if (r.Basis != "species" && r.Basis != "packRegion" && r.Basis != "climateOnly")
                    throw new ArgumentException("Unknown regional plant rule basis " + r.Basis + " for " + r.Id);
                if (r.ClimateOnly != (r.Regions.Length == 0))
                    throw new ArgumentException("Regional plant rule " + r.Id + " must list regions unless climate-only");
                if (r.Forest is not (null or Rule.OpenLand or Rule.ClosedForest) || (r.Forest == null) != string.IsNullOrWhiteSpace(r.ForestWhy))
                    throw new ArgumentException("Regional plant rule " + r.Id + ": unknown forest " + r.Forest + ", or one without its reason");
                var range = Geography.Set(r.Regions, code => throw new ArgumentException("Unknown botanical region " + code + " in " + r.Id));
                if (!domains.Contains(r.Provider)) continue;
                foreach (string code in r.Codes)
                {
                    if (!code.StartsWith(r.Provider + ":", StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("Regional plant code " + code + " outside its provider " + r.Provider);
                    if (!byCode.TryAdd(code, r)) throw new ArgumentException("Conflicting regional plant code " + code);
                }
                ranges[r] = new PlantRange(range, living?.Find(PlacementCatalogue.RangeKey + r.Id));
                rules.Add(r);
            }
            Rules = rules;
            Inventory = (file.Inventory ?? Array.Empty<InventoryEntry>()).Where(e => domains.Contains(e.Provider)).ToArray();
            var packRegions = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in file.PackRegions ?? new Dictionary<string, string[]>())
            {
                if (pair.Value.Any(c => Geography.IndexOf(c) < 0)) throw new ArgumentException("Unknown botanical region in pack region " + pair.Key);
                packRegions[pair.Key] = pair.Value;
            }
            PackRegions = packRegions;
        }

        /// <summary>A rule's range; null for one the pack's own climate limits alone decide.</summary>
        internal PlantRange RangeOf(Rule r) => r.ClimateOnly ? null : ranges[r];

        /// <summary>Rule for an exact block code ("domain:path"), or null.</summary>
        public Rule Find(string code) => code != null && byCode.TryGetValue(code, out var r) ? r : null;

        /// <summary>True when the code belongs to an installed provider covered by this catalogue.</summary>
        public bool Covers(string code)
        {
            if (code == null) return false;
            int colon = code.IndexOf(':');
            if (colon <= 0) return false;
            // Startup only; avoid a substring by scanning the (few) provider domains.
            foreach (string d in domains)
                if (d.Length == colon && string.Compare(code, 0, d, 0, colon, StringComparison.OrdinalIgnoreCase) == 0) return true;
            return false;
        }

        /// <summary>
        /// Gate for one block patch. Vanilla: no code from a covered provider. Unknown: a covered provider's code without
        /// a reviewed rule, or a mix with uncovered codes (keeps vanilla rules). ClimateOnly: any climate-only species.
        /// </summary>
        public PlantGate CreateGate(IEnumerable<string> codes, bool waterPlacement, out GateKind kind)
        {
            kind = GateKind.Vanilla;
            if (codes == null) return null;
            bool covered = false, uncovered = false, unknown = false, climateOnly = false, water = waterPlacement;
            var rules = new List<Rule>();
            foreach (string code in codes)
            {
                if (!Covers(code)) { uncovered = true; continue; }
                covered = true;
                var r = Find(code);
                if (r == null) { unknown = true; continue; }
                if (r.ClimateOnly) { climateOnly = true; continue; }
                water |= r.Water;
                if (!rules.Contains(r)) rules.Add(r);
            }
            if (!covered) return null;
            if (unknown || uncovered) { kind = GateKind.Unknown; return null; }
            if (climateOnly) { kind = GateKind.ClimateOnly; return null; }
            kind = GateKind.Gated;
            return new PlantGate(rules.ConvertAll(r => ranges[r]).ToArray(), water, rules.ToArray());
        }

        /// <summary>Botanical region index at a position (-1: none): <see cref="BotanicalRegions.At"/> for land or water.</summary>
        public int RegionAt(double lat, double lon, bool water)
            => Geography.At(lat, lon, water ? BotanicalRegions.Surface.Water : BotanicalRegions.Surface.Land);

        /// <summary>Convenience for reports/tests: does this block code's rule allow generation here?</summary>
        public bool Allows(string code, double lat, double lon, bool water = false)
        {
            var r = Find(code);
            if (r == null || r.ClimateOnly) return true;
            int region = RegionAt(lat, lon, water || r.Water);
            return ranges[r].Countries.Contains(region);
        }
    }

    /// <summary>Where the plants of one block patch may grow; immutable.</summary>
    public sealed class PlantGate
    {
        readonly PlantRange[] plants;
        /// <summary>Every plant has a range of its own (<see cref="PlantRange.Living"/>), so the patch's climate limits may go.</summary>
        public bool Living { get; }
        /// <summary>Its own number, to draw its places apart from other patches'.</summary>
        public int Salt { get; }
        public bool Water { get; }
        public IReadOnlyList<RegionalPlantCatalog.Rule> Rules { get; }
        /// <summary>Names of the plants the gate stands for (pack taxa, or placement-catalogue taxa).</summary>
        public IReadOnlyList<string> Names { get; }
        /// <summary>Gate from the placement catalogue (decision 0047) rather than a plant pack's rules.</summary>
        public bool Placement { get; }
        /// <summary>Placement-catalogue taxa: their Earth climate envelopes replace the patch's own climate limits.</summary>
        public IReadOnlyList<PlacementCatalogue.Taxon> Taxa { get; } = Array.Empty<PlacementCatalogue.Taxon>();
        PlantGate(PlantRange[] plants, bool water, string[] names)
        {
            this.plants = plants;
            Water = water;
            Names = names;
            Living = plants.All(p => p.Living != null);
            Salt = (int)WeatherNoise.Fnv1a(string.Join("|", names));
        }
        public PlantGate(PlantRange[] plants, bool water, RegionalPlantCatalog.Rule[] rules)
            : this(plants, water, Array.ConvertAll(rules, r => r.Taxa.Length > 0 ? r.Taxa[0] : r.Id))
            => Rules = rules;
        public PlantGate(PlantRange[] plants, bool water, PlacementCatalogue.Taxon[] taxa) : this(plants, water, Array.ConvertAll(taxa, t => t.Name))
        {
            Rules = Array.Empty<RegionalPlantCatalog.Rule>();
            Taxa = taxa;
            HasCrop = taxa.Any(t => t.Kind == "crop");
            Placement = true;
        }
        /// <summary>Whether any of the gate's taxa is a crop (the arable-land habitat applies).</summary>
        public bool HasCrop { get; }
        /// <summary>Whether any plant's source lists this botanical country.</summary>
        public bool Allows(int region)
        {
            foreach (var p in plants) if (p.Countries.Contains(region)) return true;
            return false;
        }
        /// <summary>Whether every plant of the patch is one <see cref="RegionalPlantCatalog.Rule.Forest"/> says this of.</summary>
        public bool Forest(string of) => Rules.Count > 0 && Rules.All(r => r.Forest == of);
        /// <summary>0..1: how well the place suits the plant of the patch it suits best.</summary>
        public double Suits(in PlantSite site, double lapse)
        {
            double best = 0;
            foreach (var p in plants) best = Math.Max(best, p.Suits(site, lapse));
            return best;
        }
    }
}
