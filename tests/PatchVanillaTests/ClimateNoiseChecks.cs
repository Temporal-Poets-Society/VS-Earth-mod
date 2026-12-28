using System.Reflection;
using EarthMap;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

// (EA-0337, weather rules 11) Vanilla's world-wide temperature noise against Earth's spells, through vanilla's own
// ModTemperature (started as the game starts it, its handler run as the game runs it) and the hook's weather term.
static partial class Checks
{
    const double NoiseDaysPerYear = 108, NoiseHoursPerDay = 24;

    /// <summary>
    /// Live readings where the monthly layer does not run (RealSeasons off, a tile not here): vanilla's reading, then Earth's
    /// weather term (EarthClimateHooks.WeatherTerm) added as the hook adds it. Rules 10: the term is the spells
    /// (TemperatureAnomaly) bit for bit, and vanilla's noise stays on top. Rules 11: the reading less vanilla's reading
    /// without its noise is the spells, so its spread is theirs alone. Three seeds, three places, 200 game years a day.
    /// </summary>
    static void RunClimateNoise()
    {
        string root = NoiseRoot();
        var data = EarthData.LoadFromFolder(root, false);
        Check(data.Weather != null && data.WeatherGround != null, "weather rules 11: weather.bin and the weather's ground load from " + root);
        int W = 256000, L = 102400;
        var geo = EarthLayout.Build(new LayoutInput
        {
            WorldWidth = W, CwRingStart = 25600, CwRingLength = 204800, CwEquatorZ = L / 2.0, CwPoleDistance = L / 2.0 - 48, CwBandInner = 608,
        }, data, out _);
        WeatherModel Model(int rules) => new WeatherModel(data.Weather, geo, new WeatherSettings { DaysPerYear = NoiseDaysPerYear, HoursPerDay = NoiseHoursPerDay, Rules = rules }, 12345) { Ground = data.WeatherGround };
        var m10 = Model(10);
        var m11 = Model(11);

        var handler = typeof(ModTemperature).GetMethod("Event_OnGetClimate", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new MissingMethodException("ModTemperature.Event_OnGetClimate");
        var silent = new SimplexNoise(System.Array.Empty<double>(), System.Array.Empty<double>(), 0);
        foreach (int seed in new[] { 1, 12345, 987654321 })
        {
            var (noisy, lat) = StartedModTemperature(seed);
            var (still, lat2) = StartedModTemperature(seed);
            still.YearlyTemperatureNoise = silent;
            still.DailyTemperatureNoise = silent;
            foreach (var (name, la, lo) in new[] { ("Singapore", 1.35, 103.82), ("Riga", 56.95, 24.1), ("Kansas City", 39.1, -94.6) })
            {
                geo.FromGeo(la, lo, out double x, out double z);
                var pos = new BlockPos((int)x, 100, (int)z, 0);
                lat[0] = lat2[0] = la / 90.0;
                float Vanilla(ModTemperature mt, double totalDays)
                {
                    var c = new ClimateCondition { WorldGenTemperature = 15, Temperature = 15, Rainfall = 0.5f, WorldgenRainfall = 0.5f };
                    var args = new object[] { c, pos, EnumGetClimateMode.NowValues, totalDays };
                    handler.Invoke(mt, args);
                    return ((ClimateCondition)args[0]).Temperature;
                }
                int years = 200, n = years * (int)NoiseDaysPerYear;
                var spells = new double[n]; var noise = new double[n]; var d10 = new double[n]; var d11 = new double[n];
                bool rules10Same = true, modelSame = true;
                double worst11 = 0;
                for (int i = 0; i < n; i++)
                {
                    double totalDays = i + 14.0 / 24;
                    float vNoisy = Vanilla(noisy, totalDays), vStill = Vanilla(still, totalDays);
                    double s = m10.TemperatureAnomaly(pos.X, pos.Z, totalDays * NoiseHoursPerDay, 0);
                    double term10 = EarthClimateHooks.WeatherTerm(m10, noisy, pos.X, pos.Z, totalDays, 0);
                    double term11 = EarthClimateHooks.WeatherTerm(m11, noisy, pos.X, pos.Z, totalDays, 0);
                    rules10Same &= System.BitConverter.DoubleToInt64Bits(term10) == System.BitConverter.DoubleToInt64Bits(s);
                    modelSame &= System.BitConverter.DoubleToInt64Bits(m11.TemperatureAnomaly(pos.X, pos.Z, totalDays * NoiseHoursPerDay, 0)) == System.BitConverter.DoubleToInt64Bits(s);
                    // as the hook adds it: climate.Temperature += (float)term
                    float t10 = vNoisy, t11 = vNoisy;
                    t10 += (float)term10;
                    t11 += (float)term11;
                    spells[i] = s;
                    noise[i] = vNoisy - vStill;
                    d10[i] = t10 - vStill;
                    d11[i] = t11 - vStill;
                    worst11 = System.Math.Max(worst11, System.Math.Abs(d11[i] - s));
                }
                double sdSpells = Sd(spells), sdNoise = Sd(noise), sd10 = Sd(d10), sd11 = Sd(d11);
                double year10 = YearRms(d10, spells), year11 = YearRms(d11, spells);
                Console.WriteLine($"  seed {seed}, {name}: sd spells {sdSpells:0.000}, vanilla's noise {sdNoise:0.000}; reading less vanilla's without noise: rules 10 {sd10:0.000}, rules 11 {sd11:0.000} (worst {worst11:0.00000} off the spells); game years off the spells' (rms) rules 10 {year10:0.000}, rules 11 {year11:0.0000} °C");
                Check(rules10Same, $"{name}, seed {seed}: rules 10's weather term is the spells, bit for bit");
                Check(modelSame, $"{name}, seed {seed}: rules 11's spells are rules 10's, bit for bit");
                Check(sdNoise > 1 && year10 > 0.5, $"{name}, seed {seed}: vanilla's noise is there to take out (sd {sdNoise:0.000}, game years {year10:0.000} °C)");
                Check(worst11 < 1e-3 && System.Math.Abs(sd11 - sdSpells) < 1e-4 && year11 < 1e-4,
                    $"{name}, seed {seed}: rules 11's spread is the spells' alone (sd {sd11:0.0000} against {sdSpells:0.0000}, worst {worst11:0.00000})");
                Check(Sd(Minus(d10, noise)) is double sd10s && System.Math.Abs(sd10s - sdSpells) < 1e-4,
                    $"{name}, seed {seed}: rules 10 keeps vanilla's noise on top of the spells");
            }
        }
        Check(!new WeatherSettings { Rules = 9 }.NoVanillaNoise && !m10.Settings.NoVanillaNoise && m11.Settings.NoVanillaNoise && new WeatherSettings().NoVanillaNoise,
            "NoVanillaNoise: off in rules 9 and 10, on in 11 and in new worlds");
        Console.WriteLine("  weather rules 11: vanilla's noise taken out, rules 10 unchanged");
    }

    static double[] Minus(double[] a, double[] b) { var r = new double[a.Length]; for (int i = 0; i < a.Length; i++) r[i] = a[i] - b[i]; return r; }

    static double Sd(double[] v)
    {
        double mean = v.Average(), sum = 0;
        foreach (double x in v) sum += (x - mean) * (x - mean);
        return System.Math.Sqrt(sum / v.Length);
    }

    /// <summary>How far whole game years of <paramref name="d"/> sit off the same years of <paramref name="spells"/> (rms, °C).</summary>
    static double YearRms(double[] d, double[] spells)
    {
        int days = (int)NoiseDaysPerYear, years = d.Length / days;
        double sum = 0;
        for (int y = 0; y < years; y++)
        {
            double off = 0;
            for (int i = y * days; i < (y + 1) * days; i++) off += d[i] - spells[i];
            off /= days;
            sum += off * off;
        }
        return System.Math.Sqrt(sum / years);
    }

    /// <summary>Vanilla's ModTemperature, started as the game starts it (its noises from the world's seed), on a calendar
    /// of 108 days and 24 hours whose latitude is the array's first value.</summary>
    static (ModTemperature, double[]) StartedModTemperature(int seed)
    {
        var lat = new double[1];
        GetLatitudeDelegate latitude = _ => lat[0];
        var calendar = ClimateFake.Of<IGameCalendar>((m, a) => m.Name switch
        {
            "get_DaysPerYear" => (int)NoiseDaysPerYear,
            "get_HoursPerDay" => (float)NoiseHoursPerDay,
            "get_OnGetLatitude" => latitude,
            "get_SeasonOverride" => null,
            _ => throw new NotSupportedException("calendar: " + m.Name),
        });
        var world = ClimateFake.Of<IWorldAccessor>((m, a) => m.Name switch
        {
            "get_Calendar" => calendar,
            "get_Seed" => seed,
            _ => throw new NotSupportedException("world: " + m.Name),
        });
        var events = ClimateFake.Of<IEventAPI>((m, a) => m.Name == "add_OnGetClimate" ? null : throw new NotSupportedException("events: " + m.Name));
        var api = ClimateFake.Of<ICoreAPI>((m, a) => m.Name switch
        {
            "get_World" => world,
            "get_Event" => events,
            _ => throw new NotSupportedException("api: " + m.Name),
        });
        var mt = new ModTemperature();
        mt.Start(api);
        return (mt, lat);
    }

    static string NoiseRoot()
    {
        var args = Environment.GetCommandLineArgs();
        if (args.Length > 1 && File.Exists(Path.Combine(args[1], "EarthMap.csproj"))) return args[1];
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "EarthMap.csproj"))) return dir.FullName;
        throw new DirectoryNotFoundException("the repository root (pass it as the first argument)");
    }
}

public class ClimateFake : DispatchProxy
{
    public System.Func<MethodInfo, object[], object> Call;
    protected override object Invoke(MethodInfo method, object[] args) => Call(method, args);

    public static T Of<T>(System.Func<MethodInfo, object[], object> call)
    {
        var p = Create<T, ClimateFake>();
        ((ClimateFake)(object)p).Call = call;
        return p;
    }
}
