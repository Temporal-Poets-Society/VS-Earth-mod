using EarthMap.Core;
using EarthMap.Tests;

// EA-0116 D-R5 (the Fable pass of the 14 November 2026 code review): the Core data readers no test named before, on the
// files a server reads.
// - DamRemovalData: each dam rules' file is the one this build pins (size and SHA-256), a changed byte is not, and it reads
//   with its rules as its version.
// - TiledGrid (temperature.bin): its layout; at every sampled cell centre the bilinear and Catmull-Rom lookups give the
//   cell's own value; columns wrap; each tile decodes to its full size.
// - The water overlays: the rivers' snap and arms files fit the installed rivers-glo90.bin and each other, and nothing
//   else; the sea referee reads against the terrain's grid.
// - The ledger of human works undone (docs/works-1318-ledger.md): its facts are the files' and the code's (LedgerChecks).
// usage: DataReadersTests <repo root>. The data store: EARTH_STORE, else the player's or the AgentBridge bench's
// ModData\earth; without one only TiledGrid is checked (exit 3, a partial pass).
var t = new TestChecks("Data readers");
string root = Path.GetFullPath(args.Length > 0 ? args[0] : ".");
string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
string store = new[] { Environment.GetEnvironmentVariable("EARTH_STORE"), Path.Combine(appData, "VintagestoryData", "ModData", "earth"),
        Path.Combine(appData, "VintagestoryData-agentbridge", "ModData", "earth") }
    .FirstOrDefault(s => !string.IsNullOrEmpty(s) && Directory.Exists(Path.Combine(s, "data")) && Directory.Exists(Path.Combine(s, "glo90")));
// The overlay files below are repository inputs; only the full river data and dam files are machine data.
foreach (string name in new[] { "rivers-glo90-snap-2.bin", "rivers-glo90-arms-2.bin" })
{
    string path = Path.Combine(root, "earthdata", name);
    if (!File.Exists(path)) { Console.WriteLine("FAIL required repository overlay is missing: " + path); return 1; }
}
bool skipped = false;
var missing = new List<string>();   // named on the last line, which Run-All shows (Fable's low on 942ef27)

// ---------------------------------------------------------------- TiledGrid
{
    byte[] file = File.ReadAllBytes(Path.Combine(root, "earthdata", "temperature.bin"));
    var grid = new TiledGrid(file, "EMTP", 7, 48, "temperature.bin", new[] { PlaneType.I16, PlaneType.I16, PlaneType.I16, PlaneType.U8 });
    t.Check(grid.Width == 2 * grid.Height && grid.Res * 360 == grid.Width && grid.Width % grid.Tile == 0, $"TiledGrid: temperature.bin is {grid.Width} x {grid.Height} at {grid.Res} cells a degree in tiles of {grid.Tile}");
    var rnd = new Random(1318);
    int centres = 0, bad = 0;
    for (int n = 0; n < 3000; n++)
    {
        int row = rnd.Next(grid.Height), col = rnd.Next(grid.Width);
        double lat = 90 - (row + 0.5) / grid.Res, lon = -180 + (col + 0.5) / grid.Res;
        grid.Position(lat, lon, out double fr, out double fc);
        var tile = grid.TileOf(row, col, out int i);
        double own = tile == null ? 0 : tile[i];
        if (Math.Abs(fr - row) > 1e-6 || Math.Abs(fc - col) > 1e-6 || Math.Abs(grid.Bilinear(lat, lon) - own) > 1e-6 || Math.Abs(grid.CatmullRom(lat, lon) - own) > 1e-6) bad++;
        centres++;
    }
    t.Check(bad == 0, $"TiledGrid: at {centres} cell centres Position gives the cell, and Bilinear and CatmullRom give its own value ({bad} differ)");
    int k0 = grid.KeyOf(10, -1, out int i0), k1 = grid.KeyOf(10, grid.Width - 1, out int i1), k2 = grid.KeyOf(-5, 3, out int i2), k3 = grid.KeyOf(0, 3, out int i3);
    t.Check(k0 == k1 && i0 == i1 && k2 == k3 && i2 == i3, "TiledGrid: columns wrap and rows are held at the poles");
    int tiles = grid.Width / grid.Tile * (grid.Height / grid.Tile), wrong = 0, full = 0;
    for (int key = 0; key < tiles; key++)
    {
        int len = grid.Decode(key).Length;
        if (len == 0) continue;
        full++;
        if (len != grid.CellsPerTile * 7) wrong++;
    }
    t.Check(full > 0 && wrong == 0, $"TiledGrid: each of the {full} tiles with data decodes to {grid.CellsPerTile} cells of 7 bytes ({wrong} do not)");
}

