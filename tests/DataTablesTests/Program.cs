using System.Collections;
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;

// SU-0013 P-D (target.md 18.8 "Concurrency and lifecycle", "Loading on every target"; 17.7 for the stone lists) and K3-R0e.
// P-D's five tables plus K3's canals, straits, deltas and lake-area depths, on a built assembly:
//   DataTablesTests <root> [game folder]
//     on <root>\bin\Release\mod\EarthMap.dll: the sequential oracle (each table's dump after a cold start, in a fresh
//     process) equal to the pinned dumps; 20 fresh processes, each releasing 32 threads at a barrier onto the tables'
//     first use; and per table the publication test (the reader called directly, outside the type initialiser, while 8
//     threads read the accessor; a scratch build with a PublicationHook holds the writer there until they have read).
//     A fresh behaviour child checks MeanDepthForArea's exact bits at class bounds and their neighbours, infinities and
//     NaN, and CanalsFor's selection, order, trimming, case and duplicates, against literal expectations from c56b0af6.
//     K3's four publication checks fail until K3-A adds their readers; the other checks must already pass.
//   DataTablesTests --targets --zip <zip> --dll <measured EarthMap.dll> [--game <folder>] <assembly>...
//     the zip's EarthMap.dll is the measured build, and every target, each in a fresh process and load context, reads
//     the tables it carries (EarthMap.dll all; the others the game-free ones, Tables.Core) equal to the pinned dumps, and runs both
//     behaviour checks in a fresh child on every assembly.
//   DataTablesTests --dump-literal-lake-areas
//     dump c56b0af6's LakeShape if-chain transcribed as four literal rows, through the same Tables.Sha as the real table.
//   DataTablesTests --dump-literal-v
//     (SU-0013 V-R-Tables) dump DesertTree's taxon tests and Classify's eleven inline lists, transcribed from 02a9e801's
//     code as literal rows (VLiteral.cs), through the same Tables.Sha. V's tables that are fields there (EIVE codes, legacy
//     groups, the eight forest mixes, the four cover arrays) are pinned from 02a9e801's build. V's new fields and its readers
//     come with V-Readers: until then their oracle, initialisation and publication rows fail; behaviour passes.
// Exit 0 when every check passes.

const int Processes = 20, Threads = 32, Readers = 8;
var timeout = TimeSpan.FromSeconds(10);

string DefaultGame() => Environment.GetEnvironmentVariable("VINTAGE_STORY") is { Length: > 0 } g ? g
    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vintagestory");

if (args.Length == 0) { Console.WriteLine("usage: DataTablesTests <root> [game] | --targets ..."); return 2; }
switch (args[0])
{
    case "--dump": return Dump(args[1], args[2], args[3]);
    case "--dump-literal-v": return VLiteral.Dump();
    case "--dump-literal-lake-areas":
        var literal = new (double, double)[] { (1, 3.0), (10, 4.2), (100, 7.0), (double.NaN, 12.9) };
        Console.WriteLine($"lake-areas {literal.Length} {Tables.Sha(Tables.Get("lake-areas"), literal)}");
        return 0;
    case "--init-child": return InitChild(args[1], args[2]);
    case "--behaviour-child": return BehaviourChild(args[1], args[2]);
    case "--publication":
        try { return Publication(args[1], args[2], args[3]); }
        catch (Exception e) { var i = Tables.Inner(e); Console.WriteLine($"error {i.GetType().Name}: {i.Message}"); return 1; }
    case "--targets": return Targets(args);
}

string root = Path.GetFullPath(args[0]);
string game = args.Length > 1 ? args[1] : DefaultGame();
string dll = Path.Combine(root, "bin", "Release", "mod", "EarthMap.dll");
if (!File.Exists(dll)) { Console.WriteLine($"FAIL no {dll}: build EarthMap.csproj first"); return 1; }
int failures = 0;
void Report(bool ok, string what) { Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what); if (!ok) failures++; }

Console.WriteLine($"data tables of {dll}");
var (code, output) = Child("--dump", dll, game, "all");
var dumpLines = output.Split('\n').Select(l => l.Trim()).ToList();
var differences = Tables.All.Where(t => !dumpLines.Contains(Pinned.Line(t.Name)))
    .Select(t => dumpLines.FirstOrDefault(l => l.StartsWith(t.Name + " ")) ?? dumpLines.FirstOrDefault(l => l.StartsWith("error " + t.Name + " ")) ?? "missing " + t.Name).ToList();
Report(code == 0 && differences.Count == 0, "the sequential oracle (a cold start in a fresh process) equals the pinned dumps"
    + (differences.Count != 0 ? ": " + string.Join("; ", differences) : code != 0 ? ": " + Last(output) : ""));

