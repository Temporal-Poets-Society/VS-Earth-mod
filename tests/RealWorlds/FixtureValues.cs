using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using EarthMap.Core;

/// <summary>
/// What each real-world fixture (RealWorlds.Fixtures) pins, computed one way for the tests and for tools/Compare-BaseBranch.ps1,
/// which compiles this file against both 5125026b and the branch: every value as a string, keyed by what it is.
/// <list type="bullet">
/// <item>geology: per golden world, geology rules 2's sample and strata (the reference surface's beds) and, for every rules
/// version 2 to 5 (4 and 5 with the 30″ rock set, EARTH_ROCK_SET, else ModData/earth/ground), the sample, the strata pass's
/// column, the regional rock at fixed depths, the sand and gravel cover's choice, clay and peat, and salt (RegionalGeologyTests'
/// V2Golden and RockGolden, EA-0166 and EA-0210);</item>
/// <item>lakes: per lake, the steepest step between dry neighbours, the lake water beside lower dry land, the dry columns and
/// every column's hash in a window around it; the Tagus estuary's island samples, the river's cuts on them, their water, the
/// same in the islands' interior, and every sampled column's hash (EarthMapTests);</item>
/// <item>expansion: 12000 unmodified columns with their climate pixel, forest and shrub potential, and every expanded column at
/// the two sites (TerrainExpansionTests).</item>
/// </list>
/// </summary>
static class FixtureValues
{
    // the column's water codes (docs/REFLECTION-SURFACE.md): the ruler pins the numbers itself
    const byte WaterNone = 0, WaterLake = 2, WaterSaltLake = 3;

    public static SortedDictionary<string, string> Of(RealWorld w, TerrainModel model, EarthData data, string root) => w.Fixture.Kind switch
    {
        "geology" => Geology(w, model, root),
        "lakes" => Lakes(model, data),
        "expansion" => Expansion(w, model),
        _ => throw new ArgumentException("no values for fixture kind " + w.Fixture.Kind),
    };

    // ------------------------------------------------------------------------------------------------ geology

    public static readonly int[] Depths = { 0, 1, 3, 7, 12, 20, 33, 50, 75, 110, 150, 200, 260 };

    static ulong Mix(ulong v)
    {
        unchecked { v ^= v >> 30; v *= 0xbf58476d1ce4e5b9UL; v ^= v >> 27; v *= 0x94d049bb133111ebUL; v ^= v >> 31; return v; }
    }
    static double U(ulong a, ulong b) => (Mix(a * 0x9E3779B97F4A7C15UL ^ Mix(b + 0x632BE59BD9B4E019UL)) >> 11) * (1.0 / 9007199254740992.0);

    /// <summary>Deterministic sample positions of a golden world; a third of them biased to land-rich latitudes 60S..75N.</summary>
    public static void Position(string name, int width, int length, int i, out int x, out int z)
    {
        ulong k = 1469598103934665603UL; // stable FNV-1a of the world name
        foreach (char c in name) { k ^= c; k *= 1099511628211UL; }
        x = (int)Math.Floor(U(k, (ulong)i * 2 + 1) * width);
        double fz = U(k, (ulong)i * 2 + 2);
        if (i % 3 == 0)
        {
            double lat = -60 + fz * 135;
            z = (int)Math.Floor(length / 2.0 - lat * ((length / 2.0 - 48) / 90.0));
        }
        else z = (int)Math.Floor(fz * length);
    }

    static List<RegionalGeologyCatalog> catalogs;
    static string rockSet;
    /// <summary>Geology rules 2 to 5 and 7 of this checkout's assets (from 4 on only with the rock set).</summary>
    public static List<RegionalGeologyCatalog> Catalogs(string root)
    {
        if (catalogs != null) return catalogs;
        string config = Path.Combine(root, "assets", "earth", "config");
        string grid = File.ReadAllText(Path.Combine(config, "geology-grids-v1.json"));
        var list = new List<RegionalGeologyCatalog>();
        foreach (int v in new[] { 2, 3 }) list.Add(new RegionalGeologyCatalog(grid, File.ReadAllText(Path.Combine(config, $"geology-rules-v{v}.json"))));
        string set = Environment.GetEnvironmentVariable("EARTH_ROCK_SET");
        if (string.IsNullOrEmpty(set))
            set = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VintagestoryData", "ModData", "earth", "ground", "global-rock-30s-1.egts");
        if (File.Exists(set))
        {
            rockSet = set;
            var map = new RockMap(Path.GetFileName(set), GroundTile.ReadAllFromFile(set));
            foreach (int v in new[] { 4, 5, 7 })
            {
                var c = new RegionalGeologyCatalog(grid, File.ReadAllText(Path.Combine(config, $"geology-rules-v{v}.json")));
                string unmapped = GeologyVersion.ReadsUnmappedRock(v) ? Path.GetFileName(UnmappedRock.Asset) : null;
                c.AttachRocks(map, unmapped == null ? null : new UnmappedRock(unmapped, File.ReadAllBytes(Path.Combine(config, unmapped))));
                list.Add(c);
            }
        }
        return catalogs = list;
    }

