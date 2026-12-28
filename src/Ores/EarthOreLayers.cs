using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace EarthMap
{
    /// <summary>
    /// Game side of decision 0060 (Core.OreLayers): ores, gems and deposits in their ground layer whatever the ore choice.
    /// The ground pass records each column's layers in a per-chunk table; right after the deposit pass, the layer pass puts
    /// the column's own block back wherever a deposit block sits in a layer its deposit may not use, and removes a loose-ore
    /// indicator whose ore is all gone from its column. The ore maps ask <see cref="CodeAt"/> before they place a block.
    /// Owned by EarthGeology; exists only in ground-column worlds made with EarthParams.OreLayers.
    /// </summary>
    sealed class EarthOreLayers : GeologySession.ILayers
    {
        public readonly OreLayers Rules;
        OreLayers GeologySession.ILayers.Rules => Rules;
        readonly ICoreServerAPI api;
        readonly EarthGround ground;
        readonly EarthOres.IVanillaTables vanillaOres;
        /// <summary>Fills a table from the model without writing blocks (a table missing after a restart between the passes).</summary>
        readonly System.Func<IServerChunk[], int, int, GroundHostColumns.Table, bool> rebuild;
        /// <summary>The regional rock block at (x, z, depth below top, top), for hand-off zones.</summary>
        readonly System.Func<double, double, int, int, int> regionalRock;

        /// <summary>Per block id, from the deposit generators: the rules of the deposits that place it, the rules of deposits
        /// whose loose-ore indicator it is, and the block it replaced (0 when not one block). Swapped whole on a rebind.</summary>
        sealed class DepositBlocks
        {
            public OreLayers.Rule[][] RulesOf = Array.Empty<OreLayers.Rule[]>(), IndicatorOf = Array.Empty<OreLayers.Rule[]>();
            public int[] HostOf = Array.Empty<int>();
            /// <summary>The layer rule of each disc generator (null: none), for prospecting.</summary>
            public Dictionary<DiscDepositGenerator, OreLayers.Rule> RuleOf = new();
        }
        volatile DepositBlocks blocks;
        readonly object bindGate = new();
        /// <summary>The block names; rocks by the layers' rule (OreBlockNames.RockName: any rock- block, halite, bauxite and
        /// dashed names included, since a deposit block's host can be any of them and the rules name halite and bauxite).</summary>
        readonly OreBlockNames names;
        public string Summary { get; private set; } = "";
        // session counts by rule: deposit blocks seen by the layer pass that stay, and that it put back
        readonly long[] kept, removed;
        /// <summary>Blocks put back by rule and the class of the layer they were in (rule index * class count + class).</summary>
        readonly long[] removedFrom;
        long indicatorsRemoved;
        /// <summary>Rules v3: the block of each surface rule (0: the block does not exist, the rule is skipped), and how many
        /// stones each rule laid this session.</summary>
        readonly int[] surfaceBlock;
        readonly long[] surfaceLaid;
        readonly long seed;
        /// <summary>The first put-back block of each rule this session, for /earth orelayers.</summary>
        readonly string[] removedExample;

        // ------------------------------------------------------------------ Earth's layer deposits

        /// <summary>Earth's layer deposits (placers, salt flats, bog iron, bauxite, kaolin, gypsum): ordinary deposit assets
        /// that only ore-layer worlds keep, placed only where ground columns own the column.</summary>
        internal const string DepositFile = "earth:worldgen/deposits/earth-layers.json";
        /// <summary>EA-0068, decision 0077: kyanite, sillimanite and andalusite, layer deposits every ore-layer world keeps
        /// (v4 and later, <see cref="OreLayers.AluminosilicateVersion"/>, the oldest this build reads).</summary>
        internal const string AluminosilicateFile = "earth:worldgen/deposits/earth-aluminosilicates.json";
        /// <summary>EA-0168: the placers in permafrost sand and gravel, layer deposits that only worlds with ore layers v5 and
        /// later keep (<see cref="OreLayers.FrozenPlacerVersion"/>), so v1-v4 worlds generate as before.</summary>
        internal const string FrozenPlacerFile = "earth:worldgen/deposits/earth-placers-frozen.json";
        /// <summary>EA-0176: kaolin in the mottled zone of laterite, a layer deposit that only worlds with ore layers v5 and later
        /// keep (<see cref="OreLayers.LateriteKaolinVersion"/>), so v1-v4 worlds generate as before.</summary>
        internal const string LateriteKaolinFile = "earth:worldgen/deposits/earth-kaolin-laterite.json";
        /// <summary>Earth's layer deposit files, each with whether a world of an ore-layer rules version keeps it.</summary>
        static readonly (string File, System.Func<int, bool> KeptFrom)[] LayerFiles =
        {
            (DepositFile, OreLayerFacts.Layers), (AluminosilicateFile, OreLayerFacts.Layers),
            (FrozenPlacerFile, OreLayerFacts.FrozenPlacers), (LateriteKaolinFile, OreLayerFacts.LateriteKaolin),
        };
        internal static bool IsLayerDeposit(DepositVariant v) => v?.fromFile is string f && Array.Exists(LayerFiles, l => l.File == f);
        /// <summary>Earth's bog iron (earth-layers.json): its bog peat in the peat (EarthOreContent).</summary>
        internal const string BogIronCode = "earth-bogiron";
        /// <summary>Whether a world with ore-layer rules <paramref name="layers"/> (0: off) keeps the layer deposits of
        /// <paramref name="file"/>.</summary>
        static bool KeepsFile(string file, int layers) => Array.Find(LayerFiles, l => l.File == file).KeptFrom?.Invoke(layers) == true;

        /// <summary>What a world keeps of Earth's own deposits (<see cref="PruneDeposits"/>): its ore-layer rules version as loaded
        /// (0 when off), its deposit set, the aluminosilicates in regional rock (real bauxite), the bog iron in vanilla's peat
        /// (deposit set 2 in a world without ore layers or the ore maps, decision 0115), and Earth's laterite and terra rossa
        /// bauxite (off where the world chose its bauxite, bauxite rules 1, decision 0119).</summary>
        internal readonly record struct EarthDeposits(int Layers, int Set, bool RockAluminosilicates, bool PeatBogIron, bool LayerBauxite = true)
        {
            /// <summary>The world's choice from its params and the ore-layer rules version loaded this session.</summary>
            internal static EarthDeposits Of(EarthParams p, int layers)
            {
                int set = DepositSetOf(p);
                return new EarthDeposits(layers, set, RockAluminosilicatesOf(p),
                    p?.Enabled == true && EarthDepositSet.PeatBogIron(set) && !OreLayerFacts.Layers(p.OreLayers) && !p.RegionalOres,
                    !(p?.Enabled == true && BauxiteFacts.Chosen(p.BauxiteRules)));
            }
        }
        /// <summary>Earth's laterite and terra rossa bauxite (earth-layers.json).</summary>
        internal const string BauxiteCode = "earth-bauxite";

        /// <summary>
        /// Takes Earth's layer deposits out of the deposit list unless this world has ore layers of the version that keeps their
        /// file (<see cref="LayerFiles"/>) or, for the aluminosilicates, real bauxite in regional rock; bog iron unless the world
        /// has ore layers with Geology Additions' bog iron item or ore layers v5 (its bog peat drops vanilla's limonite without
        /// it), or takes it in vanilla's peat (<see cref="EarthDeposits.PeatBogIron"/>); and Earth's ore and gem deposits unless
        /// the world's deposit set has them (<see cref="EarthDepositSet"/>, <see cref="DepositSetOf"/>). Removed, not set to 0
        /// attempts: vanilla draws a random number per variant and chunk even at 0 attempts, so the old list keeps older and
        /// non-Earth worlds' deposits exactly as they were. Bog iron in vanilla's peat goes to the end of the list: vanilla
        /// sorts deposits by key (earth: before game:), so in its own place it would run before vanilla's peat is laid in the
        /// chunk, and at the end it draws after every other deposit, which keep their places. Idempotent; run at world start
        /// and after every deposit reload, before the ore maps bind. A list it has already sorted out for the same world is
        /// left as it is (EA-0280: geology's and ores' reload postfixes both call it, whichever runs first sorts it out).
        /// </summary>
        internal static int PruneDeposits(ICoreServerAPI api, GenDeposits gen, EarthDeposits world)
        {
            if (gen?.Deposits == null) return 0;
            if (sortedOut.TryGetValue(gen.Deposits, out var done) && done.Value == world) return 0;
            bool providerBogIron = api.World.GetItem(new AssetLocation("game:stone-bogiron")) != null;
            var kept = Pruned(gen.Deposits, world, providerBogIron);
            int n = gen.Deposits.Length - kept.Length;
            if (n > 0 || world.PeatBogIron) gen.Deposits = kept;
            sortedOut.AddOrUpdate(gen.Deposits, new System.Runtime.CompilerServices.StrongBox<EarthDeposits>(world));
            return n;
        }
        /// <summary>Deposit lists <see cref="PruneDeposits"/> made or found already sorted out, with the world they were for.</summary>
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DepositVariant[], System.Runtime.CompilerServices.StrongBox<EarthDeposits>> sortedOut = new();

        /// <summary>The deposit list a world keeps (<see cref="PruneDeposits"/>), with Geology Additions' bog iron item or without.</summary>
        internal static DepositVariant[] Pruned(DepositVariant[] deposits, EarthDeposits world, bool providerBogIron)
        {
            var keep = deposits.Where(v => Keeps(v, world, providerBogIron) && EarthDepositSet.Keeps(v?.fromFile, world.Set)).ToList();
            if (world.PeatBogIron)
            {
                var bog = keep.Where(v => v.Code == BogIronCode && v.fromFile == DepositFile).ToList();
                keep.RemoveAll(bog.Contains);
                keep.AddRange(bog);
            }
            return keep.ToArray();
        }

        static bool Keeps(DepositVariant v, EarthDeposits world, bool providerBogIron)
        {
            if (!IsLayerDeposit(v)) return true;
            if (v.Code == BauxiteCode && !world.LayerBauxite) return false;
            if (v.Code == BogIronCode)
                return KeepsFile(v.fromFile, world.Layers) && (providerBogIron || OreLayerFacts.LimoniteBogIron(world.Layers)) || world.PeatBogIron && v.fromFile == DepositFile;
            return KeepsFile(v.fromFile, world.Layers) || world.RockAluminosilicates && v.fromFile == AluminosilicateFile;
        }
        /// <summary>Real bauxite (EA-0225, decisions 0114 and 0119): this world keeps Earth's aluminosilicate deposits for
        /// regional rock (its regional geology lays their host rocks); false in a non-Earth world.</summary>
        internal static bool RockAluminosilicatesOf(EarthParams p)
            => p?.Enabled == true && p.RegionalGeology && p.RealBauxite && BauxiteFacts.RockAluminosilicates(p.BauxiteRules);
        /// <summary>The Earth deposit set of this world (every world this build runs saved one, decision 0122); 0 in a non-Earth world.</summary>
        internal static int DepositSetOf(EarthParams p) => p?.Enabled == true ? p.DepositSet : 0;

        /// <summary>The heat-map resource that scales a layer deposit under the ore maps (bauxite and gypsum are bound by
        /// code in the heat-map file).</summary>
        internal static string ResourceOf(string code) => code switch
        {
            "earth-placergold" => "Au",
            "earth-placertin" => "Sn",
            "earth-placerplatinum" => "Pt",
            "earth-saltflat" => "NaCl",
            "earth-saltflat-sylvite" => "K",
            "earth-bogiron" => "Fe",
            "earth-kaolin" => "clay",
            _ => null
        };

        public EarthOreLayers(ICoreServerAPI api, OreLayers rules, EarthGround ground, System.Func<IServerChunk[], int, int, GroundHostColumns.Table, bool> rebuild, System.Func<double, double, int, int, int> regionalRock, EarthOres.IVanillaTables vanillaOres, bool afterDepositsHook, long noiseSeed)
        {
            this.api = api; Rules = rules; this.ground = ground; this.rebuild = rebuild; this.regionalRock = regionalRock; this.vanillaOres = vanillaOres;
            this.afterDepositsHook = afterDepositsHook;
            kept = new long[rules.Rules.Count]; removed = new long[rules.Rules.Count];
            removedFrom = new long[rules.Rules.Count * OreLayers.ClassNames.Length];
            removedExample = new string[rules.Rules.Count];
            names = OreBlockNames.Of(api);
            seed = noiseSeed;
            surfaceLaid = new long[rules.Surface.Count];
            surfaceBlock = new int[rules.Surface.Count];
            for (int i = 0; i < surfaceBlock.Length; i++)
            {
                var r = rules.Surface[i];
                Block b = null;
                try { b = api.World.GetBlock(new AssetLocation(r.Block)); } catch (Exception) { }
                surfaceBlock[i] = b?.Id ?? 0;
                if (surfaceBlock[i] <= 0) api.Logger.Warning("Earth ore layers: surface rule '{0}' names no block ({1}); it is skipped.", r.Name, r.Block);
            }
        }

        // ------------------------------------------------------------------ deposit blocks

        /// <summary>The deposit blocks, bound at the first chunk (the ore maps add and wrap their deposits after Earth's
        /// geology starts) and again after <see cref="Unbind"/> (/wgen regen).</summary>
        DepositBlocks Blocks()
        {
            var b = blocks;
            if (b != null) return b;
            lock (bindGate)
            {
                if (blocks == null)
                {
                    blocks = Bind(api.ModLoader.GetModSystem<GenDeposits>());
                    api.Logger.Notification("Earth " + Summary + ".");
                }
                return blocks;
            }
        }
        public void Unbind() => blocks = null;

        /// <summary>
        /// Which deposits place each block, from the deposit generators (vanilla's, other mods', the ore maps' natives) and
        /// their children. Children not named in the rules follow their parent.
        /// </summary>
        DepositBlocks Bind(GenDeposits generator)
        {
            int count = api.World.Blocks.Count;
            var rulesBy = new List<OreLayers.Rule>[count];
            var indicators = new List<OreLayers.Rule>[count];
            var host = new int[count];
            var ruleOf = new Dictionary<DiscDepositGenerator, OreLayers.Rule>();
            vanillaOres.Report(api.Logger);
            // the providers' blocks as the ore maps read them (D10), made afresh for this binding
            var provided = new ProviderBlocks(names, vanillaOres);
            int variants = 0, unruled = 0;
            var named = new SortedSet<string>(StringComparer.Ordinal);
            void Bind(DepositVariant v, OreLayers.Rule parent)
            {
                if (v == null) return;
                var gen = v.GeneratorInst is EarthOreGenerator eog ? eog.Native : v.GeneratorInst as DiscDepositGenerator;
                var table = provided.Of(gen);
                OreLayers.Rule rule = null;
                if (table != null)
                {
                    // every host the provider names counts, also one whose ore blocks did not resolve
                    bool rockHosted = table.AllHosts.Any(names.IsRock);
                    // a named code has its rule; an unnamed child follows its parent; anything else the rock-hosted default
                    rule = Rules.Names(v.Code) ? Rules.RuleFor(v.Code, rockHosted) : parent ?? Rules.RuleFor(v.Code, rockHosted);
                    variants++;
                    ruleOf[gen] = rule;
                    if (rule == null) unruled++;
                    else
                    {
                        named.Add(v.Code + "=" + rule.Name);
                        // real blocks only, each once per host (a list per block gets this rule once in the end anyway)
                        foreach (var p in table.Hosts)
                            foreach (var b in p.Value)
                            {
                                if (b.Id >= count || b.Id == p.Key) continue;
                                (rulesBy[b.Id] ??= new List<OreLayers.Rule>()).Add(rule);
                                host[b.Id] = host[b.Id] == 0 ? p.Key : host[b.Id] == p.Key ? p.Key : -1;
                            }
                        foreach (var p in table.Indicators)
                            foreach (var b in p.Value)
                                if (b.Id < count) (indicators[b.Id] ??= new List<OreLayers.Rule>()).Add(rule);
                    }
                }
                foreach (var child in v.ChildDeposits ?? Array.Empty<DepositVariant>()) Bind(child, rule ?? parent);
            }
            foreach (var v in generator?.Deposits ?? Array.Empty<DepositVariant>()) Bind(v, null);
            for (int i = 0; i < count; i++) if (host[i] < 0) host[i] = 0;
            var result = new DepositBlocks
            {
                RulesOf = rulesBy.Select(l => l?.Distinct().ToArray()).ToArray(),
                IndicatorOf = indicators.Select(l => l?.Distinct().ToArray()).ToArray(),
                HostOf = host,
                RuleOf = ruleOf,
            };
            Summary = string.Format(CultureInfo.InvariantCulture, "ore layers v{0} (rules {1}): {2} deposit generators, {3} without a layer rule, {4} deposit blocks, {5} indicators",
                Rules.Version, Rules.Fingerprint, variants, unruled, result.RulesOf.Count(r => r != null), result.IndicatorOf.Count(r => r != null));
            return result;
        }

        /// <summary>The rock a deposit block replaced, following child deposits to their parent's host; null when not known
        /// (a block placed into several rocks, such as halite).</summary>
        string HostRock(DepositBlocks b, int id)
        {
            int h = HostBlock(b, id);
            return names.RockName(h);
        }
        /// <summary>The first block in a deposit block's host chain that is not itself a deposit block, 0 when not known.</summary>
        static int HostBlock(DepositBlocks b, int id)
        {
            for (int i = 0, cur = id; i < 4; i++)
            {
                int h = cur > 0 && cur < b.HostOf.Length ? b.HostOf[cur] : 0;
                if (h <= 0) return 0;
                if (b.RulesOf[h] == null) return h;
                cur = h;
            }
            return 0;
        }
        /// <summary>"granite" for rock-granite, null for any block that is not a rock.</summary>
        public string RockName(int id) => names.RockName(id);
        /// <summary>The rule for a deposit variant (a child the rules do not name: its parent's), for the ore maps' gate.</summary>
        public OreLayers.Rule RuleFor(DepositVariant v, bool rockHosted)
        {
            for (var cur = v; cur != null; cur = vanillaOres.ParentOf(cur))
                if (Rules.Names(cur.Code)) return Rules.RuleFor(cur.Code, rockHosted);
            return Rules.RuleFor(v?.Code, rockHosted);
        }

        /// <summary>(CR-O4) This world's latch, not the process's: EarthGeology makes the ore layers anew for each world, so each
        /// logs its own first error.</summary>
        int readingErrors;
        /// <summary>/earth propick old (EA-0075's comparison): this thread reads columns as before the fix, for that one scan.</summary>
        [ThreadStatic] internal static bool ReadingAsBefore;

        /// <summary>
        /// Prospecting with a generator Earth does not wrap (vanilla ores, other mods' deposits): vanilla's pick reads a
        /// simulated vanilla rock column. It gets Earth's own blocks instead, with every block in a layer this deposit may not
        /// use left out, so the reading counts only hosts the deposit can really fill. Above <paramref name="floor"/> only
        /// (the rock floor, where nothing was placed); the column keeps its length, which vanilla divides by.
        /// Vanilla's column also holds the ores its deposits would place there (ProPickWorkSpace.GetRockColumn runs
        /// GenDeposits.GeneratePartial), and a child deposit (silver and gold in quartz, sylvite in halite) counts exactly
        /// those parent ore blocks as its hosts (EA-0075: replacing them by Earth's rock read every child as 0). An ore block
        /// of that column stays where Earth's generation could have put the same ore there: the ore exists in Earth's rock
        /// at that depth (ore-...-galena-{rock}, as the placeblock resolves) and the layer rules of the deposits that place it
        /// allow that layer; anything else (other non-rock blocks, ores Earth's ground would not hold) becomes Earth's rock as
        /// before. Then this deposit's own rule applies to every cell, as generation nests the child in its parent.
        /// </summary>
        public void Reading(DiscDepositGenerator gen, BlockPos pos, int floor, ref int[] blockColumn)
        {
            try
            {
                var geo = api.ModLoader.GetModSystem<EarthGeology>();
                if (geo?.Layers != this || gen == null) return;
                var b = Blocks();
                b.RuleOf.TryGetValue(gen, out var rule);
                int top = api.World.BlockAccessor.GetTerrainMapheightAt(pos);
                if (top <= 1) return;
                var column = (int[])blockColumn.Clone();
                bool keepOres = !ReadingAsBefore;
                for (int y = Math.Max(1, floor + 1); y < column.Length && y <= top; y++)
                {
                    int d = top - y, r = regionalRock(pos.X, pos.Z, d, top), simulated = column[y];
                    int rock = r > 0 ? r : simulated;
                    bool ore = keepOres && r > 0 && IsOre(simulated);
                    if (ore)
                    {
                        // the same ore in Earth's rock here, and the layer rules of the deposits that place it
                        ore = OreIn(simulated, r) > 0;
                        var parents = simulated < b.RulesOf.Length ? b.RulesOf[simulated] : null;
                        if (ore && parents != null && parents.Length > 0)
                        {
                            int layer = geo.LayerCodeAt(pos.X, pos.Z, d, top, r);
                            bool any = false;
                            foreach (var pr in parents) if (pr == null || OreLayers.Allows(pr, layer, d, RockName(r))) { any = true; break; }
                            ore = any;
                        }
                    }
                    if (r > 0 && !ore) column[y] = r;
                    if (rule != null && !OreLayers.Allows(rule, geo.LayerCodeAt(pos.X, pos.Z, d, top, rock), d, RockName(rock))) column[y] = 0;
                }
                blockColumn = column;
            }
            catch (Exception e)
            {
                if (Interlocked.Increment(ref readingErrors) == 1) api.Logger.Error("Earth ore layers: prospecting column failed; vanilla's reading is used. {0}", e);
            }
        }

        /// <summary>Whether a block is an ore block (EnumBlockMaterial.Ore), cached per id.</summary>
        bool IsOre(int id)
        {
            if (id <= 0) return false;
            var cache = oreCache;
            if (cache == null || id >= cache.Length) oreCache = cache = new sbyte[Math.Max(id + 1, api.World.Blocks.Count)];
            if (cache[id] == 0) cache[id] = (sbyte)(api.World.Blocks[id]?.BlockMaterial == EnumBlockMaterial.Ore ? 1 : -1);
            return cache[id] > 0;
        }
        volatile sbyte[] oreCache;

        /// <summary>The id of ore block <paramref name="ore"/> with its rock variant set to rock <paramref name="rock"/>'s
        /// (ore-medium-galena-granite in limestone: ore-medium-galena-limestone), 0 when the game has no such block.</summary>
        int OreIn(int ore, int rock)
        {
            long key = (long)ore << 32 | (uint)rock;
            if (oreInCache.TryGetValue(key, out int id)) return id;
            id = 0;
            var o = api.World.Blocks[ore];
            string oreRock = o?.Variant?["rock"], rockName = api.World.Blocks[rock]?.Variant?["rock"] ?? RockName(rock);
            if (oreRock != null && rockName != null)
                id = oreRock == rockName ? ore : api.World.GetBlock(o.CodeWithVariant("rock", rockName))?.BlockId ?? 0;
            oreInCache[key] = id;
            return id;
        }
        readonly System.Collections.Concurrent.ConcurrentDictionary<long, int> oreInCache = new();

        // ------------------------------------------------------------------ layer tables

        readonly GroundHostColumns store = new();

        public GroundHostColumns Store => store;
        // only where the hook after vanilla's deposit pass is bound: its Release is what takes the record out of the save
        public bool KeepsGroundInputs => afterDepositsHook && OreLayerFacts.GroundInputs(Rules.Version);
        /// <summary>Whether EarthGeology's hook after vanilla's deposit pass is bound this session (it calls <see cref="Release"/>).</summary>
        readonly bool afterDepositsHook;

        /// <summary>After a chunk column's last pass that reads its table (the layer pass, then the catalogue's bodies): its
        /// table goes back to the store's pool and the ground pass's view (<see cref="GroundSeen"/>) leaves the save.</summary>
        public void Release(IServerChunk[] chunks, int chunkX, int chunkZ)
        {
            store.Release(chunkX, chunkZ);
            if (KeepsGroundInputs) GroundSeen.Forget(chunks?[0].MapChunk);
        }

        /// <summary>Records column k of the table from the column the ground pass just built at <paramref name="lat"/>,
        /// <paramref name="lon"/>.</summary>
        public void Record(GroundHostColumns.Table t, int k, int top, GroundColumn col, string era, string profile, double lat, double lon)
        {
            if (col.Segments == 0) return;
            if (t.Count + col.Segments > t.End.Length)
            {
                Array.Resize(ref t.End, Math.Max(t.End.Length * 2, t.Count + col.Segments));
                Array.Resize(ref t.Code, t.End.Length);
            }
            t.Top[k] = top;
            t.Depth[k] = col.HandOff ? col.Depth : int.MaxValue;
            t.Start[k] = t.Count; t.Length[k] = col.Segments;
            bool basin = Rules.InEvaporiteBasin(lat, lon);
            for (int i = 0; i < col.Segments; i++) { t.End[t.Count] = col.SegEnd[i]; t.Code[t.Count] = Rules.CodeOf(col, i, basin); t.Count++; }
            t.RegionalAge[k] = (byte)Rules.AgeOfEra(era);
            t.RegionalEvaporite[k] = Rules.IsEvaporiteProfile(profile);
            t.SaltBasin[k] = basin;
            t.Surface[k] = (byte)Rules.SurfaceRuleOf(col);
        }

        /// <summary>The chunk's table: kept from the ground pass, else rebuilt from the model and kept, so the rest of the deposit
        /// pass finds it; null where ground columns do not own the column. Valid until the chunk's
        /// <see cref="GroundHostColumns.Release"/>.</summary>
        internal GroundHostColumns.Table TableFor(IServerChunk[] chunks, int chunkX, int chunkZ)
            => store.TryGet(chunkX, chunkZ, out var t) ? t : Rebuilt(chunks, chunkX, chunkZ);
        // apart from TableFor, so its frequent hits allocate no closure
        GroundHostColumns.Table Rebuilt(IServerChunk[] chunks, int chunkX, int chunkZ)
            => store.Rebuild(chunkX, chunkZ, table => rebuild(chunks, chunkX, chunkZ, table));

        /// <summary>The layer code at depth d of column k (d from the column's top), with the host rock for hand-off zones.</summary>
        int CodeIn(GroundHostColumns.Table t, int k, int d, string rock)
        {
            if (t.Top[k] < 0 || d < 0) return OreLayers.None;
            if (d < t.Depth[k])
            {
                int s0 = t.Start[k], s1 = s0 + t.Length[k];
                for (int i = s0; i < s1; i++) if (d < t.End[i]) return t.Code[i];
                return t.Code[s1 - 1];
            }
            return Rules.RegionalCode(rock, (OreLayers.Age)t.RegionalAge[k], t.RegionalEvaporite[k], t.SaltBasin[k]);
        }

        /// <summary>
        /// The layer code at a block of the chunk column being generated, for a deposit about to replace
        /// <paramref name="hostBlock"/> there. <see cref="OreLayers.None"/> where ground columns do not own the column.
        /// </summary>
        public int CodeAt(IServerChunk[] chunks, int chunkX, int chunkZ, int lx, int y, int lz, int hostBlock)
            => CodeAt(TableFor(chunks, chunkX, chunkZ), lx, y, lz, hostBlock);
        /// <summary><see cref="CodeAt(IServerChunk[], int, int, int, int, int, int)"/> with the chunk's table already in hand
        /// (<see cref="TableFor"/>), for passes that ask many blocks of one chunk column.</summary>
        internal int CodeAt(GroundHostColumns.Table t, int lx, int y, int lz, int hostBlock)
        {
            if (t == null) return OreLayers.None;
            int k = lz * 32 + lx;
            return CodeIn(t, k, t.Top[k] - y, names.RockName(hostBlock));
        }

        // ------------------------------------------------------------------ the layer pass

        /// <summary>After the deposit pass of one chunk column: deposit blocks in layers their deposit may not use become the
        /// column's own block again; a loose-ore indicator goes when none of its ore is left in its column. The chunk's table
        /// stays for 0065's catalogue bodies; the caller calls <see cref="GroundHostColumns.Release"/> after them.</summary>
        public void Apply(IServerChunk[] chunks, int chunkX, int chunkZ)
        {
            var t = TableFor(chunks, chunkX, chunkZ);
            if (t == null) return;
            var map = chunks[0].MapChunk;
            int maxY = chunks.Length * 32 - 1;
            var b = Blocks();
            var rulesOf = b.RulesOf;
            var indicatorOf = b.IndicatorOf;
            for (int z = 0; z < 32; z++)
                for (int x = 0; x < 32; x++)
                {
                    int k = z * 32 + x, top = t.Top[k];
                    if (top < 0) continue;
                    int s0 = t.Start[k], s1 = s0 + t.Length[k], seg = s0, depth = t.Depth[k];
                    uint removedMask = 0, keptMask = 0;
                    // rules v2: the rules that kept the deposit block directly above (0: none there), for a rule's "under"
                    uint keptAbove = 0;
                    for (int y = Math.Min(top, maxY); y >= 1; y--)
                    {
                        uint above = keptAbove;
                        keptAbove = 0;
                        int index = ((y % 32) * 32 + z) * 32 + x;
                        var data = chunks[y / 32].Data;
                        int id = data.GetBlockIdUnsafe(index);
                        if (id <= 0 || id >= rulesOf.Length) continue;
                        var rules = rulesOf[id];
                        if (rules == null) continue;
                        int d = top - y, code;
                        string rock = HostRock(b, id);
                        bool inColumn = d < depth;
                        if (inColumn)
                        {
                            while (seg < s1 - 1 && d >= t.End[seg]) seg++;
                            code = t.Code[seg];
                        }
                        else
                        {
                            if (rock == null)
                            {
                                int r = regionalRock(chunkX * 32 + x, chunkZ * 32 + z, d, top);
                                rock = names.RockName(r);
                            }
                            code = Rules.RegionalCode(rock, (OreLayers.Age)t.RegionalAge[k], t.RegionalEvaporite[k], t.SaltBasin[k]);
                        }
                        bool ok = false;
                        foreach (var r in rules)
                            if (OreLayers.Allows(r, code, d, rock) || above != 0 && OreLayers.AllowsUnder(r, above))
                            {
                                ok = true; keptMask |= 1u << r.Index; keptAbove = 1u << r.Index; Interlocked.Increment(ref kept[r.Index]); break;
                            }
                        if (ok) continue;
                        foreach (var r in rules)
                        {
                            removedMask |= 1u << r.Index; Interlocked.Increment(ref removed[r.Index]);
                            Interlocked.Increment(ref removedFrom[r.Index * OreLayers.ClassNames.Length + (int)OreLayers.ClassOf(code)]);
                            if (removedExample[r.Index] == null)
                                Interlocked.CompareExchange(ref removedExample[r.Index], string.Format(CultureInfo.InvariantCulture, "{0} at ={1} {2} ={3}, {4} blocks down in {5}{6}",
                                    api.World.Blocks[id]?.Code, chunkX * 32 + x, y, chunkZ * 32 + z, d, Rules.Describe(code), t.Rebuilt ? " (rebuilt table)" : ""), null);
                        }
                        int put = inColumn ? ground.MaterialBlock(OreLayers.MaterialOf(code)) : 0;
                        if (put <= 0) put = HostBlock(b, id);
                        if (put <= 0 && !inColumn) put = regionalRock(chunkX * 32 + x, chunkZ * 32 + z, d, top);
                        if (put > 0) data.SetBlockUnsafe(index, put);
                    }
                    if (removedMask == 0) continue;
                    int surface = map.RainHeightMap[k] + 1;
                    if (surface < 1 || surface > maxY) continue;
                    int si = ((surface % 32) * 32 + z) * 32 + x;
                    var sd = chunks[surface / 32].Data;
                    int ind = sd.GetBlockIdUnsafe(si);
                    var of = ind > 0 && ind < indicatorOf.Length ? indicatorOf[ind] : null;
                    if (of == null) continue;
                    bool orphan = true;
                    foreach (var r in of) if ((removedMask & 1u << r.Index) == 0 || (keptMask & 1u << r.Index) != 0) { orphan = false; break; }
                    if (orphan) { sd.SetBlockUnsafe(si, 0); Interlocked.Increment(ref indicatorsRemoved); }
                }
            if (surfaceBlock.Length > 0) LaySurface(chunks, chunkX, chunkZ, t);
        }

        /// <summary>
        /// Rules v3: loose flint and chert on the ground of their cover (<see cref="OreLayers.SurfaceRule"/>), once per column with
        /// the rule's chance from the world seed and the column's position. After the indicator check, so a vanilla flint
        /// deposit that was put back does not take these with it. Dry rules want air with no water on the column's top, water
        /// rules water; a block already there (grass comes later) is never replaced.
        /// </summary>
        void LaySurface(IServerChunk[] chunks, int chunkX, int chunkZ, GroundHostColumns.Table t)
        {
            int maxY = chunks.Length * 32 - 1;
            for (int k = 0; k < 1024; k++)
            {
                int sr = t.Surface[k] - 1, top = t.Top[k];
                if (sr < 0 || top < 1 || top + 1 > maxY) continue;
                int id = surfaceBlock[sr];
                if (id <= 0) continue;
                var rule = Rules.Surface[sr];
                int x = k & 31, z = k >> 5;
                if (Unit(seed, chunkX * 32 + x, chunkZ * 32 + z, sr) >= rule.Chance) continue;
                int y = top + 1;
                var data = chunks[y / 32].Data;
                int index = ((y % 32) * 32 + z) * 32 + x;
                if (data.GetBlockIdUnsafe(index) != 0) continue;
                bool water = data.GetFluid(index) != 0;
                if (water != rule.InWater) continue;
                var below = chunks[top / 32].Data;
                if (below.GetBlockIdUnsafe(((top % 32) * 32 + z) * 32 + x) == 0) continue;
                data.SetBlockUnsafe(index, id);
                Interlocked.Increment(ref surfaceLaid[sr]);
            }
        }
        /// <summary>A number in [0, 1) from the seed, a column and a rule (SplitMix64), the same in every run.</summary>
        static double Unit(long seed, int x, int z, int rule)
        {
            ulong h = (ulong)seed ^ (ulong)(uint)x * 0x9E3779B97F4A7C15UL ^ (ulong)(uint)z * 0xC2B2AE3D27D4EB4FUL ^ (ulong)(rule + 1) * 0x165667B19E3779F9UL;
            h = (h ^ h >> 30) * 0xBF58476D1CE4E5B9UL; h = (h ^ h >> 27) * 0x94D049BB133111EBUL; h ^= h >> 31;
            return (h >> 11) * (1.0 / (1UL << 53));
        }

        /// <summary>
        /// <c>/earth orelayers</c>: deposit blocks in the loaded columns within <paramref name="radius"/> of (x, z), counted by
        /// their deposits' layer rule and the layer class they sit in, and how many sit in a layer none of their deposits may use
        /// (0 unless something placed ore after the layer pass). Each column is read from its generated terrain top down.
        /// </summary>
        public string Census(IBlockAccessor ba, EarthGeology geo, int x0, int z0, int radius)
        {
            var b = Blocks();
            var counts = new SortedDictionary<string, SortedDictionary<string, long>>(StringComparer.Ordinal);
            var wrong = new SortedDictionary<string, long>(StringComparer.Ordinal);
            var example = new Dictionary<string, string>(StringComparer.Ordinal);
            long columns = 0, blocksSeen = 0;
            var pos = new BlockPos(0, 0, 0, 0);
            for (int x = x0 - radius; x <= x0 + radius; x++)
                for (int z = z0 - radius; z <= z0 + radius; z++)
                {
                    if ((long)(x - x0) * (x - x0) + (long)(z - z0) * (z - z0) > (long)radius * radius) continue;
                    var map = ba.GetMapChunk(x >> 5, z >> 5);
                    var heights = map?.WorldGenTerrainHeightMap;
                    if (heights == null) continue;
                    int top = heights[(z & 31) * 32 + (x & 31)];
                    if (top <= 1) continue;
                    columns++;
                    for (int y = 1; y <= top; y++)
                    {
                        pos.Set(x, y, z);
                        int id = ba.GetBlockId(pos);
                        var rules = id > 0 && id < b.RulesOf.Length ? b.RulesOf[id] : null;
                        if (rules == null) continue;
                        blocksSeen++;
                        int d = top - y, host = HostBlock(b, id);
                        // as the layer pass: a block from several host rocks stands for the rock the strata put there
                        if (RockName(host) == null && geo.RegionalRock(x, z, d, top) is int strata && RockName(strata) != null) host = strata;
                        int code = geo.LayerCodeAt(x, z, d, top, host);
                        string cls = OreLayers.ClassNames[(int)OreLayers.ClassOf(code)];
                        bool allowed = false;
                        foreach (var r in rules) if (OreLayers.Allows(r, code, d, RockName(host))) { allowed = true; break; }
                        // rules v2: directly under a block its "under" rules keep (vanilla's underclay below a coal block)
                        if (!allowed && rules.Any(r => r.Under != 0) && KeptRules(ba, geo, b, x, y + 1, z, top) is uint above && above != 0)
                            foreach (var r in rules) if (OreLayers.AllowsUnder(r, above)) { allowed = true; break; }
                        string name = rules[0].Name;
                        if (!counts.TryGetValue(name, out var byClass)) counts[name] = byClass = new SortedDictionary<string, long>(StringComparer.Ordinal);
                        byClass.TryGetValue(cls, out long n); byClass[cls] = n + 1;
                        if (!allowed)
                        {
                            wrong.TryGetValue(name, out long w); wrong[name] = w + 1;
                            if (!example.ContainsKey(name))
                                example[name] = string.Format(CultureInfo.InvariantCulture, "{0} at ={1} {2} ={3}, {4} blocks down in {5}",
                                    ba.GetBlock(pos)?.Code, x, y, z, d, Rules.Describe(code));
                        }
                    }
                }
            var sb = new StringBuilder();
            sb.AppendFormat(CultureInfo.InvariantCulture, "Ore layers within {0} blocks ({1} loaded columns, {2} deposit blocks), by rule and layer class: ", radius, columns, blocksSeen);
            sb.Append(counts.Count == 0 ? "none" : string.Join("; ", counts.Select(p => p.Key + ": " + string.Join(", ", p.Value.Select(q => q.Key + " " + q.Value.ToString(CultureInfo.InvariantCulture))))));
            sb.Append(". In a layer they may not use: ").Append(wrong.Count == 0 ? "none" : string.Join(", ", wrong.Select(p => p.Key + " " + p.Value.ToString(CultureInfo.InvariantCulture) + " (e.g. " + example[p.Key] + ")")));
            sb.Append(". ").Append(Counts());
            return sb.ToString();
        }

        /// <summary>The census's reading of one block: the rules that keep the deposit block at (x, y, z) in its own layer (a bit
        /// per rule index), 0 when it is no deposit block or none keeps it. Not chained: an underclay's own "under" is not followed.</summary>
        uint KeptRules(IBlockAccessor ba, EarthGeology geo, DepositBlocks b, int x, int y, int z, int top)
        {
            if (y > top) return 0;
            int id = ba.GetBlockId(new BlockPos(x, y, z, 0));
            var rules = id > 0 && id < b.RulesOf.Length ? b.RulesOf[id] : null;
            if (rules == null) return 0;
            int d = top - y, host = HostBlock(b, id);
            if (RockName(host) == null && geo.RegionalRock(x, z, d, top) is int strata && RockName(strata) != null) host = strata;
            int code = geo.LayerCodeAt(x, z, d, top, host);
            uint mask = 0;
            foreach (var r in rules) if (OreLayers.Allows(r, code, d, RockName(host))) mask |= 1u << r.Index;
            return mask;
        }

        /// <summary>Session counts for <c>/earth orelayers</c>.</summary>
        public string Counts()
        {
            var sb = new StringBuilder("Layer pass this session (deposit blocks in ground columns kept / put back): ");
            bool any = false;
            foreach (var r in Rules.Rules)
            {
                long k = Interlocked.Read(ref kept[r.Index]), m = Interlocked.Read(ref removed[r.Index]);
                if (k + m == 0) continue;
                sb.Append(any ? "; " : "").AppendFormat(CultureInfo.InvariantCulture, "{0} {1}/{2} ({3:0}% kept", r.Name, k, m, 100.0 * k / (k + m));
                if (m > 0)
                {
                    var from = new List<string>();
                    for (int c = 0; c < OreLayers.ClassNames.Length; c++)
                        if (Interlocked.Read(ref removedFrom[r.Index * OreLayers.ClassNames.Length + c]) is long n && n > 0)
                            from.Add(OreLayers.ClassNames[c] + " " + n.ToString(CultureInfo.InvariantCulture));
                    sb.Append("; put back from ").Append(string.Join(", ", from));
                    if (removedExample[r.Index] is string ex) sb.Append("; e.g. ").Append(ex);
                }
                sb.Append(')');
                any = true;
            }
            if (!any) sb.Append("none yet");
            sb.AppendFormat(CultureInfo.InvariantCulture, ". Indicators removed: {0}. Tables rebuilt: {1}.", Interlocked.Read(ref indicatorsRemoved), store.RebuiltCount);
            if (surfaceLaid.Length > 0)
            {
                sb.Append(" Surface stones laid:");
                for (int i = 0; i < surfaceLaid.Length; i++)
                    sb.AppendFormat(CultureInfo.InvariantCulture, "{0} {1} {2}", i == 0 ? "" : ",", Rules.Surface[i].Name, Interlocked.Read(ref surfaceLaid[i]));
                sb.Append('.');
            }
            return sb.ToString();
        }
    }
}
