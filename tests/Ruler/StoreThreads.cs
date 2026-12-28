using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using HarmonyLib;
using Vintagestory.API.Server;

namespace EarthRuler;

/// <summary>(SU-0013 O2, T1; target.md 15.15 revision 3) The ore layers' host-column store under eight threads,
/// compared per key with the same operations run sequentially. Table identities, capacities and stamp values are not compared.</summary>
static class StoreThreads
{
    const int Repetitions = 20, ThreadCount = 8, KeepKeys = 40, MissKeys = 20;
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static Type T(string n) => AccessTools.TypeByName(n) ?? throw new TypeLoadException(n);
    static object Sys(ICoreServerAPI api, string fullName)
        => api.ModLoader.Systems.FirstOrDefault(s => s.GetType().FullName == fullName) ?? throw new InvalidOperationException("no mod system " + fullName);

    sealed class Stats
    {
        public int Hits, Succeeded, Failed, Stamps;
        public long Counted = -1;
    }

    sealed class KeyRecord
    {
        public readonly int ChunkX, ChunkZ;
        public readonly bool Rebuilt, InRebuildSet;
        public readonly string Content;

        public KeyRecord(int chunkX, int chunkZ, bool rebuilt, bool inRebuildSet, string content)
        {
            ChunkX = chunkX; ChunkZ = chunkZ; Rebuilt = rebuilt; InRebuildSet = inRebuildSet; Content = content;
        }
    }

    sealed class ThreadRun
    {
        public readonly List<KeyRecord> Keys = new();
        public readonly List<long> Stamps = new();
        public int Hits;
    }

    /// <summary>A thread-safe rebuild: every attempted key is recorded; successful tables depend on their key alone.</summary>
    sealed class ThreadRebuild
    {
        int calls, succeeded;
        public int Calls => Interlocked.CompareExchange(ref calls, 0, 0);
        public int Succeeded => Interlocked.CompareExchange(ref succeeded, 0, 0);
        public readonly ConcurrentDictionary<long, byte> Keys = new();

        public bool Rebuild<TT>(IServerChunk[] chunks, int chunkX, int chunkZ, TT table)
        {
            Interlocked.Increment(ref calls);
            Keys[Key(chunkX, chunkZ)] = 0;
            bool ok = ((chunkX * 3 + chunkZ * 5) % 7 + 7) % 7 != 0;
            if (!ok) return false;
            Fill(table, chunkX, chunkZ);
            Interlocked.Increment(ref succeeded);
            return true;
        }
    }

    sealed class Store
    {
        readonly object layers, receiver;
        readonly ThreadRebuild counter;
        readonly MethodInfo begin, keep, tableAt, release, counts;
        readonly FieldInfo kept, rebuilt;

        public Store(ICoreServerAPI api)
        {
            counter = new ThreadRebuild();
            layers = AdapterProbes.FreshLayers(api, tt => Delegate.CreateDelegate(typeof(Func<,,,,>).MakeGenericType(typeof(IServerChunk[]), typeof(int), typeof(int), tt, typeof(bool)),
                counter, typeof(ThreadRebuild).GetMethod(nameof(ThreadRebuild.Rebuild)).MakeGenericMethod(tt)), out Type table);
            var lt = layers.GetType();
            receiver = layers;
            if (lt.GetMethod("Begin", Any, null, new[] { typeof(int), typeof(int) }, null) == null)
            {
                var store = lt.GetField("store", Any) ?? throw new MissingFieldException(lt.FullName, "store");
                receiver = store.GetValue(layers) ?? throw new InvalidOperationException("Layer store is null.");
            }
            var rt = receiver.GetType();
            begin = rt.GetMethod("Begin", Any, null, new[] { typeof(int), typeof(int) }, null) ?? throw new MissingMethodException(rt.FullName, "Begin");
            keep = rt.GetMethod("Keep", Any, null, new[] { table }, null) ?? throw new MissingMethodException(rt.FullName, "Keep");
            tableAt = (lt.GetMethod("TableAt", Any, null, new[] { typeof(IServerChunk[]), typeof(int), typeof(int) }, null) ?? lt.GetMethod("TableFor", Any, null, new[] { typeof(IServerChunk[]), typeof(int), typeof(int) }, null)) ?? throw new MissingMethodException(lt.FullName, "TableAt or TableFor");
            release = rt.GetMethod("Release", Any, null, new[] { typeof(int), typeof(int) }, null) ?? throw new MissingMethodException(rt.FullName, "Release");
            counts = lt.GetMethod("Counts", Any, null, Type.EmptyTypes, null) ?? throw new MissingMethodException(lt.FullName, "Counts");
            kept = table.GetField("Kept", Any) ?? throw new MissingFieldException(table.FullName, "Kept");
            rebuilt = table.GetField("Rebuilt", Any) ?? throw new MissingFieldException(table.FullName, "Rebuilt");
        }

