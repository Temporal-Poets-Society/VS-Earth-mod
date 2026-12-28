using System;

namespace EarthMap.Core
{
    /// <summary>Selects background ore behaviour from the saved ore-rules version.</summary>
    public static class OreBackground
    {
        const int RadiusCapBlocks = 64;
        const double ReferenceScaleTolerance = .02;
        const double MinimumRadiusBlocks = .5;
        /// <summary>Saved ore rules at or above this version use catalogue bodies.</summary>
        public const int CatalogueRules = 4;
        /// <summary>Ore rules 5 (EA-0058): the catalogue's cover blankets move by valley search; frozen ground takes placers.</summary>
        public const int ValleyRules = 5;
        /// <summary>Ore rules 6 (fix window F1): a bounded valley search in the placement's depth window, envelopes measured in
        /// the body's own frame, vein sheets leaning by their true depth, vanilla's attempts at their true rate.</summary>
        public const int Rules6 = 6;
        /// <summary>Ore-rules version for new worlds.</summary>
        public const int CurrentRules = Rules6;


        public static bool CatalogueBodies(int rules) => rules >= CatalogueRules;

        /// <summary>Vanilla's expected attempts for a chunk (GenDeposits.GeneratePartial): the whole part, and one more where
        /// NextInt(100) &lt; 100 x the fraction, so a fraction counts as whole percent rounded up.</summary>
        public static double VanillaAttempts(float tries)
        {
            if (!(tries > 0)) return 0;
            int whole = (int)tries;
            float percent = 100f * (tries - whole);
            return whole + Math.Clamp((int)Math.Ceiling(percent), 0, 100) / 100.0;
        }
        /// <summary>Rules 6 (EA-0169): the share of vanilla's attempts to keep so a chunk gets tries x factor x rate attempts,
        /// as in a 256-high world (Earth's sea level is the same at every height), without vanilla's whole-percent rounding.</summary>
        public static double AttemptAcceptance(float triesPerChunk, float factor, float rate, float heightScale)
        {
            double drawn = VanillaAttempts(triesPerChunk * factor * rate * heightScale);
            double wanted = (double)triesPerChunk * factor * rate;
            return drawn > 0 && wanted > 0 ? Math.Min(1, wanted / drawn) : 0;
        }
        /// <summary>Returns heat before catalogue rules or for uncatalogued resources; otherwise zero, preserving the separate class floor.</summary>
        public static double Evidence(int rules, string resource, OreClass cls, double heat, string deposit = null)
            => !CatalogueBodies(rules) || Uncatalogued(resource, cls, deposit) ? heat : 0;
        static bool Uncatalogued(string resource, OreClass cls, string deposit)
            => cls == OreClass.Veins || cls == OreClass.Soil && (resource is "clay" or "peat" || deposit is "earth-bogiron" or "earth-saltflat");
        /// <summary>Scales background radius from the 1:100 reference, clamped to half a block and cap; 1 before catalogue rules.</summary>
        public static double RadiusScale(int rules, double metresPerBlock, double nativeRadius, double cap = RadiusCapBlocks)
        {
            if (!CatalogueBodies(rules) || !(metresPerBlock > 0)) return 1;
            double r = OreScale.ReferenceMetresPerBlock / metresPerBlock;
            // The 1:100 style is about 100.2 m per block north-south; keep its calibration unchanged.
            if (Math.Abs(r - 1) < ReferenceScaleTolerance) return 1;
            if (nativeRadius > 0) r = Math.Clamp(r, MinimumRadiusBlocks / nativeRadius, cap / nativeRadius);
            return r;
        }
    }

    /// <summary>Controls which Earth deposit files load so saved worlds keep their deposit random sequence.</summary>
    public static class EarthDepositSet
    {
        /// <summary>Newest deposit-set version; adding an Earth deposit file requires a new version.</summary>
        public const int Version = 2;
        public const int OresAndGems = 1, PeatBogIronSet = 2;
        /// <summary>Set 1 files; layer deposits are governed separately.</summary>
        public static readonly string[] Files = { "earth:worldgen/deposits/earth-gems.json", "earth:worldgen/deposits/earth-ores.json" };

        /// <summary>Whether a deposit variant read from <paramref name="fromFile"/> stays in a world of set <paramref name="set"/>.</summary>
        public static bool Keeps(string fromFile, int set) => set >= OresAndGems || Array.IndexOf(Files, fromFile) < 0;

        /// <summary>Whether this set enables Earth's bog iron in vanilla peat without ore layers or maps.</summary>
        public static bool PeatBogIron(int set) => set >= PeatBogIronSet;
    }
}
