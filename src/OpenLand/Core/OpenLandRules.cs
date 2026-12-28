using System;

namespace EarthMap.Core
{
    /// <summary>
    /// Forest rules 1 (EA-0231, decision 0112): where the forest stands in a world some five centuries after people vanished
    /// (Tobias: "over five centuries"), from nature alone, one rule everywhere and no vanilla forest noise. Almost all of it
    /// would be dense forest; the open land comes from what keeps land open without people, made generous for play (the
    /// author, 26 November 2026: "We want forest look more realistic but same time leave enough open spaces for gameplay";
    /// "Nature only, but we need to be generous with River and Grazed meadows. And Fire."). Untouched forest is closed (the
    /// forest map is the climate's potential x <see cref="Closed"/>); each tree try is kept by its column's class
    /// (<see cref="TreeFactor"/>), which <see cref="OpenLandField"/> works out:
    /// <list type="bullet">
    /// <item>river meadows on floodplains and the floors of the brooks' valleys and ravines (<see cref="IsRiverMeadow"/>,
    /// <see cref="IsStreamMeadow"/>): floods, ice, beavers and grazers on the best forage;</item>
    /// <item>meadows wild grazers keep open (aurochs, bison, horses, deer) on the low ground by the water up to a height above
    /// it, and in belts along the old roads,
    /// as wide as the forage lets them graze (<see cref="GrazedShare"/>, <see cref="FillHeight"/>);</item>
    /// <item>steppe where fire keeps grassland open (the fire regime's share), the forest left standing as groves on ravines,
    /// valley sides, floodplains and sand (<see cref="GroveSuitability"/>);</item>
    /// <item>natural fire by how dry the forest gets in summer and what it is made of (<see cref="SummerDryness"/>,
    /// <see cref="FuelOf"/>), run by the summer's wind and stopped by rivers (<see cref="NaturalFire"/>): fresh burns, young
    /// thickets, stands thinned by ground fire;</item>
    /// <item>windthrow gaps in standing forest (<see cref="GapShare"/>, none for now).</item>
    /// </list>
    /// Three Earth-tab settings scale the meadows along rivers, the grazed meadows and the fires (100 % = these rules).
    /// The farmland of 1318 (HYDE 3.2.1) decided the open land in the first build (25-26 November 2026) and was dropped:
    /// "our date is kind of 500 after 1300 and people are gone. So farmland should not matter" (the author, 26 November).
    /// </summary>
    public static class OpenLandRules
    {
        /// <summary>EarthParams.ForestRules of new worlds.</summary>
        public const int RulesVersion = 1;

        // ------------------------------------------------------------------ the forest map and the classes

        /// <summary>Forest map of untouched forest: the climate's potential before the fire regime's cut
        /// (TerrainModel.ForestPotentialBeforeFire) x this, so a potential of 0.8 and more is vanilla's densest (255) and keeps
        /// every one of vanilla's tree tries (it keeps a try with the square of the map's share); lower potentials (the tree
        /// line, dry land) keep fewer. At 220 untouched boreal forest kept only half its tries and looked thin (the bench of
        /// 25 November 2026); the headless check of 26 November 2026 (1:100, the same build at 220 and 320): central Finland
        /// 1.2 and 1.9 trees per 100 blocks², the Lena taiga 1.6 and 2.4, the Wetterau 0.7 and 1.1.</summary>
        public const double Closed = 320;

        /// <summary>
        /// The Earth tab's "Forest pattern" (EarthParams.ForestPattern): <see cref="PatternNature"/> (0, the default and every
        /// world before it) is this file's open land from nature; <see cref="PatternVanilla"/> (1) keeps vanilla's forest noise
        /// as the pattern of forest and clearings, with Earth's fixes (<see cref="VanillaPattern"/>). The author, 28 November
        /// 2026: "To get regular vanilla forest with fixes we need."
        /// </summary>
        public const int PatternNature = 0, PatternVanilla = 1;

