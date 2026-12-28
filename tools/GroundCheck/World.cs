using System.Globalization;
using EarthMap.Core;

namespace GroundCheck;

/// <summary>
/// Earth's ground as a new world builds it, offline: the ground rules and tiles (assets plus the 30″ sets in the data
/// folder), GLO-90 heights for each place's relief, the climate (fine temperature and rain and the climate fix, as new
/// worlds load it), the floodplain grid and the ice and permafrost fields. Rivers and lakes are Earth's terrain and are not
/// built here: a place is dry land unless the caller says it lies in a river valley.
/// </summary>
sealed class World
{
    public readonly string Root, DataFolder;
    public readonly GroundColumns Model;
    public readonly EarthData Data;
    public readonly FloodplainGrid Floods;
    /// <summary>GLWD v2's wetland shares (wetlands.bin), for ground rules 3's peat odds.</summary>
    public readonly WetlandGrid Wetlands;
    /// <summary>Earth's river reaches by place (rivers.bin), for the height above the nearest river.</summary>
    public readonly RiverProximity Rivers;
    public readonly string Preset;
    public readonly int GroundRules;
    /// <summary>Columns as built in blocks (--built): each layer's bottom is its last block's depth on the world's curve, as
    /// a player digging reads it; else the layers' real depths in metres (the model before rounding into blocks).</summary>
    public static bool Built;
    /// <summary>A folder searched first for the rules' data-folder files (--ground-extra): drafts of new ground sets (ground
    /// rules 3's, before they are in a data release).</summary>
    public static string GroundExtra;
    /// <summary>Load Earth's terrain (earthdata/terrain.bin: elevation with the sea floor, sea and lake shares), for the
    /// floors; other modes read GLO-90 alone.</summary>
    public static bool WithTerrain;
    readonly Dictionary<(int, int), DemTiles.Tile> dem = new();

    /// <summary>The play styles' vertical scales (metres per block at sea level), as the probe of the rocks audit used.</summary>
    public static readonly Dictionary<string, (int Height, bool Linear)> Presets = new()
    {
        ["1:100"] = (384, false), ["1:25"] = (512, true), ["1:10"] = (1024, true),
    };

    public World(string root, string dataFolder, string preset = "1:10", int groundRules = GroundColumns.RulesVersion)
    {
        Root = root; DataFolder = dataFolder; Preset = preset; GroundRules = groundRules;
        // offline, the world is walked tile by tile: keep what is unpacked (the game's budget is 192 MB)
        GroundTile.BudgetBytes = 6L << 30;
        string rules = File.ReadAllText(Path.Combine(root, "assets/earth/config/ground-rules-v1.json"));
        var (h, linear) = Presets[preset];
        double top = 1 / new VerticalScale(h, 110, h - 2, 1000, 47, 20, linear).Slope(0);
        Model = GroundColumns.Load(rules, ReadAsset, DepthCurve.For(DepthCurve.Default, top, 110), 1234,
            f => GroundExtra != null && File.Exists(Path.Combine(GroundExtra, Path.GetFileName(f))) ? Path.Combine(GroundExtra, Path.GetFileName(f))
                 : Path.Combine(dataFolder, "ground", Path.GetFileName(f)));
        Model.LayerRounding = !Built;
        Data = EarthData.LoadFromFolder(root, WithTerrain);
        Data.SetFineTemperature(true); Data.SetFineRain(true); Data.SetClimateFix(true);
        // the reaches new worlds build their rivers from (rivers-glo90.bin: levels from GLO-90, as the places' heights)
        byte[] rb = EarthDataStore.Bytes(dataFolder, EarthData.Glo90RiversFile);
        Rivers = rb != null ? new RiverProximity(RiverData.Read(rb, EarthData.Glo90RiversFile)) : null;
        string wp = Path.Combine(root, "assets/earth/config/wetlands.bin");
        byte[] wb = File.Exists(wp) ? File.ReadAllBytes(wp) : EarthDataStore.Bytes(dataFolder, "wetlands.bin");
        Wetlands = wb != null ? WetlandGrid.Read(wb) : null;
        string fp = Path.Combine(root, "assets/earth/config/floodplains.bin");
        Floods = File.Exists(fp) ? FloodplainGrid.Read(File.ReadAllBytes(fp)) : null;
    }

