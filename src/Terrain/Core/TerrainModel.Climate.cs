using System;
using System.Collections.Generic;

namespace EarthMap.Core
{
    // TerrainModel, part: the climate map: surface, climate pixel, corrections and the rivers' green belts.
    public sealed partial class TerrainModel
    {
        // ------------------------------------------------------------------------------------------ climate

        internal const int RiparianRainThreshold = FloodReach.DryRain, RiparianRainTarget = 145, RiparianBeltBase = 20, RiparianBeltPerStream = 30, RiparianBeltPerHalfWidth = 6, RiparianBeltStart = 8;
        /// <summary>The newest flood green rules (EarthParams.FloodGreenRules).</summary>
        public const int FloodGreenRulesVersion = 5;
        /// <summary>How green a river's natural flood is against its bank (1), and the height (m) under the flood's level over which
        /// its edge eases out: grass and scattered trees and shrubs, less than the belt right by the water.</summary>
        const double FloodGreen = 0.7, FloodEdgeMetres = 1;
        /// <summary>EA-0188 (flood green rules 1): plants follow a dry land river's whole natural flood (<see cref="Floodplains"/>),
        /// where Earth's soil lies, not its belt alone. False: every world made before, and worlds without soil there.</summary>
        public bool GreenFloods;
        /// <summary>EA-0188 (flood green rules 2): tall grass, the months of rain and the trees' ranges ask the flood too.</summary>
        public bool WateredFloods;
        /// <summary>EA-0466 (flood green rules 4): the flood ends in a belt (<see cref="FloodEdge"/>) and has few trees away from the banks
        /// (<see cref="Potential"/>); null in worlds made before.</summary>
        public FloodEdge FloodEdge;
        /// <summary>EA-0449 (lake belt rules 1): the green belt of dry land's fresh lakes; null in worlds made before.</summary>
        public LakeBelt LakeBelt;
        /// <summary>EA-0482 (desert edge rules 1): how a desert's bare ground ends; null in worlds made before, where it ends in one line.</summary>
        public DesertEdge DesertEdge;
        /// <summary>Surface for climate purposes (no detail noise): block height, elevation (m), whether it is water.</summary>
        public void Surface(double lat, double lon, out double y, out double elev, out bool water)
        {
            var s = Data.SampleTerrain(lat, lon);
            if (s.Ocean >= 0.5)
            {
                water = true;
                elev = 0;
                y = SeaLevel;
                return;
            }
            if (s.Lake >= 0.5 && !double.IsNaN(s.LakeLevel))
            {
                water = true;
                elev = s.LakeLevel;
                y = WaterTopY(s.LakeLevel) + 1;
                return;
            }
            water = false;
            elev = s.Elev;
            y = Math.Max(Vertical.Y(elev), double.IsNaN(s.ShoreLevel) ? double.MinValue : WaterTopY(s.ShoreLevel) + 1);
        }

        /// <summary>
        /// The pixel for Vintage Story's climate map: (temperature &lt;&lt; 16) | (rain &lt;&lt; 8) | geologic activity.
        /// Real surface temperature and rainfall, stored so that vanilla's own altitude adjustments (−1 °C per 6.375
        /// blocks, more rain higher up and near sea level) give back the real values at the surface.
        /// </summary>
        public int ClimatePixel(double x, double z, int geologic, float tempMul, float rainMul)
            => Pixel(x, z, geologic, tempMul, rainMul, false);

        /// <summary>
        /// The climate pixel with the surface temperature plus vanilla's own 1 °C per 6.375 blocks, so that vanilla's
        /// adjustment applied at the surface gives the real surface temperature (for readers that apply vanilla's lapse
        /// themselves; tests/VerticalProfileTests; Wmap reads ClimatePixel). The climate map itself stores the sea-level
        /// temperature (climate rules 2, every world this build runs); in worlds 512+ blocks high warm highlands don't fit
        /// this one's byte (decision 0009).
        /// </summary>
        public int ClimatePixelForVanillaLapse(double x, double z, int geologic, float tempMul, float rainMul)
            => Pixel(x, z, geologic, tempMul, rainMul, true);