        public int Calls => counter.Calls;
        public int Succeeded => counter.Succeeded;

        public ThreadRun Drive(int thread)
        {
            var run = new ThreadRun();
            for (int i = 0; i < KeepKeys; i++)
            {
                (int x, int z) = KeepKey(thread, i);
                object table = begin.Invoke(receiver, new object[] { x, z });
                Fill(table, x, z);
                keep.Invoke(receiver, new[] { table });
                run.Stamps.Add((long)kept.GetValue(table));
            }
            for (int i = 0; i < KeepKeys; i++)
            {
                (int x, int z) = KeepKey(thread, i);
                At(run, x, z, true);
            }
            for (int i = 0; i < MissKeys; i++)
            {
                (int x, int z) = MissKey(thread, i);
                At(run, x, z, false);
            }
            for (int i = 0; i < KeepKeys; i++)
            {
                (int x, int z) = KeepKey(thread, i);
                release.Invoke(receiver, new object[] { x, z });
            }
            for (int i = 0; i < MissKeys; i++)
            {
                (int x, int z) = MissKey(thread, i);
                release.Invoke(receiver, new object[] { x, z });
            }
            return run;
        }

        void At(ThreadRun run, int x, int z, bool keepKey)
        {
            object table = tableAt.Invoke(layers, new object[] { null, x, z });
            bool wasRebuilt = table != null && (bool)rebuilt.GetValue(table);
            if (keepKey && table != null && !wasRebuilt) run.Hits++;
            if (wasRebuilt) run.Stamps.Add((long)kept.GetValue(table));
            run.Keys.Add(new KeyRecord(x, z, wasRebuilt, counter.Keys.ContainsKey(Key(x, z)), Content(table)));
        }

        public long Counted()
        {
            string text = (string)counts.Invoke(layers, null);
            var match = System.Text.RegularExpressions.Regex.Match(text ?? "", @"Tables rebuilt: (\d+)\.");
            if (!match.Success) throw new InvalidOperationException("the store's count of rebuilt tables is not in Counts(): " + text);
            return long.Parse(match.Groups[1].Value, Inv);
        }
    }

    public static List<string> Run(ICoreServerAPI api, out List<string> failures)
    {
        var lines = new List<string>();
        failures = new List<string>();
        for (int repetition = 1; repetition <= Repetitions; repetition++)
        {
            var stats = new Stats();
            string difference = null;
            try { difference = Repeat(api, stats); }
            catch (Exception e) { difference = Describe(e); }
            string line = $"repeat {repetition}: keys {ThreadCount * (KeepKeys + MissKeys)}, hits {stats.Hits}, rebuilt {stats.Succeeded}, failed {stats.Failed}, stamps {stats.Stamps} distinct, counted rebuilt {stats.Counted}: ";
            if (difference == null) lines.Add(line + "as the sequential run");
            else
            {
                lines.Add(line + "DIFFERENT: " + difference);
                failures.Add($"T1: repeat {repetition}: {difference}");
            }
        }
        lines.Add($"repeats {Repetitions}, failing {failures.Count}");
        return lines;
    }

