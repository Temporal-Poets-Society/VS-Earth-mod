using System;
using System.Collections.Generic;

namespace EarthMap.Core
{
    /// <summary>A column is real elevation plus relief-scaled detail, mapped to blocks. After the model is sealed,
    /// a column is a pure function of position, safe to use from any worldgen thread.</summary>
    public sealed partial class TerrainModel : IFinalColumns, ILocalClimate, IShoreZonesSource
    {
        public readonly EarthData Data;
        public readonly EarthGeometry Geometry;
        public readonly VerticalScale Vertical;
        /// <summary>This model's key in per-thread caches (a number, so an unloaded world is not kept alive by a thread).</summary>
        internal readonly long CacheId = System.Threading.Interlocked.Increment(ref lastCacheId);
        static long lastCacheId;
        public int GutterSeabedY;
        EarthGeometry IFinalColumns.Geometry => Geometry;
        VerticalScale IFinalColumns.Vertical => Vertical;
        int IFinalColumns.SeaLevel => SeaLevel;
        EarthData IFinalColumns.Data => Data;
        Column IFinalColumns.GetColumn(double x, double z) => GetColumn(x, z);
        bool IFinalColumns.RockReadsLakeLevel => GridLakeDepths != null;
        void ILocalClimate.ClimateAt(double lat, double lon, out double temperature, out double rain, out double surfaceY) => ClimateAt(lat, lon, out temperature, out rain, out surfaceY);
        double ILocalClimate.RiparianRain(double x, double z, double rain) => RiparianRain(x, z, rain);
        double IShoreZonesSource.MetresPerBlock => MetresPerBlock;
        CoastLayer IShoreZonesSource.Coasts => Coasts;
        RiverNetwork IShoreZonesSource.Rivers => Rivers;
        LakeOutlineLayer IShoreZonesSource.LakeOutlines => LakeOutlines;
        /// <summary>The world's climate rules (EarthParams.ClimateRules); from <see cref="RealLapseRules"/> the climate map stores
        /// the sea-level temperature and vanilla's altitude adjustment cools by the real lapse (decision 0009).</summary>
        public int ClimateRules { get => rules.Climate; set => rules = rules with { Climate = value }; }
        /// <summary>The world's geothermal rules (EarthParams.GeothermalRules); from 1 the climate map's geologic activity is
        /// Earth's (Core.Geothermal.Activity) instead of the vanilla noise passed in.</summary>
        public int GeothermalRules { get => rules.Geothermal; set => rules = rules with { Geothermal = value }; }
        /// <summary>The world's lake rules (EarthParams.LakeRules, decision 0100): from 1 a river course draws nothing well
        /// inside a lake (CourseInLake), and the outline lakes have their real depths (LakeDepthAt); from 2 (decision 0111) in
        /// blocks as deep as a sea of that depth (LakeBedTop), with the rivers' channels eased into them (LakeTrough); from 3
        /// (decision 0113) the courses' lake stations at the levels of the lakes drawn (LakeCourseLevels, EarthParams.BuildRivers).</summary>
        public int LakeRules { get => rules.Lake; set => rules = rules with { Lake = value }; }
        /// <summary>The newest lake rules (decisions 0100, 0111, 0113).</summary>
        public const int LakeRulesVersion = 3;
        public const int RealLapseRules = 2;
        /// <summary>This model is a client's (EarthMapSystem.OnParams): vanilla's client reads the climate cut to -50..40 °C
        /// (Climate.GetScaledAdjustedTemperatureFloatClient), the server to -20..40, and ClimateCorrection undoes the cut that
        /// side made.</summary>
        public bool ClientClimate;
        /// <summary>The lowest temperature vanilla's live reading gives on this side.</summary>
        public double VanillaFloor => ClientClimate ? -50 : -20;
        /// <summary>Least water (blocks) over the sea floor away from the shore, whatever the real depth (EarthParams.MinSeaDepth).</summary>
        public int MinSeaDepth = OldSeaDepth;
        /// <summary>
        /// Eased lake shores (EarthParams.LakeShores, with the grid's shores.bin overlay): dry land is held up at a lake's
        /// level only within the lake's own cells (where its water can be), not across the whole 3-cell ring the grid gives
        /// the level to: the level it is held at, and the noise's dips, fade with the lake's nearness (EarthData.TerrainSample
        /// .LakeNear). Before, ground lower than a lake stood flat at its level out to the ring's edge and ended in a
        /// cliff (south of Lake Bolsena and Lake Bracciano). The sea's shores are unchanged.
        /// </summary>
        public bool LakeShores;
        /// <summary>Eased lake shores: how far (m) below a lake's level the land is held where its nearness is 0.5 (it sinks as
        /// (1 - near) / near: 11 m at 0.9, a few hundred where the ring ends).</summary>
        public const double HoldFall = 100;
        /// <summary>6 in new worlds from 0.14.1: a carrack draws about 4.4 blocks (Magelan), so over the shallow banks (the
        /// Bahamas, Florida Bay, Torres Strait) she has room to spare, even with some water in her; 5 before (a fraction of a block).</summary>
        public const int ShipSeaDepth = 6, OldSeaDepth = 5;
        /// <summary>The plain gutter's fade from the edge's ground to GutterSeabedY (blocks, at most half the gutter).</summary>
        public const double GutterBlend = 512;
        public double DetailScale = 1.0;
        /// <summary>
        /// 0053: the detail noise's rules (EarthParams.DetailRules). 1: wavelengths in metres, all below the land
        /// data's own cell (half a cell and shorter, down to 60 m or 3 blocks), amplitude from the data's relief (the built-in
        /// grid's: about a third of the first noise's; GLO-90's included grid: its own spread inside each cell), sized
        /// smoothly between cells, octaves turned against each other (no 45-degree grain). 0: the first noise, fixed in blocks.
        /// </summary>
        public const int DetailRulesVersion = 1;
        public int DetailRules { get => rules.Detail; set => rules = rules with { Detail = value }; }
        /// <summary>Decision 0031 test profile: tree line and forest potential from the planting column's own elevation.</summary>
        public bool LocalAlpineEcology;
        /// <summary>The Earth tab's vanilla biomes (EarthParams.VanillaBiomes, decision 0075): vanilla's forest and shrub maps
        /// as its noise made them, and no alpine turf, fell-field or scree.</summary>
        public bool VanillaBiomes;
        /// <summary>Decision 0031: ridges and peaks raised to ETOPO 2022's 30" elevation (EarthData.SummitElevation).</summary>
        public bool Summits;
        public int SummitRules { get => rules.Summit; set => rules = rules with { Summit = value }; }
        /// <summary>Minimum surveyed summit elevation in metres; -1 off, 0 all peaks (older worlds).</summary>
        public int SummitMinElevation;
        public PeakCatalog Peaks;
        public int AlpineSurfaceRules;
        public int AridRiverRules { get => rules.Arid; set => rules = rules with { Arid = value }; }
        public NavigableStraits Straits;
        public WadiFans DryFans;
        /// <summary>Per reach, the part of its flow from moist catchments (AridHydrology.WetSourceFlow; arid river rules), or
        /// null. Set after the rivers: it also keeps the courses of the reaches the arid rules could dry (KeepDryReachCourses).</summary>
        public double[] WetSourceFlow
        {
            get => wetSourceFlow;
            set { wetSourceFlow = value; KeepDryReachCourses(); }
        }
        double[] wetSourceFlow;
        /// <summary>Land up to this height (m) above a sea or lake next to it is flush with the water surface: beaches.</summary>
        public const double BeachHeight = 3;
        public List<FlatZone> FlatZones = new List<FlatZone>();
        /// <summary>Large rivers carved into the terrain, or null.</summary>
        public RiverNetwork Rivers;
        /// <summary>
        /// Share of the land's vertical relief the river surface follows (1 = the real level everywhere). Below 1, rivers
        /// sit lower in their valleys and their surface steps down less often (better for boats).
        /// </summary>
        public double RiverRelief = 1.0;
        /// <summary>River exits deepened out to open sea (worlds from 0.13.3), or null.</summary>
        public SeaChannels Channels;
        /// <summary>The small islands from their outlines, as wide as this world's scale allows (EarthParams.Islands), or null.</summary>
        public IslandLayer Islands;
        /// <summary>The big land's coasts from their outlines where the grid's cells are many blocks wide (EarthParams.Coasts), or null.</summary>
        public CoastLayer Coasts;
        /// <summary>
        /// 0053 item 17: the lakes of GLO-90's water mask from their outlines (EarthParams.LakeOutlines), or null.
        /// Where this world reads GLO-90 (the square is GLO-90's, not kept on built-in heights, on a thread that reads it)
        /// and the file covers the place, they stand in for the grid's fresh lakes: water at the lake's GLO-90 level inside the
        /// outline, a bed falling from the shore, and dry land at GLO-90's height held up beside it. Earth's own salt lakes and
        /// the terminal lakes it fills on purpose (decision 0005) stay the grid's, as the file leaves them out.
        /// </summary>
        public LakeOutlineLayer LakeOutlines;
        /// <summary>
        /// 0053 item 18: the rivers of GLO-90's water mask from their outlines (EarthParams.RiverOutlines,
        /// RiverOutlineData), or null. Where this world reads GLO-90 (as LakeOutlines), dry land inside them is river water at
        /// the level of the nearest river course, and a course whose centre line lies in them draws no channel, banks or
        /// valley of its own there (ApplyOutlineRiver): the river has the mask's shores, not a channel of one width along
        /// straight pieces 500 m long. Just outside them a course's channel narrows to meet them (OutlineTaper). The file
        /// leaves out reservoirs (no modern dams in 1318), where the courses draw the river as before.
        /// </summary>
        public LakeOutlineLayer RiverOutlines;
        /// <summary>
        /// Decision 0064: the works after 1318 undone (EarthParams.Works1318, Works1318Data), with the coast's reach, or
        /// null. Where the coast's outlines decide (Coasts), SEA areas are sea over today's land, LAND areas land over today's
        /// water, and LAKE areas lakes at their level; today's lakes, river outlines and grid lakes are not drawn inside SEA
        /// and LAND areas.
        /// </summary>
        public LakeOutlineLayer Works;
        /// <summary>0064's works rules (EarthParams.Works1318): 3 measures the sea's side near a SEA area to the land of 1318
        /// (CoastDistanceAt, EA-0042); below 3 to today's outline as well.</summary>
        public int WorksRules { get => rules.Works; set => rules = rules with { Works = value }; }
        /// <summary>An outline river's bed deepens this much (blocks per block) from a block below the water at its shore, to
        /// the depth of its course's channel.</summary>
        public const double OutlineRiverSlope = 0.5;
        /// <summary>The depth (blocks) of an outline river's water with no course near it (a side arm or an oxbow the courses
        /// don't have).</summary>
        public const int OutlineRiverLoneDepth = 3;
        /// <summary>A course's channel just outside the water mask's rivers is at most this much (blocks) wider on each side
        /// than its centre line is far from them (ApplyRiver): enough to overlap their water where the course goes into them.</summary>
        public const double OutlineTaper = 2;
        /// <summary>How far (blocks) an outline river's water looks for its course beyond the course's own reach: about 2 km.</summary>
        double OutlineCourseSearch => Math.Clamp(OutlineCourseSearchMetres / MetresPerBlock, OutlineCourseSearchMin, OutlineCourseSearchMax);
        /// <summary>Column.RiverOutline (alias of TerrainColumns.RiverBesideOutline).</summary>
        public const byte RiverBesideOutline = TerrainColumns.RiverBesideOutline;
        /// <summary>
        /// 0063 rule 4, "dredging" (EarthParams.ChannelRules): 1 draws a course's channel everywhere along it, never cut or
        /// narrowed by the water mask's rivers (ApplyChannel), at the width and depth its hit gives (the flow's, or the river's
        /// measured width where narrower down to half the flow's, deepened for it: RiverNetwork.ChannelRules); outline water at the course's level and the channel make one
        /// river, the channel deepening the bed under it; a mask lake in the channel or its banks within MaskPondRise blocks
        /// of the river's level gives way to the river; the mask's river water is never dried by the arid rules; no outline
        /// water (rivers or lakes) along the Suez and Panama canals (SeaChannels.InCanalZone); the flow direction blended
        /// along the course (RiverNetwork). 0: the outlines cut and narrow the channel (older saves).
        /// </summary>
        public int ChannelRules { get => rules.Channel; set => rules = rules with { Channel = value }; }
        /// <summary>Decision 0069: the flow solved on the water mask's river water (rivers-flow-glo90-1.bin), and its rules;
        /// null and 0 without it.</summary>
        public RiverFlowData Flow;
        public int FlowRules { get => rules.Flow; set => rules = rules with { Flow = value }; }
        /// <summary>Decision 0069 rule 7: the shore zones for plants (ShoreZones.RulesVersion); 0 without.</summary>
        public int ShoreZoneRules;
        /// <summary>EA-0054 step 2: site rules (EarthParams.SiteRules); 1 = trees and shrubs by each column's site.</summary>
        public int SiteRules;
        /// <summary>Decision 0070: the shore strip (ShoreMaterial.RulesVersion; 0 without) and OSM's beaches (null without).</summary>
        public int ShoreRules { get => rules.Shore; set => rules = rules with { Shore = value }; }
        public ShoreMaterialData ShoreData;
        /// <summary>
        /// Generation fixes from the code reviews of 11 and 14 November 2026 and the Fable pass (EarthParams.GenFixRules,
        /// <see cref="GenFixRulesVersion"/> in every world this build runs, decision 0122): dry land below 0 m continuous with the
        /// land at 0 m (<see cref="DryLandTop"/>, CR-T2); springs planned from the columns generation makes (CR-R1); crops and
        /// fruit trees in the river belt judged by its rain (CR-E1); dry river beds' gravel scattered by a position hash (CR-G5);
        /// the grid's dips near a water level faded in from 20 to 40 m (EA-0040); a grid lake's water ending along an irregular
        /// line (EA-0072); a crater-less conduit capped at its column's top (ER-19); a ground column read to its bottom (ER-20);
        /// the river flow read across its tiles' edges (EA-0111); a lake's whole area (EA-0112); SeamNoise inside the ring
        /// (T-L12); every kept grid lake level near a place (T-L14). Each is now the only way the code does it. 6 (new worlds,
        /// EA-0255): one lapse for every reader (<see cref="TerrainRules.OneLapse"/>).
        /// </summary>
        public int GenFixRules { get => rules.GenFix; set => rules = rules with { GenFix = value }; }