    static SortedDictionary<string, string> Geology(RealWorld w, TerrainModel model, string root)
    {
        var f = w.Fixture;
        var o = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var cats = Catalogs(root);
        var cat2 = cats[0];
        Span<int> bounds = stackalloc int[BedLayout.MaxBeds];
        int mapTop = w.Height - 1;
        // rules 2's reference surface (V2Golden)
        {
            var g2 = cat2.Generation;
            var rock = new RockWorld(cat2, model, f.Seed, f.ContactWidth);
            double cellBlocks = model.Geometry.BlocksPerDegreeZ * .5;
            var reference = new GeologyReference(model, f.Seed, cellBlocks, g2.DatumRadiusCells.Value, g2.StrataThicknessPerSeaLevel.Value, g2.DatumUndulation.Value, g2.ThicknessVariation.Value);
            using var hs = new Hasher(); using var hst = new Hasher();
            int regional = 0, blocks = 0;
            for (int i = 0; i < f.Count; i++)
            {
                Position(f.Name, w.Width, w.Length, i, out int x, out int z);
                var sample = rock.Sample(x, z, out _);
                hs.I(x); hs.I(z); hs.Sample(sample); hs.B(sample.Filled);
                if (!sample.HasRegionalBedrock) continue;
                var c = model.GetColumn(x, z);
                int top = Math.Min(Math.Min(Math.Clamp(c.Top, 1, w.Height - 2), c.IceBottom - 1), mapTop);
                if (top < 1) continue;
                regional++;
                reference.At(x, z, out double datum, out double thickness);
                hst.I(x); hst.I(z); hst.I(top); hst.D(datum); hst.D(thickness);
                int beds = ReferenceBeds.Boundaries(sample.Profile, datum, thickness, bounds), bed = 0;
                for (int y = top; y > 0; y--)
                {
                    bed = ReferenceBeds.BedAtHeight(y, bounds, beds, bed);
                    hst.S(cat2.Materials[sample.Profile.MaterialOf(bed)].Id); blocks++;
                }
            }
            o["v2reference.sample"] = hs.Done(); o["v2reference.strata"] = hst.Done();
            o["v2reference.regionalColumns"] = regional.ToString(); o["v2reference.strataBlocks"] = blocks.ToString();
        }
        // every rules version through the production sampler, beds, cover and deposit site (RockGolden)
        foreach (int version in new[] { 2, 3, 4, 5 })
        {
            string v = "v" + version + ".";
            var cat = cats.Find(c => c.Version == version);
            if (cat == null)
            {
                RealWorlds.Skip(11, f.Name + ": " + v + "geology value rows need a rock set (EARTH_ROCK_SET)");
                o[v + "all"] = "skipped: no rock set (EARTH_ROCK_SET)";
                continue;
            }
            var rock = new RockWorld(cat, model, f.Seed, f.ContactWidth);
            using var hs = new Hasher(); using var hst = new Hasher(); using var hr = new Hasher(); using var hc = new Hasher(); using var hd = new Hasher(); using var hsalt = new Hasher();
            int regional = 0, blocks = 0, covers = 0, lenses = 0, sites = 0;
            for (int i = 0; i < f.Count; i++)
            {
                Position(f.Name, w.Width, w.Length, i, out int x, out int z);
                var s = rock.Sample(x, z, out var original);
                hs.I(x); hs.I(z); hs.Sample(s); hs.B(s.Filled); hs.S(s.Source); hs.D(original.Lat); hs.D(original.Lon);
                var c = model.GetColumn(x, z);
                int heightmap = Math.Clamp(c.Top, 1, w.Height - 2);
                if (s.HasRegionalBedrock)
                {
                    // the strata pass: from below glacier ice down to y 1
                    int top = Math.Min(Math.Min(heightmap, c.IceBottom - 1), mapTop);
                    if (top >= 1)
                    {
                        regional++;
                        int beds = rock.Beds.Column(s.Profile, top, x, z, original.Lat, original.Lon, bounds), bed = 0;
                        hst.I(x); hst.I(z); hst.I(top);
                        for (int y = top; y > 0; y--)
                        {
                            bed = rock.Beds.Bed(y, top, bounds, beds, bed);
                            hst.S(cat.Materials[s.Profile.MaterialOf(bed)].Id); blocks++;
                        }
                        // the queries (RockQueries.RegionalRock) at fixed depths below the height map, each from bed 0
                        hr.I(x); hr.I(z);
                        foreach (int depth in Depths)
                        {
                            int y = heightmap - depth;
                            if (y < 1 || y > top) continue;
                            hr.I(depth); hr.S(cat.Materials[s.Profile.MaterialOf(rock.Beds.Bed(y, top, bounds, beds, 0))].Id);
                        }
                    }
                }
                // the sand and gravel cover's choice (CoverPass, without the blocks and the chunk's water)
                int kind = 0, cap = -1, thickness = 0;
                var layer = rock.Cover.At(s, x, z, heightmap);
                if (layer.Kind == SurfaceCover.Kind.Gravel) lenses++;
                if (layer.Kind != SurfaceCover.Kind.None && !(c.IceBottom <= c.Top || c.Water != WaterNone || c.Beach))
                {
                    cap = SurfaceCover.Below(layer.Kind, () => model.Data.SampleClimate(original.Lat, original.Lon).Precip);
                    kind = (int)layer.Kind; thickness = layer.Blocks; covers++;
                }
                hc.I(x); hc.I(z); hc.I(kind); hc.I(cap); hc.I(thickness);
                // clay and peat (DepositFilter) at every fourth position: the site reads five columns
                if (i % 4 == 0)
                {
                    var site = rock.Site(x, z, out _);
                    hd.I(x); hd.I(z); hd.D(SurfaceDeposits.ClayFactor(s, site)); hd.D(SurfaceDeposits.PeatFactor(s, site));
                    hd.D(site.Slope); hd.D(site.Wetness); hd.D(site.Temperature);
                    sites++;
                }
                // salt: the occurrence kernel and the decision for a surface and a buried bed
                var near = cat.SaltOccurrence(original.Lat, original.Lon);
                var centre = DepositSite.AtCentre(c);
                bool evidence = s.MappedSalt || near != null;
                hsalt.I(x); hsalt.I(z); hsalt.S(near?.Id ?? "-");
                hsalt.I((int)SurfaceDeposits.SaltDecision(s, centre, evidence, true)); hsalt.I((int)SurfaceDeposits.SaltDecision(s, centre, evidence, false));
            }
            o[v + "sample"] = hs.Done(); o[v + "strata"] = hst.Done(); o[v + "regionalRock"] = hr.Done(); o[v + "cover"] = hc.Done(); o[v + "deposits"] = hd.Done(); o[v + "salt"] = hsalt.Done();
            o[v + "regionalColumns"] = regional.ToString(); o[v + "strataBlocks"] = blocks.ToString(); o[v + "coverColumns"] = covers.ToString();
            o[v + "gravelLenses"] = lenses.ToString(); o[v + "depositSites"] = sites.ToString();
        }
        return o;
    }

