// (EA-0423) The game's own rain query answers with Earth's rain for past days too, on both sides: the Seasons mod greens dry
// land from the last 32 days of WeatherSystemBase.GetPrecipitation (docs/REFLECTION-SURFACE.md, row 19). Offline: Earth's
// weather patches as a running world puts them on, the game's own server and client weather systems, a real WeatherModel.
using System.Reflection;
using System.Runtime.CompilerServices;
using EarthMap;
using EarthMap.Core;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

static partial class Checks
{
    internal static void PastRain(string repo)
    {
        const int Width = 256000, Length = 102400, Days = 32;
        const double HoursPerDay = 24, Today = 1000.5;
        var data = EarthData.LoadFromFolder(repo, false);
        Check(data.Weather != null && data.WeatherGround != null, "past rain: weather.bin and the weather's ground load");
        var geo = EarthLayout.Build(new LayoutInput
        {
            WorldWidth = Width, CwRingStart = 25600, CwRingLength = 204800, CwEquatorZ = Length / 2.0, CwPoleDistance = Length / 2.0 - 48, CwBandInner = 608,
        }, data, out _);
        WeatherModel Model() => new(data.Weather, geo, new WeatherSettings { DaysPerYear = 108, HoursPerDay = HoursPerDay, Rules = WeatherSettings.Newest }, 12345)
            { Ground = data.WeatherGround };
        // what each side must answer, from a model of its own
        var expected = Model();
        var places = new[] { (Name: "Tucson", Lat: 32.22, Lon: -110.97), ("Alice Springs", -23.7, 133.88), ("Riga", 56.95, 24.1), ("Mumbai", 19.1, 72.9) };
        foreach (var side in new[] { EnumAppSide.Server, EnumAppSide.Client })
        {
            var log = new World();
            ICoreAPI api = side == EnumAppSide.Server ? Fake.Make<ICoreServerAPI>("api", log.Log, log.Show) : Fake.Make<ICoreClientAPI>("api", log.Log, log.Show);
            ((Fake)(object)api).Values["get_Side"] = side;
            var mod = new TestMod();
            typeof(Mod).GetProperty("Logger").SetValue(mod, Fake.Make<ILogger>("log", log.Log, log.Show));
            var earth = new EarthWeather();
            typeof(ModSystem).GetProperty("Mod").SetValue(earth, mod);
            void Set(string field, object value) => (typeof(EarthWeather).GetField(field, Any) ?? throw new Exception("EarthWeather." + field + " not found")).SetValue(earth, value);
            string instance = side == EnumAppSide.Server ? "serverInstance" : "clientInstance";
            Set("api", api);
            Set("model", Model());
            Set(instance, earth);
            var game = (WeatherSystemBase)RuntimeHelpers.GetUninitializedObject(side == EnumAppSide.Server ? typeof(WeatherSystemServer) : typeof(WeatherSystemClient));
            game.api = api;
            try
            {
                typeof(EarthWeather).GetMethod("Apply", Any).Invoke(earth, null);
                Check(EarthWeather.RainPatched, $"past rain, {side}: Earth's rain patch is on");
                int wet = 0, dry = 0;
                foreach (var (name, lat, lon) in places)
                {
                    geo.FromGeo(lat, lon, out double x, out double z);
                    int wrong = 0;
                    for (int h = 0; h <= Days * 24; h++)
                    {
                        double day = Today - h / 24.0;
                        float want = Math.Max(0, (float)expected.Cloudness(x, z, day * HoursPerDay) - 0.5f);
                        if (game.GetPrecipitation(x, 110, z, day) != want) wrong++;
                        if (want > 0) wet++; else dry++;
                    }
                    Check(wrong == 0, $"past rain, {side}: {name}'s last {Days} days, hour by hour, are Earth's rain ({wrong} of {Days * 24 + 1} hours differ)");
                    // the overload that is given the climate, at the middle of the block
                    var pos = new BlockPos((int)x, 110, (int)z, 0);
                    Check(game.GetPrecipitation(pos, Today - 20.25, null) == Math.Max(0, (float)expected.Cloudness(pos.X + 0.5, pos.Z + 0.5, (Today - 20.25) * HoursPerDay) - 0.5f),
                        $"past rain, {side}: {name}, asked with a climate, 20 days ago");
                }
                Check(wet > 50 && dry > 50, $"past rain, {side}: the days asked hold rain and dry hours ({wet} wet, {dry} dry)");
            }
            finally
            {
                typeof(EarthWeather).GetMethod("Release", Any).Invoke(earth, null);
                Set(instance, null);
            }
            Check(!EarthWeather.RainPatched && Harmony.GetPatchInfo(AccessTools.Method(typeof(WeatherSystemBase), "GetRainCloudness"))?.Owners.Contains("earth.weather") != true,
                $"past rain, {side}: the patch is off again");
        }
    }
}
