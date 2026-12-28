using System;
using System.Collections.Generic;
using System.Linq;

namespace EarthMap.Core
{
    /// <summary>Vertical reference of a vanilla disc generator.</summary>
    public enum OreAnchor
    {
        /// <summary>disc-followsurface: position is a fraction of the local surface height.</summary>
        SurfaceFraction,
        /// <summary>disc-followsurfacebelow: position is a depth below the local surface.</summary>
        BelowSurface,
        /// <summary>disc-followsealevel / disc-anywhere: position is an absolute Y.</summary>
        AbsoluteY,
    }

    public static class OreRules
    {
        const int GemPocketRadiusThreshold = 2;
        const int UnscaledGemRadiusMultiplier = 1;
        const string NativeDepthBauxiteCode = "earth-bauxite";
        const int NoiseDomainChunk = 7;
        const int NoiseDomainBlock = 11;
        const int ClusterMeanSampleSide = 512;
        const int ClusterMeanSeed = 9137;
        const int ClusterMeanSalt = 4211;
        const double ClusterTextureFloor = .3;
        const double ClusterTextureWeight = .7;
        public const double VanillaDefaultOreMapMean = .0705;
        const double VanillaAlternateOreMapMean = .0303;
        const double VanillaMapParameterTolerance = 1e-6;
        const int VanillaDefaultMapParameter = 1;
        const double VanillaAlternateMapParameter = 1.5;
        const int VanillaAlternateMapSubtraction = 40;
        const double DistrictCover = .45;
        const int DistrictPatchCell = 160;
        const int DistrictSalt = 9700;
        const int DistrictSaltMask = 0xFFFF;
        const int DistrictSaltStride = 8;
        const int DistrictMinimumDepth = 6;
        const int DistrictMaximumDepth = 250;
        const int DistrictThickness = 5;
        const double BedCoverCap = .95;
        const double BedEdgeWidth = .08;
        const double BedThicknessDivisor = 4.0;
        const int BedStrengthMultiplier = 2;
        const double BedThicknessFloor = .6;
        const double BedThicknessNoiseWeight = .8;
        const int BedThicknessNoiseCell = 64;
        const int BedThicknessSaltOffset = 100;
        const int BedDepthNoiseCell = 160;
        const int BedDepthSaltOffset = 200;
        const int BedMinimumDepth = 2;
        const int DistrictDepthSwing = 6;
        /// <summary>Native burial (blocks below the local surface) of a drawn position. Negative means the deposit lies above the ground.</summary>
        public static double NativeDepth(OreAnchor anchor, double position, int top) => anchor switch
        {
            OreAnchor.SurfaceFraction => top * (1 - position),
            OreAnchor.BelowSurface => position,
            _ => top - position,
        };
        /// <summary>Burial in blocks, or NaN when the deposit is above the ground.</summary>
        public static double Burial(OreAnchor anchor, double position, int top, OreProfile profile, bool keepNativeDepth)
        {
            double native = NativeDepth(anchor, position, top);
            if (native < 0 || double.IsNaN(native)) return double.NaN;
            return keepNativeDepth ? native : profile.Depth(native);
        }
        /// <summary>Surface starters use background .5 x frequency 2 to match vanilla's attempts everywhere.</summary>
        public const double SoilBoost = 1.75, VeinBoost = 1.5, SurfaceFrequency = 2, SurfaceBackground = .5;
        /// <summary>Four attempts compensate for normalizing the sparse ore map to mean 1 and using vanilla-shaped outlines.</summary>
        public const double StandardCompensation = 4;
        /// <summary>Compensates for child point clouds lacking the disc radius-squared boost, keeping their volume near standard ores.</summary>
        public const double ChildCompensation = 11;
        /// <summary>Soft spatial variation (mean 1).</summary>
        public const double SoftAmplitude = .3, SurfaceAmplitude = .15;
        /// <summary>A child may not be boosted beyond this many times the vanilla per-block chance.</summary>
        public const double MaxChildBoost = 6;
        public const int TextureCellChunks = 8;

