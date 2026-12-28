// (1.23 port P1, design 3.3, review F1.2 and F1.6) Every generation reader takes the world's saved seed (EarthParams.NoiseSeed),
// each in its old type and arithmetic. The proof worlds use seeds 12345 and 386217, so no wrap is ever met there: these
// checks compare the old and new expressions at seeds near int.MaxValue and below zero, and read the compiled code for any
// other seed read.
using System.Reflection;
using System.Reflection.Emit;
using EarthMap;

static partial class Checks
{
    static readonly int[] EdgeSeeds = { int.MinValue, -1, 0, 12345, int.MaxValue - 4000, int.MaxValue };

    internal static void SeedWrap()
    {
        var assembly = typeof(EarthWorldGen).Assembly;
        const BindingFlags StaticAny = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        // the saved seed is the game's int seed, widened (WorldParamsBuilder: NoiseSeed = w.Seed)
        var newWorld = assembly.GetTypes().Single(t => t.Name == "NewWorld");
        Check(newWorld.GetField("Seed", Any)?.FieldType == typeof(int), "NewWorld.Seed is an int");
        Check(typeof(EarthParams).GetField("NoiseSeed")?.FieldType == typeof(long), "EarthParams.NoiseSeed is a long");

        var regionMaps = assembly.GetType("EarthMap.RegionMaps", true);
        var layerSeed = regionMaps.GetMethod("LayerSeed", StaticAny, null, new[] { typeof(long), typeof(int) }, null);
        Check(layerSeed?.ReturnType == typeof(int), "RegionMaps.LayerSeed(long, int) returns an int, as the old int sum");
        int climateSalt = (int)regionMaps.GetField("ClimateSeedSalt", StaticAny).GetRawConstantValue();
        int oceanSalt = (int)regionMaps.GetField("OceanSeedSalt", StaticAny).GetRawConstantValue();
        Check(climateSalt == 4242 && oceanSalt == 4343, "the climate and ocean salts are 4242 and 4343");

        var oreBinder = assembly.GetType("EarthMap.OreBinder", true);
        var authored = oreBinder.GetMethod("AuthoredSeed", StaticAny, null, new[] { typeof(long) }, null);
        Check(authored?.ReturnType == typeof(long), "OreBinder.AuthoredSeed(long) returns a long, as the old int + long sum");
        long offset = (long)oreBinder.GetField("AuthoredSeedOffset", StaticAny).GetRawConstantValue();
        Check(offset == 34613L, "OreBinder.AuthoredSeedOffset is 34613L");

        var spawn = assembly.GetType("EarthMap.EarthSpawn", true);
        var searchSeed = spawn.GetMethod("SearchSeed", StaticAny, null, new[] { typeof(long) }, null);
        Check(searchSeed?.ReturnType == typeof(int), "EarthSpawn.SearchSeed(long) returns the int FindClimatePlace takes");

        var layers = assembly.GetType("EarthMap.EarthOreLayers", true);
        Check(layers.GetField("seed", Any)?.FieldType == typeof(long), "EarthOreLayers.seed is a long, as api.World.Seed widened");

        bool plantCaught = false;
        foreach (int seed in EdgeSeeds)
        {
            long saved = seed;
            int climateOld = unchecked(seed + climateSalt), oceanOld = unchecked(seed + oceanSalt);
            Check((int)layerSeed.Invoke(null, new object[] { saved, climateSalt }) == climateOld, $"seed {seed}: the climate layer's seed is the old int sum {climateOld}");
            Check((int)layerSeed.Invoke(null, new object[] { saved, oceanSalt }) == oceanOld, $"seed {seed}: the ocean layer's seed is the old int sum {oceanOld}");
            long authoredOld = seed + 34613L;
            Check((long)authored.Invoke(null, new object[] { saved }) == authoredOld, $"seed {seed}: the authored deposits' seed is the old long sum {authoredOld}");
            // a planted wrapping int sum, the form the design warns against, differs at some seed: the check above would see it
            long planted = unchecked(seed + (int)34613L);
            plantCaught |= planted != authoredOld;
            Check((int)searchSeed.Invoke(null, new object[] { saved }) == seed, $"seed {seed}: the random start's seed is the old int seed");
        }
        Check(plantCaught, "a wrapping int form of the authored deposits' seed differs from the long sum at an edge seed");

        // the ore layers' constructor stores its noiseSeed parameter in seed, and nothing else writes it
        var ctor = layers.GetConstructors(Any).Single(c => c.GetParameters().LastOrDefault()?.Name == "noiseSeed");
        Check(ctor.GetParameters()[^1].ParameterType == typeof(long), "EarthOreLayers' constructor takes the saved seed as a long");
        var il = Instructions(ctor, out bool complete);
        Check(complete, "EarthOreLayers' constructor IL read to the end");
        int arg = ctor.GetParameters().Length; // instance constructor: argument 0 is this
        var seedField = layers.GetField("seed", Any);
        var stores = il.Select((x, i) => (x, i)).Where(p => p.x.Op == OpCodes.Stfld && SafeField(ctor, p.x) == seedField).ToList();
        Check(stores.Count == 1 && stores[0].i > 0 && LoadsArg(il[stores[0].i - 1], arg), "EarthOreLayers' constructor stores noiseSeed in seed, once");
        SeedWiring(assembly, ctor);
        Console.WriteLine($"  seed wrap: {EdgeSeeds.Length} seeds, four readers equal to their old expressions; the saved seed's wiring read from the IL");
    }

