using System;
using System.Collections.Generic;

namespace EarthMap.Core
{
    /// <summary>A new way's heights: the smoothed ground, at most a block up or down a block on, from one given height to
    /// another.</summary>
    static class WayHeights
    {
        /// <summary>The blocks a road may climb along a line: one for each new column.</summary>
        public static int Climb(IReadOnlyList<(double X, double Z)> points)
        {
            int climb = 0;
            foreach (int step in Steps(points, out _)) climb += step;
            return climb;
        }

        // How far each station may lie above or below the one before: a block, but where a line turns its two segments share a
        // column, which keeps one height.
        static int[] Steps(IReadOnlyList<(double X, double Z)> points, out List<(double X, double Z)> stations)
        {
            var segments = new List<(int A, int Base, int C0, int Count, int Dir, bool AlongZ)>();
            stations = RoadCourses.StationsAlong(points, segments);
            var steps = new int[stations.Count];
            Array.Fill(steps, 1);
            foreach (var s in segments) steps[s.Base] = 0;
            return steps;
        }

        /// <summary>One height a station; from and to must lie within the line's climb.</summary>
        public static short[] Of(PlanWindow w, RoadRules rules, IReadOnlyList<(double X, double Z)> points, int from, int to)
        {
            var steps = Steps(points, out var stations);
            int n = stations.Count;
            var ground = new int[n];
            var dry = new int[n];
            for (int i = 0; i < n; i++) { ground[i] = w.Top(stations[i]); dry[i] = -1; }
            var h = RoadCourses.Profile(ground, dry, new bool[n], rules.Smooth, rules.Flatten, rules.FordRun, rules.FordMaxDrop);
            int left = 0;
            foreach (int step in steps) left += step;
            h[0] = (short)from;
            for (int i = 1; i < n; i++)
            {
                int step = steps[i];
                left -= step;
                h[i] = (short)Math.Clamp(Math.Clamp(h[i], h[i - 1] - step, h[i - 1] + step), to - left, to + left);
            }
            return h;
        }
    }
}
