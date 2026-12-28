using System;
using System.Collections.Generic;
using System.Threading;
using EarthMap.Core;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using Vintagestory.ServerMods;

namespace EarthMap
{
    /// <summary>
    /// Earth's rock in the game (server only; decision 0109's layout): binds vanilla's strata, soil and deposit passes, sets
    /// up each world's rock (<see cref="GeologySetup"/>, into a <see cref="GeologySession"/>) and hands each pass and query
    /// to its class: <see cref="StrataPass"/>, <see cref="CoverPass"/>, <see cref="GroundPass"/>, <see cref="DepositFilter"/>,
    /// <see cref="RockQueries"/>, <see cref="GeologyReport"/>. Generation follows the world's saved geology rules version; each
    /// version's mechanics are chosen once (Core's <see cref="GeologyVersion"/>). EarthOres owns the ore generation.
    /// World Map reads <see cref="RegionalRock"/> by reflection (docs/REFLECTION-SURFACE.md).
    /// </summary>
    public sealed class EarthGeology : ModSystem
    {
        const string HarmonyId = "earth.regionalgeology";
        internal static EarthGeology instance;
        ICoreServerAPI api;
        EarthRoot root;
        IPassState passes;
        System.Func<int, int, bool> craterCarves;
        System.Func<Harmony, Hooks> binder;
        System.Func<ICoreServerAPI, OreLayers, EarthGround, EarthGeology, GeologySession.ILayers> newLayers;
        System.Func<GeologySession, GeologySession.IDeposits> newDeposits;
        System.Action<ICoreServerAPI, GenDeposits, EarthParams, int> pruneAfterReload;
        EarthOres.IVanillaTables vanillaOres;
        internal void Wire(EarthRoot root, IPassState passes, System.Func<Harmony, Hooks> binder,
            System.Func<ICoreServerAPI, OreLayers, EarthGround, EarthGeology, GeologySession.ILayers> newLayers, System.Func<GeologySession, GeologySession.IDeposits> newDeposits,
            System.Action<ICoreServerAPI, GenDeposits, EarthParams, int> pruneAfterReload, EarthOres.IVanillaTables vanillaOres, System.Func<int, int, bool> craterCarves)
        { this.root = root; this.passes = passes; this.binder = binder; this.newLayers = newLayers; this.newDeposits = newDeposits; this.pruneAfterReload = pruneAfterReload; this.vanillaOres = vanillaOres; this.craterCarves = craterCarves; }
        internal readonly record struct Hooks(bool Strata, bool Soil, bool Deposits, bool DepositColumns);
        internal IPassState Passes => passes;
        internal GeologySession.ILayers NewLayers(ICoreServerAPI api, OreLayers rules, EarthGround ground) => newLayers(api, rules, ground, this);
        internal System.Func<GeologySession, GeologySession.IDeposits> NewDeposits => newDeposits;
        Harmony harmony;
        /// <summary>The world's rock, null while regional geology is off.</summary>
        GeologySession session;
        int generationErrors, pickFilterErrors, pickStrataErrors;

        /// <summary>Which of vanilla's passes are bound on this game version (PatchVanilla's GeologyTable); the hook after
        /// vanilla's deposit pass (PatchVanilla's GeologyDepositColumns) is the only place <see cref="AfterDepositLayers"/>
        /// is raised, so rules v4's deposit catalogue needs it.</summary>
        internal Hooks HookState { get; private set; }

        public bool Active => session != null;
        public RegionalGeologyCatalog Catalog => session?.Catalog;
        /// <summary>Rules version this world generates with (0 when inactive).</summary>
        public int ActiveRulesVersion => session?.Version ?? 0;
        /// <summary>Rules 5 (EA-0190): this session's rocks with a layer stand-in (<see cref="RockLayers"/>), for the self-test.</summary>
        internal List<(int Rock, int StandIn)> RockLayerPairs => session is { } s ? RockLayers.Pairs(s.Catalog, s.Blocks.Material) : new List<(int, int)>();
        /// <summary>0060: ores in their ground layer, null when off.</summary>
        internal GeologySession.ILayers Layers => session?.Layers;
        /// <summary>The ground-columns model, null when ground columns are off in this world.</summary>
        internal GroundColumns GroundModel => session?.Ground?.Model;

