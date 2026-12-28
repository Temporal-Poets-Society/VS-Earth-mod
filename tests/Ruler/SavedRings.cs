using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace EarthRuler;

/// <summary>
/// The saved worlds' reference rings on another game than 1.22 (EA-0355), one chain per release beside its own ring:
/// ring-release-r7.txt, ring-1.23-1-r7.txt, ring-1.23-2-r7.txt ... tools/Invoke-Ruler.ps1 -Level Saved compares with the last one.
/// A run's ring becomes the next link only when every column that differs from the link before is explained from both columns'
/// own bytes (col_x_z.gz, found by the SHA-256 the rings hold), so a reference is never just what a candidate made:
/// <list type="bullet">
/// <item>the first link, the game's own change: 1.23's GenCaves ends by lowering the height map to the top solid block where a
/// cave opened the ground (1.22 left it in the air). Soil and ground columns follow the height, and the grass drawn after it
/// in the chunk shifts;</item>
/// <item>a later link, a change of Earth's that running worlds get on purpose: the ground's top block and the block on it only.</item>
/// </list>
/// The blocks that changed are listed in the link's .proof.txt, by name where the run wrote its blocks.txt: what the change is
/// said to be must be read against that list.
/// </summary>
static class SavedRings
{
    const int Cells = 32 * 32;

    sealed class Column
    {
        public int[] Blocks, Fluids, Rock;
        public ushort[] Ground, Rain;
        public string Folder;

        /// <summary>The bytes SavedWorlds hashes: block and fluid of every cell, the ground and rain heights, the top rock.</summary>
        public Column(byte[] bytes, string folder)
        {
            Folder = folder;
            int n = (bytes.Length - Cells * 8) / 8;
            var cells = MemoryMarshal.Cast<byte, int>(bytes.AsSpan(0, n * 8));
            Blocks = new int[n]; Fluids = new int[n];
            for (int i = 0; i < n; i++) { Blocks[i] = cells[2 * i]; Fluids[i] = cells[2 * i + 1]; }
            Ground = MemoryMarshal.Cast<byte, ushort>(bytes.AsSpan(n * 8, Cells * 2)).ToArray();
            Rain = MemoryMarshal.Cast<byte, ushort>(bytes.AsSpan(n * 8 + Cells * 2, Cells * 2)).ToArray();
            Rock = MemoryMarshal.Cast<byte, int>(bytes.AsSpan(n * 8 + Cells * 4, Cells * 4)).ToArray();
        }

        public int TopBlock(int cell)
        {
            int i = Blocks.Length - Cells + cell;
            while (i >= 0 && Blocks[i] == 0) i -= Cells;
            return i < 0 ? -1 : i / Cells;
        }
    }

    /// <summary>Why the difference of two columns is not the change it is said to be, or null; the heights lowered and the
    /// blocks changed are counted.</summary>
    static string Problem(Column a, Column b, bool gameChange, out int lowered, Dictionary<(int, int), int> changed)
    {
        lowered = 0;
        if (a.Blocks.Length != b.Blocks.Length) return "another world height";
        if (!a.Fluids.AsSpan().SequenceEqual(b.Fluids)) return "the fluids differ";
        for (int c = 0; c < Cells; c++)
        {
            int was = a.Ground[c], ground = b.Ground[c];
            string at = " at " + c % 32 + "," + c / 32;
            bool moved = was != ground;
            if (moved)
            {
                if (!gameChange) return "the ground height differs" + at;
                if (ground > was || a.TopBlock(c) != ground || b.Rain[c] > a.Rain[c]) return "the ground height " + was + " became " + ground + at + ", not the top block under a cave's opening (" + a.TopBlock(c) + ")";
                lowered++;
            }
            else if (a.Rain[c] != b.Rain[c] || a.Rock[c] != b.Rock[c]) return "the rain height or top rock differs" + at + ", where the ground height is the same";
            for (int y = 0, i = c; i < a.Blocks.Length; y++, i += Cells)
            {
                int x = a.Blocks[i], z = b.Blocks[i];
                if (x == z) continue;
                bool solid = x != 0 && z != 0;
                if (y != ground + 1 && !(solid && (moved ? y <= ground : y == ground))) return "block " + x + " became " + z + at + ", height " + y + " (the ground is " + ground + ")";
                changed[(x, z)] = changed.GetValueOrDefault((x, z)) + 1;
            }
        }
        return gameChange && lowered == 0 ? "no ground height was lowered, so the game's cave change is not the cause" : null;
    }