        TerrainRules rules;
        /// <summary>(ER-10) This model's terrain rules as named facts (<see cref="TerrainRules"/>); the int properties above and
        /// in LandHeights read and write it. A MemberwiseClone (World Map's snapshot) copies it with the rest.</summary>
        public ref readonly TerrainRules Rules => ref rules;
        /// <summary>The generation fixes new worlds get. Every world of Earth 2.0.0 and later has 1-5 (decision 0122: a world
        /// saved with fewer is refused); 6 is <see cref="TerrainRules.OneLapseGenFix"/>.</summary>
        public const int GenFixRulesVersion = 6;
        /// <summary>The lapse (°C) to an elevation (m) for a reader whose floor before generation fixes 6 was
        /// <paramref name="floorBefore"/> (<see cref="ClimateSampler.Lapse(double, bool, double)"/>).</summary>
        public double LapseOf(double elevation, double floorBefore) => ClimateSampler.Lapse(elevation, rules.OneLapse, floorBefore);
        /// <summary>A lake's area as the rules read it: the whole lake's (EA-0112), else, without the lake's owner, its piece in the tile.</summary>
        internal double LakeArea(in LakeOutlineLayer.Hit lk) => lk.Owner != null ? lk.Owner.WholeArea(lk) : lk.Area;
        /// <summary>Rule 4: river water slower than this (m/s) is still water; rule 3: water faster than CarryMin carries the
        /// river's flow (its full depth across the width).</summary>
        public const double StillBelow = 0.05, CarryMin = 0.02;
        public const int ChannelRulesVersion = 5;