        public override double ExecuteOrder() => 0.35;
        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            this.api = api;
            instance = this;
            harmony = new Harmony(HarmonyId);
            // the hooks on vanilla's strata, soil and deposit passes, and (optional) the GA child-grade clamp again after /wgen
            // regen: PatchVanilla's GeologyTable, each part off on its own when this game version lacks its method
            HookState = binder(harmony);
            api.Event.ServerRunPhase(EnumServerRunPhase.WorldReady, InitWorld);
            api.Event.MapRegionGeneration(MaskSaltMap, "standard");
        }

        void InitWorld()
        {
            session = null;
            var p = root?.Params;
            if (p?.Enabled != true || !p.RegionalGeology || root.Model == null) return;
            // only change deposit generators in regional Earth worlds
            try { GeologyAdditionsGrades.Normalize(api, Mod.Logger, vanillaOres); }
            catch (Exception e) { Mod.Logger.Warning("Earth GA child-grade compatibility adapter was not applied: {0}", e.Message); }
            try { session = GeologySetup.Create(this, api, Mod.Logger, root, p, craterCarves); }
            catch (Exception e)
            {
                session = null;
                Mod.Logger.Error("Earth regional geology is off for this session after an unexpected error; new chunks use vanilla rock strata. {0}", e);
            }
            // 0102, 0120: galena in crystalline rock, malachite in copper rock, with vanilla ores and the rules that include them
            if (Active)
                try { VanillaOreHosts.Start(api, Mod.Logger, VanillaOreHosts.For(p, ActiveRulesVersion), vanillaOres); }
                catch (Exception e) { Mod.Logger.Warning("Earth geology: the added hosts of vanilla's ores were not added; vanilla's hosts stay: {0}", e.Message); }
        }

        /// <summary>(Decision 0083; FP-02) The parts of regional geology this world's saved rules use that are off this session,
        /// for EarthWorldGen's check before the first chunk; each logged its own line when it went off.</summary>
        internal void FeaturesOff(EarthParams p, List<string> off)
        {
            if (!p.RegionalGeology || root?.Model == null) return;
            var s = session;
            if (s == null) { off.Add("regional geology (its line is above)"); return; }
            if (s.Blocks.Lost.Count > 0) off.Add("regional geology's rocks as generated (" + string.Join(", ", s.Blocks.Lost) + ": their block no longer exists)");
            if (GroundColumnFacts.Columns(p.GroundColumns) && s.Ground == null) off.Add("ground columns (their line is above)");
            if (OreLayerFacts.Layers(p.OreLayers) && s.Ground != null && s.Layers == null) off.Add("ore layers (their line is above)");
            if (!HookState.Soil) off.Add("regional geology's surface cover (vanilla's soil-layer hook is missing on this game version)");
            if (!HookState.Deposits) off.Add("regional geology's clay, peat and salt placement (vanilla's deposit hook is missing on this game version)");
            if (!HookState.DepositColumns) off.Add("regional geology's deposit layers (vanilla's deposit-column hook is missing on this game version)");
        }

        void MaskSaltMap(IMapRegion region, int regionX, int regionZ, ITreeAttribute chunkGenParams = null) => session?.Deposits.MaskSaltMap(region, regionX, regionZ);

