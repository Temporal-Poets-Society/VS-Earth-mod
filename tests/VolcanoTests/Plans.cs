using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using EarthMap.Core;

namespace VolcanoTests
{
    /// <summary>
    /// (SU-0013 Vo, target.md 16.6, "The plans digest") Every body's VolcanoPlan and VolcanoInterior, bit for bit, on the
    /// built-in heights, as an exact digest pinned from the base; bounded, and checking its own branch coverage:
    /// - sparse tier: every body at 1:100 and 1:25: every public field and property of the plan and its interior (by name,
    ///   ordinal), and on an 8 x 8 grid of columns across [-Reach, Reach]: the plan's per-column functions, Prepare, and
    ///   Layer and At at every 8th y;
    /// - dense tier: <see cref="DenseSet"/> at 1:25: the plan's per-column functions over the crater and ash at a stride of 1,
    ///   At at every y wherever Prepare(x, z).Any (stride 1), Layer over the cone at a stride of 8;
    /// - the census: each count must be above 0.
    /// </summary>
    static class Plans
    {
        /// <summary>The dense tier's bodies, by GVP number: each landform with a body, each magma family, the lava lakes, a
        /// submarine vent, layered cones, a sill, a ring dyke and dykes (the census proves the cover).</summary>
        public static readonly int[] DenseSet =
        {
            223030, // Nyiragongo: a lava lake, basaltic composite
            332010, // Kilauea: a shield whose lava lake is away from the GVP place
            344100, // Masaya: a caldera with a lava lake
            390020, // Erebus: an intermediate cone with a lava lake
            211060, // Etna: basaltic, active, a layered cone with a sill and dykes
            211020, // Vesuvius: intermediate, active
            273083, // Pinatubo: silicic, active, a layered cone with a sill and dykes
            358041, // Chaiten: a silicic caldera with a ring dyke, active
            241070, // Taupo: a silicic caldera with a ring dyke, dormant
            390030, // Deception Island: a submarine caldera vent
            358070, // Burney, Monte: a dormant intermediate layered cone (a plug)
            332020, // Mauna Loa: a large shield
        };

        static readonly (int Scale, int Height, string Curve)[] Scales = { (100, 384, "log1000"), (25, 512, "linear") };

        sealed class Digest
        {
            readonly IncrementalHash h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            readonly byte[] b8 = new byte[8];
            public long Values;
            public void D(double v) { BitConverter.TryWriteBytes(b8, BitConverter.DoubleToInt64Bits(v)); h.AppendData(b8); Values++; }
            public void I(long v) { BitConverter.TryWriteBytes(b8, v); h.AppendData(b8); Values++; }
            public void S(string s) { var b = Encoding.UTF8.GetBytes(s ?? "\0null"); I(b.Length); h.AppendData(b); }
            public string Done() => Convert.ToHexString(h.GetHashAndReset()).ToLowerInvariant();
        }

