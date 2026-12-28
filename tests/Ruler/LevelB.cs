using System.Collections.Concurrent;
using System.IO.Compression;
using System.Reflection;
using System.Globalization;
using System.Security.Cryptography;
using EarthMap;
using EarthMap.Core;
using EarthMap.Probing;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace EarthRuler;

/// <summary>
/// Level B (SU-0013 plan 7.2): Earth's handlers, recorded and replayed, on a headless server (RulerMod). Vanilla's randomness
/// must no longer matter for Earth's own decisions.
/// <list type="bullet">
/// <item><b>Chunk handlers.</b> Every world generation handler of Earth's (a delegate of the EarthMap assembly in a pass's
/// list; Earth's wrappers around vanilla's GenTerra, GenRockStrataNew and GenBlockLayers included) is patched (Harmony,
/// around the delegate's method, told apart by its target: the lists stay as Earth left them, so Earth's own check that its
/// terrain writer is still in the Terrain pass's list is not set off). A method Harmony cannot patch (Earth's Guarded
/// wrapper: its exception filter defeats the patch's code generation) is wrapped in the list instead; Earth checks only its
/// GenTerra entry, which patches. handlers.txt says which way each went. For the fixed
/// chunk columns, <i>record</i> keeps the column's state before and after each such handler (every chunk's blocks and
/// fluids, its mod data, the map chunk's heights, rain heights, top rock and mod data, the request's neighbour heights);
/// <i>replay</i> puts the recorded state back before the handler runs, so the branch's handler gets exactly the baseline's
/// input whatever vanilla did before it, and compares the state after with the recorded one: exactly equal. A handler is
/// named by its pass and its place among Earth's handlers of that pass (names may change in a restructure, the order may
/// not).</item>
/// <item><b>Decisions inside vanilla's handlers</b> (the tree pick, the deposit filter, the spawn check, the block-layer
/// choice, the tall grass): each call's inputs (the vanilla method's arguments, the random generator's state, the position
/// Earth reads) and its outcome after Earth's patches, recorded in every chunk. The replay run records the same; every input
/// both runs met must have the same outcome. Inputs one run met and the other did not (vanilla's randomness around them)
/// are counted, not compared; an input with two outcomes in one run is a key that misses an input, listed apart.</item>
/// </list>
/// Environment: EARTH_RULER_LEVELB=record|replay, EARTH_RULER_LEVELB_DIR (record writes it, replay reads it),
/// EARTH_RULER_OUT (the replay's results).
/// </summary>
sealed class LevelB
{
    /// <summary>2 (gate 1 part 2): the map chunk's YMax in the snapshot, and the block entities each handler added or removed
    /// (by position and type) after its output; replay fails on a
    /// recorded call it never made, on another handler list, on a decision family that compared nothing (unless listed as
    /// not measured) or has no vanilla method, and on an unkeyed or unreadable decision.
    /// 3 (SU-0013 O2): the world of ground columns and ores (EARTH_RULER_LEVELB_WORLD=ground, <see cref="GroundPlaces"/>), the
    /// Earth entries' owners (owners.txt) and each handler's activity (activity.txt; a record of the ground world fails on a
    /// handler never called or a vanilla carrier that changed no column, and names the idle ones); the default world is
    /// recorded and replayed as by version 2.
    /// 4 (SU-0013 O2, 3e; Fable's conditions C5 and C6): the ground world gains a karst column where the place's own yearly
    /// mean decides the ground (the Franconian Jura: rendzina below 12 Â°C, residual karst above), and the earth-params the
    /// world stored (SaveGame.GetData, no fallback: a world that stored none fails), read after generating and compared
    /// with the record's, bytes and fields; the default world is recorded and replayed as by version 2.
    /// 5 (SU-0013 O2, R-B; Codex's design review): the ground world's adapter probes after its columns (<see cref="AdapterProbes"/>:
    /// the pick's readings, the ore and geology commands' texts, the forest floor's drop, the ground moisture's decision at
    /// fixed times, /wgen regen's reload), probes.txt, compared line by line; a record refuses a family that failed or did
    /// nothing.
    /// 6 (SU-0013 O2, X1, before O2-4): adapter probes 6 in every world, the default world's too (its region maps: the live
    /// halite and RockStrata maps); the ground and regional worlds add the region family (geology's salt mask on stand-in
    /// regions, and the live halite maps).
    /// 7 (SU-0013 O2, 15.15 revision 3, Codex's C5 and plan 13.10's P1): attribution (attributed.txt: the cells
    /// BauxiteDeposits.Place and CoverPass.Apply changed in each recorded column; a regional record is refused unless each
    /// changed one; a replay compares the lines) and the adapters' publication (<see cref="Publication"/>, publication.txt:
    /// a reading that finds a field unset or another session's, or a required entry never called, fails record and
    /// replay).
    /// 8 (SU-0013 O2, EA-0299): each recorded column's block ids after its last wrapped handler (<see cref="OwnBlockAt"/>), so
    /// the probes' moisture sweep measures only the soils whose soil and block above are the column's own (a neighbour's
    /// growth reaches the live world in one run and not another; such a soil goes to probes-detail.txt, uncompared).
    /// 9 (SU-0013 O2, EA-0299, the coordinator's option b): after the recorded columns, their eight neighbours each are loaded
    /// and fully generated before the probes run, so the growth that reaches a recorded column from a neighbour has settled
    /// in every run (a column two away is at least 32 blocks off and cannot reach it). The settling time is logged.
    /// 10 (SU-0013 O2, T1, before O2-6): the ground world's host-column store runs eight threads over disjoint keys in 20
    /// repetitions (<see cref="StoreThreads"/>, threads.txt), compared per key with a sequential oracle; nonzero distinct Kept
    /// stamps, the rebuilt counts and minimum activity are checked without putting schedule-dependent values in the report.
    /// 11 (SU-0013 O2, X3): the ground world's kept and rebuilt host-column contents and their hand-offs (<see cref="HostPaths"/>, paths.txt), compared per path and with the record.
    /// 12 (SU-0013 O2 gate): X3 requires live hand-offs and a reference (record or EARTH_X3_BASE), hashes only meaningful slots, and T1 compares every table field.
    /// 13 (SU-0013 Vo, target.md 16.6): the volcanic world (its positive counts, volcanic.txt; its adapter probes are the volcano hand-off family, which also runs in the default world) and X3's paths in the volcanic world.
    /// 14 (SU-0013 Rr-2): the default world's built-bridge column (<see cref="RoadPlaces"/>: Cologne at 1:100), so RoadPass's
    /// bridge code runs in a recorded column; a record of version 13 lacks it.
    /// 15 (SU-0013, EA-0324): the default world is named "default" (Invoke-Ruler sets EARTH_RULER_LEVELB_WORLD for every world;
    /// level B refuses none or an unknown one), so its adapter probes and Publication's required entries now run; a default-world
    /// record made before 15 has no probes.txt and must be recorded again.</summary>
    /// <summary>16 (K2-R0 M8): the existing regen adapter probe also requires the model and ColumnStore identities to persist.</summary>
    /// <summary>17 (SU-0013 K3-R0a): the standing springs world (streams and wetland ponds) records its eight pinned witness
    /// columns, verifies its saved params and both current and narrowed planner signatures, and requires positive head/seep
    /// placements, wetland acceptance/refusal and a cave path on every record and replay.</summary>
    /// <summary>18 (fix window T1): a replay refuses a record of another version (EA-0325); the cells the moisture sweep reads
    /// that differ from the column's own handlers' output are kept with the record (growth.txt) and put back in a replay
    /// before the probes, and a replay may exclude no soil its record did not (EA-0299); RoadPass.LayBridges and
    /// RestoreSurface are attributed (attributed.txt), the default world's built-bridge column must lay bridge blocks, a
    /// restored-stair place must restore a paved stair, and EARTH_RULER_LEVELB_SEARCH records candidate road places for the
    /// restored-stair search without making a record (EA-0325, EA-0314).</summary>
    /// <summary>19 (fix window, EA-0314): the default world records its restored-stair column (north of Paris, 6474_1421),
    /// which a record of 18 lacks, so a replay would pass without its check.</summary>
    /// <summary>20 (port P0, design 2026-12-12 section 5): a record also writes the server's id table (blocks.txt) and game
    /// (game.txt); a replay whose table differs compares by code (<see cref="IdTable"/>), and a replay on another game is a
    /// bridge replay (the decision families on the inputs both runs met, with an overlap floor); the structure-guard family
    /// (StructureGuards.cs, structures.txt); the default world gains a column where nobody lived in 1318
    /// (UnsettledPlaces), so the settlement guard turns structures away in a recorded world. A record of 19 is
    /// still replayed, as 19 did (raw ids, no structure family: said in levelb.txt).</summary>
    /// <summary>21 (Earth decision 0129, grass mechanics out): the adapter probes' ground moisture family is gone, and with it the soils
    /// left out of its sweep (versions 8 and 18), probes-detail.txt and the soil ticks driven on worker threads (version 7). A
    /// record of 19 or 20 is still replayed, its moisture lines left out (<see cref="RecordedProbes"/>)
    /// and the two retired grass fields of its params not compared (<see cref="SameParams"/>).</summary>
    public const int Version = 21;
    /// <summary>The oldest record version a replay takes (<see cref="RecordVersionProblem"/>).</summary>
    public const int OldestReplayable = 19;

    /// <summary>(version 5) While the adapter probes run /wgen regen's reload, which runs the world generators' init again:
    /// the handlers are wrapped once.</summary>
    public static volatile bool Regenerating;

    /// <summary>The places whose chunk columns are recorded (LevelA's places: deltas, mountains, lakes, arid, volcanic,
    /// taiga, tropical, the Baltic).</summary>
    static readonly string[] PlaceNames = { "Rotterdam", "Matterhorn", "Lake Geneva", "Niger inland", "Etna", "Lena", "Amazon mouth", "Riga" };

    // Nyiragongo (lava lake, basaltic), Kilauea (shield, lava lake away from the GVP place), Chaiten (active silicic
    // caldera with a ring dyke at 1:25), Pinatubo (active silicic layered cone), Vesuvius (active intermediate cone).
    static readonly int[] VolcanicBodies = { 223030, 332010, 358041, 273083, 211020 };

    /// <summary>(SU-0013 O2) The world of ground columns and ores: tools/Invoke-Ruler.ps1 -World ground makes it (the Earth tab's
    /// rocks "groundcolumns", earth.json's ExperimentalGroundColumns and ExperimentalOreMaps on), so ground columns, ore layers,
    /// regional geology, real bauxite, the deposit catalogue and the ore maps run in its chunks, and their adapters with them.
    /// Its columns are <see cref="PlaceNames"/>' and these, each at the centre of a body of ore-deposits-v1 where one is named,
    /// so the catalogue's placement runs in recorded columns: a lead-zinc lens, an ironstone lens at the surface, iron ore
    /// under cover, a pegmatite vein field, coal measures. No place is on a placer or laterite blanket, whose valley search
    /// (ore rules 5) runs on the generating thread: at Bangka it held the chunk thread until the game stopped the server
    /// (EA-0277); those bodies' plans are the ground ruler's, offline.</summary>
    /// <summary>(SU-0013 O2, version 5) The regional-rock world's places beside the default ones: three of real bauxite's
    /// catalogue bodies (decision 0119; bauxite-rules-v1.json), where the bauxite pass lays its blocks.</summary>
    static readonly (string Name, double Lat, double Lon)[] RegionalPlaces =
    {
        ("Weipa (real bauxite)", -12.65, 141.9),
        ("Les Baux (real bauxite)", 43.74, 4.8),
        ("Halimba-Gant (real bauxite)", 47.1, 17.55),
    };

    static readonly (string Name, double Lat, double Lon)[] GroundPlaces =
    {
        ("Upper Mississippi (named:pbzn-upper-mississippi)", 42.6, -90.4),
        ("Northampton (iron-ferro:fe-northampton)", 52.45, -0.7),
        ("Mining Area C (iron-ferro:fe-mining-area-c)", -22.95, 118.95),
        ("Governador Valadares (pg:tu-minas-pegmatites)", -18.3, -41.8),
        ("Ruhr", 51.5, 7.2),
        // (level B 4) karst where GroundPass.Place's lapse decides: at 477 m the yearly mean is 7.4 Â°C with the lapse and would
        // be 13.6 Â°C with its sign turned, either side of ground rules 3's 12 Â°C between rendzina and residual karst (217 of
        // the 420 places of a .05Â° grid over the Franconian Jura change their column so; work\su-0013\o2\scan3.txt)
        ("Franconian Jura (karst: rendzina below 12 Â°C)", 49.05, 11.65),
    };

    /// <summary>(version 14) The default world's road places beside level A's: a built bridge (the Elbe at Magdeburg at 1:100,
    /// 69 stations with its approaches, two arches and a pier), so the bridge pass's
    /// blocks and rock (RoadPass.LayBridges, StoneFor, Resolve) run in a recorded column.
    /// (EA-0352) Cologne's until the road file world-21, which has no bridge there; Magdeburg's stands in world-19 too. The version
    /// stays: a replay reads its columns from the record, and refuses one of Cologne once no bridge is laid there.</summary>
    static readonly (string Name, double Lat, double Lon)[] RoadPlaces =
    {
        ("Magdeburg (a built bridge)", 52.1174, 11.6563),
    };
    /// <summary>(level B 20, port P0) A default-world place where nobody lived around 1318 (people-1318.json excludes Svalbard):
    /// every structure attempt there and in its settled neighbours is one the settlement guard turns away, so the record
    /// witnesses its skip (the structure-guard family requires a skip and an allow of it).</summary>
    static readonly (string Name, double Lat, double Lon)[] UnsettledPlaces =
    {
        ("Svalbard (nobody lived there in 1318)", 78.22, 15.65),
        // (review P3) warm, so only the region rule turns its structures away (people-1318.json: AZO, settled in the 1430s)
        ("Azores (nobody lived there in 1318)", 37.76, -25.45),
    };
    const string BridgePlace = " (a built bridge)", RestoredStairPlace = " (a restored paved stair)";
    /// <summary>(version 18, EA-0314) Default-world places where RoadPass.RestoreSurface puts back a paved stair; each name
    /// ends with <see cref="RestoredStairPlace"/>. Found by RoadProbe --stairs and the search run of 11 December (work\fixwindow\ruler\proof2,
    /// search 3: column 6474_1421, RestoreSurface changed 2 cells, 1 paved stair).</summary>
    static readonly (string Name, double Lat, double Lon)[] RestoredStairPlaces122 =
    {
        ("north of Paris" + RestoredStairPlace, 49.1367, 2.3004),
    };
    /// <summary>(port, 1.23) The same for a record made on game 1.23: vanilla 1.23's soil discs no longer bury Paris's stair
    /// (work\port\p3b\stair-diagnosis.md), so the place is chosen by a 1.23 search (work\port\stair123). Empty until then: a
    /// 1.23 default-world record is refused (<see cref="RestoredStairRefusal"/>).</summary>
    static readonly (string Name, double Lat, double Lon)[] RestoredStairPlaces123 =
    {
        ("near Spa, Belgium (a restored paved stair)", 50.4608, 5.8600),
    };

    /// <summary>The restored-stair places a default-world record on <paramref name="game"/> lays (none for a game without a
    /// chosen place). Only a record takes them: a replay reads the record's own columns.txt, whatever its game.</summary>
    internal static (string Name, double Lat, double Lon)[] RestoredStairPlacesFor(string game)
        => game.StartsWith("1.22.", StringComparison.Ordinal) ? RestoredStairPlaces122
            : game.StartsWith("1.23.", StringComparison.Ordinal) ? RestoredStairPlaces123
            : Array.Empty<(string, double, double)>();

    /// <summary>Why a default-world record on <paramref name="game"/> cannot be made, or null: no restored-stair place chosen
    /// for that game. A search run (EARTH_RULER_LEVELB_SEARCH) is never a record and may run without one.</summary>
    internal static string RestoredStairRefusal(string game, IReadOnlyCollection<(string Name, double Lat, double Lon)> places, bool search)
        => places.Count == 0 && !search
            ? $"level B: no restored-stair place is chosen for game {game} (LevelB.RestoredStairPlacesFor): run the EARTH_RULER_LEVELB_SEARCH search on it and add the hit"
            : null;

    /// <summary>The vanilla chunk handlers Earth's ground, geology and ore passes run inside (as Harmony postfixes and patches):
    /// recorded in both worlds beside Earth's own entries where they are in a pass list themselves (the deposits' always; strata
    /// and block layers are inside Earth's own entries in some worlds). Version 5 records them in the default world too, where
    /// the deposits' handler carries the deposit depths' patches (DepositDepths), which no Earth entry shows.</summary>
    static readonly string[] VanillaCarriers =
    {
        "Vintagestory.ServerMods.GenRockStrataNew.GenChunkColumn",
        "Vintagestory.ServerMods.GenBlockLayers.OnChunkColumnGeneration",
        "Vintagestory.ServerMods.GenDeposits.GenChunkColumn",
    };

    /// <summary>"default", "ground" (<see cref="GroundPlaces"/>), "regional" (<see cref="RegionalPlaces"/>),
    /// "volcanic" (<see cref="VolcanicBodies"/>) or "springs" (<see cref="Springs"/>): EARTH_RULER_LEVELB_WORLD, set by Invoke-Ruler.</summary>
    readonly string world;
    /// <summary>Per handler key (pass and ordinal): the recorded calls, and those that changed the column's state.</summary>
    readonly ConcurrentDictionary<string, (int Calls, int Changed)> activity = new();
    /// <summary>(SU-0013 Vo, Gemini at the gate) The keys of EarthVolcanoes.Depths' handler, where Interior swaps ores into
    /// the cone's rock, and the ore swaps it made in the recorded columns: an ore block before the call that is another ore
    /// block after it (read from the call's own input and output, so ores the host rock held before cannot count).</summary>
    readonly HashSet<string> depthsKeys = new(StringComparer.Ordinal);
    long oreSwaps;
    bool[] isOre;

    readonly ICoreServerAPI api;
    readonly bool record;
    readonly string dir, outDir;
    HashSet<(int, int)> columns = new();
    readonly List<(Geothermal.Volcano Body, VolcanoPlan Plan, int X, int Z, string Role)> volcanicPlaces = new();
    readonly Dictionary<int, List<(int X, int Z, int Y)>> ringWitnesses = new();
    readonly ConcurrentDictionary<string, int> calls = new();
    readonly ConcurrentDictionary<string, byte> replayed = new();
    readonly ConcurrentQueue<string> results = new();
    int compared, equal;

    public static LevelB Start(ICoreServerAPI api)
    {
        string mode = Environment.GetEnvironmentVariable("EARTH_RULER_LEVELB");
        if (string.IsNullOrEmpty(mode)) return null;
        return new LevelB(api, mode == "record", Environment.GetEnvironmentVariable("EARTH_RULER_LEVELB_DIR"), Environment.GetEnvironmentVariable("EARTH_RULER_OUT"));
    }

