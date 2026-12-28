using System;

namespace EarthMap.Core
{
    /// <summary>
    /// River bend rules (EA-0483): how far a river may swing before it comes to another one. Each piece of a course gets half the
    /// way to the nearest other course, less both rivers' water: while every river keeps to its own half, two that run side by side
    /// never meet. A river's own loops are RiverBends.OwnLoops. A tributary's last stretch does not count for the river it joins,
    /// nor that river for it: the two are brought together there (RiverBends.JoinEnds).
    /// </summary>
    internal sealed class RiverRoom
    {
        /// <summary>The index's cells (blocks), and the land that stays between two rivers' banks.</summary>
        const double Cell = 64;
        public const double Between = 2;

        /// <summary>One course as the room is measured on it.</summary>
        public struct Course
        {
            /// <summary>The river it is part of (RiverBends' stem) and how far along that river it starts.</summary>
            public int River;
            public double Start;
            /// <summary>Its half width and the furthest it may be asked to swing (blocks).</summary>
            public double Half, Swing;
        }

        /// <summary>A piece: its middle, half its length and how far along its river that middle is.</summary>
        struct Piece
        {
            public float X, Z, Reach, Along;
            public int Course;
        }

        readonly double[][] x, z;
        readonly Course[] courses;
        /// <summary>Per river: the one it ends on (-1 none), the stretch before its end that is brought to it, and its length.</summary>
        readonly int[] endsOn;
        readonly double[] joins, length;
        readonly int[] firstPiece;
        readonly Piece[] pieces;
        /// <summary>The pieces of each cell, one run after the other in ids; cells share runs by their hash.</summary>
        readonly int[] runs, ids;
        readonly int mask;

        public RiverRoom(double[][] x, double[][] z, Course[] courses, int[] endsOn, double[] joins, double[] length, Func<double, double, bool> acrossSeam)
        {
            this.x = x; this.z = z; this.courses = courses; this.endsOn = endsOn; this.joins = joins; this.length = length;
            int n = courses.Length;
            firstPiece = new int[n + 1];
            for (int r = 0; r < n; r++) firstPiece[r + 1] = firstPiece[r] + (courses[r].River < 0 ? 0 : x[r].Length - 1);
            pieces = new Piece[firstPiece[n]];
            ParallelWork.For(n, r =>
            {
                double s = courses[r].Start;
                for (int i = firstPiece[r], k = 0; i < firstPiece[r + 1]; i++, k++)
                {
                    double dx = x[r][k + 1] - x[r][k], dz = z[r][k + 1] - z[r][k], len = Math.Sqrt(dx * dx + dz * dz);
                    bool seam = acrossSeam(x[r][k], x[r][k + 1]);
                    pieces[i] = new Piece { X = (float)(x[r][k] + 0.5 * dx), Z = (float)(z[r][k] + 0.5 * dz), Reach = seam ? -1 : (float)(0.5 * len), Along = (float)(s + (seam ? 0 : 0.5 * len)), Course = r };
                    if (!seam) s += len;
                }
            }, chunk: 1024);
            int size = 1024;
            while (size < pieces.Length / 2) size *= 2;
            mask = size - 1;
            runs = new int[size + 1];
            // counted, then filled from the back: a run's pieces come in descending order, which no answer depends on
            for (int i = 0; i < pieces.Length; i++) InCells(i, runs, null);
            int sum = 0;
            for (int h = 0; h <= size; h++) { sum += runs[h]; runs[h] = sum; }
            ids = new int[sum];
            for (int i = 0; i < pieces.Length; i++) InCells(i, runs, ids);
        }

        /// <summary>A piece counted in the cells it and its water reach, or (with ids) put into them.</summary>
        void InCells(int i, int[] runs, int[] ids)
        {
            if (!Cells(i, courses[pieces[i].Course].Half, out int x0, out int x1, out int z0, out int z1)) return;
            for (int gz = z0; gz <= z1; gz++)
                for (int gx = x0; gx <= x1; gx++)
                {
                    ref int run = ref runs[Hash(gx, gz)];
                    if (ids == null) run++; else ids[--run] = i;
                }
        }

        int Hash(int gx, int gz) => (int)((ulong)CellIndex.Key(gx, gz) * 0x9E3779B97F4A7C15UL >> 33) & mask;

