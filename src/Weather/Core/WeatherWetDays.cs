using System;
using System.IO;
using System.IO.Compression;

namespace EarthMap.Core
{
    /// <summary>
    /// (Weather rules 12, EA-0094) How many days the rain falls on, place by place: the wet-day lever (-1..1,
    /// WeatherModel.WetDayMix) for each 2° land cell and month, from earthdata/weatherwetdays.bin. WeatherTests wetbake fits
    /// it so that the model's share of days with 0.1 mm or more lies halfway between its own and CRU TS 4.08's wet-day
    /// frequency (1991-2020; Climatic Research Unit, University of East Anglia, Open Government Licence v3;
    /// tools/bake_wetdays.py): against GHCN-Daily's stations the two are about equally far off, and halfway is nearer than
    /// either. The sea and the ice caps have none. Immutable and thread-safe; no Vintage Story types.
    /// </summary>
    public sealed class WeatherWetDays
    {
        public const string FileName = "weatherwetdays.bin";
        /// <summary>A cell with no value.</summary>
        public const byte None = 255;
        /// <summary>The stored lever's scale: a byte b is b / 125 - 1 (0 is -1, 125 is 0, 250 is 1).</summary>
        public const double Scale = 125;
        /// <summary>The land cells' weight from which a place takes their lever in full (below, faded to 0 toward the sea).</summary>
        const double LandFull = 0.5;

        readonly int w, h;
        readonly double step;
        readonly byte[] v;   // [month][row][column], rows from the north

        WeatherWetDays(int w, int h, double step, byte[] v) { this.w = w; this.h = h; this.step = step; this.v = v; }

        public int Width => w;
        public int Height => h;

        /// <summary>The file: "EMWD", version 1, width, height, the cell's size in hundredths of a degree, then brotli of the
        /// twelve months' bytes.</summary>
        public static WeatherWetDays Read(Stream s)
        {
            byte[] file = EarthBinary.ReadAll(s);
            EarthBinary.Expect(file, "EMWD", 20, FileName);
            int version = BitConverter.ToInt32(file, 4), w = BitConverter.ToInt32(file, 8), h = BitConverter.ToInt32(file, 12), cent = BitConverter.ToInt32(file, 16);
            if (version != 1 || w <= 0 || h <= 0 || cent <= 0 || Math.Abs(w * cent - 36000) > 0 || Math.Abs(h * cent - 18000) > 0)
                throw new InvalidDataException(FileName + ": unsupported layout");
            byte[] raw = EarthBinary.Unbrotli(file, 20, file.Length - 20, checked(12 * w * h), FileName);
            return new WeatherWetDays(w, h, cent / 100.0, raw);
        }

        public static byte[] Write(int w, int h, int cent, byte[] values)
        {
            if (values.Length != 12 * w * h) throw new ArgumentException("12 months of w x h");
            using var ms = new MemoryStream();
            ms.Write(System.Text.Encoding.ASCII.GetBytes("EMWD"));
            ms.Write(BitConverter.GetBytes(1));
            ms.Write(BitConverter.GetBytes(w));
            ms.Write(BitConverter.GetBytes(h));
            ms.Write(BitConverter.GetBytes(cent));
            using (var b = new BrotliStream(ms, CompressionLevel.SmallestSize, true)) b.Write(values);
            return ms.ToArray();
        }

        /// <summary>The fitted lever here in a month (0, January .. 11), NaN where there is none.</summary>
        public double MonthAt(int month, double lat, double lon)
        {
            double fr = (90 - lat) / step - 0.5, fc = (lon + 180) / step - 0.5;
            int r0 = (int)Math.Floor(fr), c0 = (int)Math.Floor(fc);
            double tr = fr - r0, tc = fc - c0, sum = 0, weight = 0;
            for (int dr = 0; dr <= 1; dr++)
                for (int dc = 0; dc <= 1; dc++)
                {
                    int r = Math.Clamp(r0 + dr, 0, h - 1), c = ((c0 + dc) % w + w) % w;
                    byte b = v[(month * h + r) * w + c];
                    if (b == None) continue;
                    double wt = (dr == 0 ? 1 - tr : tr) * (dc == 0 ? 1 - tc : tc);
                    sum += wt * b; weight += wt;
                }
            // toward the sea the lever fades to 0 (the model's own mix) with the land cells' weight, so nothing steps along a coast
            if (weight <= 0) return double.NaN;
            return (sum / weight / Scale - 1) * WeatherNoise.SmoothStep(0, LandFull, weight);
        }

        /// <summary>The lever at a place and time of year (0..1 through the year), linear between the months' middles; NaN
        /// where there is none.</summary>
        public double At(double lat, double lon, double yearRel)
        {
            double m = yearRel * 12 - 0.5;
            int m0 = (int)Math.Floor(m);
            double t = m - m0;
            double a = MonthAt((m0 % 12 + 12) % 12, lat, lon), b = MonthAt(((m0 + 1) % 12 + 12) % 12, lat, lon);
            if (double.IsNaN(a)) return b;
            if (double.IsNaN(b)) return a;
            return a + (b - a) * t;
        }
    }
}
