using System;

namespace EarthMap.Core
{
    /// <summary>
    /// What shape: an oval in all three directions that leans, whose edge goes in and out and which waves to its thin side, at
    /// least one block thick, its top perhaps worn away. Asked block by block, so that each chunk makes only its own part.
    /// </summary>
    public sealed class BodyShape
    {
        const int Along = 0, Across = 1, Down = 2;

        readonly double halfAlong, halfAcross, halfDown, reachAlong, reachAcross, reachDown, lean, uneven, bend;
        /// <summary>The side on which it is thinnest: it waves to that side.</summary>
        readonly int thin;
        readonly Waves edge, wave;
        /// <summary>The layers it fills, counted down from its middle, after its top has worn away.</summary>
        readonly int first, last;

        public int Layers => last - first + 1;
        /// <summary>Its farthest block from its middle, sideways.</summary>
        public double Reach => Math.Sqrt(reachAlong * reachAlong + reachAcross * reachAcross);

        /// <param name="shrink">Less than 1 for a body that alone would hold too much.</param>
        /// <param name="side">1 or -1: the side to which it leans.</param>
        internal BodyShape(RealOreKind.Size size, RealOreSettings form, double shrink, int side, Draws draws)
        {
            halfAlong = Math.Max(.5, size.Long.At(draws.Next()) * shrink / 2);
            halfAcross = Math.Max(.5, size.Broad.At(draws.Next()) * shrink / 2);
            halfDown = Math.Max(.5, size.Tall.At(draws.Next()) * shrink / 2);
            thin = halfDown <= halfAlong && halfDown <= halfAcross ? Down : halfAcross <= halfAlong ? Across : Along;
            lean = size.Lean * side; uneven = form.Uneven;
            bend = form.Bend * 2 * Math.Max(halfAlong, Math.Max(halfAcross, halfDown));
            (reachAlong, reachAcross, reachDown) = Reaches(halfAlong, halfAcross, halfDown, size.Lean, thin, uneven, bend);
            edge = new Waves(form.Waves, 3, ref draws); wave = new Waves(form.Waves, 2, ref draws);

            int top = -(int)reachDown, bottom = (int)reachDown;
            while (top < bottom && !AnyIn(top)) top++;
            while (bottom > top && !AnyIn(bottom)) bottom--;
            first = top + (int)((bottom - top + 1) * size.Worn); last = bottom;
        }

        static (double, double, double) Reaches(double a, double b, double c, double lean, int thin, double uneven, double bend)
        {
            a = a * (1 + uneven) + 1; b = b * (1 + uneven) + 1; c = c * (1 + uneven) + 1;
            b += lean * c;
            return thin == Along ? (a + bend, b, c) : thin == Across ? (a, b + bend, c) : (a, b, c + bend);
        }

        /// <summary>The farthest any body of this size can reach sideways.</summary>
        public static double MostReach(RealOreKind.Size size, RealOreSettings form)
        {
            double a = size.Long.To / 2, b = size.Broad.To / 2, c = size.Tall.To / 2, bend = form.Bend * 2 * Math.Max(a, Math.Max(b, c));
            var (along, across, _) = Reaches(a, b, c, size.Lean, Down, form.Uneven, 0);
            return Math.Sqrt((along + bend) * (along + bend) + (across + bend) * (across + bend));
        }

        /// <summary>Is this block part of the body? Blocks along it and across it from its middle, and layers below its top.</summary>
        public bool Holds(double along, double across, int layer) => layer >= 0 && layer < Layers && Inside(along, across, first + layer);

        bool Inside(double along, double across, double down)
        {
            double u = (along / reachAlong + 1) / 2, v = (across / reachAcross + 1) / 2, w = (down / reachDown + 1) / 2;
            if (u < 0 || u > 1 || v < 0 || v > 1 || w < 0 || w > 1) return false;
            across -= lean * down;
            double shift = 0;
            if (bend > 0) shift = bend * (thin == Down ? wave.At(u, v, 0) : thin == Across ? wave.At(u, w, 0) : wave.At(v, w, 0));
            double away = thin == Down ? (down -= shift) : thin == Across ? (across -= shift) : (along -= shift);
            bool filled = Math.Abs(away) <= .5;         // at least one block thick, so that a thin bed has no gaps
            double size = (filled && thin == Along ? 0 : along * along / (halfAlong * halfAlong)) + (filled && thin == Across ? 0 : across * across / (halfAcross * halfAcross))
                + (filled && thin == Down ? 0 : down * down / (halfDown * halfDown));
            if (size <= (1 - uneven) * (1 - uneven)) return true;
            if (size > (1 + uneven) * (1 + uneven)) return false;
            double at = 1 + uneven * edge.At(u, v, w);
            return size <= at * at;
        }