        /// <summary>Channel rules 4: whether the flow file has the river's flow passing here (at least CarryMin).</summary>
        public bool FlowCarriesAt(double lat, double lon) =>
            Flow != null && Flow.At(lat, lon, out double e, out double n) && e * e + n * n >= CarryMin * CarryMin;
        /// <summary>Channel rules 1: a mask lake this many blocks or less above or below a river beside it gives way to it.</summary>
        public const int MaskPondRise = 3;
        /// <summary>An outline lake's bed falls this much (m per m) from its shore, to OutlineLakeDeep (m), where the grid
        /// has no deeper bed for it; the grid's bed (ETOPO's lakes, at half its depth as the grid's own lakes have it) is
        /// reached no steeper than OutlineGridSlope near the shore.</summary>
        public const double OutlineLakeSlope = 0.05, OutlineLakeDeep = 40, OutlineGridSlope = 0.2;
        /// <summary>Low land within a block of an outline lake at least this large (blocks²) is a beach flush with it; a
        /// smaller pond may show no water at all, and a ring of sand round it looked odd (Patagonia probe, 7 November).</summary>
        public const double OutlineBeachArea = 2;
        /// <summary>Elevation (m) of the land right at an outline coast, and of the sea floor right off it (on flat land; on
        /// rugged land up to 8 m higher and 4 m deeper).</summary>
        public const double CoastLand = 1.0, CoastSea = -1.5;