    byte[] ReadAsset(string loc)
    {
        var p = Path.Combine(Root, "assets", loc.Split(':')[0], loc.Split(':')[1]);
        return File.Exists(p) ? File.ReadAllBytes(p) : null;
    }

    // ------------------------------------------------------------------ heights

    DemTiles.Tile Dem(int latS, int lonW)
    {
        lock (dem)
        {
            if (dem.TryGetValue((latS, lonW), out var t)) return t;
            string p = Path.Combine(DataFolder, "glo90", DemTiles.ShortName(latS, lonW) + ".egl");
            t = File.Exists(p) ? DemTiles.Decode(File.ReadAllBytes(p)) : null;
            if (dem.Count > 600) dem.Clear();
            return dem[(latS, lonW)] = t;
        }
    }

    /// <summary>GLO-90 height (m), bilinear; NaN where the store has no tile (sea, or a tile not downloaded).</summary>
    public double Elev(double lat, double lon)
    {
        int latS = (int)Math.Floor(lat), lonW = (int)Math.Floor(lon);
        var t = Dem(latS, lonW);
        if (t == null) return double.NaN;
        double r = (latS + 1 - lat) * t.Rows, c = (lon - lonW) * t.Cols;
        int r0 = Math.Clamp((int)r, 0, t.Rows - 1), c0 = Math.Clamp((int)c, 0, t.Cols - 1);
        int r1 = Math.Min(r0 + 1, t.Rows - 1), c1 = Math.Min(c0 + 1, t.Cols - 1);
        double fr = r - r0, fc = c - c0;
        return (t.At(r0, c0) * (1 - fc) + t.At(r0, c1) * fc) * (1 - fr) + (t.At(r1, c0) * (1 - fc) + t.At(r1, c1) * fc) * fr;
    }

    // ------------------------------------------------------------------ places

    /// <summary>A dry-land place as the game would describe it: elevation and relief from GLO-90, aridity and the yearly
    /// mean from the climate, the floodplain grid. <paramref name="riverValley"/>: as if Earth's river ran beside it.</summary>
    public GroundPlace PlaceAt(double lat, double lon, bool withRelief, bool riverValley = false)
    {
        double e = Elev(lat, lon);
        var place = new GroundPlace
        {
            Elevation = double.IsNaN(e) ? 0 : e, Surface = GroundSurface.Land, RegionalRock = true,
            GroundRules = GroundRules, NearRiver = riverValley,
        };
        var cs = Data.SampleClimate(lat, lon);
        if (!double.IsNaN(cs.TMean))
        {
            place.HasTemperature = true;
            place.TMean = cs.TMean - 0.0065 * Math.Max(0, place.Elevation);
            place.TCold = cs.TCold - 0.0065 * Math.Max(0, place.Elevation);
            place.Arid = SoilFertility.AridGround(cs.Rain, cs.DrySummer, cs.PenmanFactor);
            place.Floodplain = place.Arid && Floods != null && !double.IsNaN(e) && Floods.Floods(lat, lon, e);
        }
        // ground rules 3's peat odds: GLWD's peatland in the 0.1° cell, as the game fills it (GroundPass)
        if (Wetlands != null) place.PeatShare = Wetlands.PeatlandShare(lat, lon);
        if (withRelief && !double.IsNaN(e))
        {
            var mean = new double[1]; var slope = new double[1]; var norm = new double[1];
            double cosL = Math.Cos(lat * Math.PI / 180);
            // units of 100 m around the place, as the rocks audit's probe and GroundColumnsTests
            GroundRelief.Field(0, 0, 1, (u, v) => Elev(lat - v * 100 / 111320.0, lon + u * 100 / (111320.0 * cosL)), 100, 100,
                Model.ReliefRadiusMetres, mean, slope, Model.ReliefWeight, norm);
            if (!double.IsNaN(mean[0]))
            {
                place.HasRelief = true; place.Relief = e - mean[0]; place.Slope = slope[0]; place.ReliefNorm = norm[0];
            }
        }
        return place;
    }

