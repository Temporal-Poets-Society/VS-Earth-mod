using System;
using System.Collections.Generic;
using System.Globalization;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace EarthMap
{
    /// <summary>
    /// A world's rock at its start (WorldReady): the saved rules version and what this build and session can do with it, the
    /// rules and grid, rules 4's rock set, the blocks, ground columns and ore layers. Null (logged) where regional geology
    /// stays off this session, so new chunks keep vanilla's strata.
    /// </summary>
    static class GeologySetup
    {
        public static GeologySession Create(EarthGeology owner, ICoreServerAPI api, ILogger log, EarthRoot core, EarthParams p, System.Func<int, int, bool> craterCarves)
        {
            int version = p.GeologyRulesVersion;
            if (version > RegionalGeologyCatalog.RulesVersion)
            {
                // a world from a newer Earth Map: the nearest rules this build has give smaller contacts than vanilla strata would.
                // The saved version stays, so the newer build continues with its own rules (decision 0002)
                log.Warning("Earth geology: this world was saved with geology rules v{0}, newer than this Earth Map (v{1}). New chunks use v{1} this session; their rock layers may not line up with chunks made by the newer version. Use that version to keep its geology exactly.",
                    version, RegionalGeologyCatalog.RulesVersion);
                version = RegionalGeologyCatalog.RulesVersion;
            }
            if (!RegionalGeologyCatalog.IsSupportedRulesVersion(version))
            {
                log.Error("Earth geology: this world was saved with geology rules v{0}; this Earth Map supports v{1}-v{2}. Regional geology is off for this session and new chunks use vanilla rock strata. Use the Earth Map version that created the world to keep its geology.",
                    version, RegionalGeologyCatalog.OldestRulesVersion, RegionalGeologyCatalog.RulesVersion);
                return null;
            }
            if (version != RegionalGeologyCatalog.RulesVersion)
                log.Notification("Earth geology: this world keeps its saved rules v{0}, so new chunks match the existing ones (current rules are v{1}; UpgradeExistingWorldGeologyRules opts in for new chunks only, with visible contacts).", version, RegionalGeologyCatalog.RulesVersion);
            if (!owner.HookState.Strata)
            {
                log.Warning("Earth geology: the rock-strata hook is unavailable in this game version, so regional geology is off for this session (vanilla strata in new chunks).");
                return null;
            }
            foreach (string competitor in new[] { "advancedgeology", "rockstratavariety" })
                if (api.ModLoader.IsModEnabled(competitor))
                {
                    log.Error("Earth geology: {0} also owns rock/deposit generation; Earth regional geology is off for this session. Disable one of them.", competitor);
                    return null;
                }
            if (!ContactWarp.IsValidWidth(p.GeologyTransitionBlocks))
            {
                log.Error("Earth geology: the saved contact width {0} is invalid; regional geology is off for this session.", p.GeologyTransitionBlocks);
                return null;
            }
            RockMap rockMap = null;
            if (GeologyVersion.ReadsRockSet(version))
            {
                rockMap = GeologyDownloads.RockSet(api, log, core, p, ref version, out bool stop);
                if (stop) return null;
            }
            string grid = api.Assets.TryGet(new AssetLocation(RegionalGeologyCatalog.GridAsset))?.ToText();
            string rulesText = api.Assets.TryGet(new AssetLocation(RegionalGeologyCatalog.RulesAsset(version)))?.ToText();
            if (grid == null || rulesText == null)
            {
                log.Error("Earth geology: shipped data {0} is missing; regional geology is off for this session.", grid == null ? RegionalGeologyCatalog.GridAsset : RegionalGeologyCatalog.RulesAsset(version));
                return null;
            }
            RegionalGeologyCatalog catalog;
            try { catalog = new RegionalGeologyCatalog(grid, rulesText); }
            catch (Exception e) when (e is ArgumentException or FormatException or OverflowException or KeyNotFoundException or InvalidOperationException)
            {
                log.Error("Earth geology: shipped geology data is invalid ({0}); regional geology is off for this session.", e.Message);
                return null;
            }
            if (catalog.Version != version)
            {
                log.Error("Earth geology: {0} declares rules v{1}, expected v{2}; regional geology is off for this session.", RegionalGeologyCatalog.RulesAsset(version), catalog.Version, version);
                return null;
            }
            if (rockMap != null)
            {
                UnmappedRock unmapped = null;
                if (GeologyVersion.ReadsUnmappedRock(version))
                {
                    string asset = UnmappedRock.Asset; var file = api.Assets.TryGet(new AssetLocation(asset));
                    try { unmapped = file == null ? null : new UnmappedRock(file.Name, file.Data); }
                    catch (Exception e) when (e is FormatException or System.IO.IOException or System.IO.InvalidDataException or ArgumentException or System.Text.Json.JsonException) { log.Error("Earth geology: {0}", e.Message); }
                    if (unmapped == null)
                    {
                        log.Error("Earth geology: shipped data {0} is missing or damaged; regional geology is off for this session.", asset);
                        return null;
                    }
                }
                catalog.AttachRocks(rockMap, unmapped);
            }
            var blocks = RockBlocks.Resolve(api, log, core, p, catalog, grid, rulesText);
            if (blocks == null) return null;
            var model = core.Model;
            var session = new GeologySession(api, p, model, new RockWorld(catalog, model, p.NoiseSeed, p.GeologyTransitionBlocks), blocks, owner.NewDeposits, craterCarves);
            Ground(owner, api, log, core, p, session);
            Bauxite(api, log, core, owner.Passes, p, session);
            Report(owner, log, p, session);
            // rules 5 (EA-0190): vanilla's sand, gravel, beach and lake-bed layers on Earth's own rocks (again after vanilla
            // rebuilds its block layers, EarthGeology.AfterBlockLayersInit). Last (EA-0282): the only change to vanilla's state,
            // made once nothing can throw the session away
            var standIns = RockLayers.Pairs(catalog, blocks.Material);
            if (standIns.Count > 0)
                log.Notification("Earth geology: vanilla's sand, gravel, beach and lake-bed layers on {0} of Earth's rocks ({1} table entries; decision 0120).",
                    standIns.Count, RockLayers.Apply(api, standIns));
            return session;
        }

        /// <summary>Ground columns and their ore layers, when the world has them.</summary>
        static void Ground(EarthGeology owner, ICoreServerAPI api, ILogger log, EarthRoot core, EarthParams p, GeologySession session)
        {
            if (!GroundColumnFacts.Columns(p.GroundColumns)) return;
            if (p.GroundColumns != GroundColumns.RulesVersion)
                log.Warning("Earth ground columns: this world was saved with ground rules v{0}; this build has v{1}. Rules marked for a later version stay off in this world.", p.GroundColumns, GroundColumns.RulesVersion);
            // depth scale: the terrain's metres per block at sea level, then the world's Ground depth choice
            var curve = DepthCurve.For(p.GroundDepth, 1 / core.Model.Vertical.Slope(0), core.Model.SeaLevel);
            var replace = session.Blocks.ReplaceRock;
            var ground = EarthGround.TryCreate(api, curve, p.NoiseSeed, id => replace[id], GeologyDownloads.GroundSets(api, log, core, p), out string groundError);
            if (ground == null) { log.Error("Earth ground columns are off for this session ({0}); new chunks use regional geology only.", groundError); return; }
            log.Notification("Earth {0}.", ground.Summary);
            session.SetGround(ground, api.World.GetBlock(new AssetLocation("game:rock-bauxite"))?.Id ?? 0);
            if (OreLayerFacts.Layers(p.OreLayers)) session.SetLayers(Layers(owner, api, log, p, ground));
            log.Notification("Earth ground columns: soil rules v{0}, arid land (aridity index below {1}, river belts and floodplains excepted) has no topsoil.",
                p.SoilRules, SoilFertility.DryLandAridity);
        }

        /// <summary>Bauxite rules (decision 0119, EA-0244), in a world whose bauxite was chosen on the Earth tab (after the ground
        /// columns, whose strata rule it decides): vanilla's bauxite keeps vanilla's strata, also under ground columns; real
        /// bauxite treats them as ordinary rock and lays the catalogue's bauxite bodies, and the aluminosilicates start in regional
        /// rock. When the rules or the catalogue can't be read, vanilla's strata stay in new chunks (logged).</summary>
        static void Bauxite(ICoreServerAPI api, ILogger log, EarthRoot core, IPassState passes, EarthParams p, GeologySession session)
        {
            if (!BauxiteFacts.Chosen(p.BauxiteRules)) return;
            if (!p.RealBauxite)
            {
                session.SetBauxite(0, null, false);
                log.Notification("Earth bauxite rules v{0}: vanilla's bauxite, its strata wherever vanilla lays them{1}.", p.BauxiteRules,
                    session.Ground != null ? ", under the ground columns too; Earth's laterite and terra rossa lay none" : "");
                return;
            }
            string asset = RealBauxite.RulesAsset(p.BauxiteRules);
            BauxiteDeposits deposits = null;
            string summary;
            try
            {
                string text = api.Assets.TryGet(new AssetLocation(asset))?.ToText() ?? throw new System.IO.FileNotFoundException(asset + " is missing");
                var rules = new RealBauxite(text);
                if (rules.Version != p.BauxiteRules) throw new FormatException(asset + " declares rules v" + rules.Version);
                deposits = BauxiteDeposits.TryCreate(api, core, passes, p, rules, out summary);
            }
            catch (Exception e) when (e is FormatException or System.Text.Json.JsonException or System.IO.IOException)
            {
                summary = e.Message;
            }
            int bauxite = deposits != null ? api.World.GetBlock(new AssetLocation("game:rock-bauxite"))?.Id ?? 0 : 0;
            session.SetBauxite(bauxite, deposits, BauxiteFacts.RockAluminosilicates(p.BauxiteRules));
            if (deposits == null)
                log.Error("Earth real bauxite (rules v{0}) is off for this session ({1}); new chunks keep vanilla's bauxite strata wherever vanilla lays them.", p.BauxiteRules, summary);
            else
                log.Notification("Earth bauxite rules v{0} (real bauxite): {1}; vanilla's bauxite strata are ordinary rock{2}. Kyanite, sillimanite and andalusite start in regional rock.",
                    p.BauxiteRules, summary, session.Ground != null ? ", and Earth's laterite and terra rossa lay none" : "");
        }

        /// <summary>0060: the ore-layer rules for this world's ground columns, null (logged) when they cannot be read.</summary>
        static GeologySession.ILayers Layers(EarthGeology owner, ICoreServerAPI api, ILogger log, EarthParams p, EarthGround ground)
        {
            // decision 0002: each world reads the ore-layer rules it was made with (v4 or v5)
            int version = OreLayers.Supported(p.OreLayers);
            if (version != p.OreLayers)
                log.Warning("Earth ore layers: this world was saved with ore-layer rules v{0}; this build reads v{1} to v{2} and uses v{3} for new chunks.", p.OreLayers, OreLayers.OldestVersion, OreLayers.RulesVersion, version);
            string asset = OreLayers.RulesAsset(version);
            string text = api.Assets.TryGet(new AssetLocation(asset))?.ToText();
            try
            {
                if (text == null) throw new System.IO.FileNotFoundException(asset + " is missing");
                var rules = new OreLayers(text, ground.Model, loc => api.Assets.TryGet(new AssetLocation(loc))?.ToText());
                if (rules.Version != version) throw new FormatException(asset + " declares rules v" + rules.Version);
                var made = owner.NewLayers(api, rules, ground);
                ground.RewritePreservedStrata(api);
                log.Notification("Earth ore layers v{0}: deposits keep to their ground layers under either ore choice; the layer pass runs after the deposits (fire clay also as the underclay of a kept coal block).", version);
                return made;
            }
            catch (Exception e) when (e is FormatException or KeyNotFoundException or InvalidOperationException or System.Text.Json.JsonException or System.IO.FileNotFoundException)
            {
                log.Error("Earth ore layers are off for this session ({0}); new chunks keep deposits wherever their hosts are.", e.Message);
                return null;
            }
        }

        static void Report(EarthGeology owner, ILogger log, EarthParams p, GeologySession s)
        {
            var catalog = s.Catalog;
            var reference = s.Rock.Reference;
            if (!owner.HookState.Soil) log.Warning("Earth geology: the soil-layer hook is unavailable; surface sand/gravel cover and top-rock repair are skipped.");
            if (!owner.HookState.Deposits) log.Warning("Earth geology: the deposit hook is unavailable; clay, peat and salt use vanilla placement rules.");
            if (!owner.HookState.DepositColumns) log.Warning("Earth geology: the deposit-column hook is unavailable; gravel lenses may remain under clay/peat patches.");
            log.Notification("Earth geology v{0}: {4}, {1} reviewed regional envelope(s){2}. Subsurface thicknesses are synthesized; unknown bedrock preserves vanilla. Proxies: {3}",
                catalog.Version, catalog.Provinces.Count, reference != null ? string.Format(CultureInfo.InvariantCulture, ", bed boundaries below a smoothed reference surface (thickness scale {0:0} blocks), preserved {1}", reference.ThicknessScale, string.Join("/", catalog.Preserve)) : "", s.Blocks.Proxies,
                catalog.Rocks != null ? "the 30\" rock map " + catalog.Rocks.Name + " (full-resolution GLiM with Macrostrat's national maps; GUM's 0.5-degree cover classes)" : "GLiM + GUM 0.5-degree categories");
            log.Notification("Earth geology: ore geography is {0}. GA mudstone is not selected because its crushing recipe yields bauxite. Contact half-width {1:0} blocks.", p.RegionalOres ? "handled by regional ore rules" : "legacy native", s.Rock.ContactWidth);
            log.Notification("Earth geology: clay/peat use frequency multipliers (relief in metres, wetness index); missing salt evidence is unknown, positive surface-salt evidence is favoured.");
        }
    }
}
