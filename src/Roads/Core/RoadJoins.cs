using System;
using System.Collections.Generic;

namespace EarthMap.Core
{
    /// <summary>The runs of a tile's roads in the order their heights are worked out (roads rules 5, EA-0356): a road that ends on
    /// another one's course waits for that one and then ends at its height, so that no step stands between them.</summary>
    sealed class RoadJoins
    {
        /// <summary>A stretch of road between two ends; StartY and EndY are heights a bridge's way or another road gives them, else
        /// -1, kept over the first LevelStart and LevelEnd blocks.</summary>
        public sealed record Run(List<(double X, double Z)> Points, List<bool> Fixed, RoadRules.Way Way, int StartY, int EndY, int LevelStart = 1, int LevelEnd = 1);

        // Blocks: over half the widest road, so that a road is still level where it comes out of the one it ends on.
        const int LevelAtJoin = 4;

        readonly List<Run> runs = new();

        public void Add(Run run) { if (run.Points.Count > 1) runs.Add(run); }

        /// <summary>Lays every run once. What lays them also gets where to note the heights of a run's inner points.</summary>
        public void LayAll(Action<Run, Dictionary<(double X, double Z), int>> lay)
        {
            var inner = new HashSet<(double X, double Z)>();
            foreach (var r in runs) for (int i = 1; i + 1 < r.Points.Count; i++) if (r.Fixed[i]) inner.Add(r.Points[i]);
            var heights = new Dictionary<(double X, double Z), int>();
            bool Waits(int y, (double X, double Z) end) => y < 0 && inner.Contains(end) && !heights.ContainsKey(end);
            bool stuck = false;
            for (var left = runs; left.Count > 0;)
            {
                var later = new List<Run>();
                foreach (var r in left)
                {
                    if (!stuck && (Waits(r.StartY, r.Points[0]) || Waits(r.EndY, r.Points[^1]))) { later.Add(r); continue; }
                    var run = r;
                    if (r.StartY < 0 && heights.TryGetValue(r.Points[0], out int start)) run = run with { StartY = start, LevelStart = LevelAtJoin };
                    if (r.EndY < 0 && heights.TryGetValue(r.Points[^1], out int end)) run = run with { EndY = end, LevelEnd = LevelAtJoin };
                    lay(run, heights);
                    stuck = false;
                }
                // roads that end on each other: the first of them takes the ground's height
                stuck = later.Count == left.Count;
                left = later;
            }
        }
    }
}
