using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace EarthRuler;

/// <summary>
/// (SU-0013 O2, R-B; Codex's design review) Level B's adapter probes: after the ground world's recorded columns are generated,
/// measured calls of the Earth paths no chunk handler runs, on the main thread, as text a replay compares line by line:
/// <list type="bullet">
/// <item>the prospecting pick's reading at three fixed places of every recorded column, as vanilla's pick makes it (its work
/// space's rock column, each ore map of the region, the generator's GetPropickReading: Earth's OreProspecting, and Earth's
/// prefix on vanilla's disc generators through EarthOreLayers.Reading), and the reading of every deposit and child deposit
/// at each place (what /earth propick asks); once as now and once as before ore layers (EarthOreLayers.ReadingAsBefore, what
/// /earth propick old sets);</item>
/// <item>the ore and geology commands' texts at those places: /earth geology (EarthGeology.Describe) and the ore layer census
/// (/earth orelayers: EarthOreLayers.Census over the column itself, radius 15 from its centre, so only its own blocks);</item>
/// <item>(version 2) the layer codes at every boundary of every recorded column's ground layers (one block above, at and below
/// each segment's end and the hand-off depth), through the ore layers' table (EarthOreLayers.CodeAt on a table a fresh
/// EarthOreLayers rebuilds with the live session's own rebuild) and through geology's queries (EarthGeology.LayerCodeAt), as a
/// hash per column chunk: a deposit's code at a boundary block is the only place an off-by-one there shows;</item>
/// <item>(version 2) the host-column store's trace (target.md 15.3): a fresh EarthOreLayers driven through Begin, Keep past its
/// 768 tables, TableAt (TableFor) on kept and missed keys (a counting rebuild), Release with the pool full and not, and Begin after it;
/// each step's table by ordinal (pool reuse), its Kept stamp and Rebuilt mark, and the rebuild count;</item>
/// <item>the forest floor's drop decision at each place (the behaviour's GetDrops above the generated ground: its inputs are
/// the blocks below and the world's topsoil tiers; it rolls nothing), and its grade table over fixed block paths;</item>
/// <item>(version 6, X1) the region maps: the live regions' halite maps in every world and their RockStrata maps in the default
/// world; in the ground and regional worlds geology's map-region handler on stand-in regions with a fixed halite pattern
/// (<see cref="Regions"/>);</item>
/// <item>(version 8, SU-0013 Vo, target.md 16.6) the volcano hand-off family in the default and volcanic worlds: the
/// crater hook, InCrater and CraterCarves at every block column of every recorded column and its eight neighbours;</item>
/// <item>/wgen regen's reload (last: it re-makes the deposit generators): vanilla's own steps (the worldgen assets, their
/// patches, the landforms, GenDeposits.reloadWorldGen, the world generators' init), the postfixes on reloadWorldGen by owner
/// in their order, the deposit list after it (codes, order, attempts, generators), and the pick and /earth geology again,
/// which rebind the ore layers and read the new session.</item>
/// </list>
/// Every Earth member is reached by reflection, by name, on the running types, so a narrowed declared type (an interface for a
/// class) reads the same; a member gone is an error line, which a replay of a record without it fails. Each family must be
/// active in the record (a reading above zero, a text, a drop, Earth's generators after the reload).
/// </summary>
static class AdapterProbes
{
    /// <summary>10: without the ground moisture family (Earth decision 0129; LevelB leaves it out of a record of 9).
    /// 11 (EA-0391): the hashes over block ids are followed by one over the blocks' codes, which a replay in a build with
    /// other ids is compared by (LevelB.ByCode).</summary>
    public const int Version = 11;
    /// <summary>(level B 18) What <see cref="PlantLeaf"/> did, for level B's report.</summary>
    public static readonly List<string> Details = new();
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static Type T(string n) => AccessTools.TypeByName(n) ?? throw new TypeLoadException(n);
    static string D(double v) => BitConverter.DoubleToInt64Bits(v).ToString("X16") + "(" + v.ToString("G6", Inv) + ")";
    static string Sha(string text) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
    static string BlockCode(ICoreServerAPI api, int id) => api.World.GetBlock(id)?.Code?.ToString() ?? "no block " + id;
    static object Sys(ICoreServerAPI api, string fullName)
        => api.ModLoader.Systems.FirstOrDefault(s => s.GetType().FullName == fullName) ?? throw new InvalidOperationException("no mod system " + fullName);

    /// <summary>The probe families' lines, then one line per family with its count of lines and of active results.</summary>
    public static List<string> Run(ICoreServerAPI api, IReadOnlyList<(int X, int Z)> columns, string world = "ground")
    {
        var lines = new List<string> { "probes " + Version };
        var places = new List<(int X, int Z)>();
        foreach (var (cx, cz) in columns)
        {
            places.Add((cx * 32 + 16, cz * 32 + 16));
            places.Add((cx * 32 + 3, cz * 32 + 27));
            places.Add((cx * 32 + 28, cz * 32 + 6));
        }
        var summary = new List<string>();
        void Family(string name, System.Func<List<string>, int> f)
        {
            var mine = new List<string>();
            int active;
            try { active = f(mine); }
            catch (Exception e)
            {
                var inner = e is TargetInvocationException t && t.InnerException != null ? t.InnerException : e;
                mine.Add("ERROR " + inner.GetType().FullName + ": " + inner.Message + " at " + string.Join(" < ", (inner.StackTrace ?? "").Split('\n').Take(3).Select(f => f.Trim())));
                active = 0;
            }
            lines.AddRange(mine.Select(l => name + " " + l));
            summary.Add("family " + name + " lines " + mine.Count + " active " + active + (mine.Any(l => l.StartsWith("ERROR", StringComparison.Ordinal)) ? " ERROR" : ""));
        }
        if (world == "default")
        {
            // (version 6, X1; version 8, Vo) the default world: its region maps and the volcano hand-off
            Family("regions", l => Regions(api, columns, world, l));
            Family("volcano", l => Volcano(api, columns, l));
            lines.AddRange(summary);
            return lines;
        }
        if (world == "volcanic")
        {
            // (version 8, SU-0013 Vo, target.md 16.6) the volcanic world: the volcano hand-off only
            Family("volcano", l => Volcano(api, columns, l));
            lines.AddRange(summary);
            return lines;
        }
        if (world == "springs")
        {
            // K3-R0a: the springs world's own finite checks are in LevelB.SpringsTracking; read the default world's maps here.
            // AdapterProbes.Version stays 9: no existing world's output changes.
            Family("regions", l => Regions(api, columns, "default", l));
            lines.AddRange(summary);
            return lines;
        }
        if (world == "regional")
        {
            // (version 3) the regional-rock world: its topsoil is on (Topsoil 2), so the forest floor decides its drop there;
            // the ground world's is off (its ground columns make the soil) and keeps vanilla's drop everywhere
            Family("forestfloor", l => ForestFloor(api, places, l));
            Family("geology", l => Geology(api, places, l));
            Family("regions", l => Regions(api, columns, world, l));
            lines.AddRange(summary);
            return lines;
        }
        Family("pick", l => Pick(api, places, false, l));
        Family("pick-old", l => Pick(api, places, true, l));
        Family("geology", l => Geology(api, places, l));
        Family("census", l => Census(api, columns, l));
        Family("codes", l => Codes(api, columns, l));
        Family("store", l => Store(api, l));
        Family("deposits", l => Deposits(api, l));
        // (version 6, X1) the region maps (reads only; before the families that change the world's state)
        Family("regions", l => Regions(api, columns, world, l));
        // (version 5; target.md 15.15's X2, Fable's review finding 2) the tree pass's read of the water table
        Family("treesites", l => TreeSites(api, columns, places, l));
        // (it changes the world's state, the deposit generators; last)
        Family("regen", l => Regen(api, l));
        Family("pick-after-regen", l => Pick(api, places, false, l));
        Family("geology-after-regen", l => Geology(api, places, l));
        lines.AddRange(summary);
        return lines;
    }

