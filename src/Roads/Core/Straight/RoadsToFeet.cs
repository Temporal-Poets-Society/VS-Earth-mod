using System;
using System.Collections.Generic;
using System.Linq;

namespace EarthMap.Core
{
    /// <summary>Leads the roads at one bridge to its two feet: finds what comes off their old lines and where their new ways
    /// join them. <see cref="NewWays"/> draws the ways.</summary>
    sealed class RoadsToFeet
    {
        // One half of a road on its way out from the bridge: from a place on it, up or down its line, having already gone arc
        // blocks from the crossing and over some junctions.
        readonly record struct HalfRoad(RoadLine Line, double From, int Dir, double Arc, int Junctions);

        /// <summary>A road's way: it comes from this foot and joins the line at Join, which goes on in direction Dir, 0 for
        /// both.</summary>
        public readonly record struct Led(RoadLine Line, double Join, int Dir, int Foot);

        readonly PlanWindow w;
        readonly RoadRules rules;
        readonly List<RoadLine> lines;
        readonly BridgeFeet feet;

        readonly Dictionary<RoadLine, List<(double From, double To)>> cuts = new();
        readonly List<Led> led = new();
        readonly HashSet<(RoadLine, int, int)> seen = new();
        // a road of the file ends at this foot
        readonly bool[] endsAt = new bool[2];

        public IReadOnlyList<Led> Ways => led;
        /// <summary>Blocks of road the ways are longer than what they spare.</summary>
        public double Detour { get; private set; }
        /// <summary>Roads left without a way to a foot.</summary>
        public int NotLed { get; private set; }

        public RoadsToFeet(PlanWindow w, RoadRules rules, List<RoadLine> lines, BridgeFeet feet)
            => (this.w, this.rules, this.lines, this.feet) = (w, rules, lines, feet);

        /// <summary>Leads the bridge's own road, the roads that share its crossing and those it would cover. False where its own
        /// road does not go to both banks.</summary>
        public bool Lead(RoadLine own, double at, IEnumerable<(RoadLine Line, double At)> sharing)
        {
            // the halves go to the feet whichever way round is shorter
            double one = OwnRoad(own, at, 0), other = OwnRoad(own, at, 1);
            if (double.IsInfinity(one) && double.IsInfinity(other)) return false;
            if (one <= other) OwnRoad(own, at, 0);
            foreach (var s in sharing)
            {
                if (IsCut(s.Line, s.At)) continue;
                RoadToFoot(new HalfRoad(s.Line, s.At, +1, 0, 0));
                RoadToFoot(new HalfRoad(s.Line, s.At, -1, 0, 0));
            }
            foreach (var l in lines) RoadInTheWay(l);
            RoadsThatEndedOnCuts();
            DropDeadEnds();
            return true;
        }

        double OwnRoad(RoadLine own, double at, int footOfUpper)
        {
            cuts.Clear();
            led.Clear();
            seen.Clear();
            endsAt[0] = endsAt[1] = false;
            Detour = NotLed = 0;
            bool both = RoadToFoot(new HalfRoad(own, at, +1, 0, 0), footOfUpper) && RoadToFoot(new HalfRoad(own, at, -1, 0, 0), 1 - footOfUpper);
            return both && Reached(0) && Reached(1) ? Detour + BridgePlans.RoadNotLed * NotLed : double.PositiveInfinity;
        }

        bool Reached(int foot) => endsAt[foot] || led.Exists(l => l.Foot == foot);

        // Blocks a road may be taken back along its line: the longest usual ramp with a bend before it.
        public const double MostTakenBack = 140;
        // Blocks round: a road led farther goes to a bank it does not belong to.
        public const double LongestDetour = 100;
        // Blocks from the foot: a road that ends this near has no room for a bend of its own, so its end moves.
        const double EndBeforeFoot = 12;
        // Junctions one road may lose on its way out: a town's streets, not a district's.
        const int MostJunctions = 6;

