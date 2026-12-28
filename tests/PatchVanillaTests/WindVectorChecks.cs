using System.Reflection;
using System.Reflection.Emit;
using EarthMap;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

// (1.23 port P3d) VanillaWindVector's readers on this game: the boat's sway reads GetWindSpeedAt(boat).X in
// EntityBoat.updateBoatSway on both sides (1.22.7: CurrentWindSpeedClient.X in OnRenderFrame, client only), and Earth hands
// it the vector's length there. Fails where the boat reader finds 0 reads (as P3a's OnRenderFrame target does on 1.23).
static partial class Checks
{
    const BindingFlags AnyStatic = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
    const BindingFlags AnyInstance = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    static readonly System.Type WindVector = typeof(PatchVanilla).Assembly.GetType("EarthMap.VanillaWindVector", true);
    const string WindKey = "seacontracts:vanillawind-vector";
    static object WindReader(string name) => WindVector.GetField(name, AnyStatic)?.GetValue(null);
    static int WindReads(object reader) => (int)WindVector.GetMethod("Reads", AnyStatic).Invoke(null, new[] { reader });
    static MethodInfo ReaderMethod(object reader) => ((System.Func<MethodInfo>)reader.GetType().GetField("Find").GetValue(reader))();

    /// <summary>A copy of <paramref name="reader"/> looking at another method (a planted fault).</summary>
    static object ReaderAt(object reader, System.Func<MethodInfo> find)
    {
        var copy = System.Activator.CreateInstance(reader.GetType(), nonPublic: true);
        foreach (var f in reader.GetType().GetFields(AnyInstance).Where(f => !f.IsInitOnly)) f.SetValue(copy, f.GetValue(reader));
        copy.GetType().GetField("Find").SetValue(copy, find);
        return copy;
    }

    static void RunWindVector()
    {
        var boatReader = WindReader("Boat");
        var shaderReader = WindReader("Shader");
        Check(boatReader != null && shaderReader != null, "VanillaWindVector names a boat reader and a shader reader");
        var sway = ReaderMethod(boatReader);
        var swayOnGame = AccessTools.Method(typeof(EntityBoat), "updateBoatSway");
        Check(sway != null && sway == swayOnGame, "the boat reader is EntityBoat.updateBoatSway: " + sway?.DeclaringType?.Name + "." + sway?.Name);
        // private and not virtual: Ships' rowing boat, which overrides updateBoatAngleAndMotion, cannot bypass it
        Check(sway.IsPrivate && !sway.IsVirtual, "updateBoatSway is private and not virtual");
        int boatReads = WindReads(boatReader), shaderReads = WindReads(shaderReader);
        Console.WriteLine($"  wind readers on this game: boat {boatReads} read(s), shader {shaderReads}");
        Check(boatReads == 1, "the boat reader finds its one read of GetWindSpeedAt(..).X (0 = boats sway by the vector's east part): " + boatReads);
        Check(shaderReads == 6, "the shader reader finds its six reads of the surface wind's X: " + shaderReads);

        // the rewritten code: the one read becomes Strength(Vec3d), no GetWindSpeedAt(..).X is left
        var strengthD = WindVector.GetMethod("Strength", new[] { typeof(Vec3d) });
        var windAt = AccessTools.Method(typeof(IBlockAccessor), nameof(IBlockAccessor.GetWindSpeedAt), new[] { typeof(Vec3d) });
        var vecX = AccessTools.Field(typeof(Vec3d), nameof(Vec3d.X));
        var args = new object[] { PatchProcessor.GetOriginalInstructions(sway), boatReader, 0 };
        var rewritten = (List<CodeInstruction>)WindVector.GetMethod("StrengthForX", AnyStatic).Invoke(null, args);
        Check(rewritten.Count(c => c.Calls(strengthD)) == 1, "the rewrite calls Strength(Vec3d) once");
        Check(!rewritten.Where((c, i) => c.Calls(windAt) && i + 1 < rewritten.Count && rewritten[i + 1].LoadsField(vecX)).Any(), "no GetWindSpeedAt(..).X is left");
        Check(Math.Abs((double)strengthD.Invoke(null, new object[] { new Vec3d(-0.6, 0.3, 0.8) }) - 1.0) < 1e-12 && (double)strengthD.Invoke(null, new object[] { null }) == 0,
            "Strength(Vec3d) is the horizontal length (Y left out), 0 for none");

        // planted faults: the check fails on P3a's target (OnRenderFrame, where 1.23 has no strength read) and on 1.22.7's needle
        Check(WindReads(ReaderAt(boatReader, () => AccessTools.Method(typeof(EntityBoat), nameof(EntityBoat.OnRenderFrame)))) == 0,
            "plant: P3a's target, EntityBoat.OnRenderFrame, has 0 reads on this game (the check above fails there)");
        Check(WindReads(ReaderAt(boatReader, () => AccessTools.Method(typeof(EntityBoat), "updateBoatAngleAndMotion"))) == 0,
            "plant: updateBoatAngleAndMotion (the design's first target) has 0 reads: the read is in updateBoatSway");

        // in a running boat, both sides through Earth's own Apply and Remove: an easterly (X < 0) sways the boat by its strength
        var east = new Vec3d(-0.6, 0, 0.8);
        Check(Math.Abs(SwayWind(east) + 0.6f) < 1e-6, "vanilla's boat sways by X alone: " + SwayWind(east));
        var logged = new List<string>();
        var log = ClimateFake.Of<ILogger>((m, a) => { if (a.Length > 0 && a[0] is string s) logged.Add(m.Name + ": " + string.Format(s, a.Length > 1 ? (object[])a[1] : System.Array.Empty<object>())); return null; });
        var serverCache = new Dictionary<string, object>();
        var clientCache = new Dictionary<string, object>();
        ICoreAPI Api(EnumAppSide side, Dictionary<string, object> cache) => ClimateFake.Of<ICoreAPI>((m, a) => m.Name switch
        {
            "get_Side" => (object)side,
            "get_ObjectCache" => cache,
            _ => throw new NotSupportedException(m.Name),
        });
        var server = Api(EnumAppSide.Server, serverCache);
        var client = Api(EnumAppSide.Client, clientCache);
        var apply = WindVector.GetMethod("Apply", AnyStatic);
        var remove = WindVector.GetMethod("Remove", AnyStatic);
        var active = (List<string>)WindVector.GetField("Active", AnyStatic).GetValue(null);
        var takesVector = WindVector.GetField("ReadersTakeVector", AnyStatic);
        int Earths(MethodBase m) => Earth(m, "earth.windvector");
        var shaderUpdate = ReaderMethod(shaderReader);
        try
        {
            apply.Invoke(null, new object[] { server, log });
            Check(Earths(sway) == 1 && Earths(shaderUpdate) == 0 && active.SequenceEqual(new[] { "boat rocking" }) && serverCache[WindKey] as string == "earth",
                "a server patches the boat alone and sets its key: " + string.Join(", ", active));
            Check(Math.Abs(SwayWind(east) - 1.0f) < 1e-6, "the server's boat sways by the wind's strength in an easterly: " + SwayWind(east));
            apply.Invoke(null, new object[] { client, log });
            Check(Earths(sway) == 1 && Earths(shaderUpdate) == 1 && (bool)takesVector.GetValue(null) && clientCache[WindKey] as string == "earth",
                "a single player's client adds the shader, keeps the one boat patch, and every client reader takes the vector");
            remove.Invoke(null, new object[] { client });
            Check(Earths(sway) == 1 && Earths(shaderUpdate) == 0 && !clientCache.ContainsKey(WindKey) && !(bool)takesVector.GetValue(null),
                "the client's leaving takes the shader out, the server's boat patch stays");
            remove.Invoke(null, new object[] { server });
            Check(Earths(sway) == 0 && active.Count == 0 && !serverCache.ContainsKey(WindKey), "the server's leaving takes the boat patch out");
            Check(Math.Abs(SwayWind(east) + 0.6f) < 1e-6, "vanilla's sway again after both left");
            Check(logged.Count == 0, "no line while every reader binds: " + string.Join(" | ", logged));

            // another mod holds the server's key: Earth leaves that side alone
            serverCache[WindKey] = "roughseas";
            apply.Invoke(null, new object[] { server, log });
            Check(Earths(sway) == 0 && logged.Count == 1 && logged[0].Contains("roughseas"), "a key held by another mod leaves the boat to it: " + logged.SingleOrDefault());
            remove.Invoke(null, new object[] { server });
            Check(serverCache[WindKey] as string == "roughseas", "Earth does not take another mod's key away");
        }
        finally
        {
            new Harmony("earth.windvector").UnpatchAll("earth.windvector");
        }
    }

    /// <summary>The wind strength vanilla's (or the patched) updateBoatSway takes from GetWindSpeedAt at a swimming boat.</summary>
    static float SwayWind(Vec3d wind)
    {
        var accessor = ClimateFake.Of<IBlockAccessor>((m, a) => m.Name == "GetWindSpeedAt" ? new Vec3d(wind.X, wind.Y, wind.Z) : throw new NotSupportedException(m.Name));
        var world = ClimateFake.Of<IWorldAccessor>((m, a) => m.Name == "get_BlockAccessor" ? accessor : throw new NotSupportedException(m.Name));
        var boat = new EntityBoat { World = world, Swimming = true };
        typeof(EntityBoat).GetMethod("updateBoatSway", AnyInstance).Invoke(boat, new object[] { 0.25f });
        return (float)typeof(EntityBoat).GetField("targetSwayWindSpeed", AnyInstance).GetValue(boat);
    }
}