{
    // ------------------------------------------------------------ LakeDepthData (decision 0100, in the mod)
    byte[] bytes = File.ReadAllBytes(Path.Combine(root, "earthdata", LakeDepthData.FileName));
    bool expected = LakeDepthData.IsExpected(bytes, out string why);
    var depths = LakeDepthData.Read(bytes);
    // Lake Geneva: the piece of tile 46N 6E its outlet lies on (lake 41 of that tile in lakes-glo90-5.bin)
    bool geneva = depths.TryGet((46 + 90) * 360 + 6 + 180, 41, out var g);
    t.Check(expected && LakeOutlineData.MadeFor(5, depths.LakesLength, depths.LakesSha256) && !LakeOutlineData.MadeFor(4, depths.LakesLength, depths.LakesSha256) && depths.Count > 50_000 && geneva && g.FloorMetres > 150 && g.FloorMetres < 320
        && g.SizeMetres > 1000 && !g.Bathymetry,
        $"LakeDepthData: {LakeDepthData.FileName} is the pinned file ({why}), made for lake outlines 5 alone, {depths.Count:N0} pieces; Lake Geneva's floor {g.FloorMetres} m, size {g.SizeMetres} m");
    bytes[bytes.Length / 2] ^= 0x40;
    t.Check(!LakeDepthData.IsExpected(bytes, out _), "LakeDepthData: a changed byte is not the pinned file");

    // lake rules 2's file (EA-0228, decision 0111): Geneva as before; the Great Lakes' open water keeps ETOPO's bed (the
    // pieces of tiles 43N 88W, Michigan; 43N 78W, Ontario; 47N 87W, Superior), which lake-depths-1.bin gave Superior alone
    byte[] bytes2 = File.ReadAllBytes(Path.Combine(root, "earthdata", LakeDepthData.FileName2));
    bool expected2 = LakeDepthData.IsExpected(2, bytes2, out string why2);
    var depths2 = LakeDepthData.Read(bytes2);
    static int Tile(int lat, int lon) => (lat + 90) * 360 + lon + 180;
    bool geneva2 = depths2.TryGet(Tile(46, 6), 41, out var g2);
    bool mi2 = depths2.TryGet(Tile(43, -88), 0, out var mi), on2 = depths2.TryGet(Tile(43, -78), 255, out var on), su2 = depths2.TryGet(Tile(47, -87), 0, out var su);
    bool mi1 = depths.TryGet(Tile(43, -88), 0, out var mi1d), on1 = depths.TryGet(Tile(43, -78), 255, out var on1d);
    t.Check(expected2 && !LakeDepthData.IsExpected(1, bytes2, out _) && LakeOutlineData.MadeFor(5, depths2.LakesLength, depths2.LakesSha256) && depths2.Count > depths.Count && geneva2
        && g2.FloorMetres == g.FloorMetres && mi2 && mi.Bathymetry && on2 && on.Bathymetry && su2 && su.Bathymetry
        && mi1 && !mi1d.Bathymetry && on1 && !on1d.Bathymetry,
        $"LakeDepthData: {LakeDepthData.FileName2} is lake rules 2's pinned file ({why2}), {depths2.Count:N0} pieces; Geneva's floor {g2.FloorMetres} m as in " +
        $"{LakeDepthData.FileName}; ETOPO's bed for Michigan {mi.Bathymetry} (was {mi1d.Bathymetry}), Ontario {on.Bathymetry} (was {on1d.Bathymetry}), Superior {su.Bathymetry}");

    // lake rules 3's course lake levels (EA-0229, decision 0113): Lake Como's stations from Lecco up the arm (the river data
    // held them at 274 m) at the lake's 197 m, Suldalsvatnet's at its 67 m
    byte[] lcBytes = File.ReadAllBytes(Path.Combine(root, "earthdata", LakeCourseLevels.FileName));
    bool lcExpected = LakeCourseLevels.IsExpected(lcBytes, out string lcWhy);
    var lc = LakeCourseLevels.Read(lcBytes);
    var como = lc.Stations().Where(s => s.Lat > 45.84 && s.Lat < 45.89 && s.Lon > 9.34 && s.Lon < 9.395).Select(s => s.LevelMetres).ToList();
    var suldal = lc.Stations().Where(s => Math.Abs(s.Lat - 59.575) < 0.01 && Math.Abs(s.Lon - 6.69) < 0.02).Select(s => s.LevelMetres).ToList();
    t.Check(lcExpected && LakeOutlineData.MadeFor(5, lc.LakesLength, lc.LakesSha256) && !LakeOutlineData.MadeFor(4, lc.LakesLength, lc.LakesSha256) && lc.Count > 70_000 && como.Count >= 8 && como.All(l => l == 197.0)
        && suldal.Count >= 3 && suldal.All(l => l == 67.0),
        $"LakeCourseLevels: {LakeCourseLevels.FileName} is the pinned file ({lcWhy}), made for lake outlines 5 alone, {lc.Count:N0} stations; " +
        $"Como's {como.Count} at {string.Join(",", como.Distinct())} m, Suldalsvatnet's {suldal.Count} at {string.Join(",", suldal.Distinct())} m");
}