    // ------------------------------------------------------------------------------------------------ lakes and the Tagus

    public static readonly (string Name, double Lat, double Lon, double Half)[] LakeWindows =
    {
        ("Lake Bolsena", 42.60, 11.93, 0.35), ("Lake Bracciano", 42.12, 12.23, 0.3), ("Lake Trasimeno", 43.13, 12.10, 0.3),
        ("Lake Geneva", 46.45, 6.55, 0.45), ("Lake Constance", 47.60, 9.40, 0.4), ("Lake Garda", 45.65, 10.68, 0.4), ("Lake Titicaca", -15.85, -69.40, 0.7),
    };

    static ulong Fnv(ulong h, long v) { unchecked { for (int k = 0; k < 8; k++) { h ^= (byte)(v >> (8 * k)); h *= 1099511628211UL; } } return h; }
    static ulong Fnv(ulong h, TerrainModel.Column c) => Fnv(Fnv(Fnv(Fnv(h, c.Top), c.Water), c.WaterTop), c.River ? 1 : 0);
    const ulong FnvStart = 14695981039346656037UL;

    static SortedDictionary<string, string> Lakes(TerrainModel m, EarthData data)
    {
        var o = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var geo = m.Geometry;
        o["lakeShores"] = m.LakeShores.ToString();
        foreach (var (name, lat, lon, half) in LakeWindows)
        {
            geo.FromGeo(lat + half, lon - half, out double x0, out double z0);
            geo.FromGeo(lat - half, lon + half, out double x1, out double z1);
            int w = (int)(x1 - x0), h = (int)(z1 - z0), step = 0, spills = 0, land = 0;
            ulong hash = FnvStart;
            var prev = new TerrainModel.Column[w];
            for (int j = 0; j < h; j++)
            {
                TerrainModel.Column left = default;
                for (int i = 0; i < w; i++)
                {
                    var c = m.GetColumn(x0 + i, z0 + j);
                    hash = Fnv(hash, c);
                    if (c.Water == WaterNone) land++;
                    foreach (var (n, has) in new[] { (left, i > 0), (prev[i], j > 0) })
                    {
                        if (!has) continue;
                        bool cd = c.Water == WaterNone, nd = n.Water == WaterNone;
                        if (cd && nd && Math.Abs(c.Top - n.Top) > step) step = Math.Abs(c.Top - n.Top);
                        else if (cd && (n.Water == WaterLake || n.Water == WaterSaltLake) && c.Top < n.WaterTop) spills++;
                        else if (nd && (c.Water == WaterLake || c.Water == WaterSaltLake) && n.Top < c.WaterTop) spills++;
                    }
                    prev[i] = left = c;
                }
            }
            string k = "lake." + name + ".";
            o[k + "step"] = step.ToString(); o[k + "spills"] = spills.ToString(); o[k + "dryColumns"] = land.ToString(); o[k + "columns"] = hash.ToString("X16");
        }
        // the upper Tagus estuary (decision 0013): the river's centre line runs down the estuary over small islands
        o["tagus.islandLayer"] = (m.Islands != null).ToString();
        if (m.Islands == null) return o;
        const double lat0 = 38.86, lat1 = 38.925, dLat = 0.002, lon0 = -9.03, lon1 = -8.98, dLon = 0.0005;
        int nLat = (int)Math.Round((lat1 - lat0) / dLat) + 1, nLon = (int)Math.Round((lon1 - lon0) / dLon) + 1;
        var isIsland = new bool[nLat, nLon];
        var cols = new TerrainModel.Column[nLat, nLon];
        ulong tagus = FnvStart;
        for (int a = 0; a < nLat; a++)
            for (int b = 0; b < nLon; b++)
            {
                geo.FromGeo(lat0 + a * dLat, lon0 + b * dLon, out double x, out double z);
                var c = cols[a, b] = m.GetColumn(x, z);
                tagus = Fnv(tagus, c);
                isIsland[a, b] = m.Islands.IsLand(c.Lat, c.Lon) && data.SampleTerrain(c.Lat, c.Lon, true).Ocean >= 0.5;
            }
        int island = 0, river = 0, water = 0, interior = 0, interiorRiver = 0, interiorWater = 0;
        for (int a = 0; a < nLat; a++)
            for (int b = 0; b < nLon; b++)
            {
                if (!isIsland[a, b]) continue;
                var c = cols[a, b];
                // the interior: an island sample whose four neighbours on the sample grid are island samples too
                bool inner = a > 0 && a < nLat - 1 && b > 0 && b < nLon - 1 && isIsland[a - 1, b] && isIsland[a + 1, b] && isIsland[a, b - 1] && isIsland[a, b + 1];
                bool wet = !c.River && c.Water != WaterNone;
                island++;
                if (c.River) river++;
                if (wet) water++;
                if (inner) { interior++; if (c.River) interiorRiver++; if (wet) interiorWater++; }
            }
        o["tagus.island"] = island.ToString(); o["tagus.river"] = river.ToString(); o["tagus.water"] = water.ToString();
        o["tagus.interior"] = interior.ToString(); o["tagus.interiorRiver"] = interiorRiver.ToString(); o["tagus.interiorWater"] = interiorWater.ToString();
        o["tagus.columns"] = tagus.ToString("X16");
        return o;
    }