    static int Volcano(ICoreServerAPI api, IReadOnlyList<(int X, int Z)> columns, List<string> lines)
    {
        object system = Sys(api, "EarthMap.EarthVolcanoes");
        Type volcanoType = system.GetType();
        var inCrater = volcanoType.GetMethod("InCrater", Any, null, new[] { typeof(double), typeof(double) }, null)
            ?? throw new MissingMemberException(volcanoType.FullName, "InCrater");
        var craterCarves = volcanoType.GetMethod("CraterCarves", Any, null, new[] { typeof(int), typeof(int) }, null)
            ?? throw new MissingMemberException(volcanoType.FullName, "CraterCarves");

        object map = Sys(api, "EarthMap.EarthMapSystem");
        object model = map.GetType().GetProperty("Model", Any)?.GetValue(map) ?? throw new InvalidOperationException("no live terrain model");
        object carved = model.GetType().GetField("Carved", Any)?.GetValue(model)
            ?? model.GetType().GetProperty("Carved", Any)?.GetValue(model)
            ?? throw new InvalidOperationException("the terrain model's Carved is null");
        object hookValue = carved.GetType().GetField("Craters", Any)?.GetValue(carved)
            ?? carved.GetType().GetProperty("Craters", Any)?.GetValue(carved);
        if (hookValue is not Delegate hook) throw new InvalidOperationException("the terrain model's Carved.Craters is null or not a delegate");
        if (!ReferenceEquals(hook.Target, system)) throw new InvalidOperationException("the terrain model's Carved.Craters target is not the live volcano mod system");
        var getSurfaceColumn = model.GetType().GetMethod("GetSurfaceColumn", Any, null, new[] { typeof(double), typeof(double) }, null)
            ?? throw new MissingMemberException(model.GetType().FullName, "GetSurfaceColumn");
        var getColumn = model.GetType().GetMethod("GetColumn", Any, null, new[] { typeof(double), typeof(double) }, null)
            ?? throw new MissingMemberException(model.GetType().FullName, "GetColumn");
        int Top(object column) => (int)(column.GetType().GetField("Top", Any)?.GetValue(column)
            ?? column.GetType().GetProperty("Top", Any)?.GetValue(column)
            ?? throw new MissingMemberException(column.GetType().FullName, "Top"));

        var area = new HashSet<(int X, int Z)>();
        foreach (var (cx, cz) in columns)
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                    area.Add((cx + dx, cz + dz));

        int measured = 0, written = 0, active = 0;
        foreach (var (cx, cz) in area.OrderBy(c => c.X).ThenBy(c => c.Z))
        {
            measured++;
            int lowered = 0, inCraterCount = 0, carveCount = 0;
            using var data = new MemoryStream();
            using var writer = new BinaryWriter(data);
            for (int i = 0; i < 32; i++)
                for (int j = 0; j < 32; j++)
                {
                    int x = cx * 32 + i, z = cz * 32 + j;
                    object surfaceColumn = getSurfaceColumn.Invoke(model, new object[] { (double)x, (double)z });
                    object column = getColumn.Invoke(model, new object[] { (double)x, (double)z });
                    int surfaceTop = Top(surfaceColumn), columnTop = Top(column);
                    bool crater = (bool)inCrater.Invoke(system, new object[] { x + 0.5, z + 0.5 });
                    bool carve = (bool)craterCarves.Invoke(system, new object[] { x, z });
                    if (surfaceTop < columnTop) lowered++;
                    if (crater) inCraterCount++;
                    if (carve) carveCount++;
                    writer.Write(surfaceTop);
                    writer.Write(columnTop);
                    writer.Write(crater);
                    writer.Write(carve);
                }
            writer.Flush();
            string sha = Convert.ToHexString(SHA256.HashData(data.ToArray()));
            if (lowered == 0 && inCraterCount == 0 && carveCount == 0) continue;
            lines.Add($"{cx} {cz}: lowered {lowered} incrater {inCraterCount} carves {carveCount} sha {sha}");
            written++;
            if (lowered > 0 && inCraterCount > 0 && carveCount > 0) active++;
        }
        lines.Add($"columns {measured} with-volcano {written}");
        return active;
    }

    /// <summary>The families a record may not hold: an error, or nothing active.</summary>
    public static List<string> Idle(IEnumerable<string> probes)
        => probes.Where(l => l.StartsWith("family ", StringComparison.Ordinal) && (l.EndsWith(" ERROR", StringComparison.Ordinal) || l.Contains(" active 0", StringComparison.Ordinal)))
            .Select(l => l.Split(' ')[1]).ToList();

    // ------------------------------------------------------------------ the pick

    static IEnumerable<(string Path, object Variant)> Variants(object deposits, string prefix = "")
    {
        if (deposits is not Array a) yield break;
        for (int i = 0; i < a.Length; i++)
        {
            object v = a.GetValue(i);
            if (v == null) continue;
            string path = prefix + i + ":" + (v.GetType().GetField("Code", Any)?.GetValue(v) as string);
            yield return (path, v);
            foreach (var c in Variants(v.GetType().GetField("ChildDeposits", Any)?.GetValue(v), path + "/")) yield return c;
        }
    }

    static object GenDeposits(ICoreServerAPI api) => Sys(api, "Vintagestory.ServerMods.GenDeposits");
    static object DepositList(ICoreServerAPI api) { var g = GenDeposits(api); return g.GetType().GetField("Deposits", Any).GetValue(g); }

