using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using EarthMap;
using EarthMap.Core;
using EarthMap.Probing;

namespace EarthRuler;

/// <summary>The volcano ruler: catalogues, ecology, plans, interiors and ring-dyke witnesses, hashed in a fixed order.</summary>
public static class Volcano
{
    public const int Version = 2;

    static readonly int[] DenseSet =
    {
        223030, // Nyiragongo
        332010, // Kilauea
        344100, // Masaya
        390020, // Erebus
        211060, // Etna
        211020, // Vesuvius
        273083, // Pinatubo
        358041, // Chaiten
        241070, // Taupo
        390030, // Deception Island
        358070, // Burney, Monte
        332020, // Mauna Loa
    };

    public static int Run(string mod, string store, EarthParams p, string outFile)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile)));
        var sources = new ProbeSources(mod, store);
        TerrainModel model;
        try { model = sources.Build(p); }
        catch (Exception e) when (sources.Failures.Count > 0) { throw new ProbeDataMissing(sources.Failures.First() + " (then " + e.GetType().Name + ")"); }
        void Healthy()
        {
            if (sources.Failures.Count > 0) throw new ProbeDataMissing(sources.Failures.First());
            Probe.Live(model, p).Healthy();
        }
        Healthy();
        var activity = new Dictionary<string, long>(StringComparer.Ordinal);
        var census = new Census();
        List<string> lines;
        try { lines = Measure(p, model, activity, census); }
        catch (Failure e)
        {
            Healthy();
            Console.WriteLine("FAIL volcano ruler: " + e.Message);
            return 1;
        }
        Healthy();
        lines.Add("activity " + string.Join(" ", activity.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value)));
        int Fail(string missing)
        {
            Console.WriteLine("FAIL volcano ruler: no activity " + missing + " (a measurement that measured nothing)");
            return 1;
        }
        if (activity.GetValueOrDefault("plans") <= 0) return Fail("plans (no body planned)");
        if (activity.GetValueOrDefault("lake") <= 0) return Fail("lake (no plan with Lake)");
        bool dense = model.MetresPerBlock <= 50;
        var missing = census.Zeros(dense);
        if (missing.Count > 0) return Fail(string.Join(", ", missing));
        if (dense && activity.GetValueOrDefault("ringWitness") <= 0) return Fail("ringWitness (no ring-dyke witness)");
        var read = sources.Read;
        string text = string.Join("\n", read.Select(r => r.Path + " " + r.Sha256));
        lines.Add("inputs " + read.Count + " " + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))));
        File.WriteAllText(outFile, string.Join("\n", lines) + "\n");
        File.WriteAllLines(outFile + ".sources", read.Select(r => "read " + r.Path + " " + r.Sha256));
        Console.WriteLine($"{Program.Sha(outFile)} {outFile} ({sw.ElapsedMilliseconds} ms)");
        return 0;
    }

    sealed class Failure : Exception
    {
        public Failure(string message, Exception inner = null) : base(message, inner) { }
    }

    sealed class Digest
    {
        readonly IncrementalHash h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        readonly byte[] b8 = new byte[8];
        readonly Digest parent;
        public long Values;
        public Digest(Digest parent = null) { this.parent = parent; }
        public void D(double v) { BitConverter.TryWriteBytes(b8, BitConverter.DoubleToInt64Bits(v)); h.AppendData(b8); Values++; parent?.D(v); }
        public void I(long v) { BitConverter.TryWriteBytes(b8, v); h.AppendData(b8); Values++; parent?.I(v); }
        public void S(string s)
        {
            var b = Encoding.UTF8.GetBytes(s ?? "\0null");
            I(b.Length);
            h.AppendData(b);
            parent?.StringBytes(b);
        }
        void StringBytes(byte[] b) { h.AppendData(b); parent?.StringBytes(b); }
        public string Done() => Convert.ToHexString(h.GetHashAndReset()).ToLowerInvariant();
    }

    static string Line(string name, Digest d)
    {
        long count = d.Values;
        return $"{name} {count} {d.Done()}";
    }

    /// <summary>Read metadata rather than letting the compiler copy the candidate's constant into the ruler.</summary>
    static object Const(Type t, string name) =>
        (t.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static) ?? throw new MissingFieldException(t.FullName, name)).GetRawConstantValue();

    /// <summary>VolcanoInterior's ring taper. The build under test must have the constant RingTaper, equal to the pinned
    /// 0.08: a missing constant or another value fails, on every candidate (EA-0315 took out the audited ancestor's literal).</summary>
    static double RingTaper()
    {
        if (ringTaper is double known) return known;
        var f = typeof(VolcanoInterior).GetField("RingTaper", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new Failure("VolcanoInterior.RingTaper is missing from the build under test");
        double value = Convert.ToDouble(f.GetRawConstantValue(), CultureInfo.InvariantCulture);
        if (BitConverter.DoubleToInt64Bits(value) != BitConverter.DoubleToInt64Bits(PinnedRingTaper))
            throw new Failure($"VolcanoInterior.RingTaper is {value.ToString("R", CultureInfo.InvariantCulture)}, not the pinned {PinnedRingTaper.ToString("R", CultureInfo.InvariantCulture)}");
        Console.WriteLine($"ring taper: the candidate's constant RingTaper {value.ToString("R", CultureInfo.InvariantCulture)}");
        ringTaper = value;
        return value;
    }
    static double? ringTaper;
    const double PinnedRingTaper = 0.08;

    static readonly string[] PeakFields = { "Name", "Lat", "Lon", "Height", "Radius" };
    static readonly string[] LakeFields = { "Number", "Name", "Lat", "Lon", "RadiusM", "CraterRadiusM", "CraterDepthM", "SearchM" };

    sealed class CatalogueDump
    {
        public int Rows;
        public string Sha;
    }

    static CatalogueDump Peaks(Assembly a)
    {
        var t = a.GetType("EarthMap.Core.HoloceneCones", throwOnError: true);
        var rows = (IList)t.GetField("Peaks", BindingFlags.Public | BindingFlags.Static).GetValue(null);
        return Catalogue("HoloceneCones.Peaks", rows, PeakFields);
    }

    static CatalogueDump Lakes(Assembly a)
    {
        var t = a.GetType("EarthMap.Core.Geothermal", throwOnError: true);
        var rows = (IList)t.GetField("LavaLakes", BindingFlags.Public | BindingFlags.Static).GetValue(null);
        return Catalogue("Geothermal.LavaLakes", rows, LakeFields);
    }

    static CatalogueDump Catalogue(string table, IList rows, string[] fields)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms, new UTF8Encoding(false));
        WriteString(w, table);
        w.Write(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            foreach (string f in fields)
            {
                object v = row == null ? null : row.GetType().GetField(f, BindingFlags.Public | BindingFlags.Instance)?.GetValue(row);
                switch (v)
                {
                    case string s: WriteString(w, s); break;
                    case double d: w.Write(BitConverter.DoubleToInt64Bits(d)); break;
                    case int n: w.Write(n); break;
                    case null:
                        if (row == null) throw new InvalidDataException($"{table}: row {i} is null");
                        WriteString(w, null);
                        break;
                    default: throw new InvalidDataException($"{table}: field {f} is a {v.GetType().Name}, not a string, double or int");
                }
            }
        }
        w.Flush();
        return new CatalogueDump { Rows = rows.Count, Sha = Convert.ToHexString(SHA256.HashData(ms.ToArray())).ToLowerInvariant() };
    }

    static void WriteString(BinaryWriter w, string s)
    {
        if (s == null) { w.Write(-1); return; }
        var b = Encoding.UTF8.GetBytes(s);
        w.Write(b.Length);
        w.Write(b);
    }

    /// <summary>Every public instance field and parameterless property, by name, ordinal.</summary>
    static void Members(Digest d, object o)
    {
        var t = o.GetType();
        var members = new List<(string, Func<object>)>();
        foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Instance)) members.Add((f.Name, () => f.GetValue(o)));
        foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            if (p.GetIndexParameters().Length == 0 && p.CanRead) members.Add((p.Name, () => p.GetValue(o)));
        foreach (var (name, get) in members.OrderBy(m => m.Item1, StringComparer.Ordinal))
        {
            d.S(name);
            Value(d, get());
        }
    }

    static void Value(Digest d, object v)
    {
        switch (v)
        {
            case null: d.S(null); break;
            case double x: d.D(x); break;
            case float x: d.D(x); break;
            case int x: d.I(x); break;
            case long x: d.I(x); break;
            case bool x: d.I(x ? 1 : 0); break;
            case string x: d.S(x); break;
            case Enum x: d.I(Convert.ToInt64(x)); break;
            case Geothermal.Volcano x: d.I(x.Number); break;
            case VolcanoPlan: break;
            case VolcanoInterior x: Members(d, x); break;
            case VolcanoInterior.Dyke x: Members(d, x); break;
            case IEnumerable x: int n = 0; foreach (var e in x) { Value(d, e); n++; } d.I(n); break;
            default: Members(d, v); break;
        }
    }

    /// <summary>The branch census. Coarser than 1:50 (no dense tier) it does not require Sill and Dyke, which need 1:50 or
    /// finer, nor Cumulate: there no chamber is large enough in blocks for a core below half its lower semi-axis.</summary>
    public sealed class Census
    {
        public readonly long[] Parts = new long[Enum.GetValues<VolcanoInterior.Part>().Length];
        public long LayerNone, LayerFlow, LayerAsh;
        public readonly Dictionary<string, long> Flags = new();
        public void Flag(string name, bool on) { string k = name + (on ? "" : " (not)"); Flags[k] = Flags.GetValueOrDefault(k) + 1; }
        public List<string> Zeros(bool full)
        {
            var z = new List<string>();
            foreach (var p in Enum.GetValues<VolcanoInterior.Part>())
                if (p != VolcanoInterior.Part.None && Parts[(int)p] == 0 &&
                    (full || (p != VolcanoInterior.Part.Sill && p != VolcanoInterior.Part.Dyke && p != VolcanoInterior.Part.Cumulate))) z.Add("At's " + p);
            if (LayerNone == 0) z.Add("Layer -1");
            if (LayerFlow == 0) z.Add("Layer 0");
            if (LayerAsh == 0) z.Add("Layer 1");
            foreach (string f in new[] { "crater", "lake", "submarine", "edifice", "sill", "ring", "dykes", "active",
                "landform Composite", "landform Shield", "landform Caldera", "magma Basaltic", "magma Intermediate", "magma Silicic" })
            {
                if (!full && (f == "sill" || f == "ring" || f == "dykes")) continue;
                if (Flags.GetValueOrDefault(f) == 0) z.Add(f);
                if (!f.StartsWith("landform") && !f.StartsWith("magma") && Flags.GetValueOrDefault(f + " (not)") == 0) z.Add(f + " (not)");
            }
            return z;
        }
    }

    static void Flags(Census c, VolcanoPlan p)
    {
        var i = p.Interior;
        var v = p.Volcano;
        c.Flag("crater", p.Crater); c.Flag("lake", p.Lake); c.Flag("submarine", p.Submarine); c.Flag("edifice", i.Edifice);
        c.Flag("sill", i.Sill); c.Flag("ring", i.Ring); c.Flag("dykes", i.Dykes.Count > 0); c.Flag("active", v.Active);
        c.Flag("landform " + v.Form, true); c.Flag("magma " + v.MagmaFamily, true);
    }

    static void Columns(Digest d, Census c, VolcanoPlan p, TerrainModel m, int x, int z, int yStride, bool layer, bool at)
    {
        var i = p.Interior;
        double dist = p.Dist(x, z);
        d.I(p.CraterSurface(x, z)); d.I(p.SeenSurface(x, z)); d.I(p.AshDepth(x, z, dist));
        d.I(p.InCrater(x, z) ? 1 : 0); d.I(p.InLake(dist) ? 1 : 0); d.I(p.LakeRim(dist) ? 1 : 0);
        var col = i.Prepare(x, z);
        Members(d, col);
        int top = m.GetColumn(x, z).Top;
        d.I(top);
        if (layer)
        {
            int under = i.Layer(col, i.BaseY);
            d.I(under);
            if (under < 0) c.LayerNone++;
        }
        if (layer && !double.IsNaN(col.Profile))
            for (int y = Math.Max(1, i.BaseY + 1); y <= top; y += yStride)
            {
                int l = i.Layer(col, y);
                d.I(l);
                if (l < 0) c.LayerNone++; else if (l == 0) c.LayerFlow++; else c.LayerAsh++;
            }
        if (at && col.Any)
            for (int y = Math.Max(1, i.Bottom); y <= Math.Max(top, i.ConduitTop); y += yStride)
            {
                var part = i.At(col, y, top);
                d.I((int)part);
                c.Parts[(int)part]++;
            }
    }

    static double Radius(double height) => Math.Clamp(height / .3, 2000, 20000);

    static List<string> Measure(EarthParams p, TerrainModel model, Dictionary<string, long> activity, Census census)
    {
        var lines = new List<string> { "volcano " + Version };
        var assembly = typeof(Geothermal).Assembly;
        var peakDump = Peaks(assembly);
        var lakeDump = Lakes(assembly);
        lines.Add($"catalogue-peaks {peakDump.Rows} {peakDump.Sha}");
        lines.Add($"catalogue-lakes {lakeDump.Rows} {lakeDump.Sha}");

        var bodies = Geothermal.Bodies.ToArray();
        var d = new Digest();
        foreach (var v in bodies) { d.I(v.Number); Members(d, v); }
        lines.Add(Line("bodies", d));

        d = new Digest();
        foreach (var v in bodies)
        {
            d.I(v.Number);
            for (int iy = 0; iy < 21; iy++)
                for (int ix = 0; ix < 21; ix++)
                    Value(d, Geothermal.Activity(v.Lat - .5 + iy * .05, v.Lon - .5 + ix * .05));
        }
        lines.Add(Line("activity-sites", d));

        // Activity takes its heat from every volcano site, uncertain ones and those without a body included (16.6: "within
        // 0.5 degrees of every site"); springs give none. Every site the catalogue holds, in its row order, or a failure.
        d = new Digest();
        int volcanoSites = 0;
        foreach (var s in Geothermal.VolcanoesBetween(-90, 90))
        {
            volcanoSites++;
            d.D(s.Lat); d.D(s.Lon); d.I((int)s.Kind);
            for (int iy = 0; iy < 21; iy++)
                for (int ix = 0; ix < 21; ix++)
                    Value(d, Geothermal.Activity(s.Lat - .5 + iy * .05, s.Lon - .5 + ix * .05));
        }
        if (volcanoSites == 0 || volcanoSites != Geothermal.VolcanoCount)
            throw new Failure($"activity around the volcano sites: {volcanoSites} sites enumerated, the catalogue holds {Geothermal.VolcanoCount}");
        lines.Add(Line("activity-volcano-sites", d));

        d = new Digest();
        for (int lat = -89; lat <= 89; lat++)
            for (int lon = -180; lon < 180; lon++)
                Value(d, Geothermal.Activity(lat, lon));
        lines.Add(Line("activity-world", d));

        d = new Digest();
        for (int lat = -90; lat < 90; lat++)
        {
            var sites = Geothermal.SpringsBetween(lat, lat + 1).ToArray();
            d.I(lat); d.I(sites.Length);
            foreach (var s in sites) { d.D(s.Lat); d.D(s.Lon); Value(d, s.Kind); }
        }
        lines.Add(Line("springs", d));

        d = new Digest();
        for (int row = -90; row < 90; row++)
        {
            double lat = row + .5;
            d.I(row);
            int count = 0;
            foreach (var peak in HoloceneCones.Near(lat))
            {
                d.S(peak.Name); d.D(peak.Lat); d.D(peak.Lon); d.D(peak.Height); d.D(peak.Radius);
                count++;
            }
            d.I(count);
        }
        lines.Add(Line("cones-near", d));

        double metresPerDegree = Convert.ToDouble(Const(typeof(Geo), "MetresPerDegree"));
        d = new Digest();
        foreach (var peak in HoloceneCones.Peaks)
        {
            double radius = Radius(peak.Height);
            foreach (double offset in new[] { 0.0, .35, .7, .85, 1.0 })
                for (int direction = 0; direction < 8; direction++)
                {
                    double a = direction * Math.PI / 4;
                    double distance = offset * radius;
                    double lat = peak.Lat + Math.Sin(a) * distance / metresPerDegree;
                    double lon = peak.Lon + Math.Cos(a) * distance / (metresPerDegree * Math.Cos(lat * Math.PI / 180));
                    d.S(peak.Name); d.D(offset); d.I(direction); d.D(lat); d.D(lon);
                    for (int e = 55; e <= 110; e += 5)
                    {
                        double elevation = peak.Height * (e / 100.0);
                        d.D(elevation);
                        d.D(MountainEcology.LooseVolcanicGround(lat, lon, elevation));
                        foreach (bool shrub in new[] { false, true })
                            foreach (bool wet in new[] { false, true })
                                d.D(MountainEcology.PlantingSuitability(lat, lon, elevation, 12, 600, shrub, wet, 0));
                    }
                }
        }
        lines.Add(Line("cones-ground", d));

        d = new Digest();
        foreach (var place in LevelA.Places)
        {
            var peaks = HoloceneCones.Peaks.Where(peak =>
            {
                double dy = peak.Lat - place.Lat;
                double dx = Geo.Wrap180(peak.Lon - place.Lon);
                return dx * dx + dy * dy <= 4;
            }).ToArray();
            d.S(place.Name); d.I(peaks.Length);
            foreach (var peak in peaks)
            {
                d.S(peak.Name);
                double radius = Radius(peak.Height);
                model.Geometry.FromGeo(peak.Lat, peak.Lon, out var cx, out var cz);
                double step = Math.Max(1, radius / 4 / model.MetresPerBlock);
                d.D(cx); d.D(cz); d.D(step);
                for (int gx = -4; gx <= 4; gx++)
                    for (int gz = -4; gz <= 4; gz++)
                    {
                        double x = cx + gx * step, z = cz + gz * step;
                        d.D(x); d.D(z);
                        foreach (int v in new[] { 0, 128, 255 }) d.I(model.ForestMapValue(x, z, v));
                        d.D(model.ShrubPotential(x, z));
                    }
            }
        }
        lines.Add(Line("cones-maps", d));

        d = new Digest();
        foreach (var form in Enum.GetValues<Geothermal.Landform>())
        {
            d.S(form.ToString());
            Value(d, VolcanoPlan.MaxReach(model.MetresPerBlock, form));
        }
        Value(d, VolcanoPlan.MaxReach(model.MetresPerBlock));
        lines.Add(Line("maxreach", d));

        double hotZone = Convert.ToDouble(Const(typeof(VolcanoInterior), "HotZone"));
        double ringTaper = RingTaper();
        double dykeCover = Convert.ToDouble(Const(typeof(VolcanoInterior), "DykeCover"));
        var allPlans = new Digest();
        var bodyDigests = bodies.ToDictionary(v => v.Number, v => new Digest(allPlans));
        var planned = new Dictionary<int, VolcanoPlan>();
        VolcanoPlan Plan(Geothermal.Volcano v)
        {
            try { return (VolcanoPlan)Binders.Construct(typeof(VolcanoPlan),
                new object[] { v, model.Geometry, model.Vertical, new System.Func<double, double, TerrainModel.Column>(model.GetColumn), model.MetresPerBlock }); }
            catch (Exception e) { throw new Failure($"body {v.Number} ({v.Name}) plan threw {e.GetType().Name}: {e.Message}", e); }
        }
        foreach (var v in bodies)
        {
            var body = bodyDigests[v.Number];
            body.I(v.Number);
            var plan = Plan(v);
            planned.Add(v.Number, plan);
            Members(body, plan);
            Flags(census, plan);
            for (int gx = 0; gx < 8; gx++)
                for (int gz = 0; gz < 8; gz++)
                {
                    int x = plan.VentX + (int)Math.Round(-plan.Reach + (gx + .5) * plan.Reach / 4);
                    int z = plan.VentZ + (int)Math.Round(-plan.Reach + (gz + .5) * plan.Reach / 4);
                    Columns(body, census, plan, model, x, z, 8, true, true);
                }
            // the vent's own column at every y: the conduit and the chamber's axis, which the grid's every 8th y passes over
            Columns(body, census, plan, model, plan.VentX, plan.VentZ, 1, false, true);
        }

        if (model.MetresPerBlock <= 50)
        {
            allPlans.I(-25);
            foreach (int number in DenseSet)
            {
                var v = bodies.First(b => b.Number == number);
                var body = bodyDigests[number];
                var plan = Plan(v);
                planned[number] = plan;
                var it = plan.Interior;
                body.I(number);
                int r = (int)Math.Ceiling(Math.Max(plan.CraterReach + 3, plan.AshR + 1));
                int s = r > 200 ? 2 : 1;
                for (int x = plan.VentX - r; x <= plan.VentX + r; x += s)
                    for (int z = plan.VentZ - r; z <= plan.VentZ + r; z += s)
                        Columns(body, census, plan, model, x, z, int.MaxValue, false, false);
                double any = Math.Max(it.A * 1.13 + hotZone + 1, Math.Max(it.RCupola, it.RFunnel) + it.Meander + 8);
                if (it.Ring) any = Math.Max(any, it.RingR + ringTaper * (it.RingY1 - it.RingY0) + 4);
                if (it.Sill) any = Math.Max(any, it.SillR + hotZone + 1);
                foreach (var dy in it.Dykes) any = Math.Max(any, dy.S1 + dy.Width + hotZone + 1 + Math.Sqrt(dy.OX * dy.OX + dy.OZ * dy.OZ));
                int ra = (int)Math.Ceiling(any) + 1;
                for (int x = plan.VentX - ra; x <= plan.VentX + ra; x++)
                    for (int z = plan.VentZ - ra; z <= plan.VentZ + ra; z++)
                    {
                        var col = it.Prepare(x, z);
                        if (!col.Any) continue;
                        Columns(body, census, plan, model, x, z, 1, false, true);
                    }
                if (it.Edifice)
                {
                    int re = (int)Math.Ceiling(it.EdgeR);
                    for (int x = plan.VentX - re; x <= plan.VentX + re; x += 8)
                        for (int z = plan.VentZ - re; z <= plan.VentZ + re; z += 8)
                            Columns(body, census, plan, model, x, z, 1, true, false);
                }
            }
        }
        lines.Add(Line("plans", allPlans));
        foreach (var v in bodies)
        {
            var body = bodyDigests[v.Number];
            long count = body.Values;
            lines.Add($"body {v.Number} {count} {body.Done()}");
        }

        d = new Digest();
        long witnesses = 0;
        foreach (var v in bodies)
        {
            var plan = planned[v.Number];
            if (plan.Interior.Ring) witnesses += RingWitnesses(d, model, plan, ringTaper, dykeCover);
        }
        lines.Add(Line("ring-witness", d));

        activity["plans"] = planned.Count;
        activity["lake"] = planned.Values.Count(plan => plan.Lake);
        activity["ringWitness"] = witnesses;
        foreach (var part in Enum.GetValues<VolcanoInterior.Part>()) activity["part." + part] = census.Parts[(int)part];
        activity["layer.-1"] = census.LayerNone;
        activity["layer.0"] = census.LayerFlow;
        activity["layer.1"] = census.LayerAsh;
        foreach (var kv in census.Flags) activity["flag." + kv.Key.Replace(' ', '_')] = kv.Value;
        return lines;
    }

    /// <summary>The ring dyke's witness positions (target.md 16.6): blocks the ring rule of VolcanoInterior.At makes Dyke
    /// (measured from the vent, half-open across, within RingY0..RingY1 and DykeCover under the top), away from every
    /// radial dyke, and outside the chamber's and the conduit's hot zones (whose parts At returns before the ring's), so
    /// only the ring can make them Dyke.</summary>
    public static List<(int X, int Z, int Y)> RingWitnesses(TerrainModel model, VolcanoPlan plan)
    {
        var positions = new List<(int X, int Z, int Y)>();
        RingWitnesses(null, model, plan, positions, RingTaper(),
            Convert.ToDouble(Const(typeof(VolcanoInterior), "DykeCover")));
        return positions;
    }

    static long RingWitnesses(Digest d, TerrainModel model, VolcanoPlan plan, double ringTaper, double dykeCover) =>
        RingWitnesses(d, model, plan, null, ringTaper, dykeCover);

    static long RingWitnesses(Digest d, TerrainModel model, VolcanoPlan plan, List<(int X, int Z, int Y)> positions, double ringTaper, double dykeCover)
    {
        var it = plan.Interior;
        var v = plan.Volcano;
        d?.I(v.Number);
        double dykeHalf = Convert.ToDouble((typeof(VolcanoInterior).GetField("dykeHalf", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new MissingFieldException(typeof(VolcanoInterior).FullName, "dykeHalf")).GetValue(it));
        double hotZone = Convert.ToDouble(Const(typeof(VolcanoInterior), "HotZone"));
        double sleeve = Convert.ToDouble(Const(typeof(VolcanoInterior), "Sleeve"));
        double conduitOut = Math.Max(it.RCupola, it.RFunnel) + it.Meander + sleeve + hotZone + 1;
        long count = 0;
        for (int y = (int)Math.Ceiling(it.RingY0); y <= (int)Math.Floor(it.RingY1); y++)
        {
            double rr = it.RingR + ringTaper * (y - it.RingY0);
            it.Axis(y, out var ox, out var oz);
            int minX = (int)Math.Floor(plan.VentX - rr - 2), maxX = (int)Math.Ceiling(plan.VentX + rr + 2);
            int minZ = (int)Math.Floor(plan.VentZ - rr - 2), maxZ = (int)Math.Ceiling(plan.VentZ + rr + 2);
            for (int x = minX; x <= maxX; x++)
                for (int z = minZ; z <= maxZ; z++)
                {
                    var col = it.Prepare(x, z);
                    double off = col.D - rr;
                    double half = .5 * (Math.Abs(Math.Cos(col.Angle)) + Math.Abs(Math.Sin(col.Angle)));
                    if (!(off >= -half && off < half)) continue;
                    int top = model.GetColumn(x, z).Top;
                    if (y > top - dykeCover) continue;
                    // outside the chamber's hot zone (At's chamber test, widened by HotZone)
                    double b = y >= it.ChamberY ? it.BTop : it.BBot, ah = it.A * col.Wobble + hotZone, bh = b + hotZone, dyc = y - it.ChamberY;
                    if (col.D * col.D / (ah * ah) + dyc * dyc / (bh * bh) <= 1) continue;
                    // outside the conduit's reach at this height
                    double ex = x - plan.VentX - ox, ez = z - plan.VentZ - oz;
                    if (Math.Sqrt(ex * ex + ez * ez) <= conduitOut) continue;
                    bool away = true;
                    foreach (var dy in it.Dykes)
                    {
                        double da = Math.Abs(Math.Atan2(Math.Sin(col.Angle - dy.Angle), Math.Cos(col.Angle - dy.Angle)));
                        if (da <= Math.PI / 9) { away = false; break; }
                        double px = x - plan.VentX - dy.OX, pz = z - plan.VentZ - dy.OZ;
                        if (Math.Abs(-px * dy.Sin + pz * dy.Cos) <= dykeHalf + 4) { away = false; break; }
                    }
                    if (!away) continue;
                    var part = it.At(col, y, top);
                    if (part != VolcanoInterior.Part.Dyke)
                        throw new Failure($"body {v.Number} ({v.Name}) ring witness {x},{z},{y} was {part}, not Dyke");
                    positions?.Add((x, z, y));
                    d?.I(x); d?.I(z); d?.I(y); d?.I((int)part);
                    count++;
                }
        }
        d?.I(count);
        return count;
    }
}
