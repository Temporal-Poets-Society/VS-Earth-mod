using System;

namespace EarthMap.Core
{
    /// <summary>Raises vanilla fertility on non-arid land using real rainfall and aridity.</summary>
    public static class SoilFertility
    {
        public const int RulesVersion = 3;
        /// <summary>UNEP aridity index boundary between arid and semi-arid land.</summary>
        public const double DryLandAridity = .2;
        /// <summary>0.3 x 255, rounded up: blocklayers.json's minimum for "soil-low-none" subsoil (topsoil needs 0.25).</summary>
        public const int Floor = 77;
        /// <summary>Vanilla's coldest yearly mean for grassed topsoil (blocklayers.json, "soil-low-verysparse").</summary>
        public const double MinTemperature = -10;

        /// <summary>Whether land carries soil; penmanFactor defaults to 1 when unavailable.</summary>
        public static bool HasSoil(double rain, double drySummer, double temperature, double penmanFactor = 1)
            => temperature >= MinTemperature && ClimateSampler.Aridity(rain, drySummer) * Factor(penmanFactor) >= DryLandAridity;

        static double Factor(double penmanFactor) => penmanFactor > 0 ? penmanFactor : 1;

        /// <summary>The dryness index: less is drier, and land under <see cref="DryLandAridity"/> is bare.</summary>
        public static double Index(double rain, double drySummer, double penmanFactor = 1) => ClimateSampler.Aridity(rain, drySummer) * Factor(penmanFactor);

        /// <summary>Whether ground is arid even after a river's green-belt rainfall; no temperature test.</summary>
        public static bool AridGround(double rain, double drySummer, double penmanFactor = 1) => Index(rain, drySummer, penmanFactor) < DryLandAridity;

        /// <summary>The fertility (0..255) the block layers see, from vanilla's own.</summary>
        public static int Apply(int vanilla, double rain, double drySummer, double temperature, double penmanFactor = 1)
            => HasSoil(rain, drySummer, temperature, penmanFactor) ? Math.Max(vanilla, Floor) : vanilla;
    }
}
