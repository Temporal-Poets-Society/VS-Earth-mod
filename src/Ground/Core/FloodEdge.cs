using System;
using System.Collections.Concurrent;

namespace EarthMap.Core
{
    /// <summary>(EA-0466, flood green rules 4) How a dry land river's flood ends: by the distance to its edge, in blocks, so that soil and
    /// green thin out over a belt a player sees at every scale. In nature that edge is a few metres wide; the belt is for the look. A place's
    /// answer comes from the flood round it alone, not from the order in which land is made.</summary>
    public sealed class FloodEdge
    {
        /// <summary>What the soil does at a place: none, a very poor crust, poor soil, or the flood's own.</summary>
        public enum Soil : byte { None, Barren, Poor, Full }

        /// <summary>Blocks inside the flood from which it is whole, and outside it to which poor and barren soil reach.</summary>
        const double FullFrom = 10, PoorTo = -8, BarrenTo = -26;
        /// <summary>The soil's borders wander this many blocks, in patches of these sizes.</summary>
        const double Wander = 16, WideWander = 10, WidePatch = 24, SmallPatch = 7;
        const int WideSalt = 9801, SmallSalt = 9802;
        /// <summary>(Rules 5) Sand and soil mix at the edge as at a desert's (<see cref="Mixed"/>), nine tenths of it within 33 blocks. Farther than a flood is looked for
        /// (<see cref="FarOff"/>) nothing is known of its edge, so the last hundredths end there. Half and half lies a few blocks outside the flood, where rules 4 had barren soil: the green valley stays about as wide.</summary>
        const double Scatter = 66, Poorer = 15, Outside = 8;
        /// <summary>The mixture's patches are of the first size, their outlines bent by smaller ones, by these shares. Poor and good soil look alike under dry grass, so only
        /// a mixture shows as a change by and by. Single blocks look like faults of the map.</summary>
        const double MixedPatch = 14, MixedSmallPatch = 6, SmallShare = .3, RimPatch = 3, RimShare = .12;
        /// <summary>The patches' pattern is turned against the blocks' grid (a 3-4-5 triangle), or their lobes would lie along it.</summary>
        const double Along = .8, Across = .6;
        const int PatchSalt = 9843, SmallPatchSalt = 9844, RimSalt = 9845;
        /// <summary>Green: from none this far outside to all of it this far inside.</summary>
        const double GreenFrom = -34, GreenAll = 6;
        /// <summary>(Rules 5) The grass thins out before the soil ends, so that no tall grass stands on the islands of soil out in the sand. Trees keep to <see cref="Green"/>: tamarisk and poplar
        /// fringe just that dry margin (with this one, 17 of 18 tamarisks at the Euphrates were gone).</summary>
        const double DryFrom = -14, LushFrom = 16;
        /// <summary>The belt climbs this many blocks above the flood's level; each block more counts as this many blocks farther away, so it
        /// does not climb a valley's walls.</summary>
        const double Climb = 3, FartherPerBlock = 3;

        /// <summary>(EA-0449) In land without soil a lake's green belt gives whole soil from the first share of the belt, poor from the second, barren from the third: some 12, 8 and 6 blocks from the shore on.</summary>
        const double FullBelt = .9, PoorBelt = .35, BarrenBelt = .02;

        /// <summary>Whether a block is flooded, and the height (blocks) the flood stands at there (NaN where none is mapped).</summary>
        public delegate (bool Flooded, double Level) Water(int x, int z);

        /// <summary>The kinds of lattice points. Open water without a mapped flood (the sea, lakes) is neither side of the edge: a delta does not
        /// thin out towards its sea, and a desert's coast is not green.</summary>
        const sbyte Dry = -1, Open = 0, Flooded = 1;
        const int Step = 8, Tile = 64, Reach = 48, Side = Tile / Step + 1, Pad = Reach / Step, Wide = Side + 2 * Pad, MostTiles = 4096;
        /// <summary>The distance outside where no flood is near: as far as is looked.</summary>
        const double FarOff = Step / 2.0 - Reach;
        readonly Water water;
        readonly Func<int, int, bool> open;
        readonly Func<int> missed;
        readonly long seed;
        /// <summary>(EA-0466, flood green rules 5) Sand and soil mix in patches where the flood ends; before, its soil thinned out to one hard line of sand.</summary>
        public bool Mixes { get; }
        /// <summary>By tile: the signed distance and the nearest flood's level at its lattice points; null far from any flood.</summary>
        readonly ConcurrentDictionary<(int, int), float[]> tiles = new();

