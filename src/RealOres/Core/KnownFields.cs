using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace EarthMap.Core
{
    /// <summary>
    /// Known places: each has its ore for certain, an amount in blocks by its size, the same at every world scale. Which kinds it
    /// holds is known from the start, and the spots where they may lie; which of them it is, the rock says when a chunk near one with
    /// its rock is first made.
    /// </summary>
    public sealed class KnownFields
    {
        /// <summary>One kind of ore at one place: its middle, its ore blocks and the bodies they make.</summary>
        public sealed class Field
        {
            public RealOrePlace Place { get; init; }
            public int Kind { get; init; }
            public double X { get; init; }
            public double Z { get; init; }
            /// <summary>The share of right rock in its depths.</summary>
            public double Rock { get; init; }
            public double Blocks { get; init; }
            public int Bodies { get; init; }
            internal double Shrink { get; init; }
            internal int Number { get; init; }
            /// <summary>Blocks from its middle to the edge of its outermost bodies.</summary>
            public double Edge { get; init; }
        }

        /// <summary>A place with the kinds of one ore that share it, and how far their ore may reach from the spot it lies at.</summary>
        sealed record Shared(RealOrePlace Place, int[] Kinds, double X, double Z, double Reach);

        /// <summary>The spots where the ore of a place may lie, the nearest to its middle first: those within its kilometres, then those a small place turns to when they have
        /// none of its rock. NaN outside the world.</summary>
        sealed class Spots
        {
            public double[] X, Z;
            public int Within;
            /// <summary>The spots seen to have none of the place's rock: by a chunk, and by the pick, whose heights may not be exact.</summary>
            public bool[] Bare, ReadBare;
        }

        /// <summary>Neighbours in a field never line up: the golden angle between two bodies, the golden ratio between their depths.</summary>
        static readonly double Turn = Math.PI * (3 - Math.Sqrt(5)), Step = (Math.Sqrt(5) - 1) / 2;
        const double KmPerDegree = 111;
        /// <summary>A place on an islet, with its middle at sea or without any of its rock looks this far.</summary>
        const double OutsideKm = 16;
        /// <summary>The ground of a place is looked at in at most so many spots, 8 blocks or more apart.</summary>
        const int MostSpots = 120;
        const double SpotApart = 8;
        /// <summary>More bodies than this only a mistaken setting asks for: a place holds no more.</summary>
        const int MostBodies = 2000;
        const int PlaceSalt = 21, BodySalt = 22;

        readonly RealOreKind[] kinds;
        readonly RealOreSettings settings;
        readonly DirectionOfLand directions;
        readonly EarthGeometry geometry;
        readonly long seed;
        readonly JumpLine line;
        readonly double[] meanBlocks, reach;
        readonly List<Shared> places = new();
        /// <summary>The places that may reach into each square of the world.</summary>
        readonly Dictionary<(int, int), List<int>> near = new();
        readonly double square;
        /// <summary>The fields of each place as the chunks see them, and as the pick read them where no chunk has asked yet.</summary>
        readonly BoundedCache<int, Field[]> planned = new(20_000), read = new(5_000);
        /// <summary>At most 4 KB a place: 18 MB when full.</summary>
        readonly BoundedCache<int, Spots> spots = new(4_000);
        readonly BoundedCache<(int, int, int), RealOreBody> made = new(8_000);

        internal KnownFields(RealOreKind[] kinds, RealOreSettings settings, RealOrePlaces list, DirectionOfLand directions, EarthGeometry geometry, long seed, double[] meanBlocks)
        {
            this.kinds = kinds; this.settings = settings; this.directions = directions; this.geometry = geometry; this.seed = seed; this.meanBlocks = meanBlocks; line = new JumpLine(geometry);
            reach = kinds.Select(k => BodyShape.MostReach(k.Known, settings)).ToArray();
            square = Math.Clamp(25 / KmPerDegree * geometry.BlocksPerDegreeZ, 512, 4096);
            var ores = Enumerable.Range(0, kinds.Length).GroupBy(k => (kinds[k].Map, kinds[k].Coal, kinds[k].Resource)).OrderBy(g => g.Key.ToString(), StringComparer.Ordinal);
            foreach (var ore in ores)
            {
                var (map, coal, _) = ore.Key;
                var found = coal != null ? list.Coalfields.GetValueOrDefault(coal) : list.ByMap.GetValueOrDefault(map);
                var words = kinds.Where(k => k.Map == map).SelectMany(k => k.Named).ToArray();
                foreach (var place in found ?? Array.Empty<RealOrePlace>())
                    if (place.IsKnown) Add(place, ore.Where(k => HoldsKind(place.Name, kinds[k].Named, words)).ToArray());
            }
        }

        /// <summary>Does a place of this name hold a kind that needs words of it? Words of other kinds shut it out; a name without any lets all in.</summary>
        static bool HoldsKind(string name, string[] needs, string[] words)
        {
            var said = words.Where(w => Regex.IsMatch(name, @"\b" + Regex.Escape(w), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)).ToArray();
            return said.Length == 0 || needs.Length == 0 || needs.Any(said.Contains);
        }

        void Add(RealOrePlace place, int[] holds)
        {
            if (holds.Length == 0) return;
            geometry.FromGeo(place.Lat, place.Lon, out double x, out double z);
            double field = holds.Max(k => EdgeOf(k, BodiesOf(k, settings.KnownAmount(kinds[k], place.Size)).Count)), km = Math.Max(place.Km, OutsideKm);
            double across = km / KmPerDegree / Narrow(place.Lat) * geometry.BlocksPerDegreeX + field, down = km / KmPerDegree * geometry.BlocksPerDegreeZ + field;
            // a place by the jump line may find its rock on the other side of it
            foreach (int lap in line.Laps)
                if (lap == 0 || line.Touches(x + lap - across, x + lap + across))
                    for (int i = Square(x + lap - across); i <= Square(x + lap + across); i++)
                        for (int j = Square(z - down); j <= Square(z + down); j++)
                        {
                            if (!near.TryGetValue((i, j), out var here)) near[(i, j)] = here = new List<int>();
                            here.Add(places.Count);
                        }
            places.Add(new Shared(place, holds, x, z, field));
        }

        int Square(double at) => (int)Math.Floor(at / square);
        static double Narrow(double lat) => Math.Max(.05, Math.Cos(lat * Math.PI / 180));

        double Most(int kind) => MostBodies * meanBlocks[kind];
        internal bool IsLimited(int kind) => settings.KnownAmount(kinds[kind], 3) > Most(kind);

        /// <summary>Form: how many bodies make up an amount, and how much a single one shrinks when it alone is too much.</summary>
        (int Count, double Shrink) BodiesOf(int kind, double blocks)
        {
            double exact = blocks / meanBlocks[kind];
            int count = (int)Math.Clamp(Math.Round(exact), 1, MostBodies);
            return (count, count == 1 ? Math.Min(1, Math.Cbrt(exact)) : 1);
        }

        /// <summary>Form: how far from the middle the i-th body lies, so that all lie evenly.</summary>
        double Away(int kind, int i) => kinds[kind].Known.Apart * Math.Sqrt(i / Math.PI);
        double EdgeOf(int kind, int count) => Away(kind, count - 1) + reach[kind];

        /// <summary>The fields that may reach into a box of the world.</summary>
        public IEnumerable<Field> Near(double x0, double z0, double x1, double z1, IRockBelow rock, bool keep)
        {
            var seen = new HashSet<int>();
            for (int i = Square(x0); i <= Square(x1); i++)
                for (int j = Square(z0); j <= Square(z1); j++)
                    if (near.TryGetValue((i, j), out var here))
                        foreach (int p in here)
                        {
                            if (!seen.Add(p)) continue;
                            if (!IsPlanned(p, keep, out var fields))
                            {
                                if (!MayReach(p, x0, z0, x1, z1, rock, keep)) continue;
                                fields = PlanOf(p, rock, keep);
                            }
                            foreach (var f in fields)
                                if (f.X + f.Edge >= x0 && f.X - f.Edge <= x1 && f.Z + f.Edge >= z0 && f.Z - f.Edge <= z1) yield return f;
                        }
        }

        /// <summary>The same, also from the other side of the jump line: a field lies at its place less <c>Lap</c> blocks.</summary>
        internal IEnumerable<(Field Field, int Lap)> Here(double x0, double z0, double x1, double z1, IRockBelow rock, bool keep)
        {
            foreach (int lap in line.Laps)
                foreach (var f in Near(x0 + lap, z0, x1 + lap, z1, rock, keep)) yield return (f, lap);
        }

        bool IsPlanned(int place, bool keep, out Field[] fields) => planned.TryGetValue(place, out fields) || !keep && read.TryGetValue(place, out fields);

        /// <summary>May a field of this place reach into a box? Only from a spot near the box that has its rock. Most places have none, and need no look at all their other spots.</summary>
        bool MayReach(int place, double x0, double z0, double x1, double z1, IRockBelow rock, bool keep)
        {
            var shared = places[place];
            var at = SpotsOf(place);
            for (int i = 0; i < at.X.Length; i++)
            {
                if (!(at.X[i] + shared.Reach >= x0 && at.X[i] - shared.Reach <= x1 && at.Z[i] + shared.Reach >= z0 && at.Z[i] - shared.Reach <= z1) || IsBare(at, i, keep)) continue;
                foreach (int kind in shared.Kinds)
                    if (RockAt(kind, at.X[i], at.Z[i], rock) > 0) return true;
                (keep ? at.Bare : at.ReadBare)[i] = true;
            }
            return false;
        }

        static bool IsBare(Spots at, int i, bool keep) => at.Bare[i] || !keep && at.ReadBare[i];

        /// <summary>The fields of one place. <paramref name="keep"/>: for a chunk, whose thread waits for exact heights, because all chunks must
        /// see the same plan. The pick does not wait, so what it finds is kept apart.</summary>
        Field[] PlanOf(int place, IRockBelow rock, bool keep)
        {
            var shared = places[place];
            var at = SpotsOf(place);
            var right = RightSpots(shared.Kinds, at, 0, at.Within, rock, keep);
            if (right.Length == 0) right = RightSpots(shared.Kinds, at, at.Within, at.X.Length, rock, keep);
            double all = right.Sum(s => s.Rock);
            var fields = right.Select(s =>
            {
                double blocks = Math.Min(Most(s.Kind), settings.KnownAmount(kinds[s.Kind], shared.Place.Size) * s.Rock / all);
                var (count, shrink) = BodiesOf(s.Kind, blocks);
                return new Field { Place = shared.Place, Kind = s.Kind, Number = place, X = at.X[s.Spot], Z = at.Z[s.Spot], Rock = s.Rock, Blocks = blocks, Bodies = count, Shrink = shrink, Edge = EdgeOf(s.Kind, count) };
            }).Where(f => f.Blocks > 0).ToArray();
            (keep ? planned : read).Set(place, fields);
            return fields;
        }

        /// <summary>Certain: each kind lies at the place's middle, or at the nearest of these spots with enough right rock, or else at the best. Without those that find none.</summary>
        (int Kind, int Spot, double Rock)[] RightSpots(int[] holds, Spots at, int from, int to, IRockBelow rock, bool keep)
        {
            var best = holds.Select(k => (Kind: k, Spot: -1, Rock: 0.0)).ToArray();
            int open = best.Length;
            for (int i = from; i < to && open > 0; i++)
            {
                if (IsBare(at, i, keep)) continue;
                for (int k = 0; k < best.Length; k++)
                {
                    if (IsEnough(best[k].Rock)) continue;
                    double share = RockAt(best[k].Kind, at.X[i], at.Z[i], rock);
                    if (share > best[k].Rock) best[k] = (best[k].Kind, i, share);
                    if (IsEnough(best[k].Rock)) open--;
                }
            }
            return best.Where(b => b.Rock > 0).ToArray();
        }
        bool IsEnough(double share) => share > 0 && share >= settings.LeastRock;

        /// <summary>The share of a kind's right rock below a spot; none at sea and outside the world.</summary>
        double RockAt(int kind, double x, double z, IRockBelow rock) => !double.IsNaN(x) && rock.IsLand(x, z) ? DepthInRightRock.Share(rock, kind, kinds[kind].Known, x, z) : 0;

        Spots SpotsOf(int place)
        {
            if (spots.TryGetValue(place, out var known)) return known;
            var of = places[place].Place;
            var all = new List<(double X, double Z)>();
            AddSpots(of, of.Km, all);
            int within = all.Count;
            if (of.Km < OutsideKm) AddSpots(of, OutsideKm, all);
            var at = new Spots { X = all.Select(s => s.X).ToArray(), Z = all.Select(s => s.Z).ToArray(), Within = within, Bare = new bool[all.Count], ReadBare = new bool[all.Count] };
            spots.Set(place, at);
            return at;
        }

        void AddSpots(RealOrePlace place, double km, List<(double X, double Z)> all)
        {
            double blocks = km / KmPerDegree * geometry.BlocksPerDegreeZ;
            int count = (int)Math.Clamp(Math.PI * blocks * blocks / (SpotApart * SpotApart), 12, MostSpots);
            for (int i = 0; i < count; i++)
            {
                double away = km * Math.Sqrt((double)i / count), angle = i * Turn;
                double lat = place.Lat + away * Math.Sin(angle) / KmPerDegree, lon = place.Lon + away * Math.Cos(angle) / (KmPerDegree * Narrow(place.Lat));
                geometry.FromGeo(lat, lon, out double x, out double z);
                var at = geometry.ToGeo(x, z);
                all.Add(at.InGutter || at.BeyondPole ? (double.NaN, double.NaN) : (x, z));
            }
        }

        /// <summary>The bodies of the known places that reach into a chunk.</summary>
        internal void Reaching(int chunkX, int chunkZ, IRockBelow rock, bool keep, List<RealOreBody> found)
        {
            int chunkX0 = chunkX * 32, z0 = chunkZ * 32, z1 = z0 + 31;
            // in the same order for every chunk: where two bodies meet, the first takes the rock
            foreach (var (f, lap) in Here(chunkX0, z0, chunkX0 + 31, z1, rock, keep).OrderBy(f => f.Field.Number).ThenBy(f => f.Field.Kind))
                for (int i = 0; i < f.Bodies; i++)
                {
                    int x0 = chunkX0 + lap, x1 = x0 + 31;
                    double x = f.X + Away(f.Kind, i) * Math.Cos(i * Turn), z = f.Z + Away(f.Kind, i) * Math.Sin(i * Turn), far = reach[f.Kind];
                    if (x + far < x0 || x - far > x1 + 1 || z + far < z0 || z - far > z1 + 1) continue;
                    var body = Body(f, i, x, z, rock, keep);
                    if (body.Crosses(x0, z0, x1, z1)) found.Add(body.MovedBy(-lap));
                }
        }

        RealOreBody Body(Field f, int i, double x, double z, IRockBelow rock, bool keep)
        {
            if (made.TryGetValue((f.Number, f.Kind, i), out var known)) return known;
            var k = kinds[f.Kind];
            long own = seed ^ (long)k.Salt << 20;
            var draws = new Draws(own, (int)Math.Round(f.X), BodySalt + i, (int)Math.Round(f.Z));
            double grade = draws.Next();
            var direction = directions.At(f.Place.Lat, f.Place.Lon, f.Place.Direction, new Draws(own, (int)Math.Round(f.X), -PlaceSalt, (int)Math.Round(f.Z)), draws);
            var shape = new BodyShape(k.Known, settings, f.Shrink, direction.Side, draws.Second());
            int top = DepthInRightRock.Choose(rock, f.Kind, k.Known, x + line.ToRing(x), z, k.Known.Top.At(i * Step % 1), shape.Layers);
            var body = new RealOreBody(f.Kind, x, z, top, shape, direction, k.Known.Filled, grade, own + BodySalt + i);
            if (keep) made.Set((f.Number, f.Kind, i), body);
            return body;
        }

        /// <summary>The places nearest to a point, for the command: name, kinds, and how far.</summary>
        public IEnumerable<(RealOrePlace Place, int[] Kinds, double X, double Z, double Away)> Nearest(double x, double z, int count)
            => places.Select(p => (p.Place, p.Kinds, p.X, p.Z, Away: Math.Sqrt((p.X - x) * (p.X - x) + (p.Z - z) * (p.Z - z)))).OrderBy(p => p.Away).Take(count);

        public int Count => places.Count;
    }
}