    static bool IsNoiseSeedLoad(MethodBase m, Instr x) =>
        (x.Op == OpCodes.Ldfld || x.Op == OpCodes.Ldflda) && SafeField(m, x) is { } f && f.DeclaringType == typeof(EarthParams) && f.Name == "NoiseSeed";

    /// <summary>(review P3-1) The readers that hold no arithmetic get the old value only if the saved seed is the game's int
    /// seed widened and they take it unchanged: the old expression (long)Seed, or the int printed, is then what they hold.</summary>
    static void SeedWiring(Assembly assembly, ConstructorInfo layersCtor)
    {
        // NoiseSeed's one store: NewWorld.Seed widened (conv.i8), nothing else, so NoiseSeed == (long)the game's seed.
        // (SU-0017) beside it only the copy a player gets: 0, checked in PlayerCopies
        var noiseStores = new List<(MethodBase M, List<Instr> Il, int At)>();
        foreach (var t in assembly.GetTypes())
            foreach (var m in t.GetMethods(Any | BindingFlags.DeclaredOnly).Cast<MethodBase>().Concat(t.GetConstructors(Any | BindingFlags.DeclaredOnly)))
            {
                if (m.GetMethodBody() == null || m == typeof(EarthParams).GetMethod("ForPlayers")) continue;
                var il = Instructions(m, out _);
                for (int k = 0; k < il.Count; k++)
                    if (il[k].Op == OpCodes.Stfld && SafeField(m, il[k]) is { } f && f.DeclaringType == typeof(EarthParams) && f.Name == "NoiseSeed")
                        noiseStores.Add((m, il, k));
            }
        Check(noiseStores.Count == 1, $"EarthParams.NoiseSeed is stored once in EarthMap.dll (found {noiseStores.Count})");
        var (sm, sil, sk) = noiseStores[0];
        Check(sk >= 2 && sil[sk - 1].Op == OpCodes.Conv_I8 && sil[sk - 2].Op == OpCodes.Ldfld && SafeField(sm, sil[sk - 2]) is { } src
            && src.Name == "Seed" && src.DeclaringType?.Name == "NewWorld",
            $"NoiseSeed is stored as NewWorld.Seed widened, nothing added ({MethodName(sm)})");

        // the ore layers: EarthGeology.NoiseSeed returns root.Params.NoiseSeed as it is, and the factory passes it straight on
        var geoSeed = typeof(EarthGeology).GetProperty("NoiseSeed", Any)?.GetMethod;
        Check(geoSeed?.ReturnType == typeof(long), "EarthGeology.NoiseSeed is a long");
        var gil = Instructions(geoSeed, out bool gComplete);
        Check(gComplete && gil.Count >= 2 && gil[^1].Op == OpCodes.Ret && IsNoiseSeedLoad(geoSeed, gil[^2]),
            "EarthGeology.NoiseSeed returns EarthParams.NoiseSeed unchanged");
        var factories = new List<(MethodBase M, List<Instr> Il, int At)>();
        foreach (var t in new[] { typeof(EarthMapSystem) }.Concat(typeof(EarthMapSystem).GetNestedTypes(Any)))
            foreach (var m in t.GetMethods(Any | BindingFlags.DeclaredOnly))
            {
                var il = Instructions(m, out _);
                for (int k = 0; k < il.Count; k++)
                    if (il[k].Op == OpCodes.Newobj && Resolve(m, il[k]) == layersCtor) factories.Add((m, il, k));
            }
        Check(factories.Count == 1, $"one factory makes EarthOreLayers (found {factories.Count})");
        var (fm, fil, fk) = factories[0];
        Check(fk > 0 && IsCall(fil[fk - 1]) && Resolve(fm, fil[fk - 1]) == geoSeed,
            "the EarthOreLayers factory passes EarthGeology.NoiseSeed as the seed, nothing done to it");

        // file and log names print the saved seed (a long prints the digits of the int it widened)
        var worldGenSeed = typeof(EarthWorldGen).GetProperty("NoiseSeed", Any)?.GetMethod;
        var longText = typeof(long).GetMethod("ToString", Type.EmptyTypes);
        var commands = assembly.GetType("EarthMap.EarthCommands", true);
        foreach (var (type, name, count) in new[] { (typeof(EarthWorldGen), "get_StartingFile", 1), (commands, "WriteRiverCheck", 1),
            (commands, "RenderWorldMap", 1), (typeof(EarthPlacement), "WriteInventory", 2) })
        {
            int reads = 0, printed = 0;
            foreach (var m in type.GetMethods(Any | BindingFlags.DeclaredOnly).Where(x => x.Name == name))
            {
                var il = Instructions(m, out _);
                reads += il.Count(x => IsNoiseSeedLoad(m, x) || IsCall(x) && Resolve(m, x) == worldGenSeed);
                printed += il.Count(x => IsCall(x) && Resolve(m, x) == longText);
            }
            Check(reads == count && printed >= count, $"{type.Name}.{name} prints the saved seed {count} time(s) (reads {reads}, long prints {printed})");
        }
    }

