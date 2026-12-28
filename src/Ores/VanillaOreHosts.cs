using System;
using System.Collections.Generic;
using System.Linq;
using EarthMap.Core;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using Vintagestory.ServerMods;

namespace EarthMap
{
    /// <summary>
    /// Host rocks Earth adds to vanilla's own deposits on regional rock, where vanilla's host lists miss real districts:
    /// <list type="bullet">
    /// <item>galena and its silver in crystalline rock (decision 0102, EA-0174, geology rules 3): vanilla's galena names only
    /// sedimentary hosts, so the lead and silver districts in gneiss, schist, slate and granite (Freiberg, Kongsberg, Broken
    /// Hill, the Harz, Cornwall) had none;</item>
    /// <item>malachite in sediment-hosted and porphyry copper rock (decision 0120, EA-0189, geology rules 5): vanilla's
    /// malachite grows only in limestone and the marbles, so on regional rock the Copperbelt's shales and sandstones, the
    /// Kupferschiefer, the red-bed coppers and the oxidised caps of porphyry copper (Chuquicamata, Bingham) had none, and
    /// two thirds of regional land no malachite at all.</item>
    /// </list>
    /// <para>
    /// The blocks and items (patches galena-crystalline-ores.json and malachite-copper-ores.json, written by
    /// tools/make_rock_ore_patches.py) exist in every world, so block lists stay the same whatever a world chose. The hosts are
    /// added here, while the game runs, to vanilla's own deposit: the rocks with their ore blocks, their loose-ore indicator
    /// and any child's blocks, as vanilla's DiscDepositGenerator.Init would resolve them had the deposit file named the rocks.
    /// Only in worlds with regional rock, vanilla ores and geology rules that include the set (<see cref="For"/>), at
    /// WorldReady and after every deposit reload; every other world, and every world made before, keeps vanilla's hosts. The
    /// prospecting pick's own copy of the deposits gets them too.
    /// </para>
    /// Amounts stay vanilla's: the same attempts, ore map and depths, which now also find a host in these rocks. The grades
    /// are the blocks that exist for the rock, poor first, as vanilla orders a resolved host (galena: sphalerite's in the same
    /// rock; malachite: its grades in marble, poor to rich). Vanilla's handbook lists the hosts it resolved itself.
    /// </summary>
    static class VanillaOreHosts
    {
        /// <summary>One deposit's added hosts: vanilla's deposit code, the rocks (in tools/make_rock_ore_patches.py's order),
        /// the decision and the geology rules fact that gives them.</summary>
        internal sealed record Set(string Name, string Deposit, string[] Rocks, string Decision, System.Func<int, bool> Fact);

        internal static readonly Set Galena = new("galena and its silver", "galena", new[] { "granite", "slate", "phyllite", "gneiss", "schist" }, "0102", GeologyFacts.CrystallineGalena);
        internal static readonly Set Malachite = new("malachite", "malachite", new[] { "sandstone", "shale", "conglomerate", "granite", "andesite" }, "0120", GeologyFacts.MalachiteHosts);
        internal static readonly Set[] All = { Galena, Malachite };
        static readonly string[] Grades = { "poor", "medium", "rich", "bountiful" };

        /// <summary>The prospecting pick's own deposit generator (ProPickWorkSpace.depositGen, private, 1.22.7), built on a
        /// worker thread when the pick loads; null when a game update changed it (the pick's readings then miss these hosts,
        /// and <see cref="Start"/> says so).</summary>
        static readonly AccessTools.FieldRef<ProPickWorkSpace, GenDeposits> pickDeposits =
            VanillaFields.Resolved<ProPickWorkSpace, GenDeposits>("depositGen", out pickProblem);
        static readonly string pickProblem;
        internal static bool PickReadable => pickDeposits != null;

        /// <summary>The sets a world gets: an Earth world with regional rock and vanilla ores (Earth's own ore maps choose their
        /// hosts themselves) whose geology rules, as this session generates with them, include them.</summary>
        internal static Set[] For(EarthParams p, int activeGeologyRules)
            => p != null && p.Enabled && p.RegionalGeology && !p.RegionalOres ? All.Where(s => s.Fact(activeGeologyRules)).ToArray() : Array.Empty<Set>();

        /// <summary>At WorldReady: the world's deposits now, the pick's as soon as they exist.</summary>
        internal static void Start(ICoreServerAPI api, ILogger log, Set[] sets, EarthOres.IVanillaTables vanillaOres)
        {
            if (sets.Length == 0) return;
            foreach (var set in sets)
            {
                int added = AddTo(api, api.ModLoader.GetModSystem<GenDeposits>(), set, log, vanillaOres);
                if (added > 0)
                    log.Notification("Earth geology: {0} also form{1} in {2} in this world (decision {3}): {4} host rocks added to vanilla's {5} deposit.",
                        set.Name, set.Name.Contains(" and ") ? "" : "s", string.Join(", ", set.Rocks), set.Decision, added, set.Deposit);
            }
            if (pickDeposits == null)
            {
                log.Warning("Earth geology: ProPickWorkSpace.depositGen {0} in {1}; the prospecting pick's readings miss the added hosts.", pickProblem, vanillaOres.Versions);
                return;
            }
            Pick(api, log, sets, 60, vanillaOres);
        }

