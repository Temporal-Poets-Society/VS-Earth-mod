using System;
using System.Collections.Generic;

namespace EarthMap.Core
{
    // TerrainModel, part: ecology: forest and shrub potentials, zone drivers, true temperature, frozen ground, the lapse, and the ecology data EarthWorldGen sets.
    public sealed partial class TerrainModel
    {
        /// <summary>The warmest month's mean (°C) at the ground's real elevation here (the column's own in real-altitude
        /// worlds, else the elevation map's), as the forest potential reads it.</summary>
        public double WarmMonthAtGround(double x, double z)
        {
            var g = TerrainGeoAt(x, z);
            double elev = PotentialElevation(x, z, g);
            return Data.SampleClimate(g.Lat, g.Lon).TWarm - ClimateSampler.Lapse(elev);
        }

        /// <summary>Habitats step 1: the vegetation zones (zones.json) in worlds saved with zone rules; null keeps the single
        /// rain curve of the forest and shrub potentials (older worlds).</summary>
        public ClimateZones Zones;
        /// <summary>Grassland kept open by fire (<see cref="FireRegime"/>) in worlds saved with fire rules and zones; null: the
        /// zones' densities as they are.</summary>
        public FireRegime Fire;
        /// <summary>The soil a place offers plants (<see cref="SoilSiteGrid.Asset"/>): the fire rules and the trees' soil
        /// fit; null when the asset is missing.</summary>
        public SoilSiteGrid Soils;
        /// <summary>The soil's pH at block (x, z) (<see cref="Soils"/>); NaN where no soil is mapped or the asset is missing.</summary>
        public double SoilPhAt(double x, double z) => Soils != null && TerrainGeoAt(x, z) is var g ? Soils.Value(SoilSiteGrid.Ph, g.Lat, g.Lon) : double.NaN;
        /// <summary>GLWD v2 wetlands (<see cref="WetlandGrid.Asset"/>): the trees' wet ground, and with
        /// <see cref="OpenWetlands"/> the open bog and marsh without forest; null when the asset is missing.</summary>
        public WetlandGrid Wetlands;
        /// <summary>0048 soil rules 3: the natural flood of the rivers that keep water through the dry season
        /// (<see cref="FloodplainGrid.Asset"/>), where arid land keeps its topsoil; null when the asset is missing.</summary>
        public FloodplainGrid Floodplains;
        /// <summary>The world's wetland rules are on (EarthParams.WetlandRules): open wetland takes its share of the forest.</summary>
        public bool OpenWetlands;
        /// <summary>The world's pond rules (EarthParams.PondRules): 2 lets vanilla dig no surface ponds; 1 keeps them to the mapped
        /// wetlands (WetlandGrid.PondShare); 0 lets vanilla dig them anywhere Earth's other guards allow (older saves, or
        /// "vanilla"). Ponds in caves are vanilla's in every case.</summary>
        public int PondRules;
        /// <summary>Zone rules 2 (EarthParams.ZoneRules): trees as dense as the forest map says, without vanilla's floor
        /// (<see cref="ClimateZones.TreeKeep"/>); false in older worlds and worlds without zones.</summary>
        public bool NoTreeFloor;
        /// <summary>Forest rules (EarthParams.ForestRules, <see cref="ForestFacts"/>; EA-0231): 1 = the forest map is the
        /// closed forest's and each tree try is kept by its column's class (<see cref="OpenLand"/>); 0 = vanilla's forest
        /// noise thinned by the potential (older worlds, or worlds without zones).</summary>
        public int ForestRules;
        /// <summary>Forest rules 1: the column classes (meadows, steppe and groves, fire, gaps); null otherwise.</summary>
        public OpenLandField OpenLand;

        // ------------------------------------------------------------------ the forest as maps read it (WM-0063)
        // World Map predicts the forest from these four members, by these names (docs/REFLECTION-SURFACE.md), rather than
        // copying Earth's rules: a tree try stands where vanilla keeps it, with the square of the forest map's share
        // (ForestMapValue, interpolated between the map's pixels as vanilla does), and then Earth's tree pick keeps it again
        // (TreeKeep). Worlds without forest rules 1 answer as they generate too (vanilla's value scaled by the potential, and
        // every try kept).

        bool OpenLandOn => ForestFacts.OpenLand(ForestRules) && OpenLand != null;

        /// <summary>The value (0..255) Earth writes into a region's forest map at block (x, z), given vanilla's own value there
        /// (RegionMaps.ForestAndShrubs, which calls this): forest rules 1, the closed forest's map before the fire regime's cut
        /// (vanilla's value is not used), or under the vanilla forest pattern vanilla's value x the forest potential
        /// (<see cref="OpenLandRules.VanillaPattern"/>); before, the forest potential scales vanilla's.</summary>
        public int ForestMapValue(double x, double z, int vanilla)
            => !OpenLandOn ? (int)Math.Clamp(ForestPotential(x, z) * (110 + 0.6 * vanilla), 0, 255)
                : OpenLand.VanillaPattern ? OpenLandRules.VanillaPattern(ForestPotential(x, z), vanilla)
                : (int)Math.Clamp(ForestPotentialBeforeFire(x, z, out _) * OpenLandRules.Closed, 0, 255);

