using System;
using System.Collections.Generic;

namespace EarthMap.Core
{
    /// <summary>The places a straight bridge could stand at one crossing.</summary>
    sealed class BridgePlaces
    {
        /// <summary>A line from bank to bank: the block across its axis, the water's first and last block along it, how far it
        /// is moved from the crossing in blocks.</summary>
        public readonly record struct Place(bool AlongX, int Line, int Lo, int Hi, double Moved)
        {
            public int Water => Hi - Lo + 1;
        }

        readonly PlanWindow w;
        readonly RoadRules rules;
        readonly double x, z;
        // The river's columns in the window, and the one nearest the crossing.
        readonly bool[] river = new bool[PlanWindow.Size * PlanWindow.Size];
        (int X, int Z) nearest;

        public BridgePlaces(PlanWindow w, RoadRules rules, double x, double z)
        {
            this.w = w;
            this.rules = rules;
            this.x = x;
            this.z = z;
        }

        /// <summary>Finds the river: the water nearest the crossing and all water joined to it that a place could cross. False
        /// with no water near.</summary>
        public bool RiverAtCrossing()
        {
            int cx = (int)Math.Floor(x), cz = (int)Math.Floor(z), least = int.MaxValue;
            // a recorded crossing can lie beside the water Earth draws
            const int reach = RoadBridges.WaterSearch;
            for (int dz = -reach; dz <= reach; dz++)
                for (int dx = -reach; dx <= reach; dx++)
                {
                    int d = dx * dx + dz * dz;
                    if (d <= reach * reach && d < least && w.Wet(cx + dx, cz + dz)) { least = d; nearest = (cx + dx, cz + dz); }
                }
            if (least == int.MaxValue) return false;
            int far = Farthest;
            var next = new Queue<(int X, int Z)>();
            next.Enqueue(nearest);
            river[w.Index(nearest.X, nearest.Z)] = true;
            while (next.Count > 0)
            {
                var c = next.Dequeue();
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = c.X + dx, nz = c.Z + dz;
                        if (Math.Abs(nx - cx) > far || Math.Abs(nz - cz) > far || !w.Wet(nx, nz)) continue;
                        int i = w.Index(nx, nz);
                        if (river[i]) continue;
                        river[i] = true;
                        next.Enqueue((nx, nz));
                    }
            }
            return true;
        }

        public bool IsRiver(int bx, int bz) => w.In(bx, bz) && river[w.Index(bx, bz)];

        // Blocks a bridge may be moved: at 1:100 about 5 km, which a road walks round to without leaving its valley, and
        // enough to pass a bend of the Rhine.
        const int MaxMoved = 48;
        // Blocks of dry ground the deck runs on over between two arms (the Iron Gates' island); wider islands are land.
        const int WidestIsland = 24;
        // Blocks along a line from the crossing to its far bank: a moved deck's longest half and some land, within the window.
        int Farthest => Math.Min(PlanWindow.Half, MaxMoved + rules.BridgeMaxSpan / 2 + 16);

        /// <summary>Every x line and z line near the crossing, with every stretch of it that runs over the river from bank to
        /// bank.</summary>
        public List<Place> PlacesAcrossRiver(int width)
        {
            var places = new List<Place>();
            int full = width + 2;
            foreach (bool alongX in new[] { true, false })
            {
                int centre = (int)Math.Floor(alongX ? z : x), middle = (int)Math.Floor(alongX ? x : z), from = middle - Farthest, to = middle + Farthest;
                double rx = nearest.X + 0.5, rz = nearest.Z + 0.5;
                for (int line = centre - MaxMoved; line <= centre + MaxMoved; line++)
                {
                    var wet = WetStretches(alongX, line, full, from, to);
                    for (int i = 0; i < wet.Count; i++)
                        for (int j = i; j < wet.Count && (j == i || wet[j].Lo - wet[j - 1].Hi - 1 <= WidestIsland); j++)
                        {
                            int lo = wet[i].Lo, hi = wet[j].Hi;
                            if (hi - lo + 1 > rules.BridgeMaxSpan || lo <= from || hi >= to) continue;
                            // along the line only what lies past the water's end counts as moved
                            double along = Math.Max(0, Math.Abs((lo + hi + 1) / 2.0 - (alongX ? rx : rz)) - (hi - lo + 1) / 2.0);
                            double across = (width % 2 == 1 ? line + 0.5 : line) - (alongX ? rz : rx), moved = Math.Sqrt(along * along + across * across);
                            if (moved <= MaxMoved) places.Add(new Place(alongX, line, lo, hi, moved));
                        }
                }
            }
            return places;
        }

        // The stretches of a line with water under a bridge of this full width, gravel bars within them; the river's only.
        List<(int Lo, int Hi)> WetStretches(bool alongX, int line, int full, int from, int to)
        {
            var found = new List<(int Lo, int Hi)>();
            int lo = int.MinValue, last = 0;
            bool isRiver = false;
            for (int u = from; u <= to + RoadBridges.IslandGap + 1; u++)
            {
                bool wet = false;
                for (int k = 0; k < full && u <= to; k++)
                {
                    int v = line - full / 2 + k, bx = alongX ? u : v, bz = alongX ? v : u;
                    if (!w.Wet(bx, bz)) continue;
                    wet = true;
                    isRiver |= IsRiver(bx, bz);
                }
                if (wet) { if (lo == int.MinValue) lo = u; last = u; }
                else if (lo != int.MinValue && u - last > RoadBridges.IslandGap)
                {
                    if (isRiver) found.Add((lo, last));
                    lo = int.MinValue;
                    isRiver = false;
                }
            }
            return found;
        }

