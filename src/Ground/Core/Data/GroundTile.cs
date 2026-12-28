using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace EarthMap.Core
{
    /// <summary>A self-describing EGT1 raster tile with lazily unpacked cells and a shared unpacked-memory budget.</summary>
    public sealed class GroundTile
    {
        public string Name, Source, Licence;
        public double West, North, Step;
        public int Nx, Ny;
        public readonly List<Field> Fields = new();

        public sealed class Field
        {
            public string Name;
            public bool Category;
            public string[] Legend;
            public double Scale = 1, Offset;
            /// <summary>"curve": "log1p": the scaled value v stands for exp(v) - 1 (depths log-coded in one byte); interpolated in v.</summary>
            public bool Log1p;
            internal int Index, Size, Start;
            internal double Nodata;
            internal bool NodataNaN;
        }

        sealed class Planes { public Array[] Arrays; public long Bytes; }

        byte[] packed; int bodyOffset, bodyLength;
        // tiles of a set read from a file (ReadAllFromFile): the body stays on disk until a column inside needs it
        string filePath; long fileBodyOffset;
        volatile Planes planes;
        long lastUse;
        readonly object gate = new();

        /// <summary>Memory for unpacked tiles across all ground tiles of the process (default 192 MB).</summary>
        public static long BudgetBytes = 192L << 20;
        static readonly object cacheGate = new();
        // Weak references keep the cache budget from retaining closed worlds' tiles.
        static readonly List<(WeakReference<GroundTile> Tile, long Bytes)> unpacked = new();
        static long unpackedBytes, clock;

        /// <summary>Tiles in memory now and their bytes (tests and logs).</summary>
        public static (int Tiles, long Bytes) Unpacked { get { lock (cacheGate) { DropCollected(); return (unpacked.Count, unpackedBytes); } } }

        // Call with cacheGate held.
        static void DropCollected()
        {
            for (int i = unpacked.Count - 1; i >= 0; i--)
            {
                if (unpacked[i].Tile.TryGetTarget(out _)) continue;
                unpackedBytes -= unpacked[i].Bytes;
                unpacked.RemoveAt(i);
            }
        }

        /// <summary>A file holding one tile (EGT1) or a tile set (EGTS: count, then length-prefixed EGT1 tiles).</summary>
        public static List<GroundTile> ReadAll(byte[] file)
        {
            if (file != null && file.Length >= 8 && Encoding.ASCII.GetString(file, 0, 4) == "EGTS")
            {
                int count = (int)BitConverter.ToUInt32(file, 4), o = 8;
                // Refuse impossible counts before allocating; each tile needs at least 12 bytes.
                if (count < 0 || count > (file.Length - 8) / 12) throw new FormatException("ground tile set holds a damaged count (" + count + ")");
                var list = new List<GroundTile>(count);
                for (int i = 0; i < count; i++)
                {
                    if (o + 4 > file.Length) throw new FormatException("ground tile set is truncated");
                    int len = (int)BitConverter.ToUInt32(file, o);
                    if (len < 8 || o + 4 + len > file.Length) throw new FormatException("ground tile set is truncated");
                    list.Add(Read(file, o + 4, len, false));
                    o += 4 + len;
                }
                if (o != file.Length) throw new FormatException("ground tile set has trailing bytes");
                return list;
            }
            return new List<GroundTile> { Read(file) };
        }

        /// <summary>A tile set (or one tile) in a file, read lazily: only the headers now, each tile's cells from the file the
        /// first time a column inside it is generated (sets of hundreds of MB never sit in memory whole).</summary>
        public static List<GroundTile> ReadAllFromFile(string path)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var br = new BinaryReader(fs);
            var list = new List<GroundTile>();
            GroundTile Next(long start, long length)
            {
                fs.Position = start;
                byte[] head8 = br.ReadBytes(8);
                if (head8.Length < 8) throw new FormatException("ground tile set is truncated");
                int headLength = (int)BitConverter.ToUInt32(head8, 4);
                if (headLength <= 0 || 8L + headLength > length) throw new FormatException("ground tile header is truncated");
                byte[] buf = new byte[8 + headLength];
                Buffer.BlockCopy(head8, 0, buf, 0, 8);
                if (fs.Read(buf, 8, headLength) != headLength) throw new FormatException("ground tile header is truncated");
                var t = Read(buf, 0, (int)length, false);
                t.packed = null; t.filePath = path; t.fileBodyOffset = start + 8 + headLength;
                return t;
            }
            byte[] magic = br.ReadBytes(8);
            if (magic.Length == 8 && Encoding.ASCII.GetString(magic, 0, 4) == "EGTS")
            {
                int count = (int)BitConverter.ToUInt32(magic, 4);
                long o = 8;
                for (int i = 0; i < count; i++)
                {
                    if (o + 4 > fs.Length) throw new FormatException("ground tile set is truncated");
                    fs.Position = o;
                    long len = br.ReadUInt32();
                    if (len < 8 || o + 4 + len > fs.Length) throw new FormatException("ground tile set is truncated");
                    list.Add(Next(o + 4, len));
                    o += 4 + len;
                }
                if (o != fs.Length) throw new FormatException("ground tile set has trailing bytes");
            }
            else list.Add(Next(0, fs.Length));
            return list;
        }

        /// <summary>One EGT1 tile, unpacked once here to check it.</summary>
        public static GroundTile Read(byte[] file) => Read(file, 0, file?.Length ?? 0, true);

        static GroundTile Read(byte[] file, int start, int length, bool check)
        {
            if (file == null || length < 8 || Encoding.ASCII.GetString(file, start, 4) != "EGT1") throw new FormatException("not an Earth ground tile");
            int headLength = (int)BitConverter.ToUInt32(file, start + 4);
            if (headLength <= 0 || 8 + headLength > length) throw new FormatException("ground tile header is truncated");
            using var doc = JsonDocument.Parse(new ReadOnlyMemory<byte>(file, start + 8, headLength));
            var h = doc.RootElement;
            var t = new GroundTile
            {
                Name = h.GetProperty("name").GetString(), Source = Str(h, "source"), Licence = Str(h, "licence"),
                West = h.GetProperty("west").GetDouble(), North = h.GetProperty("north").GetDouble(), Step = h.GetProperty("step").GetDouble(),
                Nx = h.GetProperty("nx").GetInt32(), Ny = h.GetProperty("ny").GetInt32(),
                packed = file, bodyOffset = start + 8 + headLength, bodyLength = length - 8 - headLength,
            };
            if (t.Nx < 1 || t.Ny < 1 || !(t.Step > 0)) throw new FormatException("ground tile " + t.Name + " has an invalid grid");
            // a damaged header must not wrap the cell count or the body size (EA-0289)
            if ((long)t.Nx * t.Ny > MaxBodyBytes) throw new FormatException("ground tile " + t.Name + " has an invalid grid");
            int n = t.Nx * t.Ny;
            long o = 0;
            foreach (var e in h.GetProperty("fields").EnumerateArray())
            {
                string type = e.GetProperty("type").GetString();
                var f = new Field
                {
                    Name = e.GetProperty("name").GetString(),
                    Scale = e.TryGetProperty("scale", out var s) ? s.GetDouble() : 1,
                    Offset = e.TryGetProperty("offset", out var off) ? off.GetDouble() : 0,
                    Category = e.TryGetProperty("interp", out var ip) && ip.GetString() == "category",
                    Log1p = e.TryGetProperty("curve", out var cv) && cv.GetString() == "log1p",
                    Index = t.Fields.Count, Start = (int)o,
                };
                var nd = e.GetProperty("nodata");
                if (nd.ValueKind == JsonValueKind.String) f.NodataNaN = true; else f.Nodata = nd.GetDouble();
                if (e.TryGetProperty("legend", out var lg)) f.Legend = lg.EnumerateArray().Select(x => string.Intern(x.GetString())).ToArray();
                if (f.Category && f.Legend == null) throw new FormatException($"ground tile {t.Name}: category field {f.Name} has no legend");
                f.Size = type switch { "u8" => 1, "u16" => 2, "i16" => 2, "f32" => 4, _ => throw new FormatException($"ground tile {t.Name}: unknown type {type}") };
                if (type == "i16") f.Size = -2;
                o += (long)n * Math.Abs(f.Size);
                if (o > MaxBodyBytes) throw new FormatException($"ground tile {t.Name} describes more than {MaxBodyBytes} bytes of cells");
                t.Fields.Add(f);
            }
            t.bodyBytes = (int)o;
            if (check) t.Unpack();
            return t;
        }
        static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.GetString() : "";
        int bodyBytes;
        /// <summary>The most unpacked bytes a tile may describe (the largest array .NET gives a byte[]).</summary>
        const long MaxBodyBytes = 0x7FFFFFC7;

        Planes Unpack()
        {
            byte[] body, src = packed;
            int srcOffset = bodyOffset;
            if (src == null)
            {
                src = new byte[bodyLength]; srcOffset = 0;
                using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                fs.Position = fileBodyOffset;
                int got = 0;
                while (got < bodyLength) { int r = fs.Read(src, got, bodyLength - got); if (r <= 0) throw new FormatException($"ground tile {Name} is truncated in {filePath}"); got += r; }
            }
            // Inflated straight into an array of the size the header describes, and no further: no growing
            // stream and copy of it (three large-object copies a tile became two), and a damaged tile can't inflate without end
            body = new byte[bodyBytes];
            using (var z = new ZLibStream(new MemoryStream(src, srcOffset, bodyLength), CompressionMode.Decompress))
            {
                int got = 0, r;
                while (got < body.Length && (r = z.Read(body, got, body.Length - got)) > 0) got += r;
                if (got != body.Length) throw new FormatException($"ground tile {Name} holds {got} bytes, its header describes {bodyBytes}");
                if (z.Read(new byte[1], 0, 1) > 0) throw new FormatException($"ground tile {Name} holds more than the {bodyBytes} bytes its header describes");
            }
            int n = Nx * Ny;
            var arrays = new Array[Fields.Count];
            foreach (var f in Fields)
            {
                Array a = f.Size switch { 1 => new byte[n], 2 => new ushort[n], -2 => new short[n], _ => new float[n] };
                Buffer.BlockCopy(body, f.Start, a, 0, n * Math.Abs(f.Size));
                arrays[f.Index] = a;
            }
            return new Planes { Arrays = arrays, Bytes = body.Length };
        }

        /// <summary>The tile's cells, unpacked if needed; the result stays valid for the caller even if the tile is packed
        /// again meanwhile.</summary>
        Planes Cells()
        {
            var p = planes;
            long tick = Interlocked.Increment(ref clock);
            Volatile.Write(ref lastUse, tick);
            if (p != null) return p;
            lock (gate)
            {
                p = planes;
                if (p != null) return p;
                p = Unpack();
                planes = p;
            }
            lock (cacheGate)
            {
                DropCollected();
                unpacked.Add((new WeakReference<GroundTile>(this), p.Bytes));
                unpackedBytes += p.Bytes;
                while (unpackedBytes > BudgetBytes && unpacked.Count > 1)
                {
                    // the least recently used tile (the first of equals) is packed again
                    int oldest = -1;
                    GroundTile oldestTile = null;
                    for (int i = 0; i < unpacked.Count; i++)
                    {
                        if (!unpacked[i].Tile.TryGetTarget(out var t) || t == this) continue;
                        if (oldestTile == null || Volatile.Read(ref t.lastUse) < Volatile.Read(ref oldestTile.lastUse)) { oldest = i; oldestTile = t; }
                    }
                    if (oldestTile == null) break;
                    oldestTile.planes = null;
                    unpackedBytes -= unpacked[oldest].Bytes;
                    unpacked.RemoveAt(oldest);
                }
            }
            return p;
        }

        /// <summary>Stored value at a cell, or NaN for nodata.</summary>
        static double Raw(Planes p, Field f, int i)
        {
            // by the field's own type, not by testing the array: the runtime lets a short[] pass as a ushort[] (and back), so a
            // test of the array read every signed 16-bit cell as unsigned (-32768, the usual nodata, came back as 32768)
            var arr = p.Arrays[f.Index];
            double v = f.Size switch { 1 => ((byte[])arr)[i], 2 => ((ushort[])arr)[i], -2 => ((short[])arr)[i], _ => ((float[])arr)[i] };
            if (f.NodataNaN ? double.IsNaN(v) : v == f.Nodata) return double.NaN;
            return v;
        }

        public bool Contains(double lat, double lon) => lon >= West && lon < West + Nx * Step && lat <= North && lat > North - Ny * Step;

        /// <summary>The value of the cell that holds a position, without interpolation (NaN where it has none); false outside
        /// the tile. <see cref="GroundData"/>'s seamless numbers interpolate between cells of neighbouring tiles with it.</summary>
        public bool TryCell(Field f, double lat, double lon, out double value)
        {
            if (!TryCellCoded(f, lat, lon, out value)) return false;
            if (f.Log1p) value = Math.Exp(value) - 1;
            return true;
        }

        /// <summary>As <see cref="TryCell"/>, but a log-coded value stays coded (the scaled v, not exp(v) - 1).</summary>
        internal bool TryCellCoded(Field f, double lat, double lon, out double value)
        {
            value = double.NaN;
            if (!Contains(lat, lon)) return false;
            int i = Math.Clamp((int)Math.Floor((lon - West) / Step), 0, Nx - 1), j = Math.Clamp((int)Math.Floor((North - lat) / Step), 0, Ny - 1);
            double raw = Raw(Cells(), f, j * Nx + i);
            if (double.IsNaN(raw)) return true;
            value = raw * f.Scale + f.Offset;
            return true;
        }

        /// <summary>Bilinear over the cell centres; nodata corners drop out (their weight goes to the others).</summary>
        public bool TryLinear(Field f, double lat, double lon, out double value)
        {
            value = double.NaN;
            if (!Contains(lat, lon)) return false;
            double fx = Math.Clamp((lon - West) / Step - .5, 0, Nx - 1), fy = Math.Clamp((North - lat) / Step - .5, 0, Ny - 1);
            int x0 = Math.Min((int)fx, Nx - 1), y0 = Math.Min((int)fy, Ny - 1);
            int x1 = Math.Min(x0 + 1, Nx - 1), y1 = Math.Min(y0 + 1, Ny - 1);
            var p = Cells();
            double tx = fx - x0, ty = fy - y0, sum = 0, weight = 0;
            void Add(int x, int y, double w)
            {
                if (w <= 0) return;
                double v = Raw(p, f, y * Nx + x);
                if (double.IsNaN(v)) return;
                sum += v * w; weight += w;
            }
            Add(x0, y0, (1 - tx) * (1 - ty)); Add(x1, y0, tx * (1 - ty)); Add(x0, y1, (1 - tx) * ty); Add(x1, y1, tx * ty);
            if (weight < 1e-9) return false;
            value = sum / weight * f.Scale + f.Offset;
            if (f.Log1p) value = Math.Exp(value) - 1;
            return true;
        }

        /// <summary>The category at a place's warped position (<see cref="Warp"/>), so the tile's cells never show as squares.</summary>
        /// <remarks>Where the warp leaves the tile, the unwarped position is read here (ground rules 1-2, frozen): along a
        /// tile's edge that leaves a straight seam where the neighbouring tile comes later in the stack. Ground
        /// rules 3 reads the warped position in whichever tile of the set holds it (<see cref="GroundData.Seamless"/>).</remarks>
        public bool TryCategory(Field f, double lat, double lon, double wt, double wl, out string name)
        {
            name = null;
            if (!Contains(wt, wl)) { wl = lon; wt = lat; if (!Contains(wt, wl)) return false; }
            return CategoryAt(f, wt, wl, out name);
        }

        /// <summary>The warped position of a place for this tile's cell size: about 0.8 cell (at most 0.14 degree) with a
        /// wavelength of about 1.7 cells (at most 0.35 degree); <paramref name="salt"/> per field.</summary>
        /// <param name="acrossDateLine">Ground rules 4 (EA-0288): the noise reads <see cref="UnbrokenLongitude"/>, and the
        /// warped longitude is wrapped into -180..180, so a warp across ±180° lands in the tile on the other side.</param>
        internal void Warp(double lat, double lon, long seed, int salt, bool acrossDateLine, out double wlat, out double wlon)
        {
            // TileWarp stays shared by frozen and current category sampling.
            const double TileWarpWaveCells = 1.7, TileWarpMaxWaveDegrees = .35, TileWarpAmplitudeCells = .8, TileWarpMaxAmplitudeDegrees = .14, TileWarpLatitudeFactor = .75;
            const int TileWarpLatitudeSaltOffset = 1;
            double wave = Math.Min(TileWarpWaveCells * Step, TileWarpMaxWaveDegrees), amp = Math.Min(TileWarpAmplitudeCells * Step, TileWarpMaxAmplitudeDegrees);
            double u = (acrossDateLine ? UnbrokenLongitude(lon) : lon) / wave, v = lat / wave;
            wlon = lon + (StableHash.Noise(u, v, seed, salt) * 2 - 1) * amp;
            wlat = lat + (StableHash.Noise(u, v, seed, salt + TileWarpLatitudeSaltOffset) * 2 - 1) * amp * TileWarpLatitudeFactor;
            if (acrossDateLine) wlon = wlon >= 180 ? wlon - 360 : wlon < -180 ? wlon + 360 : wlon;
        }

        /// <summary>Where the ground's noise cuts the Earth (ground rules 4): the world's seam, EarthLayout.SeamLon (decision
        /// 0019), kept here as a copy because Ground may not depend on Root (GroundColumnsTests checks they agree).</summary>
        internal const double NoiseSeamLongitude = -169.25;

        /// <summary>Longitude counted on from 180° west of the seam (-169.25..190.75), so noise of it runs unbroken across ±180°
        /// and breaks only at the seam, which the world itself is cut along.</summary>
        internal static double UnbrokenLongitude(double lon) => lon < NoiseSeamLongitude ? lon + 360 : lon;

        /// <summary>The category of the cell at a position inside the tile (<see cref="Contains"/>); false for nodata.</summary>
        public bool CategoryAt(Field f, double lat, double lon, out string name)
        {
            name = null;
            int i = Math.Clamp((int)Math.Floor((lon - West) / Step), 0, Nx - 1), j = Math.Clamp((int)Math.Floor((North - lat) / Step), 0, Ny - 1);
            double raw = Raw(Cells(), f, j * Nx + i);
            if (double.IsNaN(raw) || raw < 0 || raw >= f.Legend.Length) return false;
            name = f.Legend[(int)raw];
            return true;
        }

        /// <summary>The scaled value of one cell (column <paramref name="i"/>, row <paramref name="j"/> from the north), unwarped; NaN for nodata.</summary>
        public double ValueAtCell(Field f, int i, int j)
        {
            if (i < 0 || i >= Nx || j < 0 || j >= Ny) return double.NaN;
            double raw = Raw(Cells(), f, j * Nx + i);
            if (double.IsNaN(raw)) return double.NaN;
            double v = raw * f.Scale + f.Offset;
            return f.Log1p ? Math.Exp(v) - 1 : v;
        }

        /// <summary>The category of one cell (column <paramref name="i"/>, row <paramref name="j"/> from the north), unwarped; null for nodata.</summary>
        public string CategoryAtCell(Field f, int i, int j)
        {
            if (i < 0 || i >= Nx || j < 0 || j >= Ny) return null;
            double raw = Raw(Cells(), f, j * Nx + i);
            return double.IsNaN(raw) || raw < 0 || raw >= f.Legend.Length ? null : f.Legend[(int)raw];
        }
    }
}