        /// <summary>
        /// The forest map's value (0..255) under the vanilla pattern: vanilla's own value x the climate's forest potential
        /// (TerrainModel.ForestPotential, with the fire regime's cut, so steppe stays open) x <see cref="Closed"/>, so vanilla's
        /// densest noise is vanilla's densest forest where the climate grows full forest (a potential of 0.8 and up), thinner
        /// toward the tree line and dry land, none in desert and tundra, and vanilla's clearings stay open. Earth 2.2.0 wrote
        /// potential x (110 + 0.6 x vanilla): its 110 filled vanilla's clearings with forest and its top kept half the tries of
        /// boreal forest. Every try vanilla keeps is kept; the tree pick, its sizes and the height to first branches apply.
        /// </summary>
        public static int VanillaPattern(double potential, int vanilla)
            => (int)Math.Clamp(Math.Max(0, potential) * Closed * Math.Clamp(vanilla, 0, 255) / 255.0, 0, 255);
        /// <summary>Forest byte factors (on closed forest's) of the classes: scattered trees on open land, fresh burns (a few
        /// saplings, dead trees standing), the dense thicket after a crown fire, a stand thinned by a ground fire (the old trees
        /// live, no undergrowth).</summary>
        public const double OpenTrees = 0.14, BurnTrees = 0.23, Thicket = 0.95, GroundFire = 0.6;

        // ------------------------------------------------------------------ the Earth tab: branch height; tree size
        // No tree density setting: trees stand at vanilla's own random places and number of tries, and the closed forest keeps
        // every try (Closed), as vanilla's densest forest does. The thin forest of 2.2.0 came from a map that kept
        // half the tries. The author, 26 November 2026: "keep random" (after an even grid of trees differed from random tries at
        // the same density only in its lack of trunks within 3 blocks of each other), then "If we get vanilla density then we
        // don't need more dense" (a Tree density slider of 100-300 % was dropped the same day).

        /// <summary>"Height to first branches" (%): the share of each forest tree's height clear of leaves. The tree grows as its
        /// generator makes it, then the leaves below that height within <see cref="CrownBaseRadius"/> of the trunk are taken off
        /// (the self-pruned crown base of a dense stand), so you pass below full crowns. The author: "branchStart is most
        /// important to clear passage"; a default of "50% or 40%". (First built as a higher branchStart, vanilla's share of the
        /// trunk below the first branch: that shortened the crowns, not lifted them; the headless check of 25 November 2026
        /// had half the canopy from above, central Finland 13 % against 26 %.)</summary>
        public const int BranchRaiseMax = 80, BranchRaiseDefault = 40;
        /// <summary>Blocks around the trunk whose leaves the crown base clears (wider than most crowns' lowest branches).</summary>
        public const int CrownBaseRadius = 6;
        /// <summary>Trees lower than this (blocks) keep their leaves: young trees and shrub-sized ones.</summary>
        public const int CrownBaseMinHeight = 5;

        /// <summary>The domain of our Trees mod's generators.</summary>
        public const string ShapedTrees = "trees";

        /// <summary>Whether a tree of this generator domain gets its lowest leaves taken off (EA-0486). Not those of our Trees mod: they are
        /// ready shapes with bare trunks of their own, and an old fir on open land lost 31 % of its leaves at 40 %. The same in every world, without a rules
        /// number: new land of a world that has that mod differs only in those leaves, and the mod wasn't published before.</summary>
        public static bool RaisesBranches(string generatorDomain, int percent) => percent > 0 && generatorDomain != ShapedTrees;

        /// <summary>Blocks above the ground a tree of <paramref name="treeHeight"/> blocks stands clear of leaves.</summary>
        public static int ClearHeight(int treeHeight, int percent)
            => treeHeight < CrownBaseMinHeight || percent <= 0 ? 0 : (int)Math.Round(treeHeight * Math.Clamp(percent, 0, BranchRaiseMax) / 100.0);

        /// <summary>Forest rules 1's tree size from the site's productivity (0..1): at most 15 % smaller on the poorest sites.
        /// Site rules 1 (Earth 2.0) had made trees up to half their size there, shorter than in Earth 1.0, where no site counted.</summary>
        public static float SizeFromProductivity(float productivity) => 0.85f + 0.15f * Math.Clamp(float.IsFinite(productivity) ? productivity : 1f, 0f, 1f);