    /// <summary>One generator's reading at a place, or null when the variant has no generator.</summary>
    static (double Ppt, double Factor)? Reading(object variant, BlockPos pos, int dist, int[] column)
    {
        object gen = variant.GetType().GetField("GeneratorInst", Any)?.GetValue(variant);
        if (gen == null) return null;
        var m = gen.GetType().GetMethod("GetPropickReading", new[] { typeof(BlockPos), typeof(int), typeof(int[]), typeof(double).MakeByRefType(), typeof(double).MakeByRefType() })
            ?? throw new MissingMethodException(gen.GetType().FullName, "GetPropickReading");
        var args = new object[] { pos.Copy(), dist, (int[])column.Clone(), 0.0, 0.0 };
        // (version 3) a generator without a reading (vanilla's child deposits throw NotImplementedException; vanilla's pick
        // never asks them): NaN, written as "no reading"
        try { m.Invoke(gen, args); }
        catch (TargetInvocationException e) when (e.InnerException is NotImplementedException) { return (double.NaN, double.NaN); }
        return ((double)args[3], (double)args[4]);
    }

    static int Pick(ICoreServerAPI api, List<(int X, int Z)> places, bool asBefore, List<string> lines)
    {
        if (!api.ObjectCache.TryGetValue("propickworkspace", out object ppws) || ppws == null) throw new InvalidOperationException("no prospecting pick work space");
        var byCode = (IDictionary)ppws.GetType().GetField("depositsByCode", Any).GetValue(ppws);
        var rockColumn = ppws.GetType().GetMethod("GetRockColumn", new[] { typeof(int), typeof(int) });
        var ba = api.World.BlockAccessor;
        int rs = ba.RegionSize, active = 0;
        var all = Variants(DepositList(api)).ToList();
        FieldInfo before = null;
        if (asBefore)
        {
            before = T("EarthMap.EarthOreLayers").GetField("ReadingAsBefore", Any) ?? throw new MissingFieldException("EarthMap.EarthOreLayers", "ReadingAsBefore");
            before.SetValue(null, true);   // [ThreadStatic]: this (the main) thread's
        }
        try
        {
            foreach (var (x, z) in places)
            {
                var pos = new BlockPos(x, 0, z);
                pos.Y = ba.GetTerrainMapheightAt(pos);
                int[] column = (int[])rockColumn.Invoke(ppws, new object[] { x, z });
                lines.Add($"at {x} {pos.Y} {z} column {column.Length} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(column.SelectMany(BitConverter.GetBytes).ToArray()))} codes {Sha(string.Join("\n", column.Select(id => BlockCode(api, id))))}");
                // vanilla's own reading (ItemProspectingPick.GenProbeResults): each ore map of the region with its deposit
                var region = ba.GetMapRegion(x / rs, z / rs);
                foreach (var kv in region.OreMaps.OrderBy(k => k.Key, StringComparer.Ordinal))
                {
                    if (!byCode.Contains(kv.Key)) continue;
                    var map = kv.Value;
                    int dist = map.GetUnpaddedColorLerped((float)(x % rs) / rs * map.InnerSize, (float)(z % rs) / rs * map.InnerSize);
                    var r = Reading(byCode[kv.Key], pos, dist, column);
                    if (r == null) continue;
                    if (double.IsNaN(r.Value.Ppt)) { lines.Add($"map {kv.Key} {dist} no reading"); continue; }
                    if (r.Value.Factor > 0) active++;
                    lines.Add($"map {kv.Key} {dist} ppt {D(r.Value.Ppt)} factor {D(r.Value.Factor)}");
                }
                // every deposit and child deposit at the place (/earth propick's per-deposit reading), the ore map's value at full
                foreach (var (path, v) in all)
                {
                    var r = Reading(v, pos, 128, column);
                    if (r == null) continue;
                    if (double.IsNaN(r.Value.Ppt)) { lines.Add($"deposit {path} no reading"); continue; }
                    if (r.Value.Factor > 0) active++;
                    lines.Add($"deposit {path} ppt {D(r.Value.Ppt)} factor {D(r.Value.Factor)}");
                }
            }
        }
        finally { before?.SetValue(null, false); }
        return active;
    }

    // ------------------------------------------------------------------ the commands

    static int Geology(ICoreServerAPI api, List<(int X, int Z)> places, List<string> lines)
    {
        object geo = Sys(api, "EarthMap.EarthGeology");
        var describe = geo.GetType().GetMethod("Describe", Any, null, new[] { typeof(double), typeof(double) }, null) ?? throw new MissingMethodException("EarthMap.EarthGeology", "Describe");
        int active = 0;
        foreach (var (x, z) in places)
        {
            string text = describe.Invoke(geo, new object[] { x + .5, z + .5 }) as string;
            if (!string.IsNullOrEmpty(text)) active++;
            lines.Add($"{x} {z}: " + (text ?? "(null)").Replace("\r", "").Replace("\n", " | "));
        }
        return active;
    }

    static int Census(ICoreServerAPI api, IReadOnlyList<(int X, int Z)> columns, List<string> lines)
    {
        object geo = Sys(api, "EarthMap.EarthGeology");
        object layers = geo.GetType().GetProperty("Layers", Any)?.GetValue(geo);
        if (layers == null) { lines.Add("ore layers off"); return 0; }
        var census = layers.GetType().GetMethods(Any).SingleOrDefault(m => m.Name == "Census" && m.GetParameters().Length == 5) ?? throw new MissingMethodException(layers.GetType().FullName, "Census");
        int active = 0;
        var ba = api.World.BlockAccessor;
        // (version 4) the census reads each column from its terrain top down: a deposit block at the first column's top (the
        // first block the layers' rules know), put back after its census, so the top itself is counted
        var blocks = layers.GetType().GetMethod("Blocks", Any, null, Type.EmptyTypes, null)?.Invoke(layers, null) ?? throw new MissingMethodException(layers.GetType().FullName, "Blocks");
        var rulesOf = (Array)(blocks.GetType().GetField("RulesOf", Any)?.GetValue(blocks) ?? throw new MissingFieldException(blocks.GetType().FullName, "RulesOf"));
        int deposit = Enumerable.Range(1, Math.Max(0, rulesOf.Length - 1)).FirstOrDefault(i => rulesOf.GetValue(i) != null);
        if (deposit == 0) throw new InvalidOperationException("the layers' rules know no deposit block");
        bool first = true;
        foreach (var (cx, cz) in columns)
        {
            BlockPos topPos = null; int was = 0;
            if (first)
            {
                var map = ba.GetMapChunk(cx, cz) ?? throw new InvalidOperationException("the first column's map chunk is not loaded");
                topPos = new BlockPos(cx * 32 + 16, map.WorldGenTerrainHeightMap[16 * 32 + 16], cz * 32 + 16);
                was = ba.GetBlockId(topPos);
                ba.SetBlock(deposit, topPos);
                lines.Add($"placed {api.World.GetBlock(deposit)?.Code} at {topPos.X} {topPos.Y} {topPos.Z} over {api.World.GetBlock(was)?.Code}");
            }
            // radius 15 from the column's centre: its own blocks 1..31, never a neighbour another pass may still be generating
            string text;
            try { text = census.Invoke(layers, new object[] { ba, geo, cx * 32 + 16, cz * 32 + 16, 15 }) as string; }
            finally { if (topPos != null) ba.SetBlock(was, topPos); }
            first = false;
            if (!string.IsNullOrEmpty(text)) active++;
            lines.Add($"{cx} {cz}: " + (text ?? "(null)").Replace("\r", "").Replace("\n", " | "));
        }
        return active;
    }

