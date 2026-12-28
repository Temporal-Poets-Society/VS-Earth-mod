using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace EarthMap.Core
{
    /// <summary>The straight bridges of roads rules 4 and the roads led to them: planned once a group of neighbouring crossings,
    /// on first use, from the road file and the terrain model's columns alone, so that every chunk sees the same.</summary>
    sealed class BridgePlans
    {
        // A crossing of a laid road; OnPiece is in blocks along its piece.
        readonly record struct Recorded(BridgePlan.Crossing At, double X, double Z, int Road, int Flow, bool Bridge, double OnPiece);

        sealed class Group
        {
            public List<Recorded> Crossings;
            public Lazy<BridgePlan> Plan;
        }

        readonly RoadData data;
        readonly RoadRules rules;
        readonly EarthGeometry geo;
        readonly RoadBridges.ColumnAt column;
        readonly int level;
        readonly ConcurrentDictionary<int, Lazy<Recorded[]>> crossings = new();
        // Locked as a whole: a group's crossings come and go together, so that all of them always share one plan.
        readonly Dictionary<BridgePlan.Crossing, Group> groups = new();

        public BridgePlans(RoadData data, RoadRules rules, EarthGeometry geo, RoadBridges.ColumnAt column, int level)
            => (this.data, this.rules, this.geo, this.column, this.level) = (data, rules, geo, column, level);

        /// <summary>The bridges of the crossings recorded in a tile of the road file.</summary>
        public RoadBridges.Bridge[] BridgesOf(int tile)
        {
            var list = new List<RoadBridges.Bridge>();
            foreach (var c in CrossingsOf(tile))
                if (c.Bridge && GroupOf(c).Plan.Value.Bridges.TryGetValue(c.At, out var b)) list.Add(b);
            return list.ToArray();
        }

        /// <summary>The plans whose bridges, cuts or ways can lie in a box of blocks.</summary>
        public IEnumerable<BridgePlan> Near(double x0, double z0, double x1, double z1)
        {
            var found = new HashSet<Group>();
            foreach (var c in Within(x0 - PlanWindow.Half, z0 - PlanWindow.Half, x1 + PlanWindow.Half, z1 + PlanWindow.Half))
                if (c.Bridge && GroupOf(c) is var g && found.Add(g)) yield return g.Plan.Value;
        }

        /// <summary>The bridges that reach into a box of blocks.</summary>
        public List<RoadBridges.Bridge> BridgesIn(double x0, double z0, double x1, double z1)
            => Near(x0, z0, x1, z1).SelectMany(p => p.Bridges.Values).Where(b => b.MaxX >= x0 && b.MinX <= x1 && b.MaxZ >= z0 && b.MinZ <= z1).ToList();

        public int Built()
        {
            lock (groups) return groups.Values.Distinct().Where(g => g.Plan.IsValueCreated).Sum(g => g.Plan.Value.Bridges.Count);
        }

        /// <summary>Drops the plans a box of blocks can have a part of, for terrain read again, and gives the box with all they
        /// reach.</summary>
        public (double X0, double Z0, double X1, double Z1) Forget(double x0, double z0, double x1, double z1)
        {
            const double reach = PlanWindow.Half;
            var box = (X0: x0, Z0: z0, X1: x1, Z1: z1);
            lock (groups)
                foreach (var c in Within(x0 - reach, z0 - reach, x1 + reach, z1 + reach))
                    if (groups.TryGetValue(c.At, out var g))
                        foreach (var m in g.Crossings)
                        {
                            groups.Remove(m.At);
                            box = (Math.Min(box.X0, m.X - reach), Math.Min(box.Z0, m.Z - reach), Math.Max(box.X1, m.X + reach), Math.Max(box.Z1, m.Z + reach));
                        }
            return box;
        }

        IEnumerable<Recorded> Within(double x0, double z0, double x1, double z1)
        {
            foreach (int tile in RoadData.TilesIn(data, geo, x0, z0, x1, z1, 0, true))
                foreach (var c in CrossingsOf(tile))
                    if (c.X >= x0 && c.X <= x1 && c.Z >= z0 && c.Z <= z1) yield return c;
        }

        Recorded[] CrossingsOf(int tile) => crossings.GetOrAdd(tile, t => new Lazy<Recorded[]>(() =>
        {
            var list = new List<Recorded>();
            var pieces = data.Tile(t);
            for (int i = 0; i < pieces.Length; i++)
            {
                var p = pieces[i];
                if (p.Crossings.Length == 0 || rules.For(data.Roads[p.Road]).Surface == RoadRules.None) continue;
                var along = RoadLine.Along(p, geo);
                foreach (var c in p.Crossings)
                {
                    if (!RoadData.Kept(p, c.Vertex - 1, level) || !RoadData.Kept(p, c.Vertex, level)) continue;
                    geo.FromGeo(p.Lat[c.Vertex], p.Lon[c.Vertex], out double x, out double z);
                    list.Add(new(new(t, i, c.Vertex), x, z, p.Road, c.Flow, rules.Bridges(c.Kind), along[c.Vertex]));
                }
            }
            return list.ToArray();
        })).Value;

        // ---- the rules

        Group GroupOf(Recorded c)
        {
            lock (groups)
            {
                if (groups.TryGetValue(c.At, out var known)) return known;
                var members = BridgesNearby(c);
                var group = new Group { Crossings = members, Plan = new Lazy<BridgePlan>(() => Plan(members)) };
                foreach (var m in members) groups.Add(m.At, group);
                return group;
            }
        }

        // Blocks: two crossings this far apart have windows that do not touch, so neither plan can change the other's roads.
        const double Apart = 2 * PlanWindow.Half;

        /// <summary>The recorded bridges that must be planned with this one, also through a third, in order of road and
        /// place.</summary>
        List<Recorded> BridgesNearby(Recorded c)
        {
            var found = new List<Recorded> { c };
            for (int i = 0; i < found.Count; i++)
            {
                var m = found[i];
                foreach (var o in Within(m.X - Apart, m.Z - Apart, m.X + Apart, m.Z + Apart))
                    if (o.Bridge && !found.Contains(o)) found.Add(o);
            }
            found.Sort((a, b) =>
            {
                int by = data.Roads[a.Road].Rank.CompareTo(data.Roads[b.Road].Rank);
                if (by == 0) by = b.Flow.CompareTo(a.Flow);
                if (by == 0) by = a.X.CompareTo(b.X);
                return by != 0 ? by : a.Z.CompareTo(b.Z) is var z && z != 0 ? z : (a.At.Tile, a.At.Piece, a.At.Vertex).CompareTo((b.At.Tile, b.At.Piece, b.At.Vertex));
            });
            return found;
        }

        // Blocks between recorded crossings: nearer than this one bridge serves both, as two would stand side by side.
        const double Share = 24;

        static bool SharesBridge(Recorded a, Recorded b) => RoadCourses.Dist((a.X, a.Z), (b.X, b.Z)) <= Share;

        // Plans a group's crossings one after the other; each sees the roads as the ones before have left them.
        BridgePlan Plan(List<Recorded> members)
        {
            var plan = new BridgePlan();
            var sites = new Dictionary<BridgePlan.Crossing, (PlanWindow W, BridgePlaces Places)>();
            foreach (var c in members)
            {
                var w = new PlanWindow(column, c.X, c.Z);
                var places = new BridgePlaces(w, rules, c.X, c.Z);
                if (places.RiverAtCrossing()) sites[c.At] = (w, places);
                else plan.Refused[c.At] = "no water drawn";
            }
            var built = new List<Recorded>();
            // columns of the bridges so far with the space their roads keep, and of their new ways
            var bridgeColumns = new HashSet<(int, int)>();
            var wayColumns = new HashSet<(int, int)>();
            for (int i = 0; i < members.Count; i++)
            {
                var c = members[i];
                if (!sites.TryGetValue(c.At, out var site)) continue;
                if (built.Exists(o => SharesBridge(o, c))) { plan.Refused[c.At] = "shares a greater road's bridge"; continue; }
                var lines = RoadLine.In(site.W, data, rules, geo, level);
                foreach (var l in lines)
                {
                    site.W.MarkRoadway(l);
                    foreach (var cut in plan.Cuts) l.TakeOff(cut);
                    for (int j = i + 1; j < members.Count; j++)
                        if (sites.ContainsKey(members[j].At) && !SharesBridge(c, members[j]) && l.PlaceOf(members[j].At.Tile, members[j].At.Piece, members[j].OnPiece) is >= 0 and var at)
                            l.OtherBridges.Add(at);
                }
                var best = BestPlace(site.W, site.Places, c, lines, bridgeColumns, wayColumns, out string refused);
                if (best == null) { plan.Refused[c.At] = refused; continue; }
                built.Add(c);
                best.Bridge.Road = c.Road;
                plan.Bridges[c.At] = best.Bridge;
                plan.Ways.AddRange(best.Ways);
                foreach (var (line, from, to) in best.Roads.TakenOff())
                    foreach (var p in line.OnPieces(from, to))
                        plan.Cuts.Add(new(p.Tile, p.Piece, p.From, p.To, best.Roads.JointAt(line, p.LineFrom), best.Roads.JointAt(line, p.LineTo)));
                foreach (var (x, z) in ColumnsOf(best.Bridge, best.Feet.Side + 1)) bridgeColumns.Add((x, z));
                foreach (var way in best.Ways)
                    foreach (var s in RoadCourses.StationsAlong(way.Points, null))
                        for (int dz = -best.Feet.Side; dz <= best.Feet.Side; dz++)
                            for (int dx = -best.Feet.Side; dx <= best.Feet.Side; dx++) wayColumns.Add(((int)Math.Floor(s.X) + dx, (int)Math.Floor(s.Z) + dz));
            }
            return plan;
        }

        // The bridge's columns with its parapets and some space round them.
        static IEnumerable<(int X, int Z)> ColumnsOf(RoadBridges.Bridge b, int space)
        {
            int full = b.Width + 2, line = (int)Math.Floor(b.UX != 0 ? b.Z0 : b.X0), low = line - full / 2;
            for (int u = b.First - space; u < b.First + b.Span + space; u++)
                for (int v = low - space; v < low + full + space; v++)
                    yield return b.UX != 0 ? (u, v) : (v, u);
        }

        sealed class Site
        {
            public RoadBridges.Bridge Bridge;
            public BridgeFeet Feet;
            public RoadsToFeet Roads;
            public List<BridgePlan.NewWay> Ways;
            public double Cost;
        }

        // What a place costs, in blocks of new road. Moved: a block for a block, as the roads must follow. Off square: 25 degrees
        // weigh as much as 15 blocks. Water: half an arch saved is worth a few blocks' move. Steeper ramps: 5 for each half step,
        // a bend is better than a stair. Detour: half, since the old road's own line is often no shorter to walk.
        const double PerBlockMoved = 1, PerDegreeOffSquare = 0.6, PerBlockOfWater = 0.7, PerSteeperRun = 5, PerBlockOfDetour = 0.5;
        /// <summary>A road that finds no way to the bridge costs more than any move: such a place is only taken where no other
        /// joins all roads.</summary>
        public const double RoadNotLed = 200;
        // Places tried with all their roads, and how far apart, in blocks, two lines must lie to be worth both.
        const int MostTried = 16, LinesApart = 3;
        // The ramps' runs tried, gentlest first, down to the rules' steepest.
        const double RunStep = 0.5;

        /// <summary>The cheapest place with its bridge and roads, or null with the reason.</summary>
        Site BestPlace(PlanWindow w, BridgePlaces river, Recorded c, List<RoadLine> lines, HashSet<(int, int)> bridgeColumns, HashSet<(int, int)> wayColumns, out string refused)
        {
            refused = "no line crosses the river";
            var own = lines.Find(l => l.PlaceOf(c.At.Tile, c.At.Piece, c.OnPiece) >= 0);
            if (own == null) { refused = "its road is taken by another bridge"; return null; }
            double at = own.PlaceOf(c.At.Tile, c.At.Piece, c.OnPiece);
            if (own.Gone.Exists(g => at >= g.From && at <= g.To)) { refused = "its road is taken by another bridge"; return null; }
            var sharing = Sharing(c, river, lines);
            int width = Math.Max(own.Way.Width, rules.BridgeMinWidth), side = own.Way.Width / 2;
            foreach (var s in sharing) side = Math.Max(side, s.Line.Way.Width / 2);

            var places = river.PlacesAcrossRiver(width);
            river.NotWiderThanRiver(places);
            static double First(BridgePlaces.Place p) => PerBlockMoved * p.Moved + PerBlockOfWater * p.Water;
            places = places.OrderBy(First).ThenBy(p => p.AlongX ? 0 : 1).ThenBy(p => p.Line).ThenBy(p => p.Lo).ToList();

            // from each half of the road to all land: no way to a foot can cost less
            DryWays up = null, down = null;
            var walk = new DryWays(w, false);
            var from = new[] { new DryWays(w, true), new DryWays(w, true) };
            var open = new PriorityQueue<(BridgePlaces.Place Place, RoadBridges.Bridge Bridge, double Cost), (double, int)>();
            var tried = new List<BridgePlaces.Place>();
            var why = new Dictionary<string, int>();
            void Refuse(string reason) => why[reason] = why.GetValueOrDefault(reason) + 1;
            Site best = null;
            int next = 0;
            while (tried.Count < MostTried)
            {
                double unseen = next < places.Count ? First(places[next]) : double.PositiveInfinity;
                double seen = open.TryPeek(out _, out var first) ? first.Item1 : double.PositiveInfinity;
                if (double.IsInfinity(Math.Min(unseen, seen)) || best != null && best.Cost <= Math.Min(unseen, seen)) break;
                if (unseen < seen)
                {
                    var p = places[next++];
                    var b = GentlestRamps(w, p, width, out double steeper, out string no);
                    if (b == null) { Refuse(no); continue; }
                    if (ColumnsOf(b, 1).Any(x => bridgeColumns.Contains(x) || wayColumns.Contains(x))) { Refuse("another bridge is in the way"); continue; }
                    if (!river.SquareEnoughToRiver(b, out double offSquare)) { Refuse("too slanted"); continue; }
                    if (up == null)
                    {
                        (up, down) = (new DryWays(w, false), new DryWays(w, false));
                        int most = (int)(DryWays.Block * (RoadsToFeet.MostTakenBack + RoadsToFeet.LongestDetour));
                        up.FromPlaces(HalfRoad(lines, own, at, +1), side + 1, most);
                        down.FromPlaces(HalfRoad(lines, own, at, -1), side + 1, most);
                    }
                    var feet = new BridgeFeet(w, b, side, null, null);
                    if (!Array.TrueForAll(feet.LandingColumn, l => w.In(l.X, l.Z))) { Refuse("too long for the window"); continue; }
                    double detour = Math.Min(LeastDetour(up, feet, 0) + LeastDetour(down, feet, 1), LeastDetour(up, feet, 1) + LeastDetour(down, feet, 0));
                    if (double.IsInfinity(detour)) { Refuse("the road does not change banks"); continue; }
                    double cost = First(p) + steeper + PerDegreeOffSquare * offSquare;
                    open.Enqueue((p, b, cost), (cost + PerBlockOfDetour * detour, next));
                    continue;
                }
                var (place, bridge, sofar) = open.Dequeue();
                if (tried.Exists(t => t.AlongX == place.AlongX && Math.Abs(t.Line - place.Line) < LinesApart && t.Lo < place.Hi && t.Hi > place.Lo)) continue;
                tried.Add(place);
                var site = new Site { Bridge = bridge, Feet = new BridgeFeet(w, bridge, side, from, (x, z) => bridgeColumns.Contains((x, z))) };
                if (!BridgePlaces.FeetOnTwoBanks(walk, site.Feet.LandingColumn[0], site.Feet.LandingColumn[1], side + 1)) { Refuse("both feet on one bank"); continue; }
                site.Roads = new RoadsToFeet(w, rules, lines, site.Feet);
                if (!site.Roads.Lead(own, at, sharing)) { Refuse("the road does not change banks"); continue; }
                site.Cost = sofar + PerBlockOfDetour * site.Roads.Detour + RoadNotLed * site.Roads.NotLed;
                if (best != null && site.Cost >= best.Cost) continue;
                site.Ways = new NewWays(w, data, rules, site.Feet).Draw(site.Roads.Ways, own.Way);
                if (site.Ways == null) { Refuse("a way steeper than stairs"); continue; }
                best = site;
            }
            if (best == null && why.Count > 0) refused = string.Join(", ", why.OrderByDescending(r => r.Value).Select(r => r.Key + " " + r.Value));
            return best;
        }

        RoadBridges.Bridge GentlestRamps(PlanWindow w, BridgePlaces.Place p, int width, out double cost, out string refused)
        {
            cost = 0;
            refused = "";
            for (double run = rules.ApproachRun; run >= rules.SteepestRun; run -= RunStep)
            {
                var b = StraightBridge.Build(w, rules, p.AlongX, p.Line, p.Lo, p.Hi, width, run, out refused);
                cost = PerSteeperRun * (rules.ApproachRun - run);
                if (b != null) return b;
            }
            return null;
        }

        static double LeastDetour(DryWays half, BridgeFeet feet, int foot)
        {
            int cost = half.CostBeside(feet.LandingColumn[foot].X, feet.LandingColumn[foot].Z);
            double detour = cost == DryWays.Unreached ? double.PositiveInfinity : cost / (double)DryWays.Block - RoadsToFeet.MostTakenBack;
            return detour > RoadsToFeet.LongestDetour ? double.PositiveInfinity : Math.Max(0, detour);
        }

        // Half the road's columns out from the crossing, also past its junctions; each cheaper by the road it lies back.
        static IEnumerable<(int X, int Z, int Cost)> HalfRoad(List<RoadLine> lines, RoadLine own, double at, int dir)
        {
            var next = new Queue<(RoadLine Line, double At, int Dir, double Gone)>();
            var seen = new HashSet<(RoadLine, int)>();
            next.Enqueue((own, at, dir, 0));
            while (next.Count > 0)
            {
                var (line, t, d, gone) = next.Dequeue();
                double left = d > 0 ? line.Length - t : t;
                for (double u = 0; u <= left && gone + u <= RoadsToFeet.MostTakenBack; u++)
                {
                    var p = line.At(t + d * u);
                    yield return ((int)Math.Floor(p.X), (int)Math.Floor(p.Z), (int)(DryWays.Block * (RoadsToFeet.MostTakenBack - gone - u)));
                }
                if (gone + left > RoadsToFeet.MostTakenBack || !seen.Add((line, d))) continue;
                var end = d > 0 ? line.End : line.Start;
                foreach (var o in lines)
                {
                    double m = o.Nearest(end, out double apart);
                    if (o == line || apart > RoadsToFeet.TownStreets) continue;
                    next.Enqueue((o, m, 1, gone + left));
                    next.Enqueue((o, m, -1, gone + left));
                }
            }
        }

        // Blocks from a crossing to the river for it to be this river's.
        const int AtRiver = 8;

        // The other roads whose recorded crossing, of any kind, this bridge serves.
        List<(RoadLine Line, double At)> Sharing(Recorded c, BridgePlaces river, List<RoadLine> lines)
        {
            var found = new List<(RoadLine, double)>();
            foreach (var o in Within(c.X - Share, c.Z - Share, c.X + Share, c.Z + Share))
            {
                if (o.At == c.At || !SharesBridge(o, c) || !NearRiver(o)) continue;
                foreach (var l in lines)
                    if (l.PlaceOf(o.At.Tile, o.At.Piece, o.OnPiece) is >= 0 and var at) { found.Add((l, at)); break; }
            }
            return found;

            bool NearRiver(Recorded o)
            {
                for (int dz = -AtRiver; dz <= AtRiver; dz++)
                    for (int dx = -AtRiver; dx <= AtRiver; dx++)
                        if (river.IsRiver((int)Math.Floor(o.X) + dx, (int)Math.Floor(o.Z) + dz)) return true;
                return false;
            }
        }
    }
}
