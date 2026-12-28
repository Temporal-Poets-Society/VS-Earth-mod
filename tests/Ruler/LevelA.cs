using EarthMap.Probing;

namespace EarthRuler;

/// <summary>
/// Level A (SU-0013 plan 7.2): Earth's own values through the probe interface, exactly. For one world (a matrix row) the
/// same columns in the same order every time: 35 places of 128 x 128 columns (the places SavedWorldDigestTests pinned for
/// EA-0103), and on the built-in heights 500 rows of 200 columns across the world from a fixed seed (a GLO-90 world reads
/// the places' tiles alone, as before). Per value one FNV-1a hash over its exact bits in that order, so a change of a value,
/// of how many there are or of their order shows. Output: the model's description, then one line per measure,
/// "measure name hash count", ordinal by name; the ruler's levela command adds the input fingerprint (<see cref="Inputs"/>).
/// The file's SHA-256 is the row's level A value.
/// </summary>
public static class LevelA
{
    /// <summary>2: the input fingerprint line (gate 1 condition 2). 3: every column settled too (condition 6). 4: a patch at
    /// each story location's flat zone (condition 4). 5: (SU-0013 V, target.md 20.7 "Dryness helper") at every eighth
    /// ecology sample, the open land's expected tree keep and its /earth forest text, so the three callers of the summer
    /// dryness (generation's fire fuel through the keep and fire fields, the coarse maps' expected keep, the diagnostic text)
    /// are each measured with their own lapse.</summary>
    public const int Version = 5;
    static readonly System.Reflection.FieldInfo probeModel = typeof(Probe).GetField("model",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance) ?? throw new MissingFieldException("Probe.model");

    public static readonly (string Name, double Lat, double Lon)[] Places =
    {
        ("Daugava mouth",57.05,24.03),("Rotterdam",51.95,4.10),("Damietta",31.50,31.80),("Rhone mouth",43.35,4.80),("Bergen",60.39,5.30),
        ("Lake Geneva",46.40,6.50),("Karkheh",31.50,48.30),("Niger inland",16.70,-3.00),("Colorado",36.10,-113.30),("Matterhorn",45.976,7.658),
        ("Venice",45.40,12.40),("Lena",64.00,126.00),("Amazon mouth",-0.50,-50.50),("Mississippi delta",29.20,-89.30),("Dead Sea",31.50,35.50),
        ("Aral",45.00,60.00),("Tigris",33.30,44.40),("Santorini",36.40,25.40),("Etna",37.75,15.00),("Panama",9.10,-79.70),("Suez",30.50,32.35),
        ("Bosporus",41.10,29.05),("Messina",38.20,15.60),("IJsselmeer",52.70,5.30),("Riga",56.95,24.10),("Okavango",-19.30,22.90),
        ("Lake Victoria",-0.40,32.60),("Ganges delta",22.00,90.00),("Bering seam",64.00,-169.00),("Fuji",35.36,138.73),("Open ocean",0.0,-140.0),
        ("Niagara",43.08,-79.07),("Antarctic coast",-70.0,10.0),("Mekong",10.5,105.5),("Caspian north",46.5,49.5),
    };
    public const int Patch = 128;