    static string Repeat(ICoreServerAPI api, Stats stats)
    {
        var concurrent = new Store(api);
        var runs = new ThreadRun[ThreadCount];
        var errors = new Exception[ThreadCount];
        using var start = new ManualResetEventSlim(false);
        var threads = new Thread[ThreadCount];
        for (int t = 0; t < ThreadCount; t++)
        {
            int mine = t;
            threads[t] = new Thread(() =>
            {
                try { start.Wait(); runs[mine] = concurrent.Drive(mine); }
                catch (Exception e) { errors[mine] = e; }
            }) { IsBackground = true, Name = "earthruler-store-" + t };
        }
        foreach (var thread in threads) thread.Start();
        start.Set();
        foreach (var thread in threads) thread.Join();

        var oracle = new Store(api);
        var oracleRuns = new ThreadRun[ThreadCount];
        for (int t = 0; t < ThreadCount; t++) oracleRuns[t] = oracle.Drive(t);

        stats.Hits = runs.Where(r => r != null).Sum(r => r.Hits);
        stats.Succeeded = concurrent.Succeeded;
        stats.Failed = concurrent.Calls - concurrent.Succeeded;
        stats.Counted = concurrent.Counted();
        long oracleCounted = oracle.Counted();
        var stamps = runs.Where(r => r != null).SelectMany(r => r.Stamps).ToList();
        var distinctStamps = stamps.Distinct().ToList();
        stats.Stamps = distinctStamps.Count;

        for (int t = 0; t < ThreadCount; t++) if (errors[t] != null) return $"thread {t}: {Describe(errors[t])}";
        string difference = Compare(runs, oracleRuns);
        if (difference != null) return difference;
        if (stamps.Any(s => s == 0) || distinctStamps.Count != stamps.Count)
            return $"Kept stamps are not all nonzero and distinct ({distinctStamps.Count} distinct of {stamps.Count})";
        if (stats.Counted != stats.Succeeded)
            return $"the store counted {stats.Counted} rebuilt tables, but {stats.Succeeded} rebuilds succeeded";
        if (stats.Counted != oracleCounted || stats.Succeeded != oracle.Succeeded)
            return $"rebuilt counts differ: concurrent {stats.Counted}/{stats.Succeeded}, oracle {oracleCounted}/{oracle.Succeeded} (store/rebuild)";
        if (stats.Hits <= 0) return "no kept key was a hit";
        if (stats.Succeeded <= 0) return "no rebuild succeeded";
        if (stats.Failed <= 0) return "no rebuild failed";
        return null;
    }

    static string Compare(ThreadRun[] runs, ThreadRun[] oracle)
    {
        for (int t = 0; t < ThreadCount; t++)
        {
            if (runs[t].Keys.Count != oracle[t].Keys.Count)
                return $"thread {t} recorded {runs[t].Keys.Count} keys, oracle {oracle[t].Keys.Count}";
            for (int k = 0; k < runs[t].Keys.Count; k++)
            {
                var a = runs[t].Keys[k];
                var b = oracle[t].Keys[k];
                if (a.ChunkX != b.ChunkX || a.ChunkZ != b.ChunkZ)
                    return $"thread {t} key {k} is {a.ChunkX} {a.ChunkZ}, oracle {b.ChunkX} {b.ChunkZ}";
                string key = $"key {a.ChunkX} {a.ChunkZ}";
                if (a.Rebuilt != b.Rebuilt) return key + $" rebuilt {a.Rebuilt}, oracle {b.Rebuilt}";
                if (a.InRebuildSet != b.InRebuildSet) return key + $" in rebuild set {a.InRebuildSet}, oracle {b.InRebuildSet}";
                if (!string.Equals(a.Content, b.Content, StringComparison.Ordinal))
                    return key + $" content {a.Content}, oracle {b.Content}";
            }
        }
        return null;
    }

    static (int X, int Z) KeepKey(int thread, int i) => (100000 + thread * 1000 + i, 3 * thread - i);
    static (int X, int Z) MissKey(int thread, int i) => (200000 + thread * 1000 + i, -7 * thread - i);
    static long Key(int chunkX, int chunkZ) => (long)chunkX << 32 | (uint)chunkZ;

    static FieldInfo Field(Type type, string name) => type.GetField(name, Any) ?? throw new MissingFieldException(type.FullName, name);