        /// <summary>Gives half a road the cheapest way to a foot and takes its old line off up to there. onlyFoot is the foot the
        /// bridge's own road needs, -1 for any.</summary>
        bool RoadToFoot(HalfRoad h, int onlyFoot = -1)
        {
            var half = (h.Line, (int)(2 * h.From), h.Dir);
            if (!seen.Add(half)) return true;
            bool own = onlyFoot >= 0;
            int to = CheapestJoin(h, onlyFoot, true, out double join, out double cost);
            if (own && cost > LongestDetour) to = -1;
            double end = h.Dir > 0 ? h.Line.Length : 0, left = Math.Abs(end - h.From) + h.Arc;
            if ((to < 0 || left <= feet.LongerRamp + EndBeforeFoot) && h.Junctions < MostJunctions && JunctionToFoot(h, end, left, onlyFoot, to >= 0 ? Math.Max(0, cost) : double.PositiveInfinity)) return true;
            if (to < 0)
            {
                if (own) seen.Remove(half);
                else NotLed++;
                return false;
            }
            Cut(h.Line, h.From, join);
            led.Add(new Led(h.Line, join, h.Dir, to));
            Detour += Math.Max(0, cost);
            return true;
        }

        // Blocks longer a way may be to join its road past the next water the road runs into.
        const double PastNextWater = 40;
        // Blocks for a turn of 15 degrees where the way meets the old road.
        const double TurnAtJoin = 2.5;

        // The foot and the place on the road with the least new road, less what it spares where the old road goes; -1 without any.
        int CheapestJoin(HalfRoad h, int onlyFoot, bool sparesRoad, out double join, out double cost)
        {
            // the searches grow only until no join worth having can lie beyond them; a way's blocks
            const double step = 20, longest = 3 * MostTakenBack;
            double stop = StopAt(h), spared = sparesRoad ? stop : 0, dearest = onlyFoot >= 0 || !sparesRoad ? LongestDetour : double.MaxValue;
            for (double upTo = step; ; upTo += step)
            {
                for (int s = 0; s < 2; s++)
                    if (onlyFoot < 0 || s == onlyFoot) feet.From[s].Grow((int)(upTo * DryWays.Block));
                int best = JoinWithin(h, stop, onlyFoot, sparesRoad, out join, out cost, out bool overWater);
                if (upTo >= longest || Math.Min(cost, dearest) + (overWater ? PastNextWater : 0) < upTo - spared) return best;
            }
        }

        // overWater: the road goes on past water, where a join may cost more.
        int JoinWithin(HalfRoad h, double stop, int onlyFoot, bool sparesRoad, out double join, out double cost, out bool overWater)
        {
            int best = -1, beforeWater = -1;
            double joinBefore = 0, costBefore = double.MaxValue;
            overWater = false;
            join = -1;
            cost = double.MaxValue;
            for (double gone = 0; gone <= stop; gone += 0.5)
            {
                double u = h.From + h.Dir * gone;
                var p = h.Line.At(u);
                int bx = (int)Math.Floor(p.X), bz = (int)Math.Floor(p.Z);
                if (!w.In(bx, bz)) break;
                var c = w.At(bx, bz);
                bool wet = c.WaterTop > c.Top, inBridge = feet.InBridge(p.X, p.Z);
                if (wet || inBridge)
                {
                    // past water no road is laid in, the road is better joined on its far side
                    if (best >= 0 && (inBridge || c.WaterTop - c.Top > rules.FordDepth))
                    {
                        overWater = true;
                        if (!inBridge && (beforeWater < 0 || cost <= costBefore + PastNextWater)) (beforeWater, joinBefore, costBefore) = (best, join, cost);
                        (best, cost) = (-1, double.MaxValue);
                    }
                    continue;
                }
                for (int s = 0; s < 2; s++)
                {
                    if (onlyFoot >= 0 && s != onlyFoot) continue;
                    int way = feet.From[s].CostTo(bx, bz);
                    if (way == DryWays.Unreached) continue;
                    var on = h.Line.At(Math.Clamp(u + h.Dir * StraightBridge.Landing, 0, h.Line.Length));
                    double total = way / (double)DryWays.Block - (sparesRoad ? gone : 0) + TurnAtJoin * Angle(feet.From[s].HeadingAt(bx, bz), (on.X - p.X, on.Z - p.Z)) / 15;
                    if (total < cost) (cost, best, join) = (total, s, u);
                }
            }
            if (beforeWater >= 0 && (best < 0 || cost > costBefore + PastNextWater)) (best, join, cost) = (beforeWater, joinBefore, costBefore);
            return best;
        }