        /// <summary>"Meadows along rivers", "Grazed meadows" and "Forest fires" (%): each scales its rule (100 = as set here,
        /// 0 = none), a slider from 0 to <see cref="NatureMax"/>.</summary>
        public const int NatureMax = 300, NatureDefault = 100;
        /// <summary>A world's saved setting (EarthParams.RiverMeadows and the rest) from the tab's percent: -1 for none, so that
        /// 0 keeps meaning "not set".</summary>
        public static int StoredSetting(int percent) => percent <= 0 ? -1 : Math.Min(percent, NatureMax);
        /// <summary>The percent a saved setting stands for: 0 (not set) is the default, -1 none.</summary>
        public static int SettingPercent(int stored) => ReadSetting(stored, NatureDefault, NatureMax);
        /// <summary>A saved setting read back: 0 (not set) is the fallback, a negative value 0, and a positive one itself, no
        /// more than the maximum when there is one.</summary>
        static int ReadSetting(int stored, int fallback, int? maximum)
            => stored == 0 ? fallback : stored < 0 ? 0 : maximum is int most ? Math.Min(stored, most) : stored;

        /// <summary>Column classes.</summary>
        public const byte Water = 0, ClosedForest = 1, Steppe = 2, GrazedMeadow = 3, RiverMeadow = 4, FreshBurn = 5,
            WindthrowGap = 6, YoungThicket = 7, GroundFireThinned = 8, ValleyMeadow = 9;
        public static readonly string[] ClassNames = { "water", "closed forest", "steppe, kept open by fire and grazers",
            "meadow kept open by grazers", "river meadow (floodplain)", "fresh burn (under 10 years)", "windthrow gap",
            "young thicket after a crown fire", "stand thinned by a ground fire", "valley floor along a brook, open" };

        /// <summary>The share of a tree try kept on a column of this class (the forest map is the closed forest's): the square
        /// of its forest byte factor, as vanilla keeps a try with the square of the forest map.</summary>
        public static double TreeFactor(byte cls)
        {
            double f = cls switch
            {
                ClosedForest => 1,
                Steppe or GrazedMeadow or RiverMeadow or ValleyMeadow => OpenTrees,
                FreshBurn or WindthrowGap => BurnTrees,
                YoungThicket => Thicket,
                GroundFireThinned => GroundFire,
                _ => 0,
            };
            return f * f;
        }

        /// <summary>What the forest density is multiplied with where this share of the tree tries is kept (EA-0345): its
        /// square root, as vanilla keeps a try with the square of the density.</summary>
        public static double DensityFactor(double treeKeep) => Math.Sqrt(treeKeep);

        // ------------------------------------------------------------------ the site

        /// <summary>Radius (m) of the drainage base and the relief around a place (Earth's water table reads 1,500 m too).</summary>
        public const double DrainageRadiusMetres = 1500;
        /// <summary>Radius (m) of the mean ground a hollow is measured against.</summary>
        public const double HollowRadiusMetres = 400;
        /// <summary>Height above the drainage base (m) over which ground no longer counts as low.</summary>
        public const double LowHand = 8;

        /// <summary>Forage 0..1: how much grazers find (soil richness x summer warmth x moisture, more on low ground).</summary>
        public static double Forage(double poorSoil, double grassSoil, double warmMonth, double aridity, double low)
        {
            double rich = Math.Clamp(1 - 0.8 * poorSoil + 0.4 * grassSoil, 0, 1);
            double warm = Geo.SmoothStep((warmMonth - 8) / 10);
            double moist = Geo.SmoothStep(((double.IsFinite(aridity) ? aridity : 1) - 0.2) / 0.5);
            return Math.Clamp(rich * warm * moist + 0.35 * low * warm, 0, 1);
        }

        /// <summary>Wetness 0..1 of low ground: wet soils, or cold ground (permafrost holds the water up: Siberia's open stream
        /// lines).</summary>
        public static double Wetness(double wetSoil, double meanTemperature) => Math.Max(wetSoil, Geo.SmoothStep((-2 - meanTemperature) / 8));

        /// <summary>0..1: how low a place lies above its drainage base.</summary>
        public static double Low(double hand) => double.IsFinite(hand) ? 1 - Geo.SmoothStep(hand / LowHand) : 0;

        // ------------------------------------------------------------------ meadows along rivers and in valleys

        /// <summary>The floodplain: up to this height (m) above the nearest river's water, wider where forage (warm, rich lowland)
        /// and wetness are high; measured from the river, so it holds on flat plains too, and the surface model's canopy
        /// (15-25 m) keeps forest standing on a floodplain where it stands today. Generous (the author, 26 November 2026: "all
        /// lowland rivers could get wider meadows at least in more temperate climate").</summary>
        public static double FloodplainHeight(double forage, double wet) => 2 + 6 * forage + 4 * wet;
        /// <summary>The floodplain narrows to nothing this far (m) from the river (on a flat plain the height alone would open
        /// the whole radius); the drainage window's radius is the most it can reach.</summary>
        public const double FloodplainReachMetres = 1500;
        /// <summary>Share of a floodplain left as groves of alder, willow and oak (a patch field).</summary>
        public const double FloodplainGroves = 0.2;
        /// <summary>Forest stands to the water on lake and sea shores: the brooks' valley floors from nothing at the shore to
        /// full this far (m) from still water, unless a river is as near.</summary>
        public const double ShoreMetres = 400;

        // Valley floors along brooks (27 November 2026; before, the open bottoms of hollows deeper than a share of the relief
        // around them, which fired in scattered spots, not along valleys: the author found "ravine clearings looks non
        // existent"). Water is traced over the terrain (OpenLandField): the brooks are the lines it gathers into, the small
        // rivers and streams a world draws no water for at its scale, and their floors follow the valleys and ravines.

        /// <summary>Catchment (km2) from which a brook keeps an open floor along it.</summary>
        public const double StreamCatchmentKm2 = 4;
        /// <summary>How far upstream (m) the water is traced around a tile: about a brook's length at
        /// <see cref="StreamCatchmentKm2"/>, so its line is the same whichever tile works it out.</summary>
        public const double StreamContextMetres = 3000;
        /// <summary>Half-width (m) of a brook's open floor at <see cref="StreamCatchmentKm2"/>, growing with the root of its
        /// catchment up to the second (a small river's valley).</summary>
        public const double StreamFloorMetres = 100, StreamFloorMaxMetres = 500;
        /// <summary>The floor stays open to this height (m) above its brook: floods and beaver ponds reach higher on rich, wet
        /// ground.</summary>
        public static double StreamFloorHeight(double forage, double wet) => 1.5 + 3 * forage + 2 * wet;
        /// <summary>Share of a brook's course in forest (alder carr, a stretch the beavers left long ago): a patch field along it,
        /// in stretches about <see cref="StreamStretchMetres"/> long.</summary>
        public const double StreamForested = 0.3, StreamStretchMetres = 1500;

        /// <summary>Whether a column is the open floor of a brook's valley: within its floor's half-width along the path the water
        /// takes to the brook and its floor height above it, not on lake and sea shores. <paramref name="scale"/> is the
        /// "Meadows along rivers" setting / 100 (it scales the width and the height); <paramref name="edge"/> 0..1 frays the
        /// edges.</summary>
        public static bool IsStreamMeadow(double forage, double wet, double streamHand, double streamMetres, double catchmentKm2,
            double riverMetres, double stillMetres, double scale, double edge)
        {
            if (!(scale > 0) || !double.IsFinite(streamHand) || !(catchmentKm2 >= StreamCatchmentKm2)) return false;
            double shore = riverMetres <= stillMetres ? 1 : Geo.SmoothStep(stillMetres / ShoreMetres);
            if (shore <= 0.5) return false;
            double width = Math.Min(StreamFloorMaxMetres, StreamFloorMetres * Math.Sqrt(catchmentKm2 / StreamCatchmentKm2)) * scale * (0.75 + 0.5 * edge);
            return streamMetres <= width && streamHand <= StreamFloorHeight(forage, wet) * scale;
        }

        /// <summary>Whether a column is a river meadow: on the floodplain of the nearest river. <paramref name="scale"/> is the
        /// "Meadows along rivers" setting / 100 (it scales the height and, under 1, the reach); <paramref name="edge"/> 0..1
        /// frays the edges.</summary>
        public static bool IsRiverMeadow(double forage, double wet, double handRiver, double riverMetres, double scale, double edge)
        {
            if (!(scale > 0) || !double.IsFinite(handRiver)) return false;
            double reach = FloodplainReachMetres * Math.Min(1, scale);
            double h = FloodplainHeight(forage, wet) * scale * (1 - Geo.SmoothStep(riverMetres / reach));
            return handRiver < h + 1.5 * (edge - 0.5);
        }

        // ------------------------------------------------------------------ meadows grazers keep open

        /// <summary>The most of the land grazers keep open, on the richest forage (at 100 %).</summary>
        public const double GrazedMax = 0.35;
        /// <summary>Share of a grazed meadow left as groves (wood pasture: a patch field).</summary>
        public const double MeadowGroves = 0.12;

        /// <summary>The share of the land wild grazers keep open (0..1): more on richer forage (soil, summer warmth, moisture,
        /// without the low-ground bonus, so it is a landscape's share), fewer grazers where long deep-frozen winters starve them
        /// (<see cref="GrazerWinter"/>); <paramref name="scale"/> is the "Grazed meadows" setting / 100.</summary>
        public static double GrazedShare(double landForage, double coldMonth, double scale)
            => Math.Clamp(GrazedMax * Math.Max(0, scale) * Geo.SmoothStep((landForage - 0.2) / 0.7) * GrazerWinter(coldMonth), 0, 0.9);
        /// <summary>0..1: how many large grazers the winter lets live (snow and frost are what limit aurochs, bison and horses in
        /// the north): all down to a coldest month of -8 °C (the Baltics, Belarus, Moscow), none below -25 °C (the Lena taiga,
        /// where the summer's forage alone would open a third of the land). The winter here limits the grazers, not the fire.</summary>
        public static double GrazerWinter(double coldMonth) => double.IsFinite(coldMonth) ? Geo.SmoothStep((coldMonth + 25) / 17) : 1;

        /// <summary>The grazed meadows beyond the steppe: where fire already keeps <c>1 - groveShare</c> of the land open as steppe,
        /// grazers use that first, so only what is left of their share opens forest.</summary>
        public static double GrazedBeyondSteppe(double grazedShare, double groveShare) => Math.Max(0, grazedShare - (1 - Math.Clamp(groveShare, 0, 1)));

        // Where the grazers keep it open: the low ground by the water they drink at, and along the old roads they walk.
        // The author on forest.3 (28 November 2026): "still free areas are too small and fragmented. Around rivers and roads
        // my mind more open meadows"; "Now looks not different that just vanilla noise just better noise". On forest.4, whose
        // meadows were belts a distance wide along the water: they "looks mainly as offsets to water"; then, on the proposal
        // of meadows filling the low ground, "make proposal. but fill height should be configurable imo", and on its range
        // "km does not work my mind as different scales would mean different blocks. unlimited range my mind also needed. 10m
        // height could be default for now - but keeping slider". So the meadows fill the floodplains, terraces and flat
        // valley floors up to a height above the water the land drains to: a broad valley opens wide and a gorge not at all,
        // the forest comes down to the water where the bank is steep, and the edge follows the land. Larger where herds
        // gather (a brook's mouth, two brooks joining, a ford), groves on rises and poor soil; a range in blocks tapers the
        // height to nothing far along the drainage, so a flat plain keeps forest between its waters.

        /// <summary>Along the old roads grazers keep a belt this wide at full grazing (m, and never under so many blocks so it
        /// reads at any scale), times how hard the place is grazed (<see cref="GrazingStrength"/>).</summary>
        public const double GrazedRoadMetres = 450, GrazedRoadBlocks = 24;
        /// <summary>Herds' ranges: stretches grazed harder or lighter, about this wide (m, at least so many blocks).</summary>
        public const double HerdMetres = 8000, HerdBlocks = 320;
        /// <summary>How hard the land is grazed (<see cref="GrazedShare"/> beyond the steppe, over <see cref="GrazedMax"/>,
        /// its root): 1 on the richest forage, never over <see cref="GrazedReachMax"/>.</summary>
        public const double GrazedReachMax = 2.5;
        public static double GrazingReach(double grazedBeyondSteppe)
            => Math.Clamp(Math.Sqrt(Math.Max(0, grazedBeyondSteppe) / GrazedMax), 0, GrazedReachMax) * Geo.SmoothStep(grazedBeyondSteppe / FewGrazers);
        /// <summary>Under this share of the land the grazers are too few to keep meadows (faded to it): the root above would
        /// lift a trace of grazing into meadows over the flat terraces of the Lena taiga, whose winters starve them (15 % of a
        /// box at a 10 m fill before the fade, 28 November 2026).</summary>
        public const double FewGrazers = 0.05;
        /// <summary>A fill lower than this (m) opens nothing: under the heights' own detail, where flat valley floors of coarse
        /// heights would open whole terraces on a trace of grazing (the Lena taiga in the offline tests, 28 November 2026).</summary>
        public const double MinFill = 1;

        /// <summary>"Meadow fill height" on the Earth tab (m above the water the land drains to, on the richest flat land by a
        /// river): default and most.</summary>
        public const int FillDefault = 10, FillMax = 20;
        /// <summary>"Meadow range" on the Earth tab (blocks along the drainage from a river, where the fill height is gone):
        /// the default and the stored value for no limit.</summary>
        public const int RangeDefault = 80, RangeUnlimited = -1;
        /// <summary>A world's fill height (m) from its stored setting: 0 not set (the default), -1 none.</summary>
        public static int FillSetting(int stored) => ReadSetting(stored, FillDefault, FillMax);
        /// <summary>A world's meadow range (blocks, 0 for no limit) from its stored setting: 0 not set (the default),
        /// <see cref="RangeUnlimited"/> none.</summary>
        public static int RangeSetting(int stored) => ReadSetting(stored, RangeDefault, null);
        /// <summary>Round the places herds gather the fill rises by up to this factor (x1 + this), fading over about
        /// <see cref="GatherMetres"/> (at least <see cref="GatherBlocks"/> blocks); the range lengthens as much.</summary>
        public const double GatherBoost = 1.5, GatherMetres = 600, GatherBlocks = 24;

        /// <summary>How hard a place is grazed, 0 and up: the grazing's reach, the land's flatness (full to 3°, none from 15°),
        /// the local forage, the herds' range (<paramref name="herd"/> 0..1: stretches grazed harder or lighter), frayed by
        /// <paramref name="edge"/> 0..1.</summary>
        public static double GrazingStrength(double reach, double slopeDegrees, double forage, double herd, double edge)
            => !(reach > 0) ? 0 : reach * (1 - Geo.SmoothStep((slopeDegrees - 3) / 12)) * Math.Clamp(0.5 + forage, 0.5, 1.3)
                * (0.25 + 1.2 * herd) * (0.85 + 0.3 * edge);

        /// <summary>The water's size for its meadows: a brook of 4 km2 half a river's, 400 km2 nearly a river's; rivers and
        /// lakes (infinite catchment) 1.2.</summary>
        public static double WaterSize(double catchmentKm2)
            => double.IsPositiveInfinity(catchmentKm2) ? 1.2 : Math.Clamp(0.35 + 0.25 * Math.Log10(Math.Max(1, catchmentKm2)), 0.35, 1.2);

        /// <summary>How high above the water it drains to (m) the meadow fills a place: the fill setting (m) x how hard it is
        /// grazed x the water's size x the herds' gathering (<paramref name="gather"/> 0..1, 1 at the place).</summary>
        public static double FillHeight(double fillMetres, double strength, double drainKm2, double gather)
            => Math.Max(0, fillMetres) * Math.Max(0, strength) * WaterSize(drainKm2) * (1 + GatherBoost * Math.Clamp(gather, 0, 1));

        /// <summary>The range's taper on the fill height (0..1): 1 - (d/r)2 for a place <paramref name="drainBlocks"/> blocks
        /// along its drainage from the water, the range <paramref name="rangeBlocks"/> (0: no limit, 1) lengthened by the
        /// water's size and the herds' gathering as the height is. Far out only the lowest hollows stay open, so the edge keeps
        /// the land's shape (a cut at the range drew the water's line again on flat land: Livani at 1 km).</summary>
        public static double RangeTaper(double drainBlocks, double rangeBlocks, double drainKm2, double gather)
        {
            if (!(rangeBlocks > 0)) return 1;
            double r = rangeBlocks * WaterSize(drainKm2) * (1 + GatherBoost * Math.Clamp(gather, 0, 1));
            double q = drainBlocks / r;
            return double.IsFinite(q) ? Math.Max(0, 1 - q * q) : 0;
        }