int bad = 0; string firstBad = null;
for (int k = 0; k < Processes; k++)
{
    var (c, o) = Child("--init-child", dll, game);
    if (c != 0) { bad++; firstBad ??= $"process {k + 1}: {Last(o)}"; }
}
Report(bad == 0, $"initialisation: {Processes - bad} of {Processes} processes, {Threads} threads each at a barrier, equal to the pinned dumps" + (firstBad == null ? "" : "; " + firstBad));

var (behaviourCode, behaviourOutput) = Child("--behaviour-child", dll, game);
Report(behaviourCode == 0, "behaviour: " + Joined(behaviourOutput));

foreach (var t in Tables.All)
{
    var (c, o) = Child("--publication", dll, game, t.Name);
    Report(c == 0, $"publication of {t.Name}: {Last(o)}");
}
failures += Pins.Run(dll, game, root);
Console.WriteLine(failures == 0 ? "PASS data tables" : $"FAIL {failures} data-table check(s)");
return failures == 0 ? 0 : 1;

// ---- children ----

// the named tables (all, or core: the game-free ones, Tables.Core) dumped, one line each: "<name> <rows> <sha>"
int Dump(string asm, string game, string which)
{
    try
    {
        var a = Tables.Load(asm, game);
        int errors = 0;
        foreach (var t in Tables.All.Where(t => which == "all" || which == "core" && t.Core || which == t.Name))
        {
            try
            {
                var rows = Tables.Rows(a, t);
                Console.WriteLine($"{t.Name} {rows.Count} {Tables.Sha(t, rows)}");
            }
            catch (Exception e) { var i = Tables.Inner(e); Console.WriteLine($"error {t.Name} {i.GetType().Name}: {i.Message}"); errors++; }
        }
        return errors == 0 ? 0 : 1;
    }
    catch (Exception e) { var i = Tables.Inner(e); Console.WriteLine($"error {i.GetType().Name}: {i.Message}"); return 1; }
}

// Expectations come from c56b0af6's LakeShape if-chain and SeaChannels.CanalsFor, not the assembly under test's tables.
int BehaviourChild(string asm, string game)
{
    var a = Tables.Load(asm, game);
    int fails = 0;
    void Check(string member, Action check)
    {
        try { check(); Console.WriteLine($"ok {member}"); }
        catch (Exception e) { var i = Tables.Inner(e); Console.WriteLine($"FAIL {member}: {i.GetType().Name}: {i.Message}"); fails++; }
    }
    const BindingFlags statics = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
    Check("LakeDepthData.MeanDepthForArea (15 cases, exact 64 bits)", () =>
    {
        const string owner = "EarthMap.Core.LakeDepthData", member = "MeanDepthForArea";
        var method = a.GetType(owner, true).GetMethod(member, statics, null, new[] { typeof(double) }, null)
            ?? throw new MissingMethodException(owner, member);
        var cases = new (double Area, double Depth)[]
        {
            (double.NegativeInfinity, 3.0),
            (-1, 3.0),
            (0, 3.0),
            (Math.BitDecrement(1), 3.0),
            (1, 4.2),
            (Math.BitIncrement(1), 4.2),
            (Math.BitDecrement(10), 4.2),
            (10, 7.0),
            (Math.BitIncrement(10), 7.0),
            (Math.BitDecrement(100), 7.0),
            (100, 12.9),
            (Math.BitIncrement(100), 12.9),
            (1e300, 12.9),
            (double.PositiveInfinity, 12.9),
            (double.NaN, 12.9),
        };
        foreach (var (area, depth) in cases)
        {
            double got = (double)method.Invoke(null, new object[] { area });
            long expectedBits = BitConverter.DoubleToInt64Bits(depth), gotBits = BitConverter.DoubleToInt64Bits(got);
            if (gotBits != expectedBits)
                throw new InvalidDataException($"area {area:R}: expected {depth:R} (0x{expectedBits:x16}), got {got:R} (0x{gotBits:x16})");
        }
    });
    Check("SeaChannels.CanalsFor (10 cases, codes in order)", () =>
    {
        const string owner = "EarthMap.Core.SeaChannels", member = "CanalsFor";
        var method = a.GetType(owner, true).GetMethod(member, statics, null, new[] { typeof(IEnumerable<string>) }, null)
            ?? throw new MissingMethodException(owner, member);
        var cases = new (string[] Codes, string[] Expected)[]
        {
            (null, Array.Empty<string>()),
            (Array.Empty<string>(), Array.Empty<string>()),
            (new[] { "" }, Array.Empty<string>()),
            (new[] { "suez" }, new[] { "suez" }),
            (new[] { "panama" }, new[] { "panama" }),
            (new[] { "suez", "panama" }, new[] { "suez", "panama" }),
            (new[] { "panama", "suez" }, new[] { "panama", "suez" }),
            (new[] { " SUEZ " }, new[] { "suez" }),
            (new[] { "suez", "suez" }, new[] { "suez" }),
            (new[] { "kiel" }, Array.Empty<string>()),
        };
        foreach (var (codes, expected) in cases)
        {
            var returned = method.Invoke(null, new object[] { codes }) as IEnumerable
                ?? throw new InvalidDataException("returned no canals");
            var got = returned.Cast<object>().Select(c => (string)(c.GetType().GetField("Code")
                ?? throw new MissingFieldException(c.GetType().FullName, "Code")).GetValue(c)).ToArray();
            if (!got.SequenceEqual(expected))
                throw new InvalidDataException($"codes {Codes(codes)}: expected {Codes(expected)}, got {Codes(got)}");
        }
    });
    VLiteral.Behaviour(a, Check);
    return fails == 0 ? 0 : 1;
}

