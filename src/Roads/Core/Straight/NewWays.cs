using System;
using System.Collections.Generic;

namespace EarthMap.Core
{
    /// <summary>Draws the ways <see cref="RoadsToFeet"/> found: one road from a foot until they part, pulled straight, with one
    /// height at every place they meet.</summary>
    sealed class NewWays
    {
        // A place where ways part or meet their old road; the way that ends here comes from the parent.
        sealed class Node
        {
            public Node Parent;
            public List<(int X, int Z)> Columns;
            public List<(double X, double Z)> Line;
            public (double X, double Z) Point;
            public RoadRules.Way Way;
            public bool Joins;
            public int Climb, Y, Least, Most;
        }

        readonly PlanWindow w;
        readonly RoadData data;
        readonly RoadRules rules;
        readonly BridgeFeet feet;

        public NewWays(PlanWindow w, RoadData data, RoadRules rules, BridgeFeet feet) => (this.w, this.data, this.rules, this.feet) = (w, data, rules, feet);

        /// <summary>The bridge's own stretch, the two landings and every way; null where one would be steeper than stairs.</summary>
        public List<BridgePlan.NewWay> Draw(IReadOnlyList<RoadsToFeet.Led> led, RoadRules.Way ownWay)
        {
            var ways = new List<BridgePlan.NewWay> { new(ownWay, new[] { feet.Foot[0], feet.Foot[1] }, null) };
            for (int s = 0; s < 2; s++)
            {
                var nodes = SharedStart(led, s, ownWay);
                if (!Heights(nodes, feet.Y[s])) return null;
                ways.Add(Level(nodes[0].Way, feet.Foot[s], feet.Landing[s], feet.Y[s]));
                for (int i = 1; i < nodes.Count; i++)
                    if (nodes[i].Line.Count > 1) ways.Add(new(nodes[i].Way, nodes[i].Line, WayHeights.Of(w, rules, nodes[i].Line, nodes[i].Parent.Y, nodes[i].Y)));
            }
            return ways;
        }

        static BridgePlan.NewWay Level(RoadRules.Way way, (double X, double Z) a, (double X, double Z) b, int y)
        {
            var line = new[] { a, b };
            var h = new short[RoadCourses.StationsAlong(line, null).Count];
            Array.Fill(h, (short)y);
            return new(way, line, h);
        }

        /// <summary>The ways from one foot as one road until they part, the greatest road's first: the landing's end, then every
        /// place where ways part or meet their old road, each after its parent.</summary>
        List<Node> SharedStart(IReadOnlyList<RoadsToFeet.Led> led, int s, RoadRules.Way ownWay)
        {
            var here = new List<RoadsToFeet.Led>();
            foreach (var l in led) if (l.Foot == s) here.Add(l);
            here.Sort((a, b) =>
            {
                int by = data.Roads[a.Line.Road].Rank.CompareTo(data.Roads[b.Line.Road].Rank);
                if (by == 0) by = b.Line.Way.Width.CompareTo(a.Line.Way.Width);
                if (by == 0) by = a.Line.Road.CompareTo(b.Line.Road);
                return by != 0 ? by : a.Join.CompareTo(b.Join);
            });
            var root = new Node { Point = feet.Landing[s], Way = here.Count > 0 ? here[0].Line.Way : ownWay, Columns = new() { feet.LandingColumn[s] } };
            var nodes = new List<Node> { root };
            // where each column of the ways so far lies: the node its way ends at, and its place on that way
            var on = new Dictionary<(int X, int Z), (Node Way, int At)> { [feet.LandingColumn[s]] = (root, 0) };
            foreach (var l in here)
            {
                var join = l.Line.At(l.Join);
                var columns = feet.From[s].To((int)Math.Floor(join.X), (int)Math.Floor(join.Z));
                int shared = columns.Count - 1;
                while (!on.ContainsKey(columns[shared])) shared--;
                Put(new Node { Parent = PartAt(on[columns[shared]]), Point = join, Joins = true, Way = l.Line.Way, Columns = columns.GetRange(shared, columns.Count - shared) });
            }
            var ordered = new List<Node> { root };
            for (int i = 0; i < ordered.Count; i++) ordered.AddRange(nodes.FindAll(n => n.Parent == ordered[i]));
            foreach (var n in ordered)
                if (n.Parent != null) Take(n, Straightened(n));
            return ordered;

            void Put(Node n)
            {
                nodes.Add(n);
                for (int i = 1; i < n.Columns.Count; i++) on[n.Columns[i]] = (n, i);
            }
            Node PartAt((Node Way, int At) place)
            {
                var (n, i) = place;
                if (n == root || i == n.Columns.Count - 1) return n;
                var c = n.Columns[i];
                var part = new Node { Parent = n.Parent, Point = (c.X + 0.5, c.Z + 0.5), Way = n.Way, Columns = n.Columns.GetRange(0, i + 1) };
                n.Parent = part;
                n.Columns = n.Columns.GetRange(i, n.Columns.Count - i);
                Put(part);
                for (int k = 1; k < n.Columns.Count; k++) on[n.Columns[k]] = (n, k);
                return part;
            }
        }