        readonly Simplex2 n1, n2, n3;

        public TerrainModel(EarthData data, EarthGeometry geometry, VerticalScale vertical, long seed)
        {
            Data = data;
            Geometry = geometry;
            Vertical = vertical;
            GutterSeabedY = vertical.SeaLevel - 40;
            n1 = new Simplex2(seed + NoiseSalt1);
            n2 = new Simplex2(seed + NoiseSalt2);
            n3 = new Simplex2(seed + NoiseSalt3);
        }

        public int SeaLevel => Vertical.SeaLevel;

        public struct Column
        {
            /// <summary>Top solid block (rock or glacier ice).</summary>
            public int Top;
            /// <summary>Top water block, -1 for none.</summary>
            public int WaterTop;
            /// <summary>0 none, 1 sea, 2 lake, 3 salt lake.</summary>
            public byte Water;
            /// <summary>Lowest glacier-ice block (up to Top), int.MaxValue for none.</summary>
            public int IceBottom;
            /// <summary>Real elevation (m) after the detail noise; the ice surface on ice sheets.</summary>
            public double Elev;
            public bool Gutter;
            /// <summary>Land at the water's edge, flush with the water surface (sand or gravel goes here).</summary>
            public bool Beach;
            /// <summary>Decision 0070: a beach of the sea's or a big lake's shore strip (at any height), and what OSM says it is
            /// made of (ShoreMaterialData: Sand .. Mud, Beach untagged, Rule none); 0 elsewhere and in older
            /// worlds.</summary>
            public byte Shore;
            /// <summary>An island's land from its outline where the grid has sea (IslandLayer): from island rules v3 rivers and
            /// river exit channels go around it instead of cutting through.</summary>
            public bool IslandOverSea;
            /// <summary>River water (fresh), with the flow direction.</summary>
            public bool River;
            public float FlowX, FlowZ;
            public bool DryRiver;
            /// <summary>0, or 1..6: flowing water of that height on top of the pool (the ramp just below a step down).</summary>
            public byte Ramp;
            /// <summary>The ramp is part of rapids (rapid water).</summary>
            public bool Rapid;
            /// <summary>0, or 2+: a neighbour's water stands this much higher: a curtain of falling water up to it.</summary>
            public byte Fall;
            /// <summary>Pool layout 5: this column's water is the upper edge of a drop: 1 a 1-block step (its top source labelled
            /// with the flow), 2 a chute's step (a rapid top source), 3 a curtain's lip (rapid sources down EdgeDepth levels).
            /// Spill: above this column's ramp, falling rapid water of this height where a chute's ramp ends beside it.</summary>
            public byte Edge, EdgeDepth, Spill;
            /// <summary>Pool layout 8: river water of a rapids reach (decision 0027): its top source is rapid water.</summary>
            public bool RapidsReach;
            /// <summary>Within a river's water, bank or valley.</summary>
            public bool NearRiver;
            /// <summary>Water top of a lake within one data cell, -1 if none (rivers join it at the same level).</summary>
            public int NearLakeTop;
            /// <summary>Eased lake shores: the water top of the lake whose ring this is, and the top the land is held at here
            /// (just above the lake next to it, sinking away from it); 0 if none. Pool layout 4 keeps a lower river's banks and
            /// valley from cutting below it.</summary>
            public int LakeRingTop, LakeHoldTop;
            /// <summary>0053 item 17: dry land within LakeOutlineLayer.HoldReach of an outline lake is held at least this high
            /// (the lake's water top), and river banks and valleys keep it; 0 for none.</summary>
            public int LakeRim;
            /// <summary>Decision 0069 rule 4: river water whose solved flow is slower than StillBelow (a dead end, a
            /// backwater, the slack of a wide reach): still water, without the current's labels.</summary>
            public bool Still;
            /// <summary>0053 item 18: dry land in (TerrainColumns.RiverInOutline) or within LakeOutlineLayer.HoldReach of (RiverBesideOutline)
            /// the water mask's rivers, 0 elsewhere; the distance (blocks) to their shore, and the piece's level (m).
            /// ApplyRiver turns it into river water, or holds it at the water's top.</summary>
            public byte RiverOutline;
            public float RiverOutlineDist, RiverOutlineLevel;
            /// <summary>0053 item 17: water of an outline lake (OutlineLakeColumn); channel rules 1 let it give way to a river.</summary>
            public bool OutlineLake;
            public double Lat, Lon;
            /// <summary>0051: dry land whose height (Elev) is GLO-90's; GridElev is then its height on the built-in heights
            /// (m), which river exit channels judge low land by from channel rules 3 (SeaChannels.LowLand).</summary>
            public bool Glo90Land;
            public double GridElev;
        }

