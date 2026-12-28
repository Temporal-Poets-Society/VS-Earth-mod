using System;
using System.Collections.Generic;

namespace EarthMap.Core
{
    /// <summary>
    /// Scattered spots, laid as vanilla lays its ore maps: rich and poor corners every 256 blocks by chance, smooth between them.
    /// The level of the ground and the settings say how often; a spot holds what vanilla's spot of that ore holds.
    /// </summary>
    public sealed class ScatteredSpots
    {
        const int Chunk = 32;
        /// <summary>Blocks between two corners of vanilla's ore map.</summary>
        const int Corner = 256;
        /// <summary>Of 1,024 of vanilla's corners 30 are full, 75 more lie between 75 and 175 of 255, and 85 more between 20 and 40.</summary>
        const double Full = 30 / 1024.0, Good = 105 / 1024.0, Poor = 190 / 1024.0;
        /// <summary>More bodies in one chunk than this only a mistaken setting asks for: a full map holds no more.</summary>
        const int MostBodies = 1000;
        /// <summary>A corner at sea looks for land at places this many blocks apart, so far to each side (<see cref="LandOf"/>). Land a corner apart or more gets nothing from it.</summary>
        const int Look = 32, Far = Corner - Look;
        static readonly (int X, int Z)[] Around = NearestFirst();
        const int CornerSalt = 11, ValueSalt = 12, TriesSalt = 13, SpotSalt = 14;

        readonly RealOreKind[] kinds;
        readonly RealOreSettings settings;
        readonly RealOreLevels levels;
        readonly CoalOfBasin coal;
        readonly DirectionOfLand directions;
        readonly EarthGeometry geometry;
        readonly long seed;
        readonly JumpLine line;
        /// <summary>By kind: its map, the chance of each level of ground, bodies begun in a chunk where the map is full, its farthest reach.</summary>
        readonly int[] map;
        readonly double[][] chance;
        readonly double[] bodies, reach;
        readonly bool[] limited;
        readonly BoundedCache<(int, int, int), float> corners = new(200_000);
        readonly BoundedCache<(int, int), (double Lat, double Lon)?> lands = new(50_000);
        readonly BoundedCache<(int, int, int), RealOreBody[]> made = new(20_000);

        internal ScatteredSpots(RealOreKind[] kinds, RealOreSettings settings, IReadOnlyDictionary<string, VanillaSpot> vanilla, RealOreLevels levels, CoalOfBasin coal,
            DirectionOfLand directions, EarthGeometry geometry, long seed, double[] meanBlocks)
        {
            this.kinds = kinds; this.settings = settings; this.levels = levels; this.coal = coal; this.directions = directions; this.geometry = geometry; this.seed = seed; line = new JumpLine(geometry);
            int n = kinds.Length;
            map = new int[n]; chance = new double[n][]; bodies = new double[n]; reach = new double[n]; limited = new bool[n];
            for (int k = 0; k < n; k++)
            {
                var spot = vanilla[kinds[k].Resource];
                map[k] = levels.Map(kinds[k].Map);
                if (map[k] < 0) throw new InvalidOperationException("no map of levels named " + kinds[k].Map);
                chance[k] = new double[4];
                for (int level = 0; level < 4; level++) chance[k][level] = settings.Chance(kinds[k], (RealOreLevel)level) * spot.Maps;
                double wanted = spot.Blocks * settings.ScatteredAmount(kinds[k]), most = MostBodies * meanBlocks[k];
                limited[k] = wanted > most;
                BlocksAtFull.Add(Math.Min(wanted, most));
                bodies[k] = BlocksAtFull[k] / meanBlocks[k];
                reach[k] = BodyShape.MostReach(kinds[k].Scattered, settings);
            }
        }

        /// <summary>By kind: ore blocks per chunk where the ore map is full and all the rock is right.</summary>
        internal List<double> BlocksAtFull { get; } = new();

        internal bool IsLimited(int kind) => limited[kind];

        /// <summary>How often: the ore map of a kind at one corner, 0 to 1.</summary>
        double CornerValue(int kind, int i, int j)
        {
            i += line.ToRing(i * (double)Corner) / Corner;
            if (corners.TryGetValue((kind, i, j), out float known)) return known;
            double value = 0;
            if (LandOf(i, j) is { } at)
            {
                var level = levels.At(map[kind], at.Lat, at.Lon);
                if (level != RealOreLevel.Cannot && kinds[kind].Coal is string own && coal.At(at.Lat, at.Lon) != own) level = RealOreLevel.Cannot;
                double times = chance[kind][(int)level] * (levels.IsIceLand(at.Lat, at.Lon) ? settings.IceLands : 1), number = StableHash.Unit(seed, i, kinds[kind].Salt, j, CornerSalt), size = StableHash.Unit(seed, i, kinds[kind].Salt, j, ValueSalt);
                if (number < Full * times) value = 1;
                else if (number < Good * times) value = (75 + 100 * size) / 255;
                else if (number < Poor * times) value = (20 + 20 * size) / 255;
            }
            corners.Set((kind, i, j), (float)value);
            return (float)value;
        }

