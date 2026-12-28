using System;
using System.Collections.Generic;
using static EarthMap.Core.TerrainColumns;
using Column = EarthMap.Core.TerrainModel.Column;

namespace EarthMap.Core
{
    /// <summary>
    /// River settling rules: recompute ramps, taper them to nearby drops, mark upper edges, raise lake and waterfall
    /// banks, and classify rapids using Hydrology's window and the river's rapids reaches. Hydrology recognises natural
    /// river water through Earth's query, so no sills are needed. Without rivers, only basic ramps and banks apply.
    /// </summary>
    public readonly struct SettleRules
    {
        /// <summary>Enables the river-specific settling rules.</summary>
        public readonly bool Rivers;

        public SettleRules(bool rivers) { Rivers = rivers; }
    }

    /// <summary>
    /// Settles ramps, banks and rapids after the terrain model builds columns: a pure
    /// function of the columns, no model state. Per-thread scratch space, so it allocates nothing once warm.
    /// </summary>
    public static class RiverSettling
    {
        // Ramp levels 6..1 as RiverNetwork.RampLength; a fall of 2 or more is a waterfall; even ramps span 7 columns in 8
        // eighths (pool layout 10); hydrology's rapids window (6 steps, drop 2).
        const int RampLevels = 6, FallMinDrop = 2, EvenRampSpan = 7, RapidReach = 6, RapidDrop = 2;
        const double EvenRampScale = 8.0;
        /// <summary>
        /// Settles the water of an area of columns (row-major, w x h) the way VS's own liquid spreading would: where a
        /// column's fresh water is a block lower than a neighbour's, flowing water spreads over it from there (height 6,
        /// one less per block), and dry land right next to river water is raised to hold it in. Callers must pass a margin
        /// of at least 8 columns around those they use, because edge columns may miss sources outside the area.
        /// With rules.Rivers, banks beside lake water and waterfall curtains are raised to contain them.
        /// </summary>
        public static void Settle(Column[] cols, int w, int h, in SettleRules rules)
        {
            bool rivers = rules.Rivers;
            int n0 = w * h;
            if (settleScratch == null || settleScratch.Length < 3 * n0) settleScratch = new int[3 * n0];
            Array.Clear(settleScratch, 0, 3 * n0);
            var scratch = moreScratch ??= new Scratch();
            var level = new Span<int>(settleScratch, 0, n0);
            var from = new Span<int>(settleScratch, n0, n0);
            var fall = new Span<int>(settleScratch, 2 * n0, n0);
            Span<int> nb = stackalloc int[4];
            int Neighbours(int k, Span<int> o)
            {
                int x = k % w, z = k / w, n = 0;
                if (x > 0) o[n++] = k - 1;
                if (x < w - 1) o[n++] = k + 1;
                if (z > 0) o[n++] = k - w;
                if (z < h - 1) o[n++] = k + w;
                return n;
            }
            // Use one column per ramp height, as vanilla's liquid updates expect even across wide or diagonal rivers.
            if (rivers)
                for (int k = 0; k < cols.Length; k++)
                    if (cols[k].Water == WaterLake) cols[k].Ramp = 0;
            for (int k = 0; k < cols.Length; k++)
            {
                ref var c = ref cols[k];
                if (c.Water != WaterLake || c.WaterTop < 0) continue;
                int n = Neighbours(k, nb);
                for (int i = 0; i < n; i++)
                {
                    ref var d = ref cols[nb[i]];
                    if (d.Water == WaterNone || d.WaterTop <= c.WaterTop) continue;
                    // A waterfall can cross a cliff whose upper bed lies above this pool.
                    if (d.WaterTop - c.WaterTop >= FallMinDrop)
                    {
                        fall[k] = Math.Max(fall[k], d.WaterTop - c.WaterTop);
                        level[k] = RampLevels;
                        from[k] = nb[i];
                        continue;
                    }
                    // A one-block step needs an open side from the upper water.
                    if (d.Top > c.WaterTop) continue;
                    level[k] = RampLevels;
                    from[k] = nb[i];
                }
            }
            for (int l = RampLevels; l > 1; l--)
            {
                for (int k = 0; k < cols.Length; k++)
                {
                    if (level[k] != l) continue;
                    int n = Neighbours(k, nb);
                    for (int i = 0; i < n; i++)
                    {
                        int m = nb[i];
                        if (cols[m].Water != WaterLake || cols[m].WaterTop != cols[k].WaterTop || level[m] >= l - 1) continue;
                        level[m] = l - 1;
                        from[m] = k;
                    }
                }
            }
            // Taper a ramp to a nearby lower step so converging steps meet without a vertical face or spill.
            if (rivers)
            {
                var down = Grow(ref scratch.Down, n0);
                Array.Fill(down, int.MaxValue, 0, n0);
                var q = scratch.Queue;
                q.Clear();
                for (int k = 0; k < n0; k++)
                {
                    if (level[k] == 0 || fall[k] > 0) continue;
                    int n = Neighbours(k, nb);
                    for (int i = 0; i < n; i++)
                    {
                        ref var d = ref cols[nb[i]];
                        if (d.Water == WaterNone || d.WaterTop >= cols[k].WaterTop) continue;
                        down[k] = 0;
                        q.Enqueue(k);
                        break;
                    }
                }
                while (q.Count > 0)
                {
                    int k = q.Dequeue();
                    int n = Neighbours(k, nb);
                    for (int i = 0; i < n; i++)
                    {
                        int m = nb[i];
                        if (level[m] == 0 || fall[m] > 0 || cols[m].WaterTop != cols[k].WaterTop || down[m] <= down[k] + 1) continue;
                        down[m] = down[k] + 1;
                        q.Enqueue(m);
                    }
                }
                for (int k = 0; k < n0; k++)
                {
                    if (level[k] == 0 || down[k] == int.MaxValue) continue;
                    int up = EvenRampSpan - level[k], gap = up + down[k];
                    if (gap >= EvenRampSpan) continue;
                    level[k] = Math.Clamp((int)Math.Round(EvenRampSpan - EvenRampScale * up / gap), 0, level[k]);
                }
            }
            for (int k = 0; k < cols.Length; k++)
            {
                if (fall[k] > 0) cols[k].Fall = (byte)Math.Min(fall[k], 250);
                if (level[k] <= cols[k].Ramp) continue;
                ref var c = ref cols[k];
                c.Ramp = (byte)level[k];
                if (!c.River || (c.FlowX == 0 && c.FlowZ == 0))
                {
                    int f = from[k];
                    c.FlowX = k % w - f % w;
                    c.FlowZ = k / w - f / w;
                }
            }
            // Mark upper edges so source placement can distinguish steps, chutes and waterfall lips.
            if (rivers)
            {
                for (int k = 0; k < cols.Length; k++)
                {
                    ref var c = ref cols[k];
                    // fresh water, or salt lakes beside each other (the vessels fill either, never across liquids)
                    if ((c.Water != WaterLake && c.Water != WaterSaltLake) || c.WaterTop < 0) continue;
                    int n = Neighbours(k, nb);
                    for (int i = 0; i < n; i++)
                    {
                        int m = nb[i];
                        ref var d = ref cols[m];
                        if (d.Water != c.Water || d.WaterTop <= c.WaterTop) continue;
                        int up = d.WaterTop - c.WaterTop;
                        if (up == 1)
                        {
                            if (level[k] == RampLevels && d.Edge != EdgeLip) d.Edge = Math.Max(d.Edge, c.Rapid ? EdgeChute : EdgeStep);
                        }
                        else if (fall[k] > 0)
                        {
                            d.Edge = EdgeLip;
                            d.EdgeDepth = (byte)Math.Max(d.EdgeDepth, Math.Min(up, 250));
                        }
                        else continue;
                        // a lake's edge has no flow of its own: toward the drop
                        if (!d.River && d.FlowX == 0 && d.FlowZ == 0)
                        {
                            d.FlowX = k % w - m % w;
                            d.FlowZ = k / w - m / w;
                        }
                    }
                }
            }
            // Banks must contain the full water surface, including ramps and waterfall curtains.
            for (int k = 0; k < cols.Length; k++)
            {
                ref var c = ref cols[k];
                if (c.Water != WaterNone) continue;
                int need = int.MinValue;
                int n = Neighbours(k, nb);
                for (int i = 0; i < n; i++)
                {
                    ref var d = ref cols[nb[i]];
                    if (d.Water == WaterNone || (!d.River && d.Ramp == 0 && !(rivers && d.Water != WaterSea))) continue;
                    need = Math.Max(need, d.WaterTop + Math.Max(d.Ramp > 0 ? 1 : 0, rivers ? d.Fall : 0));
                }
                if (need > c.Top) c.Top = need;
            }
            // Classify rapids after raising banks: Hydrology's window reads their final heights.
            if (rivers)
            {
                var rapidOf = Grow(ref scratch.RapidOf, n0);
                var stamp = Grow(ref scratch.Stamp, n0);
                var queue = scratch.Edges;
                Array.Clear(rapidOf, 0, n0);
                Array.Clear(stamp, 0, n0);
                queue.Clear();
                // per upper edge: 1 an edge of some step, 2 rapid for at least one of its lower pools (whatever the order)
                var edgeOf = Grow(ref scratch.EdgeOf, n0);
                Array.Clear(edgeOf, 0, n0);
                int pass = 0;
                for (int k = 0; k < cols.Length; k++)
                {
                    ref var c = ref cols[k];
                    if (c.Water != WaterLake || c.WaterTop < 0 || level[k] != RampLevels) continue;
                    if (fall[k] > 0) rapidOf[k] = true;
                    int n = Neighbours(k, nb);
                    for (int i = 0; i < n; i++)
                    {
                        int m = nb[i];
                        ref var d = ref cols[m];
                        if (d.Water != WaterLake || d.WaterTop != c.WaterTop + 1) continue;
                        bool rapid = d.RapidsReach || EdgeRapid(cols, w, h, m, stamp, ref pass, queue);
                        if (rapid) rapidOf[k] = true;
                        edgeOf[m] = Math.Max(edgeOf[m], rapid ? (byte)2 : (byte)1);
                    }
                }
                for (int m = 0; m < cols.Length; m++)
                    if (edgeOf[m] > 0 && cols[m].Edge != EdgeLip) cols[m].Edge = edgeOf[m] == 2 ? EdgeChute : EdgeStep;
                // the ramp cells, highest first, take their seed's answer
                for (int l = RampLevels - 1; l >= 1; l--)
                    for (int k = 0; k < cols.Length; k++)
                    {
                        if (level[k] != l || from[k] < 0 || from[k] >= cols.Length) continue;
                        rapidOf[k] = rapidOf[from[k]];
                        // Hydrology spreads rapids from any feeding cell, not just the settling's seed.
                        if (!rapidOf[k])
                        {
                            int n2 = Neighbours(k, nb);
                            for (int i = 0; i < n2; i++)
                                if (level[nb[i]] == l + 1 && cols[nb[i]].WaterTop == cols[k].WaterTop && rapidOf[nb[i]]) { rapidOf[k] = true; break; }
                        }
                    }
                for (int k = 0; k < cols.Length; k++)
                {
                    ref var c = ref cols[k];
                    if (c.Water == WaterLake && c.Ramp > 0 && fall[k] == 0) c.Rapid = rapidOf[k];
                }
            }
        }