        // Blocks along the line a road may be taken back: to its end, to what an earlier bridge took, or halfway to the next one.
        static double StopAt(HalfRoad h)
        {
            double stop = Math.Min(MostTakenBack, h.Dir > 0 ? h.Line.Length - h.From : h.From);
            foreach (var g in h.Line.Gone)
            {
                double at = h.Dir > 0 ? g.From - h.From : h.From - g.To;
                if (at >= 0) stop = Math.Min(stop, at);
            }
            foreach (double o in h.Line.OtherBridges)
            {
                double at = h.Dir * (o - h.From);
                if (at > 0) stop = Math.Min(stop, Math.Max(0, (h.Arc + at) / 2 - h.Arc));
            }
            return stop;
        }

        static double Angle((double X, double Z) a, (double X, double Z) b)
        {
            double la = Math.Sqrt(a.X * a.X + a.Z * a.Z), lb = Math.Sqrt(b.X * b.X + b.Z * b.Z);
            return la == 0 || lb == 0 ? 0 : Math.Acos(Math.Clamp((a.X * b.X + a.Z * b.Z) / (la * lb), -1, 1)) * 180 / Math.PI;
        }

        /// <summary>Moves the junction or town a half road ends at to the foot: each road that met there gets its own way, for the
        /// bridge's own road at least one from its foot. Where one way to the nearest of those roads, all left as they are, is
        /// less new road, it gets that. alone is what the half road's own way costs, infinite without; false where that is
        /// best.</summary>
        bool JunctionToFoot(HalfRoad h, double end, double left, int onlyFoot, double alone)
        {
            var at = h.Dir > 0 ? h.Line.End : h.Line.Start;
            if (!w.In((int)Math.Floor(at.X), (int)Math.Floor(at.Z)) || Math.Abs(end - h.From) > StopAt(h) + Hair) return false;
            var next = MeetingAt(h.Line, at, left <= feet.LongerRamp + EndBeforeFoot);
            bool joins = !double.IsInfinity(alone);
            if (next.Count == 0)
            {
                // a road that ends where the old bridge met the bank ends at the foot
                int nearer = RoadCourses.Dist(at, feet.Foot[0]) <= RoadCourses.Dist(at, feet.Foot[1]) ? 0 : 1;
                if (left > feet.LongerRamp + EndBeforeFoot || onlyFoot >= 0 && nearer != onlyFoot) return false;
                endsAt[nearer] = true;
                Cut(h.Line, h.From, end);
                return true;
            }
            var halves = new List<HalfRoad>();
            foreach (var (line, t) in next)
            {
                if (line.Length - t > Hair) halves.Add(new HalfRoad(line, t, +1, left, h.Junctions + 1));
                if (t > Hair) halves.Add(new HalfRoad(line, t, -1, left, h.Junctions + 1));
            }
            double least = alone;
            Led link = default;
            // a junction stays only on dry ground
            if (!joins && !feet.InBridge(at.X, at.Z) && !w.Wet((int)Math.Floor(at.X), (int)Math.Floor(at.Z)))
                foreach (var o in halves)
                    if (CheapestJoin(o, onlyFoot, false, out double join, out double cost) is >= 0 and var foot && cost <= LongestDetour && cost < least)
                        (least, link) = (cost, new Led(o.Line, join, 0, foot));
            var before = Save();
            int all = halves.Count;
            halves.RemoveAll(o => RoadToFoot(o, onlyFoot));
            bool some = halves.Count < all;
            if (onlyFoot >= 0 && some)
                foreach (var o in halves) RoadToFoot(o);
            if (!some || Detour - before.Detour + BridgePlans.RoadNotLed * (NotLed - before.NotLed) > least)
            {
                Restore(before);
                if (joins || double.IsInfinity(least)) return false;
                led.Add(link);
                Cut(link.Line, link.Join, link.Join);
                Detour += least;
            }
            Cut(h.Line, h.From, end);
            return true;
        }