        int Pixel(double x, double z, int geologic, float tempMul, float rainMul, bool vanillaLapse)
        {
            var g = TerrainGeoAt(x, z);
            var cs = ClimateSampleAt(g.Lat, g.Lon, out double tReal, out double rainReal, out double y);
            rainReal = RiparianRain(x, z, rainReal);
            // the sea-level temperature, which the patched adjustment (ClimateLapse) cools by the real lapse (it fits the byte
            // at any world height); for vanilla's lapse: the surface's, plus vanilla's 1 °C per 6.375 blocks back
            double tStore = vanillaLapse ? tReal + (y - SeaLevel) / 6.375 : cs.TMean;
            // climate rules v3 (decision 0031's test profiles): the real rainfall, which the patched GetRainFall leaves as it is;
            // before: less vanilla's altitude rain, which the byte cuts at 0 on dry high ground (read back as wet)
            double rainStore = !vanillaLapse && Rules.RealRain ? rainReal
                : rainReal - (y - SeaLevel) / 2.0 - 5 * Math.Clamp(8 + SeaLevel - y, 0, 8);
            int temp = Math.Clamp((int)(Math.Clamp((tStore + 20) * 4.25, 0, 255) * tempMul), 0, 255);
            int rain = Math.Clamp((int)Math.Round(rainStore * rainMul), 0, 255);
            // heat under real volcanoes (decision 0057), never enough for vanilla's random hot springs
            geologic = Geothermal.Activity(g.Lat, g.Lon);
            return (temp << 16) | (rain << 8) | (geologic & 0xFF);
        }

        /// <summary>
        /// What vanilla's climate reading at (x, y, z) lacks of the real temperature (climate rules 2, every world this build
        /// runs): vanilla reads the stored sea-level temperature (cut to the byte's -20..40 °C) less the real lapse at y
        /// (ClimateLapse), cut again to -20..40 on the server and -50..40 on the client; the same on both sides once each
        /// side's own cut is undone (no terrain needed).
        /// </summary>
        public double ClimateCorrection(double x, double z, double y)
        {
            var g = TerrainGeoAt(x, z);
            double seaT = Data.SampleClimate(g.Lat, g.Lon).TMean, lapse = LapseAt(y);
            return seaT - lapse - Math.Clamp(Math.Clamp(seaT, -20, 40) - lapse, VanillaFloor, 40);
        }

        /// <summary>Real yearly mean surface temperature (°C), rainfall (VS 0..255) and surface block height at a place.</summary>
        public void ClimateAt(double lat, double lon, out double tReal, out double rain, out double surfaceY)
            => ClimateSampleAt(lat, lon, out tReal, out rain, out surfaceY);

        /// <summary><see cref="ClimateAt"/>, and the climate sample it came from.</summary>
        EarthData.ClimateSample ClimateSampleAt(double lat, double lon, out double tReal, out double rain, out double surfaceY)
        {
            var cs = Data.SampleClimate(lat, lon);
            Surface(lat, lon, out surfaceY, out double elev, out _);
            tReal = cs.TMean - LapseOf(elev, ClimateSampler.NoFloor);
            rain = cs.Rain;
            return cs;
        }

        /// <summary>
        /// Rivers through dry land get a green belt: the climate map's rainfall is raised near them (an oasis strip along
        /// the Nile, the Euphrates, the Indus), easing out through steppe into the desert. So do the shores of the terminal
        /// lakes that have one (the revived Aral Sea's reed shores and deltas, Lake Chad; EarthData.TerminalShoreWeight) and of
        /// fresh lakes (<see cref="LakeBelt"/>).
        /// With <see cref="GreenFloods"/> a river's natural flood is green too.
        /// Only where the land is drier than VS rainfall 140.
        /// </summary>
        public double RiparianRain(double x, double z, double rain) => rain + (RiparianRainTarget - rain) * RiparianWeight(x, z, rain);

        /// <summary>0..1: how green water makes this dry column: a river's or a lake's belt, or a river's flood.</summary>
        public double RiparianWeight(double x, double z, double rain)
        {
            double belt = RiverBeltWeight(x, z, rain);
            return belt >= FloodGreen ? belt : Math.Max(belt, FloodWeight(x, z, rain));
        }

        double FloodWeight(double x, double z, double rain) => GreenFloods ? FloodGreen * Flooded(x, z, rain) : 0;

