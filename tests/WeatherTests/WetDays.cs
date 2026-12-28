using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using EarthMap.Core;

namespace EarthMap.Tests
{
    /// <summary>(EA-0094) The days with rain: the bake of the wet-day map, its measure against the stations, and the check.</summary>
    static partial class Program
    {
        /// <summary>
        /// Rules 12 against 11 at stations far from their records (GHCN-Daily 1991-2020, share of days with 0.1 mm or more): the
        /// wet-day map takes the rain's days nearer theirs and leaves its hours.
        /// </summary>
        static void CheckRainyDays(EarthData data, EarthGeometry geo)
        {
            Console.WriteLine("days with rain at the stations (real / rules 11 / rules 12)");
            var stations = new (string name, double lat, double lon, int month, double real)[]
            {
                ("Perth, July", -31.93, 115.98, 7, 0.536), ("Perth, September", -31.93, 115.98, 9, 0.448),
                ("Seattle, January", 47.55, -122.31, 1, 0.609), ("Seattle, December", 47.55, -122.31, 12, 0.590),
                ("Santiago, June", -33.43, -70.68, 6, 0.183), ("Santiago, May", -33.43, -70.68, 5, 0.141),
                ("Sacramento, November", 38.56, -121.42, 11, 0.227), ("Kansas City, December", 39.13, -94.59, 12, 0.150),
                ("Kansas City, February", 39.13, -94.59, 2, 0.166),
            };
            const int Years = 40, PerDay = 48;
            (double days, double hours)[] Measure(int rules)
            {
                var m = NewModel(data.Weather, geo, new WeatherSettings { DaysPerYear = DaysPerYear, HoursPerDay = HoursPerDay, Rules = rules }, 12345);
                return stations.AsParallel().AsOrdered().Select(st =>
                {
                    Pos(geo, st.lat, st.lon, out double x, out double z);
                    int first = (int)((st.month - 1) * DaysPerYear / 12), days = (int)(DaysPerYear / 12), wet = 0, rain = 0;
                    for (int y = 0; y < Years; y++)
                        for (int d = 0; d < days; d++)
                        {
                            double mm = 0;
                            for (int q = 0; q < PerDay; q++)
                            {
                                double rate = WeatherModel.RainMmPerHour(m.RainSample(x, z, (y * DaysPerYear + first + d + (double)q / PerDay) * HoursPerDay));
                                if (rate > 0) rain++;
                                mm += rate * HoursPerDay / PerDay;
                            }
                            if (mm >= 0.1) wet++;
                        }
                    return (wet / (double)(Years * days), rain / (double)(Years * days * PerDay));
                }).ToArray();
            }
            var before = Measure(11);
            var now = Measure(12);
            for (int i = 0; i < stations.Length; i++)
                Console.WriteLine(string.Format(Ci, "  {0}: {1:0.00} / {2:0.00} / {3:0.00}; rain hours {4:0.000} / {5:0.000}", stations[i].name, stations[i].real, before[i].days, now[i].days, before[i].hours, now[i].hours));
            double Rms((double days, double hours)[] v) => Math.Sqrt(v.Select((a, i) => (a.days - stations[i].real) * (a.days - stations[i].real)).Average());
            Check(Rms(now) < 0.7 * Rms(before), string.Format(Ci, "EA-0094: the days with rain are nearer the records (rms {0:0.000}, {1:0.000} before)", Rms(now), Rms(before)));
            Check(Math.Abs(now.Average(a => a.hours) - before.Average(a => a.hours)) < 0.01, "EA-0094: the rain falls for as many hours as before");
        }

