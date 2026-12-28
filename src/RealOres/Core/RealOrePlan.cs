using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace EarthMap.Core
{
    /// <summary>Everything the rules say about the ore of one world: which bodies reach into a chunk, and what the pick reads.</summary>
    public sealed class RealOrePlan
    {
        /// <summary>The rules a new world is made with (EarthParams.RealOres), which name its files (<see cref="RealOreFiles"/>).</summary>
        public const int RulesVersion = 6;
        /// <summary>The oldest rules this build runs: 1 to 4 were in test builds alone, and their files are gone (decisions 0133, 0135). A world of 5
        /// (2.3.0-rc.2 alone) goes on with 6's rock lists and the chances it saved (decision 0137).</summary>
        public const int OldestRulesVersion = 5;
        const int ChunkSide = 32;
        const double ChunkArea = ChunkSide * ChunkSide;

        public RealOreKind[] Kinds { get; }
        public ScatteredSpots Spots { get; }
        public KnownFields Fields { get; }
        readonly JumpLine line;
        /// <summary>The ore blocks one body of each kind holds on average, scattered and at known places.</summary>
        public double[] ScatteredMean { get; }
        public double[] KnownMean { get; }

        public RealOrePlan(IEnumerable<RealOreKind> kinds, RealOreSettings settings, IReadOnlyDictionary<string, VanillaSpot> vanilla, RealOreLevels levels, RealOreDirections directions,
            RealOrePlaces places, EarthGeometry geometry, long seed)
        {
            Kinds = kinds.OrderBy(k => k.Name, StringComparer.Ordinal).ToArray();
            ScatteredMean = new double[Kinds.Length]; KnownMean = new double[Kinds.Length];
            Parallel.For(0, Kinds.Length, k =>
            {
                ScatteredMean[k] = BodyShape.MeanBlocks(Kinds[k].Scattered, settings);
                KnownMean[k] = BodyShape.MeanBlocks(Kinds[k].Known, settings);
            });
            line = new JumpLine(geometry);
            var direction = new DirectionOfLand(directions, geometry);
            Spots = new ScatteredSpots(Kinds, settings, vanilla, levels, new CoalOfBasin(places), direction, geometry, seed, ScatteredMean);
            Fields = new KnownFields(Kinds, settings, places, direction, geometry, seed, KnownMean);
        }

        /// <summary>The kinds whose settings ask for more ore than is ever laid: they get the most, and the pick reads that.</summary>
        public IEnumerable<string> Limited => Kinds.Where((_, k) => Spots.IsLimited(k) || Fields.IsLimited(k)).Select(k => k.Name);

        /// <summary>The bodies that reach into a chunk, those of known places first: where two meet, the first takes the rock. Only where
        /// its own blocks are again right rock for the second, such as white marble, does the second lie in the first.</summary>
        public List<RealOreBody> Reaching(int chunkX, int chunkZ, IRockBelow rock, bool keep = true)
        {
            var found = new List<RealOreBody>();
            int toRing = line.ToRing(chunkX * (double)ChunkSide);
            Fields.Reaching(chunkX + toRing / ChunkSide, chunkZ, rock, keep, found);
            Spots.Reaching(chunkX + toRing / ChunkSide, chunkZ, rock, found);
            return toRing == 0 ? found : found.ConvertAll(body => body.MovedBy(-toRing));
        }

        /// <summary>What the pick reads of each kind in one column: how full its ore map is, 0 to 1, and the ore blocks to expect in the
        /// column. Inside the field of a known place it is full where the column has as much right rock as the place's middle. Scattered
        /// bodies begin on land only, those of a known place also lie under its lakes and bays.</summary>
        /// <param name="floor">How many blocks below the ground the rock floor begins, where nothing is laid.</param>
        public (double Full, double Blocks)[] Reading(double x, double z, IRockBelow rock, int floor = int.MaxValue)
        {
            var read = new (double Full, double Blocks)[Kinds.Length];
            Reading(x, z, rock, floor, read);
            return read;
        }

        /// <param name="read">Takes the reading of each kind, whatever it held before.</param>
        internal void Reading(double x, double z, IRockBelow rock, int floor, (double Full, double Blocks)[] read)
        {
            x += line.ToRing(x);
            Array.Clear(read);
            bool land = rock.IsLand(x, z);
            for (int k = 0; land && k < Kinds.Length; k++)
            {
                double map = Spots.MapAt(k, x, z);
                if (map <= 0) continue;
                double right = map * DepthInRightRock.Share(rock, k, Kinds[k].Scattered, x, z, floor);
                read[k] = (right, right * Spots.BlocksAtFull[k] / ChunkArea);
            }
            foreach (var (f, lap) in Fields.Here(x, z, x, z, rock, keep: false))
            {
                double dx = f.X - lap - x, dz = f.Z - z;
                if (dx * dx + dz * dz > f.Edge * f.Edge) continue;
                double right = Math.Min(1, DepthInRightRock.Share(rock, f.Kind, Kinds[f.Kind].Known, x, z, floor) / f.Rock);
                read[f.Kind] = (Math.Max(read[f.Kind].Full, right), read[f.Kind].Blocks + right * f.Blocks / (Math.PI * f.Edge * f.Edge));
            }
        }
    }
}