        bool AnyIn(int down)
        {
            int a = (int)reachAlong, b = (int)reachAcross, stepA = Math.Max(1, (int)(halfAlong / 8)), stepB = Math.Max(1, (int)(halfAcross / 4));
            for (int i = -a; i <= a; i += stepA)
                for (int j = -b; j <= b; j += stepB)
                    if (Inside(i, j, down)) return true;
            return false;
        }

        /// <summary>The blocks of the body, counted on a coarse grid.</summary>
        double Blocks()
        {
            const int Fineness = 10;
            int a = (int)reachAlong, b = (int)reachAcross, stepA = Math.Max(1, (int)(halfAlong / Fineness)), stepB = Math.Max(1, (int)(halfAcross / Fineness)), stepC = Math.Max(1, (int)(halfDown / Fineness));
            long n = 0;
            for (int c = first; c <= last; c += stepC)
                for (int i = -a; i <= a; i += stepA)
                    for (int j = -b; j <= b; j += stepB)
                        if (Inside(i, j, c)) n++;
            return (double)n * stepA * stepB * stepC;
        }

        /// <summary>The ore blocks a body of this size holds on average. Length, breadth and height are drawn apart, so the mean body is the
        /// one of middle size; only its edges are left to chance.</summary>
        public static double MeanBlocks(RealOreKind.Size size, RealOreSettings form)
        {
            const int Bodies = 16;
            const long Seed = 1318;
            static FromTo Only(double value) => new(value, value);
            var middle = size with { Long = Only(size.Long.Middle), Broad = Only(size.Broad.Middle), Tall = Only(size.Tall.Middle) };
            double sum = 0;
            for (int i = 0; i < Bodies; i++) sum += new BodyShape(middle, form, 1, 1, new Draws(Seed, i, 0, 0)).Blocks();
            return Math.Max(1, sum / Bodies * size.Filled);
        }

        /// <summary>Smooth noise over a box, about -1 to 1: so many waves to its length, and waves half as strong and twice as fine.</summary>
        sealed class Waves
        {
            const float Big = 2f / 3, Fine = 1f / 3;
            readonly int count, depth;
            readonly float[] big, fine;

            public Waves(int count, int sides, ref Draws draws)
            {
                this.count = count; depth = sides == 3 ? 1 : 0;
                big = Corners(count + 2, ref draws); fine = Corners(2 * count + 2, ref draws);
            }

            float[] Corners(int side, ref Draws draws)
            {
                var corners = new float[side * side * (depth == 1 ? side : 1)];
                for (int i = 0; i < corners.Length; i++) corners[i] = (float)(draws.Next() * 2 - 1);
                return corners;
            }

            public double At(double u, double v, double w) => Big * Between(big, count, u, v, w) + Fine * Between(fine, 2 * count, u, v, w);

            double Between(float[] corners, int n, double u, double v, double w)
            {
                int side = n + 2, i = (int)(u * n), j = (int)(v * n), k = (int)(w * n) * depth;
                double x = Smooth(u * n - i), y = Smooth(v * n - j);
                int at = (k * side + i) * side + j;
                double flat = Four(corners, at, side, x, y);
                return depth == 0 ? flat : flat + (Four(corners, at + side * side, side, x, y) - flat) * Smooth(w * n - k);
            }

            static double Four(float[] c, int at, int side, double x, double y)
            {
                double a = c[at] + (c[at + 1] - c[at]) * y, b = c[at + side] + (c[at + side + 1] - c[at + side]) * y;
                return a + (b - a) * x;
            }

            static double Smooth(double t) => t * t * (3 - 2 * t);
        }
    }
}
