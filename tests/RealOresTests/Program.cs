using EarthMap.Core;
using System.Diagnostics;

// The ore rules against their page, src/RealOres/README.md: one file here for each group of its 14 rules.
//   dotnet run -c Release --project tests/RealOresTests -- [repo root] [only sections whose name has this word]
static partial class Program
{
    static int passed, failed, skipped;

    static void Check(bool ok, string what)
    {
        if (ok) passed++; else failed++;
        Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
    }
    static void Info(string what) => Console.WriteLine("       " + what);
    static void Skip(int count, string what) { skipped += count; Console.WriteLine($"SKIPPED {count}: {what}"); }

    static int Main(string[] args)
    {
        Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        Files.Load(args.Length > 0 ? Path.GetFullPath(args[0]) : Directory.GetCurrentDirectory());
        var all = Stopwatch.StartNew();
        foreach (var (name, body) in new (string, Action)[]
        {
            ("Rule 1: the files", TheFiles),
            ("Every deposit is taken out or kept", EveryDeposit),
            ("Settings: a server's own numbers", OwnSettings),
            ("Rule 2: where", Levels),
            ("Rule 3: how often", HowOften),
            ("Rule 3: small islands and coasts", SmallIslands),
            ("Rule 3: coasts of the real maps", RealCoasts),
            ("Rule 4: how much at a scattered spot", HowMuchScattered),
            ("Rules 3 and 4: chunk order and borders", ChunkOrder),
            ("Rule 5: known places are certain", KnownAreCertain),
            ("Rule 5: whichever chunk asks first", KnownWhicheverAsksFirst),
            ("Rules 6 and 7: how much at known places, and their form", KnownAmounts),
            ("Rule 8: which coal", WhichCoal),
            ("Rule 9: how deep", HowDeep),
            ("Rule 9: the rock of likely ground", RockOfLikelyGround),
            ("Rules 10 and 11: shape", Shape),
            ("Rule 12: direction", Direction),
            ("The pick", Pick),
            ("The pick where the ore ends", PickWhereOreEnds),
            ("Start: every ore has a kind", EveryOreHasAKind),
            ("Rules 4 and 6: no more than the most", NoMoreThanTheMost),
            ("Rule 13: known places across the jump line", KnownAcrossTheLine),
            ("The real rock", RealRock),
        })
        {
            if (args.Length > 1 && !name.Contains(args[1], StringComparison.OrdinalIgnoreCase)) continue;
            Console.WriteLine("== " + name);
            var one = Stopwatch.StartNew();
            try { body(); }
            catch (Exception e) { failed++; Console.WriteLine("  FAIL exception: " + e); }
            Info($"{one.Elapsed.TotalSeconds:0.0} s");
        }
        Console.WriteLine($"{(failed == 0 ? "PASS" : "FAILED")}: {passed} checks ok, {failed} failed, {all.Elapsed.TotalSeconds:0} s");
        return failed > 0 ? 1 : skipped > 0 ? 3 : 0;
    }
}