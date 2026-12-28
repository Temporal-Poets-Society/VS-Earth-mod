using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace EarthMap.Core
{
    /// <summary>Uses only keys and tables so ground-column storage builds without the game.</summary>
    public sealed class GroundHostColumns
    {
        /// <summary>Stores a chunk's column depths, segment codes, regional-rock flags and salt-basin flags.</summary>
        public sealed class Table
        {
            public int ChunkX, ChunkZ;
            public readonly int[] Top = new int[1024], Depth = new int[1024], Start = new int[1024], Length = new int[1024];
            public readonly byte[] RegionalAge = new byte[1024];
            public readonly bool[] RegionalEvaporite = new bool[1024], SaltBasin = new bool[1024];
            /// <summary>Surface rule index + 1, or 0 for none.</summary>
            public readonly byte[] Surface = new byte[1024];
            public int[] End = new int[8192], Code = new int[8192];
            public int Count;
            public bool Rebuilt;
            // Keep order determines which waiting table is evicted first.
            internal long Kept;
            internal void Reset(int chunkX, int chunkZ)
            {
                ChunkX = chunkX; ChunkZ = chunkZ; Count = 0; Rebuilt = false;
                Array.Fill(Top, -1); Array.Clear(Length); Array.Clear(Surface);
            }
            // Avoid retaining full 64 kB segment buffers in every waiting table.
            internal void Trim()
            {
                if (End.Length == Count) return;
                Array.Resize(ref End, Count);
                Array.Resize(ref Code, Count);
            }
        }
        const int MaxTables = 768;
        readonly ConcurrentDictionary<long, Table> tables = new();
        readonly ConcurrentBag<Table> pool = new();
        long keptCount;
        long tablesRebuilt;
        static long Key(int chunkX, int chunkZ) => (long)chunkX << 32 | (uint)chunkZ;

        public Table Begin(int chunkX, int chunkZ)
        {
            if (!pool.TryTake(out var t)) t = new Table();
            t.Reset(chunkX, chunkZ);
            return t;
        }

        /// <summary>Keeps a finished table until its chunk's deposit pass; the oldest go when too many wait (they are rebuilt).
        /// Dropped tables are left to the collector, not pooled: another thread may still be reading one. Nothing is kept per
        /// chunk once its table is released, so a long pregeneration does not grow the bookkeeping.</summary>
        public void Keep(Table t)
        {
            // before it is shared: no other thread reads it yet
            t.Trim();
            t.Kept = Interlocked.Increment(ref keptCount);
            tables[Key(t.ChunkX, t.ChunkZ)] = t;
            // only while the deposit pass lags far behind the ground pass: a scan of the waiting tables for the oldest
            for (int tries = 0; tables.Count > MaxTables && tries < 64; tries++)
            {
                KeyValuePair<long, Table> oldest = default;
                foreach (var p in tables) if (oldest.Value == null || p.Value.Kept < oldest.Value.Kept) oldest = p;
                if (oldest.Value == null) break;
                tables.TryRemove(oldest);   // that very table: a newer one under the same key stays
            }
        }

        public bool TryGet(int chunkX, int chunkZ, out Table t) => tables.TryGetValue(Key(chunkX, chunkZ), out t);

        public static Table Fresh(int chunkX, int chunkZ)
        {
            var t = new Table();
            t.Reset(chunkX, chunkZ);
            return t;
        }

        /// <summary>A missing table built by <paramref name="build"/> and kept as rebuilt (null when it builds none). Threads that miss
        /// one chunk at once build it once and get the same table (EA-0278); misses of other chunks don't wait.</summary>
        public Table Rebuild(int chunkX, int chunkZ, Func<Table, bool> build)
        {
            long key = Key(chunkX, chunkZ);
            var gate = rebuilding.GetOrAdd(key, _ => new object());
            try
            {
                lock (gate)
                {
                    if (TryGet(chunkX, chunkZ, out var kept)) return kept;
                    var t = Fresh(chunkX, chunkZ);
                    if (!build(t)) return null;
                    t.Rebuilt = true;
                    Interlocked.Increment(ref tablesRebuilt);
                    Keep(t);
                    return t;
                }
            }
            finally { rebuilding.TryRemove(new KeyValuePair<long, object>(key, gate)); }
        }
        readonly ConcurrentDictionary<long, object> rebuilding = new();

        /// <summary>Drops a chunk's layer table after the last pass that reads it (the layer pass, then the deposit catalogue's bodies)
        /// and only then gives it back to the pool: before that the Terrain thread's next <see cref="Begin"/> could take it and
        /// refill it for another chunk while this chunk's deposit thread still reads it.</summary>
        public void Release(int chunkX, int chunkZ)
        {
            if (tables.TryRemove(Key(chunkX, chunkZ), out var t) && pool.Count < 64) pool.Add(t);
        }

        public long RebuiltCount => Interlocked.Read(ref tablesRebuilt);

        public interface IRecorder
        {
            GroundHostColumns Store { get; }
            /// <summary>Ore layers 6 (EA-0294): the ground pass keeps the top and water it built each column on, for a rebuild.</summary>
            bool KeepsGroundInputs { get; }
            void Record(Table t, int k, int top, GroundColumn col, string era, string profile, double lat, double lon);
        }
    }
}