        static void Take(Node n, List<(double X, double Z)> line)
        {
            n.Line = line;
            n.Climb = WayHeights.Climb(line);
        }

        // Gives every node a height the ways reach from the foot and from each old road, a block a block; false where they cannot.
        bool Heights(List<Node> nodes, int foot)
        {
            const int any = 1 << 20;
            for (bool found = false; ; found = true)
            {
                foreach (var n in nodes) (n.Least, n.Most) = n.Joins ? (w.Top(n.Point), w.Top(n.Point)) : (-any, any);
                for (int i = nodes.Count - 1; i > 0; i--)
                {
                    var (n, p) = (nodes[i], nodes[i].Parent);
                    (p.Least, p.Most) = (Math.Max(p.Least, n.Least - n.Climb), Math.Min(p.Most, n.Most + n.Climb));
                }
                if (nodes.TrueForAll(n => n.Least <= n.Most) && foot >= nodes[0].Least && foot <= nodes[0].Most) break;
                if (found) return false;
                // the way as it was found winds more and so climbs more
                for (int i = 1; i < nodes.Count; i++) Take(nodes[i], Found(nodes[i]));
            }
            nodes[0].Y = foot;
            for (int i = 1; i < nodes.Count; i++)
            {
                var (n, p) = (nodes[i], nodes[i].Parent);
                n.Y = Math.Clamp(w.Top(n.Point), Math.Max(n.Least, p.Y - n.Climb), Math.Min(n.Most, p.Y + n.Climb));
            }
            return true;
        }

        static List<(double X, double Z)> Found(Node n)
        {
            var p = new List<(double X, double Z)> { n.Parent.Point };
            for (int i = 1; i + 1 < n.Columns.Count; i++) p.Add((n.Columns[i].X + 0.5, n.Columns[i].Z + 0.5));
            if (RoadCourses.Dist(p[^1], n.Point) > RoadsToFeet.Hair) p.Add(n.Point);
            return p;
        }

        // Blocks of one straight stretch, and how far the ground may lie off its even climb: what a road cuts or fills unseen.
        const double LongestStraight = 40, MostCut = 2.5;
        // Blocks cut off a corner's legs, twice over, so that a road bends instead of turning.
        const double CornerCut = 3;

        // The way pulled straight where the land lets it, its corners cut.
        List<(double X, double Z)> Straightened(Node n)
        {
            var p = Found(n);
            var r = new List<(double X, double Z)> { p[0] };
            for (int i = 0; i < p.Count - 1;)
            {
                int best = i + 1;
                for (int j = p.Count - 1; j > i + 1; j--)
                    if (RoadCourses.Dist(p[i], p[j]) <= LongestStraight && Clear(p[i], p[j])) { best = j; break; }
                r.Add(p[best]);
                i = best;
            }
            for (int pass = 0; pass < 2 && r.Count > 2; pass++)
            {
                var c = new List<(double X, double Z)> { r[0] };
                for (int k = 1; k + 1 < r.Count; k++)
                {
                    var (a, b) = (Toward(r[k], r[k - 1]), Toward(r[k], r[k + 1]));
                    if (Clear(a, b)) { c.Add(a); c.Add(b); }
                    else c.Add(r[k]);
                }
                c.Add(r[^1]);
                r = c;
            }
            return r;
        }

        static (double X, double Z) Toward((double X, double Z) corner, (double X, double Z) to)
        {
            double len = RoadCourses.Dist(corner, to), f = len > 0 ? Math.Min(len / 3, CornerCut) / len : 0;
            return (corner.X + (to.X - corner.X) * f, corner.Z + (to.Z - corner.Z) * f);
        }

        // Whether a straight stretch keeps off water and the bridges, on ground a road can even out.
        bool Clear((double X, double Z) a, (double X, double Z) b)
        {
            int n = Math.Max(1, (int)Math.Ceiling(2 * RoadCourses.Dist(a, b))), ya = w.Top(a), yb = w.Top(b);
            for (int i = 0; i <= n; i++)
            {
                var p = (X: a.X + (b.X - a.X) * i / n, Z: a.Z + (b.Z - a.Z) * i / n);
                if (!w.TakesRoad((int)Math.Floor(p.X), (int)Math.Floor(p.Z), feet.Side + 1) || i > 0 && i < n && feet.Closed(p.X, p.Z)) return false;
                if (Math.Abs(w.Top(p) - (ya + (yb - ya) * (double)i / n)) > MostCut) return false;
            }
            return true;
        }
    }
}