    /// <summary>The level A lines of a probe (what <see cref="Measure"/> writes), without the probe's file list.</summary>
    public static List<string> Measure(Probe probe, int patch = Patch, int segments = 500, bool reversed = false, IValueSink values = null)
    {
        var m = new Measures(values);
        var columnKinds = values == null ? null : LevelAValues.FieldKinds(LevelAValues.ColumnRecordType());
        var climateKinds = values == null ? null : LevelAValues.FieldKinds(LevelAValues.ClimateRecordType());
        Kind climatePixelKind = default, forestMapKind = default, forestPotentialKind = default, shrubPotentialKind = default, openLandKind = default, treeKeepKind = default;
        if (values != null)
        {
            climatePixelKind = LevelAValues.ProbeReturnKind(nameof(Probe.ClimatePixel));
            forestMapKind = LevelAValues.ProbeReturnKind(nameof(Probe.ForestMap));
            forestPotentialKind = LevelAValues.ProbeReturnKind(nameof(Probe.ForestPotential));
            shrubPotentialKind = LevelAValues.ProbeReturnKind(nameof(Probe.ShrubPotential));
            openLandKind = LevelAValues.ProbeReturnKind(nameof(Probe.OpenLandClass));
            treeKeepKind = LevelAValues.ProbeReturnKind(nameof(Probe.TreeKeep));
        }
        // (review of V-R-Unify, P3) a model that is not the terrain model fails here instead of silently measuring no expected
        // keep or forest text; a world without an open-land field (old forest rules) records none, as before
        if (probeModel.GetValue(probe) is not EarthMap.Core.TerrainModel terrainModel) throw new InvalidOperationException("level A: the probe's model is not a TerrainModel");
        var openLand = terrainModel.OpenLand;
        long forestSamples = 0;
        void At(string placeName, long x, long z, Fnv place, bool every8)
        {
            values?.Column(placeName, x, z);
            var c = probe.Column(x, z);
            m.Record("column", c, columnKinds);
            m.Record("column.settled", probe.SettledColumn(x, z), columnKinds);
            for (int i = 0; i < c.Names.Length; i++)
                if (c.Names[i] is "Top" or "WaterTop" or "Water" or "River" or "IceBottom") place.Add(c.Bits[i]);
            if (!every8) return;
            var (lat, lon) = probe.ToGeo(x, z);
            m.Add("climate.pixel", (ulong)(long)probe.ClimatePixel(x, z), climatePixelKind);
            m.Record("climate", probe.Climate(lat, lon), climateKinds);
            m.Record("column.noreservations", probe.ColumnWithoutReservations(x, z), columnKinds);
            m.Add("ecology.forestmap", (ulong)(long)probe.ForestMap(x, z, 100), forestMapKind);
            m.Add("ecology.forest", BitConverter.DoubleToInt64Bits(probe.ForestPotential(x, z)), forestPotentialKind);
            m.Add("ecology.shrub", BitConverter.DoubleToInt64Bits(probe.ShrubPotential(x, z)), shrubPotentialKind);
            m.Add("ecology.openland", (ulong)(long)probe.OpenLandClass(x, z), openLandKind);
            m.Add("ecology.treekeep", BitConverter.DoubleToInt64Bits(probe.TreeKeep(x, z)), treeKeepKind);
            if (openLand != null && (forestSamples++ & 7) == 0)
            {
                m.Add("ecology.expectedkeep", BitConverter.DoubleToInt64Bits(openLand.ExpectedTreeKeep(x, z)), Kind.Double);
                var text = new Fnv();
                foreach (byte b in System.Text.Encoding.UTF8.GetBytes(openLand.Describe(x, z))) text.Add(b);
                m.Add("ecology.forestdescribe", text.H, Kind.Hash);
            }
        }
        long n = 0;
        // (reversed: the request-order variant, Program.Variants; only the per-place hashes are compared then)
        foreach (var pl in reversed ? Places.Reverse() : Places)
        {
            var (px, pz) = probe.FromGeo(pl.Lat, pl.Lon);
            long x0 = (long)Math.Floor(px) - patch / 2, z0 = (long)Math.Floor(pz) - patch / 2;
            var h = new Fnv();
            for (int j = 0; j < patch; j++) for (int i = 0; i < patch; i++) At(pl.Name, x0 + i, z0 + j, h, (n++ & 7) == 0);
            m.Set("place." + pl.Name, h);
        }
        if (openLand != null && forestSamples == 0) throw new InvalidOperationException("level A: the open-land field measured no expected keep or forest text");
        // (version 4) the story locations' flat zones a world's first start placed (its saved params' Zones, which the model's
        // FlatZones are built from): each with its blend and a margin, so the flattening is measured where it is
        var zones = probe.Params.Zones ?? new List<EarthMap.FlatZoneData>();
        for (int k = 0; k < zones.Count; k++)
        {
            var z = zones[k];
            int half = (int)Math.Ceiling(Math.Max(Math.Max(z.HalfX, z.HalfZ), z.Radius) + z.Blend) + 4;
            long x0 = (long)Math.Floor(z.X) - half, z0 = (long)Math.Floor(z.Z) - half;
            var h = new Fnv();
            for (int j = 0; j < 2 * half; j++) for (int i = 0; i < 2 * half; i++) At("zone " + k + " " + z.Code, x0 + i, z0 + j, h, (n++ & 7) == 0);
            m.Set("place.zone " + k + " " + z.Code, h);
        }
        if (probe.Params.FineElevation < 1 && segments > 0)
        {
            var rnd = new Random(20261114);
            var h = new Fnv();
            for (int s = 0; s < segments; s++)
            {
                double lat = -62 + 135 * rnd.NextDouble(), lon = -180 + 360 * rnd.NextDouble();
                var (px, pz) = probe.FromGeo(lat, lon);
                long x0 = (long)Math.Floor(px), z0 = (long)Math.Floor(pz);
                for (int i = 0; i < 200; i++) At("random segments " + s, x0 + i, z0, h, (n++ & 7) == 0);
            }
            m.Set("place.random segments", h);
        }
        var lines = new List<string> { "levela " + Version };
        lines.AddRange(probe.Describe().Where(l => !l.StartsWith("read ") && !l.StartsWith("glo90 layers ")).Select(l => "model " + l));
        lines.AddRange(m.Lines());
        return lines;
    }