        /// <summary>
        /// (Weather rules 12, EA-0094) Bakes earthdata/weatherwetdays.bin: for every 2° land cell of the target table
        /// (tools/bake_wetdays.py: lat, lon, month, CRU's share of days with 0.1 mm or more), the model's share of such days
        /// with its own mix and with a range of wet-day levers (WeatherModel.WetDayMix; 30 game years, 48 samples a day, the
        /// newest rules without the map), and per month the lever that puts it halfway to CRU's (WetBlend), interpolated; the
        /// cell's month keeps no value (rules 8's mix) where the model is within WetKeep of that already or the month is
        /// nearly dry.
        /// </summary>
        static void WetBake(EarthData data, EarthGeometry geo, string path, string outPath)
        {
            const double WetBlend = 0.5, WetKeep = 0.01, Step = 2;
            double[] shares = { -1, -0.75, -0.5, -0.25, 0, 0.25, 0.5, 0.75, 1 };   // the lever (WeatherModel.WetDayMix)
            var cells = File.ReadAllLines(path).Skip(1).Select(l => l.Split('\t'))
                .GroupBy(c => (lat: double.Parse(c[0], Ci), lon: double.Parse(c[1], Ci)))
                .Select(g => (g.Key.lat, g.Key.lon, target: g.OrderBy(c => int.Parse(c[2])).Select(c => double.Parse(c[3], Ci)).ToArray())).ToList();
            int w = (int)(360 / Step), h = (int)(180 / Step);
            var values = Enumerable.Repeat(WeatherWetDays.None, 12 * w * h).ToArray();
            WeatherModel Model(double fast)
            {
                var m = NewModel(data.Weather, geo, new WeatherSettings { DaysPerYear = DaysPerYear, HoursPerDay = HoursPerDay, Rules = 11 }, 12345);
                if (!double.IsNaN(fast)) m.LeverOverride = fast;
                return m;
            }
            var models = new[] { Model(double.NaN) }.Concat(shares.Select(Model)).ToArray();
            int done = 0, kept = 0, set = 0;
            var sw = Stopwatch.StartNew();
            System.Threading.Tasks.Parallel.ForEach(cells, cell =>
            {
                Pos(geo, cell.lat, cell.lon, out double x, out double z);
                // days with 0.1 mm or more by month, for each model
                const int Years = 30, PerDay = 48;
                var days = new double[models.Length, 12];
                var count = new double[12];
                for (int k = 0; k < models.Length; k++)
                    for (int d = 0; d < Years * (int)DaysPerYear; d++)
                    {
                        double t0 = (3000 * DaysPerYear + d) * HoursPerDay, mm = 0;
                        for (int q = 0; q < PerDay; q++) mm += WeatherModel.RainMmPerHour(models[k].RainSample(x, z, t0 + q * HoursPerDay / PerDay)) * HoursPerDay / PerDay;
                        int mo = (int)(d % DaysPerYear / (DaysPerYear / 12));
                        if (mm >= 0.1) days[k, mo]++;
                        if (k == 0) count[mo]++;
                    }
                int r = (int)Math.Floor((90 - cell.lat) / Step), c = (int)Math.Floor((cell.lon + 180) / Step);
                for (int mo = 0; mo < 12; mo++)
                {
                    double d0 = days[0, mo] / count[mo], cru = cell.target[mo];
                    if (double.IsNaN(cru) || d0 < 0.01 && cru < 0.02) { values[(mo * h + r) * w + c] = 125; System.Threading.Interlocked.Increment(ref kept); continue; }
                    double want = d0 + WetBlend * (cru - d0);
                    if (Math.Abs(want - d0) < WetKeep) { values[(mo * h + r) * w + c] = 125; System.Threading.Interlocked.Increment(ref kept); continue; }
                    // the shower share whose rainy days are nearest the wanted share (the days rise with the share, not always
                    // strictly: the nearest of the piecewise-linear curve)
                    double best = double.NaN, err = double.MaxValue;
                    for (int k = 1; k < models.Length - 1; k++)
                    {
                        double a = days[k, mo] / count[mo], b = days[k + 1, mo] / count[mo];
                        double t = Math.Abs(b - a) < 1e-9 ? 0 : Math.Clamp((want - a) / (b - a), 0, 1);
                        double val = a + (b - a) * t, e = Math.Abs(val - want);
                        double cand = shares[k - 1] + (shares[k] - shares[k - 1]) * t;
                        if (e < err - 1e-9 || Math.Abs(e - err) <= 1e-9 && Math.Abs(cand) < Math.Abs(best)) { err = e; best = cand; }
                    }
                    values[(mo * h + r) * w + c] = (byte)Math.Clamp(Math.Round((best + 1) * WeatherWetDays.Scale), 0, 250);
                    System.Threading.Interlocked.Increment(ref set);
                }
                int n = System.Threading.Interlocked.Increment(ref done);
                if (n % 250 == 0) Console.WriteLine($"  {n} of {cells.Count} cells, {sw.Elapsed.TotalMinutes:0.0} min");
            });
            var bytes = WeatherWetDays.Write(w, h, (int)(Step * 100), values);
            File.WriteAllBytes(outPath, bytes);
            Console.WriteLine($"wrote {outPath}: {bytes.Length} bytes; {set} cell-months fitted, {kept} kept at 0");
        }