// 32 threads behind one barrier; each first uses one table (in turn), then dumps all of them against the pinned dumps
int InitChild(string asm, string game)
{
    var a = Tables.Load(asm, game);
    var barrier = new Barrier(Threads);
    var results = new string[Threads];
    var threads = Enumerable.Range(0, Threads).Select(me => new Thread(() =>
    {
        barrier.SignalAndWait();
        try
        {
            Tables.Rows(a, Tables.All[me % Tables.All.Length]);
            foreach (var t in Tables.All)
            {
                var rows = Tables.Rows(a, t);
                string line = $"{t.Name} {rows.Count} {Tables.Sha(t, rows)}";
                if (line != Pinned.Line(t.Name)) { results[me] = $"thread {me}: {line}"; return; }
            }
        }
        catch (Exception e) { var i = Tables.Inner(e); results[me] = $"thread {me}: {i.GetType().Name}: {i.Message}"; }
    })).ToArray();
    foreach (var th in threads) th.Start();
    foreach (var th in threads) th.Join();
    var badThreads = results.Where(r => r != null).ToList();
    Console.WriteLine(badThreads.Count == 0 ? $"all {Threads} threads equal" : $"{badThreads.Count} of {Threads} threads differ; first: {badThreads[0]}");
    return badThreads.Count == 0 ? 0 : 1;
}

