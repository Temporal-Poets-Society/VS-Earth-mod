namespace EarthMap.Core
{
    // One saved rules family's facts (versioned ones pinned by tests/TerrainRulesTests) and named tuning constants (target.md 20.8).
    /// <summary>Forest rules (EarthParams.ForestRules, OpenLandRules.RulesVersion; EA-0231).</summary>
    public static class ForestFacts
    {
        public const int FireHashSalt = 7301, FireStepJitterSalt = 911;
        public const int FireIgnitionSlot = 0, FireAgeSlot = 1, FireSizeSlot = 2, FireWindTurnSlot = 3;
        public const int FireOffsetXSlot = 4, FireOffsetZSlot = 5, FireIdSlot = 6, FireStretchSlot = 7, FireCrownSlot = 8;
        public const int FireEdgeSalt = 7471, FireFineEdgeSalt = 7473, FireIslandSalt = 7477, FireFineIslandSalt = 7479;
        public const int FireFuelSalt = 7411, FireMediumFuelSalt = 7433, FireFineFuelSalt = 7457;
        public const double FireFineEdgeCellScale = 0.2, FireFineIslandCellScale = 0.4;
        public const double FireMediumFuelScale = 2.3, FireFineFuelScale = 5.1;
        public const double FireIslandWeight = 0.7, FireFineIslandWeight = 0.3;
        public const double FireFuelWeight = 0.55, FireMediumFuelWeight = 0.3, FireFineFuelWeight = 0.15;
        public const double FireFuelPatchStretch = 2.2;

        public const int PatchEdgeSalt = 8201, PatchGroveSalt = 8301, PatchGapSalt = 8401;
        public const int PatchFloodplainGroveSalt = 8501, PatchFillGroveSalt = 8601;
        public const int PatchStreamStretchSalt = 8801, PatchHerdSalt = 8901;
        public const double PatchCoarseWeight = 0.7, PatchFineWeight = 0.3, PatchFineFrequency = 2.7;
        public const double PatchFineOffsetX = 0.37, PatchFineOffsetZ = 0.71;

        public const int FireSeedSalt = 9157, OpenLandSeedSalt = 2318;
        public const double SandyPoorThreshold = 0.5, SteppeKeptThreshold = 0.999;
        public const double DefaultFuel = 0.5, SandPineFuelFactor = 0.85;
        public const double WoodedSpreadBase = 0.3, WoodedSpreadFuelShare = 0.7;
        public const int SummerMonthCount = 3, NorthernSummerFirstMonth = 5, SouthernSummerFirstMonth = 11, MonthsPerYear = 12;
        public const double FireRiverMinimumHalfWidth = 0.5;
        /// <summary>1: forest from the land and the people of 1318 (open farmland on the best land, valley floors and gullies,
        /// natural fire, windthrow gaps) instead of vanilla's forest noise.</summary>
        public static bool OpenLand(int rules) => rules >= 1;
    }
}
