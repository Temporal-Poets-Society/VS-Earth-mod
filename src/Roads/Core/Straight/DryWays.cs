using System;
using System.Collections.Generic;

namespace EarthMap.Core
{
    /// <summary>The cheapest ways over dry land in a plan's window: from a bridge's foot to every column (the foot's first step
    /// given, turns of 45 degrees at most), or from a road to every column (any turn, so never dearer). Costs are in tenths of
    /// a block of road.</summary>
    sealed class DryWays
    {
        // What a way costs beside its length, in tenths of a block, so that it runs gently where the land lets it.
        public const int Block = 10;
        const int Straight = Block, Diagonal = 14, Turn = 20, BlockOfRise = 12, NearWater = 5;
        // Two blocks at once can be cut into a slope, at the price of a longer way; more is a cliff.
        const int MaxRise = 2, TwoBlocksAtOnce = 80;
        const int DearestStep = Diagonal + Turn + MaxRise * BlockOfRise + TwoBlocksAtOnce + NearWater;

        public const int Unreached = int.MaxValue;

        static readonly (int X, int Z)[] Headings = { (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, -1), (1, -1) };

        readonly PlanWindow w;
        // One state a column, or one for each heading into it.
        readonly int headings;
        readonly int[] cost;
        // The state each was reached from; only a search with headings is asked for its way.
        readonly int[] before;
        // Per column: 0 not asked, 1 free, 2 a column from too near water, 3 closed.
        readonly byte[] ground;
        readonly List<int>[] ring = new List<int>[DearestStep + 1];
        int clear, grown, waiting;
        // On foot rise counts for nothing.
        bool onFoot;
        Func<int, int, bool> closed;

        public DryWays(PlanWindow w, bool withHeadings)
        {
            this.w = w;
            headings = withHeadings ? Headings.Length : 1;
            cost = new int[PlanWindow.Size * PlanWindow.Size * headings];
            if (withHeadings) before = new int[cost.Length];
            ground = new byte[PlanWindow.Size * PlanWindow.Size];
            for (int i = 0; i < ring.Length; i++) ring[i] = new List<int>();
        }

        /// <summary>Empties the search; clear is how many columns from water a way keeps.</summary>
        void Begin(int clear, Func<int, int, bool> closed)
        {
            this.clear = clear;
            this.closed = closed;
            onFoot = false;
            Array.Fill(cost, Unreached);
            Array.Clear(ground);
            foreach (var r in ring) r.Clear();
            grown = waiting = 0;
        }

        public void FromFoot(int x, int z, int dx, int dz, int clear, Func<int, int, bool> closed)
        {
            Begin(clear, closed);
            Put(w.Index(x, z) * headings + Array.IndexOf(Headings, (dx, dz)), 0, -1);
        }

        /// <summary>From every given place at its own first cost, up to a cost.</summary>
        public void FromPlaces(IEnumerable<(int X, int Z, int Cost)> places, int clear, int upTo, bool onFoot = false)
        {
            Begin(clear, null);
            this.onFoot = onFoot;
            var sorted = new List<(int X, int Z, int Cost)>(places);
            sorted.Sort((a, b) => a.Cost != b.Cost ? a.Cost.CompareTo(b.Cost) : a.Z != b.Z ? a.Z.CompareTo(b.Z) : a.X.CompareTo(b.X));
            int next = 0;
            while (grown <= upTo && (next < sorted.Count || waiting > 0))
            {
                // places join the search as it reaches their cost
                while (next < sorted.Count && sorted[next].Cost <= grown + DearestStep - 1) { var p = sorted[next++]; if (w.In(p.X, p.Z)) Put(w.Index(p.X, p.Z), Math.Max(p.Cost, grown), -1); }
                Step();
            }
        }

        /// <summary>Goes on until every way up to this cost is known.</summary>
        public void Grow(int upTo) { while (grown < upTo && waiting > 0) Step(); if (waiting == 0) grown = Math.Max(grown, upTo); }

        void Put(int state, int c, int from)
        {
            if (c >= cost[state]) return;
            cost[state] = c;
            if (before != null) before[state] = from;
            ring[c % ring.Length].Add(state);
            waiting++;
        }

        // All states of the next tenth of a block, in the order they were found.
        void Step()
        {
            var now = ring[grown % ring.Length];
            for (int n = 0; n < now.Count; n++)
            {
                int state = now[n];
                waiting--;
                if (cost[state] != grown) continue;
                int i = state / headings, x = w.X0 + i % PlanWindow.Size, z = w.Z0 + i / PlanWindow.Size, top = w.Top(x, z);
                int heading = state % headings, turns = headings == 1 ? Headings.Length : 3;
                for (int t = 0; t < turns; t++)
                {
                    int to = headings == 1 ? t : (heading + t + Headings.Length - 1) % Headings.Length;
                    var (dx, dz) = Headings[to];
                    int nx = x + dx, nz = z + dz;
                    if (!w.In(nx, nz)) continue;
                    int g = Ground(nx, nz);
                    if (g == 3) continue;
                    int rise = Math.Abs(w.Top(nx, nz) - top);
                    int c = grown + (dx != 0 && dz != 0 ? Diagonal : Straight);
                    if (!onFoot)
                    {
                        if (rise > MaxRise) continue;
                        c += BlockOfRise * rise + (rise == MaxRise ? TwoBlocksAtOnce : 0) + (g == 2 ? NearWater : 0);
                    }
                    if (headings > 1 && to != heading) c += Turn;
                    Put(w.Index(nx, nz) * headings + (headings == 1 ? 0 : to), c, state);
                }
            }
            now.Clear();
            grown++;
        }

        int Ground(int x, int z)
        {
            int i = w.Index(x, z);
            if (ground[i] == 0)
                ground[i] = (byte)(closed?.Invoke(x, z) == true || !w.TakesRoad(x, z, clear) ? 3 : w.WetWithin(x, z, clear + 1) ? 2 : 1);
            return ground[i];
        }

        int Best(int x, int z)
        {
            int first = w.Index(x, z) * headings, best = first;
            for (int s = first + 1; s < first + headings; s++) if (cost[s] < cost[best]) best = s;
            return best;
        }

        public int CostTo(int x, int z) => w.In(x, z) ? cost[Best(x, z)] : Unreached;

        /// <summary>The least cost to a column or one beside it, for a place the search may not enter itself.</summary>
        public int CostBeside(int x, int z)
        {
            int least = Unreached;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++) least = Math.Min(least, CostTo(x + dx, z + dz));
            return least;
        }

        /// <summary>The way's direction where it ends at a column.</summary>
        public (int X, int Z) HeadingAt(int x, int z) => Headings[Best(x, z) % headings];

        /// <summary>The columns from the foot to this one, both included.</summary>
        public List<(int X, int Z)> To(int x, int z)
        {
            var way = new List<(int X, int Z)>();
            for (int s = Best(x, z); s >= 0; s = before[s])
            {
                int i = s / headings;
                way.Add((w.X0 + i % PlanWindow.Size, w.Z0 + i / PlanWindow.Size));
            }
            way.Reverse();
            return way;
        }
    }
}