        /// <summary>After every deposit reload (/wgen regen): Earth's own deposits sorted out again, Geology Additions' grades
        /// clamped again, and the added hosts of vanilla's ores added again.</summary>
        internal static void AfterDepositReload(GenDeposits __instance)
        {
            var self = instance;
            // 0060: the reload brings Earth's layer deposits back; only ore-layer worlds keep them (and Earth's ore and gem
            // deposits only worlds of their deposit set)
            if (self != null) try { self.pruneAfterReload(self.api, __instance, self.root?.Params, self.Layers?.Rules.Version ?? 0); } catch (Exception e) { self.Mod.Logger.Warning("Earth geology: sorting out Earth's own deposits after a deposit reload failed: {0}", e.Message); }
            if (self?.root?.Params?.Enabled != true || !self.root.Params.RegionalGeology) return;
            self.Layers?.Unbind(); // 0060: the deposit blocks are bound again at the next chunk
            try { GeologyAdditionsGrades.Normalize(self.api, self.Mod.Logger, self.vanillaOres, __instance); }
            catch (Exception e) { self.Mod.Logger.Warning("Earth GA child-grade compatibility adapter was not re-applied after a deposit reload: {0}", e.Message); }
            // 0102, 0120: the reload made vanilla's generators again, without the added hosts (the pick keeps its own)
            if (self.Active)
                try { VanillaOreHosts.AddAgain(self.api, __instance, VanillaOreHosts.For(self.root.Params, self.ActiveRulesVersion), self.Mod.Logger, self.vanillaOres); }
                catch (Exception e) { self.Mod.Logger.Warning("Earth geology: the added hosts of vanilla's ores were not added again after a deposit reload: {0}", e.Message); }
        }

        /// <summary>ER-08: a pass that threw for a chunk column refuses the world as the terrain does (EarthWorldGen.FailedPass: the
        /// chunk is made again at the next start, the server stops); throws (but for a second failure of a chunk made anew, FP-14,
        /// which goes on).</summary>
        void ReportGenerationError(string pass, IServerChunk[] chunks, int chunkX, int chunkZ, Exception e)
        {
            Interlocked.Increment(ref generationErrors);
            passes.FailedPass("geology (" + pass + ")", chunks, chunkX, chunkZ, e);
        }

        // ------------------------------------------------------------------ vanilla's passes

        /// <summary>After vanilla's rock strata: the regional strata pass.</summary>
        internal static void AfterStrata([HarmonyArgument(0)] IChunkColumnGenerateRequest request)
        {
            var self = instance; var s = self?.session;
            if (s == null) return;
            // (FP-13) a chunk in flight after a refusal is noted and stops here
            self.passes.ThrowIfRefusedChunk(request.Chunks, request.ChunkX, request.ChunkZ);
            // (FP-11/FP-12) generation: this thread may wait for GLO-90 tiles
            using var fetch = FineElevation.Generating();
            try { s.Strata.Apply(request); }
            catch (Exception e) { self.ReportGenerationError("rock strata", request.Chunks, request.ChunkX, request.ChunkZ, e); }
        }

        /// <summary>(EA-0344) After each column of vanilla's rock strata: the regional rock in the column the prospecting pick
        /// simulates, before it simulates ores there. The world's chunks go on to <see cref="AfterStrata"/>; with ground columns
        /// the ore layers make the pick's column (<see cref="GeologySession.ILayers.Reading"/>).</summary>
        internal static void AfterStrataColumn([HarmonyArgument(0)] IServerChunk[] chunks, [HarmonyArgument(1)] int chunkX, [HarmonyArgument(2)] int chunkZ,
            [HarmonyArgument(3)] int lx, [HarmonyArgument(4)] int lz)
        {
            if (chunks[0] is not ProPickWorkSpace.DummyChunk) return;
            var self = instance; var s = self?.session;
            if (s == null || s.Ground != null) return;
            try { s.Strata.PickColumn(chunks, chunkX * 32 + lx, chunkZ * 32 + lz); }
            catch (Exception e)
            {
                if (Interlocked.Increment(ref self.pickStrataErrors) == 1)
                    self.Mod.Logger.Warning("Earth geology: the regional rock failed in a prospecting reading, which shows vanilla's rock (said once a session; the world is unchanged): {0}", e);
            }
        }

        /// <summary>(Decision 0120, EA-0190) After vanilla's block layers built their config (world generation's start, /wgen
        /// regen): Earth's rocks with a layer stand-in go into its rock-keyed tables (<see cref="RockLayers"/>).</summary>
        internal static void AfterBlockLayersInit()
        {
            var self = instance; var s = self?.session;
            if (s == null) return;
            try
            {
                var pairs = RockLayers.Pairs(s.Catalog, s.Blocks.Material);
                if (pairs.Count > 0) RockLayers.Apply(self.api, pairs);
            }
            catch (Exception e) { self.Mod.Logger.Warning("Earth geology: sand and gravel on Earth's own rocks were not set up again ({0}); vanilla lays them only on its strata rocks.", e.Message); }
        }