    // ------------------------------------------------------------------ the layer codes at the boundaries

    /// <summary>(SU-0013 O2, KC1) A fresh ore layers object: bind its constructor by the live arguments' types and the
    /// rebuild Func's table type; when present, use the live layers' ore table and verify its owner.</summary>
    internal static object FreshLayers(ICoreServerAPI api, System.Func<Type, Delegate> rebuild, out Type table)
    {
        object geo = Sys(api, "EarthMap.EarthGeology");
        object live = geo.GetType().GetProperty("Layers", Any)?.GetValue(geo) ?? throw new InvalidOperationException("ore layers off");
        var lt = live.GetType();
        object F(string n) => lt.GetField(n, Any)?.GetValue(live) ?? throw new MissingFieldException(lt.FullName, n);
        var available = new List<object> { api, F("Rules"), F("ground"), F("regionalRock") };
        var oreTables = lt.Assembly.GetType("EarthMap.EarthOres+IVanillaTables");
        if (oreTables != null)
        {
            var fields = lt.GetFields(Any).Where(f => !f.IsStatic && f.FieldType == oreTables).ToArray();
            if (fields.Length != 1) throw new InvalidOperationException("the live layers' ore table fields: " + fields.Length + " (one expected)");
            object liveTable = fields[0].GetValue(live);
            object owner = Sys(api, "EarthMap.EarthOres");
            var ownerFields = owner.GetType().GetFields(Any).Where(f => !f.IsStatic && f.FieldType == oreTables).ToArray();
            object ownerTable = ownerFields.Length == 1 ? ownerFields[0].GetValue(owner) : null;
            if (ownerTable == null || !ReferenceEquals(liveTable, ownerTable))
                throw new InvalidOperationException("the live layers' ore table is not its owner's (EarthOres)");
            available.Add(liveTable);
        }
        // (fix window F9, review P2-1) from ore layers 6 the layers take whether the hook after vanilla's deposit pass is bound;
        // the live layers' own value, where the field exists (earlier Earths have none)
        var hook = lt.GetField("afterDepositsHook", Any);
        if (hook != null) available.Add(hook.GetValue(live));
        var constructors = lt.GetConstructors(Any);
        // (1.23 port P1) from then the layers take the world's saved seed as a constructor parameter instead of reading the
        // game's; the live layers' own seed, where a constructor takes it (earlier Earths read it themselves)
        if (constructors.Any(c => c.GetParameters().Any(p => p.Name == "noiseSeed" && p.ParameterType == typeof(long))))
            available.Add((long)(lt.GetField("seed", Any)?.GetValue(live) ?? throw new MissingFieldException(lt.FullName, "seed")));
        var rebuilds = new Dictionary<Type, Delegate>();
        var matches = new List<(ConstructorInfo Ctor, object[] Args, Type Table)>();
        foreach (var ctor in constructors)
        {
            var parameters = ctor.GetParameters();
            var funcs = parameters.Select(p => p.ParameterType).Where(t => t.IsGenericType
                && t.GetGenericTypeDefinition() == typeof(System.Func<,,,,>)
                && t.GetGenericArguments()[0] == typeof(IServerChunk[]) && t.GetGenericArguments()[1] == typeof(int)
                && t.GetGenericArguments()[2] == typeof(int) && t.GetGenericArguments()[4] == typeof(bool)).ToArray();
            if (funcs.Length != 1) continue;
            var tt = funcs[0].GetGenericArguments()[3];
            if (!rebuilds.TryGetValue(tt, out var callback)) rebuilds[tt] = callback = rebuild(tt);
            var args = available.Concat(new object[] { callback }).ToArray();
            var bound = new object[parameters.Length];
            var used = new HashSet<int>();
            bool match = true;
            for (int p = 0; p < parameters.Length; p++)
            {
                var pt = parameters[p].ParameterType;
                var found = Enumerable.Range(0, args.Length).Where(i => args[i] != null && pt.IsAssignableFrom(args[i].GetType())
                    && (i < available.Count || pt == funcs[0])).ToArray();
                if (found.Length != 1 || !used.Add(found[0])) { match = false; break; }
                bound[p] = args[found[0]];
            }
            if (match && used.Count == args.Length) matches.Add((ctor, bound, tt));
        }
        if (matches.Count != 1) throw new InvalidOperationException("ore layers constructor matches: " + matches.Count
            + "; constructors: " + string.Join("; ", constructors.Select(c => c.ToString())));
        table = matches[0].Table;
        return matches[0].Ctor.Invoke(matches[0].Args);
    }