        public static OreClass Classify(string deposit, string resource)
        {
            if (resource is "clay" or "peat") return OreClass.Soil;
            if (deposit != null && deposit.StartsWith("surface", StringComparison.Ordinal)) return OreClass.Surface;
            if (resource is "Cu" or "Sn" or "Fe" or "C_coal") return OreClass.Progression;
            if (deposit == "quartz") return OreClass.Veins;
            return OreClass.Standard;
        }
        /// <summary>Native average radii below 2 stay unchanged to avoid multiplying single-block gem-pocket volume.</summary>
        public static double EffectiveRadiusMultiplier(double nativeRadiusAvg, double profileRadius) => nativeRadiusAvg < GemPocketRadiusThreshold ? UnscaledGemRadiusMultiplier : profileRadius;
        /// <summary>Soil, surface and near-surface bauxite keep their provider burial (no depth remapping, no MinDepth).</summary>
        public static bool KeepsNativeDepth(string deposit, OreClass cls) => cls is OreClass.Soil or OreClass.Surface || deposit == NativeDepthBauxiteCode;
        /// <summary>Progression targets raised floors and rich hotspots; copper shares tin's floor so both remain available at every start.</summary>
        public static (double Background, double Frequency) ProgressionRule(string resource) => resource switch
        {
            "Cu" => (.19, 1.33),
            "Sn" => (.19, 1.33),
            "Fe" => (.17, 1.33),
            "C_coal" => (.17, 1.33),
            _ => (.15, 1.33),
        };
        /// <summary>Divides the child's rate by the parent's attempt rate so frequency is applied once; an unbound parent leaves the child rate unchanged.</summary>
        public static double ChildRatio(OreProfile child, double childHeat, double parentRatio)
        {
            if (child == null || !(parentRatio > 0)) return 0;
            return Math.Min(MaxChildBoost, child.Ratio(childHeat) / parentRatio);
        }
        /// <summary>Mean of vanilla's sparse noise ore-map factor (GenMaps.GetOreMap), measured over 864 region maps on VS 1.22.7.</summary>
        public static double VanillaOreMapMean(double scale, double contrast, double sub)
        {
            if (Math.Abs(scale - VanillaDefaultMapParameter) < VanillaMapParameterTolerance && Math.Abs(contrast - VanillaDefaultMapParameter) < VanillaMapParameterTolerance && Math.Abs(sub) < VanillaMapParameterTolerance) return VanillaDefaultOreMapMean;
            if (Math.Abs(scale - VanillaAlternateMapParameter) < VanillaMapParameterTolerance && Math.Abs(contrast - VanillaAlternateMapParameter) < VanillaMapParameterTolerance && Math.Abs(sub - VanillaAlternateMapSubtraction) < VanillaMapParameterTolerance) return VanillaAlternateOreMapMean;
            return double.NaN;
        }