ReservoirChecks.Run(t, store);
LakeBeltPlaces.Run(t, root, store);
if (store == null)
{
    Console.WriteLine($"SKIPPED {2 * DamRemovalData.NewestRules + 4}: dam, water overlay and sea-referee checks need an Earth data store (EARTH_STORE)");
    skipped = true; missing.Add("the data store");
}
else
{
    // ------------------------------------------------------------ DamRemovalData
    string glo90 = Path.Combine(store, "glo90");
    for (int rules = 1; rules <= DamRemovalData.NewestRules; rules++)
    {
        string path = Path.Combine(glo90, DamRemovalData.FileNameFor(rules));
        if (!File.Exists(path)) { Console.WriteLine("SKIPPED 2: dam file checks; " + DamRemovalData.FileNameFor(rules) + " is not in " + glo90); skipped = true; missing.Add(DamRemovalData.FileNameFor(rules)); continue; }
        byte[] bytes = File.ReadAllBytes(path);
        bool expected = DamRemovalData.IsExpected(bytes, rules, out string why);
        var data = DamRemovalData.Read(bytes);
        t.Check(expected && bytes.Length == DamRemovalData.FileBytesFor(rules) && data != null && data.Version == rules,
            $"DamRemovalData: dam rules {rules} read {DamRemovalData.FileNameFor(rules)}, {bytes.Length:N0} bytes, the pinned file, version {data?.Version} ({why})");
        bytes[bytes.Length / 2] ^= 0x40;
        t.Check(!DamRemovalData.IsExpected(bytes, rules, out _), $"DamRemovalData: a changed byte in {DamRemovalData.FileNameFor(rules)} is not the pinned file");
    }
    t.Check(DamRemovalData.FileNameFor(DamRemovalData.NewestRules + 1) == DamRemovalData.FileNameFor(DamRemovalData.NewestRules), "DamRemovalData: rules above the newest read the newest file");

    // ------------------------------------------------------------ the water overlays
    string data2 = Path.Combine(store, "data");
    string F(string name) => File.Exists(Path.Combine(root, "earthdata", name)) ? Path.Combine(root, "earthdata", name) : Path.Combine(data2, name);
    if (!File.Exists(F("rivers-glo90.bin")) || !File.Exists(F("rivers-glo90-snap-2.bin")) || !File.Exists(F("rivers-glo90-arms-2.bin")))
    {
        Console.WriteLine("SKIPPED 2: river snap and arms checks need rivers-glo90.bin in the data store");
        skipped = true; missing.Add("the rivers on GLO-90 and their overlays");
    }
    else
    {
        ulong rivers = EarthBinary.Sha8(File.ReadAllBytes(F("rivers-glo90.bin")));
        RiverSnapData snap;
        RiverArmsData arms;
        using (var s = File.OpenRead(F("rivers-glo90-snap-2.bin"))) snap = RiverSnapData.Read(s);
        using (var s = File.OpenRead(F("rivers-glo90-arms-2.bin"))) arms = RiverArmsData.Read(s);
        t.Check(snap.Fits(rivers) && !snap.Fits(rivers ^ 1) && snap.Changed > 0, $"RiverSnapData: the snap fits the installed rivers-glo90.bin and no other ({snap.Changed:N0} reaches changed)");
        t.Check(arms.Fits(snap) && !arms.Fits(null) && arms.Arms > 0, $"RiverArmsData: the side arms fit that snap ({arms.Arms:N0} arms)");
    }
    var ds = EarthDataset.Load(name => File.Exists(F(name)) ? File.OpenRead(F(name)) : null, true);
    t.Check(ds.SeaReferee != null && ds.TerrainW > 0, $"SeaRefereeData: the sea referee reads against the terrain's grid ({ds.TerrainW} cells across)");
}

// ---------------------------------------------------------------- the ledger of human works undone (decision 0064)
LedgerChecks.Run(root, t);

// ---------------------------------------------------------------- the catalogues' vanilla codes in the game's assets (1.23 port P6)
if (!GameCodeChecks.Run(root, t)) { skipped = true; missing.Add("the game's assets"); }

int code = t.Summary();
if (skipped) Console.WriteLine("Part skipped, not on this machine: " + string.Join(", ", missing));
return code != 0 ? code : skipped ? 3 : 0;