    static FieldInfo SafeField(MethodBase m, Instr x)
    {
        try { return m.Module.ResolveField((int)x.Operand); } catch { return null; }
    }

    static bool LoadsArg(Instr x, int index) => index switch
    {
        0 => x.Op == OpCodes.Ldarg_0,
        1 => x.Op == OpCodes.Ldarg_1,
        2 => x.Op == OpCodes.Ldarg_2,
        3 => x.Op == OpCodes.Ldarg_3,
        _ => (x.Op == OpCodes.Ldarg_S || x.Op == OpCodes.Ldarg) && x.Operand == index,
    };

    /// <summary>Every call in EarthMap.dll to a getter of the given names declared outside it, by method.</summary>
    static List<(MethodBase In, MethodBase Callee)> ForeignGetterCalls(params string[] names)
    {
        var assembly = typeof(EarthWorldGen).Assembly;
        var found = new List<(MethodBase, MethodBase)>();
        int methods = 0;
        foreach (var t in assembly.GetTypes())
            foreach (var m in t.GetMethods(Any | BindingFlags.DeclaredOnly).Cast<MethodBase>().Concat(t.GetConstructors(Any | BindingFlags.DeclaredOnly)))
            {
                if (m.GetMethodBody() == null) continue;
                methods++;
                var il = Instructions(m, out bool complete);
                Check(complete, $"{t.FullName}.{m.Name}: IL read to the end");
                foreach (var x in il)
                {
                    // calls, and method groups (ldftn, ldvirtftn) of the getter (review P3-2)
                    if (x.Op != OpCodes.Call && x.Op != OpCodes.Callvirt && x.Op != OpCodes.Ldftn && x.Op != OpCodes.Ldvirtftn) continue;
                    var callee = Resolve(m, x);
                    Check(callee != null, $"{t.FullName}.{m.Name}: every call resolves (IL_{x.Offset:x4})");
                    if (callee.DeclaringType?.Assembly != assembly && names.Contains(callee.Name)) found.Add((m, callee));
                }
            }
        Check(methods > 1000, $"the scan read EarthMap.dll's methods ({methods})");
        return found;
    }