// the reader called on one thread, outside the type initialiser, while 8 threads read the accessor; with a PublicationHook
// (a planted scratch build only) the writer is held there until every reader has read. The real reader fills a local array
// and returns it, so the accessor keeps the initialiser's table, and every reader sees it whole.
int Publication(string asm, string game, string name)
{
    var t = Tables.Get(name);
    var a = Tables.Load(asm, game);
    var field = Tables.Accessor(a, t);
    var reader = Tables.ReaderMethod(a, t);
    var before = field.GetValue(null);
    var beforeRows = Tables.AsRows(before);
    string pinned = Pinned.Line(t.Name), first = $"{t.Name} {beforeRows.Count} {Tables.Sha(t, beforeRows)}";
    if (first != pinned) { Console.WriteLine($"the table before the test is not the pinned one: {first}"); return 1; }
    var hook = a.GetType(t.ReaderOwner, true).GetField("PublicationHook", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
    using var atHook = new ManualResetEventSlim(false);
    using var readersDone = new CountdownEvent(Readers);
    var errors = new System.Collections.Concurrent.ConcurrentQueue<string>();
    if (hook != null)
        hook.SetValue(null, (Action)(() => { atHook.Set(); if (!readersDone.Wait(timeout)) errors.Enqueue("the readers did not finish within 10 s of the hook"); }));
    object returned = null;
    var writer = new Thread(() =>
    {
        try { returned = reader.Invoke(null, t.ReaderArgs); }
        catch (Exception e) { var i = Tables.Inner(e); errors.Enqueue($"the reader threw {i.GetType().Name}: {i.Message}"); }
    });
    writer.Start();
    var readers = Enumerable.Range(0, Readers).Select(me => new Thread(() =>
    {
        try
        {
            if (hook != null && !atHook.Wait(timeout)) { errors.Enqueue($"reader {me}: the writer did not reach the hook within 10 s"); return; }
            var rows = Tables.AsRows(field.GetValue(null));
            string line = $"{t.Name} {rows.Count} {Tables.Sha(t, rows)}";
            if (line != pinned) errors.Enqueue($"reader {me} saw {line}");
        }
        catch (Exception e) { var i = Tables.Inner(e); errors.Enqueue($"reader {me}: {i.GetType().Name}: {i.Message}"); }
        finally { readersDone.Signal(); }
    })).ToArray();
    foreach (var r in readers) r.Start();
    foreach (var r in readers) if (!r.Join(timeout)) errors.Enqueue("a reader did not finish within 10 s");
    if (!writer.Join(timeout)) errors.Enqueue("the writer did not finish within 10 s");
    if (!ReferenceEquals(field.GetValue(null), before)) errors.Enqueue("the reader replaced the accessor's table");
    if (returned is IList or IDictionary)
    {
        if (ReferenceEquals(returned, before)) errors.Enqueue("the reader returned the accessor's own table, not a fresh one");
        var got = Tables.AsRows(returned);
        string line = $"{t.Name} {got.Count} {Tables.Sha(t, got)}";
        if (line != pinned) errors.Enqueue($"the reader returned {line}");
    }
    else if (errors.IsEmpty) errors.Enqueue("the reader returned no table");
    Console.WriteLine(errors.IsEmpty ? $"{Readers} readers saw the whole table while the reader ran{(hook != null ? " (held at the hook)" : "")}" : string.Join("; ", errors.Take(3)));
    return errors.IsEmpty ? 0 : 1;
}

int Targets(string[] a)
{
    string zip = null, measured = null, g = DefaultGame();
    var assemblies = new List<string>();
    for (int i = 1; i < a.Length; i++)
    {
        if (a[i] == "--zip") zip = a[++i];
        else if (a[i] == "--dll") measured = a[++i];
        else if (a[i] == "--game") g = a[++i];
        else assemblies.Add(a[i]);
    }
    if (zip == null || measured == null) { Console.WriteLine("usage: --targets --zip <zip> --dll <EarthMap.dll> [--game <folder>] <assembly>..."); return 2; }
    int fails = 0;
    string tmp = Path.Combine(Path.GetTempPath(), "data-tables-targets-" + Guid.NewGuid().ToString("N"));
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
        string s1 = FileSha(fromZip), s2 = FileSha(measured);
        Console.WriteLine((s1 == s2 ? "  ok   " : "  FAIL ") + $"the zip's EarthMap.dll is the measured build ({s1}; measured {s2})");
        if (s1 != s2) fails++;
        foreach (string asm in new[] { fromZip }.Concat(assemblies))
        {
            bool earth = Path.GetFileName(asm).Equals("EarthMap.dll", StringComparison.OrdinalIgnoreCase);
            var want = Tables.All.Where(t => earth || t.Core).ToList();
            var (c, o) = Child("--dump", asm, g, earth ? "all" : "core");
            var lines = o.Split('\n').Select(l => l.Trim()).ToList();
            bool ok = c == 0 && want.All(t => lines.Contains(Pinned.Line(t.Name)));
            Console.WriteLine((ok ? "  ok   " : "  FAIL ") + $"{asm}: {(ok ? string.Join(", ", want.Select(t => t.Name)) + " equal the pinned dumps" : $"exit {c}: " + string.Join(" | ", lines.Where(l => l.Length > 0).Take(3)))}");
            if (!ok) fails++;
            var (bc, bo) = Child("--behaviour-child", asm, g);
            Console.WriteLine((bc == 0 ? "  ok   " : "  FAIL ") + $"{asm}: behaviour: {Joined(bo)}");
            if (bc != 0) fails++;
        }
    }
    finally { try { Directory.Delete(tmp, true); } catch { } }
    Console.WriteLine(fails == 0 ? "targets: all equal" : fails + " target check(s) failed");
    return fails == 0 ? 0 : 1;
}

// ---- helpers ----

static (int Code, string Output) Child(params string[] a)
{
    string host = Environment.ProcessPath;
    var psi = new ProcessStartInfo(host) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
    if (Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) psi.ArgumentList.Add(typeof(Tables).Assembly.Location);
    foreach (var x in a) psi.ArgumentList.Add(x);
    using var p = Process.Start(psi);
    var err = p.StandardError.ReadToEndAsync();
    string output = p.StandardOutput.ReadToEnd() + err.Result;
    p.WaitForExit();
    return (p.ExitCode, output);
}

static string Last(string output) => output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? "(no output)";

static string Joined(string output) => string.Join(" | ", output.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));

static string Codes(string[] codes) => codes == null ? "null" : "{" + string.Join(",", codes.Select(c => "\"" + c + "\"")) + "}";

static string FileSha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
