using System;
using System.Diagnostics;

namespace EarthMap.Tests
{
    /// <summary>
    /// Memory and speed checks that do not depend on how busy the PC is (EA-0335, EA-0409, EA-0444, EA-0445). Both measure
    /// the same work several times and take the least: what the code itself does comes back every round, what the runtime or
    /// other programs add does not.
    /// </summary>
    public static class Measure
    {
        /// <summary>
        /// The least bytes this thread allocates in one round of <paramref name="work"/>. The runtime now and then allocates a
        /// few kB of its own on the thread (it swaps in recompiled code), so one round alone can fail with nothing wrong. An
        /// allocation in the work is in every round, however small. Stops at the first round of 0. The work must be the same
        /// each round, and must make its calls itself (10,000, say): one call a round would hide an allocation every other call.
        /// </summary>
        public static long LeastBytes(Action work, int rounds = 10)
        {
            work();   // first-use caches
            long least = long.MaxValue;
            for (int r = 0; r < rounds && least > 0; r++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                work();
                least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            }
            return least;
        }

        /// <summary>
        /// How long one of the <paramref name="calls"/> calls in <paramref name="work"/> takes, in reference steps
        /// (<see cref="ReferenceSteps"/>), and in microseconds for the log. The two are timed in turn, so a PC at half speed
        /// slows both and the number of steps stays; a round of 2 to 20 ms is best (short enough that some rounds run undisturbed).
        /// <para>Load and the kind of core still move the steps by up to 1.5 times. So over <paramref name="limit"/> it is
        /// measured again, five times at most, and the least counts: a disturbance passes, slow code stays slow. Set a limit
        /// under twice the least steps ever seen, so code twice as slow always fails, and over the most seen.</para>
        /// </summary>
        public static (double Steps, double Micros) Cost(Action work, int calls, double limit = double.PositiveInfinity)
        {
            const int Rounds = 60, Tries = 5;
            work(); Reference();
            var least = (Steps: double.MaxValue, Micros: 0.0);
            for (int attempt = 0; attempt < Tries && least.Steps >= limit; attempt++)
            {
                if (attempt > 0) System.Threading.Thread.Sleep(500);
                long best = long.MaxValue, reference = long.MaxValue;
                for (int r = 0; r < Rounds; r++)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    Reference();
                    long t1 = Stopwatch.GetTimestamp();
                    work();
                    long t2 = Stopwatch.GetTimestamp();
                    reference = Math.Min(reference, t1 - t0);
                    best = Math.Min(best, t2 - t1);
                }
                double steps = (double)best / calls / ((double)reference / ReferenceSteps);
                if (steps < least.Steps) least = (steps, best * 1e6 / Stopwatch.Frequency / calls);
            }
            return least;
        }

        /// <summary>Steps in one round of the reference: about 6 ms on the PC this was written on (December 2026).</summary>
        public const int ReferenceSteps = 1_000_000;

        // 2 MB of numbers, about what the botanical outlines take: the reference waits for memory as the lookups do
        static readonly double[] numbers = Numbers();
        static double sink;

        static double[] Numbers()
        {
            var rnd = new Random(335);
            var a = new double[1 << 18];
            for (int i = 0; i < a.Length; i++) a[i] = rnd.NextDouble();
            return a;
        }

        /// <summary>The fixed work, half distances from a point to edges (dividing real numbers), half walks over a grid's cells
        /// (whole-number remainders and branches): the two kinds suffer differently when another program shares the core, and
        /// the lookups are made of both. Never change it: every limit in steps was set against it.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        static void Reference()
        {
            var a = numbers;
            uint at = 1;
            double sum = 0;
            for (int n = 0; n < ReferenceSteps; n += 64)
            {
                at = at * 1664525 + 1013904223;
                int from = (int)(at >> 14) & (a.Length - 128);   // a multiple of 128: every index below stays inside
                double x = a[from], y = a[from + 1], best = 1;
                for (int i = from; i < from + 32; i++)
                {
                    double dx = a[i + 2] - a[i], dy = a[i + 3] - a[i + 1];
                    double len = dx * dx + dy * dy, t = len == 0 ? 0 : Math.Clamp(((x - a[i]) * dx + (y - a[i + 1]) * dy) / len, 0, 1);
                    double ex = x - a[i] - t * dx, ey = y - a[i + 1] - t * dy, d = ex * ex + ey * ey;
                    if (d < best && d > 0) best = d;
                }
                int x0 = (int)(at % 360), row = (int)(at >> 20) % 180 * 360, met = 0;
                for (int dx = -16; dx < 16; dx++)
                    if (a[row + ((x0 + dx) % 360 + 360) % 360] > .999) met++;
                sum += best + met;
            }
            sink = sum;
        }
    }
}