        /// <summary>The share of a filled meadow left as groves: the wood-pasture share, more on rises (a local height over
        /// its surroundings, <paramref name="tpi"/> m) and on poor sandy soil.</summary>
        public static double FillGroves(double tpi, double poorSoil)
            => MeadowGroves + 0.45 * Geo.SmoothStep(((double.IsFinite(tpi) ? tpi : 0) - 1) / 5) + 0.25 * Geo.SmoothStep((poorSoil - 0.4) / 0.4);

        // ------------------------------------------------------------------ steppe and its groves

        /// <summary>The share of the land the forest-steppe keeps wooded: the fire regime's share, raised in dissected land
        /// (fire stops at ravines and steep slopes: the Codrii, Kholodny Yar) by up to half the rest at this relief (m).</summary>
        public static double GroveShare(double fireKept, double relief)
        {
            double k = Math.Clamp(double.IsFinite(fireKept) ? fireKept : 1, 0, 1);
            double hills = double.IsFinite(relief) ? Geo.SmoothStep((relief - 40) / 160) : 0;
            return k + (1 - k) * 0.5 * hills;
        }

        /// <summary>Where the forest-steppe's groves stand first: slopes and ravines (0.30), hollows (0.20), floodplains near a
        /// river (0.20), sand (pine on the river terraces, 0.15) and a grove-sized patch (0.15).</summary>
        public static double GroveSuitability(double slopeDegrees, double tpi, double handRiver, double riverMetres, double poorSoil, double patch)
        {
            double steep = Geo.SmoothStep(slopeDegrees / 10);
            double hollow = double.IsFinite(tpi) ? Geo.SmoothStep(-tpi / 8) : 0;
            double river = double.IsFinite(handRiver) ? (1 - Geo.SmoothStep(handRiver / 8)) * (1 - Geo.SmoothStep(riverMetres / FloodplainReachMetres)) : 0;
            double sand = Geo.SmoothStep((poorSoil - 0.2) / 0.5);
            return 0.30 * steep + 0.20 * hollow + 0.20 * river + 0.15 * sand + 0.15 * patch;
        }

        // ------------------------------------------------------------------ disturbance

        /// <summary>Share of standing forest in windthrow gaps at any time: none for now. Drawn as patches of a noise field
        /// (4 %, 300 m and at least 64 blocks), they kept as few trees as a fresh burn and read in game as small burns in random
        /// spots (the author, 28 November 2026: "fire patches are small and looks random"). Storm blowdowns would come back
        /// as storms make them: on exposed ground and in the storm's track.</summary>
        public const double GapShare = 0;
        /// <summary>Potential below which a place is not forest for fire and gaps.</summary>
        public const double ForestFrom = 0.25;

        /// <summary>How dry the forest gets in summer, 0..1 (the author, 26 November 2026: "how dry forest gets in summer"; not
        /// the winter): the three warmest months' water deficit, their evaporation (about 5.5 mm a month for each °C) against
        /// their rain, a little more in hotter summers. Central Finland about 0.27, the Baltics 0.29, Belarus 0.27, Germany 0.37,
        /// northern France 0.64, the forest-steppe 0.73, Spain 1. Not for closed tropical forest, whose warmest months are not its dry season
        /// (the central Amazon 0.9): <see cref="TropicalForestFire"/> (fire rules 3).</summary>
        public static double SummerDryness(double summerTemperature, double summerRainMonthly)
        {
            if (!double.IsFinite(summerTemperature) || !double.IsFinite(summerRainMonthly)) return 0.3;
            double deficit = 5.5 * Math.Max(0, summerTemperature) - summerRainMonthly;
            double heat = Geo.SmoothStep((summerTemperature - 12) / 12);
            return Geo.SmoothStep((deficit + 30) / 110) * (0.6 + 0.4 * heat);
        }

        /// <summary>How readily each tree group's forest burns, by RegionalTreePicker group (other, fir and spruce, pine, larch,
        /// birch, oak, maple and lime, walnut and the other broad leaves, arid): resin and needle litter burn, shaded broadleaf
        /// litter stays damp and rots fast, so in a usual summer it hardly burns, only in the very dry summers a few times a
        /// century (the author: "broadleaves in typical weather would be less prone but in very dry summers ... still fire
        /// hazard").</summary>
        public static readonly double[] GroupFuel = { 0.3, 0.8, 1.0, 0.9, 0.4, 0.3, 0.1, 0.12, 0.9 };

