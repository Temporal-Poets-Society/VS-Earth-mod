using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace EarthMap.Core
{
    // Deliberately independent of game and content-mod assemblies. Providers only supply asset codes.
    // Immutable after construction; safe to share between world-generation threads.
    public sealed class RegionalTreeCatalog
    {
        /// <summary>
        /// 2: three-tier pick (native, regional analogue, pre-0.9 climate pick), Earth climate envelopes from each species'
        /// native range, spruces in the generic fir analogue, corrected elm/alder taxa, WCVP error exclusions,
        /// shared (not averaged) alias weights and blended botanical borders.
        /// (1.23 port P6, EA-0205, no new number: these rules are adopted by every regional world, WorldUpgrades.Regional)
        /// game 1.23's own willow generator has the tree willows' rule; where an installed mod's rule names a vanilla rule's
        /// generator (Wildcraft Trees' game:willow, whose treegen file replaces the game's), the mod's rule holds it.
        /// (EA-0377, no new number either) the game's willow keeps its weight where the game has switched it off.
        /// (EA-0434, no new number either) the game's willow, a weeping one, grows by water and on wet ground alone.
        /// </summary>
        public const int RulesVersion = 2;
        /// <summary>The newest rules for trees in hot deserts (EarthParams.DesertTreeRules).</summary>
        public const int DesertRulesVersion = 1;

        public sealed class Rule
        {
            public string Provider { get; set; }
            public string[] Generators { get; set; }
            public string[] Taxa { get; set; }
            public string[] TaxonIds { get; set; }
            public string[] Regions { get; set; }
            public string Note { get; set; }
            /// <summary>(Vanilla rules) the mods whose rule for the same generator is expected to hold it, their treegen file
            /// replacing the game's (Wildcraft Trees' game:willow); any other mod taking a vanilla generator is warned about.</summary>
            public string[] ReplacedBy { get; set; }
            /// <summary>(EA-0397) Another tree the generators stand for, beside the one whose shape they have, until an installed mod brings
            /// it: America's white pine for the game's Scots pine. Each kind has a rule, a range and a climate of its own; null for the
            /// generators' own rule.</summary>
            public string Kind { get; set; }
            /// <summary>The key of its map in the range file where that isn't its generator's (<see cref="RuleFile.FloodTrees"/>).</summary>
            public string Range { get; set; }
            /// <summary>(TR-0030) A real bush of the lands its map holds, not a tree that stands small among the shrubs: it fills the bush deserts, which other shrubs hardly enter (<see cref="MountainEcology.DesertShrubFactor"/>).
            /// Our own tree mod's rules say it, in the new worlds that it plants bushes in; so no older world changes.</summary>
            public bool Bush { get; set; }
            public bool Cultivated { get; set; }
            /// <summary>"coastal" (marine, intertidal), "riparian" (near rivers and lakes), "shore" (near the sea), "fresh",
            /// "flood" (in a dry land river's natural flood).</summary>
            public string Water
            {
                get => water;
                set
                {
                    water = value;
                    WaterKind = value switch { null => WaterHabitat.None, "fresh" => WaterHabitat.Fresh, "coastal" => WaterHabitat.Coastal,
                        "riparian" => WaterHabitat.Riparian, "shore" => WaterHabitat.Shore, "flood" => WaterHabitat.Flood, _ => WaterHabitat.Unknown };
                }
            }
            string water;
            /// <summary><see cref="Water"/> as read once (the habitat check runs per species and tree attempt).</summary>
            internal WaterHabitat WaterKind;
            /// <summary>Earth climate envelope (real yearly mean °C at the surface, VS rainfall 0..255). Replaces the
            /// provider's vanilla-scale temperature, rainfall, fertility and altitude limits when present.</summary>
            public float? MinTemperature { get; set; }
            public float? MaxTemperature { get; set; }
            public float? MinRain { get; set; }
            public float? MaxRain { get; set; }
            /// <summary>Limits on the real coldest/warmest monthly mean (°C), e.g. an oak's northern limit.</summary>
            public float? MinColdMonth { get; set; }
            public float? MaxColdMonth { get; set; }
            public float? MinWarmMonth { get; set; }
            public float? MaxWarmMonth { get; set; }
            /// <summary>A higher <see cref="MaxWarmMonth"/> in one part of the world, where one species of a generic rule bears
            /// hotter summers than all the others (Japan's momi fir); null for none.</summary>
            public WarmerLimit Warmer { get; set; }
            public double? MinElevation { get; set; }
            public double? MaxElevation { get; set; }
            public double[][] Envelopes { get; set; }
            /// <summary>Earth forest-type group of a vanilla temperate/arid species ("fir", "pine", "oak" ...).</summary>
            public string Group { get; set; }
            /// <summary>Earth forest-type weighting for another provider's species (factor only; its envelope still applies).</summary>
            public string ForestType { get; set; }
            /// <summary>Multiplies the provider's selection weight (documented calibration).</summary>
            public float WeightScale { get; set; } = 1;
            /// <summary>The selection weight of a generator the game registers with weight 0, switched off in its own
            /// generation (the note says why it grows on Earth); null: it stays off.</summary>
            public float? WeightWhenOff { get; set; }
            /// <summary>Where the climate envelope comes from ("native-range" or "manual").</summary>
            public string Climate { get; set; }
            /// <summary>Skip vanilla's relative-height band (for lowland species whose band lies below sea level).</summary>
            public bool IgnoreHeight { get; set; }
            /// <summary>Finer natural range inside the file's <see cref="RuleFile.RangeGrid"/> (base64 of the deflated bit raster,
            /// north-west first, rows of <see cref="RangeGridInfo.Cols"/> bits): inside the grid the tree grows only where a bit
            /// is set; outside it the botanical regions alone decide. From chorological maps (e.g. Caudullo et al. 2017 for
            /// Europe), where a botanical country is too coarse (beech in the Baltic States only in Kaliningrad).</summary>
            public string RangeMask { get; set; }
            /// <summary>Where <see cref="RangeMask"/> comes from (citation and species).</summary>
            public string RangeSource { get; set; }
            /// <summary>Soil indicators (EIVE 1.0): niche position and width of moisture, nutrients and soil reaction; null
            /// outside Europe's flora (such a species fits every soil). See <see cref="SoilNiche"/>.</summary>
            public Indicators Eive { get; set; }

            /// <summary>Its natural regions and climate (decision 0124); null: <see cref="Regions"/> alone.</summary>
            internal SpeciesRange Living;
            internal float[] Niche;
            internal byte[] RangeBits;
            internal RangeGridInfo Grid;
            internal RegionSet RegionMask;
            /// <summary><see cref="Envelopes"/> as read (null for none).</summary>
            internal GeoBox[] Boxes;
            internal int Population = -1;
            internal int GroupIndex = -1, ForestTypeIndex = -1;
            /// <summary>This tree of the floods in the shape of the tree that a mod brings for its species, and as one species with it.</summary>
            internal Rule InTheShapeOf(Rule own)
            {
                var flood = (Rule)MemberwiseClone();
                (flood.Provider, flood.Generators, flood.Population, flood.WeightScale) = (own.Provider, own.Generators, own.Population, own.WeightScale);
                return flood;
            }
            public bool HasEarthClimate => MinTemperature != null && MaxTemperature != null;

            /// <summary>Whether the warmest month at a place is hotter than the rule allows there.</summary>
            public bool TooWarm(double warmMonth, double lat, double lon)
                => warmMonth > MaxWarmMonth && !(Warmer != null && warmMonth <= Warmer.MaxWarmMonth && GeoBox.Any(Warmer.Boxes, lat, lon));
        }

        /// <summary>See <see cref="Rule.Warmer"/>.</summary>
        public sealed class WarmerLimit
        {
            public float MaxWarmMonth { get; set; }
            public double[][] Envelopes { get; set; }
            internal GeoBox[] Boxes;
        }

        internal enum WaterHabitat { None, Fresh, Coastal, Riparian, Shore, Flood, Unknown }

        /// <summary>EIVE niche position and width, each [position, width] on the 0..10 scale.</summary>
        public sealed class Indicators
        {
            public double[] M { get; set; }
            public double[] N { get; set; }
            public double[] R { get; set; }
        }

        public sealed class AnalogueMember
        {
            public string Provider { get; set; }
            public string[] Generators { get; set; }
            /// <summary>Relative weight of this stand-in within its analogue rule (replaces the provider weight).</summary>
            public float Weight { get; set; }
        }

        /// <summary>
        /// Regional analogue: designated stand-in trees for a biome where no native species of the installed content
        /// qualifies (or too few do). Restricted to listed botanical regions and to an Earth climate envelope. Trees only.
        /// </summary>
        public sealed class AnalogueRule
        {
            public string Name { get; set; }
            public string Note { get; set; }
            public string[] Regions { get; set; }
            public float MinTemperature { get; set; } = -60;
            public float MaxTemperature { get; set; } = 60;
            public float MinRain { get; set; }
            public float MaxRain { get; set; } = 255;
            /// <summary>Optional limits on the real coldest-month mean (°C).</summary>
            public float? MinColdMonth { get; set; }
            public float? MaxColdMonth { get; set; }
            /// <summary>Optional summer-drought limits (0..1, 1 = Mediterranean).</summary>
            public float? MinDrySummer { get; set; }
            public float? MaxDrySummer { get; set; }
            /// <summary>Optional latitude band (absolute degrees), e.g. 25 for the tropics.</summary>
            public float? MinAbsLatitude { get; set; }
            public float? MaxAbsLatitude { get; set; }
            /// <summary>Scale vanilla forest-type species by Earth's forest types (boreal, broadleaf ...) within this rule.</summary>
            public bool ForestTypes { get; set; }
            public AnalogueMember[] Members { get; set; }
            internal RegionSet RegionMask;
        }

        public sealed class RuleFile
        {
            public int Version { get; set; }
            public Rule[] Entries { get; set; }
            public AnalogueRule[] Analogues { get; set; }
            /// <summary>(EA-0188) The trees of dry lands' river floods that a generator stands for there and nowhere else
            /// (<see cref="Rule.Kind"/>, <see cref="TreeSite.Flooded"/>). They use the maps of our own tree mod's trees, so they are no
            /// species of the catalogue: <see cref="RegionalTreeCatalog.Rules"/> leaves them out.</summary>
            public Rule[] FloodTrees { get; set; }
            /// <summary>The grid of the entries' <see cref="Rule.RangeMask"/>s; null when no entry has one.</summary>
            public RangeGridInfo RangeGrid { get; set; }
        }

        /// <summary>A regular latitude-longitude grid over the area a chorological atlas covers (cell centres at
        /// West + (col + 0.5) Step, North - (row + 0.5) Step).</summary>
        public sealed class RangeGridInfo
        {
            public double West { get; set; }
            public double North { get; set; }
            public double Step { get; set; }
            public int Cols { get; set; }
            public int Rows { get; set; }
            public string Source { get; set; }
            public bool Contains(double lat, double lon) => lon >= West && lon < West + Cols * Step && lat <= North && lat > North - Rows * Step;
        }

        /// <summary>The grid all range masks use; null without any.</summary>
        public RangeGridInfo RangeGrid { get; private set; }

        /// <summary>Inside the range grid: whether the rule's range mask holds this point. Outside the grid, or without a mask: true.</summary>
        internal static bool InRange(Rule r, RangeGridInfo g, double lat, double lon)
        {
            if (r.RangeBits == null || g == null || !g.Contains(lat, lon)) return true;
            int col = Math.Min(g.Cols - 1, (int)((lon - g.West) / g.Step)), row = Math.Min(g.Rows - 1, (int)((g.North - lat) / g.Step));
            long n = (long)row * g.Cols + col;
            return (r.RangeBits[n >> 3] & (1 << (int)(n & 7))) != 0;
        }

        static byte[] Inflate(string base64)
        {
            using var input = new System.IO.MemoryStream(Convert.FromBase64String(base64));
            using var z = new System.IO.Compression.ZLibStream(input, System.IO.Compression.CompressionMode.Decompress);
            using var output = new System.IO.MemoryStream();
            z.CopyTo(output);
            return output.ToArray();
        }

        /// <summary>A site for <see cref="Allows(Rule, Site)"/>, by region code (tests; world generation uses <see cref="TreeSite"/>).</summary>
        internal readonly struct Site
        {
            public readonly double Lat, Lon, Elevation;
            public readonly string Region;
            public readonly bool Underwater, Marine, SalineLake, OutsideEarth, Wet, Shore;
            public readonly int Depth;
            public Site(double lat, double lon, double elevation, string region, bool underwater = false,
                bool marine = false, bool salineLake = false, int depth = 0, bool outsideEarth = false, bool wet = false, bool shore = false)
            { Lat = lat; Lon = lon; Elevation = elevation; Region = region; Underwater = underwater;
              Marine = marine; SalineLake = salineLake; Depth = depth; OutsideEarth = outsideEarth; Wet = wet; Shore = shore; }
        }

        public BotanicalRegions Geography { get; }
        /// <summary>The species' ranges the rules live by; null: lists of regions alone.</summary>
        public SpeciesRanges Living { get; }
        public IReadOnlyList<Rule> Rules { get; }
        /// <summary>
        /// EIVE's own range, where soil sorts the trees (<see cref="SoilNiche"/>): the WGSRPD level-3 regions of Europe
        /// (level 1, region 1). EIVE describes where a species grows in Europe. For a tree brought there from another
        /// continent (bald cypress, American sycamore) that is the ground it was planted on, not its home niche, and outside
        /// Europe a generic rule stands for other species (the vanilla fir in Iowa is the balsam fir, not the silver fir).
        /// The codes are data/tree-eive-regions-1.tsv's, in file order.
        /// </summary>
        public static readonly string[] EiveRegions = ReadEiveRegions();

        static string[] ReadEiveRegions()
        {
            var table = TsvTable.Open("tree-eive-regions-1.tsv", "code");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            return table.Rows(f => seen.Add(table.Name(f[0])) ? f[0] : throw table.Error($"'{f[0]}' appears twice"));
        }
        readonly RegionSet eiveMask;
        /// <summary>Whether the species' soil indicators sort the trees in this (blended) botanical region.</summary>
        public bool SoilIndicatorsApply(int region) => eiveMask.Contains(region);
        public IReadOnlyList<AnalogueRule> Analogues { get; }
        public string[] Providers { get; }
        /// <summary>Data problems that were skipped instead of failing (invalid or conflicting rules).</summary>
        public IReadOnlyList<string> Warnings { get; }
        // the warnings about two rules for one generator, with that generator
        readonly Dictionary<string, string> clashes = new(StringComparer.Ordinal);
        /// <summary>The warnings that matter where these generators grow (EA-0458): two rules may name one that grows nowhere, for a mod that takes the game's trees out names them to have their range maps.</summary>
        internal IEnumerable<string> WarningsAmong(ICollection<string> registered) => Warnings.Where(w => !clashes.TryGetValue(w, out string generator) || registered.Contains(generator));
        public int PopulationCount { get; }
        readonly Dictionary<string, Rule> byGenerator = new(StringComparer.Ordinal);
        readonly Dictionary<string, Rule[]> kindsByGenerator;
        readonly Rule[] floodTrees;
        readonly bool desertsByRange;
        readonly Dictionary<string, (AnalogueRule Rule, AnalogueMember Member)[]> analoguesByGenerator = new(StringComparer.Ordinal);
        static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
        static readonly string[] WaterModes = { null, "fresh", "coastal", "riparian", "shore", "flood" };

        /// <summary>What a tree's key in the range file begins with; its rule's first generator follows, and then its <see cref="Rule.Kind"/>.</summary>
        public const string RangeKey = "tree/";
        /// <summary>A rule's name in the range file.</summary>
        public static string KeyOf(Rule r) => KeyOf(r.Generators[0], r.Kind);
        internal static string KeyOf(string generator, string kind) => RangeKey + generator + (kind == null ? "" : "/" + kind);

        /// <summary>(EA-0467) The game's fruit trees among the wild trees; null in worlds made before and without plants of 1318.</summary>
        public WildFruitTrees WildFruits { get; set; }

        /// <param name="living">The species' ranges the rules live by; null: their lists of regions.</param>
        /// <param name="modsInFloods">(Flood green rules 3, EA-0461) A mod's own tree of a flood tree's species stands in the floods by the
        /// flood tree's rule too, so neither its summers nor the list of hot deserts keep it from the river.</param>
        /// <param name="desertsByRange">(Desert tree rules 1, EA-0457) See <see cref="StandsInDesert"/>.</param>
        public RegionalTreeCatalog(string rulesJson, string regionsJson, IEnumerable<string> installedProviders, SpeciesRanges living = null, bool modsInFloods = false, bool desertsByRange = false)
        {
            this.desertsByRange = desertsByRange;
            var file = JsonSerializer.Deserialize<RuleFile>(rulesJson, JsonOptions);
            if (file?.Version != RulesVersion || file.Entries == null) throw new ArgumentException("Unsupported regional tree rules version " + file?.Version);
            Geography = BotanicalRegions.Shared(regionsJson);
            Living = living;
            var warnings = new List<string>();
            var grid = file.RangeGrid;
            if (grid != null && !(grid.Step > 0 && grid.Cols > 0 && grid.Rows > 0)) { warnings.Add("Invalid range grid ignored"); grid = null; }
            RangeGrid = grid;
            var installed = new HashSet<string>(installedProviders ?? Array.Empty<string>(), StringComparer.Ordinal) { "vanilla" };
            void Clash(string generator, string text) { warnings.Add(text); clashes.TryAdd(text, generator); }
            List<Rule> rules = new(), kinds = new();
            var populations = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var r in file.Entries.Concat(file.FloodTrees ?? Array.Empty<Rule>()))
            {
                if (r == null || !installed.Contains(r.Provider ?? "")) continue;
                if (r.Generators == null || r.Generators.Length == 0 || r.Regions == null || r.Taxa == null || r.TaxonIds == null)
                { warnings.Add("Skipped incomplete regional tree rule for " + r.Provider); continue; }
                if (!GeoBox.TryFrom(r.Envelopes, out var boxes))
                { warnings.Add("Skipped regional tree rule with an invalid geographic envelope: " + string.Join(" ", r.Generators)); continue; }
                r.Boxes = boxes;
                if (r.Warmer != null && (!GeoBox.TryFrom(r.Warmer.Envelopes, out r.Warmer.Boxes) || r.Warmer.Boxes == null))
                { warnings.Add("Ignored a warmer limit without its part of the world: " + string.Join(" ", r.Generators)); r.Warmer = null; }
                if (Array.IndexOf(WaterModes, r.Water) < 0)
                { warnings.Add("Skipped regional tree rule with an unknown water habitat: " + string.Join(" ", r.Generators)); continue; }
                var unknown = r.Regions.Where(c => !Geography.ContainsCode(c)).ToArray();
                if (unknown.Length > 0) warnings.Add("Unknown botanical regions ignored for " + string.Join(" ", r.Generators) + ": " + string.Join(" ", unknown));
                if (r.HasEarthClimate && !(r.MaxTemperature > r.MinTemperature)) { warnings.Add("Invalid temperature envelope ignored for " + r.Generators[0]); r.MinTemperature = r.MaxTemperature = null; }
                if (r.MinRain != null && r.MaxRain != null && !(r.MaxRain > r.MinRain)) { warnings.Add("Invalid rainfall envelope ignored for " + r.Generators[0]); r.MinRain = r.MaxRain = null; }
                if (!(r.WeightScale > 0) || !float.IsFinite(r.WeightScale)) { warnings.Add("Invalid weight scale ignored for " + r.Generators[0]); r.WeightScale = 1; }
                if (r.WeightWhenOff is float off && (!(off > 0) || !float.IsFinite(off))) { warnings.Add("Invalid weight for a switched-off generator ignored for " + r.Generators[0]); r.WeightWhenOff = null; }
                if (r.RangeMask != null)
                {
                    r.Grid = grid;
                    try { r.RangeBits = grid == null ? null : Inflate(r.RangeMask); }
                    catch (Exception e) when (e is FormatException || e is System.IO.InvalidDataException) { r.RangeBits = null; }
                    if (r.RangeBits == null || r.RangeBits.Length * 8L < (long)grid.Cols * grid.Rows)
                    { warnings.Add("Unreadable range mask ignored for " + r.Generators[0]); r.RangeBits = null; }
                }
                if (r.Eive != null && (r.Niche = SoilNiche.Niche(r.Eive)) == null) warnings.Add("Incomplete soil indicators ignored for " + r.Generators[0]);
                r.RegionMask = Geography.Set(r.Regions);   // (unknown codes warned about above)
                r.Living = living?.Find(r.Range ?? KeyOf(r));
                // (EA-0459) such a tree would never grow, without a word
                if (living != null && r.Living == null && r.Regions.Length == 0) warnings.Add("Regional tree rule without a range map (" + (r.Range ?? KeyOf(r)) + ") and without regions, so its tree never grows: " + string.Join(" ", r.Generators));
                r.GroupIndex = RegionalTreePicker.GroupIndex(r.Group);
                r.ForestTypeIndex = RegionalTreePicker.GroupIndex(r.ForestType);
                string key = PopulationKey(r);
                if (!populations.TryGetValue(key, out int pop)) populations[key] = pop = populations.Count;
                r.Population = pop;
                if (r.Kind != null) { kinds.Add(r); continue; }
                bool any = false;
                foreach (string g in r.Generators)
                {
                    if (g == null) continue;
                    if (byGenerator.TryGetValue(g, out var held))
                    {
                        // a mod's treegen file of a vanilla generator's name replaces vanilla's asset, so the mod's rule holds it;
                        // silently only where the vanilla rule expects that mod (replacedBy)
                        var (van, mod) = held.Provider == "vanilla" ? (held, r) : (r, held);
                        if (van.Provider == "vanilla" && mod.Provider != "vanilla")
                        {
                            if (mod == r) { byGenerator[g] = r; any = true; }
                            if (van.ReplacedBy == null || Array.IndexOf(van.ReplacedBy, mod.Provider) < 0)
                                Clash(g, "Regional tree generator " + g + " of a vanilla rule is held by " + mod.Provider + "'s rule, which the vanilla rule does not expect (replacedBy)");
                        }
                        else Clash(g, "Conflicting regional tree generator kept its first rule: " + g);
                        continue;
                    }
                    byGenerator[g] = r;
                    any = true;
                }
                if (any) rules.Add(r);
            }
            rules.RemoveAll(r => !r.Generators.Any(g => g != null && byGenerator.TryGetValue(g, out var held) && held == r));
            // a real tree takes over from its stand-in everywhere at once; one that only people plant doesn't
            var real = rules.Where(r => !r.Cultivated).SelectMany(r => r.Taxa).ToHashSet(StringComparer.Ordinal);
            var inFloods = kinds.Where(k => modsInFloods && k.WaterKind == WaterHabitat.Flood)
                .SelectMany(k => rules.Where(r => !r.Cultivated && r.Taxa.Any(k.Taxa.Contains)).Select(k.InTheShapeOf)).ToArray();
            kinds.RemoveAll(r => r.Taxa.Any(real.Contains));
            kinds.AddRange(inFloods);
            kindsByGenerator = kinds.SelectMany(r => r.Generators.Select(g => (Generator: g, Rule: r))).ToLookup(k => k.Generator, k => k.Rule).ToDictionary(k => k.Key, k => k.ToArray(), StringComparer.Ordinal);
            floodTrees = kinds.Where(r => r.WaterKind == WaterHabitat.Flood).ToArray();
            rules.AddRange(kinds.Except(floodTrees));
            PopulationCount = populations.Count;
            StandIns = StandIns.Of(rules);
            var analogues = new List<AnalogueRule>();
            var byGen = new Dictionary<string, List<(AnalogueRule, AnalogueMember)>>(StringComparer.Ordinal);
            foreach (var a in file.Analogues ?? Array.Empty<AnalogueRule>())
            {
                if (a?.Regions == null || a.Members == null || !(a.MaxTemperature > a.MinTemperature) || !(a.MaxRain >= a.MinRain))
                { warnings.Add("Skipped invalid analogue rule " + a?.Name); continue; }
                a.RegionMask = Geography.Set(a.Regions);
                bool any = false;
                foreach (var m in a.Members)
                {
                    if (m?.Generators == null || !(m.Weight > 0) || !installed.Contains(m.Provider ?? "")) continue;
                    foreach (string g in m.Generators)
                    {
                        if (g == null) continue;
                        if (!byGen.TryGetValue(g, out var list)) byGen[g] = list = new List<(AnalogueRule, AnalogueMember)>();
                        list.Add((a, m));
                        any = true;
                    }
                }
                if (any) analogues.Add(a);
            }
            foreach (var kv in byGen) analoguesByGenerator[kv.Key] = kv.Value.ToArray();
            Rules = rules;
            Analogues = analogues;
            Warnings = warnings;
            eiveMask = Geography.Set(EiveRegions);
            Providers = rules.Select(r => r.Provider).Distinct().OrderBy(s => s, StringComparer.Ordinal).ToArray();
        }

        /// <summary>Never throws: returns null and the reason when the data cannot be used (the caller falls back to the
        /// pre-0.9 climate pick).</summary>
        public static RegionalTreeCatalog TryLoad(string rulesJson, string regionsJson, IEnumerable<string> installedProviders, out string error, SpeciesRanges living = null, bool modsInFloods = false, bool desertsByRange = false)
        {
            try
            {
                error = null;
                return new RegionalTreeCatalog(rulesJson, regionsJson, installedProviders, living, modsInFloods, desertsByRange);
            }
            catch (Exception e)
            {
                error = e.Message;
                return null;
            }
        }

        public Rule Find(string generator) => generator != null && byGenerator.TryGetValue(generator, out var r) ? r : null;
        /// <summary>The other trees a generator stands for here (<see cref="Rule.Kind"/>).</summary>
        internal Rule[] KindsOf(string generator) => generator != null && kindsByGenerator.TryGetValue(generator, out var r) ? r : Array.Empty<Rule>();
        /// <summary>Whether a tree of the rivers' floods stands in this generator's shape. The game may list the generator as a shrub
        /// (its willow, in 1.23): the tree picker then borrows it (EA-0188).</summary>
        internal bool FloodTreeOf(string generator) => KindsOf(generator).Any(r => r.WaterKind == WaterHabitat.Flood && r.Provider == "vanilla");
        public bool NativeAt(string generator,in TreeSite site)
        {
            var rule=Find(generator);int region=Geography.FindLand(site.Lat,site.Lon);
            return rule!=null && !rule.Cultivated && Native(rule,site,region)>0 && Habitat(rule,site,!ByRange(rule,site));
        }

        /// <summary>0..1: how well the part of the world and the climate at the site suit a species: by its range, or 1 in the
        /// botanical regions of its list.</summary>
        internal static double Native(Rule r, in TreeSite s, int region) => Native(r, s, region, r.Living, out _);

        /// <param name="living">The rule's range, or its <see cref="SpeciesRange.Passing"/>.</param>
        /// <param name="limit">What keeps it away or makes it rare.</param>
        static double Native(Rule r, in TreeSite s, int region, SpeciesRange living, out RangeLimit limit)
        {
            bool listed = region >= 0 && r.RegionMask[region];
            // the flood's trees go by their part of the world and their rule's years alone: with their roots in the river's water they
            // stand hotter and drier summers than the finds between two rivers tell (Baghdad's July is 3 °C over the poplar's limit)
            if (r.WaterKind == WaterHabitat.Flood && living != null && s.Place is { Known: true } flooded)
            {
                double part = living.Part(flooded);
                limit = part < 1 ? RangeLimit.Elsewhere : RangeLimit.None;
                return part;
            }
            if (living != null && s.Place is { } place) return living.Suits(place, ZoneDrivers.LapseRate * s.Elevation, s.Watered, listed, out limit);
            limit = listed ? RangeLimit.None : RangeLimit.Elsewhere;
            return listed ? 1 : 0;
        }

        /// <summary>Whether a mod's tree stands this place's climate without a river's water, by the map of its own species: then it is a tree
        /// of hot deserts there, whatever the list of their taxa says. The game's trees stand in for others: its Scots pine would be
        /// the Mojave's pinyon.</summary>
        internal bool StandsInDesert(Rule r, in TreeSite s)
            => desertsByRange && r?.Living != null && r.Provider != "vanilla" && s.Place is { Known: true } place && r.Living.Climate(place, ZoneDrivers.LapseRate * s.Elevation, 0) >= .5;

        /// <summary>Whether the species' range file answers here; its old raster and boxes, which that was made from, then don't
        /// (their edge is a line of squares).</summary>
        internal static bool ByRange(Rule r, in TreeSite s) => r.Living != null && s.Place is { Known: true };

        /// <summary>For /earth trees: the (blended) botanical region at a position, native candidates and analogue rules.</summary>
        /// <param name="place">What the species' ranges read there, and the ground's height (m); null without them.</param>
        public string Describe(double lat, double lon, LivingPlace? place = null, double elevation = 0, double watered = 0, double flooded = 0)
        {
            int region = Geography.FindBlended(lat, lon);
            var site = new TreeSite { Lat = lat, Lon = lon, Elevation = elevation, Place = place, Watered = watered, Flooded = flooded };
            string Share(double part) => part >= 1 ? "" : $" {100 * part:F0}%";
            string code = Geography.Code(region), exact = Geography.Code(Geography.FindLand(lat, lon));
            var natives = Rules.Concat(site.InFlood ? floodTrees : Array.Empty<Rule>()).Where(r => !r.Cultivated).Select(r => (r.Taxa, Part: Native(r, site, region))).Where(r => r.Part > 0)
                .SelectMany(r => r.Taxa.Select(t => (Taxon: t, r.Part))).GroupBy(t => t.Taxon, t => t.Part).OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => t.Key + Share(t.Max()));
            var analogues = Analogues.Where(a => region >= 0 && a.RegionMask[region]).Select(a => a.Name);
            return "Botanical region: " + Geography.Name(code) + " (" + code + ")" +
                (exact != code ? "; blended border zone, exact position in " + Geography.Name(exact) + " (" + exact + ")" : "") +
                (place != null ? ". Trees that live here, with their share at the edge of their range (water and soil still apply): " : ". Native candidates before local climate, elevation and water checks: ")
                + string.Join(", ", natives) +
                ". Regional analogue rules (trees, where natives are missing or too few): " + string.Join("; ", analogues) +
                ". Providers: " + string.Join(", ", Providers);
        }
        internal (AnalogueRule Rule, AnalogueMember Member)[] FindAnalogues(string generator)
            => generator != null && analoguesByGenerator.TryGetValue(generator, out var a) ? a : null;

        /// <summary>Native range and habitat (without local climate). Cold/warm-month limits are not checked here. For tests: world
        /// generation goes through <see cref="RegionalTreePicker"/> and <see cref="NativeAt"/>.</summary>
        internal static bool Allows(Rule r, Site site)
        {
            // Unrelated providers retain their own rules. All rules here are natural generation only.
            if (r == null) return true;
            if (site.OutsideEarth || r.Cultivated || site.Region == null || !r.Regions.Contains(site.Region)) return false;
            var s = new TreeSite { Lat = site.Lat, Lon = site.Lon, Elevation = site.Elevation, Underwater = site.Underwater, Marine = site.Marine,
                SalineLake = site.SalineLake, Depth = site.Depth, Wet = site.Wet, Shore = site.Shore, ColdMonth = float.NaN, WarmMonth = float.NaN };
            return Habitat(r, s, true);
        }

        /// <summary>The first of the rule's own limits on height, months and, with <paramref name="geographicBoxes"/>, the part of
        /// the world that a site doesn't keep.</summary>
        static RangeLimit Broken(Rule r, in TreeSite s, bool geographicBoxes)
            => s.Elevation < r.MinElevation ? RangeLimit.TooLow : s.Elevation > r.MaxElevation ? RangeLimit.TooHigh
                : s.ColdMonth < r.MinColdMonth ? RangeLimit.WinterTooCold : s.ColdMonth > r.MaxColdMonth ? RangeLimit.WinterTooWarm
                : s.WarmMonth < r.MinWarmMonth ? RangeLimit.SummerTooCool : r.TooWarm(s.WarmMonth, s.Lat, s.Lon) ? RangeLimit.SummerTooHot
                // a finer natural range inside the chorological grid (beech in the Baltic States only at Kaliningrad's border)
                : geographicBoxes && (!InRange(r, r.Grid, s.Lat, s.Lon) || r.Boxes != null && !GeoBox.Any(r.Boxes, s.Lat, s.Lon)) ? RangeLimit.Elsewhere : RangeLimit.None;

        /// <summary>The first of the rule's yearly limits a site doesn't keep. The pick reads them per tree variant, whose own lie
        /// inside these (<see cref="RegionalTreePicker"/>'s EvalEarth and EvalGroup; a tree with a forest-type group has no rain limits).</summary>
        static RangeLimit YearlyBroken(Rule r, in TreeSite s)
            => !r.HasEarthClimate ? RangeLimit.None : s.Temp < r.MinTemperature ? RangeLimit.YearTooCold : s.Temp > r.MaxTemperature ? RangeLimit.YearTooHot
                : r.GroupIndex >= 0 ? RangeLimit.None : s.Rain < r.MinRain ? RangeLimit.TooDry : s.Rain > r.MaxRain ? RangeLimit.TooWet : RangeLimit.None;

        /// <summary>0..1: how well the country and the climate of a site suit a tree that lives by its range, whatever water and
        /// soil there are: <see cref="Native(Rule, in TreeSite, int)"/> within the rule's own limits.</summary>
        /// <param name="living">The rule's range, or its <see cref="SpeciesRange.Passing"/>.</param>
        internal static double Country(Rule r, in TreeSite s, SpeciesRange living, out RangeLimit limit)
        {
            limit = Broken(r, s, !ByRange(r, s));
            if (limit == RangeLimit.None) limit = YearlyBroken(r, s);
            return limit != RangeLimit.None ? 0 : Native(r, s, s.Region, living, out limit);
        }

        internal static bool Habitat(Rule r, in TreeSite s, bool geographicBoxes)
        {
            if (Broken(r, s, geographicBoxes) != RangeLimit.None) return false;
            if (r.WaterKind == WaterHabitat.Coastal)
            {
                // Marine/intertidal habitat: never saline inland lakes or deep ocean.
                return !(s.SalineLake || !s.Marine || (s.Underwater && s.Depth > 2));
            }
            if (s.Underwater) return !(s.Marine || s.SalineLake);
            // floodplain and lake-shore trees (black alder, poplars) only near fresh water; beach trees only near the sea
            if (r.WaterKind == WaterHabitat.Riparian && !s.Wet) return false;
            if (r.WaterKind == WaterHabitat.Shore && !s.Shore) return false;
            if (r.WaterKind == WaterHabitat.Flood && !s.InFlood) return false;
            return true;
        }

        /// <summary>The game's trees that make room for the mods' real ones.</summary>
        internal StandIns StandIns { get; }

        // One biological species (taxon set), without removing providers or increasing tree attempts.
        // Multi-species proxies remain distinct: their geographic meaning is intentionally broader.
        static string PopulationKey(Rule r) => r.Kind ?? string.Join("|", r.TaxonIds);
    }

    /// <summary>Game-independent copy of a registered TreeVariant (vanilla's mid/range derivation).</summary>
    public sealed class TreeVariantInfo
    {
        public const int HabitatLand = 0, HabitatLandWater = 1, HabitatWater = 2;
        public string Generator;
        public float Weight;
        public int Habitat;
        public int TempMid, RainMid, FertMid, ForestMid;
        public float TempRange, RainRange, FertRange, ForestRange, HeightMid, HeightRange;

        internal TreeVariantInfo WithWeight(float weight)
        {
            var v = (TreeVariantInfo)MemberwiseClone();
            v.Weight = weight;
            return v;
        }

        /// <summary>A registration from vanilla-style limits (tests; the game adapter copies the registered TreeVariant).</summary>
        internal static TreeVariantInfo FromLimits(string generator, float weight, int habitat, int minTemp = -40, int maxTemp = 40,
            int minRain = 0, int maxRain = 255, int minFert = 0, int maxFert = 255, int minForest = 0, int maxForest = 255,
            float minHeight = 0, float maxHeight = 1)
        {
            static float R(int min, int max) { float r = (max - min) / 2; return r == 0 ? 1 : r; }
            float h = (maxHeight - minHeight) / 2f;
            return new TreeVariantInfo
            {
                Generator = generator, Weight = weight, Habitat = habitat,
                TempMid = (minTemp + maxTemp) / 2, TempRange = R(minTemp, maxTemp),
                RainMid = (minRain + maxRain) / 2, RainRange = R(minRain, maxRain),
                FertMid = (minFert + maxFert) / 2, FertRange = R(minFert, maxFert),
                ForestMid = (minForest + maxForest) / 2, ForestRange = R(minForest, maxForest),
                HeightMid = (minHeight + maxHeight) / 2f, HeightRange = h == 0 ? 1 : h,
            };
        }
    }

    /// <summary>Vanilla-compatible random source; implemented as a struct by callers so the pick never allocates.</summary>
    public interface ITreeRandom { double NextDouble(); }

    /// <summary>One tree/shrub attempt. Temperature, rainfall, fertility, forest and relative height are vanilla's
    /// per-attempt values (in Earth worlds the temperature is the real yearly mean in °C).</summary>
    public struct TreeSite
    {
        public int Temp, Rain, Fert, Forest;
        /// <summary>Unboosted climate rainfall; a river green belt does not turn Sahara into Mediterranean forest.</summary>
        public float? AmbientRain;
        public float HeightRel;
        public double Lat, Lon, Elevation;
        /// <summary>Botanical region index (<see cref="BotanicalRegions.Code"/>), -1 for none.</summary>
        public int Region;
        /// <summary>What the species' ranges read here (decision 0124); null: the botanical region's lists.</summary>
        public LivingPlace? Place;
        /// <summary>0..1: how far a river or a lake waters the ground here, whatever the sky brings.</summary>
        public double Watered;
        /// <summary>0..1: how much of that is a river's natural flood (<see cref="TerrainModel.FloodWater"/>).</summary>
        public double Flooded;
        public readonly bool InFlood => Flooded >= 0.5;
        public bool Underwater, Marine, SalineLake, OutsideEarth;
        /// <summary>In a river channel: never a tree or shrub (they would block boats), whatever its habitat.</summary>
        public bool RiverChannel;
        public int Depth;
        /// <summary>Near a river or lake (floodplain/shore trees); near the sea (beach trees).</summary>
        public bool Wet, Shore;
        /// <summary>Real coldest/warmest monthly mean (°C) at the surface; NaN = unknown (not checked).</summary>
        public float ColdMonth, WarmMonth;
        /// <summary>0..1 summer drought (1 = Mediterranean).</summary>
        public float DrySummer;
        /// <summary>Earth forest-type weights per group (<see cref="RegionalTreePicker.ForestTypeFactors"/>); null = 1.</summary>
        public float[] Factors;
        /// <summary>The soil here (<see cref="SoilNiche.Fill"/>); false: unknown, every soil fits.</summary>
        public bool HasSoil;
        /// <summary>EIVE moisture of the drained ground; shares (0..1) of waterlogged, nutrient-poor and grassland soils;
        /// topsoil pH (NaN: unknown).</summary>
        public float SoilMoisture, WetShare, PoorShare, GrassShare, SoilPh;
        /// <summary>Site rules 1 (EA-0054): the column's own site (<see cref="SiteNiche.Column"/>) instead of the grid's shares:
        /// EIVE moisture and nutrients of this one place; <see cref="SoilPh"/> is then the ground column's.</summary>
        public bool ColumnSite;
        public float SiteMoisture, SiteNutrients;
    }

    /// <summary>
    /// The tree/shrub species pick for Earth worlds, independent of game types. Built once per registered variant list
    /// (and catalogue); immutable and shared between threads; per-call scratch is thread-local.
    /// Regional mode, trees: (1) native species of the botanical region — where they are few (low effective diversity),
    /// the biome's regional analogues join them at a reduced share; (2) if no native qualifies, the analogues alone;
    /// (3) if still none, the pre-0.9 Earth climate pick among vanilla trees (never species the forest type rules out).
    /// Regional mode, shrubs: native species only (no shrub is better than a foreign one).
    /// Without a catalogue it is exactly the pre-0.9 climate pick over all registrations.
    /// </summary>
    public sealed class RegionalTreePicker
    {
        public const int GroupOther = 0, GroupFir = 1, GroupPine = 2, GroupLarch = 3, GroupBirch = 4, GroupOak = 5, GroupMaple = 6, GroupWalnut = 7, GroupArid = 8, Groups = 9;
        static readonly string[] GroupNames = { "other", "fir", "pine", "larch", "birch", "oak", "maple", "walnut", "arid" };
        public static int GroupIndex(string name) => name == null ? -1 : Array.IndexOf(GroupNames, name.ToLowerInvariant());
        public static string GroupName(int group) => GroupNames[group];
        /// <summary>Analogues fill at most this share of a monoculture native pool, less as native diversity rises.</summary>
        public const float MaxAnalogueBlend = 0.5f;
        /// <summary>Effective number of native species (inverse Simpson) from which analogues no longer blend in.</summary>
        public const float FullDiversity = 2.5f;

        public const int TreeFloorSalt = 7301, ShoreZoneSalt = 7307, OpenLandSalt = 7311, DesertShrubSalt = 7321;
        public const int ChunkSize = 32, ChunkCentre = 16, AcaciaMinimum = 8, AcaciaMaximum = 40;
        public const double ChunkSeaThreshold = 0.2, LocalShoreOceanThreshold = 0.02, LocalWetLakeThreshold = 0.02, BeachOceanThreshold = .02;
        public const float AridTemperatureTolerance = 2.5f, AridHeightTolerance = 1.1f, AridRainTolerance = 1.5f, GroupTemperatureTolerance = 1.1f, GroupHeightTolerance = 1.1f;
        public const float GroupSuitabilityBase = 1.2f, GroupSuitabilityMinimum = 0.3f, GroupSuitabilityMaximum = 1f, AridGroupSuitabilityDistanceWeight = 0.3f, GroupSuitabilityDistanceWeight = 0.5f;

        /// <summary>Pre-0.9 forest-type groups of vanilla generators (used without a catalogue and by tier 3), from
        /// data/tree-legacy-groups-1.tsv in file order; matched exactly.</summary>
        static readonly Dictionary<string, int> legacyGroups = ReadLegacyGroups();

        static Dictionary<string, int> ReadLegacyGroups()
        {
            var table = TsvTable.Open("tree-legacy-groups-1.tsv", "generator\tgroup");
            var groups = new Dictionary<string, int>(StringComparer.Ordinal);
            table.Rows(f =>
            {
                string generator = table.Name(f[0]);
                int group = Array.IndexOf(GroupNames, f[1]);
                if (group < 0) throw table.Error($"unknown group '{f[1]}'");
                if (!groups.TryAdd(generator, group)) throw table.Error($"'{generator}' appears twice");
                return generator;
            });
            return groups;
        }
        public static int LegacyGroup(string generator) => generator != null && legacyGroups.TryGetValue(generator, out int g) ? g : -1;

        // The forest-type mixes, weights per group from data/tree-forest-mixes-1.tsv. Regional trees (rules v2): the generic
        // fir now also stands for the native spruces, so the hemiboreal and boreal mixes are pine-led with spruce and birch
        // (Latvia: pine 34%, birch 31%, spruce 18%; Finland: pine 50%, spruce 30%, birch 17%).
        static readonly string[] MixNames = { "boreal", "hemiboreal", "broadleaf", "mediterranean", "montane", "hot-dry", "hemiboreal-regional", "boreal-regional" };
        static readonly float[] Boreal = ReadForestMix("boreal");
        static readonly float[] Hemiboreal = ReadForestMix("hemiboreal");
        static readonly float[] Broadleaf = ReadForestMix("broadleaf");
        static readonly float[] Mediterranean = ReadForestMix("mediterranean");
        static readonly float[] Montane = ReadForestMix("montane");
        static readonly float[] HotDry = ReadForestMix("hot-dry");
        static readonly float[] HemiborealRegional = ReadForestMix("hemiboreal-regional");
        static readonly float[] BorealRegional = ReadForestMix("boreal-regional");

        /// <summary>The mix <paramref name="mix"/>: <see cref="Groups"/> weights in group order, each read straight as a binary32
        /// in its shortest round-trip text (never through a double).</summary>
        static float[] ReadForestMix(string mix)
        {
            var table = TsvTable.Open("tree-forest-mixes-1.tsv", "mix\t" + string.Join('\t', GroupNames));
            var seen = new HashSet<string>(StringComparer.Ordinal);
            return table.Rows(f =>
            {
                string name = table.Name(f[0]);
                if (Array.IndexOf(MixNames, name) < 0) throw table.Error($"unknown mix '{name}'");
                if (!seen.Add(name)) throw table.Error($"'{name}' appears twice");
                if (name != mix) return null;
                var weights = new float[Groups];
                for (int i = 0; i < Groups; i++) weights[i] = Weight(table, f[i + 1]);
                return weights;
            })[0];
        }

        static float Weight(TsvTable table, string token)
        {
            if (!float.TryParse(token, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out float w)
                || !float.IsFinite(w)) throw table.Error($"invalid weight '{token}'");
            if (w.ToString("R", CultureInfo.InvariantCulture) != token) throw table.Error($"non-canonical weight '{token}'");
            return w;
        }

        /// <summary>
        /// Earth forest-type weights per group from the real climate (sea-level-equivalent yearly mean, coldest and
        /// warmest month, summer drought, rainfall) and elevation: boreal, hemiboreal, temperate broadleaf,
        /// Mediterranean, montane and hot-dry mixes. Writes <see cref="Groups"/> values. <paramref name="regional"/>
        /// selects the regional-trees tables (pre-0.9 worlds keep the original ones).
        /// </summary>
        public static void ForestTypeFactors(double tMean, double tCold, double tWarm, double drySummer, double rain, double elev, float[] f,
            bool regional = true)
        {
            var hemiboreal = regional ? HemiborealRegional : Hemiboreal;
            var borealTable = regional ? BorealRegional : Boreal;
            double cold = tCold - ZoneDrivers.LapseRate * elev, warm = tWarm - ZoneDrivers.LapseRate * elev;
            double med = Geo.SmoothStep((drySummer - 0.3) / 0.4) * Geo.SmoothStep(cold / 4);
            double boreal = Geo.SmoothStep((-3 - cold) / 6) * (1 - med);
            double hemi = Geo.SmoothStep((cold + 8) / 3) * Geo.SmoothStep((-0.5 - cold) / 3) * (1 - med);
            double broad = Geo.SmoothStep((cold + 1.5) / 3) * Geo.SmoothStep((warm - 14) / 3) * (1 - med);
            // regional trees: montane conifer forest from about 450 m (Black Forest, Vosges, Alps foothills: spruce, fir, beech)
            double montane = (regional ? Geo.SmoothStep((elev - 450) / 600) : Geo.SmoothStep((elev - 700) / 600)) * Geo.SmoothStep((cold + 15) / 6);
            // hot and dry by the real rainfall (not the rivers' green belts: the Nile valley is still in a desert)
            double arid = Geo.SmoothStep((tMean - ZoneDrivers.LapseRate * elev - 17) / 5) * Geo.SmoothStep((90 - rain) / 40);
            med *= 1 - arid; broad *= 1 - arid; montane *= 1 - arid;
            double sum = med + boreal + hemi + broad + montane + arid;
            if (sum > 1)
            {
                med /= sum; boreal /= sum; hemi /= sum; broad /= sum; montane /= sum; arid /= sum;
                sum = 1;
            }
            for (int i = 0; i < Groups; i++)
            {
                f[i] = (float)(med * Mediterranean[i] + boreal * borealTable[i] + hemi * hemiboreal[i] + broad * Broadleaf[i] + montane * Montane[i]
                    + arid * HotDry[i] + (1 - sum));
            }
        }

        struct Analogue
        {
            public RegionalTreeCatalog.AnalogueRule Rule;
            public float Weight;      // member weight × this alias' share of the member's provider weight
        }

        sealed class Entry
        {
            public TreeVariantInfo V;
            /// <summary>The registration's place in the list given to the constructor.</summary>
            public int Variant;
            public RegionalTreeCatalog.Rule Rule;
            public int Group = -1, LegacyGroup = -1, ForestType = -1, Population;
            public bool Tier3;
            /// <summary>Its generator and rule, read once per picker: a tree of hot deserts (RegionalTreePicker.DesertTree); a floodplain tree; a bush.</summary>
            public bool DesertTree, Riparian, Bush;
            public float Scale = 1;
            // Earth envelope of this registration: the provider's own band within its species' registrations, mapped
            // onto the species' Earth envelope (keeps e.g. a warm-climate variant with a higher weight warm)
            public float MinT, MaxT, MinR = -1, MaxR = 999;
            public Analogue[] Analogues;
            /// <summary>A stand-in for several species covers this one too (<see cref="StandIns"/>): this tree has its stands.</summary>
            public bool Real;
        }

        /// <summary>The registrations in their order, each with its own rule, and after them the other trees they stand for. Not for shrubs: the game
        /// registers its oak as a small shrub too, and America's kinds are trees.</summary>
        readonly Entry[] entries;
        readonly RegionalTreeCatalog catalog;
        readonly bool shrubs;
        readonly int populations;
        readonly StandIns standIns = StandIns.None;
        // per botanical region: tier-1 entries (native rule includes the region, or unmapped) and tier-2 entries, in registration order
        readonly int[][] nativeByRegion, analogueByRegion;
        readonly bool[] wetByRegion, shoreByRegion;
        readonly int[] unmapped, tier3, all;
        /// <summary>How many registrations there are.</summary>
        public int Count { get; }
        public RegionalTreeCatalog Catalog => catalog;
        public bool Shrubs => shrubs;
        /// <summary>Some of the registered shrubs are bushes by a rule (<see cref="RegionalTreeCatalog.Rule.Bush"/>).</summary>
        public bool HasBushes { get; }
        /// <summary>Whether the picked registration is such a bush, with a range that answers for it.</summary>
        public bool IsBush(int variant) => shrubs && variant >= 0 && variant < Count && entries[variant].Bush;
        /// <summary>A land variant has a coastal (marine) rule, so land attempts need the shore check.</summary>
        public bool NeedsShoreOnLand { get; }
        /// <summary>Native candidates at this site depend on <see cref="TreeSite.Wet"/>.</summary>
        public bool NeedsWet(in TreeSite s) => ByRange(s) ? NativesOf(s).Wet : wetByRegion != null && s.Region >= 0 && wetByRegion[s.Region];
        /// <summary>Native candidates at this site depend on <see cref="TreeSite.Shore"/>.</summary>
        public bool NeedsShore(in TreeSite s) => ByRange(s) ? NativesOf(s).Shore : shoreByRegion != null && s.Region >= 0 && shoreByRegion[s.Region];

        /// <summary>Whether the species' ranges choose the candidates at this site, not its botanical region's lists.</summary>
        static bool ByRange(in TreeSite s) => s.Place is { Known: true } && !s.OutsideEarth;

        /// <summary>The trees whose range comes near a place, in registration order, and whether any waits for a river or a shore.</summary>
        sealed record Natives(RegionalTreePicker Of, (int, int, int, int) Pieces, int[] List, bool Wet, bool Shore);
        // a thread plants a chunk's trees and then its shrubs, both in one or two pieces of the map
        [ThreadStatic] static Natives lastTrees, lastShrubs;

        Natives NativesOf(in TreeSite s)
        {
            var place = s.Place.Value;
            ref var last = ref shrubs ? ref lastShrubs : ref lastTrees;
            if (last?.Of == this && last.Pieces == place.Pieces) return last;
            var list = all.Where(i => entries[i].Rule?.Living?.Near(place) ?? true).ToArray();   // (one without a range goes by its list)
            return last = new Natives(this, place.Pieces, list, list.Any(i => entries[i].Riparian), list.Any(i => entries[i].Rule?.WaterKind == RegionalTreeCatalog.WaterHabitat.Shore));
        }

        /// <param name="borrowed">How many variants at the list's end come from the game's other list, for the flood's trees alone
        /// (<see cref="RegionalTreeCatalog.FloodTreeOf"/>).</param>
        /// <param name="deserts">Without a catalogue: the list of what is native in hot deserts, whose bushes (<see cref="RegionalTreeCatalog.Rule.Bush"/>) stand there too (TR-0039).</param>
        public RegionalTreePicker(RegionalTreeCatalog catalog, IReadOnlyList<TreeVariantInfo> variants, bool shrubs = false, int borrowed = 0, RegionalTreeCatalog deserts = null)
        {
            this.catalog = catalog;
            this.shrubs = shrubs;
            Count = variants.Count;
            entries = Enumerable.Range(0, Count - borrowed).Select(i => (Variant: i, Rule: catalog?.Find(variants[i].Generator)))
                .Concat(Enumerable.Range(0, catalog == null || shrubs ? 0 : Count).SelectMany(i => catalog.KindsOf(variants[i].Generator).Where(r => i < Count - borrowed || r.WaterKind == RegionalTreeCatalog.WaterHabitat.Flood).Select(r => (Variant: i, Rule: r))))
                .Select(e => new Entry { Variant = e.Variant, Rule = e.Rule, V = variants[e.Variant] }).ToArray();
            var extraPops = new Dictionary<string, int>(StringComparer.Ordinal);
            int basePops = catalog?.PopulationCount ?? 0;
            foreach (var e in entries)
            {
                var v = e.V;
                if (catalog?.Find(v.Generator)?.WeightWhenOff is float weight && !(v.Weight > 0)) e.V = v = v.WithWeight(weight);
                e.LegacyGroup = LegacyGroup(v.Generator);
                bool marked = catalog == null && deserts?.Find(v.Generator)?.Bush == true;
                (e.DesertTree, e.Bush) = (marked || DesertTree(v.Generator, e.Rule), marked || e.Rule is { Bush: true, Living: not null });
                HasBushes |= shrubs && (marked || e.Rule?.Bush == true);
                e.Riparian = e.Rule?.WaterKind == RegionalTreeCatalog.WaterHabitat.Riparian;
                if (catalog == null) { e.Group = e.LegacyGroup; e.Tier3 = true; continue; }
                e.Group = e.Rule != null ? e.Rule.GroupIndex : e.LegacyGroup;
                if (e.Rule != null)
                {
                    e.Population = e.Rule.Population;
                    e.Scale = e.Rule.WeightScale;
                    if (e.Group < 0) e.ForestType = e.Rule.ForestTypeIndex;
                }
                else
                {
                    if (!extraPops.TryGetValue(v.Generator ?? "", out int p)) extraPops[v.Generator ?? ""] = p = basePops + extraPops.Count;
                    e.Population = p;
                }
                // (EA-0434) the climate fallback asks for no water: a tree of wet ground is never its pick
                e.Tier3 = e.Rule == null || (e.Rule.Provider == "vanilla" && !e.Rule.Cultivated && e.Rule.Kind == null && !e.Riparian);
                if (e.Rule != null && e.Rule.Water == "coastal" && v.Habitat != TreeVariantInfo.HabitatWater) NeedsShoreOnLand = true;
            }
            populations = basePops + extraPops.Count;
            if (catalog != null)
            {
                standIns = catalog.StandIns.Among(entries.Where(e => e.Rule != null && e.V.Weight > 0).Select(e => e.Population).ToHashSet());
                foreach (var e in entries) e.Real = e.Rule != null && standIns.Cover(e.Population);
            }
            all = Enumerable.Range(0, entries.Length).ToArray();
            tier3 = all.Where(i => entries[i].Tier3).ToArray();
            if (catalog == null) return;
            MapProviderBands();
            // analogue members (trees only): weight split between a member's aliases by their provider weights
            foreach (var e in entries)
            {
                if (shrubs || e.Rule?.Cultivated == true || e.Rule?.Kind != null) continue;
                var found = catalog.FindAnalogues(e.V.Generator);
                if (found == null) continue;
                var list = new List<Analogue>();
                foreach (var (rule, member) in found)
                {
                    float max = 0;
                    foreach (var o in entries)
                        if (Array.IndexOf(member.Generators, o.V.Generator) >= 0) max = Math.Max(max, o.V.Weight);
                    if (max <= 0 || e.V.Weight <= 0) continue;
                    list.Add(new Analogue { Rule = rule, Weight = member.Weight * e.V.Weight / max });
                }
                if (list.Count > 0) e.Analogues = list.ToArray();
            }
            int regions = catalog.Geography.Count;
            unmapped = all.Where(i => entries[i].Rule == null).ToArray();
            nativeByRegion = new int[regions][];
            analogueByRegion = new int[regions][];
            wetByRegion = new bool[regions];
            shoreByRegion = new bool[regions];
            for (int r = 0; r < regions; r++)
            {
                nativeByRegion[r] = all.Where(i => entries[i].Rule == null || entries[i].Rule.RegionMask[r]).ToArray();
                analogueByRegion[r] = all.Where(i => entries[i].Analogues?.Any(a => a.Rule.RegionMask[r]) == true).ToArray();
                wetByRegion[r] = nativeByRegion[r].Any(i => entries[i].Rule?.Water == "riparian");
                shoreByRegion[r] = nativeByRegion[r].Any(i => entries[i].Rule?.Water == "shore");
            }
        }

        /// <summary>
        /// A provider may register one species several times with different climate bands and weights (Floral Zones'
        /// black alder: weight 40 at 8..16, weight 10 at 2..16). The species' Earth envelope replaces the provider's
        /// vanilla-scale climate scale; each registration keeps its relative position inside it. A switched-off one (weight 0) has none:
        /// the game's willow must not squeeze Wildcraft Trees' willows into the middle of their climate (EA-0377).
        /// </summary>
        void MapProviderBands()
        {
            foreach (var group in entries.Where(e => e.V.Weight > 0 && e.Rule != null && e.Group < 0 && e.Rule.HasEarthClimate).GroupBy(e => e.Rule))
            {
                var r = group.Key;
                float uMinT = group.Min(e => e.V.TempMid - e.V.TempRange), uMaxT = group.Max(e => e.V.TempMid + e.V.TempRange);
                float uMinR = group.Min(e => e.V.RainMid - e.V.RainRange), uMaxR = group.Max(e => e.V.RainMid + e.V.RainRange);
                foreach (var e in group)
                {
                    (e.MinT, e.MaxT) = Map(e.V.TempMid - e.V.TempRange, e.V.TempMid + e.V.TempRange, uMinT, uMaxT, r.MinTemperature.Value, r.MaxTemperature.Value, 3);
                    if (r.MinRain != null && r.MaxRain != null)
                        (e.MinR, e.MaxR) = Map(e.V.RainMid - e.V.RainRange, e.V.RainMid + e.V.RainRange, uMinR, uMaxR, r.MinRain.Value, r.MaxRain.Value, 20);
                }
            }
        }

        static (float, float) Map(float vMin, float vMax, float uMin, float uMax, float eMin, float eMax, float minWidth)
        {
            if (uMax - uMin < 0.5f || (vMin <= uMin && vMax >= uMax)) return (eMin, eMax);
            float a = eMin + (vMin - uMin) / (uMax - uMin) * (eMax - eMin);
            float b = eMin + (vMax - uMin) / (uMax - uMin) * (eMax - eMin);
            if (b - a < minWidth) { float m = (a + b) / 2; a = Math.Max(eMin, m - minWidth / 2); b = Math.Min(eMax, m + minWidth / 2); }
            return (a, b);
        }

        sealed class Scratch
        {
            public int[] Index = new int[0], Pop = new int[0], PopStamp = new int[0];
            public float[] W = new float[0], Size = new float[0], P = new float[0], PopMax = new float[0], PopSum = new float[0], PopNative = new float[0], Fit = new float[0], Native = new float[0];
            public int Stamp;
            public void Ensure(int n, int pops)
            {
                if (Index.Length < n) { Index = new int[n]; Pop = new int[n]; W = new float[n]; Size = new float[n]; P = new float[n]; Fit = new float[n]; Native = new float[n]; }
                if (PopStamp.Length < pops) { PopStamp = new int[pops]; PopMax = new float[pops]; PopSum = new float[pops]; PopNative = new float[pops]; }
            }
            public int NextStamp()
            {
                if (++Stamp == int.MaxValue) { Array.Clear(PopStamp); Stamp = 1; }
                return Stamp;
            }
        }
        [ThreadStatic] static Scratch scratch;

        static Scratch GetScratch(int n, int pops)
        {
            var s = scratch ??= new Scratch();
            s.Ensure(n, pops);
            return s;
        }

        static bool HabitatOk(int habitat, bool underwater) => underwater ? habitat != TreeVariantInfo.HabitatLand : habitat != TreeVariantInfo.HabitatWater;

        bool TierAvailable(int tier, in TreeSite s)
        {
            if (catalog == null) return tier == 3;
            if (shrubs) return tier == 1;
            if (tier == 2) return s.Region >= 0 && !s.OutsideEarth;
            // tier 3 never puts trees into the sea or saline lakes (pre-0.9 Earth did not either)
            if (tier == 3) return !(s.Underwater && (s.Marine || s.SalineLake));
            return true;
        }

        int[] TierList(int tier, in TreeSite s)
        {
            if (catalog == null) return all;
            if (tier == 1 && ByRange(s)) return NativesOf(s).List;
            if (tier == 1) return s.Region >= 0 && !s.OutsideEarth ? nativeByRegion[s.Region] : unmapped;
            if (tier == 2) return analogueByRegion[s.Region];
            return tier3;
        }

        /// <summary>Collects the tier's candidates (pass probability, weight, size weight) into the scratch arrays from
        /// <paramref name="at"/>. No randomness.</summary>
        int Collect(int tier, in TreeSite s, Scratch sc, int at)
        {
            int n = at;
            double typedRaw = 0, typedScaled = 0;
            bool soilFit = false;
            var list = TierList(tier, s);
            // Broad botanical native ranges are not evidence for a temperate tree in a hot desert.
            // Apply the ambient aridity and native habitat limits to every selection tier worldwide.
            bool hotDesert = ClimateSampler.HotDesert(s.AmbientRain ?? s.Rain, s.WarmMonth, s.DrySummer);
            foreach (int i in list)
            {
                var e = entries[i];
                var v = e.V;
                if (hotDesert
                    && (!(e.DesertTree || s.Wet && e.Riparian || e.Rule?.WaterKind == RegionalTreeCatalog.WaterHabitat.Flood || catalog?.StandsInDesert(e.Rule, s) == true)
                        || catalog != null && (e.Rule == null || !(RegionalTreeCatalog.Native(e.Rule,s,s.Region) > 0) || !RegionalTreeCatalog.Habitat(e.Rule,s,!RegionalTreeCatalog.ByRange(e.Rule,s))))) continue;
                if (!HabitatOk(v.Habitat, s.Underwater)) continue;
                float p, w, size, fit = -1, native = 1;
                if (tier == 1)
                {
                    var r = e.Rule;
                    if (r != null)
                    {
                        if (r.Cultivated || !RegionalTreeCatalog.Habitat(r, s, !RegionalTreeCatalog.ByRange(r, s))) continue;
                        if ((native = (float)RegionalTreeCatalog.Native(r, s, s.Region)) <= 0) continue;
                        float suit, raw;
                        // soil: EIVE-rated species by how well this ground suits them (redistributed below)
                        if (r.Niche != null && s.HasSoil && catalog != null && catalog.SoilIndicatorsApply(s.Region)) { fit = SoilNiche.Fit(r.Niche, s); soilFit = true; }
                        float soil = fit < 0 ? native : fit * native;
                        if (e.Group >= 0)
                        {
                            bool desertAcacia = DesertAcacia(v.Generator, s);
                            // (EA-0399) how dry a tree of hot deserts may stand is its own range's to say, not the game's: the umbrella thorn
                            // is the Sahel's tree, and the game asks for more rain than the Sahel has
                            var ground = s;
                            if (e.DesertTree && RegionalTreeCatalog.ByRange(r, s)) ground.Rain = Math.Max(s.Rain, (int)v.RainMid);
                            if (!EvalGroup(v, e.Group, desertAcacia ? AcaciaMinimum : r.MinTemperature, desertAcacia ? AcaciaMaximum : r.MaxTemperature,
                                ground, out p, out suit, desertAcacia || r.IgnoreHeight)) continue;
                            raw = v.Weight / 100f * suit * e.Scale * soil;
                            // (the forest types know Europe's woods by their winters and would make Ohio a northern pine forest; a kind goes by its own range and weight)
                            w = r.Kind != null ? raw : raw * Factor(s, e.Group);
                            if (r.Kind == null && w > 0 && p > 0) { typedRaw += raw; typedScaled += w; }
                        }
                        else if (r.HasEarthClimate)
                        {
                            // (the flood's trees stand by themselves, however close a wood their generator's mod wants)
                            if (!EvalEarth(v, e.MinT, e.MaxT, e.MinR, e.MaxR, s, out p, out suit, e.Real || r.WaterKind == RegionalTreeCatalog.WaterHabitat.Flood)) continue;
                            raw = v.Weight / 100f * suit * e.Scale * soil;
                            w = e.ForestType >= 0 ? raw * Factor(s, e.ForestType) : raw;
                            if (e.ForestType >= 0 && w > 0 && p > 0) { typedRaw += raw; typedScaled += w; }
                        }
                        else
                        {
                            if (!EvalVanilla(v, null, null, s, out p, out suit)) continue;
                            w = v.Weight / 100f * suit * e.Scale * soil;
                        }
                    }
                    else
                    {
                        // unmapped generator: its provider's own rules (pre-0.9 Earth handling)
                        if (!EvalLegacy(v, e.LegacyGroup, s, 0, out p, out w)) continue;
                    }
                    size = fit > 0 ? w / (fit * native) : w / native; // tree size by climate, not soil; at the edge of its range a tree is rarer, not smaller
                }
                else if (tier == 2)
                {
                    w = 0; p = 0; size = 0;
                    foreach (var a in e.Analogues)
                    {
                        var ar = a.Rule;
                        if (!ar.RegionMask[s.Region] || s.Rain < ar.MinRain || s.Rain > ar.MaxRain) continue;
                        if (s.ColdMonth < ar.MinColdMonth || s.ColdMonth > ar.MaxColdMonth) continue;
                        if (s.DrySummer < ar.MinDrySummer || s.DrySummer > ar.MaxDrySummer) continue;
                        double absLat = Math.Abs(s.Lat);
                        if (absLat < ar.MinAbsLatitude || absLat > ar.MaxAbsLatitude) continue;
                        // the species' own elevation, cold/warm-month and water limits still apply; its geographic boxes do not
                        if (e.Rule != null && !RegionalTreeCatalog.Habitat(e.Rule, s, false)) continue;
                        float ap, suit, aw;
                        if (e.Group >= 0)
                        {
                            if (!EvalGroup(v, e.Group, ar.MinTemperature, ar.MaxTemperature, s, out ap, out suit, e.Rule?.IgnoreHeight == true)) continue;
                            aw = a.Weight * (ar.ForestTypes ? Factor(s, e.Group) : 1f) * suit;
                        }
                        else
                        {
                            if (!EvalEarth(v, ar.MinTemperature, ar.MaxTemperature, ar.MinRain, ar.MaxRain, s, out ap, out suit)) continue;
                            aw = a.Weight * suit;
                        }
                        if (aw > w) { w = aw; p = ap; size = v.Weight / 100f * suit; }
                    }
                }
                else
                {
                    if (Foreign(e.Rule, s)) continue;
                    // the climate fallback never uses a species that the forest type rules out (oak in the taiga or desert)
                    if (!EvalLegacy(v, e.LegacyGroup, s, catalog == null ? 0 : 0.15f, out p, out w)) continue;
                    size = w;
                }
                if (w <= 0 || p <= 0) continue;
                sc.Index[n] = i; sc.W[n] = w; sc.Size[n] = size; sc.P[n] = p; sc.Pop[n] = entries[i].Population; sc.Fit[n] = fit; sc.Native[n] = native;
                n++;
            }
            if (typedScaled > typedRaw && typedRaw > 0)
            {
                // Earth's forest types redistribute weight among species of a forest type (oak ×5 in broadleaf forest,
                // fir ×3 in the taiga); they must not also crowd out the other native species, so the typed species
                // together keep the weight they would have without the factors.
                float scale = (float)(typedRaw / typedScaled);
                for (int k = at; k < n; k++)
                {
                    var e = entries[sc.Index[k]];
                    if (e.Rule is { Kind: null } && (e.Group >= 0 || e.ForestType >= 0)) sc.W[k] *= scale;
                }
            }
            if (soilFit)
            {
                // Soil sorts the rated species (pine on sand, alder in the wet) but does not take forest from them: together
                // they keep the weight they would have on any soil, so the unrated (non-European) species keep their share.
                double fitted = 0, unfitted = 0;
                for (int k = at; k < n; k++)
                    if (sc.Fit[k] > 0) { fitted += sc.W[k]; unfitted += sc.W[k] / sc.Fit[k]; }
                if (fitted > 0)
                {
                    float back = (float)(unfitted / fitted);
                    for (int k = at; k < n; k++) if (sc.Fit[k] > 0) sc.W[k] *= back;
                }
            }
            return n - at;
        }

        /// <summary>Whether Earth knows the place and the tree's own land, and the place is outside it: the climate fallback leaves such
        /// a tree alone, and the land bare where nothing else grows (EA-0399: the Rocky Mountains' bristlecone pine stood in the Sahel).</summary>
        static bool Foreign(RegionalTreeCatalog.Rule rule, in TreeSite s)
            => rule != null && !s.OutsideEarth && (s.Region >= 0 || RegionalTreeCatalog.ByRange(rule, s)) && !(RegionalTreeCatalog.Native(rule, s, s.Region) > 0);

        static float Factor(in TreeSite s, int group) => s.Factors == null ? 1f : s.Factors[group];

        /// <summary>The taxa of hot deserts, data/tree-desert-taxa-1.tsv in file order: a genus row is a prefix (the name and a
        /// space), an exact row a whole name.</summary>
        static readonly (string Prefix, string Exact)[] desertTaxa = ReadDesertTaxa();

        static (string Prefix, string Exact)[] ReadDesertTaxa()
        {
            var table = TsvTable.Open("tree-desert-taxa-1.tsv", "test\tname");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            return table.Rows(f =>
            {
                string name = table.Name(f[1]);
                if (!seen.Add(f[0] + "\t" + name)) throw table.Error($"'{f[0]} {name}' appears twice");
                return f[0] switch
                {
                    "genus" => (name + " ", (string)null),
                    "exact" => ((string)null, name),
                    _ => throw table.Error($"unknown test '{f[0]}'"),
                };
            });
        }

        static bool DesertTree(string generator, RegionalTreeCatalog.Rule rule)
        {
            if (generator == "game:acacia" || generator == "game:deadacacia") return true;
            // Supported native species retain their ordinary range and habitat checks. No conifer stand-in.
            if(rule?.Taxa==null)return false;
            foreach(string t in rule.Taxa)
                foreach (var (prefix, exact) in desertTaxa)
                    if (prefix != null ? t.StartsWith(prefix, StringComparison.Ordinal) : t == exact) return true;
            return false;
        }

        /// <summary>Pre-0.9 Earth rule: forest-type weights for vanilla temperate/arid species, vanilla's rule otherwise.</summary>
        static bool EvalLegacy(TreeVariantInfo v, int group, in TreeSite s, float minFactor, out float p, out float w)
        {
            float suit;
            if (DesertAcacia(v.Generator, s))
            {
                if (!EvalGroup(v, GroupArid, AcaciaMinimum, AcaciaMaximum, s, out p, out suit, true)) { w=0; return false; }
                w = v.Weight / 100f * suit;
                return true;
            }
            if (group >= 0)
            {
                float f = Factor(s, group);
                if (f < minFactor || !EvalGroup(v, group, null, null, s, out p, out suit)) { p = 0; w = 0; return false; }
                w = v.Weight / 100f * f * suit;
                return true;
            }
            if (!EvalVanilla(v, null, null, s, out p, out suit)) { w = 0; return false; }
            w = v.Weight / 100f * suit;
            return true;
        }

        static bool DesertAcacia(string generator, in TreeSite s) => (generator == "game:acacia" || generator == "game:deadacacia")
            && ClimateSampler.HotDesert(s.AmbientRain ?? s.Rain, s.WarmMonth,s.DrySummer);

        /// <summary>The site's temperature distance from the variant's comfort centre, in half-ranges: the provider's middle and
        /// range, or an explicit Earth envelope's when both ends are given. False when the site is outside that envelope (the
        /// caller sets its own failure outputs).</summary>
        static bool TemperatureDistance(TreeVariantInfo v, float? minT, float? maxT, in TreeSite s, out float dT)
        {
            dT = Math.Abs(s.Temp - v.TempMid) / v.TempRange;
            if (minT != null && maxT != null)
            {
                float min = minT.Value, max = maxT.Value;
                if (s.Temp < min || s.Temp > max) return false;
                dT = Math.Abs(s.Temp - (min + max) / 2) / ((max - min) / 2);
            }
            return true;
        }

        /// <summary>Earth forest-type rule: only vanilla's temperature and altitude limits (or an explicit Earth temperature
        /// envelope); its fertility and forest-density limits would exclude oak and maple from dense forests.</summary>
        static bool EvalGroup(TreeVariantInfo v, int group, float? minT, float? maxT, in TreeSite s, out float p, out float suit, bool ignoreHeight = false)
        {
            p = 1; suit = 0;
            if (!TemperatureDistance(v, minT, maxT, s, out float dT)) return false;
            float dH = ignoreHeight ? 0 : Math.Abs(s.HeightRel - v.HeightMid) / v.HeightRange;
            if (group == GroupArid)
            {
                // vanilla only grows acacia from 28 °C yearly mean (the Nile valley is 25 °C): wider temperature
                // limits, but not in the wet tropics
                float dR = Math.Abs(s.Rain - v.RainMid) / v.RainRange;
                if (dT > AridTemperatureTolerance || dH > AridHeightTolerance || dR > AridRainTolerance && !DesertAcacia(v.Generator, s)) return false;
                suit = Math.Clamp(GroupSuitabilityBase - AridGroupSuitabilityDistanceWeight * (dT + dH), GroupSuitabilityMinimum, GroupSuitabilityMaximum);
            }
            else
            {
                if (dT > GroupTemperatureTolerance || dH > GroupHeightTolerance) return false;
                suit = Math.Clamp(GroupSuitabilityBase - GroupSuitabilityDistanceWeight * (dT + dH), GroupSuitabilityMinimum, GroupSuitabilityMaximum);
            }
            return true;
        }

        /// <summary>Vanilla's rule (random rejection outside the comfort ranges).</summary>
        static bool EvalVanilla(TreeVariantInfo v, float? minT, float? maxT, in TreeSite s, out float p, out float suit)
        {
            if (!TemperatureDistance(v, minT, maxT, s, out float dT)) { p = 0; suit = 0; return false; }
            float dH = Math.Abs(s.HeightRel - v.HeightMid) / v.HeightRange;
            float dF = Math.Abs(s.Fert - v.FertMid) / v.FertRange;
            float dR = Math.Abs(s.Rain - v.RainMid) / v.RainRange;
            float dFo = Math.Abs(s.Forest - v.ForestMid) / v.ForestRange;
            double reject = Math.Max(0, 1.2 * dF * dF - 1) + Math.Max(0, 1.2 * dR * dR - 1) + Math.Max(0, 1.2 * dT * dT - 1)
                + Math.Max(0, 1.2 * dFo * dFo - 1) + Math.Max(0, 1.2 * dH * dH - 1);
            p = (float)Math.Clamp(1 - reject, 0, 1);
            suit = Math.Clamp(1f - (dF + dR + dT + dFo + dH) / 5f, 0f, 1f);
            return p > 0;
        }

        /// <summary>
        /// Earth climate envelope (real °C, VS rainfall) in place of the provider's vanilla-scale temperature, rainfall,
        /// fertility and altitude limits; the provider's forest-density preference (open vs closed stands) is kept.
        /// </summary>
        /// <param name="anyStand">The tree grows at any forest density; its preference only weighs (<see cref="Entry.Real"/>).</param>
        static bool EvalEarth(TreeVariantInfo v, float minT, float maxT, float minR, float maxR, in TreeSite s, out float p, out float suit, bool anyStand = false)
        {
            p = 0; suit = 0;
            if (s.Temp < minT || s.Temp > maxT || s.Rain < minR || s.Rain > maxR) return false;
            float dT = Math.Abs(s.Temp - (minT + maxT) / 2) / Math.Max(0.5f, (maxT - minT) / 2);
            float dR = maxR - minR < 500 ? Math.Abs(s.Rain - (minR + maxR) / 2) / Math.Max(1f, (maxR - minR) / 2) : 0;
            float dFo = Math.Abs(s.Forest - v.ForestMid) / v.ForestRange;
            double reject = (anyStand ? 0 : Math.Max(0, 1.2 * dFo * dFo - 1)) + Math.Max(0, 1.2 * dT * dT - 1) + Math.Max(0, 1.2 * dR * dR - 1);
            p = (float)Math.Clamp(1 - reject, 0, 1);
            suit = Math.Clamp(1f - (dT + dR + Math.Min(dFo, 1.5f)) / 4.5f, 0.1f, 1f);
            return p > 0;
        }

        void SharePopulations(Scratch sc, int at, int n)
        {
            // Aliases of one species share the species' weight (the largest alias weight), split in proportion to their
            // own weights: a second pack's copy of a species neither multiplies nor dilutes it.
            int stamp = sc.NextStamp();
            for (int k = at; k < at + n; k++)
            {
                int p = sc.Pop[k];
                if (sc.PopStamp[p] != stamp) { sc.PopStamp[p] = stamp; sc.PopMax[p] = 0; sc.PopSum[p] = 0; sc.PopNative[p] = 0; }
                if (sc.W[k] > sc.PopMax[p]) sc.PopMax[p] = sc.W[k];
                if (sc.Native[k] > sc.PopNative[p]) sc.PopNative[p] = sc.Native[k];
                sc.PopSum[p] += sc.W[k];
            }
            standIns.HandOver(sc.PopMax, sc.PopNative, sc.PopStamp, stamp);
            for (int k = at; k < at + n; k++)
            {
                int p = sc.Pop[k];
                sc.W[k] = sc.PopMax[p] * sc.W[k] / sc.PopSum[p];
            }
        }

        /// <summary>Effective number of species (inverse Simpson) of the expected weights; marks their populations with
        /// the returned stamp.</summary>
        static float Diversity(Scratch sc, int n, out int stamp)
        {
            stamp = sc.NextStamp();
            for (int k = 0; k < n; k++)
            {
                int p = sc.Pop[k];
                float e = sc.P[k] * sc.W[k];
                if (sc.PopStamp[p] != stamp) { sc.PopStamp[p] = stamp; sc.PopMax[p] = e; sc.PopSum[p] = 0; }
                else if (e > sc.PopMax[p]) sc.PopMax[p] = e;
            }
            double sum = 0, sum2 = 0;
            for (int k = 0; k < n; k++)
            {
                int p = sc.Pop[k];
                if (sc.PopSum[p] != 0) continue;
                sc.PopSum[p] = 1;
                sum += sc.PopMax[p];
                sum2 += (double)sc.PopMax[p] * sc.PopMax[p];
            }
            return sum2 > 0 ? (float)(sum * sum / sum2) : 0;
        }

        static float BlendShare(float diversity) => diversity <= 0 ? 0 : MaxAnalogueBlend * Math.Clamp((FullDiversity - diversity) / (FullDiversity - 1), 0, 1);

        /// <summary>Thin native pool: collects the biome's analogues (except species already native here) after the
        /// natives at <paramref name="n"/>; returns their count and the share they may fill.</summary>
        int CollectBlend(in TreeSite s, Scratch sc, int n, out float blend)
        {
            blend = 0;
            if (shrubs || catalog == null || n == 0 || !TierAvailable(2, s)) return 0;
            blend = BlendShare(Diversity(sc, n, out int stamp));
            if (blend <= 0) return 0;
            int n2 = Collect(2, s, sc, n), m = n;
            for (int k = n; k < n + n2; k++)
            {
                if (sc.PopStamp[sc.Pop[k]] == stamp || standIns.RealStands(sc.Pop[k], sc.PopStamp, stamp)) continue;
                sc.Index[m] = sc.Index[k]; sc.W[m] = sc.W[k]; sc.Size[m] = sc.Size[k]; sc.P[m] = sc.P[k]; sc.Pop[m] = sc.Pop[k]; sc.Native[m] = sc.Native[k];
                m++;
            }
            if (m == n) blend = 0;
            return m - n;
        }

        // vanilla's random rejection outside the comfort ranges; survivors are compacted to the front of [at, at+n)
        static int Reject<TRandom>(Scratch sc, int at, int n, ref TRandom rnd) where TRandom : struct, ITreeRandom
        {
            int m = at;
            for (int k = at; k < at + n; k++)
            {
                if (sc.P[k] < 1 && rnd.NextDouble() >= sc.P[k]) continue;
                if (m != k) { sc.Index[m] = sc.Index[k]; sc.W[m] = sc.W[k]; sc.Size[m] = sc.Size[k]; sc.Pop[m] = sc.Pop[k]; sc.Native[m] = sc.Native[k]; }
                m++;
            }
            return m - at;
        }

        // river channels stay open; shrubs never grow in water (vanilla's shrub pass has no water check)
        bool Blocked(in TreeSite s) => s.RiverChannel || (shrubs && s.Underwater);

        static double Sum(Scratch sc, int at, int n)
        {
            double t = 0;
            for (int k = at; k < at + n; k++) t += sc.W[k];
            return t;
        }

        /// <summary>
        /// Picks a registered variant (index into the list given to the constructor), or -1 for no tree.
        /// <paramref name="tier"/>: 1 native, 2 analogue (alone, or blended into a thin native pool), 3 climate fallback
        /// (always 3 without a catalogue).
        /// </summary>
        public int Pick<TRandom>(in TreeSite s, ref TRandom rnd, out float sizeWeight, out int tier) where TRandom : struct, ITreeRandom
        {
            if (Blocked(s)) { tier = 0; sizeWeight = 0; return -1; }
            var sc = GetScratch(2 * entries.Length, populations);
            for (tier = 1; tier <= 3; tier++)
            {
                if (!TierAvailable(tier, s)) continue;
                int n = Collect(tier, s, sc, 0);
                if (n == 0) continue;
                float blend = 0;
                int n2 = tier == 1 ? CollectBlend(s, sc, n, out blend) : 0;
                if (n2 == 0) blend = 0;
                int m = Reject(sc, 0, n, ref rnd);
                if (m == 0) continue;
                int m2 = n2 > 0 ? Reject(sc, n, n2, ref rnd) : 0;
                if (catalog != null && tier < 3) SharePopulations(sc, 0, m);
                double t1 = Sum(sc, 0, m), t2 = 0, scale2 = 0;
                if (m2 > 0)
                {
                    SharePopulations(sc, n, m2);
                    t2 = Sum(sc, n, m2);
                    if (t2 > 0) scale2 = blend / (1 - blend) * t1 / t2;
                }
                double total = t1 + t2 * scale2;
                if (total <= 0) continue;
                double pick = rnd.NextDouble() * total;
                for (int k = 0; k < m; k++)
                {
                    if (sc.W[k] <= 0) continue;     // it gave its weight away (StandIns)
                    pick -= sc.W[k];
                    if (pick > 0.001) continue;
                    sizeWeight = sc.Size[k];
                    return entries[sc.Index[k]].Variant;
                }
                for (int k = n; k < n + m2; k++)
                {
                    if (sc.W[k] <= 0) continue;
                    pick -= sc.W[k] * scale2;
                    if (pick > 0.001) continue;
                    sizeWeight = sc.Size[k];
                    tier = 2;
                    return entries[sc.Index[k]].Variant;
                }
                sizeWeight = 0;
                return -1;
            }
            tier = 0;
            sizeWeight = 0;
            return -1;
        }

        /// <summary>
        /// Analysis without randomness: the probability that an attempt yields a tree, the probability of each tier,
        /// and approximate per-variant selection probabilities (expected weights within the tier that yields).
        /// </summary>
        public double Expected(in TreeSite s, float[] share, double[] tierShare = null)
        {
            if (share != null) Array.Clear(share);
            if (tierShare != null) Array.Clear(tierShare);
            if (Blocked(s)) return 0;
            var sc = GetScratch(2 * entries.Length, populations);
            double reach = 1;
            for (int tier = 1; tier <= 3; tier++)
            {
                if (!TierAvailable(tier, s)) continue;
                int n = Collect(tier, s, sc, 0);
                if (n == 0) continue;
                float blend = 0;
                int n2 = tier == 1 ? CollectBlend(s, sc, n, out blend) : 0;
                if (n2 == 0) blend = 0;
                double none = 1;
                for (int k = 0; k < n; k++) { none *= 1 - sc.P[k]; sc.W[k] *= sc.P[k]; }
                for (int k = n; k < n + n2; k++) sc.W[k] *= sc.P[k];
                if (catalog != null && tier < 3) SharePopulations(sc, 0, n);
                if (n2 > 0) SharePopulations(sc, n, n2);
                double t1 = Sum(sc, 0, n), t2 = Sum(sc, n, n2);
                double f2 = t2 > 0 ? blend : 0;
                double yields = reach * (1 - none);
                if (tierShare != null) { tierShare[tier] += yields * (1 - f2); tierShare[2] += yields * f2; }
                if (share != null)
                {
                    if (t1 > 0) for (int k = 0; k < n; k++) share[entries[sc.Index[k]].Variant] += (float)(yields * (1 - f2) * sc.W[k] / t1);
                    if (t2 > 0) for (int k = n; k < n + n2; k++) share[entries[sc.Index[k]].Variant] += (float)(yields * f2 * sc.W[k] / t2);
                }
                reach *= none;
            }
            return 1 - reach;
        }

        public string Generator(int index) => (entries[index].Variant == index ? entries[index] : Array.Find(entries, e => e.Variant == index)).V.Generator;   // (a borrowed one has no entry of its own rule)
        /// <summary>The registration's own rule, not those of the other trees it stands for.</summary>
        public RegionalTreeCatalog.Rule RuleOf(int index) => entries[index].Rule;
    }
}