    static int Codes(ICoreServerAPI api, IReadOnlyList<(int X, int Z)> columns, List<string> lines)
    {
        object geo = Sys(api, "EarthMap.EarthGeology");
        object live = geo.GetType().GetProperty("Layers", Any)?.GetValue(geo);
        if (live == null) { lines.Add("ore layers off"); return 0; }
        // the live session's own rebuild (EarthGeology.RebuildLayerTable, the layers' field), on a fresh instance: the live
        // tables are not touched
        object liveRebuild = live.GetType().GetField("rebuild", Any)?.GetValue(live) ?? throw new MissingFieldException(live.GetType().FullName, "rebuild");
        object layers = FreshLayers(api, _ => (Delegate)liveRebuild, out Type tt);
        // the host rock a deposit would replace: the regional rock at that depth (the live layers' callback, as Reading uses
        // it); a deposit replaces rock, never another block, so the probe asks with rock
        var regionalRock = (System.Func<double, double, int, int, int>)(live.GetType().GetField("regionalRock", Any)?.GetValue(live) ?? throw new MissingFieldException(live.GetType().FullName, "regionalRock"));
        var lt = layers.GetType();
        var tableAt = lt.GetMethod("TableAt", Any) ?? lt.GetMethod("TableFor", Any) ?? throw new MissingMethodException(lt.FullName, "TableAt or TableFor");
        var codeAt = lt.GetMethods(Any).Single(m => m.Name == "CodeAt" && m.GetParameters().Length == 5 && m.GetParameters()[0].ParameterType == tt);
        var layerCodeAt = geo.GetType().GetMethod("LayerCodeAt", Any, null, new[] { typeof(double), typeof(double), typeof(int), typeof(int), typeof(int) }, null)
            ?? throw new MissingMethodException("EarthMap.EarthGeology", "LayerCodeAt");
        object G(object o, string n) => tt.GetField(n, Any)?.GetValue(o) ?? throw new MissingFieldException(tt.FullName, n);
        var ba = api.World.BlockAccessor;
        int cy = api.WorldManager.MapSizeY / 32, active = 0;
        int none = (int)T("EarthMap.Core.OreLayers").GetField("None", Any).GetRawConstantValue();
        foreach (var (cx, cz) in columns)
        {
            var chunks = new IServerChunk[cy];
            for (int y = 0; y < cy; y++) chunks[y] = api.WorldManager.GetChunk(cx, y, cz);
            if (chunks.Any(c => c == null)) { lines.Add($"{cx} {cz}: not loaded"); continue; }
            // the server packs chunks it has not touched for a while; the rebuild reads their blocks as generation does, unpacked
            foreach (var c in chunks) c.Unpack();
            object t = tableAt.Invoke(layers, new object[] { chunks, cx, cz });
            if (t == null) { lines.Add($"{cx} {cz}: no table"); continue; }
            int[] top = (int[])G(t, "Top"), depth = (int[])G(t, "Depth"), start = (int[])G(t, "Start"), length = (int[])G(t, "Length"), end = (int[])G(t, "End");
            System.Text.StringBuilder sb = new(), named = new();
            int probes = 0, coded = 0, owned = 0;
            for (int k = 0; k < 1024; k++)
            {
                if (top[k] < 0) continue;
                owned++;
                int lx = k % 32, lz = k / 32, x = cx * 32 + lx, z = cz * 32 + lz;
                var ds = new SortedSet<int>();
                for (int i = start[k]; i < start[k] + length[k]; i++) for (int d = end[i] - 1; d <= end[i] + 1; d++) ds.Add(d);
                if (depth[k] != int.MaxValue) for (int d = depth[k] - 1; d <= depth[k] + 1; d++) ds.Add(d);
                foreach (int d in ds)
                {
                    int y = top[k] - d;
                    if (d < 0 || y < 1) continue;
                    int host = regionalRock(x, z, d, top[k]);
                    if (host <= 0) { foreach (var text in new[] { sb, named }) text.Append(k).Append(' ').Append(d).Append(" no rock\n"); continue; }
                    int a = (int)codeAt.Invoke(layers, new object[] { t, lx, y, lz, host });
                    int b = (int)layerCodeAt.Invoke(geo, new object[] { x + .5, z + .5, d, top[k], host });
                    probes++;
                    if (a != none) coded++;
                    foreach (var (text, block) in new[] { (sb, host.ToString(Inv)), (named, BlockCode(api, host)) })
                        text.Append(k).Append(' ').Append(d).Append(' ').Append(block).Append(' ').Append(a).Append(' ').Append(b).Append('\n');
                }
            }
            active += coded;
            lines.Add($"{cx} {cz}: rebuilt {G(t, "Rebuilt")} owned {owned} probes {probes} coded {coded} sha {Sha(sb.ToString())} codes {Sha(named.ToString())}");
        }
        return active;
    }

    // ------------------------------------------------------------------ the host-column store

    /// <summary>A rebuild that writes nothing and fails on every seventh key (no table); counts its calls.</summary>
    sealed class CountingRebuild
    {
        public int Calls, Succeeded;
        public bool Rebuild<TT>(IServerChunk[] chunks, int chunkX, int chunkZ, TT table)
        {
            Calls++;
            bool ok = ((chunkX * 3 + chunkZ * 5) % 7 + 7) % 7 != 0;
            if (ok) Succeeded++;
            return ok;
        }
    }

    static int Store(ICoreServerAPI api, List<string> lines)
    {
        var counter = new CountingRebuild();
        object layers = FreshLayers(api, tt => Delegate.CreateDelegate(typeof(System.Func<,,,,>).MakeGenericType(typeof(IServerChunk[]), typeof(int), typeof(int), tt, typeof(bool)),
            counter, typeof(CountingRebuild).GetMethod(nameof(CountingRebuild.Rebuild)).MakeGenericMethod(tt)), out Type table);
        var lt = layers.GetType();
        object receiver = layers;
        if (lt.GetMethod("Begin", Any, null, new[] { typeof(int), typeof(int) }, null) == null)
        {
            var store = lt.GetField("store", Any) ?? throw new MissingFieldException(lt.FullName, "store");
            receiver = store.GetValue(layers) ?? throw new InvalidOperationException("Layer store is null.");
        }
        var rt = receiver.GetType();
        var begin = rt.GetMethod("Begin", Any, null, new[] { typeof(int), typeof(int) }, null) ?? throw new MissingMethodException(rt.FullName, "Begin");
        var keep = rt.GetMethod("Keep", Any, null, new[] { table }, null) ?? throw new MissingMethodException(rt.FullName, "Keep");
        var tableAt = lt.GetMethod("TableAt", Any) ?? lt.GetMethod("TableFor", Any) ?? throw new MissingMethodException(lt.FullName, "TableAt or TableFor");
        var release = rt.GetMethod("Release", Any, null, new[] { typeof(int), typeof(int) }, null) ?? throw new MissingMethodException(rt.FullName, "Release");
        var kept = table.GetField("Kept", Any) ?? throw new MissingFieldException(table.FullName, "Kept");
        var rebuilt = table.GetField("Rebuilt", Any) ?? throw new MissingFieldException(table.FullName, "Rebuilt");
        var seen = new List<object>();
        int Ord(object t)
        {
            if (t == null) return -1;
            int i = seen.FindIndex(o => ReferenceEquals(o, t));
            if (i >= 0) return i;
            seen.Add(t);
            return seen.Count - 1;
        }
        string Of(object t) => t == null ? "null" : $"table {Ord(t)} kept {kept.GetValue(t)} rebuilt {rebuilt.GetValue(t)}";
        int hits = 0;
        void Begin(int x, int z, bool keepIt)
        {
            object t = begin.Invoke(receiver, new object[] { x, z });
            if (keepIt) keep.Invoke(receiver, new[] { t });
            lines.Add($"begin {x} {z}{(keepIt ? " keep" : "")}: {Of(t)}");
        }
        void At(int x, int z)
        {
            int before = counter.Calls;
            object t = tableAt.Invoke(layers, new object[] { null, x, z });
            if (t != null && counter.Calls == before) hits++;
            lines.Add($"at {x} {z}: {Of(t)} rebuilds {counter.Calls}");
        }
        void Release(int x, int z) { release.Invoke(receiver, new object[] { x, z }); lines.Add($"release {x} {z}"); }
        // Keep past the 768 waiting tables: the oldest go
        for (int i = 0; i < 800; i++) Begin(i, -i, true);
        // kept and missed keys (an evicted one rebuilds, and a rebuilt table is kept in turn), and keys never begun; (version 4)
        // newest first, so that a rebuild's eviction never reaches a key before it is read: the oldest key still kept shows
        for (int i = 39; i >= 0; i--) At(i, -i);
        for (int i = 760; i < 800; i++) At(i, -i);
        At(5000, 5000); At(5000, 5000); At(7, 0);
        // Release: the pool takes up to 64; a key released twice, a key never kept
        for (int i = 100; i < 180; i++) Release(i, -i);
        Release(100, -100); Release(9000, 9000);
        // Begin after Release: the pooled tables come back, then new ones
        for (int i = 0; i < 70; i++) Begin(2000 + i, 0, i % 2 == 0);
        for (int i = 100; i < 104; i++) At(i, -i);
        lines.Add($"tables {seen.Count} rebuilds {counter.Calls} hits {hits}");
        // (version 4, the coordinator's KC3) the store's own count of the tables it rebuilt (/earth orelayers' Counts()): the
        // rebuilds that succeeded, never the failed attempts
        var countsOf = lt.GetMethod("Counts", Any, null, Type.EmptyTypes, null) ?? throw new MissingMethodException(lt.FullName, "Counts");
        string countsText = (string)countsOf.Invoke(layers, null);
        var rebuiltMatch = System.Text.RegularExpressions.Regex.Match(countsText ?? "", @"Tables rebuilt: (\d+)\.");
        if (!rebuiltMatch.Success) throw new InvalidOperationException("the store's count of rebuilt tables is not in Counts(): " + countsText);
        long counted = long.Parse(rebuiltMatch.Groups[1].Value, Inv);
        if (counted != counter.Succeeded)
            throw new InvalidOperationException($"the store counted {counted} rebuilt tables; {counter.Succeeded} rebuilds succeeded and {counter.Calls - counter.Succeeded} failed");
        lines.Add($"store counted rebuilt {counted} succeeded {counter.Succeeded} failed {counter.Calls - counter.Succeeded}");
        return hits > 0 && counter.Calls > 0 && counter.Succeeded > 0 && counter.Succeeded < counter.Calls ? hits : 0;
    }