    /// <summary>A sea or lake floor as the game describes it: Earth's terrain elevation there (negative under the sea), no
    /// relief, and no temperature (the game gives it on land, beaches and river beds only).</summary>
    public GroundPlace FloorAt(double lat, double lon, double elevation, bool lake) => new()
    {
        Elevation = elevation, Surface = GroundSurface.Water, Lake = lake, RegionalRock = true, GroundRules = GroundRules,
    };

    /// <summary>The column Earth builds at a place, as layers in metres and reference classes; null where no ground data
    /// reaches it (a floor also counts with only its floor substrate).</summary>
    public Profile Build(double lat, double lon, in GroundPlace place)
    {
        var s = Model.At(lat, lon, place);
        if (s.Soil == null && s.CoverUnit == null && (place.Surface != GroundSurface.Water || s.Seabed == null)) return null;
        var col = new GroundColumn();
        Model.Build(s, place.Surface, col);
        var p = new Profile { Lat = lat, Lon = lon, Sample = s, Place = place, HandOff = col.HandOff, Fertility = col.TopsoilFertility, Column = col };
        double prev = 0;
        for (int i = 0; i < col.Count; i++)
        {
            double end = Built ? (col.End[i] == int.MaxValue ? double.PositiveInfinity : Model.Curve.Metres(col.End[i])) : col.EndMetres[i];
            if (double.IsInfinity(end) || end > 5000) end = Math.Max(prev, 5000);
            string mat = Model.Materials[col.Material[i]];
            p.Layers.Add(new Layer(prev, end, Classes.OfEarth(mat), mat));
            prev = end;
        }
        return p;
    }
}

/// <summary>One column, Earth's or measured: layers from the top in metres, with a reference class each.</summary>
sealed class Profile
{
    public double Lat, Lon;
    public readonly List<Layer> Layers = new();
    public GroundSample Sample;
    public GroundPlace Place;
    public bool HandOff;
    public int Fertility = -1;
    /// <summary>Earth's column as built (null for a measured one).</summary>
    public GroundColumn Column;

    /// <summary>Metres of loose ground above bedrock, or above the end of the column when it hands off to the regional rock.</summary>
    public double CoverMetres
    {
        get
        {
            foreach (var l in Layers) if (l.Class == Classes.Bedrock) return l.Top;
            return Layers.Count > 0 ? Layers[^1].Bottom : 0;
        }
    }

    /// <summary>The class at a depth (m), null below the column.</summary>
    public string ClassAt(double depth)
    {
        foreach (var l in Layers) if (depth >= l.Top && depth < l.Bottom) return l.Class;
        return HandOff && Layers.Count > 0 && depth >= Layers[^1].Bottom ? Classes.Bedrock : null;
    }

    /// <summary>The class over most of a depth band (m), ignoring classes in <paramref name="skip"/>.</summary>
    public string MainClass(double top, double bottom, params string[] skip)
    {
        var w = new Dictionary<string, double>();
        foreach (var l in Layers)
        {
            double a = Math.Max(top, l.Top), b = Math.Min(bottom, l.Bottom);
            if (b > a && Array.IndexOf(skip, l.Class) < 0) w[l.Class] = w.GetValueOrDefault(l.Class) + (b - a);
        }
        if (HandOff && Layers.Count > 0 && bottom > Layers[^1].Bottom && Array.IndexOf(skip, Classes.Bedrock) < 0)
            w[Classes.Bedrock] = w.GetValueOrDefault(Classes.Bedrock) + (bottom - Math.Max(top, Layers[^1].Bottom));
        return w.Count == 0 ? null : w.OrderByDescending(x => x.Value).First().Key;
    }

    public bool HasWithin(string cls, double depth, double minThickness = 0)
    {
        double t = 0;
        foreach (var l in Layers) if (l.Class == cls && l.Top < depth) t += Math.Min(depth, l.Bottom) - l.Top;
        return t > minThickness;
    }

    public string Describe(int max = 10) => string.Join(" | ", Layers.Take(max).Select(l => string.Format(CultureInfo.InvariantCulture,
        "{0} {1:0.##} m", l.Material ?? l.Class, l.Bottom - l.Top))) + (HandOff ? " | (regional rock below)" : "");
}

readonly record struct Layer(double Top, double Bottom, string Class, string Material);