        /// <summary>The ground that decides at a corner: its own, or for a corner at sea the nearest land within the next corners (EA-0419), so that
        /// small islands and coasts have as much ore as the same ground inland. Null off the map.</summary>
        (double Lat, double Lon)? LandOf(int i, int j)
        {
            if (lands.TryGetValue((i, j), out var known)) return known;
            double x = i * (double)Corner, z = j * (double)Corner; var own = geometry.ToGeo(x, z);
            (double Lat, double Lon)? found = own.InGutter || own.BeyondPole ? null : (own.Lat, own.Lon);
            if (found != null && !levels.IsLand(own.Lat, own.Lon))
                foreach (var (dx, dz) in Around)
                {
                    var at = geometry.ToGeo(x + dx, z + dz);
                    if (at.InGutter || at.BeyondPole || !levels.IsLand(at.Lat, at.Lon)) continue;
                    found = (at.Lat, at.Lon); break;
                }
            lands.Set((i, j), found);
            return found;
        }

        static (int X, int Z)[] NearestFirst()
        {
            var all = new List<(int X, int Z)>();
            for (int x = -Far; x <= Far; x += Look) for (int z = -Far; z <= Far; z += Look) if (x != 0 || z != 0) all.Add((x, z));
            all.Sort((a, b) => (a.X * a.X + a.Z * a.Z, a.X, a.Z).CompareTo((b.X * b.X + b.Z * b.Z, b.X, b.Z)));
            return all.ToArray();
        }

        /// <summary>The ore map of a kind at any place, 0 to 1: smooth between its four corners.</summary>
        public double MapAt(int kind, double x, double z)
        {
            int i = (int)Math.Floor(x / Corner), j = (int)Math.Floor(z / Corner);
            double a = CornerValue(kind, i, j), b = CornerValue(kind, i + 1, j), c = CornerValue(kind, i, j + 1), d = CornerValue(kind, i + 1, j + 1);
            if (a + b + c + d == 0) return 0;
            double u = Smooth(x / Corner - i), v = Smooth(z / Corner - j);
            return (a + (b - a) * u) * (1 - v) + (c + (d - c) * u) * v;
        }

        static double Smooth(double t) => t * t * (3 - 2 * t);

        /// <summary>The bodies that reach into a chunk: each chunk near it begins its own, the same whoever asks.</summary>
        internal void Reaching(int chunkX, int chunkZ, IRockBelow rock, List<RealOreBody> found)
        {
            int x0 = chunkX * Chunk, z0 = chunkZ * Chunk;
            for (int kind = 0; kind < kinds.Length; kind++)
            {
                int far = (int)Math.Ceiling(reach[kind] / Chunk);
                if (!AnyCorner(kind, x0 - far * Chunk, z0 - far * Chunk, x0 + (far + 1) * Chunk, z0 + (far + 1) * Chunk)) continue;
                for (int cx = chunkX - far; cx <= chunkX + far; cx++)
                {
                    int toRing = line.ToRing(cx * (double)Chunk);
                    for (int cz = chunkZ - far; cz <= chunkZ + far; cz++)
                        foreach (var body in BegunIn(kind, cx + toRing / Chunk, cz, rock))
                            if (body.MovedBy(-toRing) is var here && here.Crosses(x0, z0, x0 + Chunk - 1, z0 + Chunk - 1)) found.Add(here);
                }
            }
        }

        bool AnyCorner(int kind, int x0, int z0, int x1, int z1)
        {
            for (int i = x0 >> 8; i <= (x1 >> 8) + 1; i++)
                for (int j = z0 >> 8; j <= (z1 >> 8) + 1; j++)
                    if (CornerValue(kind, i, j) > 0) return true;
            return false;
        }

        /// <summary>How much: so many bodies begin in a chunk that they hold what vanilla's spot does.</summary>
        RealOreBody[] BegunIn(int kind, int cx, int cz, IRockBelow rock)
        {
            if (made.TryGetValue((kind, cx, cz), out var known)) return known;
            double tries = MapAt(kind, cx * Chunk + Chunk / 2, cz * Chunk + Chunk / 2) * bodies[kind];
            int count = (int)tries + (StableHash.Unit(seed, cx, kinds[kind].Salt, cz, TriesSalt) < tries % 1 ? 1 : 0);
            var list = new List<RealOreBody>(count);
            for (int n = 0; n < count; n++) if (Body(kind, cx, cz, n, rock) is { } body) list.Add(body);
            var found = list.Count == 0 ? Array.Empty<RealOreBody>() : list.ToArray();
            made.Set((kind, cx, cz), found);
            return found;
        }

        /// <summary>One body at a place and depth by chance; none where that depth is not its rock, so that rare rock gives little ore.</summary>
        RealOreBody Body(int kind, int cx, int cz, int n, IRockBelow rock)
        {
            var k = kinds[kind];
            long own = seed ^ (long)k.Salt << 20;
            var draws = new Draws(own, cx, n, cz);
            double x = cx * Chunk + draws.Next() * Chunk, z = cz * Chunk + draws.Next() * Chunk, drawn = k.Scattered.Top.At(draws.Next()), grade = draws.Next();
            var at = geometry.ToGeo(x, z);
            if (at.InGutter || at.BeyondPole || !rock.IsLand(x, z) || !rock.IsRight(kind, x, z, (int)(drawn + k.Scattered.Tall.Middle / 2))) return null;
            var direction = directions.At(at.Lat, at.Lon, null, new Draws(own, (int)Math.Round(x / Corner), SpotSalt, (int)Math.Round(z / Corner)), draws);
            var shape = new BodyShape(k.Scattered, settings, 1, direction.Side, draws.Second());
            int top = DepthInRightRock.Choose(rock, kind, k.Scattered, x, z, drawn, shape.Layers);
            return new RealOreBody(kind, x, z, top, shape, direction, k.Scattered.Filled, grade, own + n);
        }
    }
}
