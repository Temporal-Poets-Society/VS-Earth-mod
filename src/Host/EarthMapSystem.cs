using System;
using System.Globalization;
using System.IO;
using System.Linq;
using EarthMap.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace EarthMap
{
    /// <summary>
    /// Core of the mod, both sides: config, the per-world parameters (frozen into the savegame at world creation),
    /// the Earth data, spawn, network sync, live temperatures beyond vanilla's range, latitude, and /earth.
    /// </summary>
    public partial class EarthMapSystem : ModSystem
    {
        /// <summary>Aliases of EarthParams' save keys for Cylinder World and the ruler, which read them here.</summary>
        public const string SaveKey = EarthParams.SaveKey;
        public const string CreatingKey = EarthParams.CreatingKey;
        public const string CylinderRecordKey = EarthParams.CylinderRecordKey;

        /// <summary>World-config attributes Hydrology reads (its H2Filling.WorldVesselsKey and WorldVesselsWithQueryKey): Earth sets
        /// one on worlds whose river steps have sills, so Hydrology's communicating vessels may fill them (decision 0024); the
        /// second on worlds with the river query (pool layout 8 and later), which older Hydrology versions don't read
        /// (decision 0027). Pinned by tests/ReflectionContractTests.</summary>
        public const string HydrologyVesselsKey = "hydrologyFillVessels", HydrologyVesselsWithQueryKey = "hydrologyFillVesselsWithRiverQuery";

        const string ChannelName = "earth";
        const string ConfigFile = EarthConfigStore.FileName;

        /// <summary>
        /// Whether this start's save is an Earth world, asked where Earth's own start-up may not have run (CR-L1): the save holds
        /// enabled params (or params that can't be read), or it has none and is the new world of an Earth play style. A
        /// generation step that finds this true without <see cref="Params"/> stops the server rather than let vanilla generate.
        /// </summary>
        internal static bool ExpectsEarth(ICoreServerAPI api, bool newWorldAtStart)
        {
            var save = api.WorldManager.SaveGame;
            var saved = WorldOptions.TrySaved(save, out bool unreadable);
            if (saved != null || unreadable) return unreadable || saved.Enabled;
            return WorldOptions.CreatesEarth(newWorldAtStart, save.WorldType, save.PlayStyle, EarthConfigStore.ConfigEnabled(api));
        }

        public EarthMapConfig Config { get => root.Config; private set => root.Config = value; }
        readonly EarthRoot root = new();
        public EarthParams Params { get => root.Params; private set => root.Params = value; }
        public EarthData Data { get => root.Data; private set => root.Data = value; }
        /// <summary>Server: full terrain model. Client: climate only (no terrain data loaded).</summary>
        public TerrainModel Model { get => root.Model; private set => root.Model = value; }

        /// <summary>Server: what the host is told in chat. In the session that made the world, why its start isn't the Earth tab's
        /// coordinates (EarthSpawn.Choose) or why a new world with Earth settings stays vanilla (EA-0248); and the saved ones.</summary>
        HostNotices notices;
        public RegionalTreeCatalog RegionalTrees { get; private set; }
        /// <summary>Server: /earth, and the diagnostics the self-test runs too.</summary>
        internal EarthCommands Commands { get; private set; }

        readonly AstraTerraLongitude astraTerra = new();
        readonly AstraTerraLook astraTerraLook = new();

        /// <summary>
        /// Degrees east (-180..180) of the sky's meridian at world X, or null when Earth Map is not active in this world.
        /// Both sides, any thread. The meridian of the X column (EarthGeometry.SkyLonAt), the map's longitude at every
        /// latitude. Latitude stays the calendar's
        /// (OnGetLatitude); a position's map latitude and longitude are Model.Geometry.ToGeo.
        /// </summary>
        public double? LongitudeAt(double x) => root.LongitudeAt(x);

        /// <summary>
        /// The river flow query's version in this world (decision 0027): 1 where the world's pool layout is 8 (steps without
        /// sills, rapids reaches marked), 2 where it is 9 or newer (also RiverFlowAt: the rapids reaches' sources carry the
        /// river's flow), 3 where it is 11 or newer (decision 0046: every natural river column's top source carries the river's
        /// flow, calm ones as ordinary water), 0 otherwise. Hydrology uses its query rules only when this is 1 or more.
        /// </summary>
        public int RiverQueryVersion => Params?.Enabled == true && PoolLayoutFacts.Rivers(Params.RiverPoolLayout) && Model?.Rivers != null
            ? PoolLayoutFacts.RiverQueryVersion(Params.RiverPoolLayout) : 0;

        /// <summary>
        /// The river flow query (decision 0027, 0022 part A): whether the column is natural river water as generated (not a
        /// bank, land, a lake, the sea, an exit channel or anything dug later: it describes the river as generated), and if so
        /// whether its reach is a rapids reach (pool layout 11: whether the generator drew its top source as rapid water, at a rapids
        /// reach's drops and a curtain's lip), the water's fall
        /// per block along it and the river's discharge (m³/s). Server side, any thread; false when Earth is not active or
        /// RiverQueryVersion is 0.
        /// Every answer is the generator's, the same for the world's whole life, so a caller may keep it (Hydrology keeps
        /// each per column). Where this thread can't have that answer yet, it throws EarthMap.Core.RiverQueryNotReadyException
        /// instead of a guess: the column, or (pool layout 11) its chunk's settling, reads a GLO-90 tile not yet on this
        /// machine (generation fetches it; a query thread may not), the world's generation is not set up yet, or that
        /// chunk's settling failed a moment ago (RiverQuery.RetryMs). Nothing about the column follows from a call that
        /// threw; ask again later. Hydrology 0.6.2-rc.1 to rc.3 (and rc.4 as it stands) catch any exception from it, keep
        /// nothing and ask again at the column's next water update, logging the first failure once per world. (Before
        /// 2.0.0-rc.3 the model's rough guess was answered there, and Hydrology kept it.) RiverFlowAt and RiverSpanAt read
        /// the same column as this, so they can't miss a tile where this didn't: ask this first.
        /// </summary>
        public bool RiverAt(int x, int z, out bool rapids, out double slope, out double discharge)
        {
            rapids = false; slope = 0; discharge = 0;
            if (RiverQueryVersion < 1) return false;
            var model = Model;
            int missed = FineElevation.MissedReads;
            var c = model.GetColumn(x, z);
            // (pool layout 11: rapids only where the generator drew the top source as rapid water, at a rapids reach's drops and
            // a curtain's lip, so that Hydrology keeps the calm pools between them ordinary water: from the columns as the
            // generator settled them and the ramp words it drew from them; before, a rapids reach's whole length)
            if (c.River) rapids = !PoolLayoutFacts.DrawnRapids(Params.RiverPoolLayout) ? c.RapidsReach : riverQuery.DrawnRapid(x, z, c, modelColumn);
            // the columns read here (this one; pool layout 11 its neighbours too) are the generator's only where this thread
            // took no built-in height in place of a GLO-90 tile still to come (FineElevation.MissedReads): else no answer
            if (FineElevation.MissedReads != missed)
                throw new RiverQueryNotReadyException(string.Format(CultureInfo.InvariantCulture,
                    "Earth's river query has no answer for column ({0}, {1}) yet: a GLO-90 tile it reads is not on this machine yet; ask again later", x, z));
            if (!c.River) return false;
            // (the river query at the terrain's own source position: a companion's terrain expansion moves it)
            model.ProjectTerrain(x, z, out double sx, out double sz);
            // (EA-0131: a stream of the streams layer answers with its own reach's slope and discharge)
            if (model.Streams != null && model.StreamWaterAt(sx, sz, out var streamHit, out var streams))
            {
                slope = streams.ReachSlope(streamHit.Reach);
                discharge = streamHit.Q;
                return true;
            }
            if (!model.Rivers.Nearest(sx, sz, out var hit)) return true;
            slope = model.Rivers.ReachSlope(hit.Reach);
            discharge = hit.Q;
            return true;
        }

        // Pool layout 11's drawn rapid sources per chunk (EarthWorldGen.DrawnRapidSources, through RiverQuery), and the
        // model's column at a block position for it; made at StartServerSide
        RiverQuery riverQuery;
        System.Func<int, int, TerrainModel.Column> modelColumn;
        EarthWorldGen worldGen;
        int riverQueryFailed;

        /// <summary>
        /// The water a natural river column holds as the model has it: its bed (the top of the ground under the water) and its
        /// water surface (the top source; a ramp below a step lies one block above it). For telling the river's own water
        /// from other water in the same column (a channel on a bridge over the river, a cave pool under its bed): Hydrology
        /// applies its river rules only between them. Both are what the generator draws: in the pool layouts this answers for
        /// (8 on, no sills) settling never changes a river column's bed or surface (RiverSettling). Above the surface the
        /// surface pass adds the ramp below a step (one block), in pool layouts 8 and 9 a spill over the next step (one
        /// more; Hydrology's allowance of 2 covers both), and at a waterfall the curtain up to the upper water's surface.
        /// False where the column is no river, the query is off, or the column holds no water (a rock
        /// breaking a chute's surface: RiverQuery.Span; before 2.0.0-rc.3 its bed came back above its surface). Server
        /// side, any thread.
        /// </summary>
        public bool RiverSpanAt(int x, int z, out int bed, out int waterTop)
        {
            bed = waterTop = -1;
            if (RiverQueryVersion < 1) return false;
            return RiverQuery.Span(Model.GetColumn(x, z), out bed, out waterTop);
        }

        /// <summary>
        /// Query version 2 (pool layout 9): the river's flow at a natural river column, as the generator labels its sources
        /// (a rapids reach's; from version 3, pool layout 11, every river column's)
        /// (0 = north (-z), clockwise in 45° steps to 7 = north-west, the order of vanilla's flow variants n, ne, e, se, s,
        /// sw, w, nw); -1 where the column is no river or the version is below 2. Server side, any thread.
        /// </summary>
        public int RiverFlowAt(int x, int z)
        {
            if (RiverQueryVersion < 2) return -1;
            var c = Model.GetColumn(x, z);
            // (decision 0069 rule 4: still river water reports no flow, as its blocks carry none)
            return c.River && !c.Still ? EarthWorldGen.FlowDirIndex(c.FlowX, c.FlowZ) : -1;
        }

        /// <summary>
        /// What the prospecting pick reads of several ores at one place (EA-0414): for each deposit code the same two numbers, bit for
        /// bit, as its generator's <c>GetPropickReading</c>, with the place's ground and rock looked up once for all. Whichever of
        /// Earth's ores this world has answers (the real ores, or the ore maps). NaN for a code whose deposit is not Earth's: ask
        /// that one itself. False, with nothing filled in, where Earth lays no ores. Server side, any thread; it keeps
        /// nothing that the pick's own question would not keep.
        /// </summary>
        /// <param name="pos">The place, at the height the pick is used at: parts of 1,000 are counted from there down.</param>
        /// <param name="blockColumn">The pick's simulated rock column, read only where Earth keeps vanilla strata; may be null.</param>
        /// <param name="ppt">As long as <paramref name="codes"/>: the ore to expect in the column, in parts of 1,000.</param>
        /// <param name="totalFactor">As long: how good the place is, 0 to 1.</param>
        public bool OresAt(BlockPos pos, int[] blockColumn, string[] codes, double[] ppt, double[] totalFactor)
            => sapi != null && (sapi.ModLoader.GetModSystem<EarthRealOres>()?.Readings(pos, codes, ppt, totalFactor) == true
                || sapi.ModLoader.GetModSystem<EarthOres>()?.Readings(pos, blockColumn, codes, ppt, totalFactor) == true);

        /// <summary>Whether this side's sun follows Earth's meridians (AstraTerra took them and its LongitudeAwareSun is on),
        /// so local solar time is the calendar's hour plus the longitude / 15.</summary>
        public bool SkyFollowsLongitude => astraTerra.SunFollowsLongitude;

        ICoreServerAPI sapi;
        ICoreClientAPI capi;
        IServerNetworkChannel serverChannel;

        // after Cylinder World's core (0.01), so its geometry is ready at WorldReady
        public override double ExecuteOrder() => 0.05;

        public override void Start(ICoreAPI api)
        {
            root.Api = api;
            root.Stopping = stopping.Token;
            climateHooks = new EarthClimateHooks(root);
            // fauna and plants first: their wiring cannot throw, and a failure further down must not leave them unwired
            api.ModLoader.GetModSystem<EarthFaunaSystem>()?.Wire(root, PatchVanilla.FaunaBinder(api, Mod));
            api.ModLoader.GetModSystem<EarthPlants>()?.Wire(root, PatchVanilla.PlantsBinder(api, Mod), PlacementLookup(api));
            // Wire each adapter before its own Start (0.06 and later) and before the lapse binds below:
            // an exception from Harmony there must not leave them unwired
            api.ModLoader.GetModSystem<EarthThunder>()?.Wire(root, PatchVanilla.Binder(api, Mod, PatchVanilla.ThunderTable, PatchVanilla.Feature.Thunder));
            // (on a client SnowMeltLight is in the loader's list too, unstarted: the hand-off sets two fields nothing reads)
            api.ModLoader.GetModSystem<SnowMeltLight>()?.Wire(root, PatchVanilla.Binder(api, Mod, PatchVanilla.SnowMeltLightTable, PatchVanilla.Feature.SnowMeltLight));
            api.ModLoader.GetModSystem<EarthWeather>()?.Wire(root, SeasonsReport);
            api.ModLoader.GetModSystem<EarthElevationSystem>()?.Wire(root);
            api.ModLoader.GetModSystem<EarthWorldGen>()?.Wire(root);
            IPassState passes = api.ModLoader.GetModSystem<EarthWorldGen>();
            var volcanoes = api.ModLoader.GetModSystem<EarthVolcanoes>();
            // Server-only adapters are absent on clients, so null-conditional Wire calls evaluate no arguments.
            var vanillaOres = new OreVanilla.Tables();
            api.ModLoader.GetModSystem<EarthGeology>()?.Wire(root, passes, PatchVanilla.GeologyBinder(api, Mod),
                (serverApi, rules, ground, geology) => new EarthOreLayers(serverApi, rules, ground, geology.RebuildLayerTable, (x, z, d, top) => geology.RegionalRock(x, z, d, top), vanillaOres, geology.HookState.DepositColumns, geology.NoiseSeed),
                session => new DepositFilter(session),
                (serverApi, gen, p, version) => EarthOreLayers.PruneDeposits(serverApi, gen, EarthOreLayers.EarthDeposits.Of(p, version)),
                vanillaOres, volcanoes.CraterCarves);
            api.ModLoader.GetModSystem<EarthOres>()?.Wire(root, passes, PatchVanilla.OresBinder(api, Mod), vanillaOres);
            api.ModLoader.GetModSystem<EarthRealOres>()?.Wire(root, passes);
            api.ModLoader.GetModSystem<EarthDepositDepths>()?.Wire(root, PatchVanilla.DepositDepthsBinder(api, Mod));
            api.ModLoader.GetModSystem<EarthVanillaStrata>()?.Wire(root, passes, PatchVanilla.VanillaStrataBinder(api, Mod));
            api.ModLoader.GetModSystem<EarthWaterTable>()?.Wire(root, passes, BlockLayerAdjustments.SoilClassAt);
            api.ModLoader.GetModSystem<EarthForestFloorSoilSystem>()?.Wire(root);
            api.ModLoader.GetModSystem<EarthPlacement>()?.Wire(root, PatchVanilla.PlacementBinder(api, Mod));
            api.ModLoader.GetModSystem<EarthCreativeDate>()?.Wire(PatchVanilla.Binder(api, Mod, PatchVanilla.CreativeDateTable, null));
            volcanoes?.Wire(passes);
            api.ModLoader.GetModSystem<EarthWorldGen>()?.Wire(volcanoes.InCrater);
            api.ModLoader.GetModSystem<EarthSprings>()?.Wire(root, passes, volcanoes.InCrater);
            // Climate rules v2: the prefixes go in before anything compiles vanilla's altitude adjustment into
            // its own code; they do nothing until a world with those rules is loaded (ClimateLapse.Use)
            var bindLapse = PatchVanilla.Binder(api, Mod, PatchVanilla.ClimateLapseTable, null);
            ClimateLapse.Patch(h => bindLapse(h));
        }

        /// <summary>The placement catalogue as EarthPlacement holds it when called (the plants call it when they initialise).</summary>
        static System.Func<PlacementCatalogue> PlacementLookup(ICoreAPI api) => () => api.ModLoader.GetModSystem<EarthPlacement>()?.Catalogue;

        // ------------------------------------------------------------------------------------------ server

        /// <summary>ER-16 (code review 14 November 2026): cancelled when this server stops (its shutdown phase, which a stop from
        /// another thread enters while this one still waits) or this system is disposed. The first start's downloads (the
        /// data store, the 30" ground sets, the GLO-90 release files) take it, so leaving a world that is still loading no
        /// longer waits for some hundred MB; a cancelled download leaves its .part, which the next start resumes.</summary>
        readonly System.Threading.CancellationTokenSource stopping = new();

        /// <summary>
        /// ER-18 (code review 14 November 2026): this side's <see cref="Params"/> are set, on the main thread: the server's at
        /// the end of its WorldReady step (an Earth world's once its data and model are there; a vanilla world's disabled
        /// ones), a client's when the server's arrive. The systems that build from them (the weather, thunder, the snow
        /// relight) act on it at once; before, each found them by a 0.5-5 s poll, so the
        /// weather was vanilla's until its first poll and a client could reload its shaders a second time.
        /// </summary>
        public event System.Action<EarthParams> ParamsReady { add => root.ParamsReady += value; remove => root.ParamsReady -= value; }

        void RaiseParamsReady(EarthParams p) => root.RaiseParamsReady(p, Mod.Logger);

        void StopDownloads()
        {
            try { stopping.Cancel(); } catch (ObjectDisposedException) { }
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            root.ServerApi = api;
            // (the "{0}" keeps a brace in a line from breaking the log's formatting)
            var screen = new LoadingScreenLines(line => Mod.Logger.StoryEvent("{0}", line));
            root.Screen = (line, progress) => screen.Say(line, progress);
            // (EA-0247) every world, Earth's or not: the world list's Edit button can open it again after this start's save
            var menuFixed = EarthWorldOptions.MakeMenuReadable(api.WorldManager.SaveGame.WorldConfiguration, out var menuKept);
            if (menuFixed.Count > 0)
                Mod.Logger.Notification("Earth: {0} rewritten (\" as ″, \\ as /) so that the world list's Edit button can open this world; Earth reads them the same (EA-0247).",
                    string.Join(", ", menuFixed));
            if (menuKept.Count > 0)
                Mod.Logger.Warning("Earth: {0} hold a \" or \\, which the world list's Edit button can't read, but Earth would read them differently rewritten, so they are left as they are (EA-0247).",
                    string.Join(", ", menuKept));
            api.Event.ServerRunPhase(EnumServerRunPhase.Shutdown, StopDownloads);
            root.NewWorldAtStart = WorldOptions.IsNewWorld(api.WorldManager.SaveGame);
            // the river query's drawn rapids: not ready (null) while EarthWorldGen isn't there; a chunk whose settling throws
            // is said once a session (its next tries are RiverQuery.RetryMs apart)
            riverQuery = new RiverQuery((cx, cz) => (worldGen ??= sapi.ModLoader.GetModSystem<EarthWorldGen>())?.DrawnRapidSources(cx, cz),
                failed: (cx, cz, e) =>
                {
                    if (System.Threading.Interlocked.Exchange(ref riverQueryFailed, 1) == 0)
                        Mod.Logger.Warning("Earth's river query: the drawn rapids of chunk ({0}, {1}) could not be had; such a chunk is asked again {2} s later (said once): {3}",
                            cx, cz, RiverQuery.RetryMs / 1000, e);
                });
            // (a neighbouring chunk's stored columns where they are there: the generator's own, ColumnStore)
            modelColumn = (x, z) => ColumnStore.Near(Model, x, z);
            Config = EarthConfigStore.Load(api, Mod.Logger, out configUnreadable);
            RequiredMods.EnsureForWorld(api, Config.Enabled);
            var fauna = api.ModLoader.GetModSystem<EarthFaunaSystem>();
            if (fauna != null) fauna.RangeProfile = Config.FaunaRangeProfile;
            serverChannel = api.Network.RegisterChannel(ChannelName).RegisterMessageType<EarthParams>();
            var save = api.WorldManager.SaveGame;
            if (save.GetData(SaveKey) == null && WorldOptions.CreatesEarth(root.NewWorldAtStart, save.WorldType, save.PlayStyle, Config.Enabled))
            {
                // the Earth tab's size, before the game builds the map from the save (decision 0023)
                try { Mod.Logger.Notification(EarthWorldOptions.ApplySize(api)); }
                catch (Exception e) { Mod.Logger.Error("Could not set the world size from the Earth tab ({0}); this world keeps the World generation tab's size.", e.Message); }
            }
            // WorldReady: the real map size is known and Cylinder World has set up its geometry; worldgen starts after this
            api.Event.ServerRunPhase(EnumServerRunPhase.WorldReady, () =>
            {
                // (ER-16, Fable's re-review) a first-start download the server's stop cancelled ends the step quietly: the server is
                // stopping anyway, nothing is saved, and the .part resumes at the next start
                try { InitWorld(); }
                catch (OperationCanceledException) when (stopping.IsCancellationRequested)
                {
                    Mod.Logger.Notification("Earth: a download stopped with the server; it resumes at the next start (the world is unchanged).");
                }
            });
            api.Event.PlayerJoin += plr => { if (Params != null) serverChannel.SendPacket(Params.ForPlayers(), plr); };   // without the seed (SU-0017)
            notices = new HostNotices(save, Mod.Logger);
            api.Event.PlayerNowPlaying += notices.NowPlaying;
            StartSeasonsServer(api);
            Commands = new EarthCommands(this, root, api, Mod.Logger);
            Commands.Register(api);
            // after every mod's Start(): vanilla's season handler (ModTemperature) subscribes there and overwrites the live temperature
            api.Event.OnGetClimate += climateHooks.OnGetClimate;
        }

        /// <summary>
        /// WorldReady (the real map size is known and Cylinder World has set up its geometry; world generation starts after
        /// this): the world's parameters (a new world's computed and frozen, a saved world's repaired where they can't make
        /// terrain), the settings applied at every start, the Earth data, the one-shot upgrades asked for in earth.json, then
        /// the model and what hangs on it.
        /// </summary>
        void InitWorld()
        {
            // (the required providers were checked in StartServerSide: a refusal there stops the server before this phase)
            try { string fixedSize = DungeonMapSize.Fix(sapi, PatchVanilla.DungeonBinder(sapi, Mod)); if (fixedSize != null) Mod.Logger.Notification(fixedSize); }
            catch (Exception e) { Mod.Logger.Warning("Tiled dungeons: could not update their map size ({0}).", e.Message); }
            var save = sapi.WorldManager.SaveGame;
            // Earth needs Cylinder World (decision 0023); its geometry is set up by now (WorldReady, after its core)
            var cw = CylinderCompat.TryGet(sapi);
            EarthParams p;
            bool fresh;
            try
            {
                p = ResolveParams(save, cw, out fresh);
                // (EA-0119, decision 0122) a world made before Earth 2.0.0: its rules are gone from this build, so it is refused
                // before anything of it is repaired, upgraded or generated (the world is left as it was)
                if (p.Enabled && !fresh && p.OlderThanSupported() is string older)
                {
                    Refuse(older);
                    return;
                }
                RepairSaved(p, save, cw);
            }
            catch (MissingMemberException e)
            {
                // CylinderCompat's getters throw this when Cylinder World renamed a member Earth reads: one named line and the
                // server stops (it crashed here before without saying why; CR-W10)
                Refuse("the installed Cylinder World no longer has a member Earth reads (" + e.Message + "); install a Cylinder World version this Earth Map supports");
                return;
            }
            root.CreatedThisStart = fresh;
            // (the Fable reviewer's note on 854af7b) an Earth world never runs on the defaults of an earth.json that can't be
            // read: a new one would freeze them for good, a saved one could fetch its data from GitHub instead of the file's
            // mirror; a vanilla world goes on
            if (p.Enabled && configUnreadable != null)
            {
                Refuse("earth.json can't be read (" + configUnreadable + "); fix it, or delete it to start from the defaults (the world is unchanged)");
                return;
            }
            if (p.Enabled && !fresh && (p.RulesNewerThanBuild() is { Count: > 0 } || p.HasUnknownFields))
            {
                // ER-05: an older build would make its own (older) rules' chunks in this world for good; FP-04: a newer Earth's
                // new rules come as fields this build doesn't know, which no saved number shows
                var newer = p.RulesNewerThanBuild();
                string by = p.LastSavedWith != null && p.LastSavedWith != Mod.Info.Version ? p.LastSavedWith : "a version after " + Mod.Info.Version;
                string what = newer.Count > 0 ? "its " + string.Join(", ", newer) + " are newer than this build's (" + Mod.Info.Version + ")"
                    : "it holds settings this build (" + Mod.Info.Version + ") doesn't know";
                Refuse("this world was saved by a newer Earth (" + by + "): " + what + "; open it with that version or newer (the world is unchanged)");
                return;
            }
            if (p.Enabled)
            {
                // record only (ER-05): which Earth made the world, which last started it
                bool changed = false;
                if (fresh && p.CreatedWith == null) { p.CreatedWith = Mod.Info.Version; changed = true; }
                if (p.LastSavedWith != Mod.Info.Version) { p.LastSavedWith = Mod.Info.Version; changed = true; }
                if (changed && !fresh) save.StoreData(SaveKey, SerializerUtil.Serialize(p));
            }
            ApplyRuntime(p);
            Params = p;
            // decision 0077: this world's crafting rules, before the server builds the asset packet its clients get
            EarthCrafting.Apply(sapi, p, Mod.Logger);
            if (!p.Enabled) { RaiseParamsReady(p); return; }
            // (SU-0009 to SU-0011, SU-0018) before the world's first column
            BusyServer.Start(sapi, h => PatchVanilla.For(sapi, Mod, h).Apply(PatchVanilla.BusyServerTable()), Mod.Logger);
            // (SU-0022) and before the game makes the land at the middle of the map; its own handler comes first in WorldgenStartup
            if (OneMiddleColumn.Ask() is string line) Mod.Logger.Warning("{0}", line);
            sapi.Event.WorldgenStartup += OneMiddleColumn.PutBack;
            // CR-L1: Earth's generation registers its set-up in its own StartServerSide; where that threw (the game's mod loader
            // logs it and goes on), this world's generation is never set up and vanilla's terrain would fill an Earth world
            if (sapi.ModLoader.GetModSystem<EarthWorldGen>()?.Started != true)
                Refuse("Earth's world generation did not start (its error is logged above)");
            AnnounceSavedRules(p, save);
            // the data first (it reads no params): a start that can't have it stops before any one-shot is applied, and the
            // one-shots that read it (the climate fix, the summits) find it loaded (Codex round 3 item 2, review A2); a saved
            // world needs the store files its rules read (review A5)
            LoadedData(fresh ? null : p);
            // ER-07: a world created in this start takes no one-shot (they are for older worlds)
            // (FP-09: the flags a new world skips are reset in earth.json with its first save, so its later starts don't apply them)
            var upgrades = new WorldUpgrades(new GameUpgradeHost(root, sapi, () => LoadedData()), Mod.Logger, fresh);
            upgrades.Layout(p);
            ReportDataMismatch(p);
            // Terrain versions must be upgraded before constructing the model (regional upgrades run later).
            upgrades.Terrain(p);
            if (!BuildAndAttachModel(p, out long modelMs)) return;
            upgrades.Regional(p);
            LoadRegionalTrees(p);
            if (Model.Rivers != null) Mod.Logger.Notification("Earth Map: {0} river segments (navigable from {1} m³/s, streams: {2} down to {3} m³/s; river width {5}) indexed in {4} ms",
                Model.Rivers.SegmentCount, Model.Rivers.MinQ, Model.Rivers.StreamMode, Model.Rivers.StreamMinQ, modelMs,
                Model.Rivers.WidthMultiplier > 0
                    ? "×" + Model.Rivers.WidthMultiplier.ToString("0.##", CultureInfo.InvariantCulture) + " of 1:10's, the floor ×"
                        + Model.Rivers.FloorFactor.ToString("0.00", CultureInfo.InvariantCulture) + " in blocks (decision 0095)"
                    : "as 1:10's in blocks (2.1's widths)");
            if (Model.Rivers != null && p.CoarseRiverRules >= 1)
                Mod.Logger.Notification("Earth rivers: coarse river rules {0} (decision 0098): rivers from {1} m³/s, one-block streams from {2}{3}{4}.",
                    p.CoarseRiverRules, Model.Rivers.MinQ, Model.Rivers.StreamMinQ,
                    p.CoarseRiverRules >= 2 ? $"; {Model.Rivers.RiversToTheirEnd} reaches below a river drawn as a river" : "",
                    p.CoarseRiverRules >= 2 ? $"; {Model.Rivers.HeadStreamCount} rivers with a head stream, {Model.Rivers.HeadStreamKm.ToString("0", CultureInfo.InvariantCulture)} km" : "");
            if (Model.Rivers?.UnconvergedBasins > 0)
                Mod.Logger.Warning("Earth rivers: the pool layout of {0} river basin(s) had not settled when its rounds ran out; a tributary may stand above its main river at a confluence there (CR-R7).",
                    Model.Rivers.UnconvergedBasins);
            // what only start-up read (the reaches, the laid-out courses): ~200 MB and ~4 M objects less for every full collection
            // while the world runs (decision 0025); the river audit builds them again when asked
            Model.Rivers?.ReleaseStartupData();
            Data.ReleaseRivers();

            // Earth Map extends temperatures from the real climate; Cylinder World's own extension would add its curve on top
            if (p.ExtendTemperature && !cw.TrySet("ExtendTemperature", false)) Mod.Logger.Warning("Could not turn off Cylinder World's temperature extension.");

            if (fresh) FinishNewWorld(p, save, cw);
            notices.AddSaved();
            notices.Warn(EarthWeather.RoughSeasNotice(sapi.ModLoader.IsModEnabled(EarthWeather.RoughSeasId), p.Weather));
            // (EA-0144) the monthly temperature layer, where this world's rules read it: fetched and opened before the game runs
            LoadSeasons(p);
            Mod.Logger.Notification("Earth Map: spawn at {0} (x={1} z={2}); world centre meridian {3}; wrapping with Cylinder World, seam through the Bering Strait",
                FormatLatLon(p.SpawnLat, p.SpawnLon), p.SpawnX, p.SpawnZ, Coordinates.FormatLon(Model.Geometry.CenterLon));
            if (!sapi.ModLoader.IsModEnabled("wmap"))
                Mod.Logger.Notification("Earth Map: Wmap is not installed. Earth works without it, but Wmap's charts and far terrain are recommended (decision 0023).");
            RaiseParamsReady(p);
        }

        /// <summary>An Earth world this server can't open as it was made: one error line, the server stops (the RequiredMods
        /// pattern: the exception also ends the rest of this WorldReady step, and nothing of the world is saved before the
        /// game runs).</summary>
        /// <summary>The parser's error when earth.json is there but can't be read (EarthConfigStore.Load), else null.</summary>
        string configUnreadable;

        void Refuse(string why)
        {
            string message = "Earth cannot load this world: " + why + ". The server stops, so that this Earth world never generates " +
                "chunks without Earth's terrain.";
            Mod.Logger.Error("{0}", message);
            sapi.Server.ShutDown();
            throw new InvalidOperationException(message);
        }

        /// <summary>This side's claim on vanilla's patched climate adjustments (ClimateLapse): the real lapse from climate rules 2,
        /// also the real rainfall from rules 3 (decision 0031's test profiles).</summary>
        void UseClimateRules(EarthParams p, TerrainModel model)
            => ClimateLapse.Use(this, p.ClimateRules >= TerrainModel.RealLapseRules ? model.Vertical : null, p.ClimateRules >= TerrainRules.RealRainRules);

        /// <summary>This side's sky longitude (LongitudeAt) from the world's layout, and AstraTerra told about it if it can take it.</summary>
        void UseSkyLongitude(EarthParams p, ICoreAPI api)
        {
            root.SetSky(p.BuildGeometry());
            astraTerra.Bind(api, LongitudeAt, Mod.Logger);
        }

        public override void Dispose()
        {
            StopDownloads();
            root.ClearParamsReady();
            Seasons?.Dispose();
            Seasons = null;
            // (Fable's final pass before 2.0.0) the store's repair hook holds this system, and with it a closed single-player
            // world's data and model, until the next world sets it
            EarthDataStore.Repair = null;
            if (sapi != null) { BusyServer.Stop(); OneMiddleColumn.PutBack(); }
            ClimateLapse.Use(this, null);
            astraTerra.Clear();
            root.SetSky(null);
            RestoreSeaLevel();
            base.Dispose();
        }

        // ------------------------------------------------------------------------------------------ temperature


        /// <summary>The climate hook (both sides): temperatures beyond vanilla's range and each place's real seasons.</summary>
        EarthClimateHooks climateHooks;
        /// <summary>(Decision 0086) /earthweather's line on the seasons rules here (EarthClimateHooks.Report).</summary>
        internal string SeasonsReport(BlockPos pos, double totalDays) => climateHooks.Report(pos, totalDays);

        // ---------------------------------- formatting: the coordinate format other mods call

        public static string FormatLatLon(double lat, double lon) => Coordinates.FormatLatLon(lat, lon);

        // Every system's StartPre runs before any Start, so the bootstrap (-0.05) is wired before its Start binds the
        // sea-level deposits; it holds the root, whose config and new-world fact StartServerSide sets before WorldReady.
        public override void StartPre(ICoreAPI api)
        {
            api.ModLoader.GetModSystem<EarthVerticalBootstrap>()?.Wire(root,
                PatchVanilla.Binder(api, Mod, PatchVanilla.SealevelTable, null),
                capi => SeasonTintAltitude.Start(capi, Mod.Logger, PatchVanilla.Binder(capi, Mod, PatchVanilla.SeasonTintTable, PatchVanilla.Feature.SeasonTint)));
        }
    }
}
