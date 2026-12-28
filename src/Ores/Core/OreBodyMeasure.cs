using System;

namespace EarthMap.Core
{
    /// <summary>A catalogue body's shape in numbers, for <see cref="OreDepositPlan"/>: where it is in a column, how much it holds,
    /// how its vein sheets lean, and ore rules 6's sampling budgets (fix window F1). Pure functions of the body and the curve.</summary>
    public static class OreBodyMeasure
    {
        const double SteepDip = 1.55;
        /// <summary>Rules 6 (EA-0267): a flatter catalogue dip leans as this one.</summary>
        const double MinimumSheetDip = 5 * Math.PI / 180;
        /// <summary>Rules 6: the fewest points across either axis of a sampled envelope.</summary>
        const int SampledMinimumAcross = 16;
        const int EnvelopeGrid = 64;

        /// <summary>How far the body reaches from its centre (m).</summary>
        public static double Reach(OreDepositPlan.Body b) => b.D.Shape == OreDepositCatalog.Shape.Lens
            ? Math.Max(b.A, b.B * Math.Abs(Math.Cos(b.Dip)) + b.HalfThick * Math.Abs(Math.Sin(b.Dip)) + 1)
            : Math.Max(b.A, b.B);

        /// <summary>The body's depth interval (m below the surface) at a horizontal offset (m, world x and z), false outside.</summary>
        public static bool ColumnMetres(OreDepositPlan.Body b, double dx, double dz, out double top, out double bottom)
        {
            top = bottom = 0;
            double u = dx * b.Sx + dz * b.Sz, w = dx * -b.Sz + dz * b.Sx;   // across strike: strike turned 90° clockwise (the dip side)
            if (b.D.Shape == OreDepositCatalog.Shape.Lens)
            {
                double sin = Math.Sin(b.Dip), cos = Math.Cos(b.Dip), c2 = b.B * b.B, e2 = b.HalfThick * b.HalfThick;
                double qa = sin * sin / c2 + cos * cos / e2;
                double qb = 2 * w * (cos * sin / c2 - sin * cos / e2);
                double qc = u * u / (b.A * b.A) + w * w * (cos * cos / c2 + sin * sin / e2) - 1;
                double disc = qb * qb - 4 * qa * qc;
                if (disc <= 0) return false;
                double r = Math.Sqrt(disc), mid = b.LensMid;
                top = Math.Max(0, mid + (-qb - r) / (2 * qa)); bottom = mid + (-qb + r) / (2 * qa);
                return bottom > top;
            }
            if (u * u / (b.A * b.A) + w * w / (b.B * b.B) > 1) return false;
            top = b.TopM; bottom = b.BaseM;
            return true;
        }

        /// <summary>Veins: how far (blocks across strike) a sheet has leant at block depth d.</summary>
        public static double SheetLean(OreDepositPlan.Body b, int d, DepthCurve curve, bool rules6)
        {
            if (Math.Abs(b.Dip) >= SteepDip) return 0;
            double block = Math.Max(1, Math.Min(b.Hx, b.Hz));
            // rules 6 (EA-0257): the depth curve's own metres, not the surface's metres per block at every depth
            if (rules6) return curve.Metres(d + .5) / block / Math.Tan(Math.Max(MinimumSheetDip, b.Dip));
            return (d + .5) * curve.Top / block / Math.Tan(b.Dip);
        }

        /// <summary>Σ over the real envelope of its blocks of depth, per world column area (rules 5: quadrature, 64 × 64 over the
        /// world-aligned reach).</summary>
        public static double EnvelopeQuadrature(OreDepositPlan.Body b, DepthCurve curve)
        {
            const int n = EnvelopeGrid;
            double reach = Reach(b), cell = 2 * reach / n, sum = 0;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    double dx = -reach + (i + .5) * cell, dz = -reach + (j + .5) * cell;
                    if (ColumnMetres(b, dx, dz, out double t, out double s)) sum += curve.Blocks(s) - curve.Blocks(t);
                }
            return sum * cell * cell / (b.Hx * b.Hz);
        }

        /// <summary>Rules 6 (EA-0286): the same in the body's own strike frame (exact for the flat-topped shapes), so no body
        /// narrower than its reach falls between the samples.</summary>
        public static double EnvelopeInFrame(OreDepositPlan.Body b, DepthCurve curve)
        {
            if (b.D.Shape != OreDepositCatalog.Shape.Lens)
                return Math.PI * b.A * b.B * Math.Max(0, curve.Blocks(b.BaseM) - curve.Blocks(b.TopM)) / (b.Hx * b.Hz);
            const int n = EnvelopeGrid;
            double across = b.B * Math.Abs(Math.Cos(b.Dip)) + b.HalfThick * Math.Abs(Math.Sin(b.Dip));
            double cu = 2 * b.A / n, cw = 2 * across / n, sum = 0;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    double u = -b.A + (i + .5) * cu, w = -across + (j + .5) * cw;
                    if (ColumnMetres(b, u * b.Sx - w * b.Sz, u * b.Sz + w * b.Sx, out double t, out double s)) sum += curve.Blocks(s) - curve.Blocks(t);
                }
            return sum * cu * cw / (b.Hx * b.Hz);
        }

        /// <summary>Rules 6 (EA-0260, EA-0277): a blanket's layered envelope from about <paramref name="budget"/> points on a grid in
        /// its own strike frame (rules 5 asks every column), each standing for its cell of the ellipse, so a narrow body is sampled
        /// across its width as along its length. room(x, z) is a column's blocks of the body's layers; checkStop may throw.</summary>
        public static double SampledLayeredEnvelope(OreDepositPlan.Body b, DepthCurve curve, int budget, Func<int, int, int> room, Action checkStop)
        {
            double cell = Math.Sqrt(Math.PI * b.A * b.B / budget);
            int nu = Math.Max(SampledMinimumAcross, (int)Math.Ceiling(2 * b.A / cell)), nw = Math.Max(SampledMinimumAcross, (int)Math.Ceiling(2 * b.B / cell));
            double du = 2 * b.A / nu, dw = 2 * b.B / nw, weight = du * dw / (b.Hx * b.Hz), envelope = 0;
            for (int i = 0; i < nu; i++)
            {
                checkStop();
                double u = -b.A + (i + .5) * du;
                for (int j = 0; j < nw; j++)
                {
                    double w = -b.B + (j + .5) * dw, dx = u * b.Sx - w * b.Sz, dz = u * b.Sz + w * b.Sx;
                    if (!ColumnMetres(b, dx, dz, out double t, out double s)) continue;
                    envelope += weight * Math.Min(curve.Blocks(s) - curve.Blocks(t), room((int)Math.Floor(b.X + dx / b.Hx), (int)Math.Floor(b.Z + dz / b.Hz)));
                }
            }
            return envelope;
        }

        /// <summary>Rules 6 (EA-0277): the radius out to which the valley search's rings keep their step when beyond it the step
        /// grows as step x r / fine: the rings then take about π fine² / step² x (1 + 2 ln(max / fine)) points, solved for the
        /// budget.</summary>
        public static double FineRingRadius(double step, double max, int budget)
        {
            static double Points(double fine, double step, double max) => Math.PI * fine * fine / (step * step) * (1 + 2 * Math.Log(max / fine));
            if (Points(max, step, max) <= budget) return max;
            double lo = step, hi = max;
            for (int i = 0; i < 60; i++) { double mid = (lo + hi) / 2; if (Points(mid, step, max) > budget) hi = mid; else lo = mid; }
            return lo;
        }
    }
}
