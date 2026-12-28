using System.IO.Compression;
using System.Text;
using EarthMap;
using EarthMap.Core;

/// <summary>EA-0449 (lake belt rules 1): a fresh lake of dry land has a belt of green round it, a pond as a great lake has, the same however the land is made; salt lakes, pans, lagoons and steep shores have none.
/// On outlines made here; the real lakes are in DataReadersTests.</summary>
static class LakeBeltChecks
{
    const int Unit = 4800, Dry = 60, Wet = 140;
    const double PerDegree = 1113.2, WaterY = 120, Level = 250;
    // a tile in Niger, far from any salt, and one in Western Australia's salt lakes
    const int NigerLat = 14, NigerLon = 5, SaltLat = -34, SaltLon = 118;

    /// <summary>A lake outlines file: by tile (south-west corner), the lakes' levels, flags and squares (blocks from the corner: west, south, east, north).</summary>
    static LakeOutlineData File(params (int Lat, int Lon, (double Level, byte Flags, double W, double S, double E, double N)[] Lakes)[] tiles)
    {
        var blocks = new SortedDictionary<int, byte[]>();
        foreach (var (lat, lon, lakes) in tiles)
        {
            var b = new List<byte>();
            void Varint(long v) { for (; v > 127; v >>= 7) b.Add((byte)(v & 127 | 128)); b.Add((byte)v); }
            void Zigzag(long v) => Varint(v << 1 ^ v >> 63);
            Varint(lakes.Length);
            foreach (var l in lakes)
            {
                Zigzag((long)Math.Round(l.Level * 10)); Varint(l.Flags); Varint(1); Varint(4);
                long x = 0, y = 0;
                foreach (var (px, py) in new[] { (l.W, l.S), (l.E, l.S), (l.E, l.N), (l.W, l.N) })
                {
                    long ux = Math.Clamp((long)Math.Round(px / PerDegree * Unit), 0, Unit), uy = Math.Clamp((long)Math.Round(py / PerDegree * Unit), 0, Unit);
                    Zigzag(ux - x); Zigzag(uy - y); (x, y) = (ux, uy);
                }
            }
            var ms = new MemoryStream();
            using (var z = new BrotliStream(ms, CompressionLevel.Optimal, true)) z.Write(b.ToArray());
            blocks[(lat + 90) * 360 + lon + 180] = ms.ToArray();
        }
        var file = new MemoryStream();
        using var w = new BinaryWriter(file);
        w.Write(Encoding.ASCII.GetBytes("EMLO"));
        foreach (int v in new[] { LakeOutlineData.FileVersion, Unit, 1, 360, 180 }) w.Write(v);
        for (int t = 0; t < 360 * 180; t++) w.Write((byte)(blocks.ContainsKey(t) ? 1 : 0));
        int at = (int)file.Length + 8 * blocks.Count;
        foreach (var b in blocks.Values) { w.Write(at); w.Write(b.Length); at += b.Length; }
        foreach (var b in blocks.Values) w.Write(b);
        w.Flush();
        return LakeOutlineData.Read(file.ToArray());
    }

    /// <summary>The water mask's lakes alone, for the model builder: no heights, rivers or streams.</summary>
    sealed class OnlyLakes : EarthModelBuilder.IGlo90Sources
    {
        public LakeOutlineData File;
        public FineElevation Fine(EarthParams p) => null;
        public bool DamHeights(EarthParams p, DamRemovalData dams) => false;
        public LakeOutlineData LakeOutlines(EarthParams p, int version) => File;
        public LakeOutlineData RiverOutlines(EarthParams p) => null;
        public StreamData Streams(EarthParams p) => null;
        public void Attached(EarthModelBuilder.Glo90Layer layer, TerrainModel model, EarthParams p) { }
    }

    /// <summary>A world has the belt by its rules number alone; every world made before has 0.</summary>
    static void Rules(string root, LakeOutlineData file, Action<bool, string> check)
    {
        var data = EarthData.LoadFromFolder(Path.Combine(root, "earthdata"), true);
        var p = RealWorlds.NewParams(root, data, new RealFixture { Name = "lake-belt", Kind = "flood", Seed = 1318 }).Params;
        check(p.LakeBeltRules == 0, "a world with the built-in heights, whose lakes are the grid's, has no lake belt rules");
        (p.FineElevation, p.LakeOutlines, p.CanalCutRules) = (FineElevation.Version, LakeOutlineData.FileVersion, 0);
        TerrainModel Made(int rules)
        {
            p.LakeBeltRules = rules;
            var m = p.BuildModel(data);
            EarthModelBuilder.Glo90(m, p, null, null, new OnlyLakes { File = file });
            return m;
        }
        check(Made(0) is { LakeBelt: null, LakeOutlines: not null } && Made(LakeBelt.RulesVersion).LakeBelt != null, "lake belt rules 0 leave the lakes without a belt, rules 1 give it");
    }

