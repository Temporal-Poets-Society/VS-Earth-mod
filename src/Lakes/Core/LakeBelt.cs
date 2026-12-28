using System;

namespace EarthMap.Core
{
    /// <summary>
    /// (EA-0449, lake belt rules 1, decision 0157) The green belt round the fresh lakes of dry land: whole by the water, eased out after some blocks, like a small river's. The distance is measured to the
    /// lakes' own outlines, so a pond of a few blocks has its belt as a great lake has, and a place's answer comes from the place alone. A lake that ends in the desert has its own (EarthData.TerminalShoreWeight).
    /// </summary>
    public sealed class LakeBelt
    {
        /// <summary>The newest lake belt rules (EarthParams.LakeBeltRules). 2: the belt ends in patches of thin grass, not in a line or a disc (<see cref="Ragged"/>).</summary>
        public const int RulesVersion = 2;
        const int RaggedRules = 2;

        /// <summary>Blocks from the shore to which the belt is whole, and over which it eases out: a river's (RiparianBeltStart, RiparianBeltBase).</summary>
        const double Whole = 8, Fade = 20;
        /// <summary>Its border wanders this many blocks either way, in patches of these sizes, never into the lake: together no more than <see cref="Whole"/>.</summary>
        const double Wander = 5, Fringe = 3, WanderPatch = 24, FringePatch = 7;
        const int WanderSalt = 9811, FringeSalt = 9812;
        /// <summary>(Rules 2) The border wanders farther the farther it is from the shore, so a pond's belt is no disc: up to this much, in patches of these sizes, and never into the lake.</summary>
        const double FarWander = 12, FarFringe = 4, FarPatch = 28;
        /// <summary>(Rules 2) Where the belt is thin its soil frays into tufts and gaps: a share of the belt counts for e^(±Mixed/2 - Thinner) of itself, by patches of this many blocks and, for a third, by single blocks; a whole belt counts
        /// for itself. Chosen by eye on Lake Fitri's belt drawn from above.</summary>
        const double MixedPatch = 4, Mixed = 10, SingleBlocks = 1.0 / 3, Thinner = 1.3;
        const int MixedSalt = 9813, SingleSalt = 9814;
        readonly double reach;
        /// <summary>The belt climbs this many blocks above the water; each block more counts as this many farther away, so steep shores stay bare. (FloodEdge has 3, on flood plains; on a lake's rough shore
        /// that made the green jump from block to block.)</summary>
        const double Climb = 3, FartherPerBlock = 2;
        /// <summary>A lake under this size (blocks²) may show no water at all (TerrainModel.OutlineBeachArea).</summary>
        const double SmallestLake = 2;
        /// <summary>Within this height (m) of the sea's level dry land's water is a lagoon or a tidal flat, salt, unless a river's flow through it is known.</summary>
        const double LagoonMetres = 2;
        /// <summary>Rain (VS 0..255): under the first an unwatered desert, where no pond makes a garden; the belt is whole from the second, and eases out from the third to the rain that needs none.</summary>
        const double DesertRain = 25, DryRain = 40, SteppeRain = 100;

        readonly LakeOutlineLayer lakes, lakesOf1318;
        readonly byte flag1318;
        readonly Func<int, int, double> outflow;
        readonly Func<double, double, double> ground;
        readonly Func<double, double> waterY;
        readonly SaltLands salt;
        readonly long seed;
        /// <summary>Rules 2: grass and soil thin out in patches where the belt ends.</summary>
        public readonly bool Ragged;

        /// <param name="lakes">The water mask's lakes.</param>
        /// <param name="outflow">The flow (m³/s) out of a lake by its tile and number, 0 where none is known.</param>
        /// <param name="lakesOf1318">The works of 1318, whose pieces with <paramref name="flag1318"/> are lakes; or null.</param>
        /// <param name="ground">The land's height (blocks) at a place, asked only near a lake.</param>
        /// <param name="waterY">The height (blocks) of a lake's level (m).</param>
        public LakeBelt(LakeOutlineLayer lakes, Func<int, int, double> outflow, LakeOutlineLayer lakesOf1318, byte flag1318, Func<double, double, double> ground, Func<double, double> waterY, SaltLands salt, long seed, int rules = RulesVersion)
        {
            this.lakes = lakes ?? throw new ArgumentNullException(nameof(lakes));
            this.outflow = outflow ?? throw new ArgumentNullException(nameof(outflow));
            this.ground = ground ?? throw new ArgumentNullException(nameof(ground));
            this.waterY = waterY ?? throw new ArgumentNullException(nameof(waterY));
            this.salt = salt ?? throw new ArgumentNullException(nameof(salt));
            (this.lakesOf1318, this.flag1318, this.seed, Ragged) = (lakesOf1318, flag1318, seed, rules >= RaggedRules);
            reach = Whole + Fade + (Ragged ? FarWander + FarFringe : Wander + Fringe);
        }