        static double Smooth(double t) => t * t * (3 - 2 * t);
        static double LatticeNoise(long seed, int x, int z, int cell, int yKey, int salt)
        {
            int ix = (int)Math.Floor((double)x / cell), iz = (int)Math.Floor((double)z / cell);
            double tx = Smooth((x - ix * cell + .5) / cell), tz = Smooth((z - iz * cell + .5) / cell);
            double a = StableHash.Unit(seed, ix, yKey, iz, salt), b = StableHash.Unit(seed, ix + 1, yKey, iz, salt);
            double c = StableHash.Unit(seed, ix, yKey, iz + 1, salt), d = StableHash.Unit(seed, ix + 1, yKey, iz + 1, salt);
            return (a + (b - a) * tx) * (1 - tz) + (c + (d - c) * tx) * tz;
        }
        /// <summary>Value noise sampled at chunk centres on a lattice of <see cref="TextureCellChunks"/> chunks; mean exactly 0.5.</summary>
        public static double ChunkNoise(long seed, int chunkX, int chunkZ, int salt)
            => LatticeNoise(seed, chunkX, chunkZ, TextureCellChunks, NoiseDomainChunk, salt);
        /// <summary>Low-contrast texture in [1-amplitude, 1+amplitude], mean 1.</summary>
        public static double SoftTexture(long seed, int chunkX, int chunkZ, int salt, double amplitude)
            => 1 + amplitude * (2 * ChunkNoise(seed, chunkX, chunkZ, salt) - 1);
        static readonly double clusterMean = ComputeClusterMean();
        static double ComputeClusterMean()
        {
            // Deterministic estimate of E[n^4] for the lattice noise (independent of seed by construction).
            double sum = 0; int n = 0;
            for (int z = 0; z < ClusterMeanSampleSide; z++) for (int x = 0; x < ClusterMeanSampleSide; x++) { double v = ChunkNoise(ClusterMeanSeed, x, z, ClusterMeanSalt); v *= v; sum += v * v; n++; }
            return sum / n;
        }
        /// <summary>
        /// Clustered texture with mean 1 for ores that vanilla generated with a sparse noise map: a 0.3 floor
        /// everywhere and broad patches several times richer, so local prospecting still matters.
        /// </summary>
        public static double ClusteredTexture(long seed, int chunkX, int chunkZ, int salt)
        {
            double v = ChunkNoise(seed, chunkX, chunkZ, salt); v *= v;
            return ClusterTextureFloor + ClusterTextureWeight * (v * v) / clusterMean;
        }

        /// <summary>Rules v3: at this evidence and above a deposit fills any rock it meets (known districts; see SimilarHost).</summary>
        public const double LensHeat = .6;

        /// <summary>
        /// The provider host to borrow an ore block from for a rock that isn't one of its hosts (rules v3, "fill any rock"):
        /// the rock itself if it is a host, else the first host from the rock's family list (carbonates take chalk, granite
        /// basement the nearest igneous rock, ...), else the first host. Rock and host codes are the variant part
        /// ("limestone" for rock-limestone). Null when there are no hosts.
        /// </summary>
        public static string SimilarHost(string rock, IReadOnlyList<string> hosts)
        {
            if (hosts == null || hosts.Count == 0) return null;
            if (rock != null && hosts.Contains(rock)) return rock;
            if (rock != null && SimilarRocks.TryGetValue(rock, out var near))
                foreach (string r in near) if (hosts.Contains(r)) return r;
            return hosts[0];
        }
        static readonly Dictionary<string, string[]> SimilarRocks = new(StringComparer.Ordinal)
        {
            // sedimentary
            ["limestone"] = new[] { "chalk", "dolostone", "marble", "claystone", "shale", "sandstone" },
            ["dolostone"] = new[] { "limestone", "chalk", "marble", "claystone", "shale", "sandstone" },
            ["chalk"] = new[] { "limestone", "dolostone", "claystone", "shale", "sandstone" },
            ["chert"] = new[] { "chalk", "limestone", "sandstone", "shale" },
            ["claystone"] = new[] { "shale", "sandstone", "conglomerate", "chalk" },
            ["shale"] = new[] { "claystone", "sandstone", "slate", "conglomerate" },
            ["sandstone"] = new[] { "conglomerate", "shale", "claystone", "chert" },
            ["conglomerate"] = new[] { "sandstone", "shale", "claystone" },
            // metamorphic
            ["marble"] = new[] { "limestone", "chalk", "dolostone", "slate", "phyllite" },
            ["slate"] = new[] { "phyllite", "shale", "schist", "claystone" },
            ["phyllite"] = new[] { "slate", "schist", "shale" },
            ["schist"] = new[] { "phyllite", "slate", "gneiss", "granite" },
            ["gneiss"] = new[] { "granite", "schist", "phyllite", "slate" },
            ["quartzite"] = new[] { "sandstone", "chert", "granite" },
            // igneous and volcanic
            ["granite"] = new[] { "gneiss", "andesite", "diorite", "basalt", "peridotite" },
            ["diorite"] = new[] { "granite", "andesite", "basalt" },
            ["andesite"] = new[] { "basalt", "granite", "diorite" },
            ["basalt"] = new[] { "andesite", "peridotite", "granite" },
            ["peridotite"] = new[] { "basalt", "kimberlite", "andesite" },
            ["kimberlite"] = new[] { "peridotite", "basalt", "suevite" },
            ["suevite"] = new[] { "kimberlite", "basalt", "andesite" },
            ["obsidian"] = new[] { "basalt", "andesite" },
        };