        /// <summary>Top water block of a sea (level 0) or lake at the given level (m).</summary>
        public int WaterTopY(double level)
        {
            if (level >= 0) return (int)Math.Floor(Vertical.Y(level)) - 1;
            return (int)Math.Floor(Vertical.Y(level));
        }

        /// <summary>
        /// Top block of dry land at elevation h (m). Vertical.Y's curve below 0 m is the sea floor's, which starts a block below
        /// the sea's surface: dry land below 0 m outside the sea and lakes (the Caspian lowland, the Jordan valley, Death
        /// Valley, polders beyond the coast's reach) had a two-block ledge along the 0 m contour, and pits where the detail noise
        /// crosses it. That land is a block higher (CR-T2), so it continues from the land at 0 m (and stands a block above a
        /// lake at its own level, as land at a lake above 0 m does).
        /// </summary>
        public int DryLandTop(double h) => (int)Math.Floor(h < 0 ? Vertical.Y(h) + 1 : Vertical.Y(h));

        public Column GetColumn(double x, double z)
        {
            Column c = GetColumnWithoutReservations(x, z);
            if (c.Gutter || c.Water != TerrainColumns.WaterNone || c.River || c.NearRiver || c.Beach || c.IceBottom <= c.Top) return c;
            foreach (var site in reservations.At(x, z))
            {
                double w = site.Weight(x, z);
                if (w <= 0) continue;
                int delta = Math.Clamp(site.TargetTop - c.Top, -site.MaxCutFill, site.MaxCutFill);
                c.Top += (int)Math.Round(delta * w);
            }
            return c;
        }

