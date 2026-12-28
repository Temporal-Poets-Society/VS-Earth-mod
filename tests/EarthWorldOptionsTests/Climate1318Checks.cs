using EarthMap;
using EarthMap.Core;
using Vintagestory.API.Common;

/// <summary>
/// (EA-0384, decision 0087) The package carries only temperature-1318.bin, so every world with CHELSA's temperatures reads
/// that file, whatever its saved Climate1318, and no world needs or reads temperature.bin (the repository's copy is for
/// bakes and tests). Without a readable temperature-1318.bin the 0.25° grid serves. The report of it is checked in
/// RequiredModsTests, against the mod's DLL.
/// </summary>
static class Climate1318Checks
{
    const string Today = "temperature.bin", Past = EarthDataset.Temperature1318File;

    /// <summary>Paris and Moscow at sea level (year, coldest and warmest month) as baked around 1318 on 16 November 2026, the
    /// values SeasonTests pins.</summary>
    static readonly (string Name, double Lat, double Lon, double Mean, double Cold, double Warm)[] Places =
        { ("Paris", 48.9, 2.3, 10.5, 3.0, 18.5), ("Moscow", 55.8, 37.6, 5.0, -8.5, double.NaN) };

    public static void Run(string root, Action<bool, string> check)
    {
        // a client's data from the repository, without the files in missing, each file opened noted in opened
        EarthData Data(string[] missing, HashSet<string> opened = null, byte[] past = null) => EarthData.Load(name =>
        {
            opened?.Add(name);
            if (name == Past && past != null) return new MemoryStream(past);
            return missing.Contains(name) ? null : EarthData.OpenDataFile(root, name);
        }, false);
        static bool Is1318(EarthData d) => Places.All(p =>
        {
            var s = d.SampleClimate(p.Lat, p.Lon);
            return Math.Abs(s.TMean - p.Mean) < 0.05 && Math.Abs(s.TCold - p.Cold) < 0.05 && (double.IsNaN(p.Warm) || Math.Abs(s.TWarm - p.Warm) < 0.05);
        });
        string Read(EarthData d) => string.Join(", ", Places.Select(p => { var s = d.SampleClimate(p.Lat, p.Lon); return $"{p.Name} {s.TMean:0.0} / {s.TCold:0.0} / {s.TWarm:0.0}"; }));
        EarthParams NewWorld(EarthData d, out TestLog log)
        {
            var (logger, lines) = TestLog.Create();
            log = lines;
            return ParamsBuilderChecks.NewParams(null, new EarthMapConfig(), d, log: logger);
        }
        // a world made before Earth 2.1.0: saved without the field
        static EarthParams Older(EarthParams p) { var old = ProtoBuf.Serializer.DeepClone(p); old.Climate1318 = 0; return old; }

        foreach (var missing in new[] { new[] { Today }, Array.Empty<string>() })
        {
            string with = missing.Length > 0 ? "as packaged, without temperature.bin" : "with temperature.bin beside it";
            var opened = new HashSet<string>();
            var data = Data(missing, opened);
            var p = NewWorld(data, out var log);
            check(p.Climate1318 == EarthData.Climate1318Version && log.Count(EnumLogType.Error) == 0,
                "0087: " + with + " a new world gets Climate1318 1, without an error in the log (" + p.Climate1318 + "; " + string.Join("; ", log.Lines.Where(l => l.Type == EnumLogType.Error).Select(l => l.Text)) + ")");
            p.ConfigureClimateData(data);
            check(data.FineTemperatures && data.Paleo1318 && Is1318(data), "0087: " + with + " a new world reads the temperatures of around 1318 (" + Read(data) + ")");
            var old = Older(p);
            // (its own data, as a server starts with it: the choice must not lean on an earlier world's)
            var oldData = Data(missing, opened);
            old.ConfigureClimateData(oldData);
            check(old.Climate1318 == 0 && oldData.FineTemperatures && Is1318(oldData), "EA-0384: " + with + " a world saved with Climate1318 0 reads them too, its record unchanged (" + Read(oldData) + ")");
            check(!opened.Contains(Today) && data.FineTemperatureError == null && oldData.FineTemperatureError == null, "EA-0384: " + with + " no world asks for temperature.bin");
        }

        // no temperature-1318.bin, or a damaged one: the 0.25° grid, also where temperature.bin is at hand
        var coarse = Data(new[] { Today, Past });
        byte[] whole;
        using (var s = EarthData.OpenDataFile(root, Past)) whole = EarthBinary.ReadAll(s);
        foreach (var (what, missing, damaged) in new[] { ("without either file", new[] { Today, Past }, (byte[])null), ("with temperature.bin only", new[] { Past }, null), ("with a damaged temperature-1318.bin", new[] { Today }, whole[..20]) })
        {
            var data = Data(missing, past: damaged);
            var p = NewWorld(data, out var log);
            check(p.Climate1318 == 0 && log.Count(EnumLogType.Error) == 1 && log.Says(EnumLogType.Error, "earthdata/" + Past) && !log.Says(EnumLogType.Error, Today),
                "0087: " + what + " a new world goes without Climate1318, and the log names temperature-1318.bin (" + string.Join("; ", log.Lines.Where(l => l.Type == EnumLogType.Error).Select(l => l.Text)) + ")");
            foreach (var world in new[] { p, ProtoBuf.Serializer.DeepClone(p) })
            {
                if (world != p) world.Climate1318 = EarthData.Climate1318Version;
                world.ConfigureClimateData(data);
                coarse.SetClimateFix(world.ClimateData);
                check(!data.FineTemperatures && !data.Paleo1318 && Places.All(x => { var a = data.SampleClimate(x.Lat, x.Lon); var b = coarse.SampleClimate(x.Lat, x.Lon); return a.TMean == b.TMean && a.TCold == b.TCold && a.TWarm == b.TWarm; }),
                    "EA-0384: " + what + " a world with Climate1318 " + world.Climate1318 + " reads the 0.25° grid's temperatures (" + Read(data) + ")");
            }
        }
    }
}
