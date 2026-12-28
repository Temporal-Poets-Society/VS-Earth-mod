using System;
using EarthMap.Core;

namespace EarthMap
{
    public static class EarthModelBuilder
    {
        public interface IGlo90Sources
        {
            FineElevation Fine(EarthParams p);
            bool DamHeights(EarthParams p, DamRemovalData dams);
            LakeOutlineData LakeOutlines(EarthParams p, int version);
            LakeOutlineData RiverOutlines(EarthParams p);
            StreamData Streams(EarthParams p);
            void Attached(Glo90Layer layer, TerrainModel model, EarthParams p);
        }

        public enum Glo90Layer { Tiles, Dams, LakeOutlines, LakeDepthsMissing, RiverOutlines, Streams, Flow }

        public interface IEcologySources
        {
            ClimateZones Zones(EarthParams p);
            SoilSiteGrid Soils();
            WetlandGrid Wetlands();
            WetlandGrid WetlandCuts(EarthParams p);
            FloodplainGrid Floodplains();
        }

        public static void Glo90(TerrainModel terrain, EarthParams p, DamRemovalData dams, RiverFlowData flow, IGlo90Sources s)
        {
            if (p.FineElevation < 1) return;
            var fine = s.Fine(p);
            terrain.FineRules = p.FineElevation;
            terrain.Fine = fine;
            s.Attached(Glo90Layer.Tiles, terrain, p);
            if (dams != null && s.DamHeights(p, dams))
            {
                fine.Dams = dams;
                s.Attached(Glo90Layer.Dams, terrain, p);
            }
            if (p.CanalCutRules >= 1) fine.Cuts = CanalCuts.Load();
            if (p.LakeOutlines >= 1)
            {
                int version = Math.Clamp(p.LakeOutlines, 1, LakeOutlineData.FileVersion);
                var lakes = s.LakeOutlines(p, version);
                if (lakes != null)
                {
                    terrain.LakeOutlines = new LakeOutlineLayer(lakes, terrain.Geometry, without: p.ModernReservoirRules >= 1 ? ModernReservoirs.For(lakes) : null);
                    if (p.LakeRules >= 1)
                    {
                        terrain.LakeDepths = terrain.Data.LakeDepthsFor(version, p.LakeRules);
                        if (terrain.LakeDepths == null) s.Attached(Glo90Layer.LakeDepthsMissing, terrain, p);
                    }
                    if (p.LakeBeltRules >= 1) terrain.LakeBelt = LakeBeltOf(terrain, p.NoiseSeed, p.LakeBeltRules);
                    s.Attached(Glo90Layer.LakeOutlines, terrain, p);
                }
            }
            if (p.RiverOutlines >= 1)
            {
                var rivers = s.RiverOutlines(p);
                if (rivers != null)
                {
                    // The flow file is read lazily when a tile is decoded, after this step attaches it.
                    terrain.RiverOutlines = LakeOutlineLayer.FromRivers(rivers, terrain.Geometry, p.DropsNarrowRiverPieces, terrain.CourseDrawsAt,
                        p.ChannelRules >= 1 ? terrain.FlowCarriesAt : null, p.CoarseRiverRules >= 1);
                    s.Attached(Glo90Layer.RiverOutlines, terrain, p);
                }
            }
            if (p.StreamRules >= 1 && terrain.Rivers != null)
            {
                var streams = s.Streams(p);
                if (streams != null)
                {
                    double smallest = double.IsFinite(p.StreamLayerMinDischarge) ? Math.Clamp(p.StreamLayerMinDischarge, 0, WorldOptions.CoarseStreamMin) : 0;
                    terrain.Streams = new StreamLayer(streams, terrain.Geometry, terrain.Vertical, terrain.Rivers, terrain.MainColumn,
                        terrain.RiverWaterTop, () => terrain.Fine?.Arrivals ?? 0, p.RiverOptions(terrain.Data, terrain.Geometry)) { SmallestQ = smallest };
                    s.Attached(Glo90Layer.Streams, terrain, p);
                }
            }
            if (flow != null && p.FlowRules >= 1)
            {
                terrain.Flow = flow;
                terrain.FlowRules = Math.Min(p.FlowRules, RiverFlowData.FileVersion);
                s.Attached(Glo90Layer.Flow, terrain, p);
            }
        }

