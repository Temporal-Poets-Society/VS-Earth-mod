using System;
using System.Collections.Generic;

namespace EarthMap.Core
{
    /// <summary>One road's line through a plan's window, joined over the file's tile edges; places on it are blocks from its
    /// start.</summary>
    sealed class RoadLine
    {
        // Blocks: ends this near are one point of the file, whose own unit is 9 m (a block and a half at 1:5, less above).
        const double SamePoint = 0.02;
        // Blocks: a road this near touches another on the ground, as both are three wide. The file's coarser lines leave out
        // vertices, so a road need not run through the points others end at on it.
        const double SameJunction = 3;

        /// <summary>The stretch of one of the file's pieces this line runs along, From and To in blocks along the piece.</summary>
        struct Stretch
        {
            public int Tile, Piece;
            public double From, To, At;
            public bool Reversed;
        }

        public int Road, StartNode, EndNode;
        public RoadRules.Way Way;
        public readonly List<(double X, double Z)> Points = new();
        readonly List<Stretch> stretches = new();
        double[] along;

        /// <summary>Stretches earlier plans have taken off the road.</summary>
        public readonly List<(double From, double To)> Gone = new();
        /// <summary>Places where the road crosses at another bridge still to be planned.</summary>
        public readonly List<double> OtherBridges = new();

        public double Length => along[^1];
        public (double X, double Z) Start => Points[0];
        public (double X, double Z) End => Points[^1];

        /// <summary>Blocks along a piece at each of its vertices.</summary>
        public static double[] Along(RoadData.Piece p, EarthGeometry geo)
        {
            var a = new double[p.Lon.Length];
            double px = 0, pz = 0;
            for (int k = 0; k < a.Length; k++)
            {
                geo.FromGeo(p.Lat[k], p.Lon[k], out double x, out double z);
                if (k > 0) a[k] = a[k - 1] + RoadCourses.Dist((px, pz), (x, z));
                (px, pz) = (x, z);
            }
            return a;
        }

        /// <summary>The laid roads' lines through a window.</summary>
        public static List<RoadLine> In(PlanWindow w, RoadData data, RoadRules rules, EarthGeometry geo, int level)
        {
            var lines = new List<RoadLine>();
            int x1 = w.X0 + PlanWindow.Size, z1 = w.Z0 + PlanWindow.Size;
            foreach (int tile in RoadData.TilesIn(data, geo, w.X0, w.Z0, x1, z1, 0, true))
            {
                var pieces = data.Tile(tile);
                for (int i = 0; i < pieces.Length; i++)
                {
                    var p = pieces[i];
                    var way = rules.For(data.Roads[p.Road]);
                    if (way.Surface == RoadRules.None) continue;
                    var at = Along(p, geo);
                    RoadLine line = null;
                    geo.FromGeo(p.Lat[0], p.Lon[0], out double ax, out double az);
                    for (int k = 1; k < p.Lon.Length; k++)
                    {
                        geo.FromGeo(p.Lat[k], p.Lon[k], out double bx, out double bz);
                        bool here = !geo.AcrossSeam(ax, bx) && RoadData.Kept(p, k - 1, level)
                            && Math.Max(ax, bx) >= w.X0 && Math.Min(ax, bx) <= x1 && Math.Max(az, bz) >= w.Z0 && Math.Min(az, bz) <= z1;
                        if (!here) line = null;
                        else if (line == null)
                        {
                            line = new RoadLine { Road = p.Road, Way = way, StartNode = k == 1 ? p.StartNode : -1 };
                            line.Points.Add((ax, az));
                            line.stretches.Add(new Stretch { Tile = tile, Piece = i, From = at[k - 1] });
                            lines.Add(line);
                        }
                        if (here)
                        {
                            if (line.Points[^1] != (bx, bz)) line.Points.Add((bx, bz));
                            line.stretches[0] = line.stretches[0] with { To = at[k] };
                            line.EndNode = k == p.Lon.Length - 1 ? p.EndNode : -1;
                        }
                        (ax, az) = (bx, bz);
                    }
                }
            }
            lines.RemoveAll(l => l.Points.Count < 2);
            foreach (var l in lines) l.Measure();
            JoinOverTileEdges(lines);
            return lines;
        }