    /// <summary>(Rules 2) Seen from above the belt must not end in a line, nor a pond have a disc: its border goes far in and out, the soil changes in small patches, and by the water it is whole all the same.</summary>
    static void Ragged(LakeBelt two, LakeBelt one, Func<LakeBelt, double, double, double, int, int, double> at, Action<bool, string> check)
    {
        check(!one.Ragged && two.Ragged && LakeBelt.RulesVersion == 2, "lake belt rules 2 are the newest, rules 1 stay for their worlds");
        FloodEdge.Soil Soil(LakeBelt b, double east, double north)
        {
            double la = NigerLat + north / PerDegree, lo = NigerLon + east / PerDegree;
            return FloodEdge.OfBelt(b.SoilShare(500 + east, 900 - north, at(b, east, north, Dry, NigerLat, NigerLon)));
        }
        // a pond of four blocks: how far its soil reaches, by direction
        double[] Reach(LakeBelt b) => Enumerable.Range(0, 72).Select(i => i * Math.PI / 36).Select(a => (double)Enumerable.Range(2, 50).Where(r => Soil(b, 502 + r * Math.Cos(a), 202 + r * Math.Sin(a)) != FloodEdge.Soil.None).DefaultIfEmpty(0).Max()).ToArray();
        double Spread(double[] v) => Math.Sqrt(v.Select(x => (x - v.Average()) * (x - v.Average())).Average());
        double[] r1 = Reach(one), r2 = Reach(two);
        check(Spread(r2) > 1.6 * Spread(r1) && r2.Max() - r2.Min() > 14 && r2.Average() is > 20 and < 38, $"no disc round a pond: its green ends {r2.Min():0} to {r2.Max():0} blocks out (spread {Spread(r2):0.0}), with rules 1 {r1.Min():0} to {r1.Max():0} ({Spread(r1):0.0})");
        // the shore of the great lake: whole by the water, then all four soils side by side at one distance
        var rows = Enumerable.Range(0, 40).Select(off => Enumerable.Range(0, 190).Select(i => Soil(two, 300.5 + off, 105 + i)).ToArray()).ToArray();
        check(rows.Take(3).All(r => r.All(s => s == FloodEdge.Soil.Full)), "by the water the soil is whole everywhere");
        int most = rows.Max(r => r.Distinct().Count()); double changes = rows[18].Zip(rows[18].Skip(1)).Count(p => p.First != p.Second);
        check(most == 4 && changes > 12, $"the soils mix: up to {most} kinds at one distance from the water, {changes} changes along 190 blocks 18 blocks out");
        double step = 0;
        for (int e = 460; e < 550; e++) for (int n = 160; n < 250; n++) step = Math.Max(step, Math.Max(Math.Abs(at(two, e + 1, n, Dry, NigerLat, NigerLon) - at(two, e, n, Dry, NigerLat, NigerLon)), Math.Abs(at(two, e, n + 1, Dry, NigerLat, NigerLon) - at(two, e, n, Dry, NigerLat, NigerLon))));
        check(step < .25, $"the belt itself has no jumps: {step:0.00} from block to block at most");
        // the game's layers (blocklayers.json, 1.23.0-pre.5) lay normal grass from rain 0.33, sparse from 0.19, very sparse from 0.12
        check(FloodEdge.LayerRain(FloodEdge.Soil.Full) >= 1 && FloodEdge.LayerRain(FloodEdge.Soil.Poor) is >= .19 and < .33 && FloodEdge.LayerRain(FloodEdge.Soil.Barren) is >= .12 and < .19, "the grass thins out with the soil: sparse on poor, very sparse on barren soil");
    }