    /// <summary>A ring file's columns and hashes; throws on one that is not whole.</summary>
    static SortedDictionary<string, string> ReadRing(string file)
    {
        var lines = File.ReadAllLines(file);
        var head = lines[0].Split(' ');
        var ring = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (string l in lines.Skip(1))
        {
            var p = l.Split(' ');
            if (p.Length != 3 || p[2].Length != 64) throw new InvalidDataException(file + ": no hash in \"" + l + "\"");
            ring.Add(p[0] + "_" + p[1], p[2]);
        }
        if (head.Length != 6 || head[1] != "ring" || ring.Count != 8 * int.Parse(head[2])) throw new InvalidDataException(file + ": not a whole ring");
        return ring;
    }

    static Column Find(string column, string hash, string[] folders)
    {
        foreach (string folder in folders)
            foreach (string f in Directory.EnumerateFiles(folder, "col_" + column + ".gz", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
            {
                using var gz = new GZipStream(File.OpenRead(f), CompressionMode.Decompress);
                using var m = new MemoryStream();
                gz.CopyTo(m);
                if (Convert.ToHexString(SHA256.HashData(m.ToArray())) == hash) return new Column(m.ToArray(), Path.GetDirectoryName(f));
            }
        return null;
    }

    static Dictionary<int, string> Names(Column c)
    {
        string f = Path.Combine(c.Folder, "blocks.txt");
        return File.Exists(f) ? File.ReadLines(f).Select(l => l.Split(' ', 2)).ToDictionary(p => int.Parse(p[0]), p => p[1]) : new();
    }

    /// <summary>
    /// saved-rings: takes each saved-&lt;version&gt;.ring.txt of a Saved run's outputs folder as the next reference of its
    /// release on <paramref name="game"/> (major.minor), when everything that differs from the last one is explained. All of
    /// them or none are written. Exit 0 when each is explained or already the reference, 1 otherwise.
    /// </summary>
    public static int Adopt(string fixtures, string game, string outputs, string reason, string[] columnFolders)
    {
        var write = new List<(string From, string Ring, string To, List<string> Proof)>();
        int bad = 0;
        var rings = Directory.GetFiles(outputs, "saved-*.ring.txt").OrderBy(f => f, StringComparer.Ordinal).ToList();
        if (rings.Count == 0 || string.IsNullOrWhiteSpace(reason)) { Console.WriteLine("FAIL no saved-<version>.ring.txt in " + outputs + ", or no reason given"); return 1; }
        foreach (string file in rings)
        {
            string version = Path.GetFileName(file)["saved-".Length..^".ring.txt".Length], dir = Path.Combine(fixtures, version);
            var ring = ReadRing(file);
            string tail = "-r" + ring.Count / 8;
            string Link(int n) => Path.Combine(dir, "ring-" + game + "-" + n + tail + ".txt");
            int next = 1;
            while (File.Exists(Link(next))) next++;
            string last = next == 1 ? Path.Combine(dir, "ring-release" + tail + ".txt") : Link(next - 1);
            var before = ReadRing(last);
            if (!before.Keys.SequenceEqual(ring.Keys)) { Console.WriteLine("FAIL " + version + ": not the columns of " + last); bad++; continue; }
            var differ = ring.Keys.Where(k => ring[k] != before[k]).ToList();
            if (next > 1 && differ.Count == 0) { Console.WriteLine("same " + version + ": " + Path.GetFileName(last) + " stays the reference"); continue; }
            var proof = new List<string>();
            var changed = new Dictionary<(int, int), int>();
            var names = new Dictionary<int, string>();
            int problems = 0;
            foreach (string k in differ)
            {
                Column a = Find(k, before[k], columnFolders), b = Find(k, ring[k], columnFolders);
                int lowered = 0;
                string problem = a == null ? "no col_" + k + ".gz with the hash of " + Path.GetFileName(last)
                    : b == null ? "no col_" + k + ".gz with the hash of the run's ring" : Problem(a, b, next == 1, out lowered, changed);
                if (problem != null) { Console.WriteLine("FAIL " + version + " column " + k + ": " + problem); problems++; continue; }
                if (names.Count == 0) names = Names(b);
                proof.Add("column " + k + " explained, " + lowered + " ground heights lowered");
            }
            if (problems > 0) { bad++; continue; }
            string Name(int id) => id == 0 ? "air" : names.GetValueOrDefault(id, "block " + id);
            proof.AddRange(changed.OrderByDescending(c => c.Value).ThenBy(c => c.Key).Select(c => "blocks " + c.Value + " " + Name(c.Key.Item1) + " -> " + Name(c.Key.Item2)));
            write.Add((last, file, Link(next), proof));
        }
        if (bad > 0) { Console.WriteLine("RESULT FAILED (" + bad + " releases): no reference written"); return 1; }
        string manifest = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(outputs)), "manifest.txt");
        var source = File.Exists(manifest) ? File.ReadLines(manifest).Where(l => l.StartsWith("ruler run ") || l.StartsWith("candidate ") || l.StartsWith("game ") || l.StartsWith("store ") || l.StartsWith("cylinder world ") || l.StartsWith("hydrology ")).ToList() : new();
        foreach (var (from, ring, to, proof) in write)
        {
            File.Copy(ring, to);
            string Id(string f) => Path.GetFileName(f) + " " + Program.Sha(f);
            var head = new[] { "from " + Id(from), "to " + Id(to), "why " + reason };
            File.WriteAllLines(Path.ChangeExtension(to, ".proof.txt"), head.Concat(proof).Concat(source));
            Console.WriteLine("reference " + to + ": " + proof.Count(l => l.StartsWith("column ")) + " columns differ from " + Path.GetFileName(from) + ", each explained");
        }
        Console.WriteLine("RESULT ok");
        return 0;
    }