        /// <summary>The share (0..1) of the tree tries vanilla keeps that Earth's tree pick keeps at block (x, z) for the
        /// forest: forest rules 1, its column's class (<see cref="OpenLandField.TreeKeep"/>, which the pick reads); 1 before.
        /// Places the classes of the land around (a few hundred blocks): for a map's fine zooms.</summary>
        public double TreeKeep(double x, double z) => OpenLandOn ? OpenLand.TreeKeep(x, z) : 1;

        /// <summary>The share <see cref="TreeKeep"/> gives on average in the land around block (x, z), from the shares the
        /// classes take there, without placing any (<see cref="OpenLandField.ExpectedTreeKeep"/>): for a map's coarse zooms,
        /// where a texel stands for more land than the classes' samples. 1 without forest rules 1.</summary>
        public double TreeKeepExpected(double x, double z) => OpenLandOn ? OpenLand.ExpectedTreeKeep(x, z) : 1;

        /// <summary>What shapes <see cref="ForestMapValue"/> and <see cref="TreeKeep"/> in this world (the forest rules and
        /// their Earth-tab settings), for a map's cache identity.</summary>
        public string ForestIdentity => OpenLandOn ? OpenLand.Identity : "forest-rules-0";

        /// <summary>The ground's real elevation (m) as the forest and shrub potentials read it: the column's own in
        /// real-altitude worlds, else the elevation map's.</summary>
        internal double PotentialElevation(double x, double z, in EarthGeometry.GeoPos g)
            => LocalAlpineEcology ? Math.Max(MinLandElevation, GetColumn(x, z).Elev) : Math.Max(0, Data.ElevBilinear(g.Lat, g.Lon));

        /// <summary>GLO-90's own height (m) where wetland rules 3 ask for it, in a river delta, for there it is that of the treetops; NaN elsewhere, and
        /// where the world reads the built-in heights, which know no trees.</summary>
        internal double DeltaTreetops(double lat, double lon)
            => Fine != null && Wetlands != null && Wetlands.AsksTreetops(lat, lon) && Fine.TryHeight(lat, lon, out double top) ? top : double.NaN;

        /// <summary>The zone drivers at the ground here (habitats step 1).</summary>
        public ZoneDrivers ZoneDriversAt(double x, double z)
        {
            var g = TerrainGeoAt(x, z);
            return ZoneDrivers.From(Data, g.Lat, g.Lon, ClimateSampler.Lapse(PotentialElevation(x, z, g)));
        }

        /// <summary>
        /// 0..1: how much forest the real climate supports here. With zones (habitats step 1): the zones' forest density by
        /// weight, which already holds the tree line (tundra and forest-tundra) and the dry limit (steppe, desert). Without
        /// (older worlds): trees need a warmest month above ~10 °C and enough moisture (VS rainfall from the aridity).
        /// </summary>
        public double ForestPotential(double x, double z) => Potential(x, z, true, out _);

        /// <summary>Forest rules 1 (EA-0231): the potential without the fire regime's cut, which is what a grove of the
        /// forest-steppe grows at, and the share of the land that cut leaves wooded (<paramref name="fireKept"/>, 1 without a
        /// fire regime or zones). OpenLandField puts that share as groves and the rest as steppe, instead of thin trees
        /// everywhere.</summary>
        public double ForestPotentialBeforeFire(double x, double z, out double fireKept) => Potential(x, z, false, out fireKept);

        /// <summary>(Flood green rules 4) The forest of a dry land river's flood away from its banks: single trees over grass, about a
        /// quarter of the 0.21 of rules 1-3, which was a wood (trees go by its square).</summary>
        const double FloodForest = 0.1;

