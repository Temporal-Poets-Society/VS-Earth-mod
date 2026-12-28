using EarthMap.Core;

/// <summary>
/// Ground rules 4 (the fix window's ground group, F8), each against rules 3 kept as it was:
/// - EA-0287: a bare shore where regional rock is mapped lays nothing and hands off; rules 4 marks the column so the game
///   turns the loose ground left on it into the rock beneath (EarthGround.Write);
/// - EA-0288: the category warp, the patches and the other noise run unbroken across ±180°, cut at the world's seam;
/// - EA-0259: the seamless read interpolates a log-coded field in its coded space, as the plain stack;
/// </summary>
static class Rules4Checks
{
    public static int Run(GroundColumns model)
    {
        int failures = 0;
        void Check(bool ok, string what) { if (!ok) { failures++; Console.WriteLine("FAIL rules 4: " + what); } }
        Check(GroundColumns.RulesVersion >= 4, "new worlds get ground rules 4 or later");

        // EA-0287: Gotland's rocky east coast (OSM rock), where regional geology maps the rock
        foreach (int rules in new[] { 3, 4 })
        {
            var place = new GroundPlace { Elevation = 2, Surface = GroundSurface.Beach, Shore = ShoreMaterialData.Rock, ShoreRules = 3, RegionalRock = true, GroundRules = rules };
            var s = model.At(57.45, 18.95, place);
            var col = new GroundColumn();
            model.Build(s, GroundSurface.Beach, col);
            Check(col.Count == 0 && col.HandOff, $"EA-0287 rules {rules}: a bare shore with regional rock lays no layers and hands off ({model.Describe(col)})");
            Check(col.RockBelowHandOff == (rules >= 4), $"EA-0287 rules {rules}: the loose ground left on it {(rules >= 4 ? "becomes" : "stays (frozen):")} the rock beneath");
            Check(col.Cap == (rules >= 4 ? GroundColumn.Max : 64), $"EA-0269 rules {rules}: the column's layer cap is {col.Cap}");
        }

        // EA-0287, the block rewrite: a chunk column of block ids 0-6 (air, soil, sand, granite, water, bauxite, kimberlite);
        // natural ground = soil, sand, granite; kimberlite and bauxite are rock the pass keeps. As EarthGround.Write: at the
        // hand-off, rules 4 turn the loose run left below the column's end into the rock beneath.
        {
            const int Air = 0, Soil = 1, Sand = 2, Granite = 3, Water = 4, Bauxite = 5, Kimberlite = 6, Top = 20;
            bool[] ground = { false, true, true, true, false, false, false }, rock = { false, false, false, true, false, true, true };
            int[] HandOff(GroundColumn col, params int[] below)
            {
                var ids = new int[Top + 1];
                for (int d = 0; d < col.Depth && Top - d >= 1; d++) ids[Top - d] = Granite; // the column's own layers
                int from = Top - col.Depth;
                for (int y = from, k = 0; y >= 1; y--, k++) ids[y] = k < below.Length ? below[k] : Granite;
                if (col.RockBelowHandOff) GroundColumn.RockOverLoose(from, y => ids[y], (y, id) => ids[y] = id, ground, rock);
                return ids;
            }
            var places = new (string Name, double Lat, double Lon, GroundSurface Surface)[]
            {
                ("Gotland rock shore", 57.45, 18.95, GroundSurface.Beach),
                ("Gotland inland", 57.50, 18.60, GroundSurface.Land), ("Öland inland", 56.70, 16.60, GroundSurface.Land),
                ("Estonian klint", 59.40, 25.50, GroundSurface.Land), ("Åland", 60.20, 19.95, GroundSurface.Land),
                ("Stockholm skerries", 59.40, 18.60, GroundSurface.Land),
            };
            bool shore = false, inland = false;
            foreach (var (name, la, lo, surface) in places)
                foreach (int rules in new[] { 3, 4 })
                {
                    var place = new GroundPlace { Elevation = 20, Surface = surface, Shore = surface == GroundSurface.Beach ? ShoreMaterialData.Rock : (byte)0,
                        ShoreRules = 3, RegionalRock = true, GroundRules = rules, HasTemperature = true, TMean = 6, TCold = -4 };
                    var col = new GroundColumn();
                    model.Build(model.At(la, lo, place), surface, col);
                    if (!col.HandOff || col.Depth >= Top - 6) continue;
                    if (col.Count == 0) shore |= rules == 4; else inland |= rules == 4;
                    int from = Top - col.Depth;
                    var ids = HandOff(col, Soil, Sand, Soil);
                    bool filled = ids[from] == Granite && ids[from - 1] == Granite && ids[from - 2] == Granite;
                    Check(filled == (rules >= 4), $"EA-0287 rules {rules} at {name} ({(col.Count == 0 ? "bare" : col.Count + " layers")}): vanilla's soil and sand below the hand-off {(rules >= 4 ? "become" : "stay (frozen):")} the granite beneath");
                    if (rules < 4) continue;
                    ids = HandOff(col, Soil, Sand, Water, Granite);
                    Check(ids[from] == Soil && ids[from - 1] == Sand, $"EA-0287 at {name}: a loose run ending on water stays");
                    ids = HandOff(col, Soil, Bauxite, Granite);
                    Check(ids[from] == Soil && ids[from - 1] == Bauxite, $"EA-0287 at {name}: a loose run on bauxite the pass keeps stays, and the bauxite too");
                    ids = HandOff(col, Kimberlite, Soil, Granite);
                    Check(ids[from] == Kimberlite && ids[from - 1] == Soil, $"EA-0287 at {name}: kimberlite at the hand-off is kept and stops the run, leaving what lies below it");
                    ids = HandOff(col, Soil, Air, Granite);
                    Check(ids[from] == Soil && ids[from - 1] == Air, $"EA-0287 at {name}: a run ending in a cave stays");
                }
            Check(shore && inland, $"EA-0287: the places give a bare shore column ({shore}) and a thin inland hand-off column ({inland})");
        }

        // EA-0269: layers of two materials in turn, then the basement to the world's bottom (material 99)
        {
            GroundColumn Column(int cap, int layers)
            {
                var c = new GroundColumn { Cap = cap };
                for (int i = 0; i < layers; i++) c.Add(i % 2, i + 1, i + 1, true);
                c.Add(99, int.MaxValue, double.PositiveInfinity, true);
                return c;
            }
            var frozen = Column(64, 70);
            Check(frozen.Count == 64 && frozen.Material[63] != 99 && frozen.End[63] == int.MaxValue && frozen.CapMerges == 0,
                "EA-0269 rules 3 (frozen): past 64 layers the 64th runs down to the world's bottom, uncounted");
            var wide = Column(GroundColumn.Max, 70);
            Check(wide.Count == 71 && wide.Material[70] == 99 && wide.Segments == 71 && wide.CapMerges == 0, "EA-0269 rules 4: 71 layers fit, the basement last");
            long before = GroundColumn.CapMergesInProcess;
            var full = Column(GroundColumn.Max, 140);
            Check(full.Count == GroundColumn.Max && full.Material[GroundColumn.Max - 1] == 99 && full.End[GroundColumn.Max - 1] == int.MaxValue
                && full.Segments == GroundColumn.Max && full.SegMaterial[GroundColumn.Max - 1] == 99 && full.SegEnd[GroundColumn.Max - 1] == int.MaxValue
                && full.CapMerges > 0 && GroundColumn.CapMergesInProcess - before == full.CapMerges,
                $"EA-0269 rules 4: past the cap a new layer takes the last slot, the basement stays last, and each merge is counted ({full.CapMerges})");
            for (int d = 0; d < 140; d++)
                if (full.MaterialAt(d) != d % 2 && d < GroundColumn.Max - 1) { Check(false, $"EA-0269 rules 4: block {d} keeps its own layer above the cap"); break; }
        }

        // EA-0288: the seam the noise is cut at is the world's
        Check(GroundTile.NoiseSeamLongitude == EarthLayout.SeamLon, "EA-0288: the ground's noise is cut at the world's seam (EarthLayout.SeamLon)");
        Check(Math.Abs(GroundTile.UnbrokenLongitude(-179.9) - 180.1) < 1e-9 && Math.Abs(GroundTile.UnbrokenLongitude(-169.26) - 190.74) < 1e-9,
            "EA-0288: west of the seam, longitude counts on from 180°");
        Check(GroundTile.UnbrokenLongitude(-169.25) == -169.25 && GroundTile.UnbrokenLongitude(179.9) == 179.9, "EA-0288: from the seam east, longitude is as it is");
        {
            var tile = model.Data.Tiles.Select(t => t.Tile).First(t => t.Step < 0.1);
            const double E = 179.9999, W = -179.9999;
            int n = 0, warp3 = 0, warp4 = 0, patch3 = 0, patch4 = 0, wrapped = 0;
            for (double lat = -65; lat <= 70; lat += 0.137)
            {
                n++;
                tile.Warp(lat, E, 1234, 4321, false, out double eLat3, out double eLon3);
                tile.Warp(lat, W, 1234, 4321, false, out double wLat3, out double wLon3);
                tile.Warp(lat, E, 1234, 4321, true, out double eLat4, out double eLon4);
                tile.Warp(lat, W, 1234, 4321, true, out double wLat4, out double wLon4);
                // the warp's offsets either side of ±180°: equal when the noise runs on
                if (Math.Abs((eLon3 - E) - (wLon3 - W)) < 1e-3 && Math.Abs(eLat3 - wLat3) < 1e-3) warp3++;
                double de = eLon4 - E, dw = wLon4 - W;
                de = de > 180 ? de - 360 : de < -180 ? de + 360 : de; dw = dw > 180 ? dw - 360 : dw < -180 ? dw + 360 : dw;
                if (Math.Abs(de - dw) < 1e-3 && Math.Abs(eLat4 - wLat4) < 1e-3) warp4++;
                if (eLon4 >= -180 && eLon4 < 180 && wLon4 >= -180 && wLon4 < 180) wrapped++;
                if (Patches.Unit(lat, E, 1234, 0.2, 7311, 7313, 7317) == Patches.Unit(lat, W, 1234, 0.2, 7311, 7313, 7317)) patch3++;
                if (Patches.Unit(lat, GroundTile.UnbrokenLongitude(E), 1234, 0.2, 7311, 7313, 7317) == Patches.Unit(lat, GroundTile.UnbrokenLongitude(W), 1234, 0.2, 7311, 7313, 7317)) patch4++;
            }
            Check(warp4 == n && wrapped == n, $"EA-0288 rules 4: the category warp runs on across ±180° ({warp4} of {n}) and lands inside -180..180 ({wrapped})");
            Check(warp3 < n / 10, $"EA-0288 rules 3 (frozen): the warp steps at ±180° ({warp3} of {n} alike)");
            Check(patch4 >= n * 95 / 100, $"EA-0288 rules 4: a patch runs on across ±180° ({patch4} of {n})");
            Check(patch3 < n * 3 / 4, $"EA-0288 rules 3 (frozen): patches are drawn apart at ±180° ({patch3} of {n} alike)");
        }
        {
            // the sample and the context give the noise its longitude by the world's rules
            var s3 = model.At(66.5, -179.95, new GroundPlace { Elevation = 50, Surface = GroundSurface.Land, RegionalRock = true, GroundRules = 3 });
            var s4 = model.At(66.5, -179.95, new GroundPlace { Elevation = 50, Surface = GroundSurface.Land, RegionalRock = true, GroundRules = 4 });
            Check(s3.NoiseLon == -179.95 && Math.Abs(s4.NoiseLon - 180.05) < 1e-9, $"EA-0288: Chukotka's noise longitude, rules 3 {s3.NoiseLon}, rules 4 {s4.NoiseLon}");
        }

        // EA-0259: one tile of a log-coded depth, cells 0 and 40 (0.1 per step: 0 m and e^4 - 1 = 53.6 m) side by side
        {
            byte[] head = System.Text.Encoding.UTF8.GetBytes("{\"name\":\"log\",\"west\":0,\"north\":1,\"step\":0.5,\"nx\":2,\"ny\":2,\"fields\":[{\"name\":\"q\",\"type\":\"u8\",\"nodata\":255,\"scale\":0.1,\"curve\":\"log1p\"}]}");
            var body = new MemoryStream();
            using (var z = new System.IO.Compression.ZLibStream(body, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true)) z.Write(new byte[] { 0, 40, 0, 40 });
            var file = System.Text.Encoding.ASCII.GetBytes("EGT1").Concat(BitConverter.GetBytes((uint)head.Length)).Concat(head).Concat(body.ToArray()).ToArray();
            var stack = new GroundData();
            stack.Add(GroundTile.ReadAll(file)[0], 10);
            double Read(GroundData d) => d.TryNumber("q", 0.75, 0.5, out double v, out _) ? v : double.NaN;
            double plain = Read(stack), rules3 = Read(stack.SeamlessWith(false, false)), rules4 = Read(stack.SeamlessWith(true, true));
            Check(Math.Abs(plain - (Math.Exp(2) - 1)) < 1e-9, $"EA-0259: the stack interpolates the coded values ({plain:0.###} m)");
            Check(Math.Abs(rules4 - plain) < 1e-9, $"EA-0259 rules 4: the seamless read is the stack's inside a tile ({rules4:0.###} m)");
            Check(Math.Abs(rules3 - (Math.Exp(4) - 1) / 2) < 1e-9, $"EA-0259 rules 3 (frozen): the seamless read averages metres ({rules3:0.###} m)");
            Check(ReferenceEquals(stack.Seamless, stack.SeamlessWith(false, false)) && ReferenceEquals(stack.SeamlessWith(true, true).Seamless, stack.Seamless),
                "EA-0259: one twin per reading, whichever twin asks");
            Check(ReferenceEquals(model.DataFor(3), model.Data.Seamless) && ReferenceEquals(model.DataFor(4), model.Data.SeamlessWith(true, true)) && ReferenceEquals(model.DataFor(2), model.Data),
                "rules 2 read the plain stack, rules 3 the seamless one, rules 4 the seamless one across ±180° in coded numbers");
        }
        return failures;
    }
}