        /// <param name="open">Whether open water covers a block; asked only near a flood.</param>
        /// <param name="missed">This thread's count of heights still to come (FineElevation.MissedReads): a tile measured without them is not kept.</param>
        public FloodEdge(Water water, Func<int, int, bool> open, Func<int> missed, long seed, bool mixes = false)
        {
            Mixes = mixes;
            this.water = water ?? throw new ArgumentNullException(nameof(water));
            this.open = open ?? throw new ArgumentNullException(nameof(open));
            this.missed = missed ?? throw new ArgumentNullException(nameof(missed));
            this.seed = seed;
        }

        /// <summary>Blocks to the flood's edge: more than 0 inside it, less outside, <see cref="FarOff"/> where none is near.</summary>
        /// <param name="top">The ground's block height.</param>
        public double Distance(double x, double z, double top)
        {
            int tx = (int)Math.Floor(x / Tile), tz = (int)Math.Floor(z / Tile);
            if (!tiles.TryGetValue((tx, tz), out var t))
            {
                int before = missed();
                t = Measure(tx * Tile, tz * Tile);
                if (missed() == before)
                {
                    if (tiles.Count >= MostTiles) tiles.Clear();
                    tiles[(tx, tz)] = t;
                }
            }
            if (t == null) return FarOff;
            double fx = (x - tx * Tile) / Step, fz = (z - tz * Tile) / Step;
            int i = Math.Min((int)fx, Side - 2), j = Math.Min((int)fz, Side - 2);
            fx -= i; fz -= j;
            double d = 0, level = 0, near = 0;
            for (int c = 0; c < 4; c++)
            {
                int k = (j + c / 2) * Side + i + c % 2;
                double part = (c % 2 == 0 ? 1 - fx : fx) * (c / 2 == 0 ? 1 - fz : fz);
                d += part * t[k];
                // (a corner with no flood near has no level: the others give it, the same from both sides of a tile's border)
                if (!float.IsNaN(t[Side * Side + k])) { level += part * t[Side * Side + k]; near += part; }
            }
            if (near <= 0) return Math.Min(d, FarOff);
            // well inside the flood a mound stays green, at its edge high ground is outside it
            double counts = Math.Clamp((FullFrom + Wander - d) / (FullFrom + Wander), 0, 1);
            return Math.Max(FarOff, d - counts * FartherPerBlock * Math.Max(0, top - level / near - Climb));
        }

        float[] Measure(int x0, int z0)
        {
            var ground = new sbyte[Wide * Wide];
            var level = new double[Wide * Wide];
            bool any = false;
            for (int k = 0; k < ground.Length; k++)
            {
                (bool flooded, level[k]) = water(x0 + (k % Wide - Pad) * Step, z0 + (k / Wide - Pad) * Step);
                ground[k] = flooded ? Flooded : Dry;
                any |= flooded;
            }
            if (!any) return null;
            for (int k = 0; k < ground.Length; k++)
                if (ground[k] == Dry && double.IsNaN(level[k]) && open(x0 + (k % Wide - Pad) * Step, z0 + (k / Wide - Pad) * Step)) ground[k] = Open;
            var t = new float[2 * Side * Side];
            for (int j = 0; j < Side; j++)
                for (int i = 0; i < Side; i++)
                {
                    int here = (j + Pad) * Wide + i + Pad, wetAt = -1, dry = Reach * Reach, wet = Reach * Reach;
                    for (int dj = -Pad; dj <= Pad; dj++)
                        for (int di = -Pad; di <= Pad; di++)
                        {
                            int there = here + dj * Wide + di, far = (dj * dj + di * di) * Step * Step;
                            if (ground[there] == Dry) dry = Math.Min(dry, far);
                            else if (ground[there] == Flooded && (far < wet || wetAt < 0 && far <= wet)) (wet, wetAt) = (far, there);
                        }
                    // (the edge lies half a step before the first point on its other side)
                    double d = wetAt < 0 ? FarOff : wet <= dry ? Math.Sqrt(dry) - Step / 2.0 : Step / 2.0 - Math.Sqrt(wet);
                    // out on open water the flood ends too, over all of the reach
                    if (ground[here] == Open) d = Math.Min(d, -FarOff + 2 * FarOff * Math.Sqrt(wet) / Reach);
                    t[j * Side + i] = (float)d;
                    t[Side * Side + j * Side + i] = wetAt < 0 ? float.NaN : (float)level[wetAt];
                }
            return t;
        }