    // ------------------------------------------------------------------ the forest floor

    static int ForestFloor(ICoreServerAPI api, List<(int X, int Z)> places, List<string> lines)
    {
        var block = api.World.GetBlock(new AssetLocation("game:forestfloor-0")) ?? throw new InvalidOperationException("no game:forestfloor-0");
        var behavior = block.BlockBehaviors.FirstOrDefault(b => b.GetType().Name == "BlockBehaviorEarthForestFloorSoil") ?? throw new InvalidOperationException("game:forestfloor-0 has no BlockBehaviorEarthForestFloorSoil");
        var ba = api.World.BlockAccessor;
        int active = 0;
        foreach (var (x, z) in places)
        {
            var pos = new BlockPos(x, 0, z);
            pos.Y = ba.GetTerrainMapheightAt(pos) + 1;
            float mul = 1;
            var handling = EnumHandling.PassThrough;
            var drops = behavior.GetDrops(api.World, pos, null, ref mul, ref handling);
            if (drops != null && drops.Length > 0) active++;
            string below = string.Join(",", Enumerable.Range(1, 3).Select(d => ba.GetBlock(pos.DownCopy(d))?.Code?.ToString() ?? "null"));
            lines.Add($"{x} {pos.Y} {z} below {below} drops {(drops == null ? "null" : string.Join(",", drops.Select(s => s?.Collectible?.Code + "x" + s?.StackSize)))} handling {handling} mul {D(mul)}");
        }
        var grade = behavior.GetType().GetMethod("GradeBeneath", Any, null, new[] { typeof(string), typeof(bool), typeof(int) }, null) ?? throw new MissingMethodException(behavior.GetType().FullName, "GradeBeneath");
        string[] paths = { null, "soil-high-normal", "soil-compost-none", "soil-medium-verysparse", "soil-verylow-none", "soil-nonsense-none", "forestfloor-3", "loose-stones-granite-free", "tallgrass-short-free", "flower-catmint-free", "rawclay-red-none", "clay-blue", "peat-none", "bogpeat-none", "rock-granite", "sand-granite", "gravel-granite" };
        foreach (string p in paths)
            foreach (bool airOrWater in new[] { false, true })
                for (int tiers = 0; tiers <= 4; tiers++)
                    lines.Add($"grade {p ?? "null"} {airOrWater} {tiers}: {grade.Invoke(null, new object[] { p, airOrWater, tiers }) ?? "null"}");
        return active;
    }

    // ------------------------------------------------------------------ the deposit list

    static int Deposits(ICoreServerAPI api, List<string> lines)
    {
        int earth = 0;
        foreach (var (path, v) in Variants(DepositList(api)))
        {
            var t = v.GetType();
            object gen = t.GetField("GeneratorInst", Any)?.GetValue(v);
            if (gen?.GetType().FullName?.StartsWith("EarthMap.", StringComparison.Ordinal) == true) earth++;
            lines.Add($"{path} from {t.GetField("fromFile", Any)?.GetValue(v)} tries {D(Convert.ToDouble(t.GetField("TriesPerChunk", Any)?.GetValue(v) ?? double.NaN, Inv))} scale {t.GetField("ScaleWithWorldheight", Any)?.GetValue(v)} generator {gen?.GetType().FullName ?? "none"}");
        }
        return earth;
    }

    /// <summary>(level B 18, EA-0299's plant) EARTH_RULER_PLANT_NEIGHBOUR_LEAF=before: a leaf put above the first soil with air
    /// above it, in the first recorded column that has one, as a replay-only neighbour's tree would, before LevelB puts the
    /// record's growth back: the put-back must remove it and the probes stay the record's.</summary>
    public static void PlantLeaf(ICoreServerAPI api, IReadOnlyList<(int X, int Z)> columns)
    {
        if (columns.Count == 0) return;
        var ba = api.World.BlockAccessor;
        var leaf = api.World.GetBlock(new AssetLocation("game:leaves-placed-oak")) ?? api.World.Blocks.FirstOrDefault(b => b?.Code?.Path.StartsWith("leaves-", StringComparison.Ordinal) == true);
        // the first recorded column that has a soil with air above it (a column may have no surface soil at all)
        foreach (var (cx, cz) in columns)
            for (int lz = 0; lz < 32; lz++)
                for (int lx = 0; lx < 32; lx++)
                {
                    var pos = new BlockPos(cx * 32 + lx, 0, cz * 32 + lz);
                    pos.Y = ba.GetTerrainMapheightAt(pos);
                    if (!IsSoil(ba.GetBlock(pos)) || ba.GetBlock(pos.UpCopy()).BlockId != 0) continue;
                    ba.SetBlock(leaf.BlockId, pos.UpCopy());
                    Details.Add($"planted a neighbour's leaf {leaf.Code} at {pos.X} {pos.Y + 1} {pos.Z}");
                    return;
                }
        Details.Add("planted no neighbour's leaf: no recorded column has a soil with air above it");
    }

