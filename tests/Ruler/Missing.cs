using EarthMap;
using EarthMap.Probing;

namespace EarthRuler;

/// <summary>
/// (Gate 1 condition 1) The missing-file test: every file a world's probe reads, taken away one at a time, must make the
/// probe fail (<see cref="ProbeDataMissing"/>) and never give values. One reference run lists the files read (a short level
/// A: <see cref="Patch"/> columns a side at each place, which reads every data file the full one does, the places' GLO-90
/// tiles aside); then each of them is hidden (<see cref="ProbeSources.Hidden"/>: asked for, it is not there) and the same run
/// must throw, naming it. A file of the mod that the data store also lists may be taken from the store instead, as the game
/// does (its copy is checked against the release's SHA-256): that passes when the store's copy was read. GLO-90 tiles (a
/// short level A reads a few hundred, each through the same check, ProbeSources' VerifyTile) are hidden for a sample of
/// <see cref="TileSample"/> spread over the list, every other file one at a time. Then (gate 1 condition 3) the missing
/// tile itself: a probe whose tiles are read from an empty folder (<see cref="ProbeSources.TileFolder"/>), built on this
/// thread and read on another, must fail on the model's count of reads that took other heights.
/// <code>dotnet EarthRuler.dll missing &lt;mod folder&gt; &lt;store&gt; &lt;params&gt; &lt;out .txt&gt;</code>
/// Exit 0 when every file's absence failed the probe, 1 otherwise.
/// </summary>
public static class Missing
{
    public const int Patch = 8;
    public const int TileSample = 8;

    public static int Run(string mod, string store, EarthParams p, string outFile)
    {
        var lines = new List<string>();
        void Say(string l) { Console.WriteLine(l); lines.Add(l); }

        int bad = 0;
        try
        {
            Probe.Offline(p, (ProbeSources)null);
            bad++;
            Say("FAIL null sources: no exception (expected ArgumentNullException, ParamName=sources)");
        }
        catch (Exception e)
        {
            bool ok = e is ArgumentNullException nullError && nullError.ParamName == "sources";
            if (!ok) bad++;
            string param = e is ArgumentException argument ? argument.ParamName ?? "<null>" : "<none>";
            Say((ok ? "ok   " : "FAIL ") + "null sources: " + e.GetType().FullName + ", ParamName=" + param
                + (ok ? "" : " (expected ArgumentNullException, ParamName=sources)"));
        }

        var reference = Probe.Offline(p, new ProbeSources(mod, store));
        LevelA.Measure(reference, Patch, 20);
        var all = reference.Sources.Read.Select(r => r.Path).ToList();
        var tiles = all.Where(f => f.EndsWith(EarthMap.Core.FineElevation.FileExtension, StringComparison.Ordinal)).ToList();
        var sample = tiles.Count <= TileSample ? tiles : Enumerable.Range(0, TileSample).Select(i => tiles[i * (tiles.Count - 1) / (TileSample - 1)]).Distinct().ToList();
        var files = all.Where(f => !tiles.Contains(f)).Concat(sample).ToList();
        Say("missing-file test: " + all.Count + " files read by the reference run (" + tiles.Count + " GLO-90 tiles, " + sample.Count + " of them hidden)");
        foreach (string f in files)
        {
            var sources = new ProbeSources(mod, store) { Hidden = new[] { f } };
            string result;
            try
            {
                LevelA.Measure(Probe.Offline(p, sources), Patch, 20);
                string name = f.Substring(f.LastIndexOf('/') + 1);
                result = f.StartsWith("mod/earthdata/") && sources.Read.Any(r => r.Path == "store/data/" + name)
                    ? "ok   (taken from the store's checked copy, as the game does) " + f
                    : "NOT DETECTED " + f;
            }
            catch (ProbeDataMissing e)
            {
                result = e.Message.Contains(f, StringComparison.Ordinal) ? "ok   " + f : "WRONG FILE " + f + ": " + e.Message;
            }
            catch (Exception e) { result = "OTHER ERROR " + f + ": " + e.GetType().Name + ": " + e.Message.Split('\n')[0]; }
            if (!result.StartsWith("ok")) bad++;
            Say(result);
        }
        // (gate 1 part 2, M2) every file of the mod served damaged (its first half): the store's are checked against their
        // pinned SHA-256 and the tiles against the release's heights, the mod's are not, so their readers must fail. A data
        // failure passes; another exception is an error row (never a value) and passes too, said as such
        foreach (string f in all.Where(f => f.StartsWith("mod/", StringComparison.Ordinal)))
        {
            string result;
            try
            {
                LevelA.Measure(Probe.Offline(p, new ProbeSources(mod, store) { Damaged = new[] { f } }), Patch, 20);
                result = "NOT DETECTED damaged " + f;
            }
            catch (ProbeDataMissing e) { result = "ok   damaged " + f + ": " + e.Message.Split('\n')[0]; }
            catch (Exception e) { result = "ok   damaged " + f + " (an error row, never a value): " + e.GetType().Name + ": " + e.Message.Split('\n')[0]; }
            if (!result.StartsWith("ok")) bad++;
            Say(result);
        }
        if (p.FineElevation >= 1)
        {
            string empty = Path.Combine(Path.GetTempPath(), "earthruler-no-tiles-" + Environment.ProcessId);
            Directory.CreateDirectory(empty);
            string result;
            try
            {
                var probe = Probe.Offline(p, new ProbeSources(mod, store) { TileFolder = empty });
                Exception thrown = null;
                var reader = new Thread(() => { try { LevelA.Measure(probe, Patch, 20); } catch (Exception e) { thrown = e; } });
                reader.Start();
                reader.Join();
                result = thrown is ProbeDataMissing m && m.Message.Contains("GLO-90 read", StringComparison.Ordinal)
                    ? "ok   no tiles: the reading thread failed: " + m.Message
                    : "NOT DETECTED no tiles" + (thrown != null ? ": " + thrown.GetType().Name + ": " + thrown.Message.Split('\n')[0] : "");
            }
            catch (ProbeDataMissing m) when (m.Message.Contains("GLO-90 read", StringComparison.Ordinal)) { result = "ok   no tiles: the build failed: " + m.Message; }
            catch (Exception e) { result = "OTHER ERROR no tiles: " + e.GetType().Name + ": " + e.Message.Split('\n')[0]; }
            finally { Directory.Delete(empty); }
            if (!result.StartsWith("ok")) bad++;
            Say(result);
        }
        Say(bad == 0 ? "every file's absence failed the probe" : bad + " check(s) failed");
        File.WriteAllLines(outFile, lines);
        return bad == 0 ? 0 : 1;
    }
}