        /// <summary>The cells a piece reaches with this much round it; false for a piece across the ring's seam.</summary>
        bool Cells(int piece, double round, out int x0, out int x1, out int z0, out int z1)
        {
            int r = pieces[piece].Course, k = piece - firstPiece[r];
            double ax = x[r][k], az = z[r][k], bx = x[r][k + 1], bz = z[r][k + 1];
            x0 = (int)Math.Floor((Math.Min(ax, bx) - round) / Cell); x1 = (int)Math.Floor((Math.Max(ax, bx) + round) / Cell);
            z0 = (int)Math.Floor((Math.Min(az, bz) - round) / Cell); z1 = (int)Math.Floor((Math.Max(az, bz) + round) / Cell);
            return pieces[piece].Reach >= 0;
        }

        /// <summary>Per piece of a course, how far (blocks) it may swing; null where nothing is near any of it.</summary>
        public float[] Of(int course)
        {
            ref readonly var c = ref courses[course];
            if (c.River < 0) return null;
            float[] room = null;
            for (int i = firstPiece[course]; i < firstPiece[course + 1]; i++)
            {
                double least = c.Swing;
                if (!Cells(i, c.Half + Between + 2 * c.Swing, out int x0, out int x1, out int z0, out int z1)) continue;
                ref readonly var p = ref pieces[i];
                for (int gz = z0; gz <= z1; gz++)
                    for (int gx = x0; gx <= x1; gx++)
                    {
                        int h = Hash(gx, gz);
                        for (int at = runs[h], end = runs[h + 1]; at < end; at++)
                        {
                            // (first the cheap question: can it be near enough to matter at all)
                            ref readonly var o = ref pieces[ids[at]];
                            double dx = o.X - p.X, dz = o.Z - p.Z, far = 2 * least + c.Half + courses[o.Course].Half + Between + p.Reach + o.Reach + 1;
                            if (dx * dx + dz * dz < far * far) least = Math.Min(least, ToPiece(c, i, ids[at]));
                        }
                    }
                if (least >= c.Swing) continue;
                if (room == null) { room = new float[firstPiece[course + 1] - firstPiece[course]]; Array.Fill(room, float.PositiveInfinity); }
                room[i - firstPiece[course]] = (float)Math.Max(0, least);
            }
            return room;
        }

        /// <summary>The room a piece has to another; infinite where that one doesn't count.</summary>
        double ToPiece(in Course c, int piece, int other)
        {
            int course = pieces[piece].Course, k = piece - firstPiece[course], r = pieces[other].Course, j = other - firstPiece[r];
            ref readonly var o = ref courses[r];
            if (o.River == c.River) return double.PositiveInfinity;
            double along = pieces[piece].Along, there = pieces[other].Along;
            if (endsOn[o.River] == c.River && there > length[o.River] - joins[o.River]) return double.PositiveInfinity;
            if (endsOn[c.River] == o.River && along > length[c.River] - joins[c.River]) return double.PositiveInfinity;
            double d = Distance(x[course][k], z[course][k], x[course][k + 1], z[course][k + 1], x[r][j], z[r][j], x[r][j + 1], z[r][j + 1]);
            return 0.5 * (d - c.Half - o.Half - Between);
        }

        /// <summary>The least distance between two pieces (0 where they cross).</summary>
        static double Distance(double ax, double az, double bx, double bz, double px, double pz, double qx, double qz)
        {
            double rx = bx - ax, rz = bz - az, sx = qx - px, sz = qz - pz, den = rx * sz - rz * sx;
            if (Math.Abs(den) > 1e-9)
            {
                double t = ((px - ax) * sz - (pz - az) * sx) / den, u = ((px - ax) * rz - (pz - az) * rx) / den;
                if (t >= 0 && t <= 1 && u >= 0 && u <= 1) return 0;
            }
            return Math.Sqrt(Math.Min(Math.Min(ToLine(ax, az, px, pz, qx, qz), ToLine(bx, bz, px, pz, qx, qz)), Math.Min(ToLine(px, pz, ax, az, bx, bz), ToLine(qx, qz, ax, az, bx, bz))));
        }

        static double ToLine(double x, double z, double ax, double az, double bx, double bz)
        {
            double dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz, t = l2 > 0 ? Math.Clamp(((x - ax) * dx + (z - az) * dz) / l2, 0, 1) : 0;
            double ex = x - ax - t * dx, ez = z - az - t * dz;
            return ex * ex + ez * ez;
        }
    }
}