        /// <summary>
        /// Hydrology's rapids window at the upper edge k of a 1-block step on settled columns: water falls 2 or more within
        /// 6 column steps. Downstream, a breadth-first
        /// search over 4-neighbours up to 6 steps records where water from the edge lands at each distance (a water top, or
        /// one above a dry bed, where it stops); upstream, up to 5 steps through water that reaches the current level, the
        /// highest surface (a ramp counts one higher). Rapid when an upstream surface within i steps is 2 or more above a
        /// landing within j steps, i + j &lt;= 6, j &gt;= 1. stamp/pass/queue are scratch space shared by the calls.
        /// </summary>
        static bool EdgeRapid(Column[] cols, int w, int h, int k, int[] stamp, ref int pass, List<int> queue, int reach = RapidReach, int drop = RapidDrop)
        {
            int y0 = cols[k].WaterTop;
            bool Water(int m) => cols[m].Water != WaterNone;
            Span<int> nbs = stackalloc int[4];
            int Nb(int m, Span<int> o)
            {
                int x = m % w, z = m / w, n = 0;
                if (z > 0) o[n++] = m - w;
                if (x < w - 1) o[n++] = m + 1;
                if (z < h - 1) o[n++] = m + w;
                if (x > 0) o[n++] = m - 1;
                return n;
            }
            Span<int> down = stackalloc int[reach + 1];
            down.Fill(int.MaxValue);
            int mark = ++pass;
            stamp[k] = mark;
            // queue entries: column, level, wet (0/1), distance, packed 4 ints per entry
            queue.Clear();
            int cnt = Nb(k, nbs);
            for (int i = 0; i < cnt; i++)
            {
                int n = nbs[i];
                if (cols[n].Top >= y0) continue;                          // a bank: no open side
                if (Water(n) && cols[n].WaterTop >= y0) continue;         // a source beside it
                stamp[n] = mark;
                if (Water(n)) { queue.Add(n); queue.Add(cols[n].WaterTop); queue.Add(1); queue.Add(1); }
                else { queue.Add(n); queue.Add(cols[n].Top + 1); queue.Add(cols[n].Top + 1 == y0 ? 1 : 0); queue.Add(1); }
            }
            if (queue.Count == 0) return false;
            for (int head = 0; head < queue.Count; head += 4)
            {
                int m = queue[head], lvl = queue[head + 1], dist = queue[head + 3];
                bool wet = queue[head + 2] != 0;
                down[dist] = Math.Min(down[dist], lvl);
                if (dist == reach || !wet) continue;
                cnt = Nb(m, nbs);
                for (int i = 0; i < cnt; i++)
                {
                    int n = nbs[i];
                    if (stamp[n] == mark || cols[n].Top >= lvl) continue;
                    stamp[n] = mark;
                    queue.Add(n);
                    if (Water(n) && cols[n].WaterTop >= lvl) { queue.Add(lvl); queue.Add(1); }
                    else if (Water(n)) { queue.Add(cols[n].WaterTop); queue.Add(1); }
                    else { queue.Add(cols[n].Top + 1); queue.Add(cols[n].Top + 1 == lvl ? 1 : 0); }
                    queue.Add(dist + 1);
                }
            }
            for (int d = 2; d <= reach; d++) down[d] = Math.Min(down[d], down[d - 1]);
            if (y0 - down[1] >= drop) return true;

            Span<int> up = stackalloc int[reach];
            up.Fill(y0);
            mark = ++pass;
            stamp[k] = mark;
            queue.Clear();
            queue.Add(k); queue.Add(y0); queue.Add(0);
            for (int head = 0; head < queue.Count; head += 3)
            {
                int m = queue[head], lvl = queue[head + 1], dist = queue[head + 2];
                up[dist] = Math.Max(up[dist], lvl);
                if (dist == reach - 1) continue;
                cnt = Nb(m, nbs);
                for (int i = 0; i < cnt; i++)
                {
                    int n = nbs[i];
                    if (stamp[n] == mark || !Water(n)) continue;
                    int bottom = cols[n].Top + 1, surface = cols[n].WaterTop + (cols[n].Ramp > 0 ? 1 : 0);
                    if (surface < lvl || bottom > lvl + drop) continue;
                    stamp[n] = mark;
                    queue.Add(n); queue.Add(surface); queue.Add(dist + 1);
                }
            }
            for (int d = 1; d < reach; d++) up[d] = Math.Max(up[d], up[d - 1]);
            for (int i = 0; i < reach; i++)
                for (int j = 1; i + j <= reach; j++)
                    if (up[i] - down[j] >= drop) return true;
            return false;
        }

        // Clear reused scratch on each call so results do not depend on earlier chunks.
        [ThreadStatic] static int[] settleScratch;
        [ThreadStatic] static Scratch moreScratch;

        sealed class Scratch
        {
            public int[] Down, Stamp;
            public bool[] RapidOf;
            public byte[] EdgeOf;
            public readonly Queue<int> Queue = new();
            public readonly List<int> Edges = new();
        }

        /// <summary>The array, grown to at least n (not cleared).</summary>
        static T[] Grow<T>(ref T[] a, int n) => a != null && a.Length >= n ? a : a = new T[n];
    }
}