    static bool IsSoil(Block block)
    {
        for (var t = block?.GetType(); t != null; t = t.BaseType) if (t.FullName == "Vintagestory.GameContent.BlockSoil") return true;
        return false;
    }

    // ------------------------------------------------------------------ the trees' site grid (X2)

    /// <summary>(version 5; target.md 15.15's X2) What the tree and shrub pick reads of the water table
    /// (EarthTrees.ColumnSiteAt -> EarthWaterTable.SiteGrid, at the trees' grid size): each recorded column's grid, every
    /// cell's fields hashed; and WaterTableAt at the fixed places (table height, depth, open water).</summary>
    static int TreeSites(ICoreServerAPI api, IReadOnlyList<(int X, int Z)> columns, List<(int X, int Z)> places, List<string> lines)
    {
        object wt = Sys(api, "EarthMap.EarthWaterTable");
        var siteGrid = wt.GetType().GetMethod("SiteGrid", Any) ?? throw new MissingMethodException("EarthMap.EarthWaterTable", "SiteGrid");
        var cellType = siteGrid.GetParameters()[3].ParameterType.GetElementType();
        int n = (int)T("EarthMap.EarthTrees").GetField("SiteGrid", Any).GetRawConstantValue();
        var tableAt = wt.GetType().GetMethod("WaterTableAt", Any, null, new[] { typeof(int), typeof(int), typeof(int).MakeByRefType(), typeof(double).MakeByRefType(), typeof(bool).MakeByRefType() }, null)
            ?? throw new MissingMethodException("EarthMap.EarthWaterTable", "WaterTableAt");
        int active = 0;
        foreach (var (cx, cz) in columns)
        {
            var cells = Array.CreateInstance(cellType, n * n);
            bool ok = (bool)siteGrid.Invoke(wt, new object[] { cx, cz, n, cells });
            var sb = new System.Text.StringBuilder();
            int filled = 0;
            for (int i = 0; i < n * n; i++)
            {
                string cell = Fields(cells.GetValue(i));
                sb.Append(cell).Append('\n');
                if (cell != Fields(Activator.CreateInstance(cellType))) filled++;
            }
            if (ok && filled > 0) active++;
            lines.Add($"grid {cx} {cz} n {n} {ok} cells {filled} sha {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(sb.ToString())))}");
        }
        foreach (var (x, z) in places)
        {
            var a = new object[] { x, z, 0, 0.0, false };
            bool ok = (bool)tableAt.Invoke(wt, a);
            lines.Add($"table {x} {z} {ok} y {a[2]} depth {D((double)a[3])} open {a[4]}");
        }
        return active;
    }

