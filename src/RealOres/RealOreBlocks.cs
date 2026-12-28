using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using EarthMap.Core;
using Vintagestory.API.Common;

namespace EarthMap
{
    /// <summary>The game's blocks of each kind of deposit: for every rock it may replace, the ore of each grade and the rest of the body.</summary>
    sealed class RealOreBlocks
    {
        /// <summary>The blocks that one rock turns into, by grade: the ore, and the rest of the body (0 leaves the rock).</summary>
        internal sealed record InRock(int[] Ores, int[] Rests)
        {
            /// <param name="share">0 to 1: which grade, all equally common.</param>
            public int Grade(double share) => Math.Min(Ores.Length - 1, (int)(share * Ores.Length));
        }

        /// <summary>By block: the number of the rock it is, -1 for all other blocks.</summary>
        readonly short[] rockOf;
        readonly InRock[][] inRock;
        /// <summary>Kinds with hosts the game has no ore block for, for the log.</summary>
        public List<string> Missing { get; } = new();

        public RealOreBlocks(IWorldAccessor world, RealOreKind[] kinds)
        {
            rockOf = new short[world.Blocks.Count];
            Array.Fill(rockOf, (short)-1);
            var rocks = kinds.SelectMany(k => k.Hosts).Distinct().OrderBy(r => r, StringComparer.Ordinal).ToArray();
            for (short r = 0; r < rocks.Length; r++) if (IdOf(world, "game:rock-" + rocks[r]) is int id) rockOf[id] = r;
            inRock = kinds.Select(k => rocks.Select(r => k.Hosts.Contains(r) ? Find(world, k, r) : null).ToArray()).ToArray();
        }

        InRock Find(IWorldAccessor world, RealOreKind kind, string rock)
        {
            string Named(string block) => block.Replace("{rock}", rock);
            var grades = kind.Grades.Length == 0 ? new[] { "" } : kind.Grades;
            int? Graded(string block, string grade) => IdOf(world, Named(block).Replace("*", grade));
            var there = grades.Where(g => Graded(kind.Ore, g) != null).ToArray();       // the game has only the poorer grades in some rocks
            var rests = kind.Rest == null ? new int?[] { 0 } : grades.Select(g => Graded(kind.Rest, g)).Where(id => id != null).ToArray();
            if (there.Length > 0 && rests.Length > 0)
                return new InRock(there.Select(g => Graded(kind.Ore, g).Value).ToArray(), there.Select(g => kind.Rest == null ? 0 : Graded(kind.Rest, g) ?? rests[0].Value).ToArray());
            Missing.Add(kind.Name + " in " + rock);
            return null;
        }

        /// <summary>Has the game an ore block of this kind in any rock?</summary>
        public bool Has(int kind) => inRock[kind].Any(r => r != null);

        static int? IdOf(IWorldAccessor world, string code) => world.GetBlock(new AssetLocation(code)) is { Id: > 0 } block ? block.Id : null;

        /// <summary>What this block turns into where the kind lies; null when the kind may not replace it.</summary>
        public InRock Of(int kind, int block)
        {
            int rock = (uint)block < (uint)rockOf.Length ? rockOf[block] : -1;
            return rock < 0 ? null : inRock[kind][rock];
        }
    }

    /// <summary>The ground of this world, from its model: the same answer whether a chunk is there yet or not. Asked by whole blocks,
    /// as the column store holds them, and depth by depth: each thread keeps the column it asked last.</summary>
    sealed class RealOreGround : IRockBelow
    {
        readonly TerrainModel model;
        /// <summary>The rock block at x, z, this deep below the top.</summary>
        readonly System.Func<double, double, int, int, int> regionalRock;
        readonly RealOreBlocks blocks;
        public RealOreGround(TerrainModel model, System.Func<double, double, int, int, int> regionalRock, RealOreBlocks blocks)
        { this.model = model; this.regionalRock = regionalRock; this.blocks = blocks; }

        // by number, so that no thread keeps the ground of a closed world alive
        static long lastId;
        readonly long id = Interlocked.Increment(ref lastId);
        [ThreadStatic] static (long Of, int X, int Z, int Top, int Ice, bool IsLand) last;

        (long Of, int X, int Z, int Top, int Ice, bool IsLand) At(double x, double z)
        {
            int blockX = (int)Math.Floor(x), blockZ = (int)Math.Floor(z);
            if (last.Of == id && last.X == blockX && last.Z == blockZ) return last;
            var column = ColumnStore.Near(model, blockX, blockZ);
            return last = (id, blockX, blockZ, Math.Max(1, column.Top), (int)TerrainColumns.IceThickness(column), column.Water == 0 && !column.Gutter);
        }

        public bool IsLand(double x, double z) => At(x, z).IsLand;

        /// <summary>Blocks of an ice sheet on the ground here: every depth is counted from below them.</summary>
        public int IceOn(double x, double z) => At(x, z).Ice;

        /// <summary>How deep below the ground the rock floor begins, whose highest block is at this height.</summary>
        public int DepthOfFloor(double x, double z, int floorTop) => At(x, z) is var column ? column.Top - column.Ice - floorTop : 0;

        public bool IsRight(int kind, double x, double z, int depth)
        {
            var column = At(x, z);
            return blocks.Of(kind, regionalRock(column.X, column.Z, column.Ice + depth, column.Top)) != null;
        }
    }
}
