using System;
using System.Collections.Generic;

namespace EarthMap.Core
{
    /// <summary>The heights of a road along its stations: the smoothed ground, level over fords, a block a station at most.</summary>
    static class RoadProfile
    {
        // startY and endY are heights the ends must have, -1 for the ground's, over their first levelStart and levelEnd stations,
        // fewer where the road would then have no room to come down a block a station.
        public static short[] Of(int[] ground, int[] water, bool[] byBridge, int smooth, int flatten, double fordRun, int fordMaxDrop, int startY, int endY, int levelStart, int levelEnd)
        {
            int n = ground.Length;
            var known = new bool[n];
            for (int i = 0; i < n; i++) known[i] = water[i] <= ground[i];
            var g = new int[n];
            int prev = -1;
            for (int i = 0; i < n; i++)
            {
                if (!known[i]) continue;
                g[i] = ground[i];
                for (int k = prev + 1; k < i; k++) g[k] = prev < 0 ? ground[i] : (int)Math.Round(ground[prev] + (ground[i] - ground[prev]) * (double)(k - prev) / (i - prev));
                prev = i;
            }
            if (prev < 0) Array.Copy(ground, g, n);
            else for (int k = prev + 1; k < n; k++) g[k] = ground[prev];
            int startPin = g[0], endPin = g[n - 1];
            var m = new int[n];
            var w = new List<int>(2 * smooth + 1);
            for (int i = 0; i < n; i++)
            {
                w.Clear();
                for (int k = Math.Max(0, i - smooth); k <= Math.Min(n - 1, i + smooth); k++) w.Add(g[k]);
                w.Sort();
                m[i] = w[w.Count / 2];
            }
            int h = flatten / 2;
            if (h > 0)
            {
                m = Erode(Dilate(m, h), h);
                m = Dilate(Erode(m, h), h);
            }
            m[0] = startPin;
            m[n - 1] = endPin;
            var pinned = new bool[n];
            int spare = n - 1 - Math.Abs((startY >= 0 ? startY : m[0]) - (endY >= 0 ? endY : m[n - 1]));
            levelStart = Math.Clamp(levelStart, 1, Math.Max(1, spare + 1));
            levelEnd = Math.Clamp(levelEnd, 1, Math.Max(1, spare + 2 - levelStart));
            if (startY >= 0) for (int i = 0; i < Math.Max(1, Math.Min(levelStart, n / 2)); i++) { m[i] = startY; pinned[i] = true; }
            if (endY >= 0) for (int i = 0; i < Math.Max(1, Math.Min(levelEnd, n / 2)); i++) { m[n - 1 - i] = endY; pinned[n - 1 - i] = true; }
            for (int a = 0; a < n;)
            {
                if (known[a] || byBridge[a]) { a++; continue; }
                int b = a, level = water[a];
                while (b + 1 < n && !known[b + 1] && !byBridge[b + 1]) level = Math.Max(level, water[++b]);
                if ((a == 0 || m[a - 1] - level <= fordMaxDrop) && (b == n - 1 || m[b + 1] - level <= fordMaxDrop))
                {
                    for (int i = a; i <= b; i++) { m[i] = level; pinned[i] = true; }
                    for (int d = 1; a - d >= 0 && !pinned[a - d]; d++)
                    {
                        int cap = level + (int)(d / fordRun);
                        if (m[a - d] <= cap) break;
                        m[a - d] = cap;
                    }
                    for (int d = 1; b + d < n && !pinned[b + d]; d++)
                    {
                        int cap = level + (int)(d / fordRun);
                        if (m[b + d] <= cap) break;
                        m[b + d] = cap;
                    }
                }
                a = b + 1;
            }
            for (int i = 1; i < n - 1; i++) if (!pinned[i]) m[i] = Math.Clamp(m[i], m[i - 1] - 1, m[i - 1] + 1);
            for (int i = n - 2; i >= 0; i--) if (!pinned[i]) m[i] = Math.Clamp(m[i], m[i + 1] - 1, m[i + 1] + 1);
            var r = new short[n];
            for (int i = 0; i < n; i++) r[i] = (short)Math.Clamp(m[i], 0, short.MaxValue);
            return r;
        }

        static int[] Dilate(int[] a, int h)
        {
            var r = new int[a.Length];
            for (int i = 0; i < a.Length; i++)
            {
                int v = int.MinValue;
                for (int k = Math.Max(0, i - h); k <= Math.Min(a.Length - 1, i + h); k++) v = Math.Max(v, a[k]);
                r[i] = v;
            }
            return r;
        }

        static int[] Erode(int[] a, int h)
        {
            var r = new int[a.Length];
            for (int i = 0; i < a.Length; i++)
            {
                int v = int.MaxValue;
                for (int k = Math.Max(0, i - h); k <= Math.Min(a.Length - 1, i + h); k++) v = Math.Min(v, a[k]);
                r[i] = v;
            }
            return r;
        }
    }
}