        /// <summary>A tree mix's fuel 0..1 (<see cref="GroupFuel"/> by its weights), and its spruce-and-fir and larch shares.</summary>
        public static double FuelOf(ReadOnlySpan<float> mix, out double firShare, out double larchShare)
        {
            double sum = 0, fuel = 0;
            firShare = larchShare = 0;
            for (int g = 0; g < mix.Length && g < GroupFuel.Length; g++)
            {
                double w = Math.Max(0, mix[g]);
                sum += w; fuel += w * GroupFuel[g];
            }
            if (sum <= 0) return 0.3;
            firShare = Math.Max(0, mix.Length > 1 ? mix[1] : 0) / sum;
            larchShare = Math.Max(0, mix.Length > 3 ? mix[3] : 0) / sum;
            return fuel / sum;
        }

        /// <summary>Share of the forest burned a year by lightning fires (at 100 %): fuel x dryness; about 0.55 % in
        /// central Finland (a fire every two centuries on the same spot), as much in the Baltics and Belarus, 0.3 % in
        /// Germany's broadleaf forest, 1 % and more in the forest-steppe and the dry south. <paramref name="scale"/> is the
        /// "Forest fires" setting / 100.</summary>
        public static double FireRate(double potential, double fuel, double dryness, double scale)
            => potential > ForestFrom ? Math.Min(0.02, FireBase * Math.Max(0, scale) * fuel * dryness) : 0;
        /// <summary>Fire a year for fuel x dryness 1.</summary>
        public const double FireBase = 0.028;
        /// <summary>Chance a fire is a crown fire (stand-replacing: spruce, fir and larch) rather than a ground fire (pine, the
        /// broad leaves, sand).</summary>
        public static double CrownChance(double firShare, double larchShare, bool sandy)
            => Math.Clamp(0.1 + 2 * firShare + 0.6 * larchShare - (sandy ? 0.3 : 0), 0.05, 0.9);
        /// <summary>The largest fire a stretch of forest carries (km2): large where dry summers meet continuous conifer fuel
        /// (the continental taiga), small in broadleaf forest.</summary>
        public static double LargestFireKm2(double fuel, double dryness) => 50 + 1500 * Geo.SmoothStep((fuel * fuel * dryness - 0.05) / 0.3);
        /// <summary>A crown burn stays open this many years, then a young thicket to <see cref="ThicketYears"/>; a ground fire
        /// thins the stand for <see cref="GroundFireYears"/>.</summary>
        public const double OpenBurnYears = 10, ThicketYears = 35, GroundFireYears = 40;

        /// <summary>The share of tree tries standing forest keeps on average under a steady fire rate (a year's burned share,
        /// <paramref name="rate"/>, a <paramref name="crown"/> share of it crown fires): each stage of the classes at the share
        /// of the forest that burned within its years (fresh burns and young thickets after crown fires, thinned stands after
        /// ground fires), windthrow gaps in the rest (WM-0063: maps at coarse zooms).</summary>
        public static double ExpectedForestKeep(double rate, double crown)
        {
            double r = Math.Max(0, double.IsFinite(rate) ? rate : 0), c = Math.Clamp(double.IsFinite(crown) ? crown : 0, 0, 1);
            double fresh = r * c * OpenBurnYears, thicket = r * c * (ThicketYears - OpenBurnYears), ground = r * (1 - c) * GroundFireYears;
            double burned = fresh + thicket + ground;
            if (burned > 1) { fresh /= burned; thicket /= burned; ground /= burned; burned = 1; }
            return fresh * TreeFactor(FreshBurn) + thicket * TreeFactor(YoungThicket) + ground * TreeFactor(GroundFireThinned)
                + (1 - burned) * (1 - GapShare + GapShare * TreeFactor(WindthrowGap));
        }

        /// <summary>The class a burn of this age leaves (or the class as it is, when the burn has grown out); only forest burns.</summary>
        public static byte AfterFire(byte cls, double age, bool crown)
        {
            if (double.IsNaN(age) || cls != ClosedForest) return cls;
            if (crown) return age < OpenBurnYears ? FreshBurn : age < ThicketYears ? YoungThicket : cls;
            return age < GroundFireYears ? GroundFireThinned : cls;
        }
    }
}
