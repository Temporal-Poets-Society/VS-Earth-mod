namespace EarthMap.Core
{
    /// <summary>The kind of country an animal keeps to, read from the trees and shrubs that stand around it.</summary>
    public enum AnimalHabitat { Any, Open, Edge, Forest }

    /// <summary>What a place offers an animal (EA-0346). Temperatures are the ground's own, not sea level's.</summary>
    /// <param name="Region">The WGSRPD region of the land here (<see cref="VanillaFaunaRanges.RegionAt"/>).</param>
    /// <param name="Mean">Yearly mean temperature (°C).</param>
    /// <param name="Warm">Mean temperature of the warmest month (°C); NaN in worlds without altitude limits.</param>
    /// <param name="Rain">Yearly rain on the game's scale (0..255), without a river's green belt.</param>
    /// <param name="Trees">Forest density (0..1) of the trees that stand, not the region map's closed forest.</param>
    /// <param name="Shrubs">Shrub density (0..1), the region map's.</param>
    /// <param name="Living">What the species' ranges read here (decision 0124); null without them.</param>
    /// <param name="Lapse">How much colder the ground is than sea level (°C).</param>
    /// <param name="Feeds">Whether enough grows here for as many animals as the game's temperate land has: no desert, and no land
    /// beyond the tree line.</param>
    public readonly record struct AnimalPlace(double Lat, double Lon, int Region, double Mean, double Warm, double Rain, double Trees = 0, double Shrubs = 0,
        LivingPlace? Living = null, double Lapse = 0, bool Feeds = false)
    {
        /// <summary>Tree density from which land counts as forest. The open classes of the open land keep at most 0.23 (a fresh
        /// burn) and its forest classes at least 0.6 of the closed forest's density (<see cref="OpenLandRules.TreeFactor"/>);
        /// this lies between them, also where the closed forest is itself a little thin.</summary>
        public const double ForestFrom = 0.35;
        /// <summary>Tree or shrub density from which an animal of the forest's edge finds cover: a meadow among closed forest
        /// has trees at 0.14 and passes, bare steppe, desert and tundra do not.</summary>
        public const double CoverFrom = 0.1;

        /// <summary>Whether an animal of this habitat finds it here.</summary>
        public bool Offers(AnimalHabitat habitat) => habitat switch
        {
            AnimalHabitat.Open => Trees < ForestFrom,
            AnimalHabitat.Edge => Trees >= CoverFrom || Shrubs >= CoverFrom,
            AnimalHabitat.Forest => Trees >= ForestFrom,
            _ => true,
        };
    }
}