        /// <summary>(Lake belt rules 1) The green belt of the model's lakes, on its own ground.</summary>
        internal static LakeBelt LakeBeltOf(TerrainModel model, long seed, int rules) => new(model.LakeOutlines,
            (tile, lake) => model.LakeDepths != null && model.LakeDepths.TryGet(tile, lake, out var known) ? known.OutflowM3s : 0, model.Works, Works1318Data.Lake,
            (x, z) => model.Vertical.Y(ColumnStore.Near(model, x, z).Elev), model.Vertical.Y, SaltLands.Load(), seed, rules);

        /// <summary>(Desert edge rules 1) The end of a desert's bare ground, by the model's own climate.</summary>
        internal static DesertEdge DesertEdgeOf(TerrainModel model, long seed) => new((x, z) =>
        {
            var g = model.TerrainGeoAt(x, z);
            if (g.InGutter || g.BeyondPole) return double.NaN;
            var c = model.Data.SampleClimate(g.Lat, g.Lon);
            return SoilFertility.Index(c.Rain, c.DrySummer, c.PenmanFactor);
        }, seed);

        /// <summary>(Flood green rules 4) The soft end of the model's floods, on its own ground; null without floods.</summary>
        internal static FloodEdge FloodEdgeOf(TerrainModel model, long seed, bool mixes = false) => model.Floodplains is not { } floods ? null : new((x, z) =>
        {
            var g = model.TerrainGeoAt(x, z);
            double level = g.InGutter || g.BeyondPole ? double.NaN : floods.Level(g.Lat, g.Lon);
            return double.IsNaN(level) ? (false, double.NaN) : (ColumnStore.Near(model, x, z).Elev <= level, model.Vertical.Y(level));
        }, (x, z) => ColumnStore.Near(model, x, z).Water != TerrainColumns.WaterNone, () => FineElevation.MissedReads, seed, mixes);

        public static void Ecology(TerrainModel model, EarthParams p, IEcologySources s)
        {
            model.Zones = null;
            model.NoTreeFloor = false;
            if (ZoneFacts.Zones(p.ZoneRules))
            {
                var zones = s.Zones(p);
                if (zones != null)
                {
                    model.Zones = zones;
                    model.NoTreeFloor = true;
                }
            }
            model.Fire = null;
            model.Soils = s.Soils();
            model.Wetlands = s.Wetlands();
            if (p.WetlandRules >= 2) model.Wetlands = model.Wetlands?.WithCuts(s.WetlandCuts(p));
            model.Floodplains = null;
            if (GroundColumnFacts.Columns(p.GroundColumns) || Topsoil.On(p.Topsoil))
                model.Floodplains = s.Floodplains();
            model.GreenFloods = p.FloodGreenRules >= 1;
            model.WateredFloods = p.FloodGreenRules >= 2;
            if (p.FloodGreenRules >= 3) model.Floodplains = model.Floodplains?.UnderTowns();
            model.FloodEdge = p.FloodGreenRules >= 4 ? FloodEdgeOf(model, p.NoiseSeed, p.FloodGreenRules >= 5) : null;
            model.DesertEdge = p.DesertEdgeRules >= 1 ? DesertEdgeOf(model, p.NoiseSeed) : null;
            model.OpenWetlands = p.WetlandRules >= 1 && model.Zones != null && model.Wetlands != null;
            model.ForestRules = 0;
            model.OpenLand = null;
            if (ForestFacts.OpenLand(p.ForestRules) && model.Zones != null)
            {
                model.ForestRules = Math.Min(p.ForestRules, OpenLandRules.RulesVersion);
                model.OpenLand = new OpenLandField(model.Data, model.Geometry, model.Vertical, model.Zones, model.Soils, model.Rivers,
                    (x, z) => ColumnStore.Near(model, x, z), model.TerrainGeoAt, model.ForestPotential,
                    (x, z) => { double fp = model.ForestPotentialBeforeFire(x, z, out double fireKept); return (fp, fireKept); },
                    p.NoiseSeed + ForestFacts.OpenLandSeedSalt, OpenLandRules.SettingPercent(p.RiverMeadows),
                    OpenLandRules.SettingPercent(p.GrazedMeadows), OpenLandRules.SettingPercent(p.ForestFires), OpenLandRules.SettingPercent(p.RoadMeadows),
                    OpenLandRules.FillSetting(p.MeadowFill), OpenLandRules.RangeSetting(p.MeadowRange), p.ForestPattern == OpenLandRules.PatternVanilla)
                {
                    ClearTrunkPercent = Math.Clamp(p.BranchRaise, 0, OpenLandRules.BranchRaiseMax),
                    GenFixRules = model.GenFixRules,
                    FireRules = p.FireRules,
                };
            }
            model.PondRules = p.PondRules;
            if (p.FireRules >= 1 && model.Zones != null && model.Soils != null)
                model.Fire = new FireRegime(model.Soils);
        }