        /// <summary>0..1: how much of the flood's green a place this far from its edge has.</summary>
        public static double Green(double distance) => Geo.SmoothStep((distance - GreenFrom) / (GreenAll - GreenFrom));

        /// <summary>The same for the grass, by this flood's rules.</summary>
        public double GrassAt(double distance) => Mixes ? Geo.SmoothStep((distance - DryFrom) / (LushFrom - DryFrom)) : Green(distance);

        /// <summary>0..1: how much of the flood's water a place this far from its edge has for grass, or for trees, plants and the climate map.</summary>
        public double WaterAt(double distance, bool grass) => grass ? GrassAt(distance) : Green(distance);

        /// <summary>The soil that so much (0..1) of a lake's green belt gives to ground that has none by its climate; its borders wander with the belt's.</summary>
        public static Soil OfBelt(double belt) => belt >= FullBelt ? Soil.Full : belt >= PoorBelt ? Soil.Poor : belt >= BarrenBelt ? Soil.Barren : Soil.None;

        /// <summary>(Lake belt rules 2) The most rain (0..1) the game's soil layers read where a lake's belt ends: they lay grass by the rain alone, sparse from 0.19 and very sparse from 0.12, and the belt raises it for every soil.</summary>
        public static double LayerRain(Soil soil) => soil switch { Soil.Poor => .25, Soil.Barren => .15, _ => 1 };

        /// <summary>The soil a place this far from the edge has; the borders wander, so the belt is patches, not stripes.</summary>
        public Soil SoilAt(double x, double z, double distance)
            => !Mixes ? ThinsOut(x, z, distance, seed) : distance <= FarOff ? Soil.None : distance >= -FarOff ? Soil.Full : Mixed(Math.Floor(x), Math.Floor(z), distance + Outside, Scatter, Poorer, seed);

        /// <summary>The same for any edge of green land in a dry one: blocks inside it more than 0, outside less.</summary>
        internal static Soil ThinsOut(double x, double z, double distance, long seed)
        {
            if (distance >= FullFrom + Wander || distance <= BarrenTo - Wander) return distance > 0 ? Soil.Full : Soil.None;
            double d = distance + 2 * WideWander * (StableHash.Noise(x / WidePatch, z / WidePatch, seed, WideSalt) - .5)
                + 2 * (Wander - WideWander) * (StableHash.Noise(x / SmallPatch, z / SmallPatch, seed, SmallSalt) - .5);
            return d >= FullFrom ? Soil.Full : d >= PoorTo ? Soil.Poor : d >= BarrenTo ? Soil.Barren : Soil.None;
        }

        /// <summary>Soil and bare ground at a border between them, for a whole block: half and half on it, holes in the soil on its one side, islands of thinning soil on the
        /// other, none farther than <paramref name="scatter"/> blocks (nine tenths within half of that). A flood ends by it under flood green rules 5, and a desert by desert edge rules 1 (<see cref="DesertEdge"/>).</summary>
        /// <param name="blocks">Blocks to the border: more than 0 on the side of the soil.</param>
        /// <param name="poorer">The soil is whole, poor and barren by <see cref="ThinsOut"/>, so many blocks farther in.</param>
        internal static Soil Mixed(double x, double z, double blocks, double scatter, double poorer, long seed)
        {
            double u = Along * x + Across * z, v = Along * z - Across * x;
            double chance = (1 - SmallShare - RimShare) * StableHash.Noise(u / MixedPatch, v / MixedPatch, seed, PatchSalt) + SmallShare * StableHash.Noise(v / MixedSmallPatch, u / MixedSmallPatch, seed, SmallPatchSalt)
                + RimShare * StableHash.Noise(u / RimPatch, v / RimPatch, seed, RimSalt);
            if (blocks + 2 * scatter * (chance - .5) < 0) return Soil.None;
            var soil = ThinsOut(x, z, blocks - poorer, seed);
            return soil == Soil.None ? Soil.Barren : soil;
        }
    }
}
