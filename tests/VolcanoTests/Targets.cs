using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;

namespace VolcanoTests
{
    /// <summary>
    /// (SU-0013 Vo, target.md 16.4, "Loading on every target") Each compilation target that carries the two tables (the
    /// EarthMap.dll inside the built zip, Earth.Core.Tests.Common, FixtureCompare, FloodplainBake, Glo90Convert) loaded in a
    /// fresh child process and a fresh AssemblyLoadContext; both tables dumped by reflection; every dump must equal the
    /// pinned one. A missing or misnamed resource throws in the child, and the target fails.
    ///   VolcanoTests --targets --zip &lt;earth zip&gt; --dll &lt;the measured EarthMap.dll&gt; &lt;assembly&gt;...
    /// </summary>
    static class Targets
    {
        public static int Run(string[] args)
        {
            string zip = null, dll = null;
            var assemblies = new List<string>();
            for (int i = 1; i < args.Length; i++)
            {
                if (args[i] == "--zip") zip = args[++i];
                else if (args[i] == "--dll") dll = args[++i];
                else assemblies.Add(args[i]);
            }
            if (zip == null || dll == null || assemblies.Count == 0) { Console.WriteLine("usage: --targets --zip <zip> --dll <EarthMap.dll> <assembly>..."); return 2; }
            int failures = 0;
            // the zip's EarthMap.dll: the measured build's bytes, then itself a target
            string tmp = Path.Combine(Path.GetTempPath(), "volcano-targets-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                string fromZip = Path.Combine(tmp, "EarthMap.dll");
                using (var z = ZipFile.OpenRead(zip))
                {
                    var e = z.Entries.FirstOrDefault(x => x.FullName.Replace('\\', '/') == "EarthMap.dll");
                    if (e == null) { Console.WriteLine($"  FAIL the zip {zip} holds no EarthMap.dll at its root"); return 1; }
                    e.ExtractToFile(fromZip);
                }
                string a = Sha(fromZip), b = Sha(dll);
                bool same = a == b;
                Console.WriteLine((same ? "  ok   " : "  FAIL ") + $"the zip's EarthMap.dll is the measured build ({a}; measured {b})");
                if (!same) failures++;
                foreach (string asm in new[] { fromZip }.Concat(assemblies))
                {
                    var psi = Init.Child("--dump-catalogues", asm);
                    using var p = System.Diagnostics.Process.Start(psi);
                    string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                    p.WaitForExit();
                    var lines = output.Split('\n').Select(l => l.Trim()).ToList();
                    bool ok = p.ExitCode == 0 && lines.Contains($"peaks {Pinned.PeaksRows} {Pinned.PeaksSha}") && lines.Contains($"lakes {Pinned.LakesRows} {Pinned.LakesSha}");
                    Console.WriteLine((ok ? "  ok   " : "  FAIL ") + $"{asm}: {(ok ? "both tables equal the pinned ones" : $"exit {p.ExitCode}: " + string.Join(" | ", lines.Where(l => l.Length > 0).Take(3)))}");
                    if (!ok) failures++;
                }
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
            Console.WriteLine(failures == 0 ? "targets: all equal" : failures + " target check(s) failed");
            return failures == 0 ? 0 : 1;
        }

        /// <summary>The child: one assembly in a fresh load context, its two tables dumped.</summary>
        public static int Dump(string path)
        {
            try
            {
                var full = Path.GetFullPath(path);
                var alc = new AssemblyLoadContext("target", isCollectible: false);
                string dir = Path.GetDirectoryName(full);
                alc.Resolving += (ctx, name) =>
                {
                    string candidate = Path.Combine(dir, name.Name + ".dll");
                    return File.Exists(candidate) ? ctx.LoadFromAssemblyPath(candidate) : null;
                };
                var a = alc.LoadFromAssemblyPath(full);
                var peaks = Catalogues.Peaks(a);
                var lakes = Catalogues.Lakes(a);
                Console.WriteLine($"peaks {peaks.Rows} {peaks.Sha}");
                Console.WriteLine($"lakes {lakes.Rows} {lakes.Sha}");
                return 0;
            }
            catch (Exception e)
            {
                var inner = e is TargetInvocationException or TypeInitializationException ? e.InnerException ?? e : e;
                while (inner is TypeInitializationException or TargetInvocationException && inner.InnerException != null) inner = inner.InnerException;
                Console.WriteLine($"error {inner.GetType().Name}: {inner.Message}");
                return 1;
            }
        }

        static string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
    }
}
