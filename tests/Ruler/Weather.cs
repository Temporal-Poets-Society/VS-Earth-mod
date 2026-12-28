using System.Reflection;
using EarthMap;
using EarthMap.Core;
using EarthMap.Probing;

namespace EarthRuler;

/// <summary>
/// The weather ruler (SU-0013 weather pilot, gate 1 Fable W5): level A measures no weather (a world's weather is computed
/// when the game asks, not stored in the model), so before any weather line moves this measures Earth's weather code
/// itself, from the candidate's EarthMap.dll, exactly. For one world (a matrix row): its weather data as the game loads it
/// (EarthData through the probe's sources: weather.bin, weatherground.bin and the climate fixes, every read recorded), the
/// weather model built as <c>EarthWeather.Watch</c> builds it from the row's params, and every public value of the weather
/// code over fixed places and times, each value's exact bits hashed in a fixed order on one thread:
/// <list type="bullet">
/// <item>the model: full sample, rain sample, cloudness, cloud cover, normal temperature, fog (two heights), month cover,
/// wind (with and without gusts), prevailing wind, thunder, hail (two heights), thunder days, the shower field, the
/// temperature anomaly and season weather (two heights), the place and year; on 35 named places and a 15 x 30 degree grid at
/// 36 times over two years, and along short lines at block steps (the shower and gust fields are a few hundred blocks);</item>
/// <item>the storms alive at 24 weather hours (every field of each) and their influence;</item>
/// <item>the weather role (<c>seacontracts:weather</c>): each delegate <c>WeatherContract.Build</c> returns, and its statics;</item>
/// <item>the weather data's and the weather ground's readers, the thunder climatology, the weather noise and the model's
/// static formulas over fixed grids, and <c>EarthWeather.AltitudeScale</c>;</item>
/// <item>the model again with the local sun (<c>LocalHourOffset</c>), with pace 2.5, and without the ground (the rules 6 branch).</item>
/// </list>
/// Output: the row's weather params, the data's identity, one line per measure ("measure name hash count", ordinal by
/// name), then the input fingerprint. The file's SHA-256 is the row's weather value. Internal members (the draw cache, the
/// patches' formulas) are not reachable from here; they are moved, not changed, and the start and patch orders are
/// checked by tools/ModSystemOrder and tools/Test-PatchOrder.ps1.
/// </summary>
public static class Weather
{
    /// <summary>2 (G4): the candidate's default arguments read from its DLL, and every constant of the weather's types
    /// (<see cref="Constants"/>): a const or a default is copied into the caller when it compiles, so a ruler built against the
    /// reference DLL kept the reference's values.
    /// 3 (F7, weather rules 10): the statics also measure the rules-10 overloads of PrevailingAt and SteeringKmh.</summary>
    public const int Version = 3;

    /// <summary>The game's calendar when the world has none of its own (EarthWeather.Watch's fallbacks; the default world).</summary>
    const double DaysPerYear = 108, HoursPerDay = 24;