        /// <summary>0..1: how far a river's natural flood waters the ground of this dry column (<see cref="WateredFloods"/>): 1 a metre
        /// under its level, 0 outside it.</summary>
        public double FloodWater(double x, double z, double rain) => WateredFloods ? Flooded(x, z, rain) : 0;

        double Flooded(double x, double z, double rain, bool grass = false)
        {
            if (Floodplains == null || rain >= RiparianRainThreshold) return 0;
            // (a map of the whole world asks one point here and there: no belt for it, which it could not show)
            if (FloodEdge != null && !FineElevation.BuiltInOnly) return FloodEdge.WaterAt(FloodEdge.Distance(x, z, ColumnStore.Near(this, x, z).Top), grass);
            var g = TerrainGeoAt(x, z);
            double level = Floodplains.Level(g.Lat, g.Lon);
            return double.IsNaN(level) ? 0 : Geo.SmoothStep((level - ColumnStore.Near(this, x, z).Elev) / FloodEdgeMetres);
        }

        /// <summary>The share (0..1) of vanilla's tall grass that a column's climate keeps (<see cref="GroundCover"/>); in a river's
        /// flood the rain counts for what the flood is worth to grass (<see cref="WateredFloods"/>, <see cref="Core.FloodEdge.GrassAt"/>).</summary>
        public double TallGrassKept(GroundCover cover, double x, double z, double rain, double drySummer, double penmanFactor)
            => cover.TallGrassKept(rain + (RiparianRainTarget - rain) * FloodGreen * (WateredFloods ? Flooded(x, z, rain, grass: true) : 0), drySummer, penmanFactor);

        /// <summary><see cref="RiparianRain"/> of the belts alone, for the soil, which asks the flood itself
        /// (<see cref="FloodplainGrid.Floods"/>).</summary>
        public double RiverBeltRain(double x, double z, double rain) => rain + (RiparianRainTarget - rain) * RiverBeltWeight(x, z, rain);

        /// <summary>0..1: how much of a river's or a lake's green belt this dry column is in.</summary>
        double RiverBeltWeight(double x, double z, double rain)
        {
            if (rain >= RiparianRainThreshold) return 0;
            double belt = RiverOrTerminalLakeBelt(x, z, rain);
            return LakeBelt == null || belt >= 1 ? belt : Math.Max(belt, LakeBeltWeight(x, z, rain));
        }

        internal double LakeBeltWeight(double x, double z, double rain)
        {
            var g = TerrainGeoAt(x, z);
            return g.InGutter || g.BeyondPole || !OutlinesDecide(g.Lat, g.Lon) ? 0 : LakeBelt.At(x, z, g.Lat, g.Lon, rain, RiparianRainThreshold);
        }

        internal double RiverOrTerminalLakeBelt(double x, double z, double rain)
        {
            double shore = 0;
            if (Data.LakeOverlay)
            {
                var g = TerrainGeoAt(x, z);
                shore = Data.TerminalShoreWeight(g.Lat, g.Lon);
            }
            if (Rivers == null) return shore;
            ProjectTerrain(x, z, out double sourceX, out double sourceZ);
            if (!Rivers.Nearest(sourceX, sourceZ, out var hit)) return shore;
            if (WetSourceFlow!=null && hit.Reach<WetSourceFlow.Length)
            {
                var g=TerrainGeoAt(x,z);var cs=Data.SampleClimate(g.Lat,g.Lon);
                if(AridHydrology.Dry(cs.Rain,cs.TWarm-LapseOf(Data.ElevBilinear(g.Lat,g.Lon),ClimateSampler.NoFloor),hit.Q,WetSourceFlow[hit.Reach])
                    && !MaskKeepsWet(in hit)) return shore;
            }
            // (channel rules 1: the channel's width as the water mask narrows it; the flow's before, and where it doesn't)
            double hw = hit.HalfWidth;
            double belt = RiparianBeltBase + RiparianBeltPerStream * Rivers.StreamT(hit.Q) + RiparianBeltPerHalfWidth * hw;
            return Math.Max(shore, 1 - Geo.SmoothStep((hit.Dist - hw - RiparianBeltStart) / belt));
        }
    }
}
