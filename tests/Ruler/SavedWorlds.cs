using System.Security.Cryptography;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace EarthRuler;

/// <summary>
/// Saved worlds (SU-0013 plan 7.2): a small saved world per published 2.x release, made by that release; then loaded by
/// the branch's build and by the release's own build, each generating the same ring of new chunk columns beside the old
/// ones, compared column by column. The comparison is of the Terrain pass (the pass that repeats run to run; later passes
/// hold vanilla's randomness): a handler appended after every other Terrain handler hashes each column's chunks (blocks and
/// fluids) and its map chunk's heights and top rock. It never touches Earth's types, so it runs beside any 2.x release.
/// <list type="bullet">
/// <item>EARTH_RULER_CREATE=&lt;radius&gt;: generate every column within that many chunks of the spawn's, then stop (the
/// server saves the world); made.txt lists every column whose terrain this server made, those of the game's own start among them;</item>
/// <item>EARTH_RULER_RING=&lt;radius&gt;: generate the ring of columns that far from the spawn's (outside what the save
/// holds), write ring.txt (one line per column: chunk x, chunk z, the Terrain pass's SHA-256), the hashed bytes of each
/// column (col_x_z.gz) and the world's block ids (blocks.txt), then stop. SavedRings explains a difference from them.</item>
/// </list>
/// The spawn's column is read from the save (the world's default spawn position).
/// </summary>
sealed class SavedWorlds
{
    readonly ICoreServerAPI api;
    readonly string outDir;
    readonly int create, ring;
    readonly System.Collections.Concurrent.ConcurrentDictionary<(int, int), string> hashes = new();
    HashSet<(int, int)> ringColumns = new();
    /// <summary>(EA-0469) The columns whose terrain a create step made: level B leaves their inputs out when a candidate loads the save (-WorldFrom).</summary>
    readonly System.Collections.Concurrent.ConcurrentDictionary<(int, int), byte> made = new();

    void WriteMade()
    {
        Directory.CreateDirectory(outDir);
        File.WriteAllLines(Path.Combine(outDir, "made.txt"), made.Keys.OrderBy(c => c.Item1).ThenBy(c => c.Item2).Select(c => c.Item1 + " " + c.Item2));
    }

    public static SavedWorlds Start(ICoreServerAPI api, string outDir)
    {
        int.TryParse(Environment.GetEnvironmentVariable("EARTH_RULER_CREATE"), out int create);
        int.TryParse(Environment.GetEnvironmentVariable("EARTH_RULER_RING"), out int ring);
        return create > 0 || ring > 0 ? new SavedWorlds(api, outDir, create, ring) : null;
    }

    SavedWorlds(ICoreServerAPI api, string outDir, int create, int ring)
    {
        this.api = api; this.outDir = outDir; this.create = create; this.ring = ring;
        if (create > 0)
        {
            api.Event.InitWorldGenerator(() => api.Event.ChunkColumnGeneration(r => made.TryAdd((r.ChunkX, r.ChunkZ), 0), EnumWorldGenPass.Terrain, "standard"), "standard");
            api.Event.ServerRunPhase(EnumServerRunPhase.Shutdown, WriteMade);
        }
        if (ring > 0) api.Event.InitWorldGenerator(() => api.Event.ChunkColumnGeneration(AfterTerrain, EnumWorldGenPass.Terrain, "standard"), "standard");
    }

    (int, int) SpawnColumn()
    {
        var p = api.World.DefaultSpawnPosition;
        return ((int)p.X >> 5, (int)p.Z >> 5);
    }

    void AfterTerrain(IChunkColumnGenerateRequest r)
    {
        if (!ringColumns.Contains((r.ChunkX, r.ChunkZ))) return;
        using var sha = SHA256.Create();
        using var m = new MemoryStream();
        using var w = new BinaryWriter(m);
        foreach (var c in r.Chunks)
            for (int i = 0; i < 32 * 32 * 32; i++) { w.Write(c.Data.GetBlockIdUnsafe(i)); w.Write(c.Data.GetFluid(i)); }
        var mc = r.Chunks[0].MapChunk;
        foreach (ushort v in mc.WorldGenTerrainHeightMap ?? Array.Empty<ushort>()) w.Write(v);
        foreach (ushort v in mc.RainHeightMap ?? Array.Empty<ushort>()) w.Write(v);
        foreach (int v in mc.TopRockIdMap ?? Array.Empty<int>()) w.Write(v);
        w.Flush();
        byte[] bytes = m.ToArray();
        using (var gz = new System.IO.Compression.GZipStream(File.Create(Path.Combine(outDir, "col_" + r.ChunkX + "_" + r.ChunkZ + ".gz")), System.IO.Compression.CompressionLevel.Fastest)) gz.Write(bytes);
        hashes[(r.ChunkX, r.ChunkZ)] = Convert.ToHexString(sha.ComputeHash(bytes));
    }

    /// <summary>At RunGame: the columns, generated; then done (the caller stops the server, which saves).</summary>
    public void Run(Action done)
    {
        var (sx, sz) = SpawnColumn();
        var want = new List<(int, int)>();
        int rad = create > 0 ? create : ring;
        for (int dx = -rad; dx <= rad; dx++)
            for (int dz = -rad; dz <= rad; dz++)
                if (create > 0 || Math.Max(Math.Abs(dx), Math.Abs(dz)) == ring) want.Add((sx + dx, sz + dz));
        if (ring > 0)
        {
            Directory.CreateDirectory(outDir);
            File.WriteAllLines(Path.Combine(outDir, "blocks.txt"), api.World.Blocks.Where(b => b?.Code != null).Select(b => b.BlockId + " " + b.Code));
            ringColumns = want.ToHashSet();
        }
        int pending = want.Count;
        api.Logger.Notification("EARTHRULER saved worlds: {0} {1} columns around spawn column {2},{3}", create > 0 ? "creating" : "ring of", want.Count, sx, sz);
        foreach (var (cx, cz) in want)
            api.WorldManager.LoadChunkColumnPriority(cx, cz, new ChunkLoadOptions
            {
                KeepLoaded = false,
                OnLoaded = () => { if (Interlocked.Decrement(ref pending) == 0) api.Event.EnqueueMainThreadTask(() => Finish(want, sx, sz, done), "earthruler-saved"); },
            });
    }

    void Finish(List<(int, int)> want, int sx, int sz, Action done)
    {
        var lines = new List<string> { "saved " + (create > 0 ? "create " + create : "ring " + ring) + " spawn " + sx + " " + sz };
        if (ring > 0)
            foreach (var c in want.OrderBy(c => c.Item1).ThenBy(c => c.Item2))
                lines.Add(c.Item1 + " " + c.Item2 + " " + (hashes.TryGetValue(c, out string h) ? h : "NOT-GENERATED-HERE (the save held it already)"));
        Directory.CreateDirectory(outDir);
        File.WriteAllLines(Path.Combine(outDir, create > 0 ? "created.txt" : "ring.txt"), lines);
        if (create > 0) WriteMade();
        api.Logger.Notification("EARTHRULER saved worlds done: {0} columns", want.Count);
        done();
    }
}
