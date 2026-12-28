using System.Reflection;
using EarthMap;
using EarthMap.Core;
using EarthMap.Probing;

namespace EarthRuler;

/// <summary>
/// (fix window T2, EA-0284) The probe's health checks, offline, each with a planted fault it must catch:
/// <list type="bullet">
/// <item>Probe.Offline refuses what the server refuses (fields this build does not know, rules newer than the build, a world
/// made before 2.0.0), before anything is built; every params file of the ruler's matrix passes;</item>
/// <item>a model's health fails on a climate fix that is not the world's, on lake rules without lake depths, and on GLO-90
/// squares kept on the built-in heights for good (a saved world's fallback list).</item>
/// </list>
///   dotnet EarthRuler.dll probe-selftest &lt;mod folder&gt; &lt;store|-&gt; &lt;matrix folder&gt;
/// Without a store the model checks are skipped (a SKIPPED line, which Run-All counts).
/// </summary>
static class ProbeChecks
{
    public static int Run(string mod, string store, string matrix)
    {
        int failed = 0, skipped = 0;
        void Check(string name, bool ok) { Console.WriteLine((ok ? "ok   " : "FAIL ") + name); if (!ok) failed++; }
        var refused = typeof(Probe).GetMethod("Refused", BindingFlags.NonPublic | BindingFlags.Static);
        Check("Probe has its refusal of params the server refuses", refused != null);
        string Refusal(EarthParams p)
        {
            try { refused?.Invoke(null, new object[] { p }); return null; }
            catch (TargetInvocationException e) when (e.InnerException is ProbeDataMissing m) { return m.Message; }
        }
        // every row the matrix measures, with its changes, passes unless marked "refuses" (level A's rows are unchanged)
        int rows = 0;
        foreach (var row in MatrixRun.Read(matrix))
        {
            string why = Refusal(MatrixRun.ParamsOf(matrix, row));
            if ((why != null) != row.Refuses) Check("matrix row " + row.Name + (row.Refuses ? " is marked refuses and passes" : " is refused: " + why), false);
            rows++;
        }
        Check($"the matrix's {rows} rows pass the refusal (or are marked refuses)", rows > 0);
        var basic = Program.LoadParams(Path.Combine(matrix, "params", "new-earth-200.params.txt"));
        EarthParams Copy(EarthParams p) => Probe.ReadParams(Probe.WriteParams(p));
        // a protobuf field this build does not know (field 9999, varint 1), as a newer Earth would save it
        var bytes = Probe.WriteParams(basic).Concat(new byte[] { 0xF8, 0xE7, 0x04, 0x01 }).ToArray();
        var unknown = Probe.ReadParams(bytes);
        Check("PLANT params with a field this build does not know are refused", unknown.HasUnknownFields && Refusal(unknown) is string u && u.Contains("does not know"));
        var newer = Copy(basic); newer.ClimateData = EarthData.ClimateFixVersion + 1;
        Check("PLANT params with rules newer than the build are refused", Refusal(newer) is string n && n.Contains("newer"));
        var older = Copy(basic); older.Enabled = true; older.CreatedWith = "1.0.2";
        Check("PLANT params of a world made before 2.0.0 are refused", Refusal(older) is string o && o.Contains("refuses"));
        Check("the plain params pass", Refusal(basic) == null);
        if (store == "-" || !Directory.Exists(store))
        {
            skipped += 4;
            Console.WriteLine("SKIPPED 4: the probe's model health checks (no data store given)");
        }
        else
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var probe = Probe.Offline(basic, mod, store);
            var model = (TerrainModel)typeof(Probe).GetField("model", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(probe);
            Console.WriteLine($"model of new-earth-200 built in {sw.Elapsed.TotalSeconds:0.0} s");
            string Health(EarthParams p)
            {
                try { Probe.Live(model, p).Healthy(); return null; }
                catch (ProbeDataMissing e) { return e.Message; }
            }
            Check("the offline model is healthy live", Health(basic) == null);
            if (basic.ClimateData > 0)
            {
                var otherFix = Copy(basic); otherFix.ClimateData = basic.ClimateData - 1 > 0 ? basic.ClimateData - 1 : basic.ClimateData + 1;
                Check("PLANT a world whose climate fix is not the one the data applied fails", Health(otherFix) is string c && c.Contains("climate fix"));
            }
            else Check("the matrix's new-earth-200 has a climate fix to plant against", false);
            if (basic.LakeRules >= 1 && model.LakeOutlines != null)
            {
                var depths = model.LakeDepths;
                model.LakeDepths = null;
                Check("PLANT lake rules without lake depths fail", Health(basic) is string l && l.Contains("lake depths"));
                model.LakeDepths = depths;
            }
            else Check("the matrix's new-earth-200 has lake outlines and lake rules to plant against", false);
            if (model.Fine != null)
            {
                model.Fine.SetFallback(new[] { FineElevation.Key(60, 6) });
                Check("PLANT a saved GLO-90 fallback square fails and is named", Health(basic) is string f && f.Contains("60, 6"));
            }
            else Check("the matrix's new-earth-200 reads GLO-90 to plant against", false);
        }
        Console.WriteLine(failed == 0 ? $"RESULT probe-selftest: all passed{(skipped > 0 ? $" ({skipped} skipped)" : "")}" : $"RESULT probe-selftest: {failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