    public static void Run(string root, Action<bool, string> check)
    {
        var geo = new EarthGeometry { RingStart = 0, RingLength = 360 * PerDegree, Wraps = true, EquatorZ = 90 * PerDegree, BlocksPerDegreeZ = PerDegree, SeamLon0 = -169 };
        const byte Salt = LakeOutlineData.FlagSalt;
        // by their numbers in the tile: a great lake, a pond, a pond too small to show water, a salt pan, a lagoon and a lagoon a river runs through, and a lake that goes on into the next tile
        var file = File((NigerLat, NigerLon, new[] { (Level, (byte)0, 100.0, 100.0, 300.0, 300.0), (Level, (byte)0, 500, 200, 504, 204), (Level, (byte)0, 700, 200, 701, 201), (Level, Salt, 900, 200, 960, 260),
                (1.0, (byte)0, 200, 600, 260, 660), (1.0, (byte)0, 500, 600, 560, 660), (Level, (byte)0, 1050, 700, 2000, 800) }),
            (NigerLat, NigerLon + 1, new[] { (Level, (byte)0, 0.0, 700.0, 60.0, 800.0) }), (SaltLat, SaltLon, new[] { (Level, (byte)0, 440.0, 1100.0, 500.0, 1112.0) }));
        // rules 1, which the worlds made on 26 December 2026 keep; rules 2 below
        LakeBelt Made(Func<double, double, double> ground = null, LakeOutlineLayer of1318 = null, LakeOutlineData lakes = null, int rules = 1) => new(new LakeOutlineLayer(lakes ?? file, geo), (tile, lake) => lake == 5 ? 3 : 0, of1318, Works1318Data.Lake,
            ground ?? ((_, _) => WaterY), _ => WaterY, SaltLands.Load(), 7, rules);
        var belt = Made();
        // a place by its blocks from the tile's south-west corner
        double At(LakeBelt b, double east, double north, double rain = Dry, int lat = NigerLat, int lon = NigerLon)
        {
            double la = lat + north / PerDegree, lo = lon + east / PerDegree;
            geo.FromGeo(la, lo, out double x, out double z);
            return b.At(x, z, la, lo, rain, Wet);
        }
        double[] Along(LakeBelt b, double off) => Enumerable.Range(0, 190).Select(i => At(b, 300 + off, 105 + i)).ToArray();
        check(Along(belt, .5).Min() > .999 && Along(belt, 4).Average() > .97, "a lake's shore is green");
        double mid = Along(belt, 18).Average(), far = Along(belt, 30).Average();
        check(mid is > .35 and < .65 && far < .08 && Along(belt, 36.1).Max() == 0, $"the belt thins out: {mid:0.00} of it 18 blocks from the water, {far:0.00} at 30, none from 36");
        var line = Along(belt, 18);
        check(line.Min() < .3 && line.Max() > .7, $"its border wanders: from {line.Min():0.00} to {line.Max():0.00} along a straight shore");
        check(At(belt, 200, 200) == 1 && At(belt, 502, 206) > .99 && At(belt, 502, 210) > .8, "a pond of four blocks has the same belt, and the water itself counts as green");
        check(At(belt, 703, 200.5) == 0, "no belt round a pond too small to show water");
        check(At(belt, 963, 230) == 0 && At(belt, 263, 630) == 0 && At(belt, 563, 630) > .9, "none by a salt pan or a lagoon, one where a river runs through at the sea's level");
        check(At(belt, 503, 1106, Dry, SaltLat, SaltLon) == 0 && SaltLands.Load().Share(SaltLat + 1106 / PerDegree, SaltLon + 503 / PerDegree) == 1, "none among Western Australia's salt lakes, whatever the outlines call this one");
        check(At(belt, 303, 200, Wet) == 0 && At(belt, 303, 200, 20) == 0 && At(belt, 303, 200, 120) is > .3 and < .7 && At(belt, 303, 200, 100) > .99, "none in the driest deserts and where it rains enough");
        // a shore 18 blocks up is as far as 30 more from the water
        check(At(Made((_, _) => WaterY + 18), 303, 200) < .1 && At(Made((_, _) => WaterY + 3), 303, 200) > .99, "the belt climbs a bank, not a steep shore");

        // one lake in two tiles: the same from both sides of their border
        double seam = 0, step = 0;
        for (double north = 660; north < 840; north += .5)
        {
            double border = NigerLon + 1, la = NigerLat + north / PerDegree;
            geo.FromGeo(la, border, out double x, out double z);
            seam = Math.Max(seam, Math.Abs(belt.At(x, z, la, border - 1e-9, Dry, Wet) - belt.At(x, z, la, border + 1e-9, Dry, Wet)));
        }
        check(seam < 1e-4 && At(belt, PerDegree - 3, 810) > .8 && At(belt, PerDegree + 3, 810) > .8, $"the same from both sides of a tile's border ({seam:0.0E+0} apart at most)");

        // in land without soil the belt's soil thins out into the sand, not from grass to sand in one block (seen by Lake Fitri, 26 December 2026)
        var bands = Enumerable.Range(0, 190).Select(i => Enumerable.Range(0, 40).Select(off => FloodEdge.OfBelt(At(belt, 300.5 + off, 105 + i))).ToArray()).ToArray();
        double Wide(FloodEdge.Soil soil) => bands.Average(b => (double)b.Count(v => v == soil));
        bool gentle = bands.All(b => b.Zip(b.Skip(1)).All(p => Math.Abs((int)p.First - (int)p.Second) <= 1));
        check(bands.All(b => b[0] == FloodEdge.Soil.Full && b[39] == FloodEdge.Soil.None) && Wide(FloodEdge.Soil.Full) is > 9 and < 16 && Wide(FloodEdge.Soil.Poor) > 5 && Wide(FloodEdge.Soil.Barren) > 3 && gentle,
            $"soil thins out round a lake: {Wide(FloodEdge.Soil.Full):0.0} blocks whole, {Wide(FloodEdge.Soil.Poor):0.0} poor, {Wide(FloodEdge.Soil.Barren):0.0} barren, then none, and no step left out");

        // two lakes at different heights with a slope between them, and a salt pan beside a lake: no jump from block to block
        var pair = File((NigerLat, NigerLon, new[] { (Level, (byte)0, 100.0, 100.0, 140.0, 140.0), (Level + 40, (byte)0, 170, 100, 210, 140), (Level, Salt, 100, 150, 140, 190) }));
        LakeBelt two = new(new LakeOutlineLayer(pair, geo), (_, _) => 0, null, Works1318Data.Lake, (_, _) => WaterY + 5, level => level > Level ? WaterY + 8 : WaterY, SaltLands.Load(), 7, 1);
        foreach (var (b, x0, x1, y0, y1) in new[] { (two, 60, 250, 60, 230), (belt, 60, 340, 60, 340), (belt, 460, 540, 160, 240) })
            for (int e = x0; e < x1; e++) for (int n = y0; n < y1; n++)
                step = Math.Max(step, Math.Max(Math.Abs(At(b, e + 1, n) - At(b, e, n)), Math.Abs(At(b, e, n + 1) - At(b, e, n))));
        check(step < .2, $"no jumps: from block to block the green changes by {step:0.00} at most");

        // the same answers whichever place is asked first
        var places = Enumerable.Range(0, 4000).Select(i => (E: i * 37 % 1200 - 40.0, N: i * 91 % 900)).ToArray();
        var first = places.Select(p => At(belt, p.E, p.N)).ToArray();
        var other = Made();
        check(first.Any(v => v is > 0 and < 1) && places.Reverse().Select(p => At(other, p.E, p.N)).Reverse().SequenceEqual(first), "the belt does not depend on the order of the questions");

        // a lake of 1318 that is dry today, and the works' other pieces
        var works = File((NigerLat, NigerLon, new[] { (Level, Works1318Data.Lake, 700.0, 900.0, 760.0, 960.0), (0.0, Works1318Data.Land, 900, 900, 960, 960) }));
        var with1318 = Made(of1318: new LakeOutlineLayer(works, geo));
        check(At(belt, 763, 930) == 0 && At(with1318, 763, 930) > .9 && At(with1318, 963, 930) == 0, "a lake of 1318 has its belt, land in place of a lake of today has none");

        Rules(root, file, check);
        Ragged(Made(rules: 2), belt, At, check);

        // the grid of salt lands: written wrongly it is refused
        bool Throws(byte[] b) { try { SaltLands.Read(b); return false; } catch (InvalidDataException) { return true; } }
        var bits = new MemoryStream(); using (var z = new BrotliStream(bits, CompressionLevel.Optimal, true)) z.Write(new byte[360 * 180 / 8 - 1]);
        check(Throws(Head(1, 1, 360, 180, 90, bits.ToArray())) && Throws(Head(2, 1, 360, 180, 90, bits.ToArray())), "a grid of salt lands cut short or of another version is refused");
        byte[] Head(int version, int perDegree, int cols, int rows, int north, byte[] body)
            => Encoding.ASCII.GetBytes("EMSL").Concat(new[] { version, perDegree, cols, rows, north }.SelectMany(BitConverter.GetBytes)).Concat(body).ToArray();
        // known ground: Tuz's and the Lake Eyre basin's salt, and none by Lake Debo, Lake Victoria and Riga
        var salt = SaltLands.Load();
        check(new[] { (38.75, 33.35), (-28.4, 137.3), (33.7, 8.4), (-20.2, -67.5), (41.1, -112.6) }.All(p => salt.Share(p.Item1, p.Item2) == 1)
            && new[] { (15.3, -4.1), (-1.0, 33.0), (56.95, 24.1), (16.2, -15.85) }.All(p => salt.Share(p.Item1, p.Item2) == 0), "salt lands: Tuz, Eyre, Chott el Djerid, Uyuni and the Great Salt Lake, not Debo, Victoria, Riga and Guiers");
    }
}