    // ------------------------------------------------------------------ planted tests (offline, Run-All's RulerSelfTest)

    /// <summary>A flat column: rock 1 up to height 19, soil 2 at 20, a cave open to the sky at cell 5 from height 17 up.</summary>
    static byte[] Plant(Action<int[], int[], ushort[], ushort[], int[]> change = null)
    {
        int[] blocks = new int[64 * Cells], fluids = new int[64 * Cells], rock = new int[Cells];
        ushort[] ground = new ushort[Cells], rain = new ushort[Cells];
        for (int c = 0; c < Cells; c++)
        {
            for (int y = 0; y <= 20; y++) blocks[y * Cells + c] = y == 20 ? 2 : 1;
            ground[c] = rain[c] = 20; rock[c] = 1;
        }
        for (int y = 17; y <= 20; y++) blocks[y * Cells + 5] = 0;
        change?.Invoke(blocks, fluids, ground, rain, rock);
        using var m = new MemoryStream();
        using var w = new BinaryWriter(m);
        for (int i = 0; i < blocks.Length; i++) { w.Write(blocks[i]); w.Write(fluids[i]); }
        foreach (ushort v in ground) w.Write(v);
        foreach (ushort v in rain) w.Write(v);
        foreach (int v in rock) w.Write(v);
        w.Flush();
        return m.ToArray();
    }