        // Times the river's width at the crossing: a place in a wide bend still passes, a lagoon or the sea does not.
        const int MostWidened = 3;

        /// <summary>Leaves out the places whose water is much wider than the river is at the crossing.</summary>
        public void NotWiderThanRiver(List<Place> places)
        {
            int width = Math.Min(WidthAlong(1, 0), WidthAlong(0, 1));
            places.RemoveAll(p => p.Water > MostWidened * width);
        }

        // The water along an axis through the river's column nearest the crossing.
        int WidthAlong(int dx, int dz)
        {
            int Side(int dir)
            {
                int last = 0;
                for (int d = 1; d - last <= RoadBridges.IslandGap + 1 && d <= rules.BridgeMaxSpan; d++)
                    if (w.Wet(nearest.X + dir * d * dx, nearest.Z + dir * d * dz)) last = d;
                return last;
            }
            return Side(1) + Side(-1) + 1;
        }

        // Degrees. The author (November 2026): never almost along the river, where the deck grows far too long. At 45 one of the
        // grid's two axes always fits a straight river.
        public const double MostOffSquare = 45;

        /// <summary>How far off square a bridge crosses its river, in degrees; false over the limit.</summary>
        public bool SquareEnoughToRiver(RoadBridges.Bridge b, out double offSquare)
        {
            offSquare = 0;
            // the deck's column in water nearest its middle
            int half = b.Span / 2 + 1, middle = b.First + (b.Lo + b.Hi) / 2;
            for (int d = 0; d <= half; d++)
                foreach (int u in new[] { middle + d, middle - d })
                {
                    double px = b.X0 + b.UX * u, pz = b.Z0 + b.UZ * u;
                    if (!w.Wet((int)Math.Floor(px), (int)Math.Floor(pz))) continue;
                    double turned = Math.Abs(SquareDirection(px, pz) - (b.UX != 0 ? 0 : 90)) % 180;
                    offSquare = Math.Min(turned, 180 - turned);
                    return offSquare <= MostOffSquare;
                }
            return true;
        }

        // The direction square to a river at a place in it, in degrees: its shortest width's, measured again from that width's
        // middle until it has settled.
        double SquareDirection(double px, double pz)
        {
            const int passes = 3, step = 3;
            // widths this near the shortest count too, so that a bank's blocks do not tip the direction to one side: on straight
            // rivers 10 blocks wide it is then within 6 degrees (11 with widths up to 1.06 times the shortest)
            const double nearlyShortest = 1.3, aBlocksStep = 1;
            double direction = 0;
            var widths = new double[180 / step];
            for (int pass = 0; pass < passes; pass++)
            {
                double least = double.MaxValue, mx = px, mz = pz;
                for (int a = 0; a < widths.Length; a++)
                {
                    double r = a * step * Math.PI / 180, dx = Math.Cos(r), dz = Math.Sin(r);
                    double fore = WaterFrom(px, pz, dx, dz), back = WaterFrom(px, pz, -dx, -dz);
                    widths[a] = fore + back;
                    if (widths[a] >= least) continue;
                    least = widths[a];
                    mx = px + dx * (fore - back) / 2;
                    mz = pz + dz * (fore - back) / 2;
                }
                double sx = 0, sz = 0;
                for (int a = 0; a < widths.Length; a++)
                    if (widths[a] <= least * nearlyShortest + aBlocksStep) { double r = 2 * a * step * Math.PI / 180; sx += Math.Cos(r); sz += Math.Sin(r); }
                direction = (Math.Atan2(sz, sx) * 90 / Math.PI + 180) % 180;
                (px, pz) = (mx, mz);
            }
            return direction;
        }

        double WaterFrom(double px, double pz, double dx, double dz)
        {
            double last = 0;
            for (double d = 0.5; d - last <= RoadBridges.IslandGap && d <= rules.BridgeMaxSpan; d += 0.5)
                if (w.Wet((int)Math.Floor(px + d * dx), (int)Math.Floor(pz + d * dz))) last = d;
            return last;
        }

        // Times the feet's distance: on foot round a pond or the end of a bay, a road would not have built a bridge.
        const double ShortWalk = 2.5;

        /// <summary>Whether the feet stand on two banks: no dry way much shorter than a real detour joins them.</summary>
        public static bool FeetOnTwoBanks(DryWays walk, (int X, int Z) a, (int X, int Z) b, int clear)
        {
            int apart = Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Z - b.Z));
            int shortWalk = (int)(DryWays.Block * ShortWalk * apart);
            walk.FromPlaces(new[] { (a.X, a.Z, 0) }, clear, shortWalk, onFoot: true);
            return walk.CostBeside(b.X, b.Z) > shortWalk;
        }
    }
}
