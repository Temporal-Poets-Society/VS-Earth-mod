using System;

namespace EarthMap.Core
{
    /// <summary>The questions the ore rules ask about the ground of the world.</summary>
    public interface IRockBelow
    {
        bool IsLand(double x, double z);
        /// <summary>Is the block this deep below the ground rock that this kind of deposit may replace?</summary>
        bool IsRight(int kind, double x, double z, int depth);
    }

    /// <summary>How deep: a body lies where its own rock is.</summary>
    public static class DepthInRightRock
    {
        /// <summary>A depth counts as good as the best one when it has this share of its right rock: the drawn depth then decides.</summary>
        const double AsGood = .9;

        /// <summary>The depth of a body's top: within the kind's range, the one nearest to the drawn depth where most of its layers are right rock.</summary>
        public static int Choose(IRockBelow rock, int kind, RealOreKind.Size size, double x, double z, double drawn, int layers)
        {
            int from = (int)size.Top.From, to = Math.Max(from, (int)size.Top.To), start = Math.Clamp((int)drawn, from, to);
            var right = new int[to - from + 2];             // how many layers are right rock with the top at each depth
            int now = 0, best = 0;
            for (int depth = from; depth < to + layers; depth++)
            {
                if (rock.IsRight(kind, x, z, depth)) now++;
                int top = depth - layers + 1;
                if (top >= from) { right[top - from] = now; best = Math.Max(best, now); if (rock.IsRight(kind, x, z, top)) now--; }
            }
            if (best == 0) return start;
            for (int step = 0; ; step++)
            {
                if (start - step >= from && right[start - step - from] >= AsGood * best) return start - step;
                if (start + step <= to && right[start + step - from] >= AsGood * best) return start + step;
            }
        }

        /// <summary>The share of right rock in the depths a body of this size may lie at, each depth as often as bodies reach it. Rock at <paramref name="floor"/> blocks below the
        /// ground and deeper does not count: the rock floor, where nothing is laid.</summary>
        public static double Share(IRockBelow rock, int kind, RealOreKind.Size size, double x, double z, int floor = int.MaxValue)
        {
            const int Step = 2;
            double right = 0, all = 0;
            for (int depth = (int)size.Top.From; depth < size.Top.To + size.Tall.Middle; depth += Step)
            {
                // tops are drawn evenly: so many of them lie above this depth and within a body's height of it
                double bodies = Math.Min(depth, size.Top.To) - Math.Max(depth - size.Tall.Middle, size.Top.From) + 1;
                all += bodies;
                if (depth < floor && rock.IsRight(kind, x, z, depth)) right += bodies;
            }
            return all > 0 ? right / all : 0;
        }
    }

    /// <summary>Which way a body points, along the x and z of the world, and to which side it leans (1 or -1).</summary>
    public readonly record struct BodyDirection(double X, double Z, int Side);

    /// <summary>Which way: veins and beds run the way the land runs, or as the mine's record says; chance turns each place a little.</summary>
    public sealed class DirectionOfLand
    {
        /// <summary>Degrees by which chance turns a whole place: half of the guesses were off by 29 degrees or less against 228 mines.</summary>
        const double PlaceTurn = 30;
        /// <summary>Degrees by which the bodies of one place differ.</summary>
        const double BodyTurn = 8;
        readonly RealOreDirections directions;
        readonly EarthGeometry geometry;

        public DirectionOfLand(RealOreDirections directions, EarthGeometry geometry) { this.directions = directions; this.geometry = geometry; }

        /// <param name="recorded">The direction of the mine in compass degrees, if it is on record.</param>
        /// <param name="place">Chance numbers of the place: the same for all its bodies.</param>
        /// <param name="body">Chance numbers of the body.</param>
        internal BodyDirection At(double lat, double lon, double? recorded, Draws place, Draws body)
        {
            double turn = place.Next() * 2 - 1, any = place.Next() * 180;
            int side = place.Next() < .5 ? 1 : -1;
            double degrees = recorded ?? (directions.At(lat, lon) is double land ? land + turn * PlaceTurn : any);
            degrees += (body.Next() * 2 - 1) * BodyTurn;
            // the world keeps a degree of longitude equally wide everywhere, so directions stretch to the east as the land does
            double a = degrees * Math.PI / 180, x = Math.Sin(a) / Math.Max(.05, Math.Cos(lat * Math.PI / 180)) * geometry.BlocksPerDegreeX, z = -Math.Cos(a) * geometry.BlocksPerDegreeZ;
            double length = Math.Sqrt(x * x + z * z);
            return new BodyDirection(x / length, z / length, side);
        }
    }

    /// <summary>One body of ore in the ground: its kind, middle, depth, shape, direction and grade.</summary>
    public sealed class RealOreBody
    {
        public enum Part { Rock, Ore, Rest }

        const int FilledSalt = 71;
        readonly double x, z, filled;
        readonly BodyDirection direction;
        readonly BodyShape shape;
        readonly long seed;
        /// <summary>Blocks it was moved along x, across the jump line.</summary>
        int moved;

        public int Kind { get; }
        /// <summary>The depth of its top below the ground above each of its blocks.</summary>
        public int Top { get; }
        public int Bottom => Top + shape.Layers - 1;
        /// <summary>0 to 1: which of the kind's grades, all equally common.</summary>
        public double Grade { get; }
        public double X => x + moved;
        public double Z => z;
        public double Reach => shape.Reach;

        internal RealOreBody(int kind, double x, double z, int top, BodyShape shape, BodyDirection direction, double filled, double grade, long seed)
        { Kind = kind; this.x = x; this.z = z; Top = top; this.shape = shape; this.direction = direction; this.filled = filled; Grade = grade; this.seed = seed; }

        /// <summary>The same body so many blocks along x.</summary>
        internal RealOreBody MovedBy(int blocks)
        {
            if (blocks == 0) return this;
            var body = (RealOreBody)MemberwiseClone();
            body.moved += blocks;
            return body;
        }

        public bool Crosses(int x0, int z0, int x1, int z1) => X + Reach >= x0 && X - Reach <= x1 + 1 && z + Reach >= z0 && z - Reach <= z1 + 1;

        /// <summary>What the block this deep below the ground is. Only right rock turns into ore: the caller checks the rock.</summary>
        public Part At(int blockX, int blockZ, int depth)
        {
            blockX -= moved;
            double dx = blockX + .5 - x, dz = blockZ + .5 - z;
            if (!shape.Holds(dx * direction.X + dz * direction.Z, dz * direction.X - dx * direction.Z, depth - Top)) return Part.Rock;
            return filled >= 1 || StableHash.Unit(seed, blockX, depth, blockZ, FilledSalt) < filled ? Part.Ore : Part.Rest;
        }
    }
}
