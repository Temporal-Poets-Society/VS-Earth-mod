using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VsApiCheck
{
    /// <summary>
    /// The JSON patch check on a fixture: a game asset and a patch file made under the run's output folder (second review,
    /// new finding 3: never the system's temporary folder; all of it inside the cleanup), with ops that need the order of
    /// operations, an op kind vanilla does not know, and the kinds the check does not replay (second review, new finding 4).
    /// <c>VsApiCheck --out &lt;folder&gt; --asset-self-test</c>; exit 1 when the check answers one of them wrongly.
    /// </summary>
    public static class AssetSelfTest
    {
        enum Want { Applies, Rejected, Unverified }

        public static int Run(string outDir)
        {
            string dir = Path.Combine(Path.GetFullPath(outDir), "asset-selftest-" + Guid.NewGuid().ToString("N"));
            Console.WriteLine("fixture in " + dir);
            var expected = new (Want want, string what)[]
            {
                (Want.Applies, "add at the end of an array"),
                (Want.Applies, "add at index 3, there only after the add before it (order of operations)"),
                (Want.Applies, "add a new key to an object"),
                (Want.Rejected, "add under a key that is not there"),
                (Want.Rejected, "an op kind vanilla does not know"),
                (Want.Unverified, "move (not replayed: vanilla's semantics are not reproduced)"),
                (Want.Unverified, "copy"),
                (Want.Unverified, "replace"),
                (Want.Unverified, "remove"),
                (Want.Unverified, "addeach"),
                (Want.Unverified, "addmerge"),
            };
            List<AssetPatchResult> results;
            try
            {
                string game = Path.Combine(dir, "game"), earth = Path.Combine(dir, "earth");
                Directory.CreateDirectory(Path.Combine(game, "assets", "survival", "config"));
                Directory.CreateDirectory(Path.Combine(earth, "assets", "earth", "patches"));
                File.WriteAllText(Path.Combine(game, "assets", "survival", "config", "fixture.json"), "{ list: [1, 2], obj: { x: 1 } }");
                File.WriteAllText(Path.Combine(earth, "assets", "earth", "patches", "fixture.json"), @"[
  { ""op"": ""add"", ""file"": ""game:config/fixture.json"", ""path"": ""/list/-"", ""value"": 3 },
  { ""op"": ""add"", ""file"": ""game:config/fixture.json"", ""path"": ""/list/3"", ""value"": 4 },
  { ""op"": ""add"", ""file"": ""game:config/fixture.json"", ""path"": ""/obj/y"", ""value"": 5 },
  { ""op"": ""add"", ""file"": ""game:config/fixture.json"", ""path"": ""/missing/y"", ""value"": 5 },
  { ""op"": ""frobnicate"", ""file"": ""game:config/fixture.json"", ""path"": ""/list"" },
  { ""op"": ""move"", ""file"": ""game:config/fixture.json"", ""fromPath"": ""/obj/x"", ""path"": ""/obj/z"" },
  { ""op"": ""copy"", ""file"": ""game:config/fixture.json"", ""fromPath"": ""/obj/x"", ""path"": ""/obj/w"" },
  { ""op"": ""replace"", ""file"": ""game:config/fixture.json"", ""path"": ""/obj/x"", ""value"": 6 },
  { ""op"": ""remove"", ""file"": ""game:config/fixture.json"", ""path"": ""/obj/x"" },
  { ""op"": ""addeach"", ""file"": ""game:config/fixture.json"", ""path"": ""/list/-"", ""value"": [7, 8] },
  { ""op"": ""addmerge"", ""file"": ""game:config/fixture.json"", ""path"": ""/obj"", ""value"": { ""v"": 9 } }
]");
                results = AssetPatches.Check(earth, game);
            }
            finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }
            int failures = 0;
            for (int i = 0; i < expected.Length; i++)
            {
                var r = i < results.Count ? results[i] : null;
                var got = r == null ? (Want?)null : r.Problem == null ? Want.Applies : r.Problem.StartsWith(AssetPatches.Unverified, StringComparison.Ordinal) ? Want.Unverified : Want.Rejected;
                bool ok = got == expected[i].want;
                if (!ok) failures++;
                Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {expected[i].what}: {(r == null ? "no result" : r.Problem ?? "applies")}");
            }
            Console.WriteLine(failures == 0 ? $"PASS {expected.Length} asset patch self-test cases" : $"FAIL {failures} of {expected.Length} asset patch self-test cases");
            return failures == 0 ? 0 : 1;
        }
    }
}