        // Blocks: roads of one town that end this near each other are joined by its streets.
        public const double TownStreets = 12;

        // The roads through a point; with none there and a town meant, those that pass or end within its streets.
        List<(RoadLine Line, double At)> MeetingAt(RoadLine line, (double X, double Z) p, bool town)
        {
            var found = new List<(RoadLine, double)>();
            foreach (var o in lines)
                if (o != line && o.Meets(p, out double t) && !IsCut(o, t)) found.Add((o, t));
            if (found.Count > 0 || !town) return found;
            foreach (var o in lines)
            {
                if (o == line) continue;
                double t = o.Nearest(p, out double d);
                if (d < TownStreets && !IsCut(o, t) && !seen.Contains((o, (int)(2 * t), 1)) && !seen.Contains((o, (int)(2 * t), -1))) found.Add((o, t));
            }
            return found;
        }

        (List<(RoadLine, (double, double)[])> Cuts, Led[] Led, (RoadLine, int, int)[] Seen, double Detour, int NotLed) Save()
        {
            var c = new List<(RoadLine, (double, double)[])>();
            foreach (var (l, list) in cuts) c.Add((l, list.ToArray()));
            return (c, led.ToArray(), seen.ToArray(), Detour, NotLed);
        }

        void Restore((List<(RoadLine, (double, double)[])> Cuts, Led[] Led, (RoadLine, int, int)[] Seen, double Detour, int NotLed) s)
        {
            cuts.Clear();
            foreach (var (l, list) in s.Cuts) cuts[l] = new(list);
            led.Clear();
            led.AddRange(s.Led);
            seen.Clear();
            seen.UnionWith(s.Seen);
            (Detour, NotLed) = (s.Detour, s.NotLed);
        }

        void Cut(RoadLine line, double a, double b)
        {
            if (!cuts.TryGetValue(line, out var list)) cuts[line] = list = new();
            list.Add((Math.Min(a, b), Math.Max(a, b)));
        }

        /// <summary>Blocks: places on a road nearer than this are one.</summary>
        public const double Hair = 0.02;

        bool IsCut(RoadLine line, double at) => line.Gone.Exists(g => at > g.From + Hair && at < g.To - Hair)
            || cuts.TryGetValue(line, out var list) && list.Exists(c => at >= c.From - Hair && at <= c.To + Hair);

        /// <summary>Cuts a road where the bridge would cover it and leads both halves to a foot.</summary>
        void RoadInTheWay(RoadLine line)
        {
            double first = -1, last = -1;
            for (double u = 0; u < line.Length + 0.5; u += 0.5)
            {
                double t = Math.Min(u, line.Length);
                var p = line.At(t);
                if (feet.InBridge(p.X, p.Z) && !IsCut(line, t)) { if (first < 0) first = t; last = t; continue; }
                if (first >= 0) LeadRound(line, first, last);
                first = -1;
            }
            if (first >= 0) LeadRound(line, first, last);
        }

        void LeadRound(RoadLine line, double a, double b)
        {
            if (a > Hair) RoadToFoot(new HalfRoad(line, a, -1, 0, 1));
            else LeadMeeting(line, line.Start);
            if (b < line.Length - Hair) RoadToFoot(new HalfRoad(line, b, +1, 0, 1));
            else LeadMeeting(line, line.End);
            Cut(line, a, b);
        }

        void LeadMeeting(RoadLine line, (double X, double Z) p)
        {
            foreach (var (o, t) in MeetingAt(line, p, false))
            {
                if (o.Length - t > Hair) RoadToFoot(new HalfRoad(o, t, +1, 0, 1));
                if (t > Hair) RoadToFoot(new HalfRoad(o, t, -1, 0, 1));
            }
        }