    static void Fill(object table, int chunkX, int chunkZ)
    {
        var type = table.GetType();
        var top = (int[])Field(type, "Top").GetValue(table);
        var depth = (int[])Field(type, "Depth").GetValue(table);
        var start = (int[])Field(type, "Start").GetValue(table);
        var length = (int[])Field(type, "Length").GetValue(table);
        var regionalAge = (byte[])Field(type, "RegionalAge").GetValue(table);
        var regionalEvaporite = (bool[])Field(type, "RegionalEvaporite").GetValue(table);
        var saltBasin = (bool[])Field(type, "SaltBasin").GetValue(table);
        var surface = (byte[])Field(type, "Surface").GetValue(table);
        ulong key = unchecked((ulong)Key(chunkX, chunkZ));
        for (int k = 0; k < 1024; k++)
        {
            int value = unchecked(chunkX * 31 + chunkZ * 17 + k) & int.MaxValue;
            top[k] = value % 300;
            depth[k] = value % 127;
            start[k] = value;
            length[k] = 1 + value % 7;
            regionalAge[k] = (byte)(key >> ((k & 7) * 8));
            regionalEvaporite[k] = (key & (1UL << (k & 63))) != 0;
            saltBasin[k] = (key & (1UL << ((k + 17) & 63))) != 0;
            surface[k] = (byte)(key >> (((k + 3) & 7) * 8));
        }
        // the segments are appended after the table's own count, as the ground pass's Record does: a table handed out without
        // its Reset (a pooled one with another key's segments left) then holds them, and its content differs from the oracle's
        int first = (int)Field(type, "Count").GetValue(table), segments = 1 + Math.Abs(chunkX + chunkZ) % 5, count = first + segments;
        var endField = Field(type, "End");
        var codeField = Field(type, "Code");
        var end = (int[])endField.GetValue(table);
        var code = (int[])codeField.GetValue(table);
        if (end.Length < count) { var grown = new int[Math.Max(8192, count)]; Array.Copy(end, grown, end.Length); endField.SetValue(table, end = grown); }
        if (code.Length < count) { var grown = new int[Math.Max(8192, count)]; Array.Copy(code, grown, code.Length); codeField.SetValue(table, code = grown); }
        for (int i = 0; i < segments; i++)
        {
            end[first + i] = 10 * (i + 1) + (chunkX & 7);
            code[first + i] = (chunkZ + i) & 15;
        }
        Field(type, "Count").SetValue(table, count);
    }

    static string Content(object table)
    {
        if (table == null) return "null";
        var type = table.GetType();
        var top = (int[])Field(type, "Top").GetValue(table);
        var depth = (int[])Field(type, "Depth").GetValue(table);
        var start = (int[])Field(type, "Start").GetValue(table);
        var length = (int[])Field(type, "Length").GetValue(table);
        var regionalAge = (byte[])Field(type, "RegionalAge").GetValue(table);
        var regionalEvaporite = (bool[])Field(type, "RegionalEvaporite").GetValue(table);
        var saltBasin = (bool[])Field(type, "SaltBasin").GetValue(table);
        var surface = (byte[])Field(type, "Surface").GetValue(table);
        int count = (int)Field(type, "Count").GetValue(table);
        var end = (int[])Field(type, "End").GetValue(table);
        var code = (int[])Field(type, "Code").GetValue(table);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        for (int k = 0; k < 1024; k++)
        {
            writer.Write(top[k]);
            writer.Write(depth[k]);
            writer.Write(start[k]);
            writer.Write(length[k]);
            writer.Write(regionalAge[k]);
            writer.Write(regionalEvaporite[k]);
            writer.Write(saltBasin[k]);
            writer.Write(surface[k]);
        }
        writer.Write(count);
        for (int i = 0; i < count; i++) writer.Write(end[i]);
        for (int i = 0; i < count; i++) writer.Write(code[i]);
        writer.Flush();
        return Convert.ToHexString(SHA256.HashData(stream.ToArray()));
    }

    static string Describe(Exception e)
    {
        if (e is TargetInvocationException invocation && invocation.InnerException != null) e = invocation.InnerException;
        return (e.GetType().FullName + ": " + e.Message).Replace("\r", " ").Replace("\n", " ");
    }
}
