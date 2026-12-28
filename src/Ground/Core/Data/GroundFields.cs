namespace EarthMap.Core
{
    /// <summary>The field names the ground generator reads from its tiles.</summary>
    public static class GroundFields
    {
        public const string Quaternary = "quaternary_m", Basement = "basement_m", Cover = "cover_unit", Subcrop = "subcrop",
            SubcropLith = "subcrop_lith", Soil = "soil_group", Clay = "clay_pct", Ph = "ph", Seabed = "seabed",
            BasementRock = "basement_rock", Province = "province", Era = "bedrock_era";
        /// <summary>Ice history: "lgm" for last-glacial ice, "older" for older ice only, or another name for never glaciated.</summary>
        public const string Glaciation = "glaciation";
        /// <summary>Mountain-glacier ice history ("lgm" at the reconstructed maximum), separate because rules 1 and 2 read only Glaciation.</summary>
        public const string MountainGlaciation = "mountain_glaciation";
        /// <summary>Patagonian ice history ("lgm" within its last-glacial margin), read by rules 3 where the other glaciation fields have no value.</summary>
        public const string PatagonianGlaciation = "patagonian_glaciation";
        /// <summary>Tasmanian glacial deposits ("older") from Mineral Resources Tasmania, read by rules 3 where the other glaciation fields have no value.</summary>
        public const string TasmanianGlaciation = "tasmanian_glaciation";
        /// <summary>The highest shoreline after the ice age (m above today's sea level; sgu-shoreline-1.egt, SGU's
        /// shore-displacement model over Fennoscandia and the Baltic): below it the ground lay under the sea or an ice lake.
        /// Ground rules 3's ice retreat weighs its clay patches by a place's height above it.</summary>
        public const string Shoreline = "shoreline_m";
    }
}