        /// <summary>After vanilla's soil pass: the GUM cover, the ground columns, and each column's top rock again.</summary>
        internal static void AfterSoil([HarmonyArgument(0)] IChunkColumnGenerateRequest request)
        {
            var self = instance; var s = self?.session;
            if (s == null) return;
            self.passes.ThrowIfRefusedChunk(request.Chunks, request.ChunkX, request.ChunkZ);
            using var fetch = FineElevation.Generating();
            try
            {
                var cols = s.Columns(request.ChunkX, request.ChunkZ);
                s.Cover.Apply(request, cols);
                if (s.Ground != null) s.GroundPass.Apply(request, cols);
                s.Strata.RestoreTopRock(request);
            }
            catch (Exception e) { self.ReportGenerationError("surface cover and ground", request.Chunks, request.ChunkX, request.ChunkZ, e); }
            self.AfterGround?.Invoke(request);
        }
        /// <summary>After the ground pass of each chunk column (0060: the ore maps lay their beds here in ore-layer worlds).
        /// Subscribers catch their own errors.</summary>
        internal event Action<IChunkColumnGenerateRequest> AfterGround;

        /// <summary>After vanilla's deposit pass: rules 2's gravel under clay and peat patches, the ore layer pass (0060), real
        /// bauxite's bodies (0119), then the deposit catalogue's bodies (0065).</summary>
        internal static void AfterDeposits([HarmonyArgument(0)] IChunkColumnGenerateRequest request)
        {
            var self = instance; var s = self?.session;
            if (s == null) return;
            self.passes.ThrowIfRefusedChunk(request.Chunks, request.ChunkX, request.ChunkZ);
            // (FP-12) the deposit catalogue's bodies (AfterDepositLayers) run their valley search here
            using var fetch = FineElevation.Generating();
            try { s.Cover.ClearGravelUnderPatches(request); }
                catch (Exception e) { self.ReportGenerationError("clay/peat cleanup", request.Chunks, request.ChunkX, request.ChunkZ, e); }
            // 0060: deposit blocks back out of layers their deposit may not use
            // 0065: the layer table stays for the catalogue's bodies (same layers as the pass) and goes after them
            if (s.Layers != null)
                try { s.Layers.Apply(request.Chunks, request.ChunkX, request.ChunkZ); }
                catch (Exception e) { self.ReportGenerationError("ore layer pass", request.Chunks, request.ChunkX, request.ChunkZ, e); }
            // 0119: real bauxite's bodies, into whatever ground lies there
            if (s.BauxiteDeposits != null)
                try { s.BauxiteDeposits.Place(request); }
                catch (Exception e) { self.ReportGenerationError("bauxite deposits", request.Chunks, request.ChunkX, request.ChunkZ, e); }
            // 0065: the deposit catalogue's bodies, already in their layers, after the layer pass
            try { self.AfterDepositLayers?.Invoke(request); }
            finally { s.Layers?.Release(request.Chunks, request.ChunkX, request.ChunkZ); }
        }
        /// <summary>After the deposit pass and its layer pass of each chunk column (0065: the catalogue's ore bodies). Subscribers
        /// catch their own errors.</summary>
        internal event Action<IChunkColumnGenerateRequest> AfterDepositLayers;