        /// <summary>Every public instance field and parameterless property, by name, ordinal. A plan's interior is taken
        /// after the plan; the interior's Plan (a back reference) and a Volcano (by its number) are not followed.</summary>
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
                case VolcanoPlan: break; // the interior's back reference
                case VolcanoInterior x: Members(d, x); break;
                case VolcanoInterior.Dyke x: Members(d, x); break;
                case IEnumerable x: int n = 0; foreach (var e in x) { Value(d, e); n++; } d.I(n); break;
                default: Members(d, v); break;
            }
        }

        public sealed class Census
        {
            public readonly long[] Parts = new long[Enum.GetValues<VolcanoInterior.Part>().Length];
            public long LayerNone, LayerFlow, LayerAsh;
            public readonly Dictionary<string, long> Flags = new();
            public void Flag(string name, bool on) { string k = name + (on ? "" : " (not)"); Flags[k] = Flags.GetValueOrDefault(k) + 1; }
            public List<string> Zeros()
            {
                var z = new List<string>();
                foreach (var p in Enum.GetValues<VolcanoInterior.Part>()) if (p != VolcanoInterior.Part.None && Parts[(int)p] == 0) z.Add("At's " + p);
                if (LayerNone == 0) z.Add("Layer -1"); if (LayerFlow == 0) z.Add("Layer 0"); if (LayerAsh == 0) z.Add("Layer 1");
                foreach (string f in new[] { "crater", "lake", "submarine", "edifice", "sill", "ring", "dykes", "active",
                    "landform Composite", "landform Shield", "landform Caldera", "magma Basaltic", "magma Intermediate", "magma Silicic" })
                {
                    if (Flags.GetValueOrDefault(f) == 0) z.Add(f);
                    if (!f.StartsWith("landform") && !f.StartsWith("magma") && Flags.GetValueOrDefault(f + " (not)") == 0) z.Add(f + " (not)");
                }
                return z;
            }
        }

        static TerrainModel Model(EarthData data, int scale, int height, string curve)
        {
            double bpd = Geo.MetresPerDegree / scale;
            var geo = new EarthGeometry { RingStart = 0, RingLength = 360 * bpd, Wraps = true, Gutter = 0, EquatorZ = 92 * bpd, BlocksPerDegreeZ = bpd };
            var vs = new VerticalTerrainOptions { Budget = "110", Curve = curve }.Build(height, 110, .0625, 200, 20, .43);
            return new TerrainModel(data, geo, vs, 12345) { GeothermalRules = Geothermal.RulesVersion };
        }

        static void Flags(Census c, VolcanoPlan p)
        {
            var i = p.Interior; var v = p.Volcano;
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
                // at the cone's base (and off the cone): -1, Layer's own branch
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

        /// <summary>The digest of both tiers, its census and its time.</summary>
        public static (string Sha, long Values, Census Census, long Ms) Run(EarthData data, bool scout = false)
        {
            var sw = Stopwatch.StartNew();
            var d = new Digest();
            var census = new Census();
            foreach (var (scale, height, curve) in Scales)
            {
                var m = Model(data, scale, height, curve);
                d.I(scale);
                foreach (var v in Geothermal.Bodies)
                {
                    var p = new VolcanoPlan(v, m.Geometry, m.Vertical, m.GetColumn, m.MetresPerBlock);
                    d.I(v.Number);
                    Members(d, p);
                    Flags(census, p);
                    if (scout && scale == 25)
                    {
                        var it = p.Interior;
                        Console.WriteLine($"scout {v.Number} {v.Name} {v.Form} {v.MagmaFamily} {(v.Active ? "active" : "dormant")}{(p.Lake ? " lake" : "")}{(p.Submarine ? " submarine" : "")}" +
                            $"{(p.Crater ? " crater" : "")}{(it.Edifice ? " edifice" : "")}{(it.Sill ? " sill" : "")}{(it.Ring ? " ring" : "")} dykes {it.Dykes.Count} reach {it.Reach:0}");
                    }
                    for (int gx = 0; gx < 8; gx++)
                        for (int gz = 0; gz < 8; gz++)
                        {
                            int x = p.VentX + (int)Math.Round(-p.Reach + (gx + 0.5) * p.Reach / 4);
                            int z = p.VentZ + (int)Math.Round(-p.Reach + (gz + 0.5) * p.Reach / 4);
                            Columns(d, census, p, m, x, z, 8, true, true);
                        }
                }
            }
            // the dense tier
            var dense = Model(data, 25, 512, "linear");
            d.I(-25);
            foreach (int number in DenseSet)
            {
                var v = Geothermal.Bodies.First(b => b.Number == number);
                var p = new VolcanoPlan(v, dense.Geometry, dense.Vertical, dense.GetColumn, dense.MetresPerBlock);
                var it = p.Interior;
                d.I(number);
                // the plan's per-column functions over its crater and ash, stride 1 (2 beyond 200 blocks)
                int r = (int)Math.Ceiling(Math.Max(p.CraterReach + 3, p.AshR + 1));
                int s = r > 200 ? 2 : 1;
                for (int x = p.VentX - r; x <= p.VentX + r; x += s)
                    for (int z = p.VentZ - r; z <= p.VentZ + r; z += s)
                        Columns(d, census, p, dense, x, z, int.MaxValue, false, false);
                // At at every y wherever Prepare says Any, stride 1
                double any = Math.Max(it.A * 1.13 + VolcanoInterior.HotZone + 1, Math.Max(it.RCupola, it.RFunnel) + it.Meander + 8);
                if (it.Ring) any = Math.Max(any, it.RingR + 0.08 * (it.RingY1 - it.RingY0) + 4);
                if (it.Sill) any = Math.Max(any, it.SillR + VolcanoInterior.HotZone + 1);
                foreach (var dy in it.Dykes) any = Math.Max(any, dy.S1 + dy.Width + VolcanoInterior.HotZone + 1 + Math.Sqrt(dy.OX * dy.OX + dy.OZ * dy.OZ));
                int ra = (int)Math.Ceiling(any) + 1;
                for (int x = p.VentX - ra; x <= p.VentX + ra; x++)
                    for (int z = p.VentZ - ra; z <= p.VentZ + ra; z++)
                    {
                        var col = it.Prepare(x, z);
                        if (!col.Any) continue;
                        Columns(d, census, p, dense, x, z, 1, false, true);
                    }
                // Layer over the cone, stride 8
                if (it.Edifice)
                {
                    int re = (int)Math.Ceiling(it.EdgeR);
                    for (int x = p.VentX - re; x <= p.VentX + re; x += 8)
                        for (int z = p.VentZ - re; z <= p.VentZ + re; z += 8)
                            Columns(d, census, p, dense, x, z, 1, true, false);
                }
            }
            return (d.Done(), d.Values, census, sw.ElapsedMilliseconds);
        }
    }
}