        /// <summary>Value noise on a square lattice of <paramref name="cell"/> blocks, smoothstep-interpolated: 0..1, continuous.</summary>
        public static double BlockNoise(long seed, int x, int z, int cell, int salt)
            => LatticeNoise(seed, x, z, cell, NoiseDomainBlock, salt);

        /// <summary>One bed of a <see cref="BedSet"/>: depth of its top below the surface (blocks) and how far it swings around
        /// that, its greatest thickness, and the deposit code whose ore blocks it is made of.</summary>
        public sealed record BedSpec(int Depth, int Swing, int MaxThickness, string Code);
        /// <summary>
        /// Stratiform ore bodies under a district (rules v3): where the evidence of <see cref="Layer"/> goes from
        /// <see cref="From"/> (none) to <see cref="To"/> (full), each bed covers up to Cover of the ground in patches of about
        /// <see cref="PatchCell"/> blocks.
        /// </summary>
        public sealed record BedSet(string Name, string Layer, double From, double To, double Cover, int PatchCell, int Salt, BedSpec[] Beds);
        /// <summary>A bed at a column: depth of its top below the surface, thickness (blocks), index into BedSet.Beds.</summary>
        public readonly record struct Bed(int Depth, int Thickness, int Index);
        public const int MaxBeds = 3;

        /// <summary>
        /// Coal measures: continuous seams under the coal basins, by default from coal evidence .45 (none) to .75 (full: Upper
        /// Silesia, Yorkshire and the Appalachians; the Ruhr and South Wales about .9 strength). Two bituminous seams 2-10 and
        /// about 22 blocks down, anthracite about 40 down; 1-4 blocks thick, each covering 75-94% of a full basin.
        /// </summary>
        public static readonly BedSet CoalMeasures = new("coal measures", "C_coal", DistrictRamp("C_coal").From, DistrictRamp("C_coal").To, .75, 96, 9100, new[]
        {
            new BedSpec(6, 4, 4, "bituminouscoal"), new BedSpec(22, 6, 4, "bituminouscoal"), new BedSpec(40, 8, 4, "anthracite"),
        });
        /// <summary>
        /// Iron formations: large separate ore bodies in the great iron districts, by default from iron evidence .55 (none) to .85
        /// (full: Kiruna, Krivoy Rog, Lorraine, Carajás, Erzberg). A weathered limonite cap 2-8 blocks down (up to 3 thick),
        /// hematite about 18 down (up to 6), magnetite about 36 down (up to 8); lenses a few hundred blocks across, each a
        /// hundred or more vanilla iron deposits, enough for many players.
        /// </summary>
        public static readonly BedSet IronFormations = new("iron formations", "Fe", DistrictRamp("Fe").From, DistrictRamp("Fe").To, .45, 192, 9400, new[]
        {
            new BedSpec(5, 3, 3, "limonite"), new BedSpec(18, 5, 6, "hematite"), new BedSpec(36, 6, 8, "magnetite"),
        });