        /// <summary>
        /// What later generation steps carve into a column after <see cref="GetColumn"/> (EA-0071): the summit craters and
        /// their lava lakes, which EarthVolcanoes sets once it has indexed the volcano bodies on the server (null elsewhere,
        /// and where the world has no volcano bodies). An object of its own, made with the model, so that copies of the model
        /// (World Map samples a MemberwiseClone taken when the game starts) see a layer set after they were taken.
        /// </summary>
        public sealed class SurfaceLayers
        {
            /// <summary>The surface y a crater or lava lake leaves at a block column, or int.MaxValue where none does.
            /// Called from any thread.</summary>
            public volatile Func<int, int, int> Craters;
        }

        /// <summary>See <see cref="SurfaceLayers"/>.</summary>
        public readonly SurfaceLayers Carved = new SurfaceLayers();

        /// <summary>
        /// The column as generation leaves its surface, for maps (World Map reads it by this name, WM-0023): <see
        /// cref="GetColumn"/> with the top lowered to a crater's floor or walls, or to a lava lake's top (lava is not water:
        /// <see cref="Column.Water"/> stays as it is). Where no later step changes the surface it is GetColumn's. Never for
        /// generation itself, which carves the craters from GetColumn.
        /// </summary>
        public Column GetSurfaceColumn(double x, double z)
        {
            var c = GetColumn(x, z);
            var craters = Carved.Craters;
            if (craters == null || c.Water != TerrainColumns.WaterNone) return c;
            int y = craters((int)Math.Floor(x), (int)Math.Floor(z));
            if (y < c.Top) c.Top = y;
            return c;
        }

