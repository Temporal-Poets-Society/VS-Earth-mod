namespace EarthMap.Core
{
    // One saved rules family's facts (versioned ones pinned by tests/TerrainRulesTests) and named tuning constants (target.md 20.8).
    /// <summary>Alpine surface rules (EarthParams.AlpineSurfaceRules, MountainEcology.SurfaceVersion; decision 0032). Every
    /// world this build runs has 0 or 2 (decision 0122).</summary>
    public static class AlpineSurfaceFacts
    {
        public const int IceSheetSampleRadius = 1;
        public const double IceSheetSampleSpacing = .05, IceSheetSampleCount = 9.0;
        public const string IceSheetCategory = "glaciation", LastGlacialMaximumStage = "lgm";
        public const int ChunkCentre = 16;
        public const double SnowLineDryTemperature = 0.5, SnowLineWetTemperatureSpan = 2.5;
        public const int SnowLineRainMinimum = 110, SnowLineRainRange = 90;
        /// <summary>The warmest-month temperature (°C, at the column's height) below which snow lies all summer: 0.5 in dry
        /// mountains, rising smoothly to 3 from 110 to 200 rain.</summary>
        public static double SnowLine(double rain)
            => SnowLineDryTemperature + SnowLineWetTemperatureSpan * Geo.SmoothStep((rain - SnowLineRainMinimum) / SnowLineRainRange);
        public const double GlacierCoverThreshold = 0.5, GlacierCoverRange = 0.5;
        public const int GlacierSteepSlopeThreshold = 2, GlacierMinimumDepth = 2, GlacierDepthSpan = 3;
        public const int SoilPocketSalt = 31;
        /// <summary>2: closed turf from the tree line up, scree towards the snow line and in dry mountains (rules 1), and on
        /// the last ice sheets' ground (Scandinavia, Scotland, the Canadian Rockies) turf closing only near the tree line
        /// (global-glaciation.egts).</summary>
        public static bool Turf(int rules) => rules >= 1;
    }
}