    public static int Run(string mod, string store, EarthParams p, string outFile)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile)));
        var sources = new ProbeSources(mod, store);
        EarthData data;
        try { data = sources.Data; }
        catch (Exception e) when (sources.Failures.Count > 0) { throw new ProbeDataMissing(sources.Failures.First() + " (then " + e.GetType().Name + ")"); }
        // (the environment pin) a file the weather reads that is missing or substituted is a failure, never a value
        void Healthy()
        {
            if (sources.Failures.Count > 0) throw new ProbeDataMissing(sources.Failures.First());
            if (data.WeatherError != null) throw new ProbeDataMissing("EarthData.WeatherError: " + data.WeatherError);
            if (data.WeatherGroundError != null) throw new ProbeDataMissing("EarthData.WeatherGroundError: " + data.WeatherGroundError);
            if (data.Weather == null) throw new ProbeDataMissing("EarthData.Weather: no weather data");
            if (data.WeatherGround == null) throw new ProbeDataMissing("EarthData.WeatherGround: no weather ground");
        }
        Healthy();
        var lines = Measure(p, data);
        Healthy();
        var read = sources.Read;
        string text = string.Join("\n", read.Select(r => r.Path + " " + r.Sha256));
        lines.Add("inputs " + read.Count + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text))));
        File.WriteAllText(outFile, string.Join("\n", lines) + "\n");
        File.WriteAllLines(outFile + ".sources", read.Select(r => "read " + r.Path + " " + r.Sha256));
        Console.WriteLine($"{Program.Sha(outFile)} {outFile} ({sw.ElapsedMilliseconds} ms)");
        return 0;
    }

    /// <summary>The model as EarthWeather.Watch builds it from the world's params (EarthWeather.cs, "the model").</summary>
    static WeatherModel Build(EarthParams p, EarthData data, Action<WeatherSettings> change = null, bool ground = true, bool localSun = false)
    {
        var settings = new WeatherSettings
        {
            Pace = p.WeatherPace > 0 ? p.WeatherPace : 1,
            RainFrequency = p.RainFrequency,
            StormFrequency = p.StormFrequency,
            DaysPerYear = DaysPerYear,
            HoursPerDay = HoursPerDay,
            Rules = p.WeatherModelRulesRun,
        };
        change?.Invoke(settings);
        var geo = p.BuildGeometry();
        var m = new WeatherModel(data.Weather, geo, settings, p.NoiseSeed);
        if (ground) m.Ground = data.WeatherGround;
        if (localSun) m.LocalHourOffset = x => geo.SkyLonAt(x) / 15.0;
        return m;
    }

    /// <summary>The 36 times (game hours): every 1/12 of a year at three hours of the day, in two years (the second far
    /// out, so storms of many slots are formed).</summary>
    static IEnumerable<double> Times()
    {
        double year = DaysPerYear * HoursPerDay;
        foreach (double y in new[] { 0.0, 7.0 })
            for (int k = 0; k < 12; k++)
                foreach (double hour in new[] { 4.5, 13.25, 20.0 })
                    if ((k + (int)hour) % 2 == 0 || y == 0) yield return y * year + (k + 0.37) * year / 12 + hour;
    }

    /// <summary>The places: level A's 35 and a grid every 15 degrees of latitude and 30 of longitude.</summary>
    static IEnumerable<(string Name, double Lat, double Lon)> Places()
    {
        foreach (var pl in LevelA.Places) yield return pl;
        for (int lat = -75; lat <= 75; lat += 15)
            for (int lon = -180; lon < 180; lon += 30)
                yield return ("grid", lat + 0.3, lon + 0.7);
    }

    public static List<string> Measure(EarthParams p, EarthData data)
    {
        var m = new Measures();
        var lines = new List<string> { "weather " + Version };
        string D(double v) => BitConverter.DoubleToInt64Bits(v).ToString("X16");
        lines.Add($"params Weather {p.Weather} Enabled {p.Enabled} NoiseSeed {p.NoiseSeed} WeatherPace {D(p.WeatherPace)} RainFrequency {D(p.RainFrequency)} StormFrequency {D(p.StormFrequency)} WeatherModelRules {p.WeatherModelRules} run {p.WeatherModelRulesRun} WeatherLocalSun {p.WeatherLocalSun} WeatherRules {p.WeatherRules}");
        var g = p.BuildGeometry();
        lines.Add($"geometry {D(g.RingStart)} {D(g.RingLength)} {g.Wraps} {D(g.Gutter)} {D(g.EquatorZ)} {D(g.BlocksPerDegreeZ)} {D(g.SeamLon0)}");
        lines.Add($"data weather {data.Weather.Signature} res {data.Weather.Res} {data.Weather.W}x{data.Weather.H} winds+clouds {data.Weather.HasWindsAndClouds}; ground {data.WeatherGroundSignature} changed cells {data.WeatherGround.ChangedCells}");

        var model = Build(p, data);
        ModelMeasures(m, "model", model, full: true);
        Statics(m, data);
        Constants(m);
        // the branches the row's own settings may not take: the local sun, another pace, no ground (rules 7 read as 6)
        ModelMeasures(m, "localsun", Build(p, data, localSun: true), full: false);
        ModelMeasures(m, "pace2.5", Build(p, data, s => s.Pace = 2.5), full: false);
        ModelMeasures(m, "noground", Build(p, data, ground: false), full: false);
        lines.AddRange(m.Lines());
        return lines;
    }

    static void ModelMeasures(Measures m, string prefix, WeatherModel w, bool full)
    {
        var g = w.Geo;
        var times = Times().ToList();
        // (version 2) the defaults the candidate declares, not the ones the compiler copied into this ruler
        double fogMetres = DefaultArgument(typeof(WeatherModel), nameof(WeatherModel.FogAt), "metres");
        double hailMetres = DefaultArgument(typeof(WeatherModel), nameof(WeatherModel.HailAt), "metres");
        double anomalyMetres = DefaultArgument(typeof(WeatherModel), nameof(WeatherModel.TemperatureAnomaly), "metres");
        m.Add(prefix + ".defaults", fogMetres); m.Add(prefix + ".defaults", hailMetres); m.Add(prefix + ".defaults", anomalyMetres);
        var role = WeatherContract.Build(() => w, () => 7);
        var windF = (Func<double, double, double, bool, (double X, double Z)>)role["wind"];
        var prevF = (Func<double, double, double, (double X, double Z)>)role["prevailing"];
        var stormF = (Func<double, double, double, (double Presence, double WindMps, string Kind)>)role["storm"];
        var rainF = (Func<double, double, double, (double Cloudness, double Precipitation)>)role["rain"];
        var presF = (Func<double, double, double, double>)role["pressure"];
        m.Add(prefix + ".role.keys", string.Join(",", role.Keys.OrderBy(k => k, StringComparer.Ordinal)));
        m.Add(prefix + ".role.values", string.Join(",", role.Where(kv => kv.Value is string or int or bool).OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value)));

        void At(string set, double x, double z, double h, bool every)
        {
            string n = prefix + "." + set + ".";
            m.Record(n + "sample", w.Sample(x, z, h));
            m.Add(n + "cloudness", w.Cloudness(x, z, h));
            m.Add(n + "wind", w.WindAt(x, z, h, true));
            m.Add(n + "role.wind", windF(x, z, h, true));
            if (!every) return;
            m.Record(n + "rainsample", w.RainSample(x, z, h));
            m.Add(n + "cloudcover", w.CloudCover(x, z, h));
            m.Add(n + "normaltemp", w.NormalTemp(x, z, h));
            m.Record(n + "fog0", w.FogAt(x, z, h, fogMetres));
            m.Record(n + "fog300", w.FogAt(x, z, h, 300));
            m.Add(n + "monthcover", w.MonthCover(x, z, h));
            m.Add(n + "wind.nogusts", w.WindAt(x, z, h, false));
            m.Add(n + "prevailing", w.Prevailing(x, z, h));
            m.Add(n + "thunder", w.ThunderAt(x, z, h));
            m.Add(n + "hail0", w.HailAt(x, z, h, hailMetres));
            m.Add(n + "hail500", w.HailAt(x, z, h, 500));
            m.Add(n + "thunderdays", w.ThunderDays(x, z, h));
            m.Add(n + "showerfield", w.ShowerField(x, z, h, out double cells));
            m.Add(n + "showerfield.cells", cells);
            m.Add(n + "anomaly0", w.TemperatureAnomaly(x, z, h, anomalyMetres));
            m.Add(n + "anomaly800", w.TemperatureAnomaly(x, z, h, 800));
            m.Add(n + "seasonweather", w.SeasonWeather(x, z, h, 0, out double spell));
            m.Add(n + "seasonweather.spell", spell);
            m.Add(n + "seasonweather1500", w.SeasonWeather(x, z, h, 1500, out double spell2));
            m.Add(n + "seasonweather1500.spell", spell2);
            w.Place(x, z, h, out double lat, out double lon, out double yr, out var normals);
            m.Add(n + "place", lat); m.Add(n + "place", lon); m.Add(n + "place", yr); m.Record(n + "place.normals", normals);
            m.Add(n + "yearrel", w.YearRel(h));
            m.Add(n + "role.wind.nogusts", windF(x, z, h, false));
            m.Add(n + "role.prevailing", prevF(x, z, h));
            var st = stormF(x, z, h);
            m.Add(n + "role.storm", st.Presence); m.Add(n + "role.storm", st.WindMps); m.Add(n + "role.storm", st.Kind);
            m.Add(n + "role.rain", rainF(x, z, h));
            m.Add(n + "role.pressure", presF(x, z, h));
            var s = w.Sample(x, z, h);
            m.Add(n + "rainmmperhour", WeatherModel.RainMmPerHour(in s));
            m.Add(n + "precipitation", s.Precipitation);
            m.Add(n + "altitudescale", EarthWeather.AltitudeScale(s.Wind.Strength, 150, 110));
            m.Add(n + "altitudescale", EarthWeather.AltitudeScale(s.Wind.Strength, 90, 110));
            m.Add(n + "vanillavector", WeatherContract.VanillaVector(s.Wind, s.Wind.Strength));
            m.Add(n + "vanillastrength", (double)WeatherContract.VanillaStrength((float)s.Wind.X, (float)s.Wind.Z));
        }

        int every = 0;
        foreach (double h in times)
            foreach (var pl in Places())
            {
                g.FromGeo(pl.Lat, pl.Lon, out double x, out double z);
                At(pl.Name == "grid" ? "grid" : "places", x, z, h, full || (every++ % 7) == 0);
            }
        // short lines at block steps: the shower field is 600 blocks, gusts 300, the anomaly cell 32
        var lineTimes = full ? times.Where((_, i) => i % 6 == 0).ToList() : times.Take(2).ToList();
        foreach (var pl in LevelA.Places.Where((_, i) => i % 5 == 0))
        {
            g.FromGeo(pl.Lat, pl.Lon, out double x0, out double z0);
            foreach (double h in lineTimes)
                for (int k = 0; k < 64; k++)
                {
                    At("line", x0 + k * 37, z0 + k * 11, h + k * 0.013, full);
                }
        }
        // the storms: every one alive at 24 weather hours, all fields, and their influence on a grid
        foreach (double h in full ? times.Where((_, i) => i % 3 == 0) : times.Take(4))
        {
            double wh = h * w.Settings.Pace;
            foreach (var storm in w.Storms.AliveIn(wh))
            {
                m.Record(prefix + ".storms.alive", storm);
                m.Add(prefix + ".storms.alive.name", storm.Name);
                m.Add(prefix + ".storms.alive.maxwind", storm.MaxWindKm);
                m.Add(prefix + ".storms.alive.kind", WeatherContract.KindOf(storm));
                storm.At(wh, out double la, out double lo, out double inten);
                m.Add(prefix + ".storms.alive.at", la); m.Add(prefix + ".storms.alive.at", lo); m.Add(prefix + ".storms.alive.at", inten);
                storm.Heading(wh, out double he, out double hn);
                m.Add(prefix + ".storms.alive.heading", he); m.Add(prefix + ".storms.alive.heading", hn);
                // its influence at its centre and 300 km east of it
                m.Record(prefix + ".storms.influence.centre", w.Storms.Influence(la, lo, h));
                m.Record(prefix + ".storms.influence.east", w.Storms.Influence(la, lo + 300 / (111.32 * Math.Max(0.2, Math.Cos(la * Math.PI / 180))), h));
            }
            m.Add(prefix + ".storms.count", (long)w.Storms.AliveIn(wh).Length);
            for (int lat = -60; lat <= 60; lat += 10)
                for (int lon = -180; lon < 180; lon += 20)
                    m.Record(prefix + ".storms.influence.grid", w.Storms.Influence(lat + 0.5, lon + 0.5, h));
        }
    }

    /// <summary>The data's and the ground's readers, the thunder climatology, the weather noise and the model's static
    /// formulas, over fixed grids (no model needed).</summary>
    static void Statics(Measures m, EarthData data)
    {
        var wd = data.Weather;
        var gr = data.WeatherGround;
        Span<double> temp = stackalloc double[12], precip = stackalloc double[12];
        for (double lat = -88.75; lat <= 89; lat += 2.5)
            for (double lon = -179.6; lon < 180; lon += 5)
            {
                foreach (double yr in new[] { 0.02, 0.29, 0.51, 0.77 })
                {
                    m.Record("data.sample", wd.Sample(lat, lon, yr));
                    var n = wd.Sample(lat, lon, yr);
                    m.Add("data.coldwater", wd.ColdWater(lat, lon, yr, n.Temp, n.Land));
                    m.Add("data.itcz", wd.ItczLat(lon, yr));
                    WeatherStorms.Suitability(lat, yr, wd.ItczLat(lon, yr), n, out double tropical, out double low);
                    m.Add("storms.suitability", tropical); m.Add("storms.suitability", low);
                    m.Add("statics.nighthours", WeatherModel.NightHours(lat, yr));
                    m.Add("statics.prevailingat", WeatherModel.PrevailingAt(lat, wd.ItczLat(lon, yr), n.Land));
                    WeatherModel.SteeringKmh(lat, wd.ItczLat(lon, yr), out double se, out double sn);
                    m.Add("statics.steering", se); m.Add("statics.steering", sn);
                    // (version 3, F7) weather rules 10's equator blend, as rules-10 worlds steer
                    m.Add("statics.prevailingat10", WeatherModel.PrevailingAt(lat, wd.ItczLat(lon, yr), n.Land, true));
                    WeatherModel.SteeringKmh(lat, wd.ItczLat(lon, yr), true, out double se10, out double sn10);
                    m.Add("statics.steering10", se10); m.Add("statics.steering10", sn10);
                    m.Add("thunder.region", Thunder.RegionFactor(lat, lon));
                    m.Add("thunder.density", Thunder.Density(n.Temp, n.Precip, n.Land));
                    m.Add("thunder.dayshare", Thunder.DayShare(n.Temp, n.Precip, n.Land, Thunder.RegionFactor(lat, lon)));
                    m.Add("thunder.spellsperday", Thunder.SpellsPerDay(n.Temp, n.Precip, n.Land, Thunder.RegionFactor(lat, lon)));
                    m.Add("thunder.rainreach", Thunder.RainReach(n.Temp, n.Precip));
                    m.Add("thunder.dryfactor", Thunder.DryFactor(n.Temp, n.Precip));
                    m.Add("thunder.landweight", Thunder.LandWeight(n.Land));
                    m.Add("statics.rainchance", WeatherModel.RainChanceFor(n.Precip, n.Temp, n.Cloud, 1));
                    m.Add("statics.rainchance3", WeatherModel.RainChanceFor(n.Precip, n.Temp, n.Cloud, 3));
                    m.Add("statics.rainrate", WeatherModel.RainRate(n.Precip, n.Temp, n.Cloud));
                }
                wd.MonthlyNormals(lat, lon, temp, precip);
                for (int k = 0; k < 12; k++) { m.Add("data.monthlynormals", temp[k]); m.Add("data.monthlynormals", precip[k]); }
                m.Add("data.annualrange", wd.AnnualRange(lat, lon));
                for (int k = 0; k < 12; k += 5)
                {
                    m.Add("data.month", wd.MonthPrecip(k, lat, lon)); m.Add("data.month", wd.MonthTemp(k, lat, lon)); m.Add("data.month", wd.MonthCloud(k, lat, lon));
                }
                m.Add("data.land", wd.LandAt(lat, lon));
                m.Add("ground.metres", gr.MetresAt(lat, lon));
                m.Add("ground.precipscale", gr.PrecipScale(lat, lon));
            }
        for (double yr = 0; yr < 1; yr += 0.0371)
        {
            WeatherData.MonthPair(yr, out int m0, out int m1, out double t);
            m.Add("data.monthpair", (long)m0); m.Add("data.monthpair", (long)m1); m.Add("data.monthpair", t);
        }
        for (double v = 0; v < 30; v += 0.37) m.Add("data.permonth", WeatherData.PerMonth(v));
        for (double t = -40; t <= 45; t += 0.73)
        {
            m.Add("statics.spellweight", WeatherModel.SpellWeight(t));
            m.Add("statics.rainskew", WeatherModel.RainSkew(t));
            m.Add("statics.hailshare", WeatherModel.HailShare(t));
            for (double pr = 0; pr < 20; pr += 1.9) m.Add("thunder.threshold", Thunder.Threshold(pr / 40, 0.5 + t / 100));
        }
        for (long k = 0; k < 400; k++)
        {
            double x = k * 0.731 - 97, z = k * 1.37 + 11, tt = k * 0.11;
            m.Add("noise.hash", (long)WeatherNoise.Hash(k, k * 3, -k, 7));
            m.Add("noise.mix", (long)WeatherNoise.Mix((ulong)k * 0x9E3779B97F4A7C15UL));
            m.Add("noise.unit", WeatherNoise.Unit(WeatherNoise.Hash(5, k, 0, 0)));
            m.Add("noise.unit.n", WeatherNoise.Unit(WeatherNoise.Hash(5, k, 0, 0), (int)(k % 4)));
            m.Add("noise.wrap", WeatherNoise.Wrap(k - 200, 37));
            m.Add("noise.value", WeatherNoise.Value(123, x, z, tt, 0));
            m.Add("noise.value.period", WeatherNoise.Value(123, x, z, tt, 64));
            m.Add("noise.fbm", WeatherNoise.Fbm(321, x, z, tt, 0));
            m.Add("noise.fbm.period", WeatherNoise.Fbm(321, x, z, tt, 96));
            double u = (k + 0.5) / 400.0;
            m.Add("noise.lerp", WeatherNoise.Lerp(-3, 5, u));
            m.Add("noise.smoothstep", WeatherNoise.SmoothStep(0.2, 0.7, u));
            m.Add("noise.band", WeatherNoise.Band(u * 10, 2, 4, 6, 8));
            m.Add("noise.pdf", WeatherNoise.Pdf(u * 8 - 4));
            m.Add("noise.cdf", WeatherNoise.Cdf(u * 8 - 4));
            m.Add("noise.inversecdf", WeatherNoise.InverseCdf(u));
            m.Add("noise.fnv1a", (long)WeatherNoise.Fnv1a("earth " + k));
        }
        var gauss = new WeatherNoise.Gaussianizer((key, x, z, t) => WeatherNoise.Fbm(key, x, z, t, 0));
        for (double f = -1; f <= 1; f += 0.0137) m.Add("noise.gaussianizer", gauss.Map(f));
        for (int k = 0; k < 64; k++)
        {
            var wv = new WeatherWind(Math.Sin(k) * 1.3, Math.Cos(k * 0.7) * 0.9);
            m.Add("wind.strength", wv.Strength); m.Add("wind.from", wv.FromDegrees);
            m.Add("wind.withstrength", wv.WithStrength(0.37 * k));
            m.Add("wind.rotated", wv.Rotated(k * 0.1));
            m.Add("wind.bearing", WeatherWind.Bearing(wv.X, wv.Z));
            m.Add("wind.compass", WeatherWind.CompassName(k * 7.3));
        }
        for (double s = 0; s < 2; s += 0.07)
            for (int y = 60; y < 260; y += 17) m.Add("altitudescale", EarthWeather.AltitudeScale(s, y, 110));
        m.Add("contract.mayreplace.null", WeatherContract.MayReplace(null, out string holder));
        m.Add("contract.mayreplace.null.holder", holder ?? "(null)");
        var older = new Dictionary<string, object> { ["owner"] = "other", ["version"] = 1, ["priority"] = 50 };
        m.Add("contract.mayreplace.lower", WeatherContract.MayReplace(older, out holder));
        m.Add("contract.mayreplace.lower.holder", holder ?? "(null)");
        var higher = new Dictionary<string, object> { ["owner"] = "other", ["version"] = 1, ["priority"] = 500 };
        m.Add("contract.mayreplace.higher", WeatherContract.MayReplace(higher, out holder));
        m.Add("contract.mayreplace.higher.holder", holder ?? "(null)");
        m.Add("contract.members", string.Join(",", WeatherContract.Members));
        var nan = WeatherContract.Wind(null, 0, 0, 0, true);
        m.Add("contract.nullmodel", nan);
    }

    /// <summary>(Version 2) The default value a method of the loaded (candidate's) EarthMap.dll declares for a parameter: a call
    /// that leaves the argument out gets the default of the DLL it was compiled against, so the ruler passes the candidate's.</summary>
    static double DefaultArgument(Type type, string method, string parameter)
    {
        var p = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static).Where(x => x.Name == method)
            .SelectMany(x => x.GetParameters()).Single(x => x.Name == parameter);
        if (!p.HasDefaultValue) throw new InvalidOperationException(type.Name + "." + method + "'s " + parameter + " has no default in this EarthMap.dll");
        return Convert.ToDouble(p.DefaultValue, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The weather's types (areas A01 and A02) whose constants <see cref="Constants"/> reads; a type missing from the
    /// candidate fails the row (a rename is not a move).</summary>
    static readonly string[] WeatherTypes =
    {
        "EarthMap.Core.WeatherModel", "EarthMap.Core.WeatherStorms", "EarthMap.Core.WeatherData", "EarthMap.Core.WeatherGround",
        "EarthMap.Core.WeatherSettings", "EarthMap.Core.WeatherWind", "EarthMap.Core.WeatherFog", "EarthMap.Core.WeatherSample",
        "EarthMap.Core.WeatherContract", "EarthMap.Core.Thunder", "EarthMap.Core.WeatherNoise", "EarthMap.WeatherDrawCache",
        "EarthMap.EarthWeather", "EarthMap.EarthThunder", "EarthMap.RainStreaks", "EarthMap.SnowMeltLight", "EarthMap.VanillaWindVector",
        "EarthMap.ClimateLapse", "EarthMap.EarthClimateHooks", "EarthMap.ClimateCost", "EarthMap.CylinderCompat",
    };

    /// <summary>(Version 2) Every constant (const field or enum member, public or not) of the weather's types and the types
    /// nested in them, read from the loaded EarthMap.dll by reflection (FieldInfo.GetRawConstantValue), by type and name in
    /// ordinal order: a constant the code inlines changes the measured values anyway, but one only other mods or the ruler
    /// read (the role's key, version and priority; the draw cache's age) would not.</summary>
    static void Constants(Measures m)
    {
        var asm = typeof(WeatherModel).Assembly;
        var types = new List<Type>();
        void Add(Type t) { types.Add(t); foreach (var n in t.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)) Add(n); }
        foreach (string name in WeatherTypes) Add(asm.GetType(name, throwOnError: true));
        long count = 0;
        foreach (var t in types.OrderBy(t => t.FullName, StringComparer.Ordinal))
            foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
                         .Where(f => f.IsLiteral).OrderBy(f => f.Name, StringComparer.Ordinal))
            {
                string key = "const." + t.FullName.Replace('+', '.') + "." + f.Name;
                object v = f.GetRawConstantValue();
                switch (v)
                {
                    case double d: m.Add(key, d); break;
                    case float x: m.Add(key, (ulong)BitConverter.SingleToInt32Bits(x)); break;
                    case string str: m.Add(key, str); break;
                    case bool b: m.Add(key, b); break;
                    case char c: m.Add(key, (ulong)c); break;
                    case ulong u: m.Add(key, u); break;
                    case null: m.Add(key, 0xFFFF_FFFF_FFFF_FFFDUL); break;
                    default: m.Add(key, Convert.ToInt64(v, System.Globalization.CultureInfo.InvariantCulture)); break;
                }
                count++;
            }
        m.Add("const.count", count);
    }

    /// <summary>Hashes per measure name: each value's exact bits in the order measured (FNV-1a, as level A).</summary>
    sealed class Measures
    {
        readonly SortedDictionary<string, (Fnv h, long n)> all = new(StringComparer.Ordinal);

        public void Add(string name, ulong bits)
        {
            if (!all.TryGetValue(name, out var e)) e = (new Fnv(), 0);
            e.h.Add(bits);
            all[name] = (e.h, e.n + 1);
        }
        public void Add(string name, long v) => Add(name, (ulong)v);
        public void Add(string name, double v) => Add(name, (ulong)BitConverter.DoubleToInt64Bits(v));
        public void Add(string name, bool v) => Add(name, v ? 1UL : 0UL);
        public void Add(string name, (double X, double Z) v) { Add(name, v.X); Add(name, v.Z); }
        public void Add(string name, (double A, double B, double C) v) { Add(name, v.A); Add(name, v.B); Add(name, v.C); }
        public void Add(string name, WeatherWind v) { Add(name, v.X); Add(name, v.Z); }
        public void Add(string name, string s)
        {
            if (s == null) { Add(name, 0xFFFF_FFFF_FFFF_FFFFUL); return; }
            Add(name, (ulong)s.Length);
            foreach (char c in s) Add(name, (ulong)c);
        }

        /// <summary>A record's public fields by name (ordinal), recursively: structs, the storm class, arrays of numbers.</summary>
        public void Record(string name, object v, int depth = 0)
        {
            switch (v)
            {
                case null: Add(name, 0xFFFF_FFFF_FFFF_FFFEUL); return;
                case double d: Add(name, d); return;
                case float f: Add(name, (ulong)BitConverter.SingleToInt32Bits(f)); return;
                case int i: Add(name, (long)i); return;
                case long l: Add(name, l); return;
                case bool b: Add(name, b); return;
                case string s: Add(name, s); return;
                case Array a:
                    Add(name + ".length", (long)a.Length);
                    foreach (object o in a) Record(name + "[]", o, depth + 1);
                    return;
            }
            if (depth > 4) throw new InvalidOperationException("the weather ruler's record of " + name + " goes too deep");
            foreach (var f in v.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance).OrderBy(f => f.Name, StringComparer.Ordinal))
                Record(name + "." + f.Name, f.GetValue(v), depth + 1);
        }

        public IEnumerable<string> Lines() => all.Select(kv => "measure " + kv.Key + " " + kv.Value.h.H.ToString("X16") + " " + kv.Value.n);
    }
}
