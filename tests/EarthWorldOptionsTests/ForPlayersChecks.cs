using System.Collections;
using System.Reflection;
using EarthMap;
using ProtoBuf;
using Vintagestory.API.Datastructures;

/// <summary>
/// (SU-0017, decision 0130) What a joining player gets of EarthParams, read back from the bytes: no generation seed, nothing
/// named like a seed, no site of a story place or a companion mod, and the same bytes for two worlds that differ only in their seed, so a new field
/// worked out from the seed fails too. Everything else arrives, and the server's params keep theirs.
/// </summary>
static class ForPlayersChecks
{
    /// <summary>Named like a seed but none: whether ruins' vessels hold vanilla's crop seeds.</summary>
    static readonly HashSet<string> CropSeeds = new() { "VanillaVesselSeeds" };
    /// <summary>What a player doesn't get.</summary>
    static readonly HashSet<string> Withheld = new() { "NoiseSeed", "Zones", "TerrainPlanSignature" };

    public static void Run(Action<bool, string> check)
    {
        // every saved field set, so that one that leaks shows
        var server = (EarthParams)Filled(typeof(EarthParams));
        check(Names(server).Contains("NoiseSeed") && Names(server).Contains("Zones.X"), "SU-0017: the filled params hold a seed and a story place's site");
        byte[] before = Bytes(server);
        var got = Sent(server);

        var seeds = Names(got).Where(n => n.Contains("seed", StringComparison.OrdinalIgnoreCase) && !CropSeeds.Contains(n)).ToList();
        check(seeds.Count == 0, "SU-0017: a joining player gets a seed: " + string.Join(", ", seeds) + " (EarthParams.ForPlayers must clear it)");
        check(got.Zones == null || got.Zones.Count == 0, "SU-0017: a joining player gets the story places' sites (EarthParams.Zones)");
        check(server.TerrainPlanSignature != null && got.TerrainPlanSignature == null, "SU-0017: a joining player gets the companion mods' sites (EarthParams.TerrainPlanSignature)");

        // the rest arrives, and nothing is withheld that isn't named here
        foreach (var f in Saved(typeof(EarthParams)).Where(f => !Withheld.Contains(f.Name)))
            check(Equals(f.GetValue(got), f.GetValue(server)), "SU-0017: a player gets " + f.Name + " as the server has it");
        check(Bytes(server).SequenceEqual(before), "SU-0017: making a player's copy leaves the server's params as they are");

        // two new worlds that differ only in their seed: nothing a player gets tells them apart
        var wc = new TreeAttribute();
        var one = ParamsBuilderChecks.NewParams(wc, new EarthMapConfig());
        var two = ParamsBuilderChecks.NewParams(wc, new EarthMapConfig(), seed: -1234567);
        check(one.NoiseSeed == 386217 && two.NoiseSeed == -1234567 && !Bytes(one).SequenceEqual(Bytes(two)), "SU-0017: the two worlds' own params hold their seeds");
        check(Bytes(one.ForPlayers()).SequenceEqual(Bytes(two.ForPlayers())), "SU-0017: two worlds that differ only in their seed send a player the same bytes");
        Console.WriteLine("  SU-0017: a player's params hold no seed (" + Saved(typeof(EarthParams)).Count() + " fields read back)");
    }

    static EarthParams Sent(EarthParams p) => Serializer.Deserialize<EarthParams>(new MemoryStream(Bytes(p.ForPlayers())));

    static byte[] Bytes(EarthParams p)
    {
        using var s = new MemoryStream();
        Serializer.Serialize(s, p);
        return s.ToArray();
    }

    static IEnumerable<FieldInfo> Saved(Type t) => t.GetFields().Where(f => f.GetCustomAttribute<ProtoMemberAttribute>() != null);

    /// <summary>The names of the saved fields that hold something, those of a list's items as "Zones.X".</summary>
    static List<string> Names(object o, string prefix = "")
    {
        var names = new List<string>();
        foreach (var f in Saved(o.GetType()))
        {
            object v = f.GetValue(o);
            if (v == null || v.Equals(f.FieldType.IsValueType ? Activator.CreateInstance(f.FieldType) : null)) continue;
            if (v is IList list) foreach (object item in list) names.AddRange(Names(item, prefix + f.Name + "."));
            else names.Add(prefix + f.Name);
        }
        return names;
    }

    static object Filled(Type t)
    {
        object o = Activator.CreateInstance(t);
        foreach (var f in Saved(t))
            f.SetValue(o, f.FieldType == typeof(bool) ? true : f.FieldType == typeof(int) ? 7 : f.FieldType == typeof(long) ? 7L
                : f.FieldType == typeof(double) ? 7.5 : f.FieldType == typeof(string) ? "x" : FilledList(f));
        return o;
    }

    static object FilledList(FieldInfo f)
    {
        if (!f.FieldType.IsGenericType || f.FieldType.GetGenericTypeDefinition() != typeof(List<>))
            throw new Exception("SU-0017: ForPlayersChecks can't fill " + f.Name + " (" + f.FieldType + "); teach it, so that the field is checked");
        var list = (IList)Activator.CreateInstance(f.FieldType);
        list.Add(Filled(f.FieldType.GetGenericArguments()[0]));
        return list;
    }
}
