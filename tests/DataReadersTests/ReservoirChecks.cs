using EarthMap.Core;
using EarthMap.Tests;

/// <summary>EA-0471 (decision 0156): the reservoirs made after 1318 that the lake outlines still hold. The list itself, and with a data store the outlines with and without it.</summary>
static class ReservoirChecks
{
    public static void Run(TestChecks t, string store)
    {
        var list = ModernReservoirs.Load();
        t.Check(list.OutlinesVersion == LakeOutlineData.FileVersion && list.Count is > 13_000 and < 15_000, $"ModernReservoirs: {list.Count:N0} pieces, made for lake outlines {list.OutlinesVersion}");
        var few = new[] { (5, 3), (5, 0), (70_000, 200), (5, 3), (70_001, 1) };
        var back = ModernReservoirs.Read(ModernReservoirs.Write(4, few));
        t.Check(back.Count == 4 && back.OutlinesVersion == 4 && back.In(5).SetEquals(new[] { 0, 3 }) && back.In(70_000).SetEquals(new[] { 200 }) && back.In(70_001).SetEquals(new[] { 1 }) && back.In(6) == null, "ModernReservoirs: a list written and read again is the same");
        byte[] cut = ModernReservoirs.Write(5, few); cut[12]++; bool threw = false;
        try { ModernReservoirs.Read(cut); } catch (InvalidDataException) { threw = true; }
        t.Check(threw, "ModernReservoirs: a list with a wrong count is refused");
        if (store == null) return;

        var lakes = LakeOutlineData.Read(File.ReadAllBytes(Path.Combine(store, "glo90", LakeOutlineData.FileNameFor(LakeOutlineData.FileVersion))));
        // 1:10, any place on the globe
        var geo = new EarthGeometry { RingStart = 0, RingLength = 4_007_520, Wraps = true, EquatorZ = 1_001_880, BlocksPerDegreeZ = 11_132, SeamLon0 = -169 };
        LakeOutlineLayer before = new(lakes, geo), now = new(lakes, geo, without: ModernReservoirs.For(lakes));
        (string Name, double Lat, double Lon, bool Modern)[] places =
        {
            ("King George's, London", 51.6500, -.0167, true), ("William Girling, London", 51.6295, -.0257, true), ("Lockwood, London", 51.5945, -.0482, true), ("Queen Mary, London", 51.4112, -.4582, true),
            ("Voronezh", 51.65, 39.23, true), ("the Minsk Sea", 53.98, 27.38, true), ("Xiashan, China", 36.44, 119.45, true), ("Rengali, India", 21.36, 85.02, true),
            // natural lakes, also those that GeoNames' list for the USA calls reservoirs, and a tank older than 1318
            ("Windermere", 54.33, -2.94, false), ("Lake Geneva", 46.45, 6.55, false), ("Priest Lake, Idaho", 48.58, -116.87, false), ("Lake Michigan by Chicago", 42.11, -87.69, false), ("Vatti Kulam, Sri Lanka", 7.5, 81.77, false),
        };
        foreach (var p in places)
        {
            var was = before.At(p.Lat, p.Lon); var hit = now.At(p.Lat, p.Lon);
            t.Check(was.Inside && hit.Covered && hit.Inside == !p.Modern && (p.Modern || hit.Level == was.Level && hit.Dist == was.Dist), $"{p.Name}: {(p.Modern ? "a lake in the outlines, land in 1318" : "a lake, as before")}");
        }
        t.Check(ModernReservoirs.For(LakeOutlineData.Read(File.ReadAllBytes(Path.Combine(store, "glo90", LakeOutlineData.FileNameFor(LakeOutlineData.FileVersion))))) != null, "ModernReservoirs: for the outlines it was made for");
        // every number in it is a lake of its tile
        int wrong = 0; for (int tile = 0; tile < lakes.TilesX * lakes.TilesY; tile++) if (list.In(tile) is { } here) { if (lakes.State(tile) != LakeOutlineData.HasLakes) { wrong++; continue; } lakes.Decode(tile, out var level, out _, out _, out _, out _, out _); wrong += here.Count(k => k >= level.Length); }
        t.Check(wrong == 0, $"ModernReservoirs: each number is a lake of its tile ({wrong} are not)");
    }
}
