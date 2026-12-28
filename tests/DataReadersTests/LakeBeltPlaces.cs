using EarthMap.Core;
using EarthMap.Tests;

/// <summary>EA-0449 (decision 0157): the green belt of real lakes, with a data store's outlines: round fresh lakes and ponds of dry land, not round salt lakes, pans and tidal flats. The belt's own rules are in FloodplainTests.</summary>
static class LakeBeltPlaces
{
    public static void Run(TestChecks t, string root, string store)
    {
        if (store == null) return;
        var data = EarthData.LoadFromFolder(Path.Combine(root, "earthdata"), true);
        var lakes = LakeOutlineData.Read(File.ReadAllBytes(Path.Combine(store, "glo90", LakeOutlineData.FileNameFor(LakeOutlineData.FileVersion))));
        var depths = data.LakeDepthsFor(LakeOutlineData.FileVersion, TerrainModel.LakeRulesVersion);
        // 1:10, any place on the globe
        var geo = new EarthGeometry { RingStart = 0, RingLength = 4_007_520, Wraps = true, EquatorZ = 1_001_880, BlocksPerDegreeZ = 11_132, SeamLon0 = -169 };
        var layer = new LakeOutlineLayer(lakes, geo, without: ModernReservoirs.For(lakes));
        var belt = new LakeBelt(layer, (tile, lake) => depths.TryGet(tile, lake, out var known) ? known.OutflowM3s : 0, null, Works1318Data.Lake, (_, _) => 0, _ => 0, SaltLands.Load(), 1318);
        foreach (var (name, lat, lon, green) in new[]
        {
            // a point in the lake; the belt is asked for on the first land west, east, south and north of it
            ("Lake Fitri, Chad", 12.80, 17.51, true), ("Lake Guiers, Senegal, at the sea's level with a river's flow", 16.18, -15.84, true), ("a pond in Niger", 13.4233, -.1393, true), ("a pond in Mali", 15.6309, -4.2936, true),
            ("Lake Beysehir, Turkey", 37.77, 31.51, true),
            // salt by the map of salt lands alone: the outlines call these fresh
            ("a salt lake in Western Australia", -33.0031, 118.4121, false), ("Lake Rukwa, Tanzania", -8.2882, 32.6076, false), ("Siling Lake, Tibet", 31.74, 89.14, false),
            // the tidal flats of Exmouth Gulf
            ("Exmouth Gulf, Australia", -22.2697, 114.5298, false),
        })
        {
            double most = 0, least = 1;
            var inside = layer.At(lat, lon);
            foreach (var (east, north) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
            {
                double la = lat, lo = lon;
                while (layer.At(la, lo).Inside) { la += north * 2 / geo.BlocksPerDegreeZ; lo += east * 2 / geo.BlocksPerDegreeX; }
                geo.FromGeo(la, lo, out double x, out double z);
                double green1 = belt.At(x, z, la, lo, data.SampleClimate(la, lo).Rain, FloodReach.DryRain);
                (most, least) = (Math.Max(most, green1), Math.Min(least, green1));
            }
            t.Check(inside.Inside && (inside.Flags & LakeOutlineData.FlagSalt) == 0 && (green ? least > .5 : most == 0), $"{name}: {(green ? "green" : "bare")} by the water ({least:0.00} to {most:0.00})");
        }
    }
}
