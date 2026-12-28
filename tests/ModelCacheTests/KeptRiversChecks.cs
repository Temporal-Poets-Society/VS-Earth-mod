using System.Reflection;
using EarthMap;
using EarthMap.Core;
using ProtoBuf;

/// <summary>
/// SU-0022: a world's rivers and sea channels are kept under the settings that reach them alone (EarthParams.ForKeptRivers), so a new world with another seed, or other plants, soil or weather, takes them from the world before.
/// The parts are built from a new 1:100 world's settings and from the same ones with all that is left out changed: they must be the same bytes. What does shape rivers must stay in the key.
/// </summary>
static class KeptRiversChecks
{
    static readonly FieldInfo[] Saved = typeof(EarthParams).GetFields().Where(f => f.IsDefined(typeof(ProtoMemberAttribute), false)).ToArray();

    public static void Run(string root, Action<bool, string> check)
    {
        var data = EarthData.LoadFromFolder(Path.Combine(root, "earthdata"), true);
        var fixture = new RealFixture { Name = "kept-rivers", Kind = "rivers", Seed = 1318 };
        var bytes = RealWorlds.NewParams(root, data, fixture).Bytes;
        EarthParams World() => RealWorlds.FromBytes(root, fixture, bytes).Params;

        // every setting is changed: those left out make the same key, each of the others another one
        byte[] Key(EarthParams p) { var s = new MemoryStream(); Serializer.Serialize(s, p.ForKeptRivers()); return s.ToArray(); }
        byte[] key = Key(World()); var leftOut = new List<FieldInfo>();
        foreach (var f in Saved)
        {
            var p = World(); f.SetValue(p, Other(f.FieldType, f.GetValue(p)));
            if (Key(p).AsSpan().SequenceEqual(key)) leftOut.Add(f);
        }
        string[] shaping = { "RingLength", "BlocksPerDegreeZ", "SeamLon0", "MapHeight", "SeaLevel", "TopY", "LandH0", "MaxDepth", "Rivers", "RiverMinDischarge", "RiverWidthScale", "RiverWidthMultiplier", "RiverRelief", "RiverPoolLayout", "RiverChannels", "RiverEnds",
            "RiverDeltas", "RiverFalls", "RiverCourses", "RiverStraighten", "NoRiverRapids", "ChannelRules", "CoarseRiverRules", "LakeRules", "LakeOutlines", "DamRules", "FlowRules", "Works1318", "Coasts", "Islands", "FineElevation", "CoarseElevation", "SeaReferee", "GenFixRules", "Canals" };
        check(shaping.All(n => Saved.Any(f => f.Name == n) && leftOut.All(f => f.Name != n)), "a setting that shapes rivers changes the key: " + string.Join(", ", shaping.Where(n => leftOut.Any(f => f.Name == n))));
        check(leftOut.Count is > 60 and < 120 && leftOut.Any(f => f.Name == "NoiseSeed"), $"{leftOut.Count} of {Saved.Length} settings do not reach the kept parts, the seed among them");
        // the copy leaves the world's own settings alone
        var own = World(); own.ForKeptRivers(); var after = new MemoryStream(); Serializer.Serialize(after, own); var before = new MemoryStream(); Serializer.Serialize(before, World());
        check(after.ToArray().AsSpan().SequenceEqual(before.ToArray()), "the world keeps its settings when its key is made");

        // the parts themselves, with all that is left out changed at once
        var changed = World(); foreach (var f in leftOut) if (f.Name != "Zones") f.SetValue(changed, Other(f.FieldType, f.GetValue(changed)));
        Dictionary<string, byte[]> a = LayoutChecks.Parts(World(), data), b = LayoutChecks.Parts(changed, data);
        string[] shared = a.Keys.Where(k => !k.Contains(ModelCache.OneOf)).ToArray(), ofSeed = a.Keys.Except(shared).ToArray();
        check(a.ContainsKey("rivers") && a["rivers"].Length > 10_000_000 && shared.All(b.ContainsKey), "both worlds keep " + string.Join(", ", shared));
        check(ofSeed.Length == 1 && ofSeed[0].EndsWith("/1318") && !b.ContainsKey(ofSeed[0]) && b.Keys.Count(k => k.Contains(ModelCache.OneOf)) == 1, "the straits' courses are kept for one seed: " + string.Join(", ", ofSeed));
        foreach (string part in shared) check(b.TryGetValue(part, out var other) && other.AsSpan().SequenceEqual(a[part]), $"{part}: the same {a[part].Length:N0} bytes for another seed and other plants, soil, rocks, weather and roads");
        var wider = World(); wider.RiverWidthMultiplier = wider.RiverWidthMultiplier / 2 + .1;
        check(!LayoutChecks.Parts(wider, data)["rivers"].AsSpan().SequenceEqual(a["rivers"]), "another river width makes other rivers");
    }

    static object Other(Type t, object was) => t == typeof(bool) ? !(bool)was : t == typeof(int) ? (int)was + 1 : t == typeof(long) ? (long)was + 7 : t == typeof(double) ? (double)was * 2 + 1
        : t == typeof(string) ? was + "x" : t == typeof(List<FlatZoneData>) ? new List<FlatZoneData> { new() { X = 5, Z = 5, Radius = 3 } } : throw new InvalidOperationException("a saved setting of a kind this test does not know: " + t);
}
