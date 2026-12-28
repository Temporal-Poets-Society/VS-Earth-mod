using System;

namespace EarthMap.Core
{
    /// <summary>
    /// (EA-0357) Plants of poor, sour ground: heather, gorse, lupine, bilberry, cloudberry. The game keeps them there with a highest fertility
    /// (0.4 or 0.5), but works that out from rain and warmth. Real rain says little about real soil: black earth passed, and the wet
    /// moors of Scotland and Norway did not. The game lays its medium soil from fertility 0.5 (blocklayers.json), so a plant with a limit
    /// at or below that wants soil poorer than medium, and the block Earth really laid answers.
    /// </summary>
    public static class PoorGround
    {
        /// <summary>The fertility from which the game's block layers lay medium soil.</summary>
        public const float MediumLayer = .5f;
        /// <summary>The <c>fertility</c> of the game's medium soil block; low soil has 150, forest floor 120, peat 50.</summary>
        public const int MediumSoil = 200;
        /// <summary>Field horsetail has the game's limit too, but is as much a weed of rich fields as of poor banks: it only loses the limit.</summary>
        const string Horsetail = "game:flower-horsetail-";
        /// <summary>(EA-0489, plant limit rules 2) Plants of poor, sour ground whose mod names no highest fertility: common gorse grows best at pH 4.5 to 5 and hardly on lime
        /// (https://fermanagh.bsbi.org/ulex-europaeus-l, https://research.fs.usda.gov/feis/species-reviews/uleeur), Iceland moss on heaths and mountains.</summary>
        static readonly string[] Unsaid = { "floralzonesmediterraneanregion:flower-ulexeuropaeus-", "floralzonescircumborealregion:fern-cetrariaislandica" };

        /// <summary>Whether a patch's highest fertility stands for the soil, not for the climate.</summary>
        public static bool MeantBy(float maxFertility) => maxFertility <= MediumLayer;

        /// <summary>Whether the plants of a patch with this highest fertility want poor ground; <paramref name="code"/> is its first block's.</summary>
        /// <param name="limitRules">The world's plant limit rules (EarthParams.PlantLimitRules).</param>
        public static bool Wants(float maxFertility, string code, int limitRules = 0)
            => MeantBy(maxFertility) && code?.StartsWith(Horsetail, StringComparison.OrdinalIgnoreCase) != true
                || limitRules >= 2 && SourWillDo(code);

        /// <summary>Whether a plant of poor ground also takes a better soil block where the soil is sour (<see cref="Sour"/>): Galicia's gorse stands on such soil.</summary>
        public static bool SourWillDo(string code) => code != null && Array.Exists(Unsaid, p => code.StartsWith(p, StringComparison.OrdinalIgnoreCase));

        /// <summary>Whether a soil's pH (SoilGrids) is sour enough: Galicia has 5.1, the Campine 5.2, Wales 5.3, Norway's heaths 5.4; Flanders' plain and the land south of Paris 5.8, the Lee valley 6.4.</summary>
        public static bool Sour(double ph) => ph is > 2 and <= 5.5;

        /// <summary>Whether a block is too good a soil for such a plant.</summary>
        public static bool TooRich(int blockFertility) => blockFertility >= MediumSoil;
    }
}