        /// <summary>Lays out roads and bridges; level is the selected file level, or -1 for every road.</summary>
        public static (RoadCourses courses, RoadBridges bridges, int level) RoadLayout(EarthParams p, TerrainModel model, RoadRules rules, RoadData data)
        {
            // Model columns keep bridge shapes and road heights identical in every chunk they cross.
            RoadBridges.ColumnAt column = RoadColumn(model);
            int level = -1;
            if (p.RoadDensity > 0 && data.Levels.Length > 0)
            {
                double unit = Geo.EquatorMetres / model.Geometry.RingLength / p.RoadDensity;
                level = data.LevelFor(unit);
            }
            var bridges = new RoadBridges(data, rules, model.Geometry, column, level);
            var courses = new RoadCourses(data, rules, model.Geometry, column, (x, z) => ByBridge(bridges, x, z), level, bridges);
            return (courses, bridges, level);
        }

        public static RoadBridges.ColumnAt RoadColumn(TerrainModel model) => (x, z) => { var c = model.GetColumn(x, z); return (c.Top, c.WaterTop); };

        public static bool ByBridge(RoadBridges bridges, double x, double z)
        {
            const double margin = 4;
            int bx = (int)Math.Floor(x), bz = (int)Math.Floor(z);
            foreach (var b in bridges.Near(bx & ~31, bz & ~31))
                if (x >= b.MinX - margin && x <= b.MaxX + margin && z >= b.MinZ - margin && z <= b.MaxZ + margin) return true;
            return false;
        }

        /// <summary>Sets road segments before open land reads its first tile; false without open land or roads.</summary>
        public static bool RoadMeadows(TerrainModel model, RoadCourses courses)
        {
            if (courses == null || model.OpenLand == null) return false;
            model.OpenLand.RoadSegments = courses.MapSegments;
            return true;
        }

        /// <summary>Seals the plan and fixes columns as pure functions of position; false if already sealed.</summary>
        public static bool Seal(TerrainModel model, Action<TerrainModel> planning)
        {
            if (!CompanionPlan.PublishOnce(model, planning)) return false;
            ColumnStore.Attach(model, model.PlanSealed, () => model.Fine != null);
            return true;
        }

        public static TerrainModel Client(EarthParams p, EarthData data)
            => new TerrainModel(data, p.BuildGeometry(), p.BuildVertical(), p.NoiseSeed) { ClimateRules = p.ClimateRules, GeothermalRules = p.GeothermalRules, ClientClimate = true };
    }
}