        /// <summary>After a deposit reload (/wgen regen): vanilla's generators were made again without the added hosts.</summary>
        internal static void AddAgain(ICoreServerAPI api, GenDeposits deposits, Set[] sets, ILogger log, EarthOres.IVanillaTables vanillaOres)
        {
            foreach (var set in sets) AddTo(api, deposits, set, log, vanillaOres);
        }

        /// <summary>The pick builds its deposits on a worker thread from its OnLoaded, which may end after WorldReady: tried
        /// again every half second (on the main thread, where the pick also reads them) for up to <paramref name="tries"/> times.</summary>
        static void Pick(ICoreServerAPI api, ILogger log, Set[] sets, int tries, EarthOres.IVanillaTables vanillaOres)
        {
            var ws = api.ObjectCache.TryGetValue("propickworkspace", out object o) ? o as ProPickWorkSpace : null;
            var deposits = ws == null ? null : pickDeposits(ws);
            if (deposits != null)
            {
                foreach (var set in sets)
                {
                    int added = AddTo(api, deposits, set, log, vanillaOres);
                    if (added > 0) log.Notification("Earth geology: the prospecting pick reads {0} in those rocks too ({1} host rocks).", set.Name, added);
                }
                return;
            }
            if (tries > 0) api.Event.RegisterCallback(_ => Pick(api, log, sets, tries - 1, vanillaOres), 500);
            else log.Warning("Earth geology: the prospecting pick's deposits did not appear within 30 s; its readings miss the added hosts.");
        }

        /// <summary>
        /// Adds the set's rocks to <paramref name="deposits"/>' deposit as hosts; returns how many it added (0 when they are
        /// there already, so it can run again after a reload). A rock without its rock, ore or loose-ore block in this game
        /// (another mod's rocks replaced Earth's) is left out; a deposit of another shape than vanilla's is left alone.
        /// </summary>
        internal static int AddTo(ICoreServerAPI api, GenDeposits deposits, Set set, ILogger log, EarthOres.IVanillaTables vanillaOres)
        {
            var variant = deposits?.Deposits?.FirstOrDefault(v => v?.Code == set.Deposit);
            if (variant?.GeneratorInst is not DiscDepositGenerator gen || variant.GeneratorInst is ChildDepositGenerator) return 0;
            string key = gen.InBlock?.Name;
            if (key == null || gen.PlaceBlock?.Code?.Path != "ore-*-" + set.Deposit + "-{" + key + "}" || gen.InBlock.Code?.Path != "rock-*")
            {
                log.Warning("Earth geology: vanilla's {0} deposit is not as decision {1} read it (in {2}, places {3}); it keeps its own hosts.", set.Deposit, set.Decision, gen.InBlock?.Code, gen.PlaceBlock?.Code);
                return 0;
            }
            var hosts = vanillaOres.HostTable(gen);
            var indicators = vanillaOres.IndicatorTable(gen);
            // vanilla puts a loose ore over a host by its indicator table, unguarded: a host without one would throw
            if (hosts == null || (gen.SurfaceBlock != null && indicators == null)) return 0;
            int added = 0;
            var missing = new List<string>();
            foreach (string rock in set.Rocks)
            {
                var host = api.World.GetBlock(new AssetLocation("game", "rock-" + rock));
                if (host == null || host.BlockId <= 0) { missing.Add("rock-" + rock); continue; }
                if (hosts.ContainsKey(host.BlockId)) continue;
                var ores = Grades.Select(g => api.World.GetBlock(new AssetLocation("game", "ore-" + g + "-" + set.Deposit + "-" + rock))).Where(b => b != null && b.BlockId > 0).ToArray();
                if (ores.Length == 0) { missing.Add("ore-*-" + set.Deposit + "-" + rock); continue; }
                Block indicator = null;
                if (gen.SurfaceBlock != null)
                {
                    var code = gen.SurfaceBlock.Code.Clone();
                    code.Path = code.Path.Replace("{" + key + "}", rock);
                    indicator = api.World.GetBlock(code);
                    if (indicator == null || indicator.BlockId <= 0) { missing.Add(code.ToShortString()); continue; }
                }
                // as Init: the children nest in each of the host's ore blocks, then the indicator, then the host itself
                foreach (var child in variant.ChildDeposits ?? Array.Empty<DepositVariant>())
                    if (child?.GeneratorInst is ChildDepositGenerator childGen)
                        foreach (var ore in ores)
                        {
                            try { childGen.ResolveAdd(ore, key, rock); }
                            catch (Exception e) { log.Warning("Earth geology: child deposit {0} of {1} does not resolve in {2}: {3}", child.Code, set.Deposit, rock, e.Message); }
                        }
                if (indicator != null) indicators[host.BlockId] = new ResolvedDepositBlock { Blocks = new[] { indicator } };
                hosts[host.BlockId] = new ResolvedDepositBlock { Blocks = ores };
                added++;
            }
            if (missing.Count > 0)
                log.Warning("Earth geology: {0} stays out of a rock whose blocks this game lacks (another mod's rocks?): {1}.", set.Name, string.Join(", ", missing));
            return added;
        }
    }
}