    static string MethodName(MethodBase m) => (m.DeclaringType?.FullName ?? "?") + "." + m.Name;

    /// <summary>No generation reader takes the game's seed: the only read is NewWorldNow's SeedWorldgen, the one that freezes
    /// it (P3a). 1.23's Seed, a random seed both sides have, is read once, as the weather's key (SU-0017, decision 0130).</summary>
    internal static void SeedReads()
    {
        var seedReads = ForeignGetterCalls("get_Seed");
        var watch = typeof(EarthWeather).GetMethod("Watch", Any);
        Check(seedReads.Count == 1 && seedReads[0].In == watch, "get_Seed is read once, in EarthWeather.Watch (found "
            + string.Join("; ", seedReads.Select(r => MethodName(r.In) + " -> " + r.Callee.DeclaringType?.Name + ".Seed")) + ")");
        var wil = Instructions(watch, out _);
        int seedRead = wil.FindIndex(x => IsCall(x) && Resolve(watch, x)?.Name == "get_Seed");
        Check(wil[seedRead + 1].Op == OpCodes.Conv_I8 && wil[seedRead + 2].Op == OpCodes.Newobj && Resolve(watch, wil[seedRead + 2])?.DeclaringType?.Name == "WeatherModel"
            && !wil.Any(x => IsNoiseSeedLoad(watch, x)), "the weather's key is the game's shared seed, unchanged, and not the generation seed, which clients don't have");
        var reads = ForeignGetterCalls("get_SeedWorldgen");
        var stray = reads.Where(r => !(r.In.DeclaringType == typeof(EarthMapSystem) && r.In.Name == "NewWorldNow"))
            .Select(r => MethodName(r.In) + " -> " + r.Callee.DeclaringType?.Name + ".SeedWorldgen").ToList();
        Check(stray.Count == 0, "get_SeedWorldgen is read only in EarthMapSystem.NewWorldNow (found " + string.Join("; ", stray) + ")");
        Check(reads.Count == 1, $"EarthMapSystem.NewWorldNow reads the game's world-generation seed once (found {reads.Count})");
        // (review P3-2) nor a game field named Seed, nor the name as a string (a reflection read)
        var assembly = typeof(EarthWorldGen).Assembly;
        var other = new List<string>();
        foreach (var t in assembly.GetTypes())
            foreach (var m in t.GetMethods(Any | BindingFlags.DeclaredOnly).Cast<MethodBase>().Concat(t.GetConstructors(Any | BindingFlags.DeclaredOnly)))
            {
                if (m.GetMethodBody() == null) continue;
                foreach (var x in Instructions(m, out _))
                {
                    if (x.Op.OperandType == OperandType.InlineField && SafeField(m, x) is { } f && f.Name == "Seed" && f.DeclaringType?.Assembly != assembly)
                        other.Add(MethodName(m) + " field " + f.DeclaringType?.Name + ".Seed");
                    if (x.Op == OpCodes.Ldstr)
                    {
                        string s;
                        try { s = m.Module.ResolveString((int)x.Operand); } catch { s = null; }
                        if (s is "Seed" or "get_Seed") other.Add(MethodName(m) + " string \"" + s + "\"");
                    }
                }
            }
        Check(other.Count == 0, "no game field named Seed and no \"Seed\" string in EarthMap.dll (found " + string.Join("; ", other) + ")");
        // each reader goes through its helper, so the wrap check above is what it runs
        CallsHelper("EarthMap.RegionMaps", "Install", "EarthMap.RegionMaps", "LayerSeed", 2);
        CallsHelper("EarthMap.OreBinder", "AddMissing", "EarthMap.OreBinder", "AuthoredSeed", 1);
        CallsHelper("EarthMap.EarthSpawn", "Choose", "EarthMap.EarthSpawn", "SearchSeed", 1);
        Console.WriteLine($"  seed reads: one generation seed read (NewWorldNow), one shared seed read (the weather), three readers through their helpers");
    }

