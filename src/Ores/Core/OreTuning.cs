using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>Rate class of a bound deposit variant; per-resource overrides still win.</summary>
    public enum OreClass
    {
        /// <summary>Background floor plus evidence hotspots, with global tuning and standard attempt compensation.</summary>
        Standard,
        /// <summary>Copper, tin, iron ores and coal: land average near vanilla volume, raised floor, 3-5x volume at hotspots.</summary>
        Progression,
        /// <summary>Starter "surface…" variants: at least half of vanilla count wherever hosts exist, about 2x at hotspots.</summary>
        Surface,
        /// <summary>Clay, red clay and peat: vanilla attempts where the geology gate allows, evidence boosts.</summary>
        Soil,
        /// <summary>Quartz veins: ubiquitous at the vanilla rate, boosted (never gated) by evidence.</summary>
        Veins,
    }

    public sealed class OreTuning
    {
        const int OreTuningDefaultsUnitMultiplier = 1, OreTuningDefaultsZero = 0;
        const double OreTuningDefaultsBackgroundChance = .08;
        const double OreTuningDefaultsFrequencyMultiplier = .4;
        const double OreTuningDefaultsRadiusMultiplier = 1.6;
        const double OreTuningDefaultsThicknessMultiplier = 1.25;
        const double OreTuningDefaultsConcentration = .85;
        const int OreTuningDefaultsMetresPerBlock = 5;
        const double OreTuningDefaultsBogIronChance = .025;
        const double MinimumDistrictGap = .05;
        const int MinimumSetting = 0;
        const int MaximumChance = 1;
        const int MaximumFamilyRichness = 3;
        const int MaximumFrequencyMultiplier = 10;
        public double BackgroundChance { get; set; } = OreTuningDefaultsBackgroundChance;
        public double HotspotChance { get; set; } = OreTuningDefaultsUnitMultiplier;
        public double FrequencyMultiplier { get; set; } = OreTuningDefaultsFrequencyMultiplier;
        public double RadiusMultiplier { get; set; } = OreTuningDefaultsRadiusMultiplier;
        public double ThicknessMultiplier { get; set; } = OreTuningDefaultsThicknessMultiplier;
        public double Concentration { get; set; } = OreTuningDefaultsConcentration;
        public double QualityBias { get; set; } = OreTuningDefaultsZero;
        public double DepthMultiplier { get; set; } = OreTuningDefaultsUnitMultiplier;
        public double MinDepthBlocks { get; set; } = OreTuningDefaultsZero;
        public double MaxDepthBlocks { get; set; } = OreTuningDefaultsZero;
        public double MetresPerBlock { get; set; } = OreTuningDefaultsMetresPerBlock;
        public double SurfaceFrequencyMultiplier { get; set; } = OreTuningDefaultsUnitMultiplier;
        public double BogIronChance { get; set; } = OreTuningDefaultsBogIronChance;
        /// <summary>Weight of the host-gated background map in attempts: 1 = default, 0..10.</summary>
        public double BackgroundWeight { get; set; } = OreTuningDefaultsUnitMultiplier;
        /// <summary>Weight of the evidence map in attempts: 1 = default, 0..10; 0 also switches ore bodies off.</summary>
        public double EvidenceWeight { get; set; } = OreTuningDefaultsUnitMultiplier;
        /// <summary>Coal-measure thickness and cover: 1 = default, 0 = none, up to 3.</summary>
        public double CoalBasins { get; set; } = OreTuningDefaultsUnitMultiplier;
        /// <summary>Iron-formation richness: 1 = default, 0 = none, up to 3.</summary>
        public double IronFormations { get; set; } = OreTuningDefaultsUnitMultiplier;
        /// <summary>Rich-district ore-body richness: 1 = default, 0 = none, up to 3.</summary>
        public double RichDistricts { get; set; } = OreTuningDefaultsUnitMultiplier;
        public Dictionary<string, OreOverride> Resources { get; set; } = new(StringComparer.Ordinal);

        /// <summary>Builds an effective profile; overrides win, soil and surface keep native depth, and callers cache the allocated result.
        /// A resource's FrequencyMultiplier is scaled by the attempt compensation for standard deposits only; for the progression,
        /// soil and vein classes it replaces the class's frequency as it is.</summary>
        public OreProfile For(string code, OreClass cls, bool child = false)
        {
            OreOverride o = null;
            if (code != null) Resources?.TryGetValue(code, out o);
            double baseFreq = o?.FrequencyMultiplier ?? FrequencyMultiplier;
            double bg = BackgroundChance, hot = HotspotChance, radius = RadiusMultiplier,
                thick = ThicknessMultiplier, conc = Concentration, depth = DepthMultiplier, min = MinDepthBlocks, max = MaxDepthBlocks;
            double freq = baseFreq * (child ? OreRules.ChildCompensation : OreRules.StandardCompensation);
            double surfaceFreq = o?.SurfaceFrequencyMultiplier ?? SurfaceFrequencyMultiplier;
            if (!child) switch (cls)
            {
                case OreClass.Progression:
                    var r = OreRules.ProgressionRule(code);
                    bg = r.Background; hot = 1; freq = o?.FrequencyMultiplier ?? r.Frequency;
                    break;
                case OreClass.Surface:
                    bg = OreRules.SurfaceBackground; hot = 1; freq = OreRules.SurfaceFrequency * surfaceFreq;
                    radius = thick = conc = 1;
                    break;
                case OreClass.Soil:
                    bg = 1 / OreRules.SoilBoost; hot = 1; freq = o?.FrequencyMultiplier ?? OreRules.SoilBoost;
                    radius = thick = conc = 1;
                    break;
                case OreClass.Veins:
                    bg = 1 / OreRules.VeinBoost; hot = 1; freq = o?.FrequencyMultiplier ?? OreRules.VeinBoost;
                    radius = thick = conc = 1;
                    break;
            }
            if (o != null)
            {
                bg = o.BackgroundChance ?? bg; hot = o.HotspotChance ?? hot;
                radius = o.RadiusMultiplier ?? radius; thick = o.ThicknessMultiplier ?? thick; conc = o.Concentration ?? conc;
                depth = o.DepthMultiplier ?? depth; min = o.MinDepthBlocks ?? min; max = o.MaxDepthBlocks ?? max;
            }
            if (cls is OreClass.Soil or OreClass.Surface) { depth = 1; min = 0; max = 0; }
            return new OreProfile(bg, Math.Max(bg, hot), freq, radius, thick, conc, o?.QualityBias ?? QualityBias, depth, min, max,
                MetresPerBlock, surfaceFreq, o?.BackgroundWeight ?? BackgroundWeight, o?.EvidenceWeight ?? EvidenceWeight);
        }

        /// <summary>Returns the ore-body set with its district ramp replaced by the configured values.</summary>
        public OreRules.BedSet DistrictSet(OreRules.BedSet set)
        {
            var (from, to) = DistrictRamp(set.Layer);
            return from == set.From && to == set.To ? set : set with { From = from, To = to };
        }

        /// <summary>Returns the configured evidence where ore bodies start and reach full strength, or the built-in ramp.</summary>
        public (double From, double To) DistrictRamp(string code)
        {
            OreOverride o = null;
            if (code != null) Resources?.TryGetValue(code, out o);
            var d = OreRules.DistrictRamp(code);
            return (o?.DistrictFrom ?? d.From, o?.DistrictTo ?? d.To);
        }

        /// <summary>Returns family richness times per-resource richness, capped at OreRules.MaxRichness; world deposit rate applies separately.</summary>
        public double DistrictRichness(string code, double family)
        {
            OreOverride o = null;
            if (code != null) Resources?.TryGetValue(code, out o);
            return Math.Min(OreRules.MaxRichness, family * (o?.Richness ?? 1));
        }

        /// <summary>Whether settings disable a resource's ore bodies; reads the hotspot setting directly because profiles lift it to the background.</summary>
        public bool OreBodiesOff(string code, OreClass cls)
        {
            var p = For(code, cls);
            if (!(p.Frequency > 0 && p.Concentration > 0 && p.EvidenceWeight > 0)) return true;
            OreOverride o = null;
            if (code != null) Resources?.TryGetValue(code, out o);
            return !((o?.HotspotChance ?? (cls == OreClass.Standard ? HotspotChance : 1)) > 0);
        }

        /// <summary>Never throws. Returns false with a readable reason for the first invalid value.</summary>
        public bool TryValidate(IEnumerable<string> codes, out string error)
        {
            error = null;
            if (Resources == null) { error = "Ores.Resources cannot be null"; return false; }
            if (!double.IsFinite(BogIronChance) || BogIronChance < MinimumSetting || BogIronChance > MaximumChance) { error = "BogIronChance must be 0..1"; return false; }
            if (!double.IsFinite(CoalBasins) || CoalBasins < MinimumSetting || CoalBasins > MaximumFamilyRichness) { error = "CoalBasins must be 0..3"; return false; }
            if (!double.IsFinite(IronFormations) || IronFormations < MinimumSetting || IronFormations > MaximumFamilyRichness) { error = "IronFormations must be 0..3"; return false; }
            if (!double.IsFinite(RichDistricts) || RichDistricts < MinimumSetting || RichDistricts > MaximumFamilyRichness) { error = "RichDistricts must be 0..3"; return false; }
            var known = new HashSet<string>(codes ?? Array.Empty<string>(), StringComparer.Ordinal);
            string unknown = Resources.Keys.FirstOrDefault(k => !known.Contains(k));
            if (unknown != null) { error = "Unknown ore resource override '" + unknown + "'"; return false; }
            foreach (var (code, o) in Resources)
            {
                if (o?.Richness is double r && !(r >= MinimumSetting && r <= OreRules.MaxRichness)) { error = code + ": Richness must be 0..3"; return false; }
                var (from, to) = DistrictRamp(code);
                if (!(from >= MinimumSetting && to <= MaximumChance && to - from >= MinimumDistrictGap)) { error = code + ": DistrictFrom and DistrictTo must satisfy 0 <= from, from + 0.05 <= to <= 1"; return false; }
            }
            // Raw multipliers keep the 0.12 bounds; effective (compensated) frequencies are checked per profile.
            if (!(FrequencyMultiplier >= MinimumSetting && FrequencyMultiplier <= MaximumFrequencyMultiplier) || Resources.Values.Any(r => r?.FrequencyMultiplier is < MinimumSetting or > MaximumFrequencyMultiplier || r?.FrequencyMultiplier is double f && !double.IsFinite(f)))
            { error = "FrequencyMultiplier must be 0..10"; return false; }
            foreach (string code in known.Prepend(""))
                foreach (OreClass cls in Enum.GetValues(typeof(OreClass)))
                    foreach (bool child in new[] { false, true })
                        if (!For(code, cls, child).IsValid(out string why)) { error = (code.Length == 0 ? "global" : code) + "/" + cls + ": " + why; return false; }
            return true;
        }

        /// <summary>Throws ArgumentException on invalid settings (tests and tools). Runtime code uses <see cref="Load"/>.</summary>
        public void Validate(IEnumerable<string> codes)
        {
            if (!TryValidate(codes, out string error)) throw new ArgumentException("Invalid ore tuning: " + error);
        }

        /// <summary>
        /// Save-safe loader: parses the world's saved tuning; unknown resource overrides are dropped; any other problem
        /// returns the defaults. Never throws. <paramref name="problem"/> is null when the saved tuning was used unchanged.
        /// </summary>
        public static OreTuning Load(string json, IEnumerable<string> codes, out string problem)
        {
            problem = null;
            OreTuning t;
            try { t = JsonSerializer.Deserialize<OreTuning>(string.IsNullOrWhiteSpace(json) ? "{}" : json) ?? new OreTuning(); }
            catch (Exception e) { problem = "saved ore tuning is not valid JSON (" + e.Message + "); defaults used"; return new OreTuning(); }
            t.Resources ??= new Dictionary<string, OreOverride>(StringComparer.Ordinal);
            var known = new HashSet<string>(codes ?? Array.Empty<string>(), StringComparer.Ordinal);
            var unknown = t.Resources.Keys.Where(k => k == null || !known.Contains(k)).ToList();
            if (unknown.Count > 0)
            {
                foreach (string k in unknown) t.Resources.Remove(k);
                problem = "ignored unknown resource override(s): " + string.Join(", ", unknown);
            }
            if (!t.TryValidate(known, out string error))
            {
                problem = "saved ore tuning is invalid (" + error + "); defaults used";
                return new OreTuning();
            }
            return t;
        }
    }

    public sealed class OreOverride
    {
        public double? BackgroundChance { get; set; }
        public double? HotspotChance { get; set; }
        public double? FrequencyMultiplier { get; set; }
        public double? RadiusMultiplier { get; set; }
        public double? ThicknessMultiplier { get; set; }
        public double? Concentration { get; set; }
        public double? QualityBias { get; set; }
        public double? DepthMultiplier { get; set; }
        public double? MinDepthBlocks { get; set; }
        public double? MaxDepthBlocks { get; set; }
        public double? SurfaceFrequencyMultiplier { get; set; }
        /// <summary>Weights of the background and evidence maps for this resource (replace the global ones).</summary>
        public double? BackgroundWeight { get; set; }
        public double? EvidenceWeight { get; set; }
        /// <summary>Evidence where this resource's ore bodies start and where they are full (replace the built-in ramp).</summary>
        public double? DistrictFrom { get; set; }
        public double? DistrictTo { get; set; }
        /// <summary>Richness of this resource's ore bodies, 0..3, times the family setting (CoalBasins, IronFormations, RichDistricts).</summary>
        public double? Richness { get; set; }
    }

    public sealed record OreProfile(double Background, double Hotspot, double Frequency, double Radius,
        double Thickness, double Concentration, double QualityBias, double DepthScale, double MinDepth,
        double MaxDepth, double MetresPerBlock, double SurfaceFrequency, double BackgroundWeight = 1, double EvidenceWeight = 1)
    {
        public bool IsValid(out string error)
        {
            error = null;
            double[] all = { Background, Hotspot, Frequency, Radius, Thickness, Concentration, QualityBias, DepthScale, MinDepth, MaxDepth, MetresPerBlock, SurfaceFrequency, BackgroundWeight, EvidenceWeight };
            if (all.Any(v => !double.IsFinite(v))) error = "non-finite value";
            else if (Background < 0 || Background > 1 || Hotspot < Background || Hotspot > 1) error = "chances must satisfy 0 <= background <= hotspot <= 1";
            else if (Frequency < 0 || Frequency > 10 * OreRules.ChildCompensation || SurfaceFrequency < 0 || SurfaceFrequency > 10) error = "frequency multipliers out of range";
            else if (Radius < .25 || Radius > 4 || Thickness < .25 || Thickness > 4) error = "radius/thickness multipliers must be .25..4";
            else if (Concentration < 0 || Concentration > 1) error = "concentration must be 0..1";
            else if (QualityBias < -1 || QualityBias > 1) error = "quality bias must be -1..1";
            else if (DepthScale < .1 || DepthScale > 10) error = "depth multiplier must be .1..10";
            else if (MinDepth < 0 || MaxDepth < 0 || MaxDepth > 0 && MaxDepth < MinDepth) error = "invalid depth interval";
            else if (MetresPerBlock <= 0 || MetresPerBlock > 100) error = "metres per block must be (0, 100]";
            else if (BackgroundWeight < 0 || BackgroundWeight > 10 || EvidenceWeight < 0 || EvidenceWeight > 10) error = "map weights must be 0..10";
            return error == null;
        }
        /// <summary>The blended map at this evidence: the weighted background plus the weighted evidence. A relative rate (attempts and
        /// acceptance ratios), so it may exceed 1 with weights above 1.</summary>
        public double Chance(double evidence) => BackgroundWeight * Background + EvidenceWeight * (Hotspot - Background) * Math.Clamp(evidence, 0, 1);
        /// <summary>Mean attempts relative to vanilla at this evidence (texture has mean 1).</summary>
        public double Ratio(double evidence) => Frequency * Chance(evidence);
        public double Depth(double nativeDepth) => Math.Max(MinDepth, MaxDepth > 0 ? Math.Min(MaxDepth, Math.Max(0, nativeDepth) * DepthScale) : Math.Max(0, nativeDepth) * DepthScale);
    }
}
