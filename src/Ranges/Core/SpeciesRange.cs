using System;

namespace EarthMap.Core
{
    /// <summary>One species' part of the world and the climate it lives in (decision 0124).</summary>
    public sealed class SpeciesRange
    {
        /// <summary>The climate numbers of a species: coldest month, warmest month, rain against drying, summer rain.</summary>
        internal const int Numbers = 4;
        const int Cold = 0, Warm = 1, Wet = 2, Summer = 3;
        /// <summary>The parts are kept in fifteenths, the give-way in quarter steps.</summary>
        const float Parts = 15, StepsPerUnit = 4;

        readonly float[] limits, soft;
        /// <summary>Too much rain counts in the tropics alone (<see cref="LivingPlace.Tropical"/>): an animal, unless it is one of dry country.</summary>
        readonly bool rainInTropicsOnly;
        readonly Func<RangeWorkspace, (byte[] Parts, byte[] Steps)> unpack;
        /// <summary>Unpacked when first asked, and kept (about 0.1 MB).</summary>
        readonly Lazy<(byte[] Parts, byte[] Steps)> maps;

        internal SpeciesRange(float[] limits, float[] soft, bool animal, Func<RangeWorkspace, (byte[], byte[])> unpack)
        {
            // (dry country: the wettest it lives in still dries up more than it gets, a logarithm below 0)
            rainInTropicsOnly = animal && limits[2 * Wet + 1] >= 0;
            this.limits = limits;
            this.soft = soft;
            this.unpack = unpack;
            maps = new Lazy<(byte[], byte[])>(() => unpack(null));
        }

        SpeciesRange(SpeciesRange of, RangeWorkspace room)
        {
            (limits, soft, unpack, rainInTropicsOnly) = (of.limits, of.soft, of.unpack, of.rainInTropicsOnly);
            maps = new Lazy<(byte[], byte[])>(unpack(room));
        }

        /// <summary>The same range for somebody who asks once in a while, unpacked into <paramref name="room"/> unless it is kept
        /// already (all species kept would take 93 MB). Good until the room takes the next species or is given back.</summary>
        internal SpeciesRange Passing(RangeWorkspace room) => maps.IsValueCreated ? this : new SpeciesRange(this, room);

        /// <summary>
        /// 0..1: how well a place suits the species: the share of its part of the world times its climate's. At an edge it falls
        /// off gradually, and the caller lets that share of its tries through.
        /// </summary>
        /// <param name="lapse">How much colder the ground is than sea level (°C).</param>
        /// <param name="watered">0..1: how far a river or a lake waters the ground here, whatever the sky brings (plants).</param>
        /// <param name="listed">Whether the species' list holds this land; asked only where the map holds nothing
        /// (<see cref="LivingPlace.Known"/>).</param>
        public double Suits(in LivingPlace place, double lapse, double watered, bool listed) => Suits(place, lapse, watered, listed, out _);

        /// <param name="limit">What takes the most of it: its part of the world or one of the climate's four numbers.</param>
        public double Suits(in LivingPlace place, double lapse, double watered, bool listed, out RangeLimit limit)
        {
            limit = RangeLimit.Elsewhere;
            double part = place.Known ? Part(place) : listed ? 1 : 0;
            if (part <= 0) return 0;
            double climate = Climate(place, lapse, watered, out var worst);
            if (climate < part) limit = worst;
            else if (part >= 1) limit = RangeLimit.None;
            return part * climate;
        }

        /// <summary>0..1: whether this is its part of the world.</summary>
        public double Part(in LivingPlace p)
        {
            var v = maps.Value.Parts;
            return (p.Wa * At(v, p.A) + p.Wb * At(v, p.B) + p.Wc * At(v, p.C) + p.Wd * At(v, p.D)) / Parts;
        }

        /// <summary>Whether any of the pieces around the place holds it.</summary>
        public bool Near(in LivingPlace p)
        {
            var v = maps.Value.Parts;
            return (At(v, p.A) | At(v, p.B) | At(v, p.C) | At(v, p.D)) != 0;
        }

        static int At(byte[] values, int i) => (i & 1) == 0 ? values[i >> 1] & 15 : values[i >> 1] >> 4;

        /// <summary>0..1: whether it stands the climate at a ground this much colder than sea level: 1 inside its limits, 0 one
        /// soft step beyond the worst of them.</summary>
        public double Climate(in LivingPlace p, double lapse, double watered) => Climate(p, lapse, watered, out _);

        double Climate(in LivingPlace p, double lapse, double watered, out RangeLimit worst)
        {
            double miss = 0;
            worst = RangeLimit.None;
            Outside(Cold, p.Cold - lapse, 1, 1, ref miss, ref worst);
            Outside(Warm, p.Warm - lapse, 1, 1, ref miss, ref worst);
            // where a river waters the ground, a dry sky stops nothing
            double rain = rainInTropicsOnly ? p.Tropical : 1;
            Outside(Wet, p.Wet, 1 - watered, rain, ref miss, ref worst);
            Outside(Summer, p.Summer, 1 - watered, rain, ref miss, ref worst);
            if (miss <= 0) return 1;
            return Math.Clamp(1 - Math.Max(0, miss - GivesWay(p)), 0, 1);
        }

        /// <param name="below">0..1: how much it counts to fall short of the number's low limit; <paramref name="above"/>: to pass its high one.</param>
        /// <remarks>(A number that is not known limits nothing.)</remarks>
        void Outside(int number, double value, double below, double above, ref double miss, ref RangeLimit worst)
        {
            double low = (limits[2 * number] - value) / soft[number] * below, high = (value - limits[2 * number + 1]) / soft[number] * above;
            if (low > miss) { miss = low; worst = Short(number); }
            if (high > miss) { miss = high; worst = Short(number) + 1; }
        }

        /// <summary>The limit's name below a number's range; the next one is its name above.</summary>
        static RangeLimit Short(int number) => RangeLimit.WinterTooCold + (byte)(2 * number);

        /// <summary>How many soft steps its limits give way here: a land known to hold a species keeps its best-fitting part,
        /// also where that fits less well than the rest of its range.</summary>
        double GivesWay(in LivingPlace p)
        {
            var v = maps.Value.Steps;
            if (v == null) return 0;
            int a = p.StepRow * LivingPlace.StepCols, next = (p.StepCol + 1) % LivingPlace.StepCols, b = a + LivingPlace.StepCols;
            double north = v[a + p.StepCol] * (1 - p.StepRight) + v[a + next] * p.StepRight, south = v[b + p.StepCol] * (1 - p.StepRight) + v[b + next] * p.StepRight;
            return (north * (1 - p.StepDown) + south * p.StepDown) / StepsPerUnit;
        }
    }
}