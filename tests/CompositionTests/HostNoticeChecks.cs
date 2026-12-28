// (EA-0248, EA-0250; Codex's review of the port's batch 38, finding 3) The notices' and the New world screen's wiring in the
// built EarthMapSystem: StartClientSide, run offline, leaves Earth's hook on the game's own click handler; the server's start
// subscribes HostNotices and each path that has something to tell hands it over (compiled code: these need a server to run).
// What HostNotices does with it is EarthWorldOptionsTests' (HostNoticesChecks).
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using EarthMap;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

static partial class Checks
{
    internal static void NewWorldBoxWiring()
    {
        Assembly.Load("VintagestoryLib");
        var click = AccessTools.Method(AccessTools.TypeByName("Vintagestory.Client.GuiScreenSingleplayerNewWorld"), "OnClickCellLeft");
        Check(click != null, "the New world screen has OnClickCellLeft");
        const string id = "earth.newworldbox";
        int Hooks() => Harmony.GetPatchInfo(click)?.Prefixes.Count(p => p.owner == id && p.PatchMethod.Name == "ListSelectPrefix") ?? 0;
        Check(Hooks() == 0, "no New world hook before a client starts");
        try
        {
            void StartClient()
            {
                var rig = Client("");
                var hooks = typeof(EarthMapSystem).GetField("climateHooks", Any); // Start's
                hooks.SetValue(rig.System, RuntimeHelpers.GetUninitializedObject(hooks.FieldType));
                typeof(Mod).GetProperty("Info").SetValue(rig.System.Mod, new ModInfo { ModID = "earth", Version = "0.0.0" });
                rig.System.StartClientSide(Fake.Make<ICoreClientAPI>("capi", rig.W.Log, rig.W.Show));
                Check(rig.Errors == 0, "StartClientSide logs no error (" + string.Join("; ", rig.W.Log.Where(l => l.StartsWith("log.Error("))) + ")");
            }
            StartClient();
            Check(Hooks() == 1, $"StartClientSide puts the hook on the New world screen (found {Hooks()})");
            StartClient();
            Check(Hooks() == 1, $"a second world's client adds no second hook (found {Hooks()})");
        }
        finally
        {
            new Harmony(id).UnpatchAll(id);
            typeof(EarthMapSystem).GetField("newWorldBoxBound", Any).SetValue(null, false);
        }
    }

    internal static void HostNoticeWiring()
    {
        var notices = typeof(EarthMapSystem).Assembly.GetType("EarthMap.HostNotices", true);
        var options = typeof(EarthMapSystem).Assembly.GetType("EarthMap.EarthWorldOptions", true);
        (MethodBase Method, List<Instr> Il, List<(int At, MethodBase Callee)> Calls) Body(string name)
        {
            var m = typeof(EarthMapSystem).GetMethods(Any | BindingFlags.DeclaredOnly).Single(x => x.Name == name);
            var il = Instructions(m, out bool complete);
            Check(complete && il.Count > 0, name + "'s IL reads to the end");
            return (m, il, Calls(m, il));
        }
        int At(List<(int At, MethodBase Callee)> calls, Type type, string name)
        {
            var at = calls.Where(c => c.Callee?.DeclaringType == type && c.Callee.Name == name).Select(c => c.At).ToList();
            return at.Count == 1 ? at[0] : -1;
        }

        var start = Body("StartServerSide");
        int made = start.Il.FindIndex(x => x.Op == OpCodes.Newobj && Resolve(start.Method, x)?.DeclaringType == notices);
        int subscribed = At(start.Calls, typeof(IServerEventAPI), "add_PlayerNowPlaying");
        int handler = subscribed < 0 ? -1 : PreviousLdftn(start.Il, subscribed);
        Check(made >= 0 && handler > made && Resolve(start.Method, start.Il[handler]) is MethodBase h && h.DeclaringType == notices && h.Name == "NowPlaying",
            "StartServerSide makes the notices and subscribes HostNotices.NowPlaying to PlayerNowPlaying");

        // after FinishNewWorld, and no branch from its "fresh" test on jumps past it: a saved world's start reads them too
        var init = Body("InitWorld");
        int finish = At(init.Calls, typeof(EarthMapSystem), "FinishNewWorld"), saved = At(init.Calls, notices, "AddSaved");
        Check(finish >= 0 && saved > finish, $"InitWorld adds the saved notices after FinishNewWorld (at {saved}, {finish})");
        int guard = Enumerable.Range(0, finish).Last(i => Branches(init.Il[i]));
        Check(Enumerable.Range(guard, saved - guard).All(i => !Branches(init.Il[i]) || Targets(init.Il, i) is { } t && t.All(o => o <= init.Il[saved].Offset)),
            "InitWorld adds the saved notices of new and saved Earth worlds alike");

        // (EA-0140) Rough Seas beside Earth's weather: asked by its mod id and the world's Weather, logged and told the host
        var rough = typeof(EarthMapSystem).Assembly.GetType("EarthMap.EarthWeather", true);
        string Said(bool installed, bool weather) => (string)rough.GetMethod("RoughSeasNotice", Any).Invoke(null, new object[] { installed, weather });
        Check(Said(true, true) is string warning && warning.Contains("Rough Seas") && warning.Contains("not supported") && Said(false, true) == null && Said(true, false) == null,
            "Rough Seas: one warning where both make the weather, none without it or without Earth's weather");
        int asked = At(init.Calls, rough, "RoughSeasNotice");
        Check(asked > saved && init.Il.Take(asked).Any(x => x.Op == OpCodes.Ldstr && (string)init.Method.Module.ResolveString((int)x.Operand) == "roughseas")
            && At(init.Calls, notices, "Warn") > asked, "InitWorld hands the Rough Seas warning to the notices");

        var created = Body("FinishNewWorld");
        int spawn = created.Calls.Where(c => c.Callee?.DeclaringType?.Name == "EarthSpawn" && c.Callee.Name == "Choose").Select(c => c.At).DefaultIfEmpty(-1).Single();
        Check(spawn >= 0 && At(created.Calls, notices, "Add") == spawn + 1, "FinishNewWorld hands EarthSpawn.Choose's answer to the notices");

        var resolve = Body("ResolveParams");
        int style = At(resolve.Calls, options, "VanillaStyleNotice");
        Check(style >= 0 && At(resolve.Calls, notices, "Add") > style, "ResolveParams hands the vanilla style's notice to the notices");
        int told = At(resolve.Calls, options, "BoxTold");
        Check(told > 1 && Branches(resolve.Il[told - 2]) && resolve.Il[told - 3] is var read && Resolved(resolve.Method, read) == "Enabled",
            "ResolveParams drops the box's notice only for a world left vanilla");
        Console.WriteLine("  host notices: the New world screen's hook by running StartClientSide; the server's subscription and hand-offs read from the IL");
    }

    static string Resolved(MethodBase m, Instr x)
    {
        try { return m.Module.ResolveMember((int)x.Operand)?.Name.Replace("get_", ""); } catch { return null; }
    }
}
