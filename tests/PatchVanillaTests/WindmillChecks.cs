using System.Reflection;
using System.Reflection.Emit;
using EarthMap;
using EarthMap.Core;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

// (EA-0428, Earth 2.2.1 for game 1.22) Windmills' own reading of Earth's wind: the curve, the world setting (earthWindmillWind: the real wind for full
// speed, or real wind), and the patch through EarthWeather's own Apply on this game's rotor: only the rotor's reading changes,
// only in an Earth world whose regions carry Earth's wind, and no other reader of WeatherDataSlowAccess.GetWindSpeed is patched.
static partial class Checks
{
    static double WindmillAt(double mps, double fullSpeedMps = EarthWeather.WindmillDefaultMps) =>
        EarthWeather.WindmillWind(mps / WeatherModel.MetersPerSecondPerUnit, fullSpeedMps);

    static void RunWindmills()
    {
        // the curve at the default, 7 m/s: a straight line from calm, capped at vanilla's strongest wind (1.5)
        Check(EarthWeather.WindmillDefaultMps == 7, "the default is 7 m/s for full speed");
        Check(EarthWeather.WindmillWind(0, 7) == 0 && EarthWeather.WindmillWind(-0.1, 7) == 0 && EarthWeather.WindmillWind(double.NaN, 7) == 0, "no wind, no turning");
        Check(Math.Abs(WindmillAt(1) - 0.6 / 7) < 1e-12 && WindmillAt(1) > 0.05, "a calm 1 m/s still turns slowly: " + WindmillAt(1));
        Check(Math.Abs(WindmillAt(3) - 1.8 / 7) < 1e-12, "a usual inland 3 m/s turns at 3/7 of full speed: " + WindmillAt(3));
        Check(Math.Abs(WindmillAt(7) - 0.6) < 1e-12, "a 7 m/s coast or ridge turns at vanilla's full speed 0.6: " + WindmillAt(7));
        Check(WindmillAt(6) > 0.5 && WindmillAt(8) > 0.6, "6-8 m/s is at or near full speed: " + WindmillAt(6) + ", " + WindmillAt(8));
        Check(Math.Min(0.6, WindmillAt(15)) == 0.6 && WindmillAt(15) < WeatherModel.MaxStrength, "a 15 m/s gale is past full speed (the rotor's own cap 0.6): " + WindmillAt(15));
        Check(WindmillAt(100) == WeatherModel.MaxStrength, "capped at vanilla's strongest wind 1.5: " + WindmillAt(100));
        // each choice: its own wind gives full speed, 1 m/s turns at 0.6 / choice, and the reading never falls as the wind rises
        foreach (double choice in EarthWeather.WindmillChoicesMps)
        {
            Check(Math.Abs(WindmillAt(choice, choice) - 0.6) < 1e-12 && Math.Abs(WindmillAt(1, choice) - 0.6 / choice) < 1e-12, "full speed at " + choice + " m/s");
            for (int mps = 0; mps < 40; mps++) Check(WindmillAt(mps + 1, choice) >= WindmillAt(mps, choice), "never falls as the wind rises: " + choice + ", " + mps);
            Console.WriteLine($"  windmill speed for full speed at {choice} m/s, at 1, 3, 5, 7, 10, 15 m/s: " + string.Join(", ", new[] { 1, 3, 5, 7, 10, 15 }.Select(v => Math.Min(0.6, WindmillAt(v, choice)).ToString("0.000"))));
        }
        // Real wind is full speed at 15 m/s (0.6 of vanilla's unit x 25), so 15 is no choice of its own
        Check(Math.Abs(EarthWeather.WindmillWind(0.37, 15) - 0.37) < 1e-12 && !EarthWeather.WindmillChoicesMps.Contains(15), "15 m/s for full speed would be Real wind, so it is not a choice");
        Check(EarthWeather.WindmillChoicesMps.SequenceEqual(new double[] { 3, 5, 7, 10 }), "the choices are 3, 5, 7 and 10 m/s");

        // the setting: each choice, Real wind (0 = no scaling), the default for none or anything else
        Check(EarthWeather.WindmillFullSpeedMps(null) == 7, "no setting: the default");
        foreach (double choice in EarthWeather.WindmillChoicesMps)
            Check(EarthWeather.WindmillFullSpeedMps(choice.ToString(System.Globalization.CultureInfo.InvariantCulture)) == choice, "the choice " + choice);
        Check(EarthWeather.WindmillFullSpeedMps("real") == 0 && EarthWeather.WindmillFullSpeedMps("Real") == 0, "Real wind: no scaling");
        foreach (string unknown in new[] { "", "8", "15", "0", "-3", "NaN", "Infinity", "seven", "7 m/s" })
            Check(EarthWeather.WindmillFullSpeedMps(unknown) == 7, "an unknown value falls back to the default: '" + unknown + "'");

        // the Earth tab offers exactly these, 7 by default, and a running world may change it
        using (var menu = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(WindmillRoot(), "worldconfig.json"))))
        {
            var attr = menu.RootElement.GetProperty("worldConfigAttributes").EnumerateArray().Single(a => a.GetProperty("code").GetString() == EarthWeather.WindmillWindKey);
            var values = attr.GetProperty("values").EnumerateArray().Select(v => v.GetString()).ToList();
            Check(values.SequenceEqual(EarthWeather.WindmillChoicesMps.Select(c => c.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(EarthWeather.WindmillRealWind)),
                "the Earth tab's choices are the code's, then Real wind: " + string.Join(", ", values));
            Check(attr.GetProperty("default").GetString() == "7" && attr.GetProperty("category").GetString() == "earth" && !attr.GetProperty("onlyDuringWorldCreate").GetBoolean()
                && attr.GetProperty("dataType").GetString() == "dropdown", "on the Earth tab, 7 by default, changeable on a running world");
            Check(values.All(v => EarthWeather.WindmillFullSpeedMps(v) == (v == "real" ? 0 : double.Parse(v, System.Globalization.CultureInfo.InvariantCulture))), "every value on the tab is read as itself");
        }
        // the rotor reads its wind once, from WeatherDataSlowAccess.GetWindSpeed(Vec3d), into the field the postfix scales
        var check = AccessTools.Method(typeof(BEBehaviorWindmillRotor), "CheckWindSpeed", new[] { typeof(float) });
        var slowRead = AccessTools.Method(typeof(WeatherDataReader), nameof(WeatherDataReader.GetWindSpeed), new[] { typeof(Vec3d) });
        var windField = AccessTools.Field(typeof(BEBehaviorWindmillRotor), "windSpeed");
        Check(check != null && check.DeclaringType == typeof(BEBehaviorWindmillRotor) && windField?.FieldType == typeof(double), "the rotor's CheckWindSpeed and its windSpeed field are there");
        var code = PatchProcessor.GetOriginalInstructions(check);
        Check(code.Count(c => c.Calls(slowRead)) == 1 && code.Any(c => c.StoresField(windField)), "CheckWindSpeed reads GetWindSpeed(Vec3d) once into windSpeed");

        // through EarthWeather's own Apply, as in a world: the rotor is patched, nothing else that reads the slow wind is
        var weather = new EarthWeather();
        var mod = new WindmillMod();
        typeof(Mod).GetProperty("Logger").SetValue(mod, WindmillFake.Of<ILogger>((m, a) => null));
        typeof(ModSystem).GetProperty("Mod").SetValue(weather, mod);
        var modelField = typeof(EarthWeather).GetField("model", AnyInstance);
        var controls = typeof(EarthWeather).GetProperty(nameof(EarthWeather.ControlsWind));
        var clientField = typeof(EarthWeather).GetField("clientInstance", AnyStatic);
        var regionPatched = typeof(EarthWeather).GetField("RegionWindPatched", AnyStatic);
        var test = new Harmony("earth.windmilltest");
        try
        {
            // the rotor's wind from a fake slow reader, patched first: a patched method is not inlined into the rotor's patched code
            test.Patch(slowRead, prefix: new HarmonyMethod(typeof(Checks), nameof(FakeSlowWind)));
            // (2.2.0) Apply asks the model's settings for hail and fog: without a model it binds only the rest, wind included
            typeof(EarthWeather).GetMethod("Apply", AnyInstance).Invoke(weather, null);
            modelField.SetValue(weather, System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(WeatherModel)));
            Check(EarthWeather.Active.Contains("windmills' own wind") && (bool)regionPatched.GetValue(null), "Apply patches the windmills and the regions' wind: " + string.Join(", ", EarthWeather.Active));
            Check(Earth(check, "earth.weather") == 1, "the rotor's CheckWindSpeed has Earth's one postfix");
            var patched = Harmony.GetAllPatchedMethods().Where(m => Earth(m, "earth.weather") > 0).ToList();
            var readers = new[] { typeof(ItemAxe), typeof(EntityButterfly), typeof(AiTaskButterflyRest), typeof(WeatherDataReader) };
            Check(!patched.Any(m => readers.Contains(m.DeclaringType)) && !patched.Contains(slowRead) && !patched.Any(m => m.Name == "pgetWindSpeed"),
                "no other reader of WeatherDataSlowAccess.GetWindSpeed, nor the reader itself, is patched: " + string.Join(", ", patched.Select(m => m.DeclaringType.Name + "." + m.Name)));
            Check(patched.Where(m => m.DeclaringType.Assembly == typeof(BEBehaviorWindmillRotor).Assembly).SequenceEqual(new MethodBase[] { check }),
                "the rotor is the weather's only patch in the survival mod");

            // the running rotor on a client (the turbulence check is the server's)
            Check(Math.Abs(RotorWind(15) - fakeSlowWind) < 1e-12, "no Earth weather on this side: the rotor keeps vanilla's reading");
            clientField.SetValue(null, weather);
            controls.SetValue(weather, true);
            fakeSlowWind = 3.0 / WeatherModel.MetersPerSecondPerUnit;
            Check(Math.Abs(RotorWind(15) - WindmillAt(3)) < 1e-12, "a world without the setting: 3 m/s at the default's 3/7: " + RotorWind(15));
            Check(Math.Abs(RotorTarget() - (float)WindmillAt(3)) < 1e-6, "its target speed follows: " + RotorTarget());
            foreach (double choice in EarthWeather.WindmillChoicesMps)
            {
                worldConfig.SetString(EarthWeather.WindmillWindKey, choice.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Check(Math.Abs(RotorWind(15) - WindmillAt(3, choice)) < 1e-12, "the setting " + choice + " m/s, read on the running rotor: " + RotorWind(15));
            }
            worldConfig.SetString(EarthWeather.WindmillWindKey, "3");
            Check(Math.Abs(RotorWind(15) - 0.6) < 1e-12, "changed again on the running world (/worldconfig): 3 m/s is full speed now");
            worldConfig.SetString(EarthWeather.WindmillWindKey, EarthWeather.WindmillRealWind);
            Check(RotorWind(15) == fakeSlowWind, "Real wind: the rotor keeps vanilla's reading of Earth's wind");
            worldConfig.SetString(EarthWeather.WindmillWindKey, "bogus");
            Check(Math.Abs(RotorWind(15) - WindmillAt(3)) < 1e-12, "an unknown setting: the default");
            worldConfig.SetString(EarthWeather.WindmillWindKey, "15");
            Check(Math.Abs(RotorWind(15) - WindmillAt(3)) < 1e-12, "15, no longer a choice: the default");
            worldConfig.SetInt(EarthWeather.WindmillWindKey, 10);
            Check(Math.Abs(RotorWind(15) - WindmillAt(3, 10)) < 1e-12, "a number in a server's config file is read too");
            worldConfig.SetInt(EarthWeather.WindmillWindKey, 15);
            Check(Math.Abs(RotorWind(15) - WindmillAt(3)) < 1e-12, "the number 15: the default");
            worldConfig.RemoveAttribute(EarthWeather.WindmillWindKey);
            fakeSlowWind = 15.0 / WeatherModel.MetersPerSecondPerUnit;
            RotorWind(15);
            Check(Math.Abs(RotorTarget() - 0.6f) < 1e-6, "a gale: vanilla's cap 0.6");
            Check(RotorWind(2) == 0, "out of the sun it stays still (vanilla's zero)");
            controls.SetValue(weather, false);
            Check(Math.Abs(RotorWind(15) - fakeSlowWind) < 1e-12, "an older Sea's own wind: the rotor keeps it");
            controls.SetValue(weather, true);
            regionPatched.SetValue(null, false);
            Check(Math.Abs(RotorWind(15) - fakeSlowWind) < 1e-12, "the regions' wind not Earth's (its patch refused): the rotor keeps vanilla's");
            regionPatched.SetValue(null, true);
            modelField.SetValue(weather, null);
            Check(Math.Abs(RotorWind(15) - fakeSlowWind) < 1e-12, "Earth's weather off in this world: the rotor keeps vanilla's");
        }
        finally
        {
            test.UnpatchAll(test.Id);
            clientField.SetValue(null, null);
            typeof(EarthWeather).GetMethod("Release", AnyInstance).Invoke(weather, null);
        }
        Check(Earth(check, "earth.weather") == 0 && !(bool)regionPatched.GetValue(null), "Release takes the rotor's patch out");
    }

    static double fakeSlowWind = 0.3;
    static bool FakeSlowWind(ref double __result) { __result = fakeSlowWind; return false; }

    sealed class RotorEntity : BlockEntity { }
    static BEBehaviorWindmillRotor rotor;
    /// <summary>The world's config the rotor's world gives (the setting is in it or not).</summary>
    static readonly TreeAttribute worldConfig = new();

    /// <summary>The wind a rotor holds after one CheckWindSpeed on a client, with <paramref name="light"/> sunlight at it.</summary>
    static double RotorWind(int light)
    {
        var accessor = WindmillFake.Of<IBlockAccessor>((m, a) => m.Name == "GetLightLevel" ? light : throw new NotSupportedException(m.Name));
        var world = WindmillFake.Of<IWorldAccessor>((m, a) => m.Name switch { "get_BlockAccessor" => accessor, "get_Config" => worldConfig, _ => throw new NotSupportedException(m.Name) });
        var api = WindmillFake.Of<ICoreAPI>((m, a) => m.Name switch { "get_Side" => (object)EnumAppSide.Client, "get_World" => world, _ => throw new NotSupportedException(m.Name) });
        var ws = (WeatherSystemBase)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(WeatherSystemClient));
        ws.WeatherDataSlowAccess = (WeatherDataReader)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(WeatherDataReader));
        var be = (RotorEntity)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(RotorEntity));
        be.Pos = new BlockPos(100, 170, 100, 0);
        rotor = (BEBehaviorWindmillRotor)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(BEBehaviorWindmillRotor));
        rotor.Blockentity = be;
        rotor.Api = api;
        AccessTools.Field(typeof(BEBehaviorWindmillRotor), "weatherSystem").SetValue(rotor, ws);
        AccessTools.Method(typeof(BEBehaviorWindmillRotor), "CheckWindSpeed").Invoke(rotor, new object[] { 1f });
        return (double)AccessTools.Field(typeof(BEBehaviorWindmillRotor), "windSpeed").GetValue(rotor);
    }

    static float RotorTarget() => (float)AccessTools.Property(typeof(BEBehaviorWindmillRotor), "TargetSpeed").GetValue(rotor);

    const BindingFlags AnyStatic = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
    const BindingFlags AnyInstance = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    sealed class WindmillMod : Mod { }

    /// <summary>The repository root: the first argument, else the folder above the test that holds EarthMap.csproj.</summary>
    static string WindmillRoot()
    {
        var args = Environment.GetCommandLineArgs();
        if (args.Length > 1 && File.Exists(Path.Combine(args[1], "EarthMap.csproj"))) return args[1];
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "EarthMap.csproj"))) return dir.FullName;
        throw new DirectoryNotFoundException("the repository root (pass it as the first argument)");
    }
}

/// <summary>An interface answered by a function (the rotor's api, world and block accessor, the weather's logger).</summary>
public class WindmillFake : DispatchProxy
{
    public System.Func<MethodInfo, object[], object> Call;
    protected override object Invoke(MethodInfo method, object[] args) => Call(method, args);

    public static T Of<T>(System.Func<MethodInfo, object[], object> call)
    {
        var p = Create<T, WindmillFake>();
        ((WindmillFake)(object)p).Call = call;
        return p;
    }
}
