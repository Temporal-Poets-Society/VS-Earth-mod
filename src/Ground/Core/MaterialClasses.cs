using System;

namespace EarthMap.Core
{
    /// <summary>Groups ground materials into reference classes, treating frozen materials as thawed and every rock as bedrock.</summary>
    public static class MaterialClasses
    {
        public const string Topsoil = "topsoil", Peat = "peat", Clay = "clay", Silt = "silt", Sand = "sand", Gravel = "gravel",
            Till = "till", Colluvium = "colluvium", Weathered = "weathered", Laterite = "laterite", Calcrete = "calcrete",
            Gypsum = "gypsum", Salt = "salt", Ash = "ash", Ooze = "ooze", Bedrock = "bedrock", Unknown = "unknown";

        public static readonly string[] All = { Topsoil, Peat, Clay, Silt, Sand, Gravel, Till, Colluvium, Weathered, Laterite,
            Calcrete, Gypsum, Salt, Ash, Ooze, Bedrock };

        /// <summary>The class of one of Earth's ground materials (ground-rules-v1.json "materials"); every rock is bedrock.</summary>
        public static string Of(string material) => material switch
        {
            "topsoil" => Topsoil,
            "peat" => Peat,
            "clay-blue" or "clay-red" or "permafrost-clay" or "marl-lake" or "terra-rossa" => Clay,
            "silt" or "loess" or "mud" or "permafrost-silt" => Silt,
            "sand" or "beach-sand" or "carbonate-sand" or "permafrost-sand" => Sand,
            "gravel" or "permafrost-gravel" => Gravel,
            "till-grey" or "till-reddish" or "permafrost-till" => Till,
            "colluvium" => Colluvium,
            "regolith" or "saprolite" or "saprolite-mafic" or "rubble-limestone" => Weathered,
            "laterite" or "ironstone" => Laterite,
            "calcrete" => Calcrete,
            "gypsum-earth" => Gypsum,
            "salt-crust" => Salt,
            "tephra" => Ash,
            "ooze-calcareous" or "ooze-siliceous" => Ooze,
            _ => Bedrock,
        };

        /// <summary>Whether two materials count as the same ground (the same class: frozen or not, red or blue clay).</summary>
        public static bool Same(string a, string b) => string.Equals(Of(a), Of(b), StringComparison.Ordinal);

        /// <summary>Whether a class is loose ground a player digs with a shovel (everything but bedrock).</summary>
        public static bool Loose(string cls) => cls != Bedrock && cls != Unknown && cls != null;

        public static string[] OfAll(string[] materials)
        {
            var r = new string[materials.Length];
            for (int i = 0; i < r.Length; i++) r[i] = Of(materials[i]);
            return r;
        }
    }
}
