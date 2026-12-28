using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ModSystemOrder;

// SU-0013 (gate G3, round 4, Codex): regression tests for tools/ModSystemOrder's StartOrderReader. Each case compiles a
// small candidate assembly against a fake game (VintagestoryAPI with ModSystem, Mods/VSEssentials with ModStdWorldGen),
// reads its start order and checks the systems, their orders and the problems. Output goes to a temporary folder that is
// removed at the end. Exit 0 when every check passes.
static class Program
{
    static int checks, failures;
    static string work;
    static readonly List<MetadataReference> runtime = new List<MetadataReference>();

    static bool Check(bool ok, string what)
    {
        checks++;
        if (ok) return true;
        failures++;
        Console.Error.WriteLine("FAIL " + what);
        return false;
    }

    static string Compile(string name, string source, string folder, params string[] references)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, name + ".dll");
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12));
        var refs = runtime.Concat(references.Select(r => (MetadataReference)MetadataReference.CreateFromFile(r)));
        var compilation = CSharpCompilation.Create(name, new[] { tree }, refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var result = compilation.Emit(path);
        if (!result.Success)
            throw new InvalidOperationException(name + " does not compile: " + string.Join("; ", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        return path;
    }

    static int Main()
    {
        string rt = Path.GetDirectoryName(typeof(object).Assembly.Location);
        foreach (string dll in Directory.GetFiles(rt, "*.dll"))
        {
            string n = Path.GetFileName(dll);
            if (n == "netstandard.dll" || n == "mscorlib.dll" || n == "System.Private.CoreLib.dll" || (n.StartsWith("System.", StringComparison.Ordinal) && !n.StartsWith("System.Private.", StringComparison.Ordinal) && n != "System.IO.Compression.Native.dll"))
            {
                try { runtime.Add(MetadataReference.CreateFromFile(dll)); } catch (BadImageFormatException) { }
            }
        }
        work = Path.Combine(Path.GetTempPath(), "modsystemorder-tests-" + Guid.NewGuid().ToString("N"));
        string game = Path.Combine(work, "game");
        try
        {
            // the fake game: ModSystem declares the virtual slot (0.1, as vanilla); VSEssentials' ModStdWorldGen overrides it
            string api = Compile("VintagestoryAPI", "namespace Vintagestory.API.Common { public abstract class ModSystem { public virtual double ExecuteOrder() => 0.1; } }", game);
            string ess = Compile("VSEssentials", "namespace Vintagestory.ServerMods { public abstract class ModStdWorldGen : Vintagestory.API.Common.ModSystem { public override double ExecuteOrder() => 0.2; } }",
                Path.Combine(game, "Mods"), api);
            // another mod's assembly the candidate references but the game folder does not hold
            string other = Compile("OtherMod", "namespace OtherMod { public class Base : Vintagestory.API.Common.ModSystem { } }", Path.Combine(work, "elsewhere"), api);

            const string usings = "using Vintagestory.API.Common; using Vintagestory.ServerMods;\nnamespace Fx {\n";
            int n = 0;
            (List<(string name, double? order)> order, List<string> problems) Case(string body, params string[] extra)
            {
                string dll = Compile("Candidate" + (++n), usings + body + "\n}", Path.Combine(work, "case" + n), new[] { api, ess }.Concat(extra).ToArray());
                using var reader = new StartOrderReader(game);
                var order = reader.Read(dll);
                return (order, reader.Problems.ToList());
            }
            string Show(List<(string name, double? order)> o) => string.Join(", ", o.Select(s => s.name + "@" + StartOrderReader.Show(s.order)));
            bool Is(List<(string name, double? order)> o, params (string, double)[] expect) =>
                o.Count == expect.Length && o.Zip(expect).All(p => p.First.name == p.Second.Item1 && p.First.order == p.Second.Item2);

            // 1. a plain override is read; the order is stable by ExecuteOrder, type order kept on ties
            var (o1, p1) = Case("public class A : ModSystem { public override double ExecuteOrder() => 0.06; }\npublic class B : ModSystem { public override double ExecuteOrder() => 0.05; }\npublic class C : ModSystem { public override double ExecuteOrder() => 0.06; }");
            Check(Is(o1, ("Fx.B", 0.05), ("Fx.A", 0.06), ("Fx.C", 0.06)) && p1.Count == 0, $"plain overrides: B, A, C ({Show(o1)}; {string.Join("; ", p1)})");

            // 2. override sealed counts
            var (o2, p2) = Case("public class S : ModSystem { public sealed override double ExecuteOrder() => 0.07; }");
            Check(Is(o2, ("Fx.S", 0.07)) && p2.Count == 0, $"a sealed override counts ({Show(o2)}; {string.Join("; ", p2)})");

            // 3. no override: vanilla's 0.1, read from the fake game's ModSystem
            var (o3, p3) = Case("public class D : ModSystem { }");
            Check(Is(o3, ("Fx.D", 0.1)) && p3.Count == 0, $"no override reads ModSystem's own 0.1 ({Show(o3)})");

            // 4. an intermediate base in the candidate, and one in the game (ModStdWorldGen), with and without an override
            var (o4, p4) = Case("public abstract class Mid : ModSystem { public override double ExecuteOrder() => 0.3; }\npublic class E : Mid { }\npublic class F : ModStdWorldGen { }\npublic class G : ModStdWorldGen { public override double ExecuteOrder() => 0.7; }");
            Check(Is(o4, ("Fx.F", 0.2), ("Fx.E", 0.3), ("Fx.G", 0.7)) && p4.Count == 0, $"intermediate bases: E from Mid 0.3, F from ModStdWorldGen 0.2, G its own 0.7 ({Show(o4)}; {string.Join("; ", p4)})");

            // 5. hiding: new, new virtual, static, another return type: each reported, and the game's order is read
            var (o5, p5) = Case("public class H1 : ModSystem { public new double ExecuteOrder() => 0.06; }");
            Check(Is(o5, ("Fx.H1", 0.1)) && p5.Count == 1 && p5[0].Contains("hides") && p5[0].Contains("new, not virtual"), $"`new` hides: reported, 0.1 read ({Show(o5)}; {string.Join("; ", p5)})");
            var (o6, p6) = Case("public class H2 : ModSystem { public new virtual double ExecuteOrder() => 0.06; }");
            Check(Is(o6, ("Fx.H2", 0.1)) && p6.Count == 1 && p6[0].Contains("new virtual"), $"`new virtual` hides: reported ({Show(o6)}; {string.Join("; ", p6)})");
            var (o7, p7) = Case("public class H3 : ModSystem { public new static double ExecuteOrder() => 0.06; }");
            Check(Is(o7, ("Fx.H3", 0.1)) && p7.Count == 1 && p7[0].Contains("static"), $"static hides: reported ({Show(o7)}; {string.Join("; ", p7)})");
            var (o8, p8) = Case("public class H4 : ModSystem { public new int ExecuteOrder() => 1; }");
            Check(Is(o8, ("Fx.H4", 0.1)) && p8.Count == 1 && p8[0].Contains("not double"), $"another return type hides: reported ({Show(o8)}; {string.Join("; ", p8)})");
            // hiding in an intermediate base is reported for the system below it
            var (o9, p9) = Case("public abstract class HMid : ModSystem { public new double ExecuteOrder() => 0.06; }\npublic class H5 : HMid { }");
            Check(Is(o9, ("Fx.H5", 0.1)) && p9.Count == 1 && p9[0].StartsWith("Fx.H5:", StringComparison.Ordinal), $"hiding in an intermediate base: reported for the system ({Show(o9)}; {string.Join("; ", p9)})");

            // 6. overloads are other methods: generic, with parameters: not read, not a problem
            var (o10, p10) = Case("public class O : ModSystem { public override double ExecuteOrder() => 0.08; public double ExecuteOrder<T>() => 0.9; public double ExecuteOrder(int x) => 0.9; }");
            Check(Is(o10, ("Fx.O", 0.08)) && p10.Count == 0, $"generic and parameter overloads are not the slot ({Show(o10)}; {string.Join("; ", p10)})");

            // 7. an explicit interface implementation has another metadata name: not seen
            var (o11, p11) = Case("public interface IOrdered { double ExecuteOrder(); }\npublic class I : ModSystem, IOrdered { double IOrdered.ExecuteOrder() => 0.9; public override double ExecuteOrder() => 0.04; }\npublic class J : ModSystem, IOrdered { double IOrdered.ExecuteOrder() => 0.9; }");
            Check(Is(o11, ("Fx.I", 0.04), ("Fx.J", 0.1)) && p11.Count == 0, $"explicit interface implementations are not the slot ({Show(o11)}; {string.Join("; ", p11)})");

            // 8. types that are not mod systems are not judged (gate G3 round 4): a helper with any ExecuteOrder
            var (o12, p12) = Case("public class Helper { public double ExecuteOrder() => 0.06; }\npublic class Helper2 { public static double ExecuteOrder() => 0.06; }\npublic class Helper3 : Helper { public new virtual double ExecuteOrder() => 1; }\npublic class K : ModSystem { public override double ExecuteOrder() => 0.06; }");
            Check(Is(o12, ("Fx.K", 0.06)) && p12.Count == 0, $"helpers with an ExecuteOrder are neither listed nor problems ({Show(o12)}; {string.Join("; ", p12)})");

            // 9. abstract systems are not listed (the game makes only concrete ones)
            var (o13, p13) = Case("public abstract class L : ModSystem { public override double ExecuteOrder() => 0.06; }");
            Check(o13.Count == 0 && p13.Count == 0, $"an abstract system is not listed ({Show(o13)})");

            // 10. a base that cannot be resolved fails: the type might be a system
            var (o14, p14) = Case("public class M : OtherMod.Base { }", other);
            Check(o14.Count == 0 && p14.Count == 1 && p14[0].Contains("OtherMod") && p14[0].Contains("not found"), $"an unresolved base is a problem ({string.Join("; ", p14)})");

            // 11. the comparison is exact: 0.06 and 0.06001 differ; the same lists are the same
            var a = new List<(string, double?)> { ("Fx.A", 0.06) };
            var b = new List<(string, double?)> { ("Fx.A", 0.06001) };
            Check(!StartOrderReader.Same(a, b) && StartOrderReader.Same(a, new List<(string, double?)> { ("Fx.A", 0.06) }), "the start orders are compared as exact doubles");
            Check(StartOrderReader.Show(0.06001) == "0.06001" && StartOrderReader.Show(0.06) == "0.06", "orders print round-trip");

            // 12. declared order changes (SU-0013 B2, target.md 19): only the declared doubles may change, and the relative
            // order must not
            var baseOrder = new List<(string, double?)> { ("Fx.A", 0.06), ("Fx.B", 0.06), ("Fx.C", 0.1), ("Fx.D", 0.1) };
            var declared = new List<(string, double, double)> { ("Fx.B", 0.06, 0.060001), ("Fx.D", 0.1, 0.100001) };
            var dp = new List<string>();
            var expect = StartOrderReader.Declare(baseOrder, declared, dp);
            var good = new List<(string, double?)> { ("Fx.A", 0.06), ("Fx.B", 0.060001), ("Fx.C", 0.1), ("Fx.D", 0.100001) };
            Check(dp.Count == 0 && StartOrderReader.Same(expect, good), $"declared changes applied: the candidate with them is the same ({string.Join("; ", dp)})");
            var swapped = new List<(string, double?)> { ("Fx.B", 0.060001), ("Fx.A", 0.06), ("Fx.C", 0.1), ("Fx.D", 0.100001) };
            Check(!StartOrderReader.Same(expect, swapped), "plant: two systems swapped with the declared doubles still differ");
            var wrong = new List<(string, double?)> { ("Fx.A", 0.06), ("Fx.B", 0.060002), ("Fx.C", 0.1), ("Fx.D", 0.100001) };
            Check(!StartOrderReader.Same(expect, wrong), "plant: a double other than the declared one differs");
            Check(!StartOrderReader.Same(expect, baseOrder), "plant: the declared change not made differs");
            var dp2 = new List<string>();
            StartOrderReader.Declare(baseOrder, new List<(string, double, double)> { ("Fx.B", 0.07, 0.070001), ("Fx.Z", 0.1, 0.100001) }, dp2);
            Check(dp2.Count == 2 && dp2[0].Contains("Fx.B") && dp2[0].Contains("0.06") && dp2[1].Contains("Fx.Z") && dp2[1].Contains("0 such"),
                $"plant: a declared old double the base lacks, and a declared system the base lacks, are problems ({string.Join("; ", dp2)})");
            string declaredFile = Path.Combine(work, "declared.txt");
            File.WriteAllText(declaredFile, "# comment\nFx.B 0.06 0.060001\n\nFx.D 0.1 0.100001\n");
            var read = StartOrderReader.ReadDeclared(declaredFile);
            Check(read.Count == 2 && read[0] == ("Fx.B", 0.06, 0.060001) && read[1] == ("Fx.D", 0.1, 0.100001), "a declared file is read, comments and blank lines left out");
            File.WriteAllText(declaredFile, "Fx.B 0.06\n");
            bool threw = false;
            try { StartOrderReader.ReadDeclared(declaredFile); } catch (FormatException) { threw = true; }
            Check(threw, "plant: a declared line without its new double is refused");
            // (Gemini's review of B2-R0) non-finite doubles, a no-op, a system declared twice: refused
            foreach (string bad in new[] { "Fx.B 0.06 NaN\n", "Fx.B 0.06 Infinity\n", "Fx.B 0.06 0.06\n", "Fx.B 0.06 0.060001\nFx.B 0.060001 0.06\n" })
            {
                File.WriteAllText(declaredFile, bad);
                bool refused = false;
                try { StartOrderReader.ReadDeclared(declaredFile); } catch (FormatException) { refused = true; }
                Check(refused, $"plant: the declared file '{bad.Replace("\n", " / ")}' is refused");
            }

            // 13. (SU-0013 B2-Probe) a system declared "moved" left Earth for a test mod: it leaves the base
            File.WriteAllText(declaredFile, "Fx.C 0.1 moved\n");
            var moved = StartOrderReader.ReadDeclared(declaredFile);
            Check(moved.Count == 1 && moved[0].name == "Fx.C" && moved[0].old == 0.1 && double.IsNaN(moved[0].next), "a moved line is read with a NaN new double");
            var gone = new List<(string, double?)> { ("Fx.A", 0.06), ("Fx.B", 0.06), ("Fx.D", 0.1) };
            var mp = new List<string>();
            Check(StartOrderReader.Same(StartOrderReader.Declare(baseOrder, moved, mp), gone) && mp.Count == 0, "a moved system gone from the candidate: the same");
            Check(!StartOrderReader.Same(StartOrderReader.Declare(baseOrder, moved, mp), baseOrder) && mp.Count == 0, "plant: a moved system still in the candidate at its old double differs");
            var elsewhere = new List<(string, double?)> { ("Fx.A", 0.06), ("Fx.B", 0.06), ("Fx.C", 0.2), ("Fx.D", 0.1) };
            Check(!StartOrderReader.Same(StartOrderReader.Declare(baseOrder, moved, mp), elsewhere), "plant: a moved system still in the candidate at another double differs");
            var mp2 = new List<string>();
            StartOrderReader.Declare(baseOrder, new List<(string, double, double)> { ("Fx.Z", 0.1, double.NaN) }, mp2);
            Check(mp2.Count == 1 && mp2[0].Contains("Fx.Z"), "plant: a moved system the base lacks is a problem");
            File.WriteAllText(declaredFile, "Fx.C moved 0.1\n");
            bool refusedMoved = false;
            try { StartOrderReader.ReadDeclared(declaredFile); } catch (FormatException) { refusedMoved = true; }
            Check(refusedMoved, "plant: a moved line without its old double is refused");
        }
        catch (Exception e) { Check(false, "the fixture assemblies compile and are read: " + e.Message); }
        finally { try { Directory.Delete(work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

        Console.WriteLine(failures == 0 ? $"PASS {checks} ModSystemOrder checks" : $"FAIL {failures} of {checks} ModSystemOrder checks");
        return failures == 0 ? 0 : 1;
    }
}