    /// <summary>An object's instance fields by name, numbers exactly (D), nested structs and classes of the mod opened.</summary>
    static string Fields(object o, int depth = 0)
    {
        if (o == null) return "null";
        var t = o.GetType();
        if (o is double d) return D(d);
        if (o is float f) return D(f);
        if (t.IsPrimitive || t.IsEnum || o is string || depth > 3) return Convert.ToString(o, Inv);
        return "{" + string.Join(" ", t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).OrderBy(x => x.Name, StringComparer.Ordinal)
            .Select(x => x.Name + "=" + Fields(x.GetValue(o), depth + 1))) + "}";
    }

    // ------------------------------------------------------------------ /wgen regen

    static int Regen(ICoreServerAPI api, List<string> lines)
    {
        // K2 M8: reuse the existing real regen path; no second server or synthetic init sequence.
        var core = Sys(api, "EarthMap.EarthMapSystem");
        var modelProperty = core.GetType().GetProperty("Model", Any);
        object model = modelProperty?.GetValue(core) ?? throw new InvalidOperationException("M8 regen: no model");
        object store = Binders.StoreCall("Of", model) ?? throw new InvalidOperationException("M8 regen: no ColumnStore.Of(model)");
        var gd = GenDeposits(api);
        var reload = gd.GetType().GetMethod("reloadWorldGen", Any, null, Type.EmptyTypes, null) ?? throw new MissingMethodException("GenDeposits", "reloadWorldGen");
        var info = Harmony.GetPatchInfo(reload);
        if (info != null)
            foreach (var p in info.Postfixes.OrderByDescending(p => p.priority).ThenBy(p => p.index))
                lines.Add($"postfix {p.owner} priority {p.priority}");
        // vanilla's own steps (WgenCommands' regen, before it regenerates chunks)
        if (!api.Server.PauseThread("chunkdbthread")) throw new InvalidOperationException("the chunk thread did not pause");
        try
        {
            LevelB.Regenerating = true;
            api.Assets.Reload(AssetCategory.worldgen);
            object patches = Sys(api, "Vintagestory.ServerMods.NoObf.ModJsonPatchLoader");
            patches.GetType().GetMethod("ApplyPatches", new[] { typeof(string) }).Invoke(patches, new object[] { "worldgen/" });
            T("Vintagestory.ServerMods.NoiseLandforms").GetMethod("LoadLandforms", BindingFlags.Public | BindingFlags.Static).Invoke(null, new object[] { api });
            reload.Invoke(gd, null);
            api.Event.TriggerInitWorldGen();
        }
        finally { LevelB.Regenerating = false; api.Server.ResumeThread("chunkdbthread"); }
        if (!ReferenceEquals(model, modelProperty.GetValue(core))) throw new InvalidOperationException("M8 regen: TerrainModel identity changed");
        if (!ReferenceEquals(store, Binders.StoreCall("Of", model))) throw new InvalidOperationException("M8 regen: ColumnStore.Of(model) identity changed");
        lines.Add("M8 TerrainModel and ColumnStore.Of(model) identities persisted");
        lines.Add("reloaded");
        var after = new List<string>();
        int earth = Deposits(api, after);
        lines.AddRange(after.Select(l => "deposit " + l));
        return earth;
    }

    // ------------------------------------------------------------------ (version 6) the region maps: target.md 15.15's X1

    /// <summary>A stand-in map region for geology's map-region handler: only its ore maps (DepositFilter.MaskSaltMap reads
    /// nothing else of the region), so the live regions are not touched.</summary>
    public class RegionCopy : DispatchProxy
    {
        internal Dictionary<string, IntDataMap2D> Ores = new();
        protected override object Invoke(MethodInfo method, object[] args)
        {
            if (method.Name == "get_OreMaps") return Ores;
            throw new InvalidOperationException("the stand-in region was asked " + method.Name + " (the mask reads only OreMaps)");
        }
    }

    static string MapHash(IntDataMap2D m) => m?.Data == null ? "none"
        : $"size {m.Size} pad {m.TopLeftPadding} {m.BottomRightPadding} sha {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(m.Data.SelectMany(BitConverter.GetBytes).ToArray()))}";

    /// <summary>
    /// (X1, before O2-4) What two handlers write into map regions, which no chunk handler's record holds:
    /// <list type="bullet">
    /// <item>every world: each recorded column's live region's halite map (geology's salt mask ran on it when the region was
    /// made) and, in the default world, its RockStrata thickness maps (EarthVanillaStrata.RegionPostfix scaled them);</item>
    /// <item>the ground and regional worlds: the delegate geology registered for map regions (found in the game's registered
    /// map-region handlers by its target, not by calling DepositFilter) called on stand-in regions whose halite map holds a
    /// fixed pattern: one for each recorded column's region (the live map's sizes), one past each pole (the row beyond the
    /// pole's row, outside the map where the margin past the pole is under a region),
    /// and the region holding each pole's line at 64 map sizes (a cell centre then falls within a tenth of a cell of the line
    /// at some size, so a shifted cell centre shows); each masked map hashed.</item>
    /// </list>
    /// Active: maps hashed, and (where the handler is called) cells the mask zeroed past the poles.
    /// </summary>
    static int Regions(ICoreServerAPI api, IReadOnlyList<(int X, int Z)> columns, string world, List<string> lines)
    {
        int regionSize = api.WorldManager.RegionSize, active = 0;
        var regions = new List<(int X, int Z)>();
        foreach (var (cx, cz) in columns)
        {
            var r = (cx * 32 / regionSize, cz * 32 / regionSize);
            if (!regions.Contains(r)) regions.Add(r);
        }
        IntDataMap2D sample = null;
        foreach (var (rx, rz) in regions)
        {
            var region = api.WorldManager.GetMapRegion(rx, rz);
            if (region == null) { lines.Add($"live {rx} {rz} none"); continue; }
            IntDataMap2D halite = region.OreMaps != null && region.OreMaps.TryGetValue("halite", out var h) ? h : null;
            sample ??= halite?.Data != null && halite.InnerSize > 0 ? halite : null;
            lines.Add($"live {rx} {rz} halite {MapHash(halite)}");
            if (halite?.Data != null) active++;
            if (world == "default")
            {
                var strata = region.RockStrata ?? Array.Empty<IntDataMap2D>();
                lines.Add($"live {rx} {rz} strata {strata.Length}");
                for (int i = 0; i < strata.Length; i++)
                {
                    lines.Add($"live {rx} {rz} strata {i} {MapHash(strata[i])}");
                    if (strata[i]?.Data?.Any(v => v != 0) == true) active++;
                }
            }
        }
        if (world == "default") return active;

        // geology's handler, by its target among the game's registered map-region handlers
        var handlers = api.Event.GetRegisteredWorldGenHandlers("standard").OnMapRegionGen.Where(d => d?.Target?.GetType().FullName == "EarthMap.EarthGeology").ToList();
        if (handlers.Count != 1) throw new InvalidOperationException("geology's map-region handlers: " + handlers.Count + " (one expected)");
        var mask = handlers[0];
        if (sample == null) throw new InvalidOperationException("no recorded region has a halite map");
        // the world's poles: the region rows whose top and bottom edges lie on either side of a pole's line
        object model = Sys(api, "EarthMap.EarthMapSystem").GetType().GetProperty("Model", Any).GetValue(Sys(api, "EarthMap.EarthMapSystem"));
        object geometry = model.GetType().GetField("Geometry", Any)?.GetValue(model) ?? model.GetType().GetProperty("Geometry", Any).GetValue(model);
        var toGeo = geometry.GetType().GetMethod("ToGeo", Any, null, new[] { typeof(double), typeof(double) }, null) ?? throw new MissingMethodException("Geometry", "ToGeo");
        bool Beyond(double wx, double wz)
        {
            object g = toGeo.Invoke(geometry, new object[] { wx, wz });
            return (bool)(g.GetType().GetField("BeyondPole", Any)?.GetValue(g) ?? g.GetType().GetProperty("BeyondPole", Any).GetValue(g));
        }
        int rows = api.WorldManager.MapSizeZ / regionSize, rx0 = regions[0].X;
        double midX = (rx0 + .5) * regionSize;
        int north = -1, south = -1;
        for (int rz = 0; rz < rows; rz++)
        {
            bool top = Beyond(midX, rz * regionSize + .5), bottom = Beyond(midX, (rz + 1) * regionSize - .5);
            if (top && !bottom && north < 0) north = rz;
            if (!top && bottom) south = rz;
        }
        if (north < 0 || south < 0 || south < north) throw new InvalidOperationException($"the poles' region rows: north {north}, south {south} of {rows}");
        // the stand-ins past each pole: the row beyond the pole's row, which may lie outside the map (a world whose margin
        // past the pole is under a region: the mask computes from the coordinates alone); its centre must be past the pole
        int pastNorth = north - 1, pastSouth = south + 1;
        if (!Beyond(midX, (pastNorth + .5) * regionSize) || !Beyond(midX, (pastSouth + .5) * regionSize))
            throw new InvalidOperationException($"the rows past the poles ({pastNorth}, {pastSouth}) are not past them");
        lines.Add($"poles north row {north} south row {south} of {rows}");

        int Masked(string label, int rx, int rz, int inner, int padTop, int padBottom)
        {
            int size = inner + padTop + padBottom;
            var map = new IntDataMap2D { Size = size, TopLeftPadding = padTop, BottomRightPadding = padBottom, Data = new int[size * size] };
            for (int i = 0; i < map.Data.Length; i++) map.Data[i] = 1 + (int)((uint)(i * 2654435761u) % 250u);
            var copy = DispatchProxy.Create<IMapRegion, RegionCopy>();
            ((RegionCopy)(object)copy).Ores["halite"] = map;
            mask(copy, rx, rz, null);
            int zeroed = map.Data.Count(v => v == 0);
            lines.Add($"mask {label} {rx} {rz} inner {inner} zeroed {zeroed} {MapHash(map)}");
            return zeroed;
        }
        foreach (var (rx, rz) in regions) Masked("column", rx, rz, sample.InnerSize, sample.TopLeftPadding, sample.BottomRightPadding);
        int zeroedPast = Masked("past-north", rx0, pastNorth, sample.InnerSize, sample.TopLeftPadding, sample.BottomRightPadding)
            + Masked("past-south", rx0, pastSouth, sample.InnerSize, sample.TopLeftPadding, sample.BottomRightPadding);
        for (int inner = 16; inner < 80; inner++)
        {
            Masked("line-north", rx0, north, inner, 1, 1);
            Masked("line-south", rx0, south, inner, 1, 1);
        }
        if (zeroedPast > 0) active++;
        return active;
    }
}