        /// <summary>
        /// Rich districts of any other resource: by default from evidence .7 (none) to .9 (full; known deposits sit at .85-.95 in the
        /// data), one bed of large lenses of the resource's main deposit, 2-5 blocks thick at about its usual depth.
        /// </summary>
        public static BedSet District(string layer, string code, int depth)
            => new(layer + " district", layer, DistrictRamp(layer).From, DistrictRamp(layer).To, DistrictCover, DistrictPatchCell, DistrictSalt + (RegionalOreCatalog.StableCode(layer) & DistrictSaltMask) * DistrictSaltStride,
                new[] { new BedSpec(Math.Clamp(depth, DistrictMinimumDepth, DistrictMaximumDepth), DistrictDepthSwing, DistrictThickness, code) });

        /// <summary>Built-in district ramps (evidence from none to full ore bodies); Ores.Resources.&lt;code&gt;.DistrictFrom
        /// and DistrictTo replace them.</summary>
        public static (double From, double To) DistrictRamp(string layer) => layer switch
        {
            "C_coal" => (.45, .75),
            "Fe" => (.55, .85),
            _ => (.7, .9),
        };
        /// <summary>Greatest richness of a set's ore bodies from the settings (family setting x per-resource Richness).</summary>
        public const double MaxRichness = 3;

        /// <summary>How much of a district a place is (0..1), from the evidence of the set's layer.</summary>
        public static double BedStrength(BedSet set, double heat) => Smooth(Math.Clamp((heat - set.From) / (set.To - set.From), 0, 1));

        /// <summary>
        /// The beds of a set at a column, a pure function of the position, the district strength (BedStrength) and the
        /// richness (the set's Ores setting x the world's deposit rate). Each bed is present where its patch noise is below
        /// the cover, pinching out at a patch's edge instead of ending in a wall; thickness grows with the strength.
        /// Returns the number written to <paramref name="beds"/>.
        /// </summary>
        public static int BedsAt(BedSet set, long seed, int x, int z, double strength, double richness, Span<Bed> beds)
        {
            if (!(strength > 0) || !(richness > 0)) return 0;
            int n = 0;
            double cover = Math.Min(BedCoverCap, set.Cover * strength * Math.Min(1, richness));
            for (int k = 0; k < set.Beds.Length && n < beds.Length; k++)
            {
                var spec = set.Beds[k];
                double presence = BlockNoise(seed, x, z, set.PatchCell, set.Salt + k);
                if (presence >= cover) continue;
                double edge = Math.Min(1, (cover - presence) / BedEdgeWidth);
                double t = spec.MaxThickness / BedThicknessDivisor * (1 + BedStrengthMultiplier * strength) * (BedThicknessFloor + BedThicknessNoiseWeight * BlockNoise(seed, x, z, BedThicknessNoiseCell, set.Salt + BedThicknessSaltOffset + k)) * Math.Max(1, richness) * edge;
                int thick = Math.Clamp((int)Math.Round(t), 0, (int)Math.Ceiling(spec.MaxThickness * Math.Max(1, richness)));
                if (thick < 1) continue;
                int depth = Math.Max(BedMinimumDepth, spec.Depth + (int)Math.Round(spec.Swing * (BedStrengthMultiplier * BlockNoise(seed, x, z, BedDepthNoiseCell, set.Salt + BedDepthSaltOffset + k) - 1)));
                beds[n++] = new Bed(depth, thick, k);
            }
            return n;
        }

        /// <summary>
        /// Edge value of a seeded ellipse column, using vanilla's DiscDepositGenerator shape: distortion noise in 0..1
        /// (vanilla's NormalizedSimplexNoise at x/3, z/3) subtracts up to 0.2 for radius above 3.
        /// </summary>
        public static double DiscEdge(int dx, int dz, int rx, int rz, int radius, double distortion)
            => 1 - (radius > 3 ? distortion * .2 : 0) - ((double)dx * dx / ((double)rx * rx) + (double)dz * dz / ((double)rz * rz));
        /// <summary>Thickness taper used by vanilla and Earth discs.</summary>
        public static double Taper(double edge) => Math.Clamp(edge * 2 - .2, 0, 1);
    }
}
