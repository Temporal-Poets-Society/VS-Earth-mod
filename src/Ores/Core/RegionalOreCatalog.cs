using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace EarthMap.Core
{
    public sealed class RegionalOreCatalog
    {
        /// <summary>Saved ore-rules fix level, adopted at world start and not a generation gate.</summary>
        public const int Version = 3;
        public const int DataVersion = 1;
        public const int Width = 720, Height = 360, Cells = Width * Height;
        public sealed class FileData
        {
            public int Version { get; set; }
            public int Width { get; set; }
            public int Height { get; set; }
            public string DatasetId { get; set; }
            public Layer[] Layers { get; set; }
        }
        public sealed class Layer
        {
            public string Code { get; set; }
            public string Label { get; set; }
            public string[] Deposits { get; set; }
            public string Data { get; set; }
            // Per cell: observed, potential and deep evidence bytes, then a little-endian ushort minimum depth in metres; unpacked on first read.
            internal byte[] Grid => grid.Value;
            internal Lazy<byte[]> grid;
            internal int Index;
        }
        public readonly record struct Evidence(double Observed, double Potential, double Deep, int MinimumMetres)
        {
            public double Accessible(double depthBlocks, double metresPerBlock) => Math.Max(Math.Max(Observed, Potential), depthBlocks * metresPerBlock >= MinimumMetres ? Deep : 0);
            public double Any => Math.Max(Math.Max(Observed, Potential), Deep);
        }
        public IReadOnlyDictionary<string, Layer> Layers { get; }
        readonly Layer[] ordered;
        readonly Dictionary<string, string> deposits = new(StringComparer.Ordinal);
        public string DatasetId { get; }
        /// <summary>Hash of generation-relevant content only (format, layer codes, bindings and grids; not labels or dataset id).</summary>
        public string ContentHash { get; }
        public RegionalOreCatalog(string json)
        {
            var data = JsonSerializer.Deserialize<FileData>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (data?.Version != DataVersion || data.Width != Width || data.Height != Height || data.Layers == null || data.Layers.Length == 0 || string.IsNullOrWhiteSpace(data.DatasetId))
                throw new ArgumentException("Unsupported ore heat-map dataset");
            DatasetId = data.DatasetId;
            var layers = new Dictionary<string, Layer>(StringComparer.Ordinal);
            var list = new List<Layer>();
            using var sha = System.Security.Cryptography.SHA256.Create();
            var grid = new byte[Cells * 5];
            foreach (var l in data.Layers)
            {
                if (string.IsNullOrWhiteSpace(l.Code) || !layers.TryAdd(l.Code, l)) throw new ArgumentException("Duplicate/missing ore resource");
                string packed = l.Data;
                Unpack(packed, grid);
                l.grid = new Lazy<byte[]>(() => { var g = new byte[Cells * 5]; Unpack(packed, g); return g; });
                foreach (string d in l.Deposits ?? Array.Empty<string>())
                    if (!deposits.TryAdd(d, l.Code)) throw new ArgumentException("Ambiguous ore deposit binding: " + d);
                l.Index = list.Count; list.Add(l);
                byte[] head = System.Text.Encoding.UTF8.GetBytes(l.Code + "|" + string.Join(",", (l.Deposits ?? Array.Empty<string>()).OrderBy(s => s, StringComparer.Ordinal)) + "\n");
                sha.TransformBlock(head, 0, head.Length, null, 0);
                sha.TransformBlock(grid, 0, grid.Length, null, 0);
            }
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            ContentHash = Convert.ToHexString(sha.Hash);
            ordered = list.ToArray();
            Layers = layers;
        }
        /// <summary>A layer's grid from its base64 gzip text into <paramref name="into"/> (exactly that size).</summary>
        static void Unpack(string packed, byte[] into)
        {
            using var input = new MemoryStream(Convert.FromBase64String(packed ?? ""));
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            gzip.ReadExactly(into);
            if (gzip.ReadByte() != -1) throw new ArgumentException("Oversize ore evidence grid");
        }
        public string ResourceFor(string deposit) => deposit != null && deposits.TryGetValue(deposit, out string c) ? c : null;
        public int LayerIndex(string code) => code != null && Layers.TryGetValue(code, out var l) ? l.Index : -1;
        public int LayerCount => ordered.Length;

        static int WrapX(int x) { x %= Width; return x < 0 ? x + Width : x; }
        /// <summary>Nearest-cell evidence (reports and tests). Generation uses <see cref="Heat"/>.</summary>
        public Evidence At(string code, double lat, double lon, bool outside = false)
        {
            if (outside || !double.IsFinite(lat) || !double.IsFinite(lon) || Math.Abs(lat) > 90 || code == null || !Layers.TryGetValue(code, out var l)) return default;
            lon = (lon + 180) % 360; if (lon < 0) lon += 360;
            int x = Math.Clamp((int)(lon * 2), 0, Width - 1), y = Math.Clamp((int)((90 - lat) * 2), 0, Height - 1);
            return CellEvidence(l.Grid, y * Width + x);
        }
        static Evidence CellEvidence(byte[] g, int i) => new(g[i] / 255.0, g[Cells + i] / 255.0, g[2 * Cells + i] / 255.0, g[3 * Cells + i * 2] | g[3 * Cells + i * 2 + 1] << 8);
        static double CellHeat(byte[] g, int i, double depthMetres)
        {
            int shallow = Math.Max(g[i], g[Cells + i]);
            if (g[2 * Cells + i] > shallow && depthMetres >= (g[3 * Cells + i * 2] | g[3 * Cells + i * 2 + 1] << 8)) shallow = g[2 * Cells + i];
            return shallow / 255.0;
        }
        /// <summary>
        /// Bilinearly interpolated, depth-accessible evidence (0..1). Cell centres sit at ((x+.5)/2-180, 90-(y+.5)/2);
        /// longitude wraps, latitude clamps. Accessibility is evaluated per cell, then interpolated. No allocation.
        /// </summary>
        public double Heat(int layer, double lat, double lon, double depthBlocks, double metresPerBlock)
        {
            if ((uint)layer >= (uint)ordered.Length || !double.IsFinite(lat) || !double.IsFinite(lon) || Math.Abs(lat) > 90) return 0;
            byte[] g = ordered[layer].Grid;
            double fx = (lon + 180) * 2 - .5, fy = (90 - lat) * 2 - .5;
            double x0f = Math.Floor(fx), y0f = Math.Floor(fy);
            double tx = fx - x0f, ty = fy - y0f;
            int x0 = WrapX((int)x0f), x1 = WrapX((int)x0f + 1);
            int y0 = (int)y0f, y1 = y0 + 1;
            if (y0 < 0) { y0 = y1 = 0; ty = 0; }
            else if (y1 > Height - 1) { y0 = y1 = Height - 1; ty = 0; }
            double m = Math.Max(0, depthBlocks) * metresPerBlock;
            double a = CellHeat(g, y0 * Width + x0, m), b = CellHeat(g, y0 * Width + x1, m);
            double c = CellHeat(g, y1 * Width + x0, m), d = CellHeat(g, y1 * Width + x1, m);
            return (a + (b - a) * tx) * (1 - ty) + (c + (d - c) * tx) * ty;
        }

        // The basis must stay 216613626, not FNV-1a's 2166136261, because every deposit's salt is derived from it.
        public static int StableCode(string code)
        {
            unchecked { int h = 216613626; foreach (char c in code ?? "") h = (h ^ c) * 16777619; return h; }
        }
        // Explicit gameplay prior, not an estimate of measured geological grade.
        const double GradeExponentBase = 2.8;
        const int GradeEvidenceWeight = 2;
        const double GradeBiasWeight = 1.5;
        const double GradeMinimumExponent = .3;
        const int GradeMaximumExponent = 5;
        public static double GradeQuantile(double uniform, double evidence, double bias) => Math.Pow(Math.Clamp(uniform, 0, 1), Math.Clamp(GradeExponentBase - GradeEvidenceWeight * evidence - GradeBiasWeight * bias, GradeMinimumExponent, GradeMaximumExponent));
        public static int GradeIndex(double quantile, int count) => Math.Clamp((int)(quantile * count), 0, Math.Max(0, count - 1));
        public static bool InColumn(int x, int z, int cx, int cz) => x >= cx * 32 && x < (cx + 1) * 32 && z >= cz * 32 && z < (cz + 1) * 32;
    }
}
