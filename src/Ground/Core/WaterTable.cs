using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>Deterministic water-table heights and aquifer ratings from ground, drainage, climate and mapped wetlands.</summary>
    public sealed class WaterTable
    {
        public const int RulesVersion = 1;
        public const string RulesAsset = "earth:config/water-table-v1.json";
        /// <summary>The query version other mods read (EarthWaterTable.WaterTableQueryVersion).</summary>
        public const int QueryVersion = 1;

        /// <summary>Permeability classes, poorest first. None: not ground (air, water, ice, structures, unknown blocks).</summary>
        public enum Class : byte { None = 0, VeryLow, Low, Peat, Fractured, Medium, Karst, High }
        public static readonly string[] ClassNames = { "none", "verylow", "low", "peat", "fractured", "medium", "karst", "high" };
        /// <summary>Marks crystalline rock in a block class byte; its top is fractured.</summary>
        public const byte CrystallineBit = 0x80;

        /// <summary>K: depth per metre above drainage base; Conductivity: hydraulic conductivity (m/day) near ground.</summary>
        public readonly double[] K = new double[8], Conductivity = new double[8];
        readonly Dictionary<string, Class> materials = new(StringComparer.Ordinal), rocks = new(StringComparer.Ordinal);
        readonly HashSet<string> crystalline = new(StringComparer.Ordinal);
        readonly List<(string Prefix, Class Class)> blockPrefixes = new();
        public readonly double FracturedMetres;
        public readonly double RadiusMetres, MinDepthMetres, TopMetres, HumidAridity, DesertAridity, DesertDropMetres, PerchedWithinMetres, PerchedMaxHand;
        /// <summary>Mapped wetland lift is full at WetlandFullShare and fades to zero at WetlandMaxHand (m above drainage).</summary>
        public readonly double WetlandFullShare, WetlandMaxHand;
        readonly List<(string Layer, double Weight)> wetlandWeights = new();
        public readonly double GhybenHerzberg, BrineBelowMetres;
        public readonly HashSet<string> SaltCovers = new(StringComparer.Ordinal);
        public readonly int Samples;
        public readonly double HalfConductivityMetres, SurplusFullMm, RechargeFloor, BudykoOmega;
        /// <summary>The rating's anchors: log10 of the transmissivity (m2/day) and the rating there, rising.</summary>
        readonly double[] ratingLogT, ratingValue;
        public string Fingerprint { get; }

        static JsonDocument Parse(string json) => JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

        public static Class ClassOf(string name)
        {
            int i = Array.IndexOf(ClassNames, name);
            if (i <= 0) throw new FormatException("unknown permeability class '" + name + "'");
            return (Class)i;
        }

        public WaterTable(string rulesJson)
        {
            using var doc = Parse(rulesJson);
            var root = doc.RootElement;
            if (root.GetProperty("version").GetInt32() != RulesVersion) throw new FormatException("water-table rules version " + root.GetProperty("version").GetInt32() + ", expected " + RulesVersion);
            foreach (var c in root.GetProperty("classes").EnumerateObject())
            {
                if (c.Name.StartsWith("_")) continue;
                var cls = ClassOf(c.Name);
                K[(int)cls] = c.Value.GetProperty("k").GetDouble();
                Conductivity[(int)cls] = c.Value.GetProperty("conductivity").GetDouble();
            }
            for (int i = 1; i < ClassNames.Length; i++)
            {
                if (!(K[i] > 0)) throw new FormatException("permeability class '" + ClassNames[i] + "' has no k");
                if (!(Conductivity[i] > 0)) throw new FormatException("permeability class '" + ClassNames[i] + "' has no conductivity");
            }
            foreach (var m in root.GetProperty("materials").EnumerateObject()) if (!m.Name.StartsWith("_")) materials[m.Name] = ClassOf(m.Value.GetString());
            foreach (var m in root.GetProperty("rocks").EnumerateObject()) if (!m.Name.StartsWith("_")) rocks[m.Name] = ClassOf(m.Value.GetString());
            var cr = root.GetProperty("crystalline");
            foreach (var m in cr.GetProperty("materials").EnumerateArray()) crystalline.Add(m.GetString());
            FracturedMetres = cr.GetProperty("fracturedMetres").GetDouble();
            foreach (var b in root.GetProperty("blocks").EnumerateArray())
                blockPrefixes.Add((b.GetProperty("prefix").GetString(), ClassOf(b.GetProperty("class").GetString())));
            var w = root.GetProperty("waterTable");
            RadiusMetres = w.GetProperty("radiusMetres").GetDouble();
            MinDepthMetres = w.GetProperty("minDepthMetres").GetDouble();
            TopMetres = w.GetProperty("topMetres").GetDouble();
            HumidAridity = w.GetProperty("humidAridity").GetDouble();
            DesertAridity = w.GetProperty("desertAridity").GetDouble();
            DesertDropMetres = w.GetProperty("desertDropMetres").GetDouble();
            PerchedWithinMetres = w.GetProperty("perchedWithinMetres").GetDouble();
            PerchedMaxHand = w.GetProperty("perchedMaxHandMetres").GetDouble();
            WetlandFullShare = w.GetProperty("wetlandFullShare").GetDouble();
            WetlandMaxHand = w.GetProperty("wetlandMaxHandMetres").GetDouble();
            if (!(WetlandFullShare > 0) || !(WetlandMaxHand > 0)) throw new FormatException("waterTable.wetlandFullShare and wetlandMaxHandMetres must be above 0");
            foreach (var m in w.GetProperty("wetlands").EnumerateObject())
                if (!m.Name.StartsWith("_")) wetlandWeights.Add((m.Name, Math.Clamp(m.Value.GetDouble(), 0, 1)));
            var s = root.GetProperty("salt");
            GhybenHerzberg = s.GetProperty("ghybenHerzberg").GetDouble();
            BrineBelowMetres = s.GetProperty("brineBelowMetres").GetDouble();
            foreach (var c in s.GetProperty("covers").EnumerateArray()) SaltCovers.Add(c.GetString());
            var r = root.GetProperty("rating");
            Samples = r.GetProperty("samples").GetInt32();
            HalfConductivityMetres = r.GetProperty("halfConductivityMetres").GetDouble();
            var anchors = r.GetProperty("transmissivity").EnumerateArray().Select(a => (T: a[0].GetDouble(), R: a[1].GetDouble())).ToArray();
            if (anchors.Length < 2) throw new FormatException("rating.transmissivity needs at least two anchors");
            for (int i = 0; i < anchors.Length; i++)
                if (!(anchors[i].T > 0) || anchors[i].R < 0 || anchors[i].R > 100 || (i > 0 && (anchors[i].T <= anchors[i - 1].T || anchors[i].R < anchors[i - 1].R)))
                    throw new FormatException("rating.transmissivity anchors must rise: [m2/day above 0, rating 0-100]");
            ratingLogT = anchors.Select(a => Math.Log10(a.T)).ToArray();
            ratingValue = anchors.Select(a => a.R).ToArray();
            SurplusFullMm = r.GetProperty("surplusFullMm").GetDouble();
            RechargeFloor = r.GetProperty("rechargeFloor").GetDouble();
            BudykoOmega = r.GetProperty("budykoOmega").GetDouble();
            if (Samples < 1 || 32 % Samples != 0) throw new FormatException("rating.samples must divide 32");
            Fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(rulesJson))).Substring(0, 16);
        }


        public Class OfMaterial(string material) => material != null && materials.TryGetValue(material, out var c) ? c : Class.None;
        public bool HasMaterial(string material) => material != null && materials.ContainsKey(material);
        public bool IsCrystallineMaterial(string material) => material != null && crystalline.Contains(material);

        /// <summary>Ground class byte for a block path, with CrystallineBit on crystalline rock; 0 means not ground.</summary>
        public byte OfBlockPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return 0;
            string rock = path.StartsWith("rock-", StringComparison.Ordinal) ? path.Substring(5)
                : path.StartsWith("crackedrock-", StringComparison.Ordinal) ? path.Substring(12)
                : path.StartsWith("ore-", StringComparison.Ordinal) ? path.Substring(path.LastIndexOf('-') + 1) : null;
            if (rock != null)
            {
                var c = OfMaterial(rock);
                if (c == Class.None && !rocks.TryGetValue(rock, out c)) return 0;
                return (byte)((byte)c | (crystalline.Contains(rock) ? CrystallineBit : 0));
            }
            foreach (var (prefix, cls) in blockPrefixes)
                if (path.StartsWith(prefix, StringComparison.Ordinal)) return (byte)cls;
            return 0;
        }


        /// <summary>Yearly water surplus (mm) from precipitation and aridity (precipitation / potential evaporation).</summary>
        public double Surplus(double precipMm, double aridity)
        {
            if (!(precipMm > 0)) return 0;
            if (!(aridity > 0)) return 0;
            double phi = 1 / aridity, w = BudykoOmega;
            double et = 1 + phi - Math.Pow(1 + Math.Pow(phi, w), 1 / w);
            return precipMm * Math.Clamp(1 - et, 0, 1);
        }

        /// <summary>Recharge factor for aquifer ratings; deserts retain a floor for fossil water.</summary>
        public double Recharge(double precipMm, double aridity)
            => RechargeFloor + (1 - RechargeFloor) * Math.Min(1, Surplus(precipMm, aridity) / SurplusFullMm);

        /// <summary>0 in humid climates, 1 in deserts: how far the table flattens to the drainage base.</summary>
        public double Dryness(double aridity)
            => double.IsNaN(aridity) ? 0 : Math.Clamp((HumidAridity - aridity) / (HumidAridity - DesertAridity), 0, 1);


        /// <summary>Weights aligned to a wetland grid's layer names; throws when a rules layer is absent.</summary>
        public double[] WetlandWeights(string[] layers)
        {
            var w = new double[layers.Length];
            foreach (var (layer, weight) in wetlandWeights)
            {
                int i = Array.IndexOf(layers, layer);
                if (i < 0) throw new FormatException("the wetland grid has no layer '" + layer + "' (waterTable.wetlands)");
                w[i] = weight;
            }
            return w;
        }

        /// <summary>Mapped wetland share (0..1), the weighted sum of grid layer shares.</summary>
        public static double WetlandShare(WetlandGrid grid, double[] weights, double lat, double lon)
        {
            if (grid == null || weights == null) return 0;
            double s = 0;
            for (int l = 0; l < weights.Length; l++)
                if (weights[l] > 0) s += weights[l] * grid.Share(l, lat, lon);
            return Math.Min(1, s);
        }


        public const byte Land = 0, Sea = 1, Lake = 2, SaltLake = 3, River = 4;

        /// <summary>A lattice node: the drainage level there (m; the water surface where there is water, else the ground).</summary>
        public struct Node { public double Level; public byte Kind; }

        /// <summary>The drainage base at one position: its level (m), and whether the sea or a salt lake lies within the radius.</summary>
        public struct Base { public double Level; public bool SeaNear, SaltLakeNear; }

        public void BaseField(double x0, double z0, int n, double step, Func<double, double, Node> node, double metresX, double metresZ, Base[] result)
            => BaseField(x0, z0, n, step, node, _ => metresX, metresZ, result);

        /// <summary>Caps polar discs at four times their north-south width to bound east-west block reach.</summary>
        public const int MaxDiscWidth = 4;

        /// <summary>Drainage base on a world-aligned lattice, measured at each row's latitude so chunk and column queries agree.</summary>
        public void BaseField(double x0, double z0, int n, double step, Func<double, double, Node> node, Func<double, double> metresXAt, double metresZ, Base[] result)
        {
            double rz = Math.Max(1, RadiusMetres / metresZ);
            double sx = Math.Max(1, Math.Round(rz / 3)), sz = sx;
            int kz = (int)Math.Ceiling(rz / sz);
            double xe = x0 + (n - 1) * step, ze = z0 + (n - 1) * step;
            int ix0 = (int)Math.Floor(x0 / sx), ix1 = (int)Math.Floor(xe / sx) + 1;
            int iz0 = (int)Math.Floor(z0 / sz), iz1 = (int)Math.Floor(ze / sz) + 1;
            int mw = ix1 - ix0 + 1, mh = iz1 - iz0 + 1;
            // each lattice row's reach along x (blocks) at its own latitude
            var rxRow = new double[mh];
            var kxRow = new int[mh];
            int kx = 0;
            for (int j = 0; j < mh; j++)
            {
                rxRow[j] = Math.Max(1, RadiusMetres / metresXAt((iz0 + j) * sz));
                kxRow[j] = Math.Min((int)Math.Ceiling(rxRow[j] / sx), MaxDiscWidth * kz);
                kx = Math.Max(kx, kxRow[j]);
            }
            int ex0 = ix0 - kx, ez0 = iz0 - kz, ew = mw + 2 * kx, eh = mh + 2 * kz;
            var e = new Node[ew * eh];
            for (int j = 0; j < eh; j++)
                for (int i = 0; i < ew; i++)
                    e[j * ew + i] = node((ex0 + i) * sx, (ez0 + j) * sz);
            var lv = new double[mw * mh];
            var sea = new double[mw * mh];
            var salt = new double[mw * mh];
            for (int j = 0; j < mh; j++)
                for (int i = 0; i < mw; i++)
                {
                    double lo = double.PositiveInfinity, rx = rxRow[j]; bool s = false, sl = false;
                    for (int dj = -kz; dj <= kz; dj++)
                        for (int di = -kxRow[j]; di <= kxRow[j]; di++)
                        {
                            double u = di * sx / rx, v = dj * sz / rz;
                            if (u * u + v * v > 1.0000001) continue;
                            var nd = e[(j + kz + dj) * ew + (i + kx + di)];
                            if (double.IsNaN(nd.Level)) continue;
                            if (nd.Level < lo) lo = nd.Level;
                            if (nd.Kind == Sea) s = true;
                            if (nd.Kind == SaltLake) sl = true;
                        }
                    lv[j * mw + i] = lo; sea[j * mw + i] = s ? 1 : 0; salt[j * mw + i] = sl ? 1 : 0;
                }
            for (int b = 0; b < n; b++)
                for (int a = 0; a < n; a++)
                {
                    double x = x0 + a * step, z = z0 + b * step;
                    double fx = x / sx - ix0, fz = z / sz - iz0;
                    int i = Math.Clamp((int)Math.Floor(fx), 0, mw - 2), j = Math.Clamp((int)Math.Floor(fz), 0, mh - 2);
                    double tx = fx - i, tz = fz - j;
                    double Lerp(double[] f) => (f[j * mw + i] * (1 - tx) + f[j * mw + i + 1] * tx) * (1 - tz) + (f[(j + 1) * mw + i] * (1 - tx) + f[(j + 1) * mw + i + 1] * tx) * tz;
                    result[b * n + a] = new Base { Level = Lerp(lv), SeaNear = Lerp(sea) >= 0.5, SaltLakeNear = Lerp(salt) >= 0.5 };
                }
        }


        public struct Column
        {
            /// <summary>Real elevation of the ground (m); under water, of the bed.</summary>
            public double Elevation;
            /// <summary>The drainage base here (m).</summary>
            public double Base;
            /// <summary>Precipitation over potential evaporation; NaN when unknown (humid).</summary>
            public double Aridity;
            /// <summary>Thickness-weighted k over TopMetres; NaN defaults to medium.</summary>
            public double TopK;
            /// <summary>Metres below the ground to the top of the first very-low or low layer under a more permeable one; NaN none.</summary>
            public double PerchedTop;
            /// <summary>Open water above the ground (sea, lake, river), and its surface (m).</summary>
            public bool Water;
            public double WaterSurface;
            /// <summary>Mapped wetland share (0..1); 0 means none.</summary>
            public double Wetland;
        }

        public struct Table
        {
            /// <summary>Real elevation of the table (m) and its depth below the ground (negative under open water).</summary>
            public double Elevation, Depth;
            /// <summary>Height above the drainage base (m), the k used, the dryness (0 humid, 1 desert) and the mapped wetland share.</summary>
            public double Hand, K, Dryness, Wetland;
            /// <summary>Perched on a tight layer; open water; raised by a mapped wetland.</summary>
            public bool Perched, Water, Wet;
        }

        public Table At(in Column c)
        {
            if (c.Water) return new Table { Elevation = c.WaterSurface, Depth = c.Elevation - c.WaterSurface, Water = true };
            double dry = Dryness(c.Aridity);
            double k0 = double.IsNaN(c.TopK) ? K[(int)Class.Medium] : c.TopK;
            double k = k0 + (1 - k0) * dry;
            double hand = Math.Max(0, c.Elevation - Math.Min(c.Base, c.Elevation));
            double depth = MinDepthMetres + k * hand + DesertDropMetres * dry * dry;
            bool perched = false;
            if (dry <= 0 && !double.IsNaN(c.PerchedTop) && c.PerchedTop <= PerchedWithinMetres && hand <= PerchedMaxHand && c.PerchedTop < depth)
            {
                depth = c.PerchedTop; perched = true;
            }
            // mapped wetlands lift low ground in any climate; the lift fades with height above drainage
            bool wet = false;
            if (c.Wetland > 0 && depth > MinDepthMetres)
            {
                double lift = Math.Min(1, c.Wetland / WetlandFullShare) * Math.Clamp(1 - hand / WetlandMaxHand, 0, 1);
                if (lift > 0)
                {
                    depth -= (depth - MinDepthMetres) * lift;
                    wet = true;
                    if (lift >= 1) perched = false;
                }
            }
            return new Table { Elevation = c.Elevation - depth, Depth = depth, Hand = hand, K = k, Dryness = dry, Wetland = c.Wetland, Perched = perched, Wet = wet };
        }

        /// <summary>Top-layer k and first tight-layer depth (m), read from a ground column.</summary>
        public void TopOf(GroundColumn col, string[] materialNames, out double topK, out double perchedTop)
        {
            topK = double.NaN; perchedTop = double.NaN;
            if (col == null || col.Count == 0) return;
            double from = 0, sum = 0, used = 0;
            bool permeableAbove = false;
            for (int i = 0; i < col.Count && from < TopMetres; i++)
            {
                double to = Math.Min(TopMetres, col.EndMetres[i]);
                var cls = OfMaterial(materialNames[col.Material[i]]);
                if (cls == Class.None) cls = Class.Medium;
                if (IsCrystallineMaterial(materialNames[col.Material[i]])) cls = Class.Fractured;
                if (to > from) { sum += K[(int)cls] * (to - from); used += to - from; }
                bool tight = cls is Class.VeryLow or Class.Low;
                if (tight && permeableAbove && double.IsNaN(perchedTop)) perchedTop = from;
                if (!tight) permeableAbove = true;
                from = col.EndMetres[i];
            }
            if (used > 0) topK = sum / used;
        }

        /// <summary>Block depth at a real depth (m), interpolated through preserved ground-layer boundaries.</summary>
        public static double BlocksAt(GroundColumn col, double metres, in DepthCurve curve)
        {
            if (col == null || col.Count == 0) return curve.Blocks(metres);
            double m0 = 0; int b0 = 0;
            for (int i = 0; i < col.Count; i++)
            {
                double m1 = col.EndMetres[i]; int b1 = col.End[i];
                if (metres < m1)
                {
                    if (b1 == int.MaxValue || double.IsInfinity(m1)) return b0 + curve.Blocks(metres) - curve.Blocks(m0);
                    return b0 + (m1 > m0 ? (metres - m0) / (m1 - m0) * (b1 - b0) : 0);
                }
                m0 = m1; b0 = b1;
            }
            return b0 + curve.Blocks(metres) - curve.Blocks(m0);
        }

        /// <summary>Real depth (m) at a block depth, the inverse of BlocksAt.</summary>
        public static double MetresAt(GroundColumn col, double blocks, in DepthCurve curve)
        {
            if (col == null || col.Count == 0) return curve.Metres(blocks);
            double m0 = 0; int b0 = 0;
            for (int i = 0; i < col.Count; i++)
            {
                double m1 = col.EndMetres[i]; int b1 = col.End[i];
                if (blocks < b1)
                {
                    // the open-ended basement follows the curve, shifted by the blocks kept thin layers added above it
                    if (b1 == int.MaxValue || double.IsInfinity(m1)) return curve.Metres(blocks - b0 + curve.Blocks(m0));
                    return m0 + (b1 > b0 ? (blocks - b0) / (b1 - b0) * (m1 - m0) : 0);
                }
                m0 = m1; b0 = b1;
            }
            return curve.Metres(blocks - b0 + curve.Blocks(m0));
        }

        /// <summary>Highest saturated block; open water uses its top, and non-desert tables cannot fall below drainage.</summary>
        public static int BlockY(in Table t, int top, double depthBlocks, double baseY, int waterTop)
        {
            if (t.Water) return waterTop;
            int y = top - (int)Math.Floor(Math.Max(0, depthBlocks));
            if (t.Dryness < 0.5 && !double.IsNaN(baseY)) y = Math.Max(y, (int)Math.Floor(baseY));
            return Math.Min(y, top);
        }


        /// <summary>One ground column sampled for aquifer rating.</summary>
        public struct Sample
        {
            /// <summary>Top ground block, the table's block Y, and the ground's and the table's real elevation (m).</summary>
            public int Top, TableY;
            public double Elevation, TableElevation;
            /// <summary>Salt: the column is sea floor; a salt flat or salt lake is here or within the radius; the sea is within the radius.</summary>
            public bool SeaFloor, SaltFlat, SeaNear;
        }

        public sealed class ChunkSums
        {
            /// <summary>Per-chunk rating, transmissivity (m2/day), saturated metres and salty metres.</summary>
            public readonly double[] Rating, Transmissivity, Saturated, Salty;
            internal readonly double[] T, Sat, Salt;
            public ChunkSums(int chunks)
            {
                Rating = new double[chunks]; Transmissivity = new double[chunks]; Saturated = new double[chunks]; Salty = new double[chunks];
                T = new double[chunks]; Sat = new double[chunks]; Salt = new double[chunks];
            }
        }

        /// <summary>Log-linear aquifer rating (0-100, without recharge) for transmissivity (m2/day).</summary>
        public double RatingOf(double t)
        {
            if (!(t > 0)) return 0;
            double l = Math.Log10(t);
            if (l <= ratingLogT[0]) return ratingValue[0];
            for (int i = 1; i < ratingLogT.Length; i++)
                if (l <= ratingLogT[i])
                    return ratingValue[i - 1] + (ratingValue[i] - ratingValue[i - 1]) * (l - ratingLogT[i - 1]) / (ratingLogT[i] - ratingLogT[i - 1]);
            return ratingValue[^1];
        }

        /// <summary>Adds one sampled column's saturated conductivity-thickness to each chunk.</summary>
        public void Accumulate(in Sample s, Func<int, byte> classAt, Func<int, double> metresAt, ChunkSums sums)
        {
            int chunks = sums.Rating.Length;
            Array.Clear(sums.T); Array.Clear(sums.Sat); Array.Clear(sums.Salt);
            double rockTop = double.NaN;
            int yTop = Math.Min(s.TableY, s.Top);
            // crystalline rock above the table still sets where the rock's fractured top begins
            for (int y = s.Top; y > yTop && y >= 1; y--)
            {
                byte b = classAt(y);
                if ((b & CrystallineBit) != 0) { rockTop = metresAt(s.Top - y); break; }
            }
            double mTop = metresAt(s.Top - yTop);
            for (int y = yTop; y >= 1; y--)
            {
                double mBottom = metresAt(s.Top - y + 1);
                byte b = classAt(y);
                int chunk = y >> 5;
                if ((b & 0x7f) != 0 && chunk < chunks)
                {
                    double thick = Math.Max(0, mBottom - mTop);
                    Evaluate(s, b, mTop, ref rockTop, out _, out double conductivity, out bool salt);
                    sums.T[chunk] += conductivity * thick;
                    sums.Sat[chunk] += thick;
                    if (salt) sums.Salt[chunk] += thick;
                }
                mTop = mBottom;
            }
            for (int i = 0; i < chunks; i++)
            {
                sums.Rating[i] += RatingOf(sums.T[i]);
                sums.Transmissivity[i] += sums.T[i];
                sums.Saturated[i] += sums.Sat[i];
                sums.Salty[i] += sums.Salt[i];
            }
        }

        /// <summary>Evaluates one saturated block's class, conductivity (m/day) and salinity; false for no ground.</summary>
        public bool Evaluate(in Sample s, byte b, double m, ref double rockTop, out Class cls, out double conductivity, out bool salty)
        {
            cls = (Class)(b & 0x7f); conductivity = 0; salty = false;
            if (cls == Class.None) return false;
            if ((b & CrystallineBit) != 0)
            {
                if (double.IsNaN(rockTop)) rockTop = m;
                if (m - rockTop < FracturedMetres) cls = Class.Fractured;
            }
            conductivity = Conductivity[(int)cls] / (1 + m / HalfConductivityMetres);
            salty = s.SeaFloor || s.SaltFlat || m > BrineBelowMetres
                || (s.SeaNear && s.Elevation - m < -GhybenHerzberg * Math.Max(0, s.TableElevation));
            return true;
        }

        /// <summary>Mean sampled aquifer rating (0-100) after recharge, and whether most saturated metres are salty.</summary>
        public void Rate(ChunkSums sums, int samples, double recharge, int[] rating, bool[] saltyOut)
        {
            for (int i = 0; i < sums.Rating.Length; i++)
            {
                double mean = sums.Rating[i] / Math.Max(1, samples);
                rating[i] = (int)Math.Clamp(Math.Round(mean * recharge, MidpointRounding.AwayFromZero), 0, 100);
                saltyOut[i] = sums.Saturated[i] > 0 && sums.Salty[i] * 2 > sums.Saturated[i];
            }
        }

        public string Describe(in Table t)
            => t.Water ? string.Format(CultureInfo.InvariantCulture, "open water: table at the water surface, {0:0.#} m", t.Elevation)
             : string.Format(CultureInfo.InvariantCulture, "table at {0:0.#} m, {1:0.##} m below the ground; {2:0.#} m above the drainage base, k {3:0.00}, dryness {4:0.00}{5}{6}",
                 t.Elevation, t.Depth, t.Hand, t.K, t.Dryness, t.Perched ? ", perched on a tight layer" : "",
                 t.Wetland > 0 ? string.Format(CultureInfo.InvariantCulture, "; mapped wetland {0:0}%{1}", 100 * t.Wetland, t.Wet ? " raises it" : "") : "");
    }
}
