using EarthMap;
using EarthMap.Probing;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace EarthRuler;

/// <summary>
/// The ruler as a server mod beside the candidate's Earth (headless server only, tools/Invoke-Ruler.ps1). Does nothing
/// unless EARTH_RULER_OUT names a folder. When the game runs it writes there:
/// <list type="bullet">
/// <item>params.bin: the world's saved params as the save holds them;</item>
/// <item>live.levela.txt: level A of the server's own model (Probe.Live);</item>
/// <item>offline.levela.txt: level A of the model the one model builder makes offline from params.bin, with the unpacked
/// Earth folder EARTH_RULER_MOD and this server's data store (Probe.Offline): equal to live.levela.txt, or the probes do
/// not measure what the game generates from;</item>
/// <item>verdict.txt: both SHA-256 and "same" or "DIFFERENT"; the log line EARTHRULER says the same.</item>
/// </list>
/// Then it stops the server (unless EARTH_RULER_KEEP is set: level B's recorder runs on).
/// </summary>
public sealed class RulerMod : ModSystem
{
    ICoreServerAPI sapi;

    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

    // after every Earth system (EarthMapSystem builds the model in its WorldReady step)
    public override double ExecuteOrder() => 1e9;

    /// <summary>(level B 7, P1) After every Start, before any StartServerSide: the publication checks go in for level B.</summary>
    public override void Start(ICoreAPI api)
    {
        if (api.Side == EnumAppSide.Server && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("EARTH_RULER_OUT"))
            && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("EARTH_RULER_LEVELB")))
            Publication.Install(api);
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        sapi = api;
        string outDir = Environment.GetEnvironmentVariable("EARTH_RULER_OUT");
        if (string.IsNullOrEmpty(outDir)) return;
        Directory.CreateDirectory(outDir);
        // level B (EARTH_RULER_LEVELB): its wrappers go in when world generation is set up, before any chunk
        LevelB levelB = null;
        try { levelB = LevelB.Start(api); }
        catch (Exception e) { api.Logger.Error("EARTHRULER level B could not start: {0}", e); File.WriteAllText(Path.Combine(outDir, "levelb.txt"), "ERROR " + e + "\nRESULT DIFFERENT\n"); }
        // saved worlds (EARTH_RULER_CREATE, EARTH_RULER_RING): touch no Earth type, so they run beside any 2.x release
        SavedWorlds saved = SavedWorlds.Start(api, outDir);
        void Stop() => api.Event.RegisterCallback(_ => { api.Logger.Notification("EARTHRULER stopping the server"); api.Server.ShutDown(); }, 1000);
        api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, () =>
        {
            if (Environment.GetEnvironmentVariable("EARTH_RULER_LIVE") != "0")
            {
                // on a thread of its own, as a generation thread reads (the main thread's GLO-90 switches are the game's)
                Exception failed = null;
                var t = new Thread(() => { try { LiveAgainstOffline(outDir); } catch (Exception e) { failed = e; } }) { Name = "earthruler", IsBackground = true };
                t.Start();
                t.Join();
                if (failed != null)
                {
                    api.Logger.Error("EARTHRULER failed: {0}", failed);
                    File.WriteAllText(Path.Combine(outDir, "verdict.txt"), "ERROR " + failed + "\n");
                }
            }
            if (levelB != null)
            {
                try { levelB.Run(Stop); }
                catch (Exception e) { int once = 0; EndRun(api, outDir, "level B", e, ref once, Stop); }
            }
            else if (saved != null)
            {
                try { saved.Run(Stop); }
                catch (Exception e) { api.Logger.Error("EARTHRULER saved worlds failed: {0}", e); Stop(); }
            }
            else Stop();
        });
    }

    /// <summary>(EA-0391) Ends a level B run whose own work failed: said in the log, levelb.txt says ERROR and RESULT DIFFERENT
    /// where it can be written (a record then has none, which the ruler fails), and the server stops. A server that has not
    /// ended after <see cref="StopSeconds"/> (its save needs the full disk too) is ended with exit code 3. Any thread.</summary>
    internal static void EndRun(ICoreServerAPI api, string outDir, string what, Exception e, ref int ended, Action stop)
        => EndRun(e, ref ended, text => api.Logger.Error("EARTHRULER {0} failed: {1}", what, text), text => File.WriteAllText(Path.Combine(outDir, "levelb.txt"), text),
            () => api.Event.EnqueueMainThreadTask(stop, "earthruler-end"),
            () => new Thread(() => { Thread.Sleep(StopSeconds * 1000); Environment.Exit(3); }) { Name = "earthruler-end", IsBackground = true }.Start());

    const int StopSeconds = 120;

    internal static void EndRun(Exception e, ref int ended, Action<string> say, Action<string> report, Action stop, Action killLater)
    {
        if (Interlocked.Exchange(ref ended, 1) != 0) return;
        // (each on its own: on a full disk the log and the report can fail as well, and the server must stop all the same)
        foreach (var step in new Action[] { killLater, () => say(e.ToString()), () => report("ERROR " + e + "\nRESULT DIFFERENT\n"), stop })
            try { step(); } catch (Exception) { }
    }

    void LiveAgainstOffline(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var core = sapi.ModLoader.GetModSystem<EarthMapSystem>();
        if (core?.Model == null || core.Params == null) throw new InvalidOperationException("Earth has no model in this world");
        var lines = new List<string> { "run " + Environment.GetEnvironmentVariable("EARTH_RULER_RUN_ID"), Program.Identity() };
        // the save's own bytes (as EarthMapSystem stores them), not the object in memory
        byte[] saved = sapi.WorldManager.SaveGame.GetData(EarthMapSystem.SaveKey) ?? SerializerUtil.Serialize(core.Params);
        File.WriteAllBytes(Path.Combine(outDir, "params.bin"), saved);
        File.WriteAllText(Path.Combine(outDir, "params.txt"), ParamsText.Write(Probe.ReadParams(saved)));
        var live = LevelA.Measure(Probe.Live(core.Model, core.Params));
        string livePath = Path.Combine(outDir, "live.levela.txt");
        File.WriteAllText(livePath, string.Join("\n", live) + "\n");
        string mod = Environment.GetEnvironmentVariable("EARTH_RULER_MOD");
        string store = Path.Combine(GamePaths.DataPath, "ModData", "earth");
        // (EA-0284) the server follows the save's off markers, the offline reference does not: such a world is not probed
        if (OffMarkersHeld() is { Count: > 0 } markers)
            throw new InvalidOperationException("the world's save holds " + string.Join(", ", markers) + ", which the offline reference does not follow: no live-against-offline check of this world");
        var offlineProbe = Probe.Offline(Probe.ReadParams(saved), mod, store);
        var offline = LevelA.Measure(offlineProbe);
        string offlinePath = Path.Combine(outDir, "offline.levela.txt");
        File.WriteAllText(offlinePath, string.Join("\n", offline) + "\n");
        File.WriteAllLines(offlinePath + ".sources", LevelA.SourceLines(offlineProbe));
        string a = Program.Sha(livePath), b = Program.Sha(offlinePath);
        lines.Add("live " + a);
        lines.Add("offline " + b);
        lines.Add(a == b ? "same" : "DIFFERENT");
        File.WriteAllLines(Path.Combine(outDir, "verdict.txt"), lines);
        sapi.Logger.Notification("EARTHRULER run {0} live {1} offline {2} {3}", Environment.GetEnvironmentVariable("EARTH_RULER_RUN_ID"), a, b, a == b ? "same" : "DIFFERENT");
    }

    /// <summary>(EA-0284) The off markers the server honours (EarthElevationSystem's *OffKey constants, read from the
    /// candidate) that this world's save holds.</summary>
    List<string> OffMarkersHeld()
    {
        var type = typeof(EarthMapSystem).Assembly.GetType("EarthMap.EarthElevationSystem") ?? throw new InvalidOperationException("no EarthMap.EarthElevationSystem");
        var keys = type.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string) && f.Name.EndsWith("OffKey", StringComparison.Ordinal))
            .Select(f => (string)f.GetRawConstantValue()).OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (keys.Count == 0) throw new InvalidOperationException("EarthElevationSystem names no *OffKey marker");
        return keys.Where(k => sapi.WorldManager.SaveGame.GetData(k) != null).ToList();
    }
}