        /// <summary>Before each of vanilla's deposit attempts: <see cref="DepositFilter"/> for the deposits it decides about.</summary>
        internal static bool BeforeDeposit(GenDeposits __instance, IServerChunk[] chunks, int chunkX, int chunkZ, BlockPos depoCenterPos, DepositVariant variant,
            IBlockAccessor ___blockAccessor, ref Dictionary<BlockPos, DepositVariant> ___subDepositsToPlace)
        {
            var self = instance; var s = self?.session;
            if (s == null || variant == null || depoCenterPos == null) return true;
            if (!s.Deposits.Decides(variant)) return true;
            bool world = __instance == self.api.ModLoader.GetModSystem<GenDeposits>();
            try
            {
                // (FP-12) the world's deposit pass may wait for GLO-90 tiles; the prospecting pick's never does (main thread)
                if (!world) return s.Deposits.Allow(chunks, chunkX, chunkZ, depoCenterPos, variant, ___blockAccessor, ref ___subDepositsToPlace);
                using var fetch = FineElevation.Generating();
                return s.Deposits.Allow(chunks, chunkX, chunkZ, depoCenterPos, variant, ___blockAccessor, ref ___subDepositsToPlace);
            }
            catch (Exception e)
            {
                // (ER-08, Fable's re-review) only the world's own deposit pass refuses a chunk: the prospecting pick builds its own
                // GenDeposits and runs GeneratePartial on the main thread for a column it simulates and throws away, and a refusal
                // there would note the real chunk under the player for deletion
                if (world) self.ReportGenerationError("deposit filter", chunks, chunkX, chunkZ, e);
                else if (Interlocked.Increment(ref self.pickFilterErrors) == 1)
                    self.Mod.Logger.Warning("Earth geology: the deposit filter failed in a prospecting reading (said once a session; the world is unchanged): {0}", e);
                return true;
            }
        }

        // ------------------------------------------------------------------ queries

        /// <summary>The rules' sample for a world column (warped).</summary>
        public GeologySample SampleColumn(double x, double z)
            => session is { } s ? s.SampleAt(x, z, out _) : default;

        /// <summary>Water table (decision 0059): the ground column at a position built into <paramref name="col"/>, with its
        /// sample. False where ground columns do not own the ground (off, outside Earth, under glacier ice).</summary>
        internal bool GroundColumnAt(double x, double z, GroundColumn col, out GroundSample sample)
        {
            sample = default;
            return session is { } s && s.GroundPass.ColumnAt(x, z, col, out sample);
        }

        /// <summary>Whether ground columns own this column's ground (and its beach sand).</summary>
        public bool GroundCovers(double x, double z) => session is { } s && s.GroundPass.Covers(x, z);

        /// <summary>0060: the layer code at a depth for a deposit about to replace <paramref name="hostBlock"/> there
        /// (<see cref="RockQueries.LayerCodeAt"/>); <see cref="OreLayers.None"/> where ground columns do not own the column or ore
        /// layers are off.</summary>
        public int LayerCodeAt(double x, double z, int depth, int top, int hostBlock)
            => session is { } s ? s.Queries.LayerCodeAt(x, z, depth, top, hostBlock) : OreLayers.None;

        /// <summary>The regional rock block the passes place at <paramref name="depth"/> below the terrain top
        /// <paramref name="top"/> (the height map), or 0 where Earth leaves vanilla strata (<see cref="RockQueries.RegionalRock"/>).
        /// Read by World Map by reflection: keep its name and signature.</summary>
        public int RegionalRock(double x, double z, int depth, int top)
            => session is { } s ? s.Queries.RegionalRock(x, z, depth, top) : 0;

        /// <summary>0060: the layer table of a chunk column whose ground pass ran in an earlier session.</summary>
        internal bool RebuildLayerTable(IServerChunk[] chunks, int chunkX, int chunkZ, GroundHostColumns.Table table)
            => session is { } s && s.GroundPass.RebuildLayerTable(chunks, chunkX, chunkZ, table);

        /// <summary>/earth geology (<see cref="GeologyReport"/>).</summary>
        public string Describe(double x, double z)
            => session is { } s ? s.Report.Describe(x, z) : "Regional geology is disabled in this save.";

        public override void Dispose()
        {
            harmony?.UnpatchAll(HarmonyId);
            if (instance == this) instance = null;
            base.Dispose();
        }

        /// <summary>The world's saved seed (EarthParams.NoiseSeed), for the ore layers' patches.</summary>
        internal long NoiseSeed => root.Params.NoiseSeed;
    }
}