        // A road's pieces end without a node where the file's tile does.
        static void JoinOverTileEdges(List<RoadLine> lines)
        {
            for (bool joined = true; joined;)
            {
                joined = false;
                for (int i = 0; i < lines.Count && !joined; i++)
                    for (int j = 0; j < lines.Count && !joined; j++)
                    {
                        var (a, b) = (lines[i], lines[j]);
                        if (i == j || a.Road != b.Road || a.EndNode >= 0) continue;
                        if (b.EndNode < 0 && RoadCourses.Dist(a.End, b.End) <= SamePoint) b.Reverse();
                        if (b.StartNode >= 0 || RoadCourses.Dist(a.End, b.Start) > SamePoint) continue;
                        foreach (var s in b.stretches) a.stretches.Add(s with { At = s.At + a.Length });
                        for (int k = 1; k < b.Points.Count; k++) a.Points.Add(b.Points[k]);
                        a.EndNode = b.EndNode;
                        a.Measure();
                        lines.RemoveAt(j);
                        joined = true;
                    }
                // two pieces that both start at the tile's edge
                for (int i = 0; i < lines.Count && !joined; i++)
                    for (int j = i + 1; j < lines.Count && !joined; j++)
                        if (lines[i].Road == lines[j].Road && lines[i].StartNode < 0 && lines[j].StartNode < 0 && RoadCourses.Dist(lines[i].Start, lines[j].Start) <= SamePoint)
                        {
                            lines[i].Reverse();
                            joined = true;
                        }
            }
        }

        void Measure()
        {
            along = new double[Points.Count];
            for (int i = 1; i < along.Length; i++) along[i] = along[i - 1] + RoadCourses.Dist(Points[i - 1], Points[i]);
        }

        void Reverse()
        {
            double length = Length;
            Points.Reverse();
            for (int i = 0; i < stretches.Count; i++)
            {
                var s = stretches[i];
                stretches[i] = s with { At = length - s.At - (s.To - s.From), Reversed = !s.Reversed };
            }
            stretches.Reverse();
            (StartNode, EndNode) = (EndNode, StartNode);
            Measure();
        }

        public (double X, double Z) At(double t)
        {
            int i = 1;
            while (i < along.Length - 1 && along[i] < t) i++;
            double len = along[i] - along[i - 1], f = len > 0 ? Math.Clamp((t - along[i - 1]) / len, 0, 1) : 0;
            var (a, b) = (Points[i - 1], Points[i]);
            return (a.X + (b.X - a.X) * f, a.Z + (b.Z - a.Z) * f);
        }

        /// <summary>The place nearest a point, with its distance.</summary>
        public double Nearest((double X, double Z) p, out double distance)
        {
            double at = 0;
            distance = double.MaxValue;
            for (int i = 1; i < Points.Count; i++)
            {
                var (a, b) = (Points[i - 1], Points[i]);
                double dx = b.X - a.X, dz = b.Z - a.Z, n2 = dx * dx + dz * dz;
                double f = n2 > 0 ? Math.Clamp(((p.X - a.X) * dx + (p.Z - a.Z) * dz) / n2, 0, 1) : 0;
                double d = RoadCourses.Dist(p, (a.X + f * dx, a.Z + f * dz));
                if (d < distance) { distance = d; at = along[i - 1] + f * (along[i] - along[i - 1]); }
            }
            return at;
        }

        /// <summary>Whether the road runs through a point, as roads that meet do.</summary>
        public bool Meets((double X, double Z) p, out double at)
        {
            at = Nearest(p, out double d);
            return d < SameJunction;
        }

        /// <summary>The place on the line of a place on one of the file's pieces; -1 when the line does not run there.</summary>
        public double PlaceOf(int tile, int piece, double onPiece)
        {
            foreach (var s in stretches)
                if (s.Tile == tile && s.Piece == piece && onPiece >= s.From - SamePoint && onPiece <= s.To + SamePoint)
                    return s.At + (s.Reversed ? s.To - onPiece : onPiece - s.From);
            return -1;
        }

        /// <summary>Marks what an earlier plan took off one of the file's pieces, also a place alone where a way of it joins.</summary>
        public void TakeOff(BridgePlan.Cut cut)
        {
            foreach (var s in stretches)
            {
                double a = Math.Max(cut.From, s.From), b = Math.Min(cut.To, s.To);
                if (s.Tile != cut.Tile || s.Piece != cut.Piece || b < a) continue;
                Gone.Add(s.Reversed ? (s.At + s.To - b, s.At + s.To - a) : (s.At + a - s.From, s.At + b - s.From));
            }
        }

        /// <summary>The stretch from one place to another as stretches of the file's pieces, each end also as its place on this
        /// line.</summary>
        public IEnumerable<(int Tile, int Piece, double From, double To, double LineFrom, double LineTo)> OnPieces(double from, double to)
        {
            foreach (var s in stretches)
            {
                double end = s.At + s.To - s.From, a = Math.Max(from, s.At), b = Math.Min(to, end);
                // a place alone, where a way joins a road left whole, is on the stretch it starts in, or ends the last one
                if (from == to ? from < s.At || from > end || from == end && end < Length : b - a <= SamePoint) continue;
                if (s.Reversed) yield return (s.Tile, s.Piece, s.To - (b - s.At), s.To - (a - s.At), b, a);
                else yield return (s.Tile, s.Piece, s.From + (a - s.At), s.From + (b - s.At), a, b);
            }
        }
    }
}