        // A road that ended on a stretch now taken off follows to the foot.
        void RoadsThatEndedOnCuts()
        {
            for (int before = -1; before != led.Count;)
            {
                before = led.Count;
                DropShortRests();
                foreach (var l in lines)
                    foreach (int dir in new[] { 1, -1 })
                    {
                        double t = dir > 0 ? 0 : l.Length;
                        if (!IsCut(l, t) && EndsOnCut(l, dir > 0 ? l.Start : l.End)) RoadToFoot(new HalfRoad(l, t, dir, 0, MostJunctions - 1));
                    }
            }
        }

        bool EndsOnCut(RoadLine line, (double X, double Z) p)
        {
            const double inside = 0.5;
            foreach (var (o, list) in cuts)
                if (o != line && o.Meets(p, out double t) && list.Exists(c => t > c.From + inside && t < c.To - inside)) return true;
            return false;
        }

        // Blocks: a shorter rest of a road that leads nowhere is not worth a way.
        const double DeadEnd = 30;

        /// <summary>Takes out a way to a short rest of a road that nothing goes on from, or to a stretch taken off since: the road
        /// ends at the foot.</summary>
        void DropDeadEnds()
        {
            DropShortRests();
            for (int i = led.Count - 1; i >= 0; i--)
            {
                var l = led[i];
                double end = l.Dir > 0 ? l.Line.Length : 0;
                bool takenOff = cuts[l.Line].Exists(c => c.From < l.Join - Hair && c.To > l.Join + Hair);
                if (!takenOff && (l.Dir == 0 || Math.Abs(end - l.Join) > DeadEnd || !LeadsNowhere(l.Line, l.Join, end))) continue;
                led.RemoveAt(i);
                endsAt[l.Foot] = true;
                if (!takenOff) Cut(l.Line, l.Join, end);
            }
        }

        // Whether nothing goes on from a road's end or joins it on its last stretch.
        bool LeadsNowhere(RoadLine line, double from, double end)
        {
            var last = end > 0 ? line.End : line.Start;
            return w.In((int)Math.Floor(last.X), (int)Math.Floor(last.Z)) && !GoesOn(line, last) && !RoadEndsOn(line, Math.Min(from, end), Math.Max(from, end));
        }

        bool GoesOn(RoadLine line, (double X, double Z) p) => lines.Exists(o => o != line && o.Meets(p, out double t) && !IsCut(o, t));

        // Whether another road still ends on this stretch of a road.
        bool RoadEndsOn(RoadLine line, double from, double to)
        {
            bool Here(RoadLine o, double end, (double X, double Z) p) => !IsCut(o, end) && line.Meets(p, out double t) && t >= from && t <= to;
            return lines.Exists(o => o != line && (Here(o, 0, o.Start) || Here(o, o.Length, o.End)));
        }

        // Joins two cuts with a short rest of road between them that no way of this or an earlier bridge leads to.
        void DropShortRests()
        {
            foreach (var (line, list) in cuts)
            {
                list.Sort();
                int last = 0;
                for (int i = 1; i < list.Count; i++)
                {
                    var (from, to) = list[i];
                    double end = list[last].To;
                    bool joined = JointAt(line, end).Y >= 0 || JointAt(line, from).Y >= 0 || line.Gone.Exists(g => g.From >= end && g.To <= from);
                    if (from > end + Hair && (from - end > DeadEnd || joined)) list[++last] = (from, to);
                    else list[last] = (list[last].From, Math.Max(end, to));
                }
                list.RemoveRange(last + 1, list.Count - last - 1);
            }
        }

        /// <summary>The height a road has where a way joins it: the ground's; -1 where none does.</summary>
        public BridgePlan.Joint JointAt(RoadLine line, double at)
        {
            foreach (var l in led)
                if (l.Line == line && Math.Abs(l.Join - at) < Hair) { var p = line.At(l.Join); return new(p.X, p.Z, w.Top(p)); }
            return BridgePlan.Joint.None;
        }

        /// <summary>What comes off each road, in order along it.</summary>
        public IEnumerable<(RoadLine Line, double From, double To)> TakenOff()
        {
            DropShortRests();
            foreach (var line in lines)
                if (cuts.TryGetValue(line, out var list))
                    foreach (var (from, to) in list) yield return (line, from, to);
        }
    }
}