    public static int SelfTest(string tmp)
    {
        int failed = 0, runs = 0;
        void Check(string name, bool ok) { Console.WriteLine((ok ? "ok   " : "FAIL ") + name); if (!ok) failed++; }
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        string[] keys = { "0 0", "0 1", "0 2", "1 0", "1 2", "2 0", "2 1", "2 2" };
        // a ring of radius 1 whose column 1 2 is the given one, its bytes in a folder of their own
        string Ring(string folder, byte[] column, string spawn = "1 1")
        {
            Directory.CreateDirectory(folder);
            string Hash(byte[] b) => Convert.ToHexString(SHA256.HashData(b));
            using (var gz = new GZipStream(File.Create(Path.Combine(folder, "col_1_2.gz")), CompressionLevel.Fastest)) gz.Write(column);
            string f = Path.Combine(folder, "saved-2.0.0.ring.txt");
            File.WriteAllLines(f, new[] { "saved ring 1 spawn " + spawn }.Concat(keys.Select(k => k + " " + Hash(k == "1 2" ? column : new byte[] { 1 }))));
            return f;
        }
        (string Dir, string Fixtures, string Old) World()
        {
            string dir = Path.Combine(tmp, "w" + runs++), fixtures = Path.Combine(dir, "saved-worlds");
            Directory.CreateDirectory(Path.Combine(fixtures, "2.0.0"));
            File.Copy(Ring(Path.Combine(dir, "old"), Plant()), Path.Combine(fixtures, "2.0.0", "ring-release-r1.txt"));
            return (dir, fixtures, Path.Combine(dir, "old"));
        }
        int Quiet(Func<int> f) { var o = Console.Out; Console.SetOut(TextWriter.Null); try { return f(); } finally { Console.SetOut(o); } }
        // the game's own change: the height lowered to the top block, soil put on it, grass shifted elsewhere
        void Lowered(int[] b, int[] f, ushort[] g, ushort[] r, int[] k) { g[5] = r[5] = 16; b[16 * Cells + 5] = 2; b[21 * Cells + 9] = 3; }
        int First(Action<int[], int[], ushort[], ushort[], int[]> more)
        {
            var w = World();
            string run = Path.Combine(w.Dir, "run");
            Ring(run, Plant((b, f, g, r, k) => { Lowered(b, f, g, r, k); more?.Invoke(b, f, g, r, k); }));
            int code = Quiet(() => Adopt(w.Fixtures, "1.23", run, "test", new[] { w.Dir }));
            bool written = File.Exists(Path.Combine(w.Fixtures, "2.0.0", "ring-1.23-1-r1.txt"));
            return written == (code == 0) ? code : 99;
        }
        Check("the game's lowered height, its soil and the shifted grass are explained", First(null) == 0);
        Check("PLANT an ore in the rock of another cell is refused", First((b, f, g, r, k) => b[10 * Cells + 40] = 4) == 1);
        Check("PLANT another cave (a rock block gone) under the lowered cell is refused", First((b, f, g, r, k) => b[10 * Cells + 5] = 0) == 1);
        Check("PLANT water is refused", First((b, f, g, r, k) => f[21 * Cells + 40] = 7) == 1);
        Check("PLANT a height lowered where no cave opened is refused", First((b, f, g, r, k) => g[40] = r[40] = 19) == 1);
        Check("PLANT a height raised is refused", First((b, f, g, r, k) => { g[40] = r[40] = 21; b[21 * Cells + 40] = 2; }) == 1);
        Check("PLANT the top rock of another cell is refused", First((b, f, g, r, k) => k[40] = 9) == 1);
        Check("PLANT a change without a lowered height is refused as the first link", First((b, f, g, r, k) => { g[5] = r[5] = 20; b[16 * Cells + 5] = 1; }) == 1);

        // a second link: surface only
        var s = World();
        string one = Path.Combine(s.Dir, "one"), two = Path.Combine(s.Dir, "two"), fix = Path.Combine(s.Fixtures, "2.0.0");
        Ring(one, Plant(Lowered));
        Check("PLANT without the release's own column bytes nothing is written", Quiet(() => Adopt(s.Fixtures, "1.23", one, "test", new[] { one })) == 1 && Directory.GetFiles(fix).Length == 1);
        Check("the first link is written with its proof", Quiet(() => Adopt(s.Fixtures, "1.23", one, "test", new[] { s.Dir })) == 0
            && File.ReadAllLines(Path.Combine(fix, "ring-1.23-1-r1.proof.txt"))[1] == "to ring-1.23-1-r1.txt " + Program.Sha(Path.Combine(fix, "ring-1.23-1-r1.txt")));
        Check("the same ring again: the reference stays", Quiet(() => Adopt(s.Fixtures, "1.23", one, "test", new[] { s.Dir })) == 0 && !File.Exists(Path.Combine(fix, "ring-1.23-2-r1.txt")));
        Ring(two, Plant((b, f, g, r, k) => { Lowered(b, f, g, r, k); b[20 * Cells + 40] = 6; b[21 * Cells + 41] = 3; b[12 * Cells + 41] = 4; }));
        Check("PLANT a second link with an ore in it is refused", Quiet(() => Adopt(s.Fixtures, "1.23", two, "test", new[] { s.Dir })) == 1);
        Ring(two, Plant((b, f, g, r, k) => { Lowered(b, f, g, r, k); g[40] = r[40] = 19; b[20 * Cells + 40] = 0; }));
        Check("PLANT a second link with a lowered height is refused", Quiet(() => Adopt(s.Fixtures, "1.23", two, "test", new[] { s.Dir })) == 1);
        Ring(two, Plant((b, f, g, r, k) => { Lowered(b, f, g, r, k); b[20 * Cells + 40] = 6; b[21 * Cells + 41] = 3; }));
        File.WriteAllLines(Path.Combine(two, "blocks.txt"), new[] { "0 air", "2 soil-normal", "3 tallgrass-short", "6 soil-sparse" });
        Check("a surface change is the second link, its blocks named", Quiet(() => Adopt(s.Fixtures, "1.23", two, "colder", new[] { s.Dir })) == 0
            && File.ReadAllLines(Path.Combine(fix, "ring-1.23-2-r1.proof.txt")).Contains("blocks 1 soil-normal -> soil-sparse"));
        string short_ = Path.Combine(s.Dir, "short");
        string cut = Ring(short_, Plant(Lowered));
        File.WriteAllLines(cut, File.ReadAllLines(cut).SkipLast(1));
        bool threw = false;
        try { Quiet(() => Adopt(s.Fixtures, "1.23", short_, "test", new[] { s.Dir })); } catch (InvalidDataException) { threw = true; }
        Check("PLANT a ring lacking a column is refused", threw);
        Console.WriteLine(failed == 0 ? "PASS saved-rings self-test" : "FAIL " + failed + " saved-rings checks");
        return failed == 0 ? 0 : 1;
    }
}