    /// <summary>
    /// (Gate 1 condition 2) The input fingerprint, one line compared with the values: "inputs n sha256", n files read (every
    /// earthdata and asset file, the store's data and GLO-90 layer files, the road file, each GLO-90 tile) and the SHA-256
    /// over their "path sha256" lines (relative paths, ordinal), so a substituted or extra input changes the row's value even
    /// where the values it measures happen not to. The list itself is in the row's .sources file.
    /// </summary>
    public static string Inputs(Probe probe)
    {
        var read = probe.Sources?.Read ?? throw new InvalidOperationException("a live probe has no offline sources");
        string text = string.Join("\n", read.Select(r => r.Path + " " + r.Sha256));
        return "inputs " + read.Count + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>
    /// (Gate 1 part 2, finding 8) The row's pin, a file of its own beside the level A file (so a baseline recorded before keeps
    /// its level A files): the world's params as the ruler reads them (ParamsText, SHA-256) and every resource embedded in
    /// the measured EarthMap.dll (the GLO-90 tile list and heights checksums, the geothermal sites and springs), each with
    /// its SHA-256. tools/Invoke-Ruler.ps1 compares it with the baseline's where the baseline has one.
    /// </summary>
    public static List<string> Pin(Probe probe) => Pin(probe.Params);

    /// <summary>The pin of a row's params against the EarthMap.dll this process loaded (no model built: the ruler's pin
    /// command makes a baseline's pins this way from its recording build).</summary>
    public static List<string> Pin(EarthMap.EarthParams p)
    {
        static string Sha(byte[] b) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(b));
        var lines = new List<string> { "pin 1", "params " + Sha(System.Text.Encoding.UTF8.GetBytes(ParamsText.Write(p))) };
        var asm = typeof(Probe).Assembly;
        foreach (string name in asm.GetManifestResourceNames().OrderBy(n => n, StringComparer.Ordinal))
        {
            using var s = asm.GetManifestResourceStream(name);
            using var m = new MemoryStream();
            s.CopyTo(m);
            lines.Add("resource " + name + " " + Sha(m.ToArray()));
        }
        return lines;
    }

    /// <summary>The probe's sources (each file read, its SHA-256), for the run's manifest.</summary>
    public static IEnumerable<string> SourceLines(Probe probe) => probe.Describe().Where(l => l.StartsWith("read ") || l.StartsWith("glo90 layers "));

    sealed class Measures
    {
        readonly SortedDictionary<string, (Fnv h, long n)> all = new(StringComparer.Ordinal);
        readonly IValueSink values;
        public Measures(IValueSink values) => this.values = values;
        public void Add(string name, ulong bits, Kind kind)
        {
            values?.Value(name, bits, kind);
            if (!all.TryGetValue(name, out var e)) e = (new Fnv(), 0);
            e.h.Add(bits);
            all[name] = (e.h, e.n + 1);
        }
        public void Add(string name, long bits, Kind kind) => Add(name, (ulong)bits, kind);
        public void Record(string prefix, ProbeValues v, IReadOnlyDictionary<string, Kind> kinds)
        {
            for (int i = 0; i < v.Names.Length; i++)
            {
                Kind kind = default;
                if (values != null && !kinds.TryGetValue(v.Names[i], out kind))
                    throw new LevelAValueException("cannot determine the value kind of field " + v.Names[i]);
                Add(prefix + "." + v.Names[i], v.Bits[i], kind);
            }
        }
        public void Set(string name, Fnv h)
        {
            all[name] = (h, 1);
            values?.Value(name, h.H, Kind.Hash);
        }
        public IEnumerable<string> Lines() => all.Select(kv => "measure " + kv.Key + " " + kv.Value.h.H.ToString("X16") + " " + kv.Value.n);
    }
}

/// <summary>FNV-1a over 64-bit values, byte by byte (little end first), as SavedWorldDigestTests hashes.</summary>
public sealed class Fnv
{
    public ulong H = 14695981039346656037UL;
    public void Add(ulong v) { for (int i = 0; i < 8; i++) { H ^= (byte)(v >> (8 * i)); H *= 1099511628211UL; } }
}