        /// <summary>
        /// (EA-0094) The share of days with any rain (0.1 mm or more) and with 1 mm or more, model against GHCN-Daily, at every
        /// station and month of the table tools/ghcnd_daytotals.py writes (with the place from the dryspells table,
        /// EARTH_GHCND), one row per station and month with the model's normals and its rain field's mix, to
        /// <paramref name="outPath"/>. EARTH_WEATHER_RULES the rules; 20 game years, 96 samples a day.
        /// </summary>
        static void RainyDayScan(EarthData data, EarthGeometry geo, string path, string outPath)
        {
            int rules = int.TryParse(Environment.GetEnvironmentVariable("EARTH_WEATHER_RULES"), out int r) ? r : WeatherSettings.Newest;
            var m = NewModel(data.Weather, geo, new WeatherSettings { DaysPerYear = DaysPerYear, HoursPerDay = HoursPerDay, Rules = rules }, 12345);
            var place = File.ReadAllLines(Environment.GetEnvironmentVariable("EARTH_GHCND") ?? "ghcnd-dryspells.tsv").Skip(1).Select(l => l.Split('\t'))
                .GroupBy(c => c[0]).ToDictionary(g => g.Key, g => (lat: double.Parse(g.First()[2], Ci), lon: double.Parse(g.First()[3], Ci), mm: g.ToDictionary(c => int.Parse(c[4]), c => double.Parse(c[6], Ci))));
            var real = File.ReadAllLines(path).Skip(1).Select(l => l.Split('\t')).Where(c => place.ContainsKey(c[0])).GroupBy(c => c[0]).ToList();
            var rows = new System.Collections.Concurrent.ConcurrentBag<string>();
            System.Threading.Tasks.Parallel.ForEach(real, g =>
            {
                var pl = place[g.Key];
                Pos(geo, pl.lat, pl.lon, out double x, out double z);
                const int PerDay = 96;
                int days = 20 * (int)DaysPerYear;
                var tot = new double[days];
                for (int d = 0; d < days; d++)
                {
                    double t0 = (3000 * DaysPerYear + d) * HoursPerDay, sum = 0;
                    for (int k = 0; k < PerDay; k++) sum += WeatherModel.RainMmPerHour(m.RainSample(x, z, t0 + k * HoursPerDay / PerDay));
                    tot[d] = sum;
                }
                int Mo(int d) => (int)(d % DaysPerYear / (DaysPerYear / 12));
                foreach (var c in g)
                {
                    int mo = int.Parse(c[2]) - 1;
                    var t = Enumerable.Range(0, days).Where(d => Mo(d) == mo).Select(d => tot[d]).ToList();
                    double mean = t.Average();
                    var sc = t.Select(v => mean > 0 ? v * pl.mm[mo + 1] / mean : 0).ToList();
                    var smp = m.RainSample(x, z, MonthHours(3, mo));
                    rows.Add(string.Join("\t", new[] { g.Key, (mo + 1).ToString(Ci), c[4], c[5], (sc.Count(v => v >= 0.1) / (double)sc.Count).ToString("0.0000", Ci),
                        (sc.Count(v => v >= 1) / (double)sc.Count).ToString("0.0000", Ci), pl.lat.ToString("0.00", Ci), smp.NormalTemp.ToString("0.00", Ci),
                        smp.NormalPrecip.ToString("0.000", Ci), smp.RainChance.ToString("0.0000", Ci), smp.Convective.ToString("0.000", Ci), m.Data.LandAt(pl.lat, pl.lon).ToString("0.000", Ci) }));
                }
            });
            File.WriteAllLines(outPath, new[] { "name\tmonth\train01\train1\tm_rain01\tm_rain1\tlat\ttemp\tprecip\tchance\tconv\tland" }.Concat(rows.OrderBy(x => x, StringComparer.Ordinal)));
            var all = rows.Select(l => l.Split('\t')).Select(c => (r01: double.Parse(c[2], Ci), r1: double.Parse(c[3], Ci), m01: double.Parse(c[4], Ci), m1: double.Parse(c[5], Ci))).ToList();
            Console.WriteLine(string.Format(Ci, "{0} station-months: days with 0.1 mm+ rms {1:0.0} points (bias {2:+0.0;-0.0}), with 1 mm+ rms {3:0.0} (bias {4:+0.0;-0.0})", all.Count,
                100 * Math.Sqrt(all.Average(a => (a.m01 - a.r01) * (a.m01 - a.r01))), 100 * all.Average(a => a.m01 - a.r01),
                100 * Math.Sqrt(all.Average(a => (a.m1 - a.r1) * (a.m1 - a.r1))), 100 * all.Average(a => a.m1 - a.r1)));
        }
    }
}
