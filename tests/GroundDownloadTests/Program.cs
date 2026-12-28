// The 30" ground sets' downloader (Core.GroundDownloader): local folders as the source; the transport under it and every
// other Earth download (Core.DataTransport) over HTTP on a local server that misbehaves on request; then
// (GROUND_DOWNLOAD_ONLINE=1) the real release egts-v1 on GitHub, including a resumed download.
//   dotnet run -c Release --project tests/GroundDownloadTests
using System.Security.Cryptography;
using EarthMap.Core;

int failures = 0;
void Check(bool ok, string what) { Console.WriteLine((ok ? "ok   " : "FAIL ") + what); if (!ok) failures++; }

string root = Path.Combine(Path.GetTempPath(), "earth-ground-download-test-" + Guid.NewGuid().ToString("N")[..8]);
string source = Path.Combine(root, "source"), data = Path.Combine(root, "data");
Directory.CreateDirectory(source);
var rng = new Random(7);
PinnedFile Make(string name, int bytes)
{
    var b = new byte[bytes];
    rng.NextBytes(b);
    File.WriteAllBytes(Path.Combine(source, name), b);
    return new PinnedFile(name, bytes, Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant());
}
var sets = new[] { Make("a-30s.egts", 3_000_000), Make("b-30s.egts", 1_234_567), Make("c-30s.egts", 10) };
var log = new List<string>();
bool Ensure(string src, IEnumerable<PinnedFile> s = null) => GroundDownloader.Ensure(data, src, m => log.Add(m), default, s ?? sets);
bool NoParts() => !Directory.Exists(Path.Combine(data, "ground")) || Directory.GetFiles(Path.Combine(data, "ground"), "*.part").Length == 0;

// shipped table
Check(GroundDownloader.Sets.Length == 3 && GroundDownloader.TotalBytes() == 172_251_299, "release egts-v1: three sets, 172,251,299 bytes");
Check(GroundDownloader.Sets.All(s => s.Sha256.Length == 64), "every shipped set has a SHA-256");

// nothing here, no source
Check(GroundDownloader.Missing(data, false, sets).Count == 3, "all three missing in an empty folder");
Check(!Ensure(""), "no source: not fetched");

// a local folder as the source
Check(Ensure(source), "fetched from a local folder");
Check(GroundDownloader.Missing(data, true, sets).Count == 0, "all three present and checked");
Check(NoParts(), "no .part files left");
Check(File.ReadAllBytes(GroundDownloader.PathOf(data, sets[1])).SequenceEqual(File.ReadAllBytes(Path.Combine(source, sets[1].Name))), "copied bytes are the source's");
log.Clear();
Check(Ensure(source) && log.Count == 0, "already here: nothing fetched");

// a file of the right size but other bytes: found by the hash, replaced
var bad = File.ReadAllBytes(GroundDownloader.PathOf(data, sets[0]));
bad[12345] ^= 0xFF;
File.WriteAllBytes(GroundDownloader.PathOf(data, sets[0]), bad);
Check(GroundDownloader.Missing(data, false, sets).Count == 0, "size check alone passes a changed file");
Check(GroundDownloader.Missing(data, true, sets).Select(s => s.Name).SequenceEqual(new[] { sets[0].Name }), "the hash finds the changed file");
Check(Ensure(source) && GroundDownloader.Missing(data, true, sets).Count == 0, "the changed file is fetched again");

// resume: half a .part is completed, not restarted
File.Delete(GroundDownloader.PathOf(data, sets[0]));
var whole = File.ReadAllBytes(Path.Combine(source, sets[0].Name));
File.WriteAllBytes(GroundDownloader.PathOf(data, sets[0]) + ".part", whole[..1_500_000]);
Check(Ensure(source) && GroundDownloader.Missing(data, true, sets).Count == 0 && NoParts(), "a broken download resumes and checks out");

// a source whose bytes don't match the release: discarded, nothing put in place
var wrong = new PinnedFile("c-30s.egts", 10, new string('0', 64));
File.Delete(GroundDownloader.PathOf(data, sets[2]));
log.Clear();
Check(!Ensure(source, new[] { wrong }), "wrong bytes: not accepted");
Check(!File.Exists(GroundDownloader.PathOf(data, wrong)) && NoParts(), "wrong bytes: no file and no .part left");
Check(log.Any(l => l.Contains("SHA-256")), "wrong bytes: logged");

// a source that lacks a file
File.Delete(Path.Combine(source, sets[2].Name));
Check(!Ensure(source), "missing in the source: not fetched");
Check(!File.Exists(GroundDownloader.PathOf(data, sets[2])), "missing in the source: nothing put in place");