        /// <summary>One question: the place, its ground once it was asked, and whose lakes are looked through.</summary>
        struct Ask
        {
            public LakeBelt Belt;
            public LakeOutlineLayer Lakes;
            public double X, Z, Ground;
        }

        static readonly LakeOutlineLayer.Farther<Ask> FartherOf = Farther;

        /// <summary>What a lake's kind and the climb from it add to its distance; no end for one without a belt.</summary>
        static double Farther(ref Ask ask, int tile, int lake, double level, byte flags)
        {
            var b = ask.Belt;
            if ((flags & LakeOutlineData.FlagSalt) != 0) return double.PositiveInfinity;
            if (ask.Lakes == b.lakes ? Math.Abs(level) <= LagoonMetres && b.outflow(tile, lake) <= 0 : (flags & b.flag1318) == 0) return double.PositiveInfinity;
            if (ask.Lakes.WholeArea(tile, lake) < SmallestLake) return double.PositiveInfinity;
            if (double.IsNaN(ask.Ground)) ask.Ground = b.ground(ask.X, ask.Z);
            return FartherPerBlock * Math.Max(0, ask.Ground - b.waterY(level) - Climb);
        }

        /// <summary>0..1: how much of a lake's belt this place is in.</summary>
        /// <param name="rain">The place's own rain (VS 0..255).</param>
        /// <param name="wetRain">The rain from which the sky waters the land (FloodReach.DryRain).</param>
        public double At(double x, double z, double lat, double lon, double rain, double wetRain)
        {
            double share = Geo.SmoothStep((rain - DesertRain) / (DryRain - DesertRain)) * (1 - Geo.SmoothStep((rain - SteppeRain) / (wetRain - SteppeRain)));
            if (share <= 0) return 0;
            var ask = new Ask { Belt = this, Lakes = lakes, X = x, Z = z, Ground = double.NaN };
            double d = lakes.Nearest(lat, lon, reach, ref ask, FartherOf);
            if (lakesOf1318 != null) { ask.Lakes = lakesOf1318; d = lakesOf1318.Nearest(lat, lon, d, ref ask, FartherOf); }
            if (d >= reach) return 0;
            share *= 1 - salt.Share(lat, lon);
            if (share <= 0) return 0;
            double wide = Ragged ? FarWander : Wander, fringe = Ragged ? FarFringe : Fringe, patch = Ragged ? FarPatch : WanderPatch, far = Ragged ? Math.Min(1, d / (FarWander + FarFringe)) : 1;
            d += 2 * far * wide * (StableHash.Noise(x / patch, z / patch, seed, WanderSalt) - .5) + 2 * far * fringe * (StableHash.Noise(x / FringePatch, z / FringePatch, seed, FringeSalt) - .5);
            return share * (1 - Geo.SmoothStep((d - Whole) / Fade));
        }

        /// <summary>What a share of the belt counts for as soil here: itself; under rules 2, where the belt is thin, in tufts more and in gaps less.</summary>
        public double SoilShare(double x, double z, double belt)
        {
            if (!Ragged || belt <= 0 || belt >= 1) return belt;
            (x, z) = (Math.Floor(x), Math.Floor(z));   // a block has one soil, whichever of its places is asked for
            double chance = (1 - SingleBlocks) * StableHash.Noise(x / MixedPatch, z / MixedPatch, seed, MixedSalt) + SingleBlocks * StableHash.Unit(seed, (int)x, 0, (int)z, SingleSalt);
            return belt * Math.Exp((1 - belt) * (Mixed * (chance - .5) - Thinner));
        }
    }
}