    // ------------------------------------------------------------------------------------------------ terrain expansions

    static ulong FnvFields(ulong h, object a)
    {
        foreach (var f in a.GetType().GetFields())
        {
            object x = f.GetValue(a);
            h = Fnv(h, x switch { double d => BitConverter.DoubleToInt64Bits(d), float v => BitConverter.SingleToInt32Bits(v), bool b => b ? 1 : 0, int i => i, short s => s, byte y => y, long l => l, _ => x?.GetHashCode() ?? 0 });
        }
        return h;
    }

    /// <summary>The two sites TerrainExpansionTests expands: the pyramids of Giza and the Colosseum at their real coordinates.</summary>
    public static TerrainExpansion[] ExpansionSites(TerrainModel model)
    {
        var geo = model.Geometry;
        geo.FromGeo(29.9792, 31.1342, out var gizaX, out var gizaZ);
        geo.FromGeo(41.8902, 12.4922, out var romeX, out var romeZ);
        return new[] { new TerrainExpansion("giza", (int)Math.Round(gizaX), (int)Math.Round(gizaZ), 439, 1317, 8),
            new TerrainExpansion("colosseum", (int)Math.Round(romeX), (int)Math.Round(romeZ), 237, 711, 32) };
    }

    static SortedDictionary<string, string> Expansion(RealWorld w, TerrainModel model)
    {
        var o = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var rng = new Random(59171);
        ulong unmodified = FnvStart, expanded = FnvStart;
        for (int i = 0; i < 12000; i++)
        {
            double x = rng.NextDouble() * w.Width, z = rng.NextDouble() * w.Length;
            unmodified = Fnv(Fnv(Fnv(FnvFields(unmodified, model.GetColumnWithoutReservations(x, z)), model.ClimatePixel(x, z, 42, 1, 1)),
                BitConverter.DoubleToInt64Bits(model.ForestPotential(x, z))), BitConverter.DoubleToInt64Bits(model.ShrubPotential(x, z)));
        }
        int wet = 0;
        foreach (var e in ExpansionSites(model))
        {
            o["site." + e.Id] = $"{e.CenterX},{e.CenterZ}";
            for (int iz = -(int)e.OuterRadius - 16; iz <= e.OuterRadius + 16; iz += 13)
                for (int ix = -(int)e.OuterRadius - 16; ix <= e.OuterRadius + 16; ix += 13)
                {
                    var physical = model.GetColumnForExpansion(e, e.CenterX + ix, e.CenterZ + iz);
                    expanded = FnvFields(expanded, physical);
                    if (physical.Water != 0) wet++;
                }
        }
        o["unmodified"] = unmodified.ToString("X16"); o["expanded"] = expanded.ToString("X16"); o["expandedWet"] = wet.ToString();
        return o;
    }
}

/// <summary>SHA-256 over a stream of values (the geology goldens' hashes).</summary>
sealed class Hasher : IDisposable
{
    readonly IncrementalHash h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    readonly byte[] b = new byte[8];
    public void I(int v) { BitConverter.TryWriteBytes(b, v); h.AppendData(b, 0, 4); }
    public void D(double v) { BitConverter.TryWriteBytes(b, BitConverter.DoubleToInt64Bits(v)); h.AppendData(b, 0, 8); }
    public void S(string v) { var bytes = Encoding.UTF8.GetBytes(v ?? "\0"); I(bytes.Length); h.AppendData(bytes); }
    public void B(bool v) { b[0] = v ? (byte)1 : (byte)0; h.AppendData(b, 0, 1); }
    public void Sample(GeologySample s)
    {
        I(s.Lithology); I(s.Sediment); S(s.Profile.Id); S(s.Province); B(s.HasRegionalBedrock); B(s.OutsideEarth);
    }
    public string Done() => Convert.ToHexString(h.GetHashAndReset());
    public void Dispose() => h.Dispose();
}