    LevelB(ICoreServerAPI api, bool record, string dir, string outDir)
    {
        world = Environment.GetEnvironmentVariable("EARTH_RULER_LEVELB_WORLD");
        if (world is not ("default" or "ground" or "regional" or "volcanic" or "springs"))
            throw new InvalidOperationException($"level B: EARTH_RULER_LEVELB_WORLD is '{world}', not default, ground, regional, volcanic or springs");
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("EARTH_RULER_LEVELB_SEARCH")) && (!record || world != "default"))
            throw new InvalidOperationException("level B: EARTH_RULER_LEVELB_SEARCH is for a default-world record only");
        // (port, 1.23) refused before the world is made, not after a run that could not hold the stair check
        if (record && world == "default" && RestoredStairRefusal(GameVersionNow(), RestoredStairPlacesFor(GameVersionNow()),
                !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("EARTH_RULER_LEVELB_SEARCH"))) is string noStair)
            throw new InvalidOperationException(noStair);
        // (version 18, EA-0325) a replay measures the columns and files of its own version's record only
        if (!record) recordVersion = RecordVersionProblem(dir);
        this.api = api; this.record = record; this.dir = dir; this.outDir = outDir;
        Directory.CreateDirectory(dir);
        // last of all InitWorldGenerator handlers (this mod starts after Earth): Earth's handlers are in the lists by then
        api.Event.InitWorldGenerator(Wrap, "standard");
        Decisions.Install(api);
        // (level B 20) the structure guards' answers, in every chunk this server generates
        StructureGuards.InstallLive();
    }

    // ------------------------------------------------------------------------------------------------ the chunk handlers

    /// <summary>This run's level B (the patches are static).</summary>
    static LevelB current;
    /// <summary>Each wrapped handler's key by its delegate's target and method (a mod system may register two handlers, as
    /// EarthVolcanoes does; a static delegate has no target).</summary>
    static readonly Dictionary<(object Target, MethodBase Method), string> handlerKeys = new(new TargetAndMethod());

    sealed class TargetAndMethod : IEqualityComparer<(object Target, MethodBase Method)>
    {
        public bool Equals((object Target, MethodBase Method) a, (object Target, MethodBase Method) b) => ReferenceEquals(a.Target, b.Target) && a.Method == b.Method;
        public int GetHashCode((object Target, MethodBase Method) k) => HashCode.Combine(k.Target == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(k.Target), k.Method);
    }

    void Wrap()
    {
        if (Regenerating) return;
        current = this;
        var handlers = api.Event.GetRegisteredWorldGenHandlers("standard");
        // (EarthMapSystem, not Probe: a build from before the probe interface, frozen main, is recorded by this same recorder)
        var earth = typeof(EarthMapSystem).Assembly;
        var names = new List<string>();
        var owners = new List<string>();
        var methods = new HashSet<MethodBase>();
        var entryMethods = new List<MethodBase>();
        for (int pass = 0; pass < handlers.OnChunkColumnGen.Length; pass++)
        {
            var list = handlers.OnChunkColumnGen[pass];
            if (list == null) continue;
            int ordinal = 0;
            foreach (var d in list)
            {
                if (d.Method.DeclaringType?.Assembly != earth) continue;
                string key = ((EnumWorldGenPass)pass) + "." + ordinal++;
                names.Add(key + " " + d.Method.DeclaringType.FullName + "." + d.Method.Name);
                string owner = OwnerOf(d);
                owners.Add(key + " " + owner);
                if (owner.EndsWith("EarthMap.EarthVolcanoes.Depths", StringComparison.Ordinal)) depthsKeys.Add(key);
                if (!handlerKeys.TryAdd((d.Target, d.Method), key)) throw new InvalidOperationException("two Earth handlers are one delegate: " + key);
                methods.Add(d.Method);
                entryMethods.Add(d.Method);
            }
        }
        // (SU-0013 O2) in the ground world Earth's geology, ground and ore passes run inside Harmony postfixes on three vanilla
        // handlers (EarthGeology's AfterStrata, AfterSoil, AfterDeposits; EarthOres' AfterStrata), and in every world the
        // deposit depths patch vanilla's deposit handler: those vanilla handlers are recorded too, their state before vanilla
        // and after the last of Earth's postfixes ("<pass>.v<n>" keys; in both worlds from version 5)
        for (int pass = 0; pass < handlers.OnChunkColumnGen.Length; pass++)
        {
            var list = handlers.OnChunkColumnGen[pass];
            if (list == null) continue;
            int ordinal = 0;
            foreach (var d in list)
            {
                if (!VanillaCarriers.Contains(d.Method.DeclaringType?.FullName + "." + d.Method.Name)) continue;
                string key = ((EnumWorldGenPass)pass) + ".v" + ordinal++;
                names.Add(key + " " + d.Method.DeclaringType.FullName + "." + d.Method.Name);
                owners.Add(key + " vanilla " + d.Method.DeclaringType.FullName + "." + d.Method.Name + " with Earth's postfixes");
                if (!handlerKeys.TryAdd((d.Target, d.Method), key)) throw new InvalidOperationException("two handlers are one delegate: " + key);
                methods.Add(d.Method);
                entryMethods.Add(d.Method);
            }
        }
        // (vanilla's strata and block-layer handlers may sit inside Earth's own entries instead, which are recorded:
        // EarthVanillaStrata.InPlaceOfVanilla, BlockLayerAdjustments.InChunkScope; the deposits' handler is vanilla's own)
        foreach (string carrier in VanillaCarriers.Skip(2))
            if (!names.Any(n => n.EndsWith(" " + carrier, StringComparison.Ordinal)))
                throw new InvalidOperationException("level B's " + world + " world: vanilla's " + carrier + " is in no pass list");
        var harmony = new Harmony("earthruler.levelb.handlers");
        // (level B 7, C5) bauxite's and cover's own changes, which their carriers' activity cannot tell apart
        InstallAttribution(new Harmony("earthruler.levelb.attributed"));
        if (world == "springs") SpringsTracking.Install(new Harmony("earthruler.levelb.springs"), this);
        if (world is "ground" or "volcanic") HostPaths.Install(new Harmony("earthruler.levelb.hostpaths"), (x, z) => columns.Contains((x, z)));
        var unpatchable = new HashSet<MethodBase>();
        foreach (var m in methods)
        {
            try
            {
                harmony.Patch(m, prefix: new HarmonyMethod(typeof(LevelB), nameof(Before)) { priority = 100000 },
                    postfix: new HarmonyMethod(typeof(LevelB), nameof(After)) { priority = -100000 });
            }
            catch (Exception e)
            {
                unpatchable.Add(m);
                try { harmony.Unpatch(m, HarmonyPatchType.All, harmony.Id); } catch (Exception) { }
                api.Logger.Notification("EARTHRULER level B: {0}.{1} can't be patched ({2}); its list entries are wrapped instead", m.DeclaringType?.FullName, m.Name, e.Message);
            }
        }
        // the entries whose method could not be patched: wrapped in the list, the same Before and After around the call
        for (int pass = 0; pass < handlers.OnChunkColumnGen.Length; pass++)
        {
            var list = handlers.OnChunkColumnGen[pass];
            if (list == null) continue;
            for (int i = 0; i < list.Count; i++)
            {
                var d = list[i];
                if (!unpatchable.Contains(d.Method)) continue;
                var original = d;
                list[i] = request =>
                {
                    var args = new object[] { request };
                    Before(original.Target, args, original.Method, out object state);
                    original(request);
                    After(original.Target, args, original.Method, state);
                };
            }
        }
        for (int i = 0; i < names.Count; i++) names[i] += unpatchable.Contains(entryMethods[i]) ? " (wrapped in the list)" : " (patched)";
        File.WriteAllLines(Path.Combine(record ? dir : outDir, "handlers.txt"), names);
        // (SU-0013 O2) whose handler each Earth entry is: Earth's guard (EarthWorldGen.Guarded) wraps the owner's method in a
        // closure, so handlers.txt names the guard; owners.txt names what it calls, read before any entry is wrapped above
        File.WriteAllLines(Path.Combine(record ? dir : outDir, "owners.txt"), owners);
        api.Logger.Notification("EARTHRULER level B: {0} Earth chunk handlers through {1} methods, {2} of them wrapped in the list ({3})", names.Count, methods.Count, unpatchable.Count, record ? "record" : "replay");
    }

    /// <summary>The method an Earth list entry finally calls, through Earth's guard closures (a closure's delegate field), with
    /// the guard's pass name (its string field) where it has one.</summary>
    static string OwnerOf(Delegate d)
    {
        var parts = new List<string>();
        for (int depth = 0; d != null && depth < 4; depth++)
        {
            Delegate inner = null; string label = null;
            // (only through compiler-made closures: an Earth object as a delegate's target is the owner itself)
            if (d.Target != null && d.Target.GetType().Assembly == typeof(EarthMapSystem).Assembly && d.Target.GetType().Name.StartsWith("<>", StringComparison.Ordinal))
                foreach (var f in d.Target.GetType().GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).OrderBy(f => f.Name, StringComparer.Ordinal))
                {
                    object v = f.GetValue(d.Target);
                    if (v is Delegate dl && inner == null) inner = dl;
                    else if (v is string str && label == null) label = str;
                }
            if (inner == null) { parts.Add(d.Method.DeclaringType?.FullName + "." + d.Method.Name); break; }
            parts.Add(label == null ? "(guard)" : "(guard " + label + ")");
            d = inner;
        }
        return string.Join(" ", parts);
    }

    static string KeyOf(object instance, MethodBase method)
        => handlerKeys.TryGetValue((instance, method), out string k) ? k : handlerKeys.FirstOrDefault(h => ReferenceEquals(h.Key.Target, instance) && h.Key.Method.MethodHandle == method.MethodHandle).Value;

    /// <summary>Before an Earth handler: for a fixed column, the record's input state (record: taken; replay: put back).</summary>
    static void Before(object __instance, object[] __args, MethodBase __originalMethod, out object __state)
    {
        __state = null;
        var me = current;
        if (me == null || __args.Length == 0 || __args[0] is not IChunkColumnGenerateRequest request) return;
        string key = KeyOf(__instance, __originalMethod);
        if (key == null || !me.columns.Contains((request.ChunkX, request.ChunkZ))) return;
        __state = me.Enter(key, request);
        if (__state is Call && (me.world is "ground" or "volcanic") && __originalMethod.DeclaringType?.FullName + "." + __originalMethod.Name == VanillaCarriers[2])
            HostPaths.Rebuild(request.Chunks, request.ChunkX, request.ChunkZ);
    }

    static void After(object __instance, object[] __args, MethodBase __originalMethod, object __state)
    {
        if (__state is not Call call || current is not { } me) return;
        try { me.Leave(call, (IChunkColumnGenerateRequest)__args[0]); }
        catch (Exception e) { me.Broke(e); }
    }

    sealed class Call { public string Name, Key; public byte[] Before, WantAfter; public bool SameInput; public List<string> BlockEntitiesBefore; public int[] IdsBefore; }

    static int[] BlockIds(IChunkColumnGenerateRequest request)
    {
        var ids = new int[request.Chunks.Length * Snapshot.CellCount];
        for (int c = 0; c < request.Chunks.Length; c++)
        {
            var data = request.Chunks[c].Data;
            for (int i = 0; i < Snapshot.CellCount; i++) ids[c * Snapshot.CellCount + i] = data.GetBlockIdUnsafe(i);
        }
        return ids;
    }

    // ------------------------------------------------------------------ (level B 7, C5) attribution

    /// <summary>The Earth passes that run inside vanilla's carriers and whose own changes the record must hold: bound by
    /// name on the running types, the first parameter the chunk column request.</summary>
    static readonly (string Type, string Method)[] Attributed =
    {
        ("EarthMap.BauxiteDeposits", "Place"), ("EarthMap.CoverPass", "Apply"),
        // (version 18) the bridges and the restored road surface, inside RoadPass's own handler
        ("EarthMap.RoadPass", "LayBridges"), ("EarthMap.RoadPass", "RestoreSurface"),
    };
    /// <summary>The attributed methods a regional record requires to change a column (C5).</summary>
    static readonly string[] RegionalAttributed = { "BauxiteDeposits.Place", "CoverPass.Apply" };
    /// <summary>"cx cz Type.Method" -> calls and cells changed (block or fluid ids), over the recorded columns.</summary>
    static readonly ConcurrentDictionary<string, (int Calls, long Changed)> attributed = new();

    static void InstallAttribution(Harmony h)
    {
        foreach (var (type, method) in Attributed)
        {
            var t = AccessTools.TypeByName(type) ?? throw new InvalidOperationException("level B attribution: no type " + type);
            var ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => m.Name == method && m.GetParameters().FirstOrDefault()?.ParameterType == typeof(IChunkColumnGenerateRequest)).ToList();
            if (ms.Count != 1) throw new InvalidOperationException("level B attribution: " + type + "." + method + "(request, ...) found " + ms.Count + " times");
            h.Patch(ms[0], prefix: new HarmonyMethod(typeof(LevelB), nameof(AttributedBefore)) { priority = 100000 },
                postfix: new HarmonyMethod(typeof(LevelB), nameof(AttributedAfter)) { priority = -100000 });
        }
    }

    static int[] Cells(IChunkColumnGenerateRequest r)
    {
        var a = new int[r.Chunks.Length * Snapshot.CellCount * 2];
        int k = 0;
        foreach (var c in r.Chunks)
        {
            var data = c.Data;
            for (int i = 0; i < Snapshot.CellCount; i++) { a[k++] = data.GetBlockIdUnsafe(i); a[k++] = data.GetFluid(i); }
        }
        return a;
    }

    static void AttributedBefore(object[] __args, out int[] __state)
    {
        __state = null;
        var me = current;
        if (me == null || __args.Length == 0 || __args[0] is not IChunkColumnGenerateRequest r || !me.columns.Contains((r.ChunkX, r.ChunkZ))) return;
        __state = Cells(r);
    }

    static void AttributedAfter(object __instance, object[] __args, MethodBase __originalMethod, int[] __state)
    {
        if (__state == null) return;
        var r = (IChunkColumnGenerateRequest)__args[0];
        int[] now = Cells(r);
        long n = 0;
        for (int i = 0; i < now.Length; i++) if (now[i] != __state[i]) n++;
        string key = r.ChunkX + " " + r.ChunkZ + " " + __originalMethod.DeclaringType.Name + "." + __originalMethod.Name;
        attributed.AddOrUpdate(key, (1, n), (_, v) => (v.Calls + 1, v.Changed + n));
        if (__originalMethod.Name == "RestoreSurface")
        {
            long stairs = PavedStairsLaid(__instance, __state, now);
            restoredStairs.AddOrUpdate(r.ChunkX + " " + r.ChunkZ, stairs, (_, v) => v < 0 || stairs < 0 ? -1 : v + stairs);
        }
    }

    /// <summary>(version 18, EA-0314) Per recorded column "cx cz": the cells RestoreSurface turned into a paved stair (plain or
    /// snowy; RoadPass's stairsId and stairsSnowId, read by name), or -1 where those could not be read.</summary>
    static readonly ConcurrentDictionary<string, long> restoredStairs = new();

    static long PavedStairsLaid(object pass, int[] before, int[] after)
    {
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        if (pass?.GetType().GetField("stairsId", Any)?.GetValue(pass) is not int[] plain
            || pass.GetType().GetField("stairsSnowId", Any)?.GetValue(pass) is not int[] snowy) return -1;
        long n = 0;
        // (Cells: block and fluid ids interleaved; the block ids are the even entries)
        for (int i = 0; i < after.Length; i += 2)
            if (after[i] != before[i] && (Array.IndexOf(plain, after[i]) >= 0 || Array.IndexOf(snowy, after[i]) >= 0)) n++;
        return n;
    }

    /// <summary>The regional record's attributed methods that changed no recorded column.</summary>
    static List<string> AttributedIdle(List<string> lines)
        => RegionalAttributed.Where(m => !attributed.Any(e => e.Key.EndsWith(" " + m, StringComparison.Ordinal) && e.Value.Changed > 0)).ToList();

    /// <summary>(version 18, EA-0325 point 2, EA-0314) The default world's road places: each built-bridge column must have
    /// LayBridges change cells, each restored-stair column must have RestoreSurface lay a paved stair. Read from columns.txt
    /// (so a replay checks the record's columns), in record and replay alike.</summary>
    static List<string> RoadPlaceProblems(string world, IEnumerable<string> columnLines, IReadOnlyDictionary<string, (int Calls, long Changed)> attributed,
        IReadOnlyDictionary<string, long> restoredStairs, bool search, out List<string> report)
    {
        report = new List<string>();
        var problems = new List<string>();
        if (world != "default") return problems;
        var named = columnLines.Select(l => l.Split(' ', 3)).Where(a => a.Length == 3).ToList();
        foreach (var a in named.Where(a => a[2].EndsWith(BridgePlace, StringComparison.Ordinal)))
        {
            long laid = attributed.TryGetValue(a[0] + " " + a[1] + " RoadPass.LayBridges", out var v) ? v.Changed : 0;
            report.Add($"bridge column {a[0]}_{a[1]} ({a[2]}): LayBridges changed {laid} cells");
            if (laid <= 0) problems.Add($"the built-bridge column {a[0]}_{a[1]} ({a[2]}): LayBridges laid no block");
        }
        if (!named.Any(a => a[2].EndsWith(BridgePlace, StringComparison.Ordinal)))
            problems.Add("the default world's columns.txt names no built-bridge column");
        foreach (var a in named.Where(a => a[2].EndsWith(RestoredStairPlace, StringComparison.Ordinal)))
        {
            long stairs = restoredStairs.TryGetValue(a[0] + " " + a[1], out long s) ? s : 0;
            report.Add($"restored-stair column {a[0]}_{a[1]} ({a[2]}): RestoreSurface laid {stairs} paved stairs");
            if (stairs <= 0) problems.Add($"the restored-stair column {a[0]}_{a[1]} ({a[2]}): RestoreSurface laid no paved stair" + (stairs < 0 ? " (RoadPass's stair ids not found)" : ""));
        }
        // (port, 1.23) a record (or its replay) without one would pass without the stair check; a search run may lack one
        if (!search && !named.Any(a => a[2].EndsWith(RestoredStairPlace, StringComparison.Ordinal)))
            problems.Add("the default world's columns.txt names no restored-stair column");
        // (the search's candidates: what each restored, for choosing a restored-stair place)
        foreach (var a in named.Where(a => a[2].StartsWith("search ", StringComparison.Ordinal)))
            report.Add($"search column {a[0]}_{a[1]} ({a[2]}): RestoreSurface changed {(attributed.TryGetValue(a[0] + " " + a[1] + " RoadPass.RestoreSurface", out var rs) ? rs.Changed : 0)} cells, "
                + $"{(restoredStairs.TryGetValue(a[0] + " " + a[1], out long st) ? st : 0)} paved stairs");
        return problems;
    }

    sealed class FakeRoadPass { readonly int[] stairsId = { 5, 6, 7, 8 }, stairsSnowId = { 9, 10, 11, 12 }; public override string ToString() => stairsId.Length + stairsSnowId.Length + ""; }
    /// <summary>(level B 20) A one-chunk state in Take's layout with <paramref name="rock"/> at cell 0, in the top rock map and
    /// in a bridge's mod data.</summary>
    static byte[] FakeState(int rock)
    {
        using var m = new MemoryStream();
        using var w = new BinaryWriter(m);
        w.Write(1);
        for (int i = 0; i < Snapshot.CellCount; i++) w.Write(i == 0 ? rock : 0);
        for (int i = 0; i < Snapshot.CellCount; i++) w.Write(0);
        w.Write(-1); w.Write(-1);
        w.Write(-1); w.Write(-1);
        w.Write(1); w.Write(rock);
        using var bm = new MemoryStream();
        using (var bw = new BinaryWriter(bm, System.Text.Encoding.UTF8, true)) { bw.Write((ushort)5); bw.Write((ushort)60); bw.Write((ushort)1); bw.Write(rock); }
        w.Write(1); w.Write(Snapshot.BridgeBlocksKey); w.Write((int)bm.Length); w.Write(bm.ToArray());
        w.Write(-1);
        w.Write((ushort)100);
        w.Flush();
        return m.ToArray();
    }
    // (port P0) the two games' chunk shapes for the block-entity read (1.22.7 and 1.23 WorldChunk.cs:36, :40)
    sealed class FakeBlockEntity : BlockEntity { }
    sealed class Chunk122 { public Dictionary<BlockPos, BlockEntity> BlockEntities = new(); internal object packUnpackLock = new(); }
    sealed class Chunk123 { public Dictionary<int, BlockEntity> blockEntities; internal object packUnpackLock = new(); }
    sealed class ChunkBoth { public Dictionary<int, BlockEntity> blockEntities = new(), BlockEntities = new(); internal object packUnpackLock = new(); }

    /// <summary>(version 18) The offline parts of level B 18, each with a planted fault it must catch (Run-All's
    /// LevelBSelfTest row): the record's version, a replay-only excluded soil, the road places' required activity, the
    /// paved-stair count and the search's places. The growth put-back needs a server: the coordinator's replays prove it.</summary>
    public static int SelfTest(string tmp)
    {
        int failed = 0;
        void Check(string name, bool ok) { Console.WriteLine((ok ? "ok   " : "FAIL ") + name); if (!ok) failed++; }
        Directory.CreateDirectory(tmp);
        string rec = Path.Combine(tmp, "record"), rep = Path.Combine(tmp, "replay");
        Directory.CreateDirectory(rec); Directory.CreateDirectory(rep);
        // EA-0325 point 1
        Check("a record without levelb.txt is refused", RecordVersionProblem(rec) != null);
        File.WriteAllLines(Path.Combine(rec, "levelb.txt"), new[] { "levelb " + Version + " record", "x" });
        Check("a record of this version is replayed", RecordVersionProblem(rec) == null);
        File.WriteAllLines(Path.Combine(rec, "levelb.txt"), new[] { "levelb " + OldestReplayable + " record", "x" });
        Check("a record of the oldest replayable version is replayed, as that version", RecordVersionProblem(rec) == null && RecordVersionOf(rec) == OldestReplayable);
        Check("PLANT a record of 19 replayed on game 1.23 is refused (on 1.22.7, and a 20 record on 1.23, replayed)", OldRecordOnOtherGame(19, "1.23.0-pre.3") != null
            && OldRecordOnOtherGame(19, "1.22.7") == null && OldRecordOnOtherGame(20, "1.23.0-pre.3") == null);
        File.WriteAllLines(Path.Combine(rec, "levelb.txt"), new[] { "levelb " + (OldestReplayable - 1) + " record", "x" });
        Check("PLANT a record of the version before the oldest replayable is refused", RecordVersionProblem(rec) != null);
        File.WriteAllLines(Path.Combine(rec, "levelb.txt"), new[] { "levelb " + Version + " replay", "x" });
        Check("PLANT a replay's report given as the record is refused", RecordVersionProblem(rec) != null);
        // (version 21, decision 0129) a record made with the ground moisture family is replayed without it
        var probes = new[] { "probes " + AdapterProbes.Version, "pick 1 2 reading 3", "family pick lines 1 active 1" };
        File.WriteAllLines(Path.Combine(rec, "probes.txt"), new[] { "probes 9", probes[1], "moisture tick2 column 1 2 soils 0 sha E3B0", probes[2], "family moisture lines 1 active 1" });
        File.WriteAllLines(Path.Combine(rep, "probes.txt"), probes);
        var stdout = Console.Out;
        int Quiet(Func<int> f) { Console.SetOut(TextWriter.Null); try { return f(); } finally { Console.SetOut(stdout); } }
        Check("levelb-probes: a record of probes 9 without its moisture family: same", Quiet(() => ProbesCommand(rec, rep)) == 0);
        File.WriteAllLines(Path.Combine(rec, "probes.txt"), new[] { "probes 9", "pick 1 2 reading 4", probes[2], "family moisture lines 1 active 1" });
        Check("PLANT levelb-probes: another family's line of a record of probes 9 still counts", Quiet(() => ProbesCommand(rec, rep)) == 1);
        File.WriteAllLines(Path.Combine(rec, "probes.txt"), new[] { probes[0], probes[1], "moisture value 1", probes[2] });
        Check("PLANT levelb-probes: a record of this version keeps every line", Quiet(() => ProbesCommand(rec, rep)) == 1);
        File.WriteAllLines(Path.Combine(rec, "probes.txt"), new[] { "probes 10", probes[1], probes[2] });
        Check("levelb-probes: a record of probes 10: same", Quiet(() => ProbesCommand(rec, rep)) == 0);
        File.WriteAllLines(Path.Combine(rec, "probes.txt"), new[] { "probes 10", probes[1], "moisture value 1", probes[2] });
        Check("PLANT levelb-probes: a record of probes 10 keeps every line", Quiet(() => ProbesCommand(rec, rep)) == 1);
        File.WriteAllLines(Path.Combine(rec, "probes.txt"), probes);
        Check("levelb-probes: equal probes: same", Quiet(() => ProbesCommand(rec, rep)) == 0);
        // (version 21, decision 0129) the two retired grass fields, 1 in a record's world and 0 in a new one
        const string old20 = "sha256 AA bytes 9\nFireRules=i:2\nGrassWinterRules=i:1\nMoistureRules=i:1\n", new21 = "sha256 BB bytes 5\nFireRules=i:2\nGrassWinterRules=i:0\nMoistureRules=i:0\n";
        Check("params: a record of 20 differing only in the retired grass fields: the record's", SameParams(old20, new21, 20));
        Check("PLANT params: the same difference from a record of 21", !SameParams(old20, new21, 21));
        Check("PLANT params: another field's difference from a record of 20", !SameParams(old20, new21.Replace("FireRules=i:2", "FireRules=i:1"), 20));
        // (EA-0427) a field newer than the record, at its off value 0, which the save leaves out
        const string rec21 = "sha256 CC bytes 7\nCaveRules=i:1\nFireRules=i:2\n", newer = "sha256 CC bytes 7\nCaveRules=i:1\nDesertRules=i:0\nFireRules=i:2\n";
        Check("params: a field the record lacks, at 0: the record's", SameParams(rec21, newer, 21));
        Check("PLANT params: a field the record lacks, at 1", !SameParams(rec21, newer.Replace("DesertRules=i:0", "DesertRules=i:1"), 21));
        Check("PLANT params: a field the record has at 1, at 0 in the run", !SameParams(rec21, newer.Replace("CaveRules=i:1", "CaveRules=i:0"), 21));
        Check("PLANT params: a line of the record missing from the run", !SameParams(newer, rec21.Replace("CaveRules=i:1\n", ""), 21));
        // the census's session-wide total is reported, not compared; its measured counts are compared exactly
        const string census = "census 6536 1323: Ore layers within 15 blocks: hard-rock ores and gems 120 in basement 235.";
        string Session(long kept) => $" Layer pass this session (deposit blocks in ground columns kept / put back): hard-rock ores and gems {kept}/1653 (100% kept)";
        File.WriteAllLines(Path.Combine(rec, "probes.txt"), probes.Append(census + Session(7862730)));
        File.WriteAllLines(Path.Combine(rep, "probes.txt"), probes.Append(census + Session(7862733)));
        Check("levelb-probes: census lines differing only in the session's total: same", Quiet(() => ProbesCommand(rec, rep)) == 0);
        File.WriteAllLines(Path.Combine(rep, "probes.txt"), probes.Append(census.Replace(" 120 ", " 121 ") + Session(7862730)));
        Check("PLANT levelb-probes: a changed measured census count fails", Quiet(() => ProbesCommand(rec, rep)) == 1);
        File.WriteAllLines(Path.Combine(rep, "probes.txt"), probes.Append(census.Replace(" 120 ", " 121 ") + Session(7862733)));
        Check("PLANT levelb-probes: a changed measured census count fails beside a changed session total", Quiet(() => ProbesCommand(rec, rep)) == 1);
        File.WriteAllLines(Path.Combine(rep, "probes.txt"), probes.Append(census));
        Check("PLANT levelb-probes: a census line that lost its session total fails", Quiet(() => ProbesCommand(rec, rep)) == 1);
        File.WriteAllLines(Path.Combine(rec, "probes.txt"), probes); File.WriteAllLines(Path.Combine(rep, "probes.txt"), probes);
        // P2-1: the growth put-back, listed and bounded
        string Own(int x, int y, int z) => y == 100 ? "game:soil-medium-normal" : "game:air";
        var wantGrowth = new[] { "10 101 10 game:leaves-grown-oak", "11 101 10 game:leaves-grown-oak" };
        var nowGrowth = new[] { "10 101 10 game:leaves-grown-oak", "12 100 10 game:log-grown-oak-ud" };
        // the decoration set as the server takes it (IsDecoration on the game's blocks), here by the codes' families
        bool Deco(string code) => code == "game:air" || code.StartsWith("game:mushroom-", StringComparison.Ordinal) || code.StartsWith("game:tallgrass-", StringComparison.Ordinal);
        var plan = PutBackPlan(nowGrowth, wantGrowth, Own, Deco);
        Check("put-back: a replay-only log back to the column's soil, the record's missing leaf laid", plan.Count == 2
            && plan.Any(c => c.X == 12 && c.Base == "game:soil-medium-normal" && c.Replay == "game:log-grown-oak-ud" && !c.BaseFromRecord && !c.Decoration)
            && plan.Any(c => c.X == 11 && c.Base == "game:leaves-grown-oak" && c.Replay == "game:air" && c.BaseFromRecord && !c.Decoration));
        Check("put-back: its lines name column, cell, base and replay block", plan[0].Line == "column 0_0 cell 12 100 10 base game:soil-medium-normal replay game:log-grown-oak-ud (the column's own) counted");
        Check("put-back within the bound, vanilla blocks only: no problem", PutBackProblems(plan, MaxPutBackPerWorld).Count == 0);
        var earthCell = PutBackPlan(nowGrowth.Append("13 100 10 earth:soil-anything").ToArray(), wantGrowth, Own, Deco);
        Check("PLANT a put-back over an earth: block fails", PutBackProblems(earthCell, MaxPutBackPerWorld).Any(p => p.Contains("an Earth block")));
        var earthGrowth = PutBackPlan(nowGrowth, wantGrowth.Append("14 101 10 earth:anything").ToArray(), Own, Deco);
        Check("PLANT the record's growth being an earth: block fails", PutBackProblems(earthGrowth, MaxPutBackPerWorld).Any(p => p.Contains("an Earth block")));
        var many = PutBackPlan(Enumerable.Range(0, MaxPutBackPerWorld + 1).Select(i => $"{20 + i} 101 10 game:leaves-grown-oak").ToArray(), Array.Empty<string>(), Own, Deco);
        Check($"PLANT {MaxPutBackPerWorld + 1} counted put-backs (leaves) in one world fail (bound {MaxPutBackPerWorld})", PutBackProblems(many, MaxPutBackPerWorld).Any(p => p.Contains("above the bound")));
        Check($"{MaxPutBackPerWorld} counted put-backs pass", PutBackProblems(many.Take(MaxPutBackPerWorld).ToList(), MaxPutBackPerWorld).Count == 0);
        Block B(string code, int id, int replaceable, EnumBlockMaterial m, string liquid = null) => new Block { Code = new AssetLocation(code), BlockId = id, Replaceable = replaceable, BlockMaterial = m, LiquidCode = liquid };
        Check("IsDecoration: air, a mushroom (3000), tallgrass (6000), a loose stick (6500)", IsDecoration(B("game:air", 0, 9999, EnumBlockMaterial.Air))
            && IsDecoration(B("game:mushroom-chanterelle-normal", 5, 3000, EnumBlockMaterial.Plant)) && IsDecoration(B("game:tallgrass-short-free", 6, 6000, EnumBlockMaterial.Plant))
            && IsDecoration(B("game:loosestick-free", 7, 6500, EnumBlockMaterial.Wood)));
        Check("IsDecoration: not leaves (4000), soil (400), a log (500), water (9500), an earth: plant, an unknown block", !IsDecoration(B("game:leaves-placed-oak", 8, 4000, EnumBlockMaterial.Leaves))
            && !IsDecoration(B("game:soil-medium-normal", 9, 400, EnumBlockMaterial.Soil)) && !IsDecoration(B("game:log-grown-oak-ud", 10, 500, EnumBlockMaterial.Wood))
            && !IsDecoration(B("game:water-still-7", 11, 9500, EnumBlockMaterial.Other, "water")) && !IsDecoration(B("earth:mushroom-x", 12, 3000, EnumBlockMaterial.Plant)) && !IsDecoration(null));
        // the split: a whole mushroom patch (as ground replay 2's 26 cells) is listed, not counted; a log among it is counted
        var patch = Enumerable.Range(0, 26).Select(i => $"{40 + i} 101 10 game:mushroom-chanterelle-normal").ToArray();
        var patchPlan = PutBackPlan(patch, Array.Empty<string>(), Own, Deco);
        Check("26 replay-only mushrooms: put back and listed as decoration, no problem", patchPlan.Count == 26 && patchPlan.All(c => c.Decoration && c.Line.EndsWith(" decoration")) && PutBackProblems(patchPlan, MaxPutBackPerWorld).Count == 0);
        var mixed = PutBackPlan(patch.Concat(Enumerable.Range(0, MaxPutBackPerWorld + 1).Select(i => $"{80 + i} 100 10 game:log-grown-oak-ud")).ToArray(), Array.Empty<string>(), Own, Deco);
        Check($"PLANT {MaxPutBackPerWorld + 1} logs among the mushrooms fail on the counted bound", PutBackProblems(mixed, MaxPutBackPerWorld).Any(p => p.StartsWith($"{MaxPutBackPerWorld + 1} counted", StringComparison.Ordinal)));
        var overSoil = PutBackPlan(new[] { "90 100 10 game:mushroom-deathcap-normal" }.Concat(Enumerable.Range(0, MaxPutBackPerWorld).Select(i => $"{91 + i} 100 10 game:tallgrass-short-free")).ToArray(), Array.Empty<string>(), Own, Deco);
        Check($"PLANT decoration where the column left soil counts (soil is not decoration): {MaxPutBackPerWorld + 1} such cells fail", PutBackProblems(overSoil, MaxPutBackPerWorld).Any(p => p.Contains("above the bound")));
        // EA-0325 point 2 and EA-0314: the road places
        var cols = new[] { "1 2 Rotterdam", "3 4 Cologne (a built bridge)", "5 6 Somewhere (a restored paved stair)" };
        var attr = new Dictionary<string, (int Calls, long Changed)> { ["3 4 RoadPass.LayBridges"] = (1, 120) };
        var stairs = new Dictionary<string, long> { ["5 6"] = 2 };
        Check("the bridge column laid blocks, the restored-stair column stairs: no problem", RoadPlaceProblems("default", cols, attr, stairs, false, out _).Count == 0);
        attr["3 4 RoadPass.LayBridges"] = (1, 0);
        Check("PLANT the bridge column laid nothing: refused", RoadPlaceProblems("default", cols, attr, stairs, false, out _).Count == 1);
        attr.Remove("3 4 RoadPass.LayBridges");
        Check("PLANT LayBridges never called in the bridge column: refused", RoadPlaceProblems("default", cols, attr, stairs, false, out _).Count == 1);
        Check("PLANT no built-bridge column in the default world: refused", RoadPlaceProblems("default", new[] { cols[0], cols[2] }, attr, stairs, false, out _).Count == 1);
        Check("other worlds need no road place", RoadPlaceProblems("ground", cols.Take(1), attr, stairs, false, out _).Count == 0);
        attr["3 4 RoadPass.LayBridges"] = (1, 120);
        stairs["5 6"] = 0;
        Check("PLANT the restored-stair column laid none: refused", RoadPlaceProblems("default", cols, attr, stairs, false, out _).Count == 1);
        stairs["5 6"] = -1;
        Check("PLANT RoadPass's stair ids unreadable: refused", RoadPlaceProblems("default", cols, attr, stairs, false, out _).Count == 1);
        stairs["5 6"] = 2;
        Check("(port) PLANT a default-world record or replay naming no restored-stair column: refused", RoadPlaceProblems("default", cols.Take(2), attr, stairs, false, out _).Count == 1);
        var withSearch = cols.Take(2).Append("7 8 search 1 (45.8,7.1)").ToArray();
        attr["7 8 RoadPass.RestoreSurface"] = (1, 9); stairs["7 8"] = 3;
        Check("(port) a search run without a restored-stair column: no problem", RoadPlaceProblems("default", withSearch, attr, stairs, true, out var report).Count == 0);
        Check("a search column is reported with its restored cells and stairs", report.Any(l => l == "search column 7_8 (search 1 (45.8,7.1)): RestoreSurface changed 9 cells, 3 paved stairs"));
        // (port, 1.23) the restored-stair place by game: 1.22 records keep Paris; a game without a chosen place is refused
        Check("(port) a 1.22 record keeps north of Paris (6474_1421's place) and is not refused", RestoredStairPlacesFor("1.22.7") is { Length: 1 } p122
            && p122[0].Name == "north of Paris" + RestoredStairPlace && p122[0].Lat == 49.1367 && p122[0].Lon == 2.3004 && RestoredStairRefusal("1.22.7", p122, false) == null);
        Check("(port) a 1.23 record takes the 1.23 list, never Paris", RestoredStairPlacesFor("1.23.0-pre.3") == RestoredStairPlaces123
            && !RestoredStairPlacesFor("1.23.0").Any(p => p.Lat == 49.1367 && p.Lon == 2.3004));
        Check("(port) PLANT a 1.23 record without a chosen place is refused", RestoredStairRefusal("1.23.0-pre.3", Array.Empty<(string, double, double)>(), false) != null);
        Check("(port) PLANT a record on a game with no list (1.24.0) is refused", RestoredStairRefusal("1.24.0", RestoredStairPlacesFor("1.24.0"), false) != null);
        Check("(port) a 1.23 search run without a chosen place runs", RestoredStairRefusal("1.23.0-pre.3", Array.Empty<(string, double, double)>(), true) == null);
        Check("(port) the 1.23 list " + (RestoredStairPlaces123.Length == 0 ? "is still empty: a 1.23 default record is refused until the search's hit is added"
            : "names its places as restored-stair places"), RestoredStairPlaces123.All(p => p.Name.EndsWith(RestoredStairPlace, StringComparison.Ordinal))
            && (RestoredStairPlaces123.Length > 0) == (RestoredStairRefusal("1.23.0-pre.3", RestoredStairPlacesFor("1.23.0-pre.3"), false) == null));
        // the paved-stair count: block ids at even entries, fluids at odd
        var fake = new FakeRoadPass();
        int[] before = { 1, 0, 2, 0, 3, 0, 6, 0 }, after = { 6, 0, 10, 0, 1, 7, 6, 0 };
        Check("RestoreSurface's paved stairs: two laid (a fluid id and an unchanged stair do not count)", PavedStairsLaid(fake, before, after) == 2);
        Check("PLANT a pass without stair ids gives -1", PavedStairsLaid(new object(), before, after) == -1);
        // the search's places
        string was = Environment.GetEnvironmentVariable("EARTH_RULER_LEVELB_SEARCH");
        try
        {
            Environment.SetEnvironmentVariable("EARTH_RULER_LEVELB_SEARCH", "45.869,7.171; 47.004,11.506");
            var sp = SearchPlaces();
            Check("search places parsed", sp.Count == 2 && sp[0].Name == "search 1 (45.869,7.171)" && sp[1].Lon == 11.506);
            Environment.SetEnvironmentVariable("EARTH_RULER_LEVELB_SEARCH", "45.869;7.171");
            bool threw = false; try { SearchPlaces(); } catch (InvalidOperationException) { threw = true; }
            Check("PLANT a malformed search place is refused", threw);
        }
        finally { Environment.SetEnvironmentVariable("EARTH_RULER_LEVELB_SEARCH", was); }
        // (level B 20) a bridge replay's decision families: shared inputs, one-sided counted, a floor of half the record's
        IEnumerable<string> Deposits(int from, int to, int skippedAt = -1) => Enumerable.Range(from, to - from).Select(i => $"deposit chunk 1,{i} at 32,{i},64 variant game:ore => {(i == skippedAt ? "skipped" : "ran")}");
        var recDeposits = Decisions.Read(Deposits(0, 10), out var recAmb);
        int Mode(IEnumerable<string> now, bool bridge)
        {
            Decisions.CompareRead(recDeposits, recAmb, Decisions.Read(now, out var nowAmb), nowAmb, new[] { "deposit" }, new HashSet<string>(), Array.Empty<string>(), bridge, out int bad);
            return bad;
        }
        Check("decisions: a same-game replay meeting 7 of the record's 10 inputs and 3 others fails (replayed whole)", Mode(Deposits(3, 13), false) == 6);
        Check("decisions: a bridge replay of it passes (7 shared of 10 and 10, more than half of each; the one-sided counted)", Mode(Deposits(3, 13), true) == 0);
        Check("PLANT a bridge replay meeting 4 of the record's 10 inputs fails its floor", Mode(Deposits(6, 16), true) == 2);
        Check("PLANT a bridge replay meeting exactly half of the record's inputs fails (the floor is strict)", Mode(Deposits(5, 15), true) == 2);
        Check("PLANT a bridge replay meeting all the record's inputs and 20 more of its own fails (its one-sided inputs bounded)", Mode(Deposits(0, 30), true) == 1);
        Check("PLANT a bridge replay with another outcome on a shared input fails", Mode(Deposits(3, 13, skippedAt: 5), true) == 1);
        // (EA-0469) -WorldFrom: the record's inputs in land the old build made are left out, and nothing else is
        Check("decisions: each measured family's input names its column", Decisions.ColumnOf("deposit chunk 6762,3122 at 216288,-99,100025 variant rock") == (6762, 3122)
            && Decisions.ColumnOf("tallgrass x 0 y 110 z 0 column 6775,3132 rain 1") == (6775, 3132) && Decisions.ColumnOf("layers rand 0 rain 1 y 119 at 216831,118,100220 first 2") == (6775, 3131) && Decisions.ColumnOf("tree somewhere") == null);
        int Old(IEnumerable<string> now, params (int, int)[] land)
        {
            Decisions.CompareRead(recDeposits, recAmb, Decisions.Read(now, out var nowAmb), nowAmb, new[] { "deposit" }, new HashSet<string>(), Array.Empty<string>(), false, out int bad, land.ToHashSet());
            return bad;
        }
        Check("decisions: a replay in an old world lacking the inputs of the two columns the old build made passes", Old(Deposits(2, 10), (1, 0), (1, 1)) == 0);
        Check("PLANT it lacks a third column's, which the old build did not make", Old(Deposits(3, 10), (1, 0), (1, 1)) == 1);
        Check("PLANT another outcome in a column that this run made fails, whatever the old build made", Old(Deposits(2, 10, skippedAt: 5), (1, 0), (1, 1), (1, 5)) == 1);
        Check("PLANT an input only this run met fails", Old(Deposits(2, 11), (1, 0), (1, 1)) == 1);
        Check("PLANT a column of the old build's land that this run made in part fails", Old(Deposits(2, 10).Append("deposit chunk 1,1 at 33,1,64 variant game:other => ran"), (1, 0), (1, 1)) == 2);
        // (level B 20) the structure-guard family, through the real patches on stand-ins
        StructureGuards.SelfTest(Check);
        // (port P0) the block entities, read from the chunk's field under its lock, never through the 1.23 getter
        var old = new Chunk122(); var neu = new Chunk123 { blockEntities = new() };
        foreach (var (bx, by, bz) in new[] { (3, 70, 5), (31, 2, 0) })
        {
            old.BlockEntities[new BlockPos(bx, by, bz)] = new FakeBlockEntity { Pos = new BlockPos(bx, by, bz) };
            neu.blockEntities[(by * 32 + bz) * 32 + bx] = new FakeBlockEntity { Pos = new BlockPos(bx, by, bz) };
        }
        var oldLines = Snapshot.BlockEntitiesOf(old).OrderBy(s => s, StringComparer.Ordinal).ToList();
        Check("block entities: a 1.22.7 chunk (BlockPos keys) and a 1.23 chunk (index keys) give the same lines",
            oldLines.Count == 2 && oldLines.SequenceEqual(Snapshot.BlockEntitiesOf(neu).OrderBy(s => s, StringComparer.Ordinal)) && oldLines[0].StartsWith("3,70,5 ", StringComparison.Ordinal));
        var empty = new Chunk123();
        Check("block entities: a 1.23 chunk without its dictionary reads empty and is left without one", !Snapshot.BlockEntitiesOf(empty).Any() && empty.blockEntities == null);
        var dropped = new Chunk123 { blockEntities = new() { [0] = neu.blockEntities.Values.First() } };
        var noneBefore = new List<string>(); var someState = new byte[] { 1, 2, 3 };
        Check("PLANT a block entity the handler added, dropped in the replay: the outputs differ",
            !Snapshot.WithBlockEntityChange(someState, noneBefore, Snapshot.BlockEntitiesOf(neu).ToList()).AsSpan().SequenceEqual(Snapshot.WithBlockEntityChange(someState, noneBefore, Snapshot.BlockEntitiesOf(dropped).ToList())));
        bool Throws(Action a) { try { a(); return false; } catch (InvalidOperationException) { return true; } }
        Check("PLANT a chunk type with no block-entity field, or with both, is refused (never read as empty)",
            Throws(() => Snapshot.BlockEntitiesOf(new object()).ToList()) && Throws(() => Snapshot.BlockEntitiesOf(new ChunkBoth()).ToList()));
        // (level B 20) by code: the record's states in this run's ids
        var recTable = IdTable.Parse(new[] { "0 game:air", "1 game:rock-a", "2 game:rock-b", "3 game:rock-c" });
        var swapped = IdTable.Parse(new[] { "0 game:air", "1 game:rock-b", "2 game:rock-a", "3 game:rock-c", "4 game:new" });
        Check("ids: the record's own table (and one with blocks added after it) is no translation", IdTable.Map(recTable, recTable, out _, out _) == null
            && IdTable.Map(recTable, IdTable.Parse(new[] { "0 game:air", "1 game:rock-a", "2 game:rock-b", "3 game:rock-c", "4 game:new" }), out _, out _) == null);
        var byCode = IdTable.Map(recTable, swapped, out int movedIds, out var missingCodes);
        Check("ids: two codes swapped between the games: 2 ids moved, none missing", byCode != null && movedIds == 2 && missingCodes.Count == 0 && byCode(1) == 2 && byCode(2) == 1 && byCode(3) == 3);
        // the record laid rock-a (record id 1) at cell 0, in the top rock map and in a bridge's mod data
        byte[] recorded = Snapshot.WithBlockEntityChange(FakeState(1), new List<string>(), new List<string>());
        byte[] replayRight = Snapshot.WithBlockEntityChange(FakeState(2), new List<string>(), new List<string>());   // rock-a here is id 2
        byte[] replaySwapped = Snapshot.WithBlockEntityChange(FakeState(1), new List<string>(), new List<string>()); // id 1 here is rock-b
        Check("ids: by code, the replay that laid rock-a (another id here) is the record's", Snapshot.TranslateIds(recorded, byCode).AsSpan().SequenceEqual(replayRight));
        Check("PLANT an id swap in a by-code replay (rock-b laid where the record laid rock-a, the same raw id) is DIFFERENT, where raw ids would pass it",
            !Snapshot.TranslateIds(recorded, byCode).AsSpan().SequenceEqual(replaySwapped) && recorded.AsSpan().SequenceEqual(replaySwapped));
        Check("ids: the translation keeps everything but the ids (identity map: the same bytes)", Snapshot.TranslateIds(recorded, id => id).AsSpan().SequenceEqual(recorded));
        var noC = IdTable.Map(recTable, IdTable.Parse(new[] { "0 game:air", "1 game:rock-a", "2 game:rock-b" }), out _, out var lost);
        Check("ids: a code this game lacks is never equal (an unmapped id, and the layers outcome names it)", lost.SequenceEqual(new[] { "game:rock-c" })
            && IdTable.IsUnmapped(noC(3)) && IdTable.Outcome("1,3,2", noC, recTable) == "1,?game:rock-c,2" && IdTable.Outcome("1,3,2", byCode, recTable) == "2,3,1");
        // (EA-0391) the block layers' decisions by code: the input's " first " id is translated as the outcome's ids are
        (int Bad, List<string> Lines) Layers(System.Func<int, int> map, params string[] now)
        {
            var a = Decisions.Read(new[] { "layers at 1 first 1 ocean False => 1,3", "layers at 1 first 2 ocean False => 3", "AMBIGUOUS layers at 2 first 1 ocean False" }, out var ambA);
            var b = Decisions.Read(now, out var ambB);
            Decisions.ToThisRunsIds(a, ambA, map, recTable);
            // (the ambiguous key is the record's own fault: one failure in every case here)
            var lines = Decisions.CompareRead(a, ambA, b, ambB, new[] { "layers" }, new HashSet<string>(), Array.Empty<string>(), false, out int bad);
            return (bad, lines);
        }
        const string unsureHere = "AMBIGUOUS layers at 2 first 2 ocean False";
        int unsureOnly = Layers(byCode, "layers at 1 first 2 ocean False => 2,3", "layers at 1 first 1 ocean False => 3", unsureHere).Bad;
        Check("ids: block-layer decisions with two blocks swapped are the record's (only its ambiguous key is counted)", unsureOnly == 2);
        Check("PLANT a block-layer decision on another block than the record's fails", Layers(byCode, "layers at 1 first 3 ocean False => 2,3", "layers at 1 first 1 ocean False => 3", unsureHere).Bad == unsureOnly + 2);
        Check("PLANT a block-layer decision that lays another block fails", Layers(byCode, "layers at 1 first 2 ocean False => 1,3", "layers at 1 first 1 ocean False => 3", unsureHere).Bad == unsureOnly + 1);
        // (EA-0391, probes 11) the hashes over block ids: by code where both have one, by number against an older record
        string shaA = new('A', 64), shaB = new('B', 64), shaC = new('C', 64);
        Check("probes: other ids, the same codes: same", SameMeasure($"pick at 1 column 9 {shaA} codes {shaC}", $"pick at 1 column 9 {shaB} codes {shaC}"));
        Check("PLANT probes: the same ids, other codes", !SameMeasure($"pick at 1 column 9 {shaA} codes {shaC}", $"pick at 1 column 9 {shaA} codes {shaB}"));
        Check("PLANT probes: another column length beside the same codes", !SameMeasure($"pick at 1 column 9 {shaA} codes {shaC}", $"pick at 1 column 8 {shaA} codes {shaC}"));
        Check("probes: a record without codes is compared by number", SameMeasure($"codes 1 2: sha {shaA}", $"codes 1 2: sha {shaA} codes {shaC}")
            && !SameMeasure($"codes 1 2: sha {shaA}", $"codes 1 2: sha {shaB} codes {shaC}"));
        Check("PLANT probes: a run that lost its codes", !SameMeasure($"codes 1 2: sha {shaA} codes {shaC}", $"codes 1 2: sha {shaA}"));
        // (EA-0391) a run whose file cannot be written ends, though its report cannot be written either
        {
            int stopped = 0, killed = 0; var said = new List<string>(); int once = 0;
            void End() => RulerMod.EndRun(new IOException("There is not enough space on the disk."), ref once, said.Add, _ => throw new IOException("full"), () => stopped++, () => killed++);
            End(); End();
            Check("a run whose own file cannot be written stops the server, once, and says why", stopped == 1 && killed == 1 && said.Count > 0 && said[0].Contains("not enough space"));
        }
        // the installed game's own chunk type (VINTAGE_STORY: run once per game)
        string game = Environment.GetEnvironmentVariable("VINTAGE_STORY") is { Length: > 0 } g ? g : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vintagestory");
        string lib = Path.Combine(game, "VintagestoryLib.dll");
        var serverChunk = File.Exists(lib) ? System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyPath(lib).GetType("Vintagestory.Server.ServerChunk") : null;
        Check($"block entities: the game's ServerChunk ({lib}) has one block-entity field and its lock", serverChunk != null && !Throws(() => Snapshot.BlockEntityFields(serverChunk)));
        if (serverChunk != null && !Throws(() => Snapshot.BlockEntityFields(serverChunk))) Console.WriteLine("     read " + Snapshot.BlockEntityFields(serverChunk).Map.DeclaringType.Name + "." + Snapshot.BlockEntityFields(serverChunk).Map.Name + " under " + Snapshot.BlockEntityFields(serverChunk).Lock.Name);
        Console.WriteLine(failed == 0 ? "RESULT levelb-selftest: all passed" : $"RESULT levelb-selftest: {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>(version 18, EA-0314) EARTH_RULER_LEVELB_SEARCH="lat,lon;lat,lon": candidate places for a restored-stair column,
    /// added to a default-world record's columns; such a run reports each candidate (roads.txt) and is never a record.</summary>
    static List<(string Name, double Lat, double Lon)> SearchPlaces()
    {
        string s = Environment.GetEnvironmentVariable("EARTH_RULER_LEVELB_SEARCH");
        var list = new List<(string, double, double)>();
        if (string.IsNullOrWhiteSpace(s)) return list;
        foreach (string p in s.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var ll = p.Split(',');
            if (ll.Length != 2 || !double.TryParse(ll[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double lat)
                || !double.TryParse(ll[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double lon))
                throw new InvalidOperationException("level B: EARTH_RULER_LEVELB_SEARCH entry '" + p + "' is not lat,lon");
            list.Add(($"search {list.Count + 1} ({p})", lat, lon));
        }
        return list;
    }

    Call Enter(string key, IChunkColumnGenerateRequest request)
    {
        string name = request.ChunkX + "_" + request.ChunkZ + "_" + key;
        int n = calls.AddOrUpdate(name, 1, (_, v) => v + 1);
        if (n > 1) { name += "_" + n; repeated.Enqueue(name); }
        if (record) return new Call { Name = name, Key = key, Before = Snapshot.Take(request), BlockEntitiesBefore = Snapshot.BlockEntities(request), IdsBefore = depthsKeys.Contains(key) ? BlockIds(request) : null };
        string file = Path.Combine(dir, name + ".snap");
        if (!File.Exists(file)) { results.Enqueue("NORECORD " + name); return null; }
        replayed.TryAdd(name, 0);
        byte[] wantBefore, wantAfter;
        using (var f = File.OpenRead(file))
        using (var z = new GZipStream(f, CompressionMode.Decompress))
        using (var r = new BinaryReader(z))
        {
            wantBefore = r.ReadBytes(r.ReadInt32());
            wantAfter = r.ReadBytes(r.ReadInt32());
        }
        // (level B 20) another id table: the record's states in this run's ids, by code; an input holding a block this game
        // has no code for cannot be put back, and the call is a difference
        if (idMap != null)
        {
            int unmapped = 0;
            int Here(int id) { int v = idMap(id); if (IdTable.IsUnmapped(v)) unmapped++; return v; }
            wantBefore = Snapshot.TranslateIds(wantBefore, Here);
            int inInput = unmapped;
            wantAfter = Snapshot.TranslateIds(wantAfter, Here);
            if (inInput > 0)
            {
                replayed.TryAdd(name, 0);
                Interlocked.Increment(ref compared);
                results.Enqueue("DIFFERENT " + name + ": the record's input holds " + inInput + " block or fluid values whose code this game lacks (not put back)");
                return null;
            }
        }
        bool sameInput = Snapshot.Take(request).AsSpan().SequenceEqual(wantBefore);
        Snapshot.Restore(request, wantBefore);
        return new Call { Name = name, Key = key, WantAfter = wantAfter, SameInput = sameInput, BlockEntitiesBefore = Snapshot.BlockEntities(request), IdsBefore = depthsKeys.Contains(key) ? BlockIds(request) : null };
    }

    /// <summary>(level B 8, EA-0299) Each recorded column's block ids (layer 0) after its last wrapped handler: what the
    /// column's own handlers left, before any later neighbour's growth reached it.</summary>
    static readonly ConcurrentDictionary<(int X, int Z), int[]> ownBlocks = new();

    /// <summary>(fix window, after the first level B 19 runs) Session-wide totals a probe line ends with: they sum every chunk
    /// the session generated, the settled neighbours included, which differ from run to run. Reported, never compared.</summary>
    static readonly string[] SessionTotals = { " Layer pass this session (" };

    /// <summary>The compared part of a probe line: everything before its session-wide total, if it has one.</summary>
    internal static string Measured(string line, out string session)
    {
        foreach (var m in SessionTotals)
        {
            int i = line.IndexOf(m, StringComparison.Ordinal);
            if (i >= 0) { session = line.Substring(i + 1); return line.Substring(0, i); }
        }
        session = null;
        return line;
    }

    /// <summary>Equal measured parts, and a session total on both lines or on neither.</summary>
    internal static bool SameMeasure(string a, string b)
    {
        (a, b) = ByCode(a, b);
        return Measured(a, out string sa) == Measured(b, out string sb) && (sa == null) == (sb == null);
    }

    /// <summary>(EA-0391) A probe line that hashes blocks ends "&lt;SHA-256 over ids&gt; codes &lt;SHA-256 over codes&gt;" from
    /// probes 11 on. Two such lines are compared by their codes: an id is another block's in a build with more blocks. A
    /// record before 11 has only the ids, so this run's codes are left out.</summary>
    static (string, string) ByCode(string recorded, string now)
    {
        const int Sha = 64, Tail = Sha + 7 + Sha;   // "<ids> codes <codes>"
        static bool Has(string l) => l.Length > Tail && string.CompareOrdinal(l, l.Length - Sha - 7, " codes ", 0, 7) == 0;
        if (Has(recorded) && Has(now)) return (recorded[..^Tail] + recorded[^Sha..], now[..^Tail] + now[^Sha..]);
        return !Has(recorded) && Has(now) ? (recorded, now[..^(7 + Sha)]) : (recorded, now);
    }

    /// <summary>(version 21) The record's probe lines. Probes 9 (level B 19 and 20) ended with a ground moisture family, which
    /// Earth no longer has (its decision 0129): those lines are left out, and the rest must be the replay's.</summary>
    static List<string> RecordedProbes(string file)
    {
        var lines = File.ReadAllLines(file).ToList();
        if (lines.Count == 0 || lines[0] is not ("probes 9" or "probes 10")) return lines;
        bool moisture = lines[0] == "probes 9";
        // (EA-0391: 11 adds the hashes over block codes, which ByCode leaves out against an older record)
        lines[0] = "probes " + AdapterProbes.Version;
        if (!moisture) return lines;
        lines.RemoveAll(l => l.StartsWith("moisture ", StringComparison.Ordinal) || l.StartsWith("family moisture ", StringComparison.Ordinal));
        return lines;
    }

    static bool CompareProbes(string recordDir, IReadOnlyList<string> probes, List<string> lines)
    {
        string recorded = Path.Combine(recordDir, "probes.txt");
        if (!File.Exists(recorded))
        {
            lines.Add("adapter probes: the record has none (a record before level B 5: record again)");
            return false;
        }
        var was = RecordedProbes(recorded);
        var differ = Enumerable.Range(0, Math.Max(was.Count, probes.Count))
            .Where(i => i >= was.Count || i >= probes.Count || !SameMeasure(was[i], probes[i])).ToList();
        int sessionOnly = Enumerable.Range(0, Math.Min(was.Count, probes.Count)).Count(i => was[i] != probes[i] && !differ.Contains(i));
        if (sessionOnly > 0)
        {
            int first = Enumerable.Range(0, Math.Min(was.Count, probes.Count)).First(i => was[i] != probes[i] && !differ.Contains(i));
            Measured(was[first], out string a); Measured(probes[first], out string b);
            lines.Add($"session totals differ on {sessionOnly} lines, not compared (neighbours differ run to run); first: recorded {a} | now {b}");
        }
        bool ok = differ.Count == 0;
        lines.Add(ok ? "adapter probes: " + was.Count + " lines, the record's"
            : "adapter probes: NOT the record's (" + differ.Count + " of " + Math.Max(was.Count, probes.Count)
                + " lines differ; probes.txt beside the record's)");
        foreach (int i in differ.Take(30))
            lines.Add("  PROBE line " + (i + 1) + ": recorded " + (i < was.Count ? was[i] : "(none)")
                + " | now " + (i < probes.Count ? probes[i] : "(none)"));
        return ok;
    }

    public static int ProbesCommand(string recordDir, string replayDir)
    {
        var lines = new List<string>();
        bool ok = CompareProbes(recordDir, File.ReadAllLines(Path.Combine(replayDir, "probes.txt")), lines);
        foreach (string line in lines) Console.WriteLine(line);
        Console.WriteLine(ok ? "RESULT same" : "RESULT DIFFERENT");
        return ok ? 0 : 1;
    }

    /// <summary>(level B 8) The block id the recorded column's own handlers last left at a position, or -1 where none is
    /// known (not a recorded column, or level B not running).</summary>
    public static int OwnBlockAt(int x, int y, int z)
    {
        if (y < 0 || !ownBlocks.TryGetValue((x >> 5, z >> 5), out var a)) return -1;
        int i = (y >> 5) * Snapshot.CellCount + (((y & 31) * 32 + (z & 31)) * 32 + (x & 31));
        return i < a.Length ? a[i] : -1;
    }

    void Leave(Call call, IChunkColumnGenerateRequest request)
    {
        {
            var ids = BlockIds(request);
            ownBlocks[(request.ChunkX, request.ChunkZ)] = ids;
            if (call.IdsBefore != null)
            {
                var ore = Volatile.Read(ref isOre);
                if (ore == null)
                {
                    var blocks = api.World.Blocks;
                    ore = new bool[blocks.Count];
                    for (int b = 0; b < blocks.Count; b++) ore[b] = blocks[b]?.Code?.Path.StartsWith("ore-", StringComparison.Ordinal) == true;
                    Volatile.Write(ref isOre, ore);
                }
                bool Ore(int id) => id > 0 && id < ore.Length && ore[id];
                long swaps = 0;
                for (int i = 0; i < ids.Length; i++)
                    if (ids[i] != call.IdsBefore[i] && Ore(call.IdsBefore[i]) && Ore(ids[i])) swaps++;
                Interlocked.Add(ref oreSwaps, swaps);
            }
        }
        // the state after the handler, and the block entities it added or removed (they can't be put back, so a handler's
        // input may hold vanilla's of another run: what the handler itself changed is compared)
        byte[] plain = Snapshot.Take(request);
        var entitiesAfter = Snapshot.BlockEntities(request);
        byte[] after = Snapshot.WithBlockEntityChange(plain, call.BlockEntitiesBefore, entitiesAfter);
        if (record)
        {
            // (SU-0013 O2) activity: whether this call changed the column (blocks, fluids, data, heights or block entities)
            bool changed = !plain.AsSpan().SequenceEqual(call.Before) || !call.BlockEntitiesBefore.SequenceEqual(entitiesAfter);
            activity.AddOrUpdate(call.Key, (1, changed ? 1 : 0), (_, v) => (v.Calls + 1, v.Changed + (changed ? 1 : 0)));
            using var f = File.Create(Path.Combine(dir, call.Name + ".snap"));
            using var z = new GZipStream(f, CompressionLevel.Fastest);
            using var w = new BinaryWriter(z);
            w.Write(call.Before.Length); w.Write(call.Before); w.Write(after.Length); w.Write(after);
            return;
        }
        bool same = after.AsSpan().SequenceEqual(call.WantAfter);
        Interlocked.Increment(ref compared);
        if (same) Interlocked.Increment(ref equal);
        results.Enqueue((same ? "same " : "DIFFERENT ") + call.Name + (call.SameInput ? " (its input was the baseline's already)" : " (input put back)") +
            (same ? "" : ": " + Snapshot.Explain(call.WantAfter, after)));
    }

    // ------------------------------------------------------------------------------------------------ the run

    /// <summary>(Gate 1 round 3, Codex 3) The server's data health, asked through the probe (Probe.Healthy: missed GLO-90
    /// reads since the model was built, EarthData's readers' failures such as a damaged weather.bin): null when healthy. On a
    /// build without the probe interface (frozen main, for the comparison across builds) only the readers' failures, through
    /// EarthData's ...Error members by reflection: its missed GLO-90 reads can't be counted (no per-reader count), which
    /// levelb.txt then says.</summary>
    string Health(EarthMapSystem core)
    {
        if (core?.Model == null) return "Earth has no model";
        if (HasProbe) return ProbeHealth(core);
        foreach (var p in core.Model.Data.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.PropertyType == typeof(string) && p.Name.EndsWith("Error", StringComparison.Ordinal)).OrderBy(p => p.Name, StringComparer.Ordinal))
            if (p.GetValue(core.Model.Data) is string why) return "EarthData." + p.Name + ": " + why;
        return null;
    }

    /// <summary>Whether the measured EarthMap.dll has the probe interface (a build before it, frozen main, has not).</summary>
    static bool HasProbe => typeof(EarthMapSystem).Assembly.GetType("EarthMap.Probing.Probe") != null;

    // (its own method, never inlined: on a build without the probe it is never compiled)
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static string ProbeHealth(EarthMapSystem core)
    {
        try { Probe.Live(core.Model, core.Params).Healthy(); return null; }
        catch (ProbeDataMissing e) { return e.Message; }
    }

    string healthAtStart;

    /// <summary>(version 4) The earth-params the save holds, or null when it holds none: the bytes' SHA-256, then their fields.</summary>
    string SavedParams()
    {
        byte[] b = api.WorldManager.SaveGame.GetData(EarthMapSystem.SaveKey);
        if (b == null) return null;
        return "sha256 " + Convert.ToHexString(SHA256.HashData(b)) + " bytes " + b.Length + "\n"
            + ParamsText.Write(Vintagestory.API.Util.SerializerUtil.Deserialize<EarthParams>(b));
    }

    /// <summary>(EA-0427) This run's params without the lines of fields newer than the record's build at their off value 0: the save
    /// leaves 0 out of its bytes, so such a world is the record's. Any other extra or missing line still differs.</summary>
    static string WithoutNewFieldsOff(string was, string now)
    {
        var names = new HashSet<string>(was.Split('\n').Where(l => l.Contains('=')).Select(l => l[..l.IndexOf('=')]), StringComparer.Ordinal);
        return string.Join("\n", now.Split('\n').Where(l => !(l.EndsWith("=i:0", StringComparison.Ordinal) && !names.Contains(l[..l.IndexOf('=')]))));
    }

    /// <summary>(version 21, decision 0129) Whether a record's params are this run's. New worlds keep 0 in the two retired grass
    /// fields, where a world of a record of 19 or 20 held 1, and nothing in Earth reads them: for such a record they, and the
    /// saved bytes' hash that they change, are left out of the comparison.</summary>
    internal static bool SameParams(string was, string now, int recordVersion)
    {
        now = WithoutNewFieldsOff(was, now);
        if (was == now) return true;
        static string Rest(string text) => string.Join("\n", text.Split('\n').Where(l => !l.StartsWith("sha256 ", StringComparison.Ordinal)
            && !l.StartsWith("MoistureRules=", StringComparison.Ordinal) && !l.StartsWith("GrassWinterRules=", StringComparison.Ordinal)));
        return recordVersion < 21 && Rest(was) == Rest(now);
    }

    void PlanVolcanic(TerrainModel model, string[] recorded)
    {
        var old = recorded?.Select(l => l.Split(' ', 3)).ToDictionary(a => a[2], a => (X: int.Parse(a[0]), Z: int.Parse(a[1])), StringComparer.Ordinal);
        foreach (int number in VolcanicBodies)
        {
            var v = Geothermal.Bodies.FirstOrDefault(b => b.Number == number) ?? throw new InvalidOperationException("level B volcanic body " + number + " is not in Geothermal.Bodies");
            var plan = (VolcanoPlan)Binders.Construct(typeof(VolcanoPlan),
                new object[] { v, model.Geometry, model.Vertical, new System.Func<double, double, TerrainModel.Column>(model.GetColumn), model.MetresPerBlock });
            void Add(string role, int x, int z)
            {
                if (old != null)
                {
                    // (a replay) the column the record made for this role must be the one this build plans
                    string name = v.Name + " " + role;
                    if (!old.TryGetValue(name, out var at)) throw new InvalidOperationException("level B volcanic record has no column " + name);
                    if ((x >> 5, z >> 5) != (at.X, at.Z)) throw new InvalidOperationException($"level B volcanic column {name} is {x >> 5},{z >> 5} here, {at.X},{at.Z} in the record (the body's plan moved)");
                }
                if (!volcanicPlaces.Any(p => p.Body.Number == v.Number && p.Role == role)) volcanicPlaces.Add((v, plan, x, z, role));
            }
            Add("vent", plan.VentX, plan.VentZ);
            if (plan.Lake) Add("lake edge", plan.VentX + (int)Math.Ceiling(plan.LakeR) + 1, plan.VentZ);
            if (plan.Interior.Ring)
            {
                var witnesses = Volcano.RingWitnesses(model, plan);
                ringWitnesses[v.Number] = witnesses;
                if (witnesses.Count > 0) Add("ring", witnesses[0].X, witnesses[0].Z);
            }
            if (plan.Interior.Edifice) Add("cone", plan.VentX + (int)(plan.Interior.EdgeR / 2), plan.VentZ);
        }
    }

    /// <summary>(EA-0391) The first failure of this run's own work after its start (a full disk), the end of the run, and
    /// whether it was called. The game catches what a handler or a main-thread task throws and goes on, so without this the
    /// server waited for ever.</summary>
    volatile Exception broke;
    Action end;
    int ended;

    void Broke(Exception e)
    {
        broke ??= e;
        // before Run no one can stop the server yet: Run throws it
        if (Volatile.Read(ref end) is { } stop) RulerMod.EndRun(api, outDir, "level B", broke, ref ended, stop);
    }

    /// <summary>At RunGame: the fixed columns (record: from the places; replay: the record's), generated now.</summary>
    public void Run(Action done)
    {
        Volatile.Write(ref end, done);
        if (broke != null) throw new IOException("level B's own work failed before the run", broke);
        var core = api.ModLoader.GetModSystem<EarthMapSystem>();
        healthAtStart = Health(core);
        string list = Path.Combine(dir, "columns.txt");
        // the world both runs made (the same seed and play style): the replay is only a comparison when they are the same world
        File.WriteAllText(Path.Combine(record ? dir : outDir, "params.txt"), ParamsText.Write(core.Params));
        IdsAndGame();
        if (world == "volcanic") PlanVolcanic(core.Model, record ? null : File.ReadAllLines(list));
        if (world == "springs")
        {
            var decoration = AccessTools.TypeByName("Vintagestory.ServerMods.TerraGenConfig")?.GetField("DoDecorationPass", BindingFlags.Public | BindingFlags.Static);
            if (decoration?.GetValue(null) is not true)
                throw new InvalidOperationException("level B springs: the decoration pass is off");
            var recordedColumns = record ? null : File.ReadAllLines(list).Select(l => l.Split(' ')).Select(a => (int.Parse(a[0]), int.Parse(a[1]))).ToHashSet();
            var table = api.ModLoader.GetModSystem<EarthWaterTable>() ?? throw new InvalidOperationException("level B springs: no EarthWaterTable mod system");
            Springs.VerifyPins(core.Model, core.Params, table, recordedColumns);
        }
        if (record)
        {
            var lines = new List<string>();
            if (world == "springs")
            {
                foreach (var pl in Springs.Columns()) lines.Add(pl.X + " " + pl.Z + " " + pl.Name);
            }
            else if (world == "volcanic")
            {
                foreach (var pl in volcanicPlaces)
                {
                    string line = (pl.X >> 5) + " " + (pl.Z >> 5) + " " + pl.Body.Name + " " + pl.Role;
                    if (!lines.Contains(line)) lines.Add(line);
                }
            }
            else
            {
                var places = PlaceNames.Select(n => LevelA.Places.First(p => p.Name == n)).Select(p => (p.Name, p.Lat, p.Lon)).ToList();
                if (world == "ground") places.AddRange(GroundPlaces);
                else if (world == "regional") places.AddRange(RegionalPlaces);
                // (port, 1.23) the restored-stair place of this game; columns.txt keeps it, and a replay reads it from there
                else if (world == "default") { places.AddRange(RoadPlaces); places.AddRange(RestoredStairPlacesFor(GameVersionNow())); places.AddRange(UnsettledPlaces); places.AddRange(SearchPlaces()); }
                foreach (var pl in places)
                {
                    // (the model's geometry, as Probe.FromGeo reads it, so a build without the probe is recorded alike)
                    core.Model.Geometry.FromGeo(pl.Lat, pl.Lon, out double x, out double z);
                    lines.Add(((int)Math.Floor(x) >> 5) + " " + ((int)Math.Floor(z) >> 5) + " " + pl.Name);
                }
            }
            File.WriteAllLines(list, lines);
        }
        columns = File.ReadAllLines(list).Select(l => l.Split(' ')).Select(a => (int.Parse(a[0]), int.Parse(a[1]))).ToHashSet();
        int pending = columns.Count;
        foreach (var (cx, cz) in columns)
            api.WorldManager.LoadChunkColumnPriority(cx, cz, new ChunkLoadOptions
            {
                KeepLoaded = true,   // (level B 9) kept: a column unloaded while its neighbours settle would be generated again
                OnLoaded = () => { if (Interlocked.Decrement(ref pending) == 0) api.Event.EnqueueMainThreadTask(() => OrEnd(() => Settle(done)), "earthruler-levelb"); },
            });
        api.Logger.Notification("EARTHRULER level B: {0} columns requested", columns.Count);
    }

    void VolcanicCounts(List<string> output, List<string> failures)
    {
        var volcanoes = api.ModLoader.Systems.FirstOrDefault(s => s.GetType().FullName == "EarthMap.EarthVolcanoes")
            ?? throw new InvalidOperationException("level B volcanic world has no EarthVolcanoes mod system");
        object Field(object target, string name) => (target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new MissingFieldException(target.GetType().FullName, name)).GetValue(target);
        int lavaId = (int)Field(volcanoes, "lavaId");
        int mapHeight = (int)Field(volcanoes, "mapHeight");
        var materials = Field(volcanoes, "materials") as Array ?? throw new InvalidOperationException("level B volcanic world has no materials");
        int Material(Geothermal.Volcano body, string part)
        {
            object set = materials.GetValue((int)body.MagmaFamily - 1);
            return (int)(set.GetType().GetField(part, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                ?? throw new MissingFieldException(set.GetType().FullName, part)).GetValue(set);
        }
        var counts = new Dictionary<string, int>
        {
            ["lake-lava"] = 0,
            ["intermediate-rock"] = 0,
            ["silicic-rock"] = 0,
            ["ring-witness"] = 0,
            ["ore-in-rock"] = 0,
        };
        // Each chunk column once per body: two roles of one body can fall in one chunk (Gemini, Vo's gate).
        foreach (var pl in volcanicPlaces.Where(p => p.Plan.Lake && (p.Role == "vent" || p.Role == "lake edge"))
                     .GroupBy(p => (p.Body.Number, p.X >> 5, p.Z >> 5)).Select(g => g.First()))
        {
            if (!columns.Contains((pl.X >> 5, pl.Z >> 5))) continue;
            int x0 = (pl.X >> 5) << 5, z0 = (pl.Z >> 5) << 5;
            for (int lz = 0; lz < 32; lz++)
                for (int lx = 0; lx < 32; lx++)
                {
                    int x = x0 + lx, z = z0 + lz;
                    if (!pl.Plan.InLake(pl.Plan.Dist(x, z))) continue;
                    if (api.World.BlockAccessor.GetBlock(new BlockPos(x, pl.Plan.LakeY, z, 0), BlockLayersAccess.Fluid)?.BlockId == lavaId) counts["lake-lava"]++;
                }
        }
        foreach (var group in volcanicPlaces.GroupBy(p => (p.Body.Number, p.X >> 5, p.Z >> 5)))
        {
            var pl = group.First();
            if (!columns.Contains((pl.X >> 5, pl.Z >> 5))) continue;
            var it = pl.Plan.Interior;
            string rockCount = pl.Body.MagmaFamily == Geothermal.Magma.Intermediate ? "intermediate-rock"
                : pl.Body.MagmaFamily == Geothermal.Magma.Silicic ? "silicic-rock" : null;
            var expected = new[]
            {
                (Part: VolcanoInterior.Part.Margin, Name: "Margin"), (Part: VolcanoInterior.Part.Sleeve, Name: "Sleeve"),
                (Part: VolcanoInterior.Part.Plug, Name: "Plug"), (Part: VolcanoInterior.Part.Dyke, Name: "Dyke"),
            }.ToDictionary(p => p.Part, p => Material(pl.Body, p.Name));
            int cx = pl.X >> 5, cz = pl.Z >> 5;
            ushort[] terrain = api.WorldManager.GetChunk(cx, 0, cz)?.MapChunk?.WorldGenTerrainHeightMap
                ?? throw new InvalidOperationException($"level B volcanic column {cx},{cz} has no WorldGenTerrainHeightMap");
            int x0 = cx << 5, z0 = cz << 5;
            for (int lz = 0; lz < 32; lz++)
                for (int lx = 0; lx < 32; lx++)
                {
                    int x = x0 + lx, z = z0 + lz;
                    if (pl.Plan.Dist(x, z) > it.Reach) continue;
                    int top = Math.Min((int)terrain[lz * 32 + lx], mapHeight - 2);
                    if (rockCount != null)
                    {
                        var col = it.Prepare(x, z);
                        if (col.Any)
                        {
                            int lo = Math.Max(1, it.Bottom), hi = Math.Min(mapHeight - 2, Math.Max(top, it.ConduitTop));
                            for (int y = lo; y <= hi; y++)
                                if (expected.TryGetValue(it.At(col, y, top), out int rock)
                                    && api.World.BlockAccessor.GetBlock(new BlockPos(x, y, z, 0), BlockLayersAccess.SolidBlocks)?.BlockId == rock) counts[rockCount]++;
                        }
                    }
                }
        }
        // the ore swaps EarthVolcanoes.Depths made in the recorded columns, from each call's own input and output (Leave)
        if (depthsKeys.Count == 0) failures.Add("volcanic ore-in-rock: no EarthVolcanoes.Depths handler was wrapped");
        counts["ore-in-rock"] = (int)Math.Min(int.MaxValue, Interlocked.Read(ref oreSwaps));
        var chaiten = volcanicPlaces.FirstOrDefault(p => p.Body.Number == VolcanicBodies[2]);
        if (chaiten.Body != null && ringWitnesses.TryGetValue(VolcanicBodies[2], out var witnesses))
        {
            int dyke = Material(chaiten.Body, "Dyke");
            var recorded = volcanicPlaces.Where(p => p.Body.Number == VolcanicBodies[2]).Select(p => (p.X >> 5, p.Z >> 5)).ToHashSet();
            // 16.6: every witness position in the recorded chunks must be the dyke's rock in the handler's output.
            int notDyke = 0;
            foreach (var at in witnesses)
            {
                if (!recorded.Contains((at.X >> 5, at.Z >> 5))) continue;
                if (api.World.BlockAccessor.GetBlock(new BlockPos(at.X, at.Y, at.Z, 0), BlockLayersAccess.SolidBlocks)?.BlockId == dyke) counts["ring-witness"]++;
                else notDyke++;
            }
            output.Add("volcanic ring-witness-not-dyke " + notDyke);
            if (notDyke > 0) failures.Add("volcanic ring-witness: " + notDyke + " witness positions in the recorded chunks are not the dyke's rock");
        }
        foreach (string name in new[] { "lake-lava", "intermediate-rock", "silicic-rock", "ring-witness", "ore-in-rock" })
        {
            output.Add("volcanic " + name + " " + counts[name]);
            if (counts[name] == 0) failures.Add("volcanic " + name + " is 0");
        }
    }

    /// <summary>(level B 9) The recorded columns' neighbours, loaded and fully generated before the probes (they are not
    /// recorded: their handlers are not wrapped for the record, Before skips columns outside <see cref="columns"/>).</summary>
    void Settle(Action done)
    {
        var neighbours = columns.SelectMany(c => Enumerable.Range(-1, 3).SelectMany(dx => Enumerable.Range(-1, 3).Select(dz => (c.Item1 + dx, c.Item2 + dz))))
            .Where(n => !columns.Contains(n)).Distinct().OrderBy(n => n.Item1).ThenBy(n => n.Item2).ToList();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        int pending = neighbours.Count;
        if (pending == 0) { Finish(done); return; }
        foreach (var (nx, nz) in neighbours)
            api.WorldManager.LoadChunkColumnPriority(nx, nz, new ChunkLoadOptions
            {
                KeepLoaded = true,   // (level B 9) kept: a column unloaded while its neighbours settle would be generated again
                OnLoaded = () =>
                {
                    if (Interlocked.Decrement(ref pending) != 0) return;
                    api.Event.EnqueueMainThreadTask(() =>
                    {
                        api.Logger.Notification("EARTHRULER level B: {0} neighbour columns settled in {1:0.0} s", neighbours.Count, watch.Elapsed.TotalSeconds);
                        settled = $"neighbours settled: {neighbours.Count} columns in {watch.Elapsed.TotalSeconds:0.0} s";
                        OrEnd(() => Finish(done));
                    }, "earthruler-levelb");
                },
            });
        api.Logger.Notification("EARTHRULER level B: {0} neighbour columns requested", neighbours.Count);
    }

    /// <summary>(level B 9) The neighbours' settling, for levelb.txt (the runtime cost; not compared).</summary>
    string settled;
    /// <summary>(version 18, EA-0325) Why a replay's record is not this version's, or null.</summary>
    readonly string recordVersion;
    /// <summary>(level B 20) A replay: the record's ids into this run's (null: compared as ids), the record's table, what
    /// levelb.txt says of them, a 20 record lacking its table or game, the record's game and this run's.</summary>
    System.Func<int, int> idMap;
    Dictionary<int, string> recordCodes;
    string idNote, idProblem, recordGame, thisGame;

    /// <summary>(level B 20) The running game's version (read from the loaded VintagestoryAPI, not this build's constant).</summary>
    static string GameVersionNow()
        => typeof(Vintagestory.API.Config.GameVersion).GetField("ShortGameVersion", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as string
            ?? throw new InvalidOperationException("level B: no GameVersion.ShortGameVersion in the running game");

    /// <summary>(level B 20) A bridge replay: the record was made on another game (design section 5 point 5).</summary>
    bool Bridge => !record && recordGame != null && thisGame != null && recordGame != thisGame;

    /// <summary>(review P3) Why a record without an id table (before 20, made on 1.22.7) cannot be replayed on this game, or null.</summary>
    internal static string OldRecordOnOtherGame(int version, string game)
        => version < 20 && !game.StartsWith("1.22.", StringComparison.Ordinal)
            ? $"a record of level B {version} (1.22.7, no id table) cannot be replayed on game {game}: its raw ids are other blocks there; record it again with this ruler" : null;

    /// <summary>(level B 20) Record: the id table and the game. Replay: the translation by code where the record's table
    /// names an id otherwise, and the record's game.</summary>
    void IdsAndGame()
    {
        thisGame = GameVersionNow();
        var tableNow = IdTable.Lines(api.World.Blocks);
        File.WriteAllLines(Path.Combine(record ? dir : outDir, IdTable.FileName), tableNow);
        File.WriteAllText(Path.Combine(record ? dir : outDir, "game.txt"), thisGame + "\n");
        if (record) return;
        int version = RecordVersionOf(dir);
        string table = Path.Combine(dir, IdTable.FileName), game = Path.Combine(dir, "game.txt");
        recordGame = File.Exists(game) ? File.ReadAllText(game).Trim() : null;
        if (File.Exists(table))
        {
            recordCodes = IdTable.Parse(File.ReadLines(table));
            idMap = IdTable.Map(recordCodes, IdTable.Parse(tableNow), out int moved, out var missing);
            idNote = idMap == null ? $"ids: the record's table ({recordCodes.Count} blocks), compared as ids"
                : $"ids: compared by code ({moved} of the record's {recordCodes.Count} ids are other ids here; {missing.Count} of its codes are not in this game"
                    + (missing.Count > 0 ? ": " + string.Join(", ", missing.Take(8)) : "") + ")";
            Snapshot.CodeOf = id => IdTable.IsUnmapped(id) ? "the record's " + (recordCodes.TryGetValue(-1 - id, out var c) ? c : "?") : api.World.GetBlock(id)?.Code?.ToString() ?? "?";
        }
        else if (version >= 20) idProblem = "the record has no " + IdTable.FileName;
        // (review P3) a record before 20 names no game: it was made on 1.22, and on another game its raw ids mean other blocks
        else if (OldRecordOnOtherGame(version, thisGame) is string old) idProblem = old;
        else idNote = $"ids: a record of level B {version} holds no id table: compared as ids";
        if (recordGame == null && version >= 20) idProblem ??= "the record has no game.txt";
    }

    /// <summary>(version 18, EA-0325) The record's levelb.txt must begin "levelb &lt;Version&gt; record": a record of another
    /// version holds another set of columns and files (version 14 added Cologne), so replaying it would pass without them.
    /// (level B 20) Or a record from <see cref="OldestReplayable"/> on; 19's columns are 20's but for the default world's unsettled
    /// place, and which holds no id table, game or structure family: replayed as 19 did, those said in levelb.txt.</summary>
    public static string RecordVersionProblem(string recordDir)
    {
        string file = Path.Combine(recordDir, "levelb.txt");
        if (!File.Exists(file)) return "the record has no levelb.txt";
        string head = File.ReadLines(file).FirstOrDefault() ?? "";
        return RecordVersionOf(recordDir) > 0 ? null
            : $"the record is '{head}', this ruler replays 'levelb {Version} record' (from 'levelb {OldestReplayable} record' on) only: record it again with this ruler";
    }

    /// <summary>The record's level B version when this ruler replays it, else 0.</summary>
    public static int RecordVersionOf(string recordDir)
    {
        string file = Path.Combine(recordDir, "levelb.txt");
        string head = File.Exists(file) ? File.ReadLines(file).FirstOrDefault() ?? "" : "";
        for (int v = OldestReplayable; v <= Version; v++) if (head == "levelb " + v + " record") return v;
        return 0;
    }

    /// <summary>(version 18, EA-0299) The cells at the ground, each recorded column's surface (the terrain map's height) and the
    /// block above it, whose solid block is not what the recorded column's own handlers last left: "x y z code" in column and
    /// cell order. A neighbour's growth reaches them in one run and not another (its trees follow the second ring's state and
    /// the order in which the columns' vegetation passes ran), so the record keeps them (growth.txt) and a replay puts the
    /// record's back before the probes.</summary>
    List<string> GrowthCells()
    {
        var ba = api.World.BlockAccessor;
        var lines = new List<string>();
        foreach (var (cx, cz) in columns.OrderBy(c => c.Item1).ThenBy(c => c.Item2))
            for (int lz = 0; lz < 32; lz++)
                for (int lx = 0; lx < 32; lx++)
                {
                    int x = cx * 32 + lx, z = cz * 32 + lz;
                    int top = ba.GetTerrainMapheightAt(new BlockPos(x, 0, z, 0));
                    for (int y = top; y <= top + 1; y++)
                    {
                        int own = OwnBlockAt(x, y, z);
                        if (own < 0) continue;
                        var live = ba.GetBlock(new BlockPos(x, y, z, 0), BlockLayersAccess.SolidBlocks);
                        if (live.BlockId != own) lines.Add($"{x} {y} {z} {live.Code}");
                    }
                }
        return lines;
    }

    /// <summary>(version 18, EA-0299) Record: growth.txt. Replay: every such cell put back to the record's block (the record's
    /// growth) or to the column's own (growth only this run has), then read again: it must be the record's list. Every cell is
    /// put back and listed (putback.txt); the problems PutBackProblems finds fail the replay after it.</summary>
    string PutBackGrowth(List<string> lines)
    {
        var now = GrowthCells();
        if (record) { File.WriteAllLines(Path.Combine(dir, "growth.txt"), now); lines.Add($"growth: {now.Count} cells at the ground differ from the columns' own handlers' output (growth.txt)"); return null; }
        string file = Path.Combine(dir, "growth.txt");
        if (!File.Exists(file)) return "the record has no growth.txt";
        var want = File.ReadAllLines(file).ToList();
        var ba = api.World.BlockAccessor;
        var plan = PutBackPlan(now, want, (x, y, z) => api.World.GetBlock(OwnBlockAt(x, y, z))?.Code?.ToString() ?? "?",
            code => IsDecoration(api.World.GetBlock(new AssetLocation(code))));
        File.WriteAllLines(Path.Combine(outDir, "putback.txt"), plan.Select(c => c.Line));
        foreach (var c in plan)
        {
            var block = api.World.GetBlock(new AssetLocation(c.Base));
            if (block == null) return $"the growth put-back's block {c.Base} at {c.X} {c.Y} {c.Z} is not in this game";
            ba.SetBlock(block.BlockId, new BlockPos(c.X, c.Y, c.Z, 0), BlockLayersAccess.SolidBlocks);
        }
        var after = GrowthCells();
        int counted = plan.Count(c => !c.Decoration);
        lines.Add($"growth: {now.Count} cells here, {want.Count} in the record; {plan.Count} put back, {plan.Count - counted} of them vanilla's loose decoration, {counted} counted (putback.txt, at most {MaxPutBackPerWorld})");
        var problems = PutBackProblems(plan, MaxPutBackPerWorld);
        if (problems.Count > 0) return string.Join("; ", problems) + " (putback.txt)";
        return after.SequenceEqual(want) ? null : $"the growth cells are not the record's after putting them back ({after.Count} cells, the record's {want.Count})";
    }

    /// <summary>(P2-1, after the first level B 18 runs) Vanilla's loose decoration, by the game's own measure: a block the
    /// world may replace freely (Replaceable 3000 or more: mushrooms, tallgrass, flowers, ferns, loose sticks and stones,
    /// lichen, snow layers), but no liquid (water and lava are 9000 and more) and no leaves (a neighbour's tree, counted).
    /// Air counts with it, as the cell's other side. Only game: blocks.</summary>
    internal static bool IsDecoration(Block block) => block != null && (block.BlockId == 0 || block.Code?.Domain == "game"
        && block.Replaceable >= DecorationReplaceable && block.Replaceable < LiquidReplaceable && !block.IsLiquid() && block.BlockMaterial != EnumBlockMaterial.Leaves);
    const int DecorationReplaceable = 3000, LiquidReplaceable = 9000;

    /// <summary>(P2-1) At most this many counted cells (not vanilla's loose decoration) put back per world in a replay. The
    /// first level B 18 runs (5 records, 20 replays, 2 leaf plants, 11 December, work\fixwindow\ruler\proof) put back 0 to 26
    /// cells per world, all of them mushrooms, tallgrass, loose sticks and stones, a vine end: 0 counted cells in every
    /// replay; the leaf planted before the put-back is the one counted cell. 2 leaves room for one real neighbour's leaf
    /// beside it. A world needing more fails, and the bound changes only in a signed ruler commit with those counts.</summary>
    internal const int MaxPutBackPerWorld = 2;

    internal sealed record PutBack(int X, int Y, int Z, string Base, string Replay, bool BaseFromRecord, bool Decoration)
    {
        public string Line => $"column {X >> 5}_{Z >> 5} cell {X} {Y} {Z} base {Base} replay {Replay}" + (BaseFromRecord ? " (the record's growth)" : " (the column's own)")
            + (Decoration ? " decoration" : " counted");
    }

    /// <summary>(P2-1) The growth cells a replay puts back: each cell whose block here is not the record's ("x y z code"
    /// lines, as GrowthCells gives them), with the block the record holds there (the record's growth, or the column's own
    /// block where only this run has growth) and the block the replay holds; decoration when both are
    /// <paramref name="decoration"/>.</summary>
    internal static List<PutBack> PutBackPlan(IReadOnlyList<string> now, IReadOnlyList<string> want, System.Func<int, int, int, string> ownCode, System.Func<string, bool> decoration)
    {
        static ((int, int, int) At, string Code) Parse(string l) { var p = l.Split(' '); return ((int.Parse(p[0]), int.Parse(p[1]), int.Parse(p[2])), p[3]); }
        var here = now.Select(Parse).ToDictionary(e => e.At, e => e.Code);
        var wanted = want.Select(Parse).ToDictionary(e => e.At, e => e.Code);
        var plan = new List<PutBack>();
        PutBack Cell((int, int, int) at, string b, string r, bool fromRecord) => new(at.Item1, at.Item2, at.Item3, b, r, fromRecord, decoration(b) && decoration(r));
        foreach (var (at, code) in here.OrderBy(e => e.Key))
            if (!wanted.ContainsKey(at)) plan.Add(Cell(at, ownCode(at.Item1, at.Item2, at.Item3), code, false));
        foreach (var (at, code) in wanted.OrderBy(e => e.Key))
        {
            string replay = here.TryGetValue(at, out string h) ? h : ownCode(at.Item1, at.Item2, at.Item3);
            if (replay != code) plan.Add(Cell(at, code, replay, true));
        }
        return plan;
    }

    /// <summary>(P2-1) A put-back may hide no Earth output: no cell whose replay block, or whose record growth, is an earth:
    /// block, and no more than <paramref name="bound"/> counted cells (vanilla's loose decoration is listed, not counted).</summary>
    internal static List<string> PutBackProblems(IReadOnlyList<PutBack> plan, int bound)
    {
        var problems = plan.Where(c => c.Replay.StartsWith("earth:", StringComparison.Ordinal) || c.BaseFromRecord && c.Base.StartsWith("earth:", StringComparison.Ordinal))
            .Select(c => "an Earth block in a growth put-back: " + c.Line).ToList();
        int counted = plan.Count(c => !c.Decoration);
        if (counted > bound) problems.Add($"{counted} counted growth cells to put back (not vanilla's loose decoration), above the bound of {bound} per world");
        return problems;
    }
    /// <summary>(level B 9, the coordinator's guard) A recorded column's handler called again: the column was generated a
    /// second time (unloaded and made again), which no record or replay may hold.</summary>
    readonly ConcurrentQueue<string> repeated = new();

    void OrEnd(Action work)
    {
        try { work(); }
        catch (Exception e) { Broke(e); }
    }

    void Finish(Action done)
    {
        if (broke != null) return;   // the run has ended; its files are not whole
        // (level B 7, C5) the attributed changes of the recorded columns' generation, taken before the probes run; (18) with
        // RestoreSurface's paved stairs
        var attributedNow = attributed.OrderBy(a => a.Key, StringComparer.Ordinal).Select(a => a.Key + " calls " + a.Value.Calls + " changed " + a.Value.Changed
            + (a.Key.EndsWith(" RoadPass.RestoreSurface", StringComparison.Ordinal) ? " pavedStairs " + (restoredStairs.TryGetValue(a.Key.Substring(0, a.Key.Length - " RoadPass.RestoreSurface".Length), out long st) ? st : 0) : "")).ToList();
        File.WriteAllLines(Path.Combine(record ? dir : outDir, "attributed.txt"), attributedNow);
        // (version 18, EA-0325, EA-0314) the road places' required activity
        bool search = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("EARTH_RULER_LEVELB_SEARCH"));
        var roadProblems = RoadPlaceProblems(world, File.ReadAllLines(Path.Combine(dir, "columns.txt")), attributed, restoredStairs, search, out var roadReport);
        if (world == "default") File.WriteAllLines(Path.Combine(record ? dir : outDir, "roads.txt"), roadReport.Prepend($"game {GameVersionNow()}; restored-stair places from "
            + (record ? "this game's list (LevelB.RestoredStairPlacesFor)" : "the record's columns.txt")));
        // (version 18, EA-0299) the cells at the ground: the record's growth, put back in a replay before anything reads them
        var growthLines = new List<string>();
        if (Environment.GetEnvironmentVariable("EARTH_RULER_PLANT_NEIGHBOUR_LEAF") == "before")
        {
            AdapterProbes.PlantLeaf(api, columns.OrderBy(c => c.Item1).ThenBy(c => c.Item2).ToList());
            growthLines.Add("PLANT a neighbour's leaf before the growth is put back: " + string.Join("; ", AdapterProbes.Details));
        }
        string growthProblem = PutBackGrowth(growthLines);
        // the decisions inside vanilla's handlers, recorded in every chunk this run generated
        string mine = Path.Combine(record ? dir : outDir, "decisions.txt");
        if (Environment.GetEnvironmentVariable("EARTH_RULER_PLANT_FULL_DISK") == "1") throw new IOException("PLANT: There is not enough space on the disk.");
        Decisions.Write(mine);
        // (level B 20) the structure guards' answers, taken with the decisions (before the probes' reload)
        var structureLines = StructureGuards.Lines();
        File.WriteAllLines(Path.Combine(record ? dir : outDir, StructureGuards.FileName), structureLines);
        var structureNow = StructureGuards.Parse(structureLines);
        var structureProblems = StructureGuards.RecordProblems(structureNow, world == "default", out var structureReport);
        // (review P3) the unsettled places among this run's columns: settlement-guard skips there, no allow
        var unsettled = File.ReadAllLines(Path.Combine(dir, "columns.txt")).Select(l => l.Split(' ', 3)).Where(a => a.Length == 3 && UnsettledPlaces.Any(p => p.Name == a[2]))
            .Select(a => (a[2], int.Parse(a[0]), int.Parse(a[1]))).ToList();
        var placeProblems = StructureGuards.PlaceProblems(structureNow, unsettled);
        structureProblems.AddRange(placeProblems);
        // (version 5, the ground world) the adapter probes, after the columns and their decisions (the last of them, /wgen
        // regen's reload, re-makes the deposit generators), before the data health is checked again; (probes 6, X1) in every
        // world (the default world's: its region maps)
        List<string> probes = null;
        var threadFailures = new List<string>();
        var pathFailures = new List<string>();
        string pathsNote = null;
        if (world is "ground" or "regional" or "default" or "volcanic" or "springs")
        {
            var order = File.ReadAllLines(Path.Combine(dir, "columns.txt")).Select(l => l.Split(' ')).Select(a => (int.Parse(a[0]), int.Parse(a[1]))).ToList();
            probes = AdapterProbes.Run(api, order, world);
            File.WriteAllLines(Path.Combine(record ? dir : outDir, "probes.txt"), probes);
            if (world == "ground")
            {
                var threads = StoreThreads.Run(api, out threadFailures);
                File.WriteAllLines(Path.Combine(record ? dir : outDir, "threads.txt"), threads);
            }
            if (world is "ground" or "volcanic")
                pathsNote = HostPaths.Write(record, dir, outDir, columns, pathFailures);
        }
        // (level B 7) the publication, written beside the record or the replay
        var publication = Publication.Report(world, out var publicationFailures);
        publicationFailures.AddRange(threadFailures);
        publicationFailures.AddRange(pathFailures);
        // (SU-0013 Vo, target.md 16.6) the volcanic world's positive counts, in the record and in the replay: a zero fails
        if (world == "volcanic")
        {
            var volcanicLines = new List<string>();
            var volcanicFailures = new List<string>();
            VolcanicCounts(volcanicLines, volcanicFailures);
            File.WriteAllLines(Path.Combine(record ? dir : outDir, "volcanic.txt"), volcanicLines);
            publicationFailures.AddRange(volcanicFailures);
            // a replay's counts are the record's
            if (!record)
            {
                string was = Path.Combine(dir, "volcanic.txt");
                if (!File.Exists(was)) publicationFailures.Add("volcanic: the record has no volcanic.txt");
                else if (!File.ReadAllLines(was).SequenceEqual(volcanicLines)) publicationFailures.Add("volcanic: the counts differ from the record's (" + string.Join(", ", volcanicLines) + ")");
            }
        }
        if (world == "springs")
        {
            var springLines = new List<string>();
            var springLog = new List<string>();
            SpringsTracking.Report(springLines, springLog, publicationFailures);
            File.WriteAllLines(Path.Combine(record ? dir : outDir, "springs.txt"), springLines);
            File.WriteAllLines(Path.Combine(record ? dir : outDir, "springs-log.txt"), springLog);
            if (!record)
            {
                string was = Path.Combine(dir, "springs.txt");
                if (!File.Exists(was)) publicationFailures.Add("level B springs: the record has no springs.txt");
                else if (!File.ReadAllLines(was).SequenceEqual(springLines)) publicationFailures.Add("level B springs: the calls or counts differ from the record's (" + string.Join(", ", springLines) + ")");
            }
        }
        File.WriteAllLines(Path.Combine(record ? dir : outDir, "publication.txt"), publication);
        var lines = new List<string> { "levelb " + Version + " " + (record ? "record" : "replay"), Program.Identity() };
        if (settled != null) lines.Add(settled);
        lines.AddRange(growthLines);
        lines.AddRange(roadReport);
        string repeatedProblem = repeated.IsEmpty ? null
            : $"{repeated.Count} handler calls of recorded columns ran again (a column generated a second time): " + string.Join(", ", repeated.OrderBy(x => x, StringComparer.Ordinal).Take(12));
        string healthAtEnd = Health(api.ModLoader.GetModSystem<EarthMapSystem>());
        bool healthy = healthAtStart == null && healthAtEnd == null;
        if (healthAtStart != null) lines.Add("FAIL data health before generating: " + healthAtStart);
        if (healthAtEnd != null) lines.Add("FAIL data health after generating: " + healthAtEnd);
        if (healthy) lines.Add(HasProbe ? "data health: no missed GLO-90 read, no data reader's failure (before and after generating)"
            : "data health: no data reader's failure (before and after generating); missed GLO-90 reads NOT counted (this build has no probe interface)");
        // (version 4, ground; version 17, springs) the earth-params this world stored, as the save holds them after generating: their
        // bytes' SHA-256 and their fields; no fallback to the parameters in memory, so a world that stored none fails
        string savedParams = null;
        if (world is "ground" or "springs")
        {
            savedParams = SavedParams();
            if (savedParams == null) lines.Add("FAIL the world stored no " + EarthMapSystem.SaveKey);
            else File.WriteAllText(Path.Combine(record ? dir : outDir, "saved-params.txt"), savedParams);
        }
        bool savedOk = world is not ("ground" or "springs") || savedParams != null;
        if (!record)
        {
            bool sameWorld = SameParams(File.ReadAllText(Path.Combine(dir, "params.txt")), File.ReadAllText(Path.Combine(outDir, "params.txt")), RecordVersionOf(dir));
            lines.Add(sameWorld ? "world: the record's params" : "world: NOT the record's params (another world; see params.txt beside the record's)");
            if ((world is "ground" or "springs") && savedParams != null)
            {
                string recorded = Path.Combine(dir, "saved-params.txt");
                savedOk = File.Exists(recorded) && SameParams(File.ReadAllText(recorded), savedParams, RecordVersionOf(dir));
                lines.Add(!File.Exists(recorded) ? "saved " + EarthMapSystem.SaveKey + ": the record has none (a record before level B 4: record again)"
                    : savedOk ? "saved " + EarthMapSystem.SaveKey + ": the record's (bytes and fields)"
                    : "saved " + EarthMapSystem.SaveKey + ": NOT the record's (see saved-params.txt beside the record's)");
            }
            // (level B 20) the id tables and the games
            if (idNote != null) lines.Add(idNote);
            lines.Add(recordGame == null ? $"game: {thisGame} (the record names none)"
                : Bridge ? $"game: a bridge replay, the record on {recordGame}, this run on {thisGame}" : $"game: the record's ({thisGame})");
            if (idProblem != null) lines.Add("FAIL " + idProblem);
            lines.Add($"chunk handlers: {compared} compared, {equal} equal");
            lines.AddRange(results.OrderBy(s => s, StringComparer.Ordinal));
            // every recorded call made again: a handler gone from a pass's list, or a column that did not generate, fails
            var notReplayed = Directory.GetFiles(dir, "*.snap").Select(f => Path.GetFileNameWithoutExtension(f)).Where(n => !replayed.ContainsKey(n)).OrderBy(s => s, StringComparer.Ordinal).ToList();
            foreach (string n in notReplayed) lines.Add("NOTREPLAYED " + n + " (recorded, never called in this run)");
            // the same Earth chunk handlers in the same passes and order, by their keys (pass and ordinal, what the records are
            // named by); a type or method renamed is said, not a failure (Codex round 3, 9)
            var hA = File.ReadAllLines(Path.Combine(dir, "handlers.txt")); var hB = File.ReadAllLines(Path.Combine(outDir, "handlers.txt"));
            static string KeyPart(string l) => l.Split(' ')[0];
            bool sameHandlers = hA.Select(KeyPart).SequenceEqual(hB.Select(KeyPart));
            lines.Add(sameHandlers ? "handlers: the record's keys" : "handlers: NOT the record's keys (see handlers.txt beside the record's)");
            if (sameHandlers) foreach (var (a, b) in hA.Zip(hB).Where(t => t.First != t.Second)) lines.Add("  handler named otherwise: " + a + " -> " + b);
            lines.AddRange(Decisions.Compare(Path.Combine(dir, "decisions.txt"), mine, out int bad, idMap, recordCodes, Bridge, Decisions.OldLand()));
            lines.AddRange(Decisions.NotMeasuredLines());
            // (level B 20) the structure-guard family: outcomes on the keys both runs met, each measured guard and entry point
            // with its floor; a record of 19 holds none
            int structureBad = 0;
            string recordedStructures = Path.Combine(dir, StructureGuards.FileName);
            if (File.Exists(recordedStructures)) lines.AddRange(StructureGuards.Compare(StructureGuards.Parse(File.ReadLines(recordedStructures)), structureNow, out structureBad, sameGame: !Bridge));
            else if (RecordVersionOf(dir) >= 20) { structureBad = 1; lines.Add("FAIL structures: the record has no " + StructureGuards.FileName); }
            else lines.Add("not measured: the structure-guard family (a record of level B " + RecordVersionOf(dir) + " holds none)");
            foreach (string p in placeProblems) { structureBad++; lines.Add("  FAIL " + p); }
            bool probesOk = true;
            if (world is "ground" or "regional" or "default" or "volcanic" or "springs")
                probesOk = CompareProbes(dir, probes, lines);
            // (level B 7, C5) the attributed changes: the record's lines exactly
            bool attributedOk = true;
            string attributedRecord = Path.Combine(dir, "attributed.txt");
            if (File.Exists(attributedRecord))
            {
                var was = File.ReadAllLines(attributedRecord);
                attributedOk = was.SequenceEqual(attributedNow);
                lines.Add(attributedOk ? "attributed: " + was.Length + " lines, the record's" : "attributed: NOT the record's (attributed.txt beside the record's)");
                foreach (string l in was.Except(attributedNow).Take(10)) lines.Add("  ATTRIBUTED recorded " + l);
                foreach (string l in attributedNow.Except(was).Take(10)) lines.Add("  ATTRIBUTED now " + l);
            }
            else lines.Add("attributed: the record has none (a record before level B 7)");
            // (level B 7, P1) the adapters' publication, checked in this run
            foreach (string f in publicationFailures) lines.Add("FAIL " + f);
            if (pathsNote != null) lines.Add("NOT MEASURED " + pathsNote);
            if (repeatedProblem != null) lines.Add("FAIL " + repeatedProblem);
            if (recordVersion != null) lines.Add("FAIL " + recordVersion);
            if (growthProblem != null) lines.Add("FAIL growth: " + growthProblem);
            foreach (string p in roadProblems) lines.Add("FAIL " + p);
            bool ok = recordVersion == null && idProblem == null && structureBad == 0 && growthProblem == null && roadProblems.Count == 0 && healthy && savedOk && probesOk && attributedOk && publicationFailures.Count == 0 && pathsNote == null && repeatedProblem == null && sameWorld && sameHandlers && compared > 0 && equal == compared && bad == 0 && notReplayed.Count == 0 && !results.Any(r => r.StartsWith("NORECORD"));
            lines.Add(ok ? "RESULT same" : "RESULT DIFFERENT");
        }
        else if (search) lines.Add("NOT RECORDED: a search run (EARTH_RULER_LEVELB_SEARCH; roads.txt lists what each candidate restored)");
        else if (roadProblems.Count > 0) lines.Add("NOT RECORDED: " + string.Join("; ", roadProblems));
        else if (!healthy) lines.Add("NOT RECORDED: the server's data was not healthy");
        else if (!savedOk) lines.Add("NOT RECORDED: the world stored no " + EarthMapSystem.SaveKey);
        else if (probes != null && AdapterProbes.Idle(probes) is { Count: > 0 } idleProbes)
            lines.Add("NOT RECORDED: adapter probe families failed or did nothing: " + string.Join(", ", idleProbes) + " (probes.txt)");
        else if (publicationFailures.Count > 0)
            lines.Add("NOT RECORDED: " + string.Join("; ", publicationFailures));
        else if (structureProblems.Count > 0)
            lines.Add("NOT RECORDED: " + string.Join("; ", structureProblems) + " (structures.txt)");
        else if (repeatedProblem != null)
            lines.Add("NOT RECORDED: " + repeatedProblem);
        else if (world == "regional" && AttributedIdle(attributedNow) is { Count: > 0 } idleAttributed)
            lines.Add("NOT RECORDED: (C5) " + string.Join(", ", idleAttributed) + " changed no recorded column (attributed.txt); the regional places must reach them");
        else if (activity.Where(a => a.Key.Contains(".v", StringComparison.Ordinal) && a.Value.Changed == 0).Select(a => a.Key)
            .Concat(world != "ground" ? Enumerable.Empty<string>()
                : File.ReadAllLines(Path.Combine(dir, "handlers.txt")).Select(l => l.Split(' ')[0]).Where(k => !activity.ContainsKey(k)))
            .OrderBy(k => k, StringComparer.Ordinal).ToList() is { Count: > 0 } idle)
        {
            // (SU-0013 O2, minimum activity) in the ground world every handler must be called in the recorded columns; in both
            // worlds the vanilla handlers Earth's passes and patches run inside must change some column, or the record would
            // hold a pass whose output nothing shows
            File.WriteAllLines(Path.Combine(dir, "activity.txt"), activity.OrderBy(a => a.Key, StringComparer.Ordinal).Select(a => a.Key + " calls " + a.Value.Calls + " changed " + a.Value.Changed));
            lines.Add("NOT RECORDED: these handlers were never called (ground world) or (vanilla's with Earth's postfixes) changed no recorded column: " + string.Join(", ", idle));
        }
        else
        {
            File.WriteAllLines(Path.Combine(dir, "activity.txt"), activity.OrderBy(a => a.Key, StringComparer.Ordinal).Select(a => a.Key + " calls " + a.Value.Calls + " changed " + a.Value.Changed));
            File.WriteAllText(Path.Combine(dir, "world.txt"), world + "\n");
            // the Earth handlers that changed none of the recorded columns (a pass with nothing to do there): said, not measured
            var idleEarth = activity.Where(a => a.Value.Changed == 0).Select(a => a.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
            if (idleEarth.Count > 0) lines.Add("idle in these columns (called, changed nothing; their output is not measured here): " + string.Join(", ", idleEarth));
            // (the record says what a replay of it will not measure, as every levelb.txt does)
            lines.AddRange(Decisions.NotMeasuredLines());
            lines.AddRange(structureReport);
            lines.Add("recorded " + Directory.GetFiles(dir, "*.snap").Length + " handler calls in " + columns.Count + " columns");
        }
        File.WriteAllLines(Path.Combine(record ? dir : outDir, "levelb.txt"), lines);
        api.Logger.Notification("EARTHRULER level B done: {0}", lines[^1]);
        done();
    }

    sealed class SpringsTracking
    {
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        static readonly ConcurrentDictionary<string, int> events = new(StringComparer.Ordinal);
        static LevelB owner;
        static FieldInfo seepTriesField, outsideField, wetlandField, caveField;
        static long handlerCalls, headCalls, seepCalls, seepTries, cavePonds, caveSprings;
        [ThreadStatic] static string placing;
        [ThreadStatic] static long triesBefore;

        struct PondState { public bool Active; public long Outside, Wetland, Cave; }

        static MethodInfo Method(Type type, string name) => type.GetMethods(Any).Single(m => m.Name == name);
        static HarmonyMethod Patch(string name) => new(typeof(SpringsTracking), name);
        static bool Recorded(int cx, int cz) => owner?.columns.Contains((cx, cz)) == true;
        static long Field(FieldInfo field) => (long)field.GetValue(null);

        public static void Install(Harmony h, LevelB me)
        {
            owner = me;
            events.Clear();
            handlerCalls = headCalls = seepCalls = seepTries = cavePonds = caveSprings = 0;
            var springs = AccessTools.TypeByName("EarthMap.EarthSprings") ?? throw new TypeLoadException("EarthMap.EarthSprings");
            seepTriesField = springs.GetField("seepTries", Any) ?? throw new MissingFieldException(springs.FullName, "seepTries");
            h.Patch(Method(springs, "OnVegetation"), prefix: Patch(nameof(Handler)));
            h.Patch(Method(springs, "Heads"), prefix: Patch(nameof(HeadBefore)), postfix: Patch(nameof(HeadAfter)));
            h.Patch(Method(springs, "Seeps"), prefix: Patch(nameof(SeepBefore)), postfix: Patch(nameof(SeepAfter)));
            h.Patch(Method(springs, "Place"), postfix: Patch(nameof(Placed)));
            var ponds = AccessTools.TypeByName("EarthMap.SpringsAndPonds") ?? throw new TypeLoadException("EarthMap.SpringsAndPonds");
            outsideField = ponds.GetField("pondsOutsideWetlands", Any) ?? throw new MissingFieldException(ponds.FullName, "pondsOutsideWetlands");
            wetlandField = ponds.GetField("pondsInWetlands", Any) ?? throw new MissingFieldException(ponds.FullName, "pondsInWetlands");
            caveField = ponds.GetField("pondsInCaves", Any) ?? throw new MissingFieldException(ponds.FullName, "pondsInCaves");
            h.Patch(Method(ponds, "PondGuard"), prefix: Patch(nameof(PondBefore)), postfix: Patch(nameof(PondAfter)));
            h.Patch(Method(ponds, "SpringGuard"), postfix: Patch(nameof(CaveSpring)));
        }

        static void Handler(IChunkColumnGenerateRequest request)
        {
            if (Recorded(request.ChunkX, request.ChunkZ)) Interlocked.Increment(ref handlerCalls);
        }

        static void HeadBefore(int x0, int z0)
        {
            placing = null;
            if (!Recorded(x0 >> 5, z0 >> 5)) return;
            placing = "head";
            Interlocked.Increment(ref headCalls);
        }

        static void HeadAfter() => placing = null;

        static void SeepBefore(object __instance, int cx, int cz)
        {
            placing = null;
            if (!Recorded(cx, cz)) return;
            placing = "seep";
            triesBefore = (long)seepTriesField.GetValue(__instance);
            Interlocked.Increment(ref seepCalls);
        }

        static void SeepAfter(object __instance, int cx, int cz)
        {
            if (Recorded(cx, cz)) Interlocked.Add(ref seepTries, (long)seepTriesField.GetValue(__instance) - triesBefore);
            placing = null;
        }

        static void Placed(bool __result, int x0, int z0, int lx, int lz, int y)
        {
            if (!__result || placing == null) return;
            string key = $"{placing} {x0 >> 5} {z0 >> 5} {x0 + lx} {y} {z0 + lz}";
            events.AddOrUpdate(key, 1, (_, n) => n + 1);
        }

        static void PondBefore(int chunkX, int chunkZ, out PondState __state)
        {
            __state = new PondState { Active = Recorded(chunkX, chunkZ) };
            if (!__state.Active) return;
            __state.Outside = Field(outsideField); __state.Wetland = Field(wetlandField); __state.Cave = Field(caveField);
        }

        static void PondAfter(PondState __state, bool __result, int dx, int pondYPos, int dz, int chunkX, int chunkZ)
        {
            if (!__state.Active) return;
            long outside = Field(outsideField) - __state.Outside, wetland = Field(wetlandField) - __state.Wetland, cave = Field(caveField) - __state.Cave;
            int x = chunkX * 32 + dx, z = chunkZ * 32 + dz;
            if (__result && wetland > 0) events.AddOrUpdate($"pond-accepted {chunkX} {chunkZ} {x} {pondYPos} {z}", 1, (_, n) => n + 1);
            if (!__result && outside > 0) events.AddOrUpdate($"pond-refused {chunkX} {chunkZ} {x} {pondYPos} {z}", 1, (_, n) => n + 1);
            if (__result && cave > 0) Interlocked.Increment(ref cavePonds);
        }

        static void CaveSpring(bool __result, bool lava, int chunkX, int chunkZ)
        {
            if (__result && !lava && Recorded(chunkX, chunkZ)) Interlocked.Increment(ref caveSprings);
        }

        static int Count(string prefix) => events.Where(e => e.Key.StartsWith(prefix, StringComparison.Ordinal)).Sum(e => e.Value);
        static bool PondAt(string kind, Springs.PondWitness w)
            => events.ContainsKey($"{kind} {w.X >> 5} {w.Z >> 5} {w.X} {w.Y} {w.Z}");

        public static void Report(List<string> output, List<string> log, List<string> failures)
        {
            int heads = Count("head "), seeps = Count("seep "), accepted = Count("pond-accepted "), refused = Count("pond-refused ");
            int matchedHeads = Springs.Heads.Count(w => events.ContainsKey($"head {w.X >> 5} {w.Z >> 5} {w.X} {w.Y} {w.Z}"));
            int matchedSeeps = Springs.Seeps.Count(w => events.ContainsKey($"seep {w.X >> 5} {w.Z >> 5} {w.X} {w.Y} {w.Z}"));
            int matchedAccepted = Springs.Ponds.Count(w => w.Accepted && PondAt("pond-accepted", w));
            int matchedRefused = Springs.Ponds.Count(w => !w.Accepted && PondAt("pond-refused", w));
            output.Add("springs handler-calls " + Interlocked.Read(ref handlerCalls));
            output.Add("springs head-calls " + Interlocked.Read(ref headCalls));
            output.Add("springs seep-calls " + Interlocked.Read(ref seepCalls));
            output.Add("springs seep-tries " + Interlocked.Read(ref seepTries));
            output.Add($"springs head-placed {heads} witness-matched {matchedHeads}");
            output.Add($"springs seep-placed {seeps} witness-matched {matchedSeeps}");
            // GenPonds is not replayed: neighbouring fills can change its later tries and their totals.
            // Compare only the occurrence of each complete pin, without its schedule-dependent multiplicity.
            foreach (var w in Springs.Ponds)
            {
                string kind = w.Accepted ? "accepted" : "refused";
                if (PondAt("pond-" + kind, w)) output.Add($"springs pinned pond {w.Name} at {w.X} {w.Y} {w.Z} {kind}");
                else failures.Add($"level B springs: pinned pond {w.Name} at {w.X} {w.Y} {w.Z} not {kind}");
            }
            log.Add($"springs pond-accepted {accepted} witness-matched {matchedAccepted}");
            log.Add($"springs pond-refused {refused} witness-matched {matchedRefused}");
            log.Add("springs pond-cave " + Interlocked.Read(ref cavePonds));
            log.Add("springs cave-spring " + Interlocked.Read(ref caveSprings));
            // Head/seep Place reads blocks and fluids only in the request column, which level B restores exactly.
            foreach (var e in events.OrderBy(e => e.Key, StringComparer.Ordinal))
            {
                var target = e.Key.StartsWith("pond-", StringComparison.Ordinal) ? log : output;
                target.Add("springs event " + e.Key + " " + e.Value);
            }
            if (matchedHeads == 0) failures.Add("level B springs: no spring head placed");
            if (matchedSeeps == 0) failures.Add("level B springs: no seep placed");
            if (matchedAccepted == 0) failures.Add("level B springs: no wetland pond accepted");
            if (matchedRefused == 0) failures.Add("level B springs: no pond refused");
            if (Interlocked.Read(ref cavePonds) + Interlocked.Read(ref caveSprings) == 0) failures.Add("level B springs: no cave pond or spring passed to vanilla");
            if (Interlocked.Read(ref handlerCalls) == 0) failures.Add("level B springs: vegetation handler never called in a recorded column");
            if (Interlocked.Read(ref seepTries) == 0) failures.Add("level B springs: no seep attempt in a recorded column");
        }
    }
}

/// <summary>A chunk column's state as Earth's handlers read and write it, as bytes (the same state gives the same bytes).</summary>
static class Snapshot
{
    static readonly PropertyInfo ChunkModData = AccessTools.Property(AccessTools.TypeByName("Vintagestory.Server.ServerChunk"), "ModData");
    static readonly FieldInfo ChunkServerModData = AccessTools.Field(AccessTools.TypeByName("Vintagestory.Server.ServerChunk"), "ServerSideModdata");
    static readonly FieldInfo MapChunkModData = AccessTools.Field(AccessTools.TypeByName("Vintagestory.Server.ServerMapChunk"), "Moddata");
    const int Size = 32 * 32 * 32;
    public const int CellCount = Size;
    /// <summary>(level B 20) A by-code replay's block codes for <see cref="Explain"/> (this run's ids; an unmapped one names
    /// the record's code); null otherwise.</summary>
    public static System.Func<int, string> CodeOf;

    public static byte[] Take(IChunkColumnGenerateRequest r)
    {
        using var m = new MemoryStream();
        using var w = new BinaryWriter(m);
        w.Write(r.Chunks.Length);
        foreach (var c in r.Chunks)
        {
            var data = c.Data;
            for (int i = 0; i < Size; i++) w.Write(data.GetBlockIdUnsafe(i));
            for (int i = 0; i < Size; i++) w.Write(data.GetFluid(i));
            Dict(w, ChunkModData?.GetValue(c) as Dictionary<string, byte[]>);
            Dict(w, ChunkServerModData?.GetValue(c) as Dictionary<string, byte[]>);
        }
        var mc = r.Chunks[0].MapChunk;
        Ushorts(w, mc.WorldGenTerrainHeightMap);
        Ushorts(w, mc.RainHeightMap);
        var top = mc.TopRockIdMap;
        w.Write(top?.Length ?? -1);
        if (top != null) foreach (int v in top) w.Write(v);
        Dict(w, MapChunkModData?.GetValue(mc) as Dictionary<string, byte[]>);
        var nb = r.NeighbourTerrainHeight;
        w.Write(nb?.Length ?? -1);
        if (nb != null) foreach (var h in nb) Ushorts(w, h);
        // (version 2) the map chunk's YMax (Earth's terrain pass writes it, its river pass reads it)
        w.Write(mc.YMax);
        w.Flush();
        return m.ToArray();
    }

    /// <summary>The column's block entities by position and type, ordered (their contents are not measured, README).</summary>
    public static List<string> BlockEntities(IChunkColumnGenerateRequest r)
    {
        var list = new List<string>();
        foreach (var c in r.Chunks) list.AddRange(BlockEntitiesOf(c));
        list.Sort(StringComparer.Ordinal);
        return list;
    }

    /// <summary>(port P0, design 3.1 and 5 point 3) One chunk's block entities, read without the chunk's getter: on 1.23
    /// IWorldChunk.BlockEntities is a Dictionary&lt;int, BlockEntity&gt; whose getter creates the dictionary on first read
    /// without the chunk's lock (pre.3 WorldChunk.cs:69-79), so a generation thread reading it could put an empty dictionary
    /// over one AddBlockEntity had just made. The chunk's own field is read by reflection under its packUnpackLock
    /// (blockEntities on 1.23, the public field BlockEntities on 1.22.7); a null field is empty and is never created. Each
    /// position comes from BlockEntity.Pos (the key on 1.22.7, an index on 1.23), so both games write the same strings.</summary>
    internal static IEnumerable<string> BlockEntitiesOf(object chunk)
    {
        var (map, gate) = BlockEntityFields(chunk.GetType());
        var held = new List<(object Key, BlockEntity Value)>();
        lock (gate.GetValue(chunk) ?? throw new InvalidOperationException("level B: " + chunk.GetType().FullName + ".packUnpackLock is null"))
        {
            if (map.GetValue(chunk) is System.Collections.IDictionary d)
                foreach (System.Collections.DictionaryEntry e in d) held.Add((e.Key, e.Value as BlockEntity));
        }
        foreach (var (key, be) in held)
        {
            var p = be?.Pos ?? key as BlockPos;
            yield return (p != null ? p.X + "," + p.Y + "," + p.Z : "key " + key) + " " + (be?.GetType().FullName ?? "null");
        }
    }

    static readonly ConcurrentDictionary<Type, (FieldInfo Map, FieldInfo Lock)> blockEntityFields = new();

    /// <summary>The chunk type's block-entity dictionary field (exactly one of blockEntities, BlockEntities, a dictionary)
    /// and its lock (packUnpackLock), on the type or a base type; missing either fails level B (never an empty read).</summary>
    internal static (FieldInfo Map, FieldInfo Lock) BlockEntityFields(Type type) => blockEntityFields.GetOrAdd(type, t =>
    {
        static FieldInfo Find(Type t, string name)
        {
            for (var at = t; at != null; at = at.BaseType)
                if (at.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly) is FieldInfo f) return f;
            return null;
        }
        var maps = new[] { Find(t, "blockEntities"), Find(t, "BlockEntities") }.Where(f => f != null).ToList();
        if (maps.Count != 1 || !typeof(System.Collections.IDictionary).IsAssignableFrom(maps[0].FieldType))
            throw new InvalidOperationException($"level B: {t.FullName} has {maps.Count} block-entity dictionary fields (blockEntities or BlockEntities), not one");
        var gate = Find(t, "packUnpackLock") ?? throw new InvalidOperationException($"level B: {t.FullName} has no packUnpackLock");
        return (maps[0], gate);
    });

    /// <summary>(level B 20, port P0) Road bridges keep the block ids they laid in this map-chunk mod data between two of
    /// RoadPass's handlers (RoadPass.RecordBridges: per column a ushort index, a ushort bottom, a ushort count, then that
    /// many int ids), so a by-code replay translates them too.</summary>
    internal const string BridgeBlocksKey = "earth-road-bridge-blocks";

    /// <summary>(level B 20, port P0) A state (Take's layout, with or without the block-entity change after it) with every
    /// block id put through <paramref name="map"/>: each chunk's blocks and fluids, the top rock map and the bridges' mod
    /// data; everything else byte for byte.</summary>
    public static byte[] TranslateIds(byte[] snap, System.Func<int, int> map)
    {
        var rd = new BinaryReader(new MemoryStream(snap));
        using var m = new MemoryStream();
        using var w = new BinaryWriter(m);
        int n = rd.ReadInt32(); w.Write(n);
        for (int c = 0; c < n; c++)
        {
            for (int i = 0; i < 2 * Size; i++) w.Write(map(rd.ReadInt32()));
            CopyDict(rd, w, null);
            CopyDict(rd, w, null);
        }
        CopyUshorts(rd, w); CopyUshorts(rd, w);
        int tl = rd.ReadInt32(); w.Write(tl);
        for (int i = 0; i < tl; i++) w.Write(map(rd.ReadInt32()));
        CopyDict(rd, w, (key, bytes) => key == BridgeBlocksKey && bytes != null ? TranslateBridgeBlocks(bytes, map) : bytes);
        int nl = rd.ReadInt32(); w.Write(nl);
        for (int k = 0; k < nl; k++) CopyUshorts(rd, w);
        w.Write(rd.ReadUInt16());
        w.Write(rd.ReadBytes(snap.Length - (int)rd.BaseStream.Position));
        w.Flush();
        return m.ToArray();
    }

    static void CopyUshorts(BinaryReader rd, BinaryWriter w)
    {
        int len = rd.ReadInt32(); w.Write(len);
        for (int i = 0; i < len; i++) w.Write(rd.ReadUInt16());
    }

    static void CopyDict(BinaryReader rd, BinaryWriter w, System.Func<string, byte[], byte[]> value)
    {
        int count = rd.ReadInt32(); w.Write(count);
        for (int i = 0; i < count; i++)
        {
            string k = rd.ReadString(); int len = rd.ReadInt32();
            byte[] v = len >= 0 ? rd.ReadBytes(len) : null;
            if (value != null) v = value(k, v);
            w.Write(k); w.Write(v?.Length ?? -1); if (v != null) w.Write(v);
        }
    }

    static byte[] TranslateBridgeBlocks(byte[] bytes, System.Func<int, int> map)
    {
        var rd = new BinaryReader(new MemoryStream(bytes));
        using var m = new MemoryStream();
        using var w = new BinaryWriter(m);
        while (rd.BaseStream.Position < bytes.Length)
        {
            if (bytes.Length - rd.BaseStream.Position < 6) return bytes;
            ushort i = rd.ReadUInt16(), lo = rd.ReadUInt16(), count = rd.ReadUInt16();
            if (bytes.Length - rd.BaseStream.Position < 4L * count) return bytes;
            w.Write(i); w.Write(lo); w.Write(count);
            for (int k = 0; k < count; k++) w.Write(map(rd.ReadInt32()));
        }
        w.Flush();
        return m.ToArray();
    }

    /// <summary>A state with the block entities a handler added (+) and removed (-) after it (version 2).</summary>
    public static byte[] WithBlockEntityChange(byte[] state, List<string> before, List<string> after)
    {
        var change = after.Except(before).Select(s => "+" + s).Concat(before.Except(after).Select(s => "-" + s)).OrderBy(s => s, StringComparer.Ordinal).ToList();
        using var m = new MemoryStream();
        using var w = new BinaryWriter(m);
        w.Write(state);
        w.Write(change.Count);
        foreach (string s in change) w.Write(s);
        w.Flush();
        return m.ToArray();
    }

    static void Ushorts(BinaryWriter w, ushort[] a)
    {
        w.Write(a?.Length ?? -1);
        if (a != null) foreach (ushort v in a) w.Write(v);
    }

    static void Dict(BinaryWriter w, Dictionary<string, byte[]> d)
    {
        if (d == null) { w.Write(-1); return; }
        w.Write(d.Count);
        foreach (var kv in d.OrderBy(k => k.Key, StringComparer.Ordinal)) { w.Write(kv.Key); w.Write(kv.Value?.Length ?? -1); if (kv.Value != null) w.Write(kv.Value); }
    }

    /// <summary>Puts a recorded state back into the request's chunks and map chunk.</summary>
    public static void Restore(IChunkColumnGenerateRequest r, byte[] snap)
    {
        using var rd = new BinaryReader(new MemoryStream(snap));
        int n = rd.ReadInt32();
        if (n != r.Chunks.Length) throw new InvalidDataException("the record has " + n + " chunks, the column " + r.Chunks.Length);
        foreach (var c in r.Chunks)
        {
            var data = c.Data;
            for (int i = 0; i < Size; i++) data.SetBlockUnsafe(i, rd.ReadInt32());
            for (int i = 0; i < Size; i++) data.SetFluid(i, rd.ReadInt32());
            ReadDict(rd, ChunkModData?.GetValue(c) as Dictionary<string, byte[]>);
            ReadDict(rd, ChunkServerModData?.GetValue(c) as Dictionary<string, byte[]>);
        }
        var mc = r.Chunks[0].MapChunk;
        ReadUshorts(rd, mc.WorldGenTerrainHeightMap);
        ReadUshorts(rd, mc.RainHeightMap);
        int tl = rd.ReadInt32();
        for (int i = 0; i < tl; i++) mc.TopRockIdMap[i] = rd.ReadInt32();
        ReadDict(rd, MapChunkModData?.GetValue(mc) as Dictionary<string, byte[]>);
        int nl = rd.ReadInt32();
        for (int k = 0; k < nl; k++) ReadUshorts(rd, r.NeighbourTerrainHeight[k]);
        mc.YMax = rd.ReadUInt16();
    }

    static void ReadUshorts(BinaryReader rd, ushort[] into)
    {
        int len = rd.ReadInt32();
        for (int i = 0; i < len; i++) { ushort v = rd.ReadUInt16(); if (into != null && i < into.Length) into[i] = v; }
    }

    static void ReadDict(BinaryReader rd, Dictionary<string, byte[]> into)
    {
        int count = rd.ReadInt32();
        into?.Clear();
        for (int i = 0; i < count; i++)
        {
            string k = rd.ReadString(); int len = rd.ReadInt32();
            byte[] v = len >= 0 ? rd.ReadBytes(len) : null;
            if (into != null) into[k] = v;
        }
    }

    /// <summary>Where two states first differ, in words (chunk, block or fluid, position, the values), and how many values differ.</summary>
    public static string Explain(byte[] want, byte[] got)
    {
        var a = new BinaryReader(new MemoryStream(want)); var b = new BinaryReader(new MemoryStream(got));
        int n = a.ReadInt32(); b.ReadInt32();
        long diff = 0; string first = null;
        for (int c = 0; c < n; c++)
            foreach (string layer in new[] { "block", "fluid" })
                for (int i = 0; i < Size; i++)
                {
                    int x = a.ReadInt32(), y = b.ReadInt32();
                    if (x == y) continue;
                    diff++;
                    first ??= $"chunk {c} {layer} at x {i & 31} y {(i >> 10) + 32 * c} z {(i >> 5) & 31}: {x} recorded, {y} now"
                        + (CodeOf != null ? $" ({CodeOf(x)}, {CodeOf(y)})" : "");
                }
        if (first != null) return diff + " block or fluid values differ, first " + first;
        // the rest, section by section (Take's order), from the start again
        var sa = Sections(want); var sb = Sections(got);
        for (int k = 0; k < Math.Max(sa.Count, sb.Count); k++)
        {
            if (k >= sa.Count || k >= sb.Count) return "the blocks and fluids are the same; one state has more sections (" + (k < sa.Count ? sa[k].Name : sb[k].Name) + ")";
            if (!sa[k].Bytes.AsSpan().SequenceEqual(sb[k].Bytes)) return "the blocks and fluids are the same; " + sa[k].Name + " differs" + (sa[k].Text != null ? " (recorded " + sa[k].Text + ", now " + sb[k].Text + ")" : "");
        }
        return "the blocks and fluids are the same; nothing else found to differ";
    }

    /// <summary>A state's sections after the blocks and fluids, by name, with their bytes (and a short text where it helps).</summary>
    static List<(string Name, byte[] Bytes, string Text)> Sections(byte[] snap)
    {
        var list = new List<(string, byte[], string)>();
        var ms = new MemoryStream(snap);
        var rd = new BinaryReader(ms);
        int n = rd.ReadInt32();
        void Cut(string name, Action read, Func<string> text = null)
        {
            long start = ms.Position;
            read();
            list.Add((name, snap.AsSpan((int)start, (int)(ms.Position - start)).ToArray(), text?.Invoke()));
        }
        void SkipDict() { int c = rd.ReadInt32(); for (int i = 0; i < c; i++) { rd.ReadString(); int l = rd.ReadInt32(); if (l > 0) rd.ReadBytes(l); } }
        void SkipUshorts() { int l = rd.ReadInt32(); for (int i = 0; i < l; i++) rd.ReadUInt16(); }
        for (int c = 0; c < n; c++)
        {
            ms.Position += 8L * Size;
            Cut("chunk " + c + " mod data", SkipDict);
            Cut("chunk " + c + " server-side mod data", SkipDict);
        }
        Cut("the terrain height map", SkipUshorts);
        Cut("the rain height map", SkipUshorts);
        Cut("the top rock map", () => { int l = rd.ReadInt32(); for (int i = 0; i < l; i++) rd.ReadInt32(); });
        Cut("the map chunk's mod data", SkipDict);
        Cut("the neighbours' heights", () => { int l = rd.ReadInt32(); for (int i = 0; i < l; i++) SkipUshorts(); });
        ushort ymax = 0;
        Cut("YMax", () => ymax = rd.ReadUInt16(), () => ymax.ToString());
        if (ms.Position < snap.Length)
        {
            var change = new List<string>();
            Cut("the block entities the handler added or removed", () => { int l = rd.ReadInt32(); for (int i = 0; i < l; i++) change.Add(rd.ReadString()); }, () => change.Count + ": " + string.Join(" ", change.Take(4)));
        }
        return list;
    }
}

/// <summary>
/// (level B 20, port P0, design section 5 point 2) The server's block id table. A record writes it (blocks.txt, "id code"
/// per block); a replay whose table names any of the record's ids otherwise translates the record's states into its own ids
/// by code before it puts them back or compares them, so a replay on another game (1.23 renumbers blocks) compares blocks,
/// not numbers. A replay of a record without the table (level B 19) and one whose table is the record's compare raw ids, as
/// before.
/// </summary>
static class IdTable
{
    public const string FileName = "blocks.txt";

    public static List<string> Lines(IList<Block> blocks)
        => blocks.Where(b => b?.Code != null).OrderBy(b => b.BlockId).Select(b => b.BlockId + " " + b.Code).ToList();

    public static Dictionary<int, string> Parse(IEnumerable<string> lines)
    {
        var d = new Dictionary<int, string>();
        foreach (string l in lines)
        {
            int at = l.IndexOf(' ');
            if (at <= 0 || !int.TryParse(l[..at], out int id) || !d.TryAdd(id, l[(at + 1)..]))
                throw new InvalidDataException("level B blocks.txt: unreadable or repeated line '" + l + "'");
        }
        return d;
    }

    /// <summary>The record's ids into this run's, or null when every id of the record's table names the same code here
    /// (then nothing is translated). A record id whose code this game lacks, or that the record's table does not name,
    /// becomes <see cref="Unmapped"/> of it: negative, never a block id, so it never equals one.</summary>
    public static System.Func<int, int> Map(IReadOnlyDictionary<int, string> record, IReadOnlyDictionary<int, string> now, out int moved, out List<string> missing)
    {
        moved = 0; missing = new List<string>();
        var byCode = now.GroupBy(e => e.Value, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Min(e => e.Key), StringComparer.Ordinal);
        int top = record.Count == 0 ? 0 : record.Keys.Max() + 1;
        var map = new int[top];
        for (int id = 0; id < top; id++) map[id] = Unmapped(id);
        foreach (var (id, code) in record)
        {
            if (!byCode.TryGetValue(code, out int here)) { missing.Add(code); continue; }
            map[id] = here;
            if (here != id) moved++;
        }
        missing.Sort(StringComparer.Ordinal);
        if (moved == 0 && missing.Count == 0) return null;
        return id => id >= 0 && id < map.Length ? map[id] : Unmapped(id);
    }

    public static int Unmapped(int recordId) => -1 - Math.Max(recordId, 0);
    public static bool IsUnmapped(int id) => id < 0;

    /// <summary>A decision outcome of block ids ("12,13,14", the block layers') through <paramref name="map"/>; an unmapped
    /// id is written as the record's code, so it never equals this run's outcome.</summary>
    public static string Outcome(string outcome, System.Func<int, int> map, IReadOnlyDictionary<int, string> recordCodes)
    {
        if (map == null || string.IsNullOrEmpty(outcome)) return outcome;
        var parts = outcome.Split(',');
        for (int i = 0; i < parts.Length; i++)
            if (int.TryParse(parts[i], out int id))
            {
                int here = map(id);
                parts[i] = IsUnmapped(here) ? "?" + (recordCodes != null && recordCodes.TryGetValue(id, out var c) ? c : id.ToString()) : here.ToString();
            }
        return string.Join(",", parts);
    }
}

/// <summary>
/// The decisions Earth makes inside vanilla's handlers, keyed by everything they read that a key can hold. Our patches go
/// around Earth's: a prefix first of all takes the inputs, a prefix last of all sees whether Earth let vanilla run, a
/// postfix last of all takes the outcome.
/// </summary>
static class Decisions
{
    /// <summary>A decision family. Skip: the outcome is whether Earth let vanilla's method run. EarthOnly: the outcome is
    /// Earth's answer where Earth skipped vanilla, else only "vanilla decides" (vanilla's own answer reads the blocks its own
    /// randomness placed: not Earth's decision).</summary>
    sealed class Family { public string Name; public MethodBase Target; public System.Func<object, object[], string> Key; public System.Func<object, object[], object, string> Outcome; public bool Skip, EarthOnly, NotMeasured; public string Why; }

    /// <summary>(level B 20, EA-0391) The record's block-layer decisions in this run's ids: their outcomes are lists of block
    /// ids (BlockLayersIds), and their inputs hold one (" first ", the block the layers lie on). A block this game lacks is
    /// written as its code, so it meets nothing.</summary>
    internal static void ToThisRunsIds(Dictionary<string, string> decisions, HashSet<string> ambiguous, System.Func<int, int> idMap, IReadOnlyDictionary<int, string> recordCodes)
    {
        const string Family = "layers ", First = " first ";
        string Key(string k)
        {
            int at = k.IndexOf(First, StringComparison.Ordinal);
            if (at < 0) return k;
            at += First.Length;
            int end = k.IndexOf(' ', at);
            return end < 0 ? k : k[..at] + IdTable.Outcome(k[at..end], idMap, recordCodes) + k[end..];
        }
        // (all taken out before any goes back: one input's new key can be another's old one)
        var was = decisions.Where(d => d.Key.StartsWith(Family, StringComparison.Ordinal)).ToList();
        foreach (var d in was) decisions.Remove(d.Key);
        foreach (var d in was) decisions.Add(Key(d.Key), IdTable.Outcome(d.Value, idMap, recordCodes));
        var unsure = ambiguous.Where(k => k.StartsWith(Family, StringComparison.Ordinal)).ToList();
        ambiguous.ExceptWith(unsure);
        ambiguous.UnionWith(unsure.Select(Key));
    }

    /// <summary>(EA-0391) levelb-decisions: two runs' decisions.txt compared as a replay compares them, by block name (each
    /// folder's blocks.txt), without a server.</summary>
    public static int DecisionsCommand(string recordDir, string replayDir)
    {
        static Dictionary<int, string> Table(string dir) => IdTable.Parse(File.ReadLines(Path.Combine(dir, IdTable.FileName)));
        var recordCodes = Table(recordDir);
        var idMap = IdTable.Map(recordCodes, Table(replayDir), out int moved, out var missing);
        var a = Read(File.ReadLines(Path.Combine(recordDir, "decisions.txt")), out var ambA);
        var b = Read(File.ReadLines(Path.Combine(replayDir, "decisions.txt")), out var ambB);
        if (idMap != null) ToThisRunsIds(a, ambA, idMap, recordCodes);
        Console.WriteLine($"ids: {moved} of the record's {recordCodes.Count} blocks have another id, {missing.Count} are missing");
        var lines = CompareRead(a, ambA, b, ambB, new[] { "deposit", "layers", "tallgrass" }, new HashSet<string> { "tree", "spawn" }, Array.Empty<string>(), false, out int bad);
        foreach (string line in lines) Console.WriteLine(line);
        Console.WriteLine(bad == 0 ? "RESULT same" : "RESULT DIFFERENT");
        return bad == 0 ? 0 : 1;
    }

    /// <summary>The families whose vanilla method was not found (a failure in a replay).</summary>
    static readonly List<string> noMethod = new();

    static readonly ConcurrentDictionary<string, string> seen = new();
    static readonly ConcurrentDictionary<string, byte> ambiguous = new();
    [ThreadStatic] static string pendingKey;
    [ThreadStatic] static bool pendingRan;
    static Family[] families;
    static FieldInfo tmpPos, layersIds, layersRnd;
    static object vegetation;
    static Dictionary<object, string> treeGenNames;
    static ICoreServerAPI sapi;

    static string Pos(object p) => p is Vintagestory.API.MathTools.BlockPos b ? b.X + "," + b.Y + "," + b.Z : "-";
    static string Code(object o) => o == null ? "null" : (AccessTools.Field(o.GetType(), "Code")?.GetValue(o) ?? AccessTools.Property(o.GetType(), "Code")?.GetValue(o))?.ToString() ?? o.GetType().Name;
    static string Rnd(object r) => r is Vintagestory.API.MathTools.LCGRandom l ? l.currentSeed + "/" + l.mapGenSeed : "-";
    static string F(float v) => BitConverter.SingleToInt32Bits(v).ToString("X8");
    static string D(double v) => BitConverter.DoubleToInt64Bits(v).ToString("X16");

    public static void Install(ICoreServerAPI api)
    {
        sapi = api;
        var harmony = new Harmony("earthruler.levelb");
        Type T(string n) => AccessTools.TypeByName(n) ?? throw new TypeLoadException(n);
        var trees = T("Vintagestory.ServerMods.WgenTreeSupplier");
        var veg = T("Vintagestory.ServerMods.GenVegetationAndPatches");
        tmpPos = AccessTools.Field(veg, "tmpPos");
        var layers = T("Vintagestory.ServerMods.GenBlockLayers");
        layersIds = AccessTools.Field(layers, "BlockLayersIds");
        layersRnd = AccessTools.Field(layers, "rnd");
        families = new[]
        {
            new Family
            {
                // (not measured as a replay, gate 1 round 3: about 170 of 10,800 inputs are met by one run only, also without the
                // position (vanilla's shared tmpPos, read racily) and inside the 8 recorded columns (1 and 3): the attempts follow
                // vanilla's state of the neighbouring chunks. Outcomes of inputs both runs met are still compared and fail)
                NotMeasured = true, Why = "about 170 of 10,800 inputs per run are met by one run only (vanilla's tree attempts follow the neighbouring chunks' state); the outcomes of inputs both runs met are compared",
                Name = "tree", Target = AccessTools.Method(trees, "GetRandomGenForClimate", new[] { typeof(Vintagestory.API.MathTools.LCGRandom), T("Vintagestory.ServerMods.NoObf.TreeVariant").MakeArrayType(), typeof(int), typeof(int), typeof(int), typeof(bool) }),
                Key = (_, a) => "rnd " + Rnd(a[0]) + " gens " + (a[1] is Array g ? g.Length : -1) + " climate " + a[2] + " forest " + a[3] + " y " + a[4] + " water " + a[5] + " at " + Pos(VegetationPos()),
                Outcome = (_, _, r) => TreeOutcome(r),
            },
            new Family
            {
                Name = "deposit", Target = AccessTools.Method(T("Vintagestory.ServerMods.GenDeposits"), "GenDeposit", new[] { typeof(IServerChunk[]), typeof(int), typeof(int), typeof(Vintagestory.API.MathTools.BlockPos), T("Vintagestory.ServerMods.DepositVariant") }),
                Key = (_, a) => "chunk " + a[1] + "," + a[2] + " at " + Pos(a[3]) + " variant " + Code(a[4]), Skip = true,
            },
            new Family
            {
                Name = "spawn", Target = AccessTools.Method(T("Vintagestory.ServerMods.GenCreatures"), "CanSpawnAtPosition"),
                Key = (_, a) => "type " + Code(a[1]) + " at " + Pos(a[2]),
                // (not measured: vanilla picks the spawn spots at random, so two runs meet no input in common: 0 of 2730 and
                // 3550 in the trial runs. Listed in levelb.txt and the README, never a pass)
                Outcome = (_, _, r) => r?.ToString(), EarthOnly = true, NotMeasured = true, Why = "vanilla picks its inputs at random, so two runs share almost none",
            },
            new Family
            {
                Name = "layers", Target = AccessTools.Method(layers, "LoadBlockLayers"),
                Key = (i, a) => "rand " + D((double)a[0]) + " rain " + F((float)a[1]) + " temp " + F((float)a[2]) + " unscaled " + a[3] + " y " + a[4] + " at " + Pos(a[5]) +
                    " first " + a[6] + " ocean " + a[7] + " biome " + a[8] + " rnd " + Rnd(layersRnd?.GetValue(i)),
                Outcome = (i, _, _) => layersIds?.GetValue(i) is System.Collections.IEnumerable ids ? string.Join(",", ids.Cast<object>()) : "?",
            },
            new Family
            {
                Name = "tallgrass", Target = AccessTools.Method(layers, "PlaceTallGrass"),
                // (the chunks have no position on their interface: the column is the one the thread's last LoadBlockLayers was for)
                Key = (_, a) => "x " + a[0] + " y " + a[1] + " z " + a[2] + " column " + (lastLayerColumn ?? "-") +
                    " rain " + F((float)a[4]) + " tempRel " + F((float)a[5]) + " temp " + F((float)a[6]) + " forest " + F((float)a[7]) + " biome " + a[8], Skip = true,
            },
        };
        foreach (var f in families)
        {
            if (f.Target == null) { api.Logger.Warning("EARTHRULER level B: no vanilla method for the {0} decisions", f.Name); lock (noMethod) noMethod.Add(f.Name); continue; }
            // before every other prefix (Earth's included), after every other prefix and postfix
            bool hasResult = f.Target is MethodInfo mi && mi.ReturnType != typeof(void);
            harmony.Patch(f.Target, prefix: new HarmonyMethod(typeof(Decisions), nameof(First)) { priority = 100000 });
            harmony.Patch(f.Target, prefix: new HarmonyMethod(typeof(Decisions), nameof(Ran)) { priority = -100000 },
                postfix: new HarmonyMethod(typeof(Decisions), hasResult ? nameof(AfterResult) : nameof(After)) { priority = -100000 });
        }
    }

    [ThreadStatic] static string lastLayerColumn;

    static object VegetationPos()
    {
        vegetation ??= sapi.ModLoader.Systems.FirstOrDefault(s => s.GetType().FullName == "Vintagestory.ServerMods.GenVegetationAndPatches");
        return vegetation != null ? tmpPos?.GetValue(vegetation) : null;
    }

    static string TreeOutcome(object r)
    {
        if (r == null) return "none";
        treeGenNames ??= BuildTreeNames();
        var gen = AccessTools.Field(r.GetType(), "treeGen")?.GetValue(r);
        string name = gen != null && treeGenNames.TryGetValue(gen, out var n) ? n : gen?.GetType().Name ?? "null";
        var parts = new List<string> { name };
        foreach (var f in r.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => f.FieldType.IsPrimitive).OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            object v = f.GetValue(r);
            parts.Add(f.Name + "=" + (v is float fl ? F(fl) : v is double db ? D(db) : v?.ToString()));
        }
        return string.Join(" ", parts);
    }

    static Dictionary<object, string> BuildTreeNames()
    {
        var map = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
        if (sapi.World is IServerWorldAccessor w && AccessTools.Property(w.GetType(), "TreeGenerators")?.GetValue(w) is System.Collections.IDictionary d)
            foreach (System.Collections.DictionaryEntry e in d) if (e.Value != null) map[e.Value] = e.Key.ToString();
        return map;
    }

    static Family FamilyOf(MethodBase m) => families.FirstOrDefault(f => f.Target != null && (f.Target == m || f.Target.MethodHandle == m.MethodHandle));

    static void First(object __instance, object[] __args, MethodBase __originalMethod)
    {
        var f = FamilyOf(__originalMethod);
        if (f == null) return;
        try
        {
            pendingKey = f.Name + " " + f.Key(__instance, __args);
            if (f.Name == "layers" && __args[5] is Vintagestory.API.MathTools.BlockPos p) lastLayerColumn = (p.X >> 5) + "," + (p.Z >> 5);
        }
        catch (Exception e) { pendingKey = f.Name + " unkeyed " + e.GetType().Name; }
        pendingRan = true;
    }

    static void Ran(bool __runOriginal) => pendingRan = __runOriginal;

    static void After(object __instance, object[] __args, MethodBase __originalMethod) => Done(__instance, __args, __originalMethod, null);

    static void AfterResult(object __instance, object[] __args, MethodBase __originalMethod, object __result) => Done(__instance, __args, __originalMethod, __result);

    static void Done(object instance, object[] args, MethodBase original, object result)
    {
        var f = FamilyOf(original);
        string key = pendingKey;
        if (f == null || key == null) return;
        string outcome;
        try { outcome = f.Skip ? (pendingRan ? "ran" : "skipped") : f.EarthOnly && pendingRan ? "vanilla decides" : (f.EarthOnly ? "earth " : "") + f.Outcome(instance, args, result); }
        catch (Exception e) { outcome = "unreadable " + e.GetType().Name; }
        if (!seen.TryAdd(key, outcome) && seen[key] != outcome) ambiguous.TryAdd(key, 0);
        pendingKey = null;
    }

    public static void Write(string file)
    {
        var lines = seen.Where(kv => !ambiguous.ContainsKey(kv.Key)).Select(kv => kv.Key + " => " + kv.Value).OrderBy(s => s, StringComparer.Ordinal).ToList();
        lines.AddRange(ambiguous.Keys.OrderBy(s => s, StringComparer.Ordinal).Select(k => "AMBIGUOUS " + k));
        File.WriteAllLines(file, lines);
    }

    /// <summary>Per family: the inputs both runs met, those with another outcome (the first 30 listed), and what each run met
    /// alone.
    /// (level B 20) <paramref name="bridge"/>: a replay on another game than the record's (design section 5 point 5). 1.23
    /// changes which inputs vanilla meets (its deposits seed from SeedWorldgen + 34613), so a measured family is then compared
    /// on the inputs both runs met: the one-sided inputs are counted, and the inputs both met must be at least
    /// <see cref="BridgeFloor"/> of the record's. Every other failure stays.</summary>
    public static IEnumerable<string> Compare(string recordedFile, string mineFile, out int bad, System.Func<int, int> idMap = null, IReadOnlyDictionary<int, string> recordCodes = null, bool bridge = false, HashSet<(int, int)> oldLand = null)
    {
        var a = Read(File.ReadAllLines(recordedFile), out var ambA);
        var b = Read(File.ReadAllLines(mineFile), out var ambB);
        // (level B 20) the families whose outcome is block ids: the record's in this run's ids, by code
        if (idMap != null) ToThisRunsIds(a, ambA, idMap, recordCodes);
        List<string> missing;
        lock (noMethod) missing = noMethod.ToList();
        return CompareRead(a, ambA, b, ambB, families.Where(f => f.Target != null).Select(f => f.Name), families.Where(f => f.NotMeasured).Select(f => f.Name).ToHashSet(), missing, bridge, out bad, oldLand);
    }

    /// <summary>(EA-0469, -WorldFrom) The columns that the record's own build made before this run loaded its save (made.txt of the create step, EARTH_RULER_LEVELB_OLDLAND): the game's start land, which a record
    /// run makes too and this one finds there. Null in every other run.</summary>
    public static HashSet<(int, int)> OldLand()
    {
        string file = Environment.GetEnvironmentVariable("EARTH_RULER_LEVELB_OLDLAND");
        if (string.IsNullOrEmpty(file)) return null;
        return File.ReadAllLines(file).Select(l => l.Split(' ')).Select(a => (int.Parse(a[0], CultureInfo.InvariantCulture), int.Parse(a[1], CultureInfo.InvariantCulture))).ToHashSet();
    }

    static readonly System.Text.RegularExpressions.Regex ColumnIn = new(@"^deposit chunk (?<cx>-?\d+),(?<cz>-?\d+) | column (?<cx>-?\d+),(?<cz>-?\d+) |^layers .* at (?<bx>-?\d+),-?\d+,(?<bz>-?\d+) ",
        System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>The chunk column a measured family's input was met in, or null where its key names none (then it is never excused).</summary>
    internal static (int, int)? ColumnOf(string key)
    {
        var m = ColumnIn.Match(key);
        if (!m.Success) return null;
        int N(string g) => int.Parse(m.Groups[g].ValueSpan, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        return m.Groups["cx"].Success ? (N("cx"), N("cz")) : (N("bx") >> 5, N("bz") >> 5);
    }

    /// <summary>(level B 20) A bridge replay's floor: the shared inputs of a measured family must be more than this share of the
    /// record's inputs and of this run's. Half of a self-replay's overlap, which for these families is whole (a self-replay
    /// fails on any one-sided input); R1 or the P3a control may set it otherwise, in a signed commit. 1.23's GenDeposits seeds
    /// from SeedWorldgen + 34613 where 1.22.7 took Seed + 34613 (GenDeposits.cs:112 in both): equal in the record's world,
    /// whose typed seed 12345 becomes SeedWorldgen on 1.23 (pre.3 SaveGame.cs:233), so the deposit inputs overlap; a world
    /// whose two seeds differ would share almost none, and the floor then fails the replay, never passes it.</summary>
    public const double BridgeFloor = 0.5;

    internal static Dictionary<string, string> Read(IEnumerable<string> lines, out HashSet<string> amb)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        amb = new HashSet<string>(StringComparer.Ordinal);
        foreach (string l in lines)
        {
            if (l.StartsWith("AMBIGUOUS ")) { amb.Add(l[10..]); continue; }
            int i = l.IndexOf(" => ", StringComparison.Ordinal);
            if (i > 0) d[l[..i]] = l[(i + 4)..];
        }
        return d;
    }

    /// <summary>Compare's work on the read files: the families the code knows, those not measured as a replay, those whose
    /// vanilla method was not found.</summary>
    internal static List<string> CompareRead(Dictionary<string, string> a, HashSet<string> ambA, Dictionary<string, string> b, HashSet<string> ambB,
        IEnumerable<string> known, HashSet<string> notMeasured, IEnumerable<string> missingMethods, bool bridge, out int bad, HashSet<(int, int)> oldLand = null)
    {
        var lines = new List<string>();
        bad = 0;
        foreach (string n in missingMethods) { lines.Add("FAIL decisions " + n + ": no vanilla method found (nothing recorded or compared)"); bad++; }
        // every family the code knows is compared, whether or not either run met it
        foreach (var fam in known.Concat(a.Keys.Concat(b.Keys).Select(k => k[..k.IndexOf(' ')])).Distinct().OrderBy(s => s, StringComparer.Ordinal))
        {
            var ka = a.Keys.Where(k => k.StartsWith(fam + " ")).ToHashSet();
            var kb = b.Keys.Where(k => k.StartsWith(fam + " ")).ToHashSet();
            var both = ka.Where(kb.Contains).Where(k => !ambA.Contains(k) && !ambB.Contains(k)).ToList();
            var differ = both.Where(k => a[k] != b[k]).OrderBy(s => s, StringComparer.Ordinal).ToList();
            bad += differ.Count;
            // an input that could not be keyed or an outcome that could not be read is never compared: a failure
            var unreadable = ka.Concat(kb).Where(k => k.StartsWith(fam + " unkeyed ", StringComparison.Ordinal)).Concat(
                ka.Where(k => a[k].StartsWith("unreadable ", StringComparison.Ordinal)).Concat(kb.Where(k => b[k].StartsWith("unreadable ", StringComparison.Ordinal)))).Distinct().ToList();
            if (unreadable.Count > 0) { bad += unreadable.Count; lines.Add($"  FAIL {fam}: {unreadable.Count} decisions unkeyed or unreadable, e.g. {unreadable[0]}"); }
            // a key ambiguous now that was not in the record: its inputs no longer decide its outcome
            var newAmbiguous = ambB.Where(k => k.StartsWith(fam + " ") && !ambA.Contains(k)).ToList();
            if (newAmbiguous.Count > 0) { bad += newAmbiguous.Count; lines.Add($"  FAIL {fam}: {newAmbiguous.Count} keys ambiguous now, not in the record, e.g. {newAmbiguous[0]}"); }
            if (both.Count == 0 && !notMeasured.Contains(fam)) { bad++; lines.Add($"  FAIL {fam}: 0 inputs compared (a family that compares nothing measures nothing)"); }
            // (gate 1 round 3, Codex 1) a measured family is replayed whole: every input the record met is met again and no other,
            // and no key is ambiguous in either run
            if (!notMeasured.Contains(fam) && bridge)
            {
                // (level B 20) a bridge replay: the shared inputs must be more than BridgeFloor of the record's inputs and more
                // than BridgeFloor of this run's (review P2-2: strictly, and the inputs only this run met bounded the same way)
                int needA = (int)Math.Floor(BridgeFloor * ka.Count) + 1, needB = (int)Math.Floor(BridgeFloor * kb.Count) + 1;
                lines.Add($"  bridge {fam}: compared on the inputs both runs met, {both.Count} of the record's {ka.Count} and of this run's {kb.Count} "
                    + $"(overlap {(ka.Count == 0 ? 0 : (double)both.Count / ka.Count):0.000} and {(kb.Count == 0 ? 0 : (double)both.Count / kb.Count):0.000}; at least {needA} and {needB})");
                if (both.Count < needA) { bad++; lines.Add($"  FAIL {fam}: {both.Count} inputs met by both runs, not more than {BridgeFloor:0.##} of the record's {ka.Count}"); }
                if (both.Count < needB) { bad++; lines.Add($"  FAIL {fam}: {kb.Count - both.Count} of this run's {kb.Count} inputs met by this run alone: the shared ones are not more than {BridgeFloor:0.##} of them"); }
            }
            else if (!notMeasured.Contains(fam))
            {
                var onlyA = ka.Where(k => !kb.Contains(k)).OrderBy(s => s, StringComparer.Ordinal).ToList();
                if (oldLand != null && onlyA.Count > 0)
                {
                    // (EA-0469) the record's inputs in columns the old build made are left out, but only where this run met none of the family's: a column it made again, or in part, is compared as ever
                    var here = kb.Select(ColumnOf).ToHashSet();
                    var there = onlyA.Where(k => ColumnOf(k) is { } c && oldLand.Contains(c) && !here.Contains(c)).ToHashSet();
                    lines.Add($"  old land {fam}: {there.Count} inputs of the record in {there.Select(ColumnOf).Distinct().Count()} columns that the record's own build had made before (left out)");
                    onlyA.RemoveAll(there.Contains);
                }
                var onlyB = kb.Where(k => !ka.Contains(k)).OrderBy(s => s, StringComparer.Ordinal).ToList();
                int ambiguousHere = ambA.Concat(ambB).Count(k => k.StartsWith(fam + " "));
                if (onlyA.Count > 0) { bad += onlyA.Count; lines.Add($"  FAIL {fam}: {onlyA.Count} inputs the record met and this run did not, e.g. {onlyA[0]}"); }
                if (onlyB.Count > 0) { bad += onlyB.Count; lines.Add($"  FAIL {fam}: {onlyB.Count} inputs this run met and the record did not, e.g. {onlyB[0]}"); }
                if (ambiguousHere > 0) { bad += ambiguousHere; lines.Add($"  FAIL {fam}: {ambiguousHere} ambiguous keys (an input with two outcomes) in the record or this run"); }
            }
            lines.Add($"decisions {fam}: {both.Count} inputs met by both runs, {differ.Count} with another outcome; {ka.Count - both.Count} met by the record alone, {kb.Count - both.Count} by this run alone; ambiguous keys {ambA.Count(k => k.StartsWith(fam + " "))} recorded, {ambB.Count(k => k.StartsWith(fam + " "))} now");
            foreach (string k in differ.Take(30)) lines.Add($"  DIFFERENT {k}: {a[k]} recorded, {b[k]} now");
        }
        return lines;
    }

    /// <summary>The families recorded but not measured, for levelb.txt (README: what level B measures).</summary>
    public static IEnumerable<string> NotMeasuredLines()
        => families.Where(f => f.NotMeasured).Select(f => "not measured: decisions " + f.Name + " as a replay (" + f.Why + ")")
            .Append("not measured: the block entities' contents (their positions and types are compared)")
            .Append("not measured: the region maps (MapRegionGeneration handlers; only through what the columns' handlers read from them)");
}