// ------------------------------------------------------------------ review A4/A9: servers sharing ModData/earth take turns
// (a single-player game and a dedicated server on one machine share VintagestoryData); the turn's lock file stays, and a
// wait that runs out says what happened
{
    string shared = Path.Combine(root, "shared"), sharedGround = Path.Combine(shared, GroundDownloader.Subfolder);
    var two = sets.Take(2).ToArray();
    var held = await DataTransport.TakeTurnAsync(sharedGround, null);
    var waitLog = new List<string>();
    var second = Task.Run(() => GroundDownloader.Ensure(shared, source, m => { lock (waitLog) waitLog.Add(m); }, default, two));
    await Task.Delay(2500);
    bool waited = !second.IsCompleted && !Directory.EnumerateFiles(sharedGround, "*.part").Any();
    // the first server puts the sets in place and gives the turn back
    foreach (var s in two) File.Copy(Path.Combine(source, s.Name), GroundDownloader.PathOf(shared, s));
    held.Dispose();
    bool got = second.Wait(TimeSpan.FromSeconds(30)) && second.Result;
    Check(waited && got && waitLog.Any(l => l.Contains("another server is fetching")) && !waitLog.Any(l => l.StartsWith("fetching")),
        "A4: a second server waits for the first's turn, then finds the sets in place and fetches nothing (" + string.Join(" | ", waitLog) + ")");
    Check(File.Exists(Path.Combine(sharedGround, DataTransport.TurnFile)), "A9: the turn's lock file stays in the folder (no delete on close)");
    using (await DataTransport.TakeTurnAsync(sharedGround, null))
    {
        string why = null;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try { using var _ = await DataTransport.TakeTurnAsync(sharedGround, null, default, TimeSpan.FromSeconds(1.5)); }
        catch (IOException e) { why = e.Message; }
        Check(why != null && why.Contains("another Earth server has been fetching into") && why.Contains("still holds") && sw.Elapsed.TotalSeconds < 10,
            "A9: a wait that runs out says another server holds the turn, not the raw sharing error (" + why + ")");
    }
    // a lock file an older Earth deleted on close, still being deleted while something (a virus scanner) holds it open:
    // Windows refuses to open it ("access denied") until then; the turn waits instead of failing
    string pendingFolder = Path.Combine(root, "pending"), pending = Path.Combine(pendingFolder, DataTransport.TurnFile);
    Directory.CreateDirectory(pendingFolder);
    var old = new FileStream(pending, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.DeleteOnClose);
    var scanner = new FileStream(pending, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    old.Dispose();
    string raw = "opens";
    try { new FileStream(pending, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1).Dispose(); }
    catch (Exception e) { raw = e.GetType().Name; }
    _ = Task.Delay(1500).ContinueWith(_ => scanner.Dispose());
    bool turned;
    try { using var t = await DataTransport.TakeTurnAsync(pendingFolder, null, default, TimeSpan.FromSeconds(15)); turned = true; }
    catch (Exception) { turned = false; }
    Check(turned, $"A9: a lock file pending deletion is waited for (a plain open there: {raw})");
}

// review A9: why the store's files could not be had, and a full disk named as such
{
    string store = Path.Combine(root, "store");
    var lakes = new PinnedFile("lakes-test.bin", 10, new string('0', 64));
    Check(!EarthDataStore.Ensure(store, null, "", null, out string none, default, new[] { lakes }) && none.Contains("no data source is set"), "A9: no source: says so (" + none + ")");
    Check(!EarthDataStore.Ensure(store, null, source, null, out string lacking, default, new[] { lakes }) && lacking.StartsWith("lakes-test.bin: "), "A9: a source without the file: names it (" + lacking + ")");
    Check(DataTransport.DiskShortfall(store, long.MaxValue / 4) is string full && full.Contains("MB free") && DataTransport.DiskShortfall(store, 1) == null,
        "A9: a fetch that can't fit names the disk");
}

// ER-16 (code review 14 November 2026): the first start's three downloads stop at once on the server's stop token, and
// leave nothing as if fetched
{
    using var cancelled = new CancellationTokenSource();
    cancelled.Cancel();
    string fresh = Path.Combine(root, "cancelled");
    bool Stopped(Func<object> run)
    {
        var t0 = DateTime.UtcNow;
        try { run(); }
        catch (OperationCanceledException) { return (DateTime.UtcNow - t0).TotalSeconds < 5; }
        return false;
    }
    Check(Stopped(() => GroundDownloader.Get(fresh, source, null, cancelled.Token, sets)) && GroundDownloader.Missing(fresh, false, sets).Count == sets.Length,
        "ER-16: the ground sets stop on a cancelled token, nothing fetched");
    var storeFile = sets[2];
    Check(Stopped(() => EarthDataStore.Ensure(fresh, null, source, null, out _, cancelled.Token, new[] { storeFile })) && EarthDataStore.Missing(fresh, new[] { storeFile }).Count == 1,
        "ER-16: the data store stops on a cancelled token, nothing fetched");
    // (the GLO-90 release files' DemDownloader.FetchFile: ElevationTests)
}

// ------------------------------------------------------------------ the transport over HTTP (DataTransport), on a local
// server that misbehaves on request: every Earth download goes through it (GLO-90 squares and parts, the release files,
// these sets)
string web = Path.Combine(root, "web"), into = Path.Combine(root, "into");
Directory.CreateDirectory(web);
var big = new byte[2_500_000];
rng.NextBytes(big);
File.WriteAllBytes(Path.Combine(web, "big.bin"), big);
string bigSha = Convert.ToHexString(SHA256.HashData(big)).ToLowerInvariant();
string Target(string n) => Path.Combine(into, n);
using (var server = new TestServer(web))
using (var transport = new DataTransport(TimeSpan.FromSeconds(30)) { ReadTimeout = TimeSpan.FromSeconds(1) })
{
    var tlog = new List<string>();
    async Task<(bool Ok, string Error, bool NotThere)> Fetch(string name, int tries = 4) => await transport.FileAsync(server.Url, name, Target(name), big.Length, bigSha, tries, tlog.Add);
    bool Whole(string name) => File.Exists(Target(name)) && File.ReadAllBytes(Target(name)).AsSpan().SequenceEqual(big) && !File.Exists(Target(name) + ".part");

    Check((await Fetch("big.bin")).Ok && Whole("big.bin"), "HTTP: a whole file, checked and in place");

    // a broken download's .part resumes with a range request from where it broke
    File.Delete(Target("big.bin"));
    File.WriteAllBytes(Target("big.bin") + ".part", big[..1_000_000]);
    server.Requests.Clear();
    Check((await Fetch("big.bin")).Ok && Whole("big.bin") && server.Requests.Count == 1 && server.Requests[0].From == 1_000_000,
        "HTTP: a .part resumes from its end (" + string.Join(", ", server.Requests.Select(r => r.From)) + ")");

    // a connection cut short: the next try resumes where it broke
    File.Delete(Target("big.bin"));
    server.Requests.Clear();
    server.CutAfter = 700_000;
    server.Plan = (_, n) => n == 0 ? TestServer.Mode.Cut : TestServer.Mode.Normal;
    tlog.Clear();
    var cut = await Fetch("big.bin");
    Check(cut.Ok && Whole("big.bin") && server.Requests.Count == 2 && server.Requests[1].From > 0 && tlog.Any(l => l.Contains("(try 1 of 4)")),
        "HTTP: a cut connection resumes on the next try (from " + string.Join(", ", server.Requests.Select(r => r.From)) + ")");

    // a server that ignores the range sends the whole file: the .part starts again and checks out
    File.Delete(Target("big.bin"));
    File.WriteAllBytes(Target("big.bin") + ".part", big[..500_000]);
    server.Plan = (_, _) => TestServer.Mode.IgnoreRange;
    Check((await Fetch("big.bin")).Ok && Whole("big.bin"), "HTTP: a range ignored starts the file again");

    // a .part with other bytes than the release's: discarded on the SHA-256, fetched again whole
    File.Delete(Target("big.bin"));
    var wrongPart = (byte[])big[..1_200_000].Clone();
    wrongPart[10] ^= 0xFF;
    File.WriteAllBytes(Target("big.bin") + ".part", wrongPart);
    server.Plan = (_, _) => TestServer.Mode.Normal;
    tlog.Clear();
    Check((await Fetch("big.bin")).Ok && Whole("big.bin") && tlog.Any(l => l.Contains("SHA-256")), "HTTP: a .part with other bytes is discarded and fetched again");

    // Codex correctness #5: a body that stalls after its headers gives up after the read timeout instead of holding the
    // thread (a generation thread waits for GLO-90 squares) for ever
    server.Plan = (_, _) => TestServer.Mode.Stall;
    var sw = System.Diagnostics.Stopwatch.StartNew();
    bool timedOut = false;
    try { await transport.RangeAsync(server.Url, "big.bin", 1000, 5000); }
    catch (IOException e) when (e.Message.StartsWith("no data for")) { timedOut = true; }
    Check(timedOut && sw.Elapsed.TotalSeconds < 10, $"HTTP: a range body that stalls times out ({sw.Elapsed.TotalSeconds:F1} s)");
    File.Delete(Target("big.bin"));
    sw.Restart();
    var stalled = await Fetch("big.bin", 2);
    Check(!stalled.Ok && !File.Exists(Target("big.bin")) && sw.Elapsed.TotalSeconds < 15, $"HTTP: a whole file that stalls gives up after its tries ({sw.Elapsed.TotalSeconds:F1} s: {stalled.Error})");

    Check(!stalled.NotThere, "A3: a download that stalls is a failure that may pass, not the source's answer");

    // review A3: the source's answer that it doesn't have a file (HTTP 404, a folder without it) is told from a failure,
    // and not tried again
    server.Plan = (_, _) => TestServer.Mode.Normal;
    server.Requests.Clear();
    var gone = await Fetch("nothing.bin");
    Check(!gone.Ok && gone.NotThere && server.Requests.Count == 1 && gone.Error.Contains("404"), $"A3: a 404 is the source's answer, asked once ({server.Requests.Count} requests: {gone.Error})");
    var gone2 = await transport.FileAsync(web, "nothing.bin", Target("nothing.bin"), 10, new string('0', 64), 4);
    Check(!gone2.Ok && gone2.NotThere, "A3: a local source folder without the file answers the same");
    server.Plan = (_, _) => TestServer.Mode.Cut;
    var cutAll = await Fetch("big.bin", 2);
    Check(!cutAll.Ok && !cutAll.NotThere, "A3: a connection that keeps breaking is a failure that may pass");
    File.Delete(Target("big.bin") + ".part");
    server.Plan = (_, _) => TestServer.Mode.Normal;
    // the ground sets: none set or not in the source decide for good (Lacking); a failure doesn't (Failed)
    string a3 = Path.Combine(root, "a3");
    Check(GroundDownloader.Get(a3, "", null, default, sets.Take(1)) == GroundDownloader.Result.Lacking, "A3: no ground source set: Lacking");
    Check(GroundDownloader.Get(a3, server.Url, null, default, sets.Take(1)) == GroundDownloader.Result.Lacking, "A3: a source without the set (404): Lacking");
    File.Copy(Path.Combine(source, sets[0].Name), Path.Combine(web, sets[0].Name), true);
    var corrupt = new PinnedFile(sets[0].Name, sets[0].Bytes, new string('0', 64));
    Check(GroundDownloader.Get(a3, server.Url, null, default, new[] { corrupt }) == GroundDownloader.Result.Failed && !File.Exists(GroundDownloader.PathOf(a3, corrupt)),
        "A3: a download that never checks out: Failed, nothing in place");

    // ranges and whole reads
    server.Plan = (_, _) => TestServer.Mode.Normal;
    var range = await transport.RangeAsync(server.Url, "big.bin", 123_456, 7_890);
    Check(range.AsSpan().SequenceEqual(big.AsSpan(123_456, 7_890)), "HTTP: a range read is the file's bytes there");
    server.Plan = (_, _) => TestServer.Mode.IgnoreRange;
    bool refused = false;
    try { await transport.RangeAsync(server.Url, "big.bin", 0, 100); }
    catch (HttpRequestException) { refused = true; }
    Check(refused, "HTTP: a range answered with the whole file is not read");
    server.Plan = (_, _) => TestServer.Mode.Normal;
    var got = await transport.GetAsync(server.Url + "big.bin", big.Length);
    var none = await transport.GetAsync(server.Url + "nothing.bin", 1 << 20);
    Check(got.Found && got.Data.AsSpan().SequenceEqual(big) && !none.Found, "HTTP: a whole read, and a missing file (404) is not found");
    // EA-0106 (FP-17): a body larger than the caller's limit is not read: by its length, or, sent without one (a body
    // without end), once past the limit; a local file too
    async Task<string> Refusal(Func<Task> read)
    {
        try { await read(); return null; }
        catch (InvalidDataException e) { return e.Message; }
    }
    string byLength = await Refusal(() => transport.GetAsync(server.Url + "big.bin", big.Length - 1));
    server.Plan = (_, _) => TestServer.Mode.Endless;
    var endless = System.Diagnostics.Stopwatch.StartNew();
    string bySize = await Refusal(() => transport.GetAsync(server.Url + "big.bin", 3 * big.Length));
    endless.Stop();
    server.Plan = (_, _) => TestServer.Mode.Normal;
    string byFile = await Refusal(() => transport.GetAsync(Path.Combine(web, "big.bin"), big.Length - 1));
    Check(byLength != null && bySize != null && bySize.Contains("more than") && byFile != null && endless.ElapsedMilliseconds < 20_000,
        $"HTTP: larger than the limit is not read: by its length ('{byLength}'), a body without end after the limit ('{bySize}', " +
        $"{endless.ElapsedMilliseconds} ms), a local file ('{byFile}')");
    var local = await transport.GetAsync(Path.Combine(web, "nothing.bin"), 1 << 20);
    // (Fable's re-review, 14 November) a local source folder that isn't there is no answer that it lacks the file
    string noFolder = null;
    try { await transport.GetAsync(Path.Combine(web, "no-such-folder", "nothing.bin"), 1 << 20); } catch (DirectoryNotFoundException e) { noFolder = e.Message; }
    Check(noFolder != null && noFolder.Contains("isn't there"), "a source folder that isn't there fails as a failure that may pass, not \"not there\" (" + noFolder + ")");
    Check(!local.Found && (await transport.RangeAsync(web, "big.bin", 5, 10)).AsSpan().SequenceEqual(big.AsSpan(5, 10)), "a local folder works as a source too");
    // (Fable's overview low 5) the same for a whole file, a range, the ground sets and the data store: a failure naming the
    // folder, at once, never Lacking (which a new world records for good)
    string away = Path.Combine(web, "unmounted"), awayFull = Path.GetFullPath(away);
    var noFile = await transport.FileAsync(away, "nothing.bin", Target("nothing.bin"), 10, new string('0', 64), 1);
    string noRange = null;
    try { await transport.RangeAsync(away, "big.bin", 5, 10); } catch (DirectoryNotFoundException e) { noRange = e.Message; }
    var lowLog = new List<string>();
    var lowWatch = System.Diagnostics.Stopwatch.StartNew();
    var lowGround = await GroundDownloader.GetAsync(Path.Combine(root, "low5"), away, s => lowLog.Add(s), default, sets.Take(1));
    lowWatch.Stop();
    bool lowStore = EarthDataStore.Ensure(Path.Combine(root, "low5-store"), null, away, null, out string lowWhy, default,
        new[] { new PinnedFile("lakes-test.bin", 10, new string('0', 64)) });
    Check(!noFile.Ok && !noFile.NotThere && noFile.Error.Contains(awayFull) && noRange != null && noRange.Contains(awayFull),
        $"low 5: a whole file or a range from a folder that isn't there: a failure that may pass, naming it ({noFile.Error})");
    Check(lowGround == GroundDownloader.Result.Failed && lowLog.Any(l => l.Contains("GroundRepo") && l.Contains(awayFull)) && lowWatch.ElapsedMilliseconds < 2000,
        $"low 5: the ground sets from a folder that isn't there: Failed (not Lacking), at once ({lowWatch.ElapsedMilliseconds} ms), naming GroundRepo and the folder ({string.Join(" | ", lowLog)})");
    Check(!lowStore && lowWhy.Contains("DataRepo") && lowWhy.Contains(awayFull), $"low 5: the data store from a folder that isn't there names DataRepo and the folder ({lowWhy})");

    // EA-0116 D-L4: a source setting that can't be used is named, not thrown raw
    Check(DataTransport.SourceProblem("http://exa mple.invalid/") != null && DataTransport.SourceProblem("http://") != null
        && DataTransport.SourceProblem("https://github.com/Temporal-Poets-Society/earth-ground/releases/download/egts-v1/") == null
        && DataTransport.SourceProblem(Path.Combine(web, "no-such-folder")) == null && DataTransport.SourceProblem("") == null && DataTransport.SourceProblem(null) == null
        && DataTransport.SourceProblem("C:\\bad|folder") != null,
        "EA-0116 D-L4: SourceProblem: a malformed address or path is a problem; a good address, any folder path and none set are not");
    var badLog = new List<string>();
    GroundDownloader.Result badGround;
    try { badGround = await GroundDownloader.GetAsync(Path.Combine(web, "bad-source"), "http://", s => badLog.Add(s)); }
    catch (Exception e) { badGround = GroundDownloader.Result.Here; badLog.Add("THREW " + e.GetType().Name); }
    string whyData = null;
    bool dataOk;
    try { dataOk = EarthDataStore.Ensure(Path.Combine(web, "bad-source"), null, "http://exa mple.invalid/", s => { }, out whyData); }
    catch (Exception e) { dataOk = true; whyData = "THREW " + e.GetType().Name; }
    Check(badGround == GroundDownloader.Result.Failed && badLog.Any(l => l.Contains("GroundRepo")) && !dataOk && whyData != null && whyData.Contains("DataRepo"),
        $"EA-0116 D-L4: GroundRepo \"http://\" and DataRepo \"http://exa mple.invalid/\" end the fetch naming the setting ('{badLog.LastOrDefault()}', '{whyData}')");

    // retries: false is an answer (no retry), a transient failure is retried, the caller's cancellation ends it
    int calls = 0;
    Check(!await DataTransport.RetryAsync(3, _ => { calls++; return Task.FromResult(false); }, _ => TimeSpan.Zero, null) && calls == 1, "retry: false ends it at once");
    calls = 0;
    Check(await DataTransport.RetryAsync(3, _ => ++calls < 3 ? throw new IOException("x") : Task.FromResult(true), _ => TimeSpan.Zero, null) && calls == 3, "retry: transient failures are tried again");
    using var cancel = new CancellationTokenSource();
    cancel.Cancel();
    bool cancelled = false;
    try { await DataTransport.RetryAsync(3, _ => throw new OperationCanceledException(cancel.Token), _ => TimeSpan.Zero, null, cancel.Token); }
    catch (OperationCanceledException) { cancelled = true; }
    Check(cancelled, "retry: the caller's cancellation is not swallowed");

    // the ground sets over HTTP, as a new world fetches them
    string viaHttp = Path.Combine(root, "data-http");
    foreach (var s in sets.Take(2)) File.Copy(GroundDownloader.PathOf(data, s), Path.Combine(web, s.Name), true);
    Check(GroundDownloader.Ensure(viaHttp, server.Url, _ => { }, default, sets.Take(2)) && GroundDownloader.Missing(viaHttp, true, sets.Take(2)).Count == 0,
        "the ground sets from a URL");

    // EA-0249: a first start on a slow connection. The single-player loading screen stops updating for good once its lines
    // pass 10,000 characters; Earth put every file there, and a line every 15 s per file, so on a slow connection the screen
    // stood still while the download went on, as if hung. The screen gets a set's own lines now (its start, its progress at
    // most every SetGap and SetStep percent, at least every SetQuiet, and its end); each file's lines go to the log only.
    {
        string slowWeb = Path.Combine(web, "ea0249");
        Directory.CreateDirectory(slowWeb);
        var (gap, quiet) = (DataTransport.SetGap, DataTransport.SetQuiet);
        DataTransport.SetGap = TimeSpan.FromMilliseconds(200);
        DataTransport.SetQuiet = TimeSpan.FromMilliseconds(800);
        server.Plan = (_, _) => TestServer.Mode.Throttle;   // 16 kB every 50 ms: about 330 kB/s
        async Task<(DataTransport.SetResult Result, List<string> Log, List<(double At, string Line, bool Progress)> Screen)> Slow(string into, IReadOnlyList<DataTransport.FileSpec> specs)
        {
            var fileLog = new List<string>();
            var screen = new List<(double At, string Line, bool Progress)>();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var (result, _) = await DataTransport.EnsureFilesAsync(into, specs, server.Url + "ea0249/", "DataRepo", "data source", "data file(s)",
                m => { lock (fileLog) fileLog.Add(m); }, transport: transport, screen: (m, p) => { lock (screen) screen.Add((clock.Elapsed.TotalSeconds, m, p)); });
            screen.Add((clock.Elapsed.TotalSeconds, null, false));   // the set's end
            return (result, fileLog, screen);
        }
        DataTransport.FileSpec Spec(string name, byte[] b, string into)
        {
            File.WriteAllBytes(Path.Combine(slowWeb, name), b);
            return new(name, Path.Combine(into, name), b.Length, Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant());
        }
        static double LongestQuiet(List<(double At, string Line, bool Progress)> s) => s.Zip(s.Skip(1), (a, b) => b.At - a.At).DefaultIfEmpty(0).Max();
        // what the screen adds to each line (LoadingScreenLines.Stamp) and the caller's "Earth data: "
        static int ScreenCost(IEnumerable<(double At, string Line, bool Progress)> s) => s.Where(l => l.Line != null).Sum(l => LoadingScreenLines.Cost("Earth data: " + l.Line));

        // one large file, slow but moving: it is fetched (the read timeout is per read), and the screen hears of it at least
        // every SetQuiet (before: nothing from "fetching" until the file was in, or every 15 s)
        string one = Path.Combine(root, "ea0249-one");
        var oneRun = await Slow(one, new[] { Spec("slow.bin", big, one) });
        Check(oneRun.Result == DataTransport.SetResult.Here && File.ReadAllBytes(Path.Combine(one, "slow.bin")).AsSpan().SequenceEqual(big)
            && LongestQuiet(oneRun.Screen) <= 0.8 + 0.7 && !oneRun.Screen.Any(l => l.Line?.Contains("files done") == true)
            && oneRun.Screen[0].Line == "fetching slow.bin, 2.5 MB." && oneRun.Log.Any(l => l.Contains(server.Url)),
            $"EA-0249: a slow file is fetched; the loading screen hears of it (no source or folder, no file count) at least every {DataTransport.SetQuiet.TotalSeconds:0.#} s " +
            $"(longest quiet {LongestQuiet(oneRun.Screen):F1} s of {oneRun.Screen[^1].At:F1} s: {string.Join(" | ", oneRun.Screen.Select(l => l.Line))})");

        // the data store's 41 files at 1/200 of their size: a handful of lines on the screen, not one per file; the log keeps them
        string storeInto = Path.Combine(root, "ea0249-store");
        var storeSpecs = EarthDataStore.Files.Select(f => { var b = new byte[Math.Max(1, (int)(f.Bytes / 200))]; rng.NextBytes(b); return Spec(f.Name, b, storeInto); }).ToList();
        var storeRun = await Slow(storeInto, storeSpecs);
        int shown = storeRun.Screen.Count(l => l.Line != null), cost = ScreenCost(storeRun.Screen);
        int most = 2 + 100 / DataTransport.SetStep + (int)Math.Ceiling(storeRun.Screen[^1].At / DataTransport.SetQuiet.TotalSeconds);
        Check(storeRun.Result == DataTransport.SetResult.Here && storeRun.Log.Count(l => l.EndsWith("checked.")) == storeSpecs.Count,
            "EA-0249: the data store's files over a slow connection, each checked in the log");
        Check(shown <= most && cost <= 2_500 && !storeRun.Screen.Any(l => l.Line?.EndsWith("checked.") == true),
            $"EA-0249: the data store's set takes {shown} loading-screen lines (at most {most}), {cost:N0} of the screen's 10,000 characters " +
            $"(at most 2,500), none per file");
        Check(storeRun.Screen.Any(l => l.Progress && l.Line.Contains("% (") && l.Line.Contains("files done"))
            && storeRun.Screen.Any(l => !l.Progress && l.Line?.Contains("fetched and checked") == true)
            && storeRun.Screen[0].Line == $"fetching {storeSpecs.Count} data file(s), {(storeSpecs.Sum(s => s.Bytes) / 1e6).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} MB.",
            "EA-0249: the screen says the set's progress and its end (" + string.Join(" | ", storeRun.Screen.Where(l => l.Line != null).Skip(1).Take(3).Select(l => l.Line)) + " ...)");

        DataTransport.SetGap = gap;
        DataTransport.SetQuiet = quiet;
        server.Plan = (_, _) => TestServer.Mode.Normal;
    }
}

// EA-0249: Earth's lines on the loading screen stay within their share of the screen's 10,000 characters, and the first
// that doesn't fit says where the rest is
{
    var shownLines = new List<string>();
    var screen = new LoadingScreenLines(l => { shownLines.Add(l); if (l.Contains("closing")) throw new NullReferenceException("the screen closed"); });
    string line = "Earth data: " + new string('x', 100);
    int said = 0;
    for (int i = 0; i < 500; i++) if (screen.Say(line, progress: true)) said++;
    int full = shownLines.Count;
    Check(said > 0 && full == said + 1 && shownLines[^1] == LoadingScreenLines.FullLine && screen.Full && !screen.Say("Earth data: more", progress: true)
        && shownLines.Sum(LoadingScreenLines.Cost) == screen.Used && screen.Used <= LoadingScreenLines.Budget - LoadingScreenLines.Reserve + LoadingScreenLines.Cost(LoadingScreenLines.FullLine),
        $"EA-0249: {said} progress lines of {line.Length} characters fit, then one saying the screen is full, then none ({screen.Used:N0} of {LoadingScreenLines.Budget - LoadingScreenLines.Reserve:N0})");
    // P2-2: lines that must be seen (a retry, a failure, an end) still reach the screen from the reserve
    bool failure = screen.Say("Earth data: rivers.bin could not be fetched: no data for 60 s; the remaining 3 file(s) are not tried.");
    bool end = screen.Say("Earth data: 40 data file(s) fetched and checked (290 MB in 10 min).");
    Check(failure && end && shownLines.Count == full + 2 && screen.Used <= LoadingScreenLines.Budget,
        $"EA-0249: a failure and an end line still show after the progress lines stopped ({screen.Used:N0} of {LoadingScreenLines.Budget:N0})");
    // P3-3: a screen closing as a line arrives never throws into the download
    bool threw = false;
    try { screen.Say("Earth data: closing"); } catch (Exception) { threw = true; }
    Check(!threw, "EA-0249: a screen that throws as it closes doesn't reach the download thread");
}

// EA-0249 (review P2-3): a whole first world on a slow link (0.5 MB/s) fits in Earth's share without the "no more room"
// line: every set a new world can fetch at its start, with the real file names and sizes, each set's start and end line
// and the progress lines SetProgress makes at this speed (the caller's prefix and the screen's stamp counted)
{
    var shownLines = new List<string>();
    var screen = new LoadingScreenLines(shownLines.Add);
    var perSet = new List<string>();
    void Set(string prefix, string what, params PinnedFile[] files)
    {
        int before = screen.Used;
        var p = new DataTransport.SetProgress(files.Sum(f => f.Bytes), files.Select(f => f.Name).ToArray(), what, DataTransport.SetGap, DataTransport.SetQuiet, DataTransport.SetStep);
        screen.Say(prefix + p.StartLine());
        var now = TimeSpan.Zero;
        for (int i = 0; i < files.Length; i++)
            for (long left = files[i].Bytes; left > 0; left -= 1_000_000)
            {
                int n = (int)Math.Min(1_000_000, left);
                now += TimeSpan.FromSeconds(n / 500_000.0);
                if (p.Received(n, i, now) is string l) screen.Say(prefix + l, progress: true);
            }
        screen.Say(prefix + p.EndLine(now));
        perSet.Add($"{prefix.Trim()} {screen.Used - before:N0}");
    }
    PinnedFile Pin(string name, long bytes) => new(name, bytes, new string('0', 64));
    Set("Earth data: ", "data file(s)", EarthDataStore.Files);
    Set("Earth seasons: ", "monthly temperature file", SeasonData.Pinned);
    Set("Earth soil map: ", "30″ ground set(s)", GroundDownloader.Sets[0]);
    Set("Earth ground sets: ", "30″ ground set(s)", GroundDownloader.Sets.Skip(1).ToArray());
    Set("Earth rock map: ", "30″ ground set(s)", GroundDownloader.RockSets);
    int lakes = LakeOutlineData.FileVersion, rivers = RiverOutlineData.FileVersion;
    Set("Earth elevation: ", "release file(s)", Pin(LakeOutlineData.FileNameFor(lakes), LakeOutlineData.FileBytesFor(lakes)));
    Set("Earth elevation: ", "release file(s)", Pin(RiverOutlineData.FileName(rivers), RiverOutlineData.FileBytes(rivers)));
    Set("Earth elevation: ", "release file(s)", Pin(StreamData.FileName, StreamData.FileBytes));
    Set("Earth elevation: ", "release file(s)", Pin(DamRemovalData.FileNameFor(DamRemovalData.Rules4), DamRemovalData.FileBytesFor(DamRemovalData.Rules4)));
    Set("Earth elevation: ", "release file(s)", Pin(RiverFlowData.FileNameFor(RiverFlowData.FileVersion), RiverFlowData.FileBytesFor(RiverFlowData.FileVersion)));
    Check(!screen.Full && !shownLines.Contains(LoadingScreenLines.FullLine) && screen.Used <= LoadingScreenLines.Budget - LoadingScreenLines.Reserve,
        $"EA-0249: a first world at 0.5 MB/s takes {shownLines.Count} lines, {screen.Used:N0} of Earth's {LoadingScreenLines.Budget - LoadingScreenLines.Reserve:N0} " +
        $"for progress, no \"no more room\" line ({string.Join(", ", perSet)})");
    foreach (var l in shownLines) Console.WriteLine("     | " + l);
}

bool partSkipped = false;
if (Environment.GetEnvironmentVariable("GROUND_DOWNLOAD_ONLINE") == "1")
{
    // the real release: soil groups resumed over HTTP from a 1 MB .part (GROUND_LOCAL_30S: a folder with the baked files,
    // to cut the .part from), then the other two in full
    string online = Path.Combine(root, "online");
    string local = Environment.GetEnvironmentVariable("GROUND_LOCAL_30S");
    var soil = GroundDownloader.Sets[0];
    if (local != null && File.Exists(Path.Combine(local, soil.Name)))
    {
        Directory.CreateDirectory(Path.Combine(online, "ground"));
        using var fs = File.OpenRead(Path.Combine(local, soil.Name));
        var head = new byte[1_000_000];
        fs.ReadExactly(head);
        File.WriteAllBytes(GroundDownloader.PathOf(online, soil) + ".part", head);
    }
    var t = DateTime.UtcNow;
    var lines = new List<string>();
    bool ok = GroundDownloader.Ensure(online, GroundDownloader.Release, m => { lines.Add(m); Console.WriteLine("  " + m); });
    Check(ok, $"release egts-v1 fetched from GitHub in {(DateTime.UtcNow - t).TotalSeconds:F0} s");
    Check(GroundDownloader.Missing(online, true).Count == 0, "release egts-v1: every set checked");
    if (local != null) Check(!lines.Any(l => l.Contains("try ")), "release egts-v1: the soil groups resumed from 1 MB without errors");
    else { Console.WriteLine("SKIPPED 1: online resume check needs a local 30-second ground set (GROUND_LOCAL_30S)"); partSkipped = true; }
}
else
{
    int count = Environment.GetEnvironmentVariable("GROUND_LOCAL_30S") != null ? 3 : 2;
    Console.WriteLine($"SKIPPED {count}: online release checks disabled (GROUND_DOWNLOAD_ONLINE=1 runs them, 172 MB)");
    partSkipped = true;
}

try { Directory.Delete(root, true); } catch (IOException) { }
Console.WriteLine(failures == 0 ? "ALL PASS" : failures + " FAILED");
return failures > 0 ? 1 : partSkipped ? 3 : 0;