        double Potential(double x, double z, bool fireCut, out double fireKept)
        {
            fireKept = 1;
            var g = TerrainGeoAt(x, z);
            var cs = Data.SampleClimate(g.Lat, g.Lon);
            double elev = PotentialElevation(x, z, g);
            if (Zones != null)
            {
                var d = ZoneDrivers.From(Data, g.Lat, g.Lon, ClimateSampler.Lapse(elev));
                Zones.Density(d, out double zoneForest, out _);
                // fire keeps the prairie, parkland and forest-steppe open; the river belts below keep their trees
                if (Fire != null)
                {
                    fireKept = Fire.ForestKeptAt(Data, g.Lat, g.Lon, d, ClimateSampler.Lapse(elev));
                    if (fireCut) zoneForest *= fireKept;
                }
                // open bog, marsh and saltmarsh stand without trees; wooded peat and swamp forest keep theirs
                if (OpenWetlands && Wetlands != null) zoneForest *= 1 - Wetlands.OpenShare(g.Lat, g.Lon, elev, DeltaTreetops(g.Lat, g.Lon));
                // scattered trees in the green belt of a river through dry land, not a forest
                if (zoneForest < 0.3) zoneForest = Math.Max(zoneForest, FloodEdge == null ? 0.3 * RiparianWeight(x, z, cs.Rain)
                    : Math.Max(0.3 * RiverBeltWeight(x, z, cs.Rain), FloodForest * FloodWater(x, z, cs.Rain)));
                return zoneForest * (1 - MountainEcology.LooseVolcanicGround(g.Lat, g.Lon, elev));
            }
            double warm = cs.TWarm - ClimateSampler.Lapse(elev);
            double moist = Geo.SmoothStep((cs.Rain - 60) / 80);
            // scattered trees in the green belt of a river through dry land, not a forest
            if (moist < 0.3) moist = Math.Max(moist, 0.3 * RiparianWeight(x, z, cs.Rain));
            if (!LocalAlpineEcology) return moist * Geo.SmoothStep((warm - 8) / 5);
            if (ClimateSampler.HotDesert(cs.Rain, warm,cs.DrySummer)) moist = Math.Min(moist, .03);
            return moist * MountainEcology.TreeSuitability(warm) * (1 - MountainEcology.LooseVolcanicGround(g.Lat, g.Lon, elev));
        }

        /// <summary>
        /// 0..1: how many shrubs the real climate supports here (none in the desert, some in the steppe, full where it's
        /// moist), using the rainfall with the rivers' green belts.
        /// </summary>
        public double ShrubPotential(double x, double z)
        {
            var g = TerrainGeoAt(x, z);
            var cs = Data.SampleClimate(g.Lat, g.Lon);
            if (Zones != null)
            {
                // habitats step 1: the zones' shrub density by weight, more in a river's green belt through dry land
                double elev = PotentialElevation(x, z, g);
                var d = ZoneDrivers.From(Data, g.Lat, g.Lon, ClimateSampler.Lapse(elev));
                Zones.Density(d, out _, out double zoneShrub);
                if (Fire != null) zoneShrub *= 1 - FireRegime.ShrubCut * Fire.OpennessAt(Data, g.Lat, g.Lon, d, ClimateSampler.Lapse(elev));
                zoneShrub = Math.Max(zoneShrub, 0.6 * RiparianWeight(x, z, cs.Rain));
                return zoneShrub * (1 - MountainEcology.LooseVolcanicGround(g.Lat, g.Lon, elev));
            }
            double rain = RiparianRain(x, z, cs.Rain);
            double thermal = 1;
            if (LocalAlpineEcology)
            {
                double elev = Math.Max(MinLandElevation, GetColumn(x, z).Elev);
                thermal = MountainEcology.ShrubSuitability(cs.TWarm - ClimateSampler.Lapse(elev))
                    * (1 - MountainEcology.LooseVolcanicGround(g.Lat, g.Lon, elev));
            }
            return thermal * Geo.SmoothStep((rain - 40) / 60);
        }

        /// <summary>Real yearly mean temperature (°C) at a block, using the real elevation that block height stands for.</summary>
        public double TrueTemperature(double x, double z, double y)
        {
            var g = TerrainGeoAt(x, z);
            var cs = Data.SampleClimate(g.Lat, g.Lon);
            return cs.TMean - ClimateSampler.Lapse(Vertical.Elevation(y));
        }

        /// <summary>
        /// Ground frozen all year at a block: on an ice sheet, or where even the warmest month is below 0 °C at that
        /// height (permafrost). Underground the surface's warmth counts. No springs come out of such rock.
        /// </summary>
        public bool FrozenAllYear(double x, double z, double y)
        {
            var g = TerrainGeoAt(x, z);
            double warm = Data.SampleClimate(g.Lat, g.Lon).TWarm;
            // frozen at y itself is frozen at max(y, Top) too (Elevation only rises with y): most of vanilla's spring attempts
            // are near the build limit, where the climate alone answers without the column
            if (warm - LapseOf(Vertical.Elevation(y), ClimateSampler.NoFloor) < 0) return true;
            var c = GetColumn(x, z);
            if (c.IceBottom <= c.Top) return true;
            return warm - LapseOf(Vertical.Elevation(Math.Max(y, c.Top)), ClimateSampler.NoFloor) < 0;
        }

        /// <summary>Cooling (°C) from sea level up to block height y (<see cref="ClimateSampler.Lapse(double)"/>): TrueTemperature's
        /// rule, and vanilla's altitude adjustment with climate rules v2 (ClimateLapse).</summary>
        public double LapseAt(double y) => Lapse(Vertical, y);

        public static double Lapse(VerticalScale vertical, double y) => ClimateSampler.Lapse(vertical.Elevation(y));

        /// <summary><see cref="ClimateSampler.MinLandElevation"/>.</summary>
        public const double MinLandElevation = ClimateSampler.MinLandElevation;
    }
}