        /// <summary>The original Earth/story surface, without companion site pads, for deterministic planning.</summary>
        public Column GetColumnWithoutReservations(double x, double z)
        {
            return ColumnForExpansion(ExpansionAt(x, z), x, z);
        }

        /// <summary>Prospective local geography, without publishing it or applying companion height pads.</summary>
        public Column GetColumnForExpansion(TerrainExpansion expansion, double x, double z)
        {
            if (expansion == null) throw new ArgumentNullException(nameof(expansion));
            return ColumnForExpansion(expansion.Contains(x, z) ? expansion : ExpansionAt(x, z), x, z);
        }

        Column ColumnForExpansion(TerrainExpansion expansion, double x, double z, bool mainOnly = false)
        {
            double sourceX = x, sourceZ = z;
            expansion?.Project(x, z, out sourceX, out sourceZ);
            // the real seam: both laps of the ring (one jump apart) are the same column
            if (RealSeam) sourceX = Geometry.WrapX(sourceX);
            var g = Geometry.ToGeo(sourceX, sourceZ);
            var work = new ColumnWork();
            Column c = g.InGutter ? GutterColumn(sourceX, sourceZ, g) : NaturalColumn(sourceX, sourceZ, g.Lat, g.Lon, ref work);
            if (Islands != null && !c.Gutter) ApplyIslands(sourceX, sourceZ, ref c, ref work);
            if (Rivers != null && !c.Gutter) ApplyRiver(sourceX, sourceZ, ref c);
            if (Rivers != null && !c.Gutter && Rules.Dredged && c.Water == TerrainColumns.WaterSea) ApplyMouth(sourceX, sourceZ, ref c, ref work);
            // EA-0131: the streams layer, on the water and land the world's own rivers left (not for MainColumn)
            if (Streams != null && !c.Gutter && !mainOnly) ApplyStream(sourceX, sourceZ, ref c);
            DryFans?.Apply(sourceX,sourceZ,ref c);
            Channels?.Apply(Vertical, Coasts != null, Islands != null, sourceX, sourceZ, ref c);
            Straits?.Apply(SeaLevel, sourceX, sourceZ, ref c);
            if (!c.Gutter) ApplyShoreStrip(sourceX, sourceZ, ref c, ref work);
            if (expansion != null)
            {
                expansion.TransformFlow(x, z, c.FlowX, c.FlowZ, out c.FlowX, out c.FlowZ);
                // Geography reported for a physical column remains the original world coordinate.
                var physical = Geometry.ToGeo(x, z); c.Lat = physical.Lat; c.Lon = physical.Lon;
            }
            if (FlatZones.Count > 0) StoryTerrain.Apply(FlatZones, Geometry, SeaLevel, x, z, ref c);
            return c;
        }
    }
}