    /// <summary>(SU-0017, decision 0130) The params leave the server only as EarthParams.ForPlayers makes them, and that
    /// clears the seed. What else the copy may hold: EarthWorldOptionsTests' ForPlayersChecks.</summary>
    internal static void PlayerCopies()
    {
        var copy = typeof(EarthParams).GetMethod("ForPlayers");
        Check(copy?.ReturnType == typeof(EarthParams) && copy.GetParameters().Length == 0, "EarthParams.ForPlayers makes the copy a player gets");
        var sends = new List<string>();
        foreach (var t in typeof(EarthParams).Assembly.GetTypes())
            foreach (var m in t.GetMethods(Any | BindingFlags.DeclaredOnly).Cast<MethodBase>().Concat(t.GetConstructors(Any | BindingFlags.DeclaredOnly)))
            {
                if (m.GetMethodBody() == null) continue;
                var il = Instructions(m, out _);
                for (int k = 0; k < il.Count; k++)
                {
                    if (!IsCall(il[k]) || Resolve(m, il[k]) is not MethodInfo { IsGenericMethod: true } send || !send.Name.EndsWith("Packet")
                        || !send.GetGenericArguments().Contains(typeof(EarthParams))) continue;
                    sends.Add(MethodName(m));
                    int made = il.FindLastIndex(k - 1, IsCall);
                    Check(made >= 0 && Resolve(m, il[made]) == copy, MethodName(m) + " sends EarthParams.ForPlayers(), not the server's own params");
                }
            }
        Check(sends.Count == 1, "EarthParams is sent in one place (found " + string.Join("; ", sends) + ")");
        var sent = new EarthParams { NoiseSeed = 12345, Zones = { new FlatZoneData { Code = "site", X = 1, Z = 2 } } }.ForPlayers();
        Check(sent.NoiseSeed == 0 && sent.Zones.Count == 0, "a player's copy has neither the seed nor the story places' sites");
        Console.WriteLine("  player copies: EarthParams is sent in one place, without the seed");
    }

    static void CallsHelper(string type, string method, string helperType, string helper, int count)
    {
        var assembly = typeof(EarthWorldGen).Assembly;
        var m = assembly.GetType(type, true).GetMethods(Any | BindingFlags.DeclaredOnly).Single(x => x.Name == method);
        var il = Instructions(m, out bool complete);
        Check(complete, $"{type}.{method}: IL read to the end");
        int calls = il.Count(x => (x.Op == OpCodes.Call || x.Op == OpCodes.Callvirt) && Resolve(m, x) is { } c && c.DeclaringType?.FullName == helperType && c.Name == helper);
        Check(calls == count, $"{type}.{method} calls {helper} {count} time(s) (found {calls})");
    }

    /// <summary>(design 3.1, review 7) No Earth code reads a chunk's block entities through the getter: 1.23 makes it create
    /// the dictionary without the chunk's lock. The placement census reads the field under the lock (P3a).</summary>
    internal static void BlockEntityReads()
    {
        var reads = ForeignGetterCalls("get_BlockEntities");
        Check(reads.Count == 0, "IWorldChunk.BlockEntities is never read (found " + string.Join("; ", reads.Select(r => MethodName(r.In))) + ")");
        Console.WriteLine("  block entity reads: none");
    }
}
