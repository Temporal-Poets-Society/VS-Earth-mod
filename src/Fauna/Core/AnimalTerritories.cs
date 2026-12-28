using System;
using System.Collections.Generic;
using System.Text;

namespace EarthMap.Core
{
    /// <summary>
    /// EA-0346: how many of the animals that suit a place live there. The author, 13 December 2026: as many per area as the
    /// game has in its own temperate land, shared among more species. Every kind has territories of its own, squares of
    /// <see cref="TerritoryBlocks"/>, and lives in as many of them as its share allows, so more kinds in a land mean more
    /// variety from one territory to the next and not more animals. Nothing is stored: the world's seed and the position give
    /// the same answer at world generation and for later spawning, on any thread.
    /// <para>Predators share a budget of their own, so they keep the game's proportion to the others. The land animals of packs
    /// share both budgets with the game's (decision 0124), so a pack too brings more kinds and not more animals; but frogs and
    /// geckos take no room from deer, so each group of them has a budget of its own. At the edge of its range, where a place
    /// suits a kind only in part, it asks for that part.</para>
    /// <para>EA-0385: where few kinds live, each comes in more herds until the land is full (<see cref="HerdsHere"/>), and
    /// predators settle no more land than the prey feeds (<see cref="MostPredators"/>).</para>
    /// </summary>
    public sealed class AnimalTerritories
    {
        /// <summary>Side of a territory (blocks): two minutes' walk, and about twice as far as the game spawns animals around a
        /// player, so a herd met there is still there later.</summary>
        public const int TerritoryBlocks = 512;
        /// <summary>Animals per area as a multiple of the game's own temperate land. The one number a world setting for the
        /// density of animals would scale.</summary>
        public const double Abundance = 1;
        /// <summary>How many of the animals of the game's temperate land a place is filled up to: what middle Europe has, where enough
        /// kinds live, so only lands with too few kinds gain.</summary>
        public const double FullLand = 0.75;
        /// <summary>The most herds for one of the game's. Four fill most of Africa; more would make a land of one kind (Madagascar's
        /// goats) a pasture.</summary>
        public const double MostHerds = 4;
        /// <summary>Animals that are not predators for each predator: the author's number (EA-0385). The game has 5.5 in its temperate land.</summary>
        public const double PreyPerPredator = 5;

        /// <param name="Key">The entry in fauna-vanilla.json ("deer-elk"), or a pack animal's key in the range file.</param>
        /// <param name="Predator">Shares the predators' budget.</param>
        /// <param name="Share">What the kind takes of its budget where it lives everywhere (1: as much as all of the game's
        /// animals in its temperate land together).</param>
        /// <param name="Range">Where it lives; null: the entry's range.</param>
        /// <param name="Apart">The group of small animals whose kinds share a budget of their own, as many animals as one of them has alone; null:
        /// it shares the game's.</param>
        /// <param name="Placed">Its animals that come with a chunk of new land, on average, where it lives everywhere.</param>
        /// <param name="Herds">What is left of the game's herds on new land: less than 1 for a kind so common in the game that it alone
        /// would outnumber all the animals its budget stands for (the spotted hyena seven times, the wolf nearly twice).</param>
        public readonly record struct Kind(string Key, bool Predator, double Share, IAnimalRange Range = null, string Apart = null, double Placed = 0, double Herds = 1)
        {
            internal bool SharesWith(in Kind other) => Apart == null ? other.Apart == null && Predator == other.Predator : Apart == other.Apart;
        }

        // what a kind's hash is asked for
        const int ShiftX = 0, ShiftZ = 1, Settles = 2, Comes = 3;

        readonly VanillaFaunaRanges ranges;
        readonly long seed;
        readonly double temperate;
        readonly Kind[] kinds;
        readonly int[] salts, shiftX, shiftZ;
        readonly Dictionary<string, int> index = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <param name="temperate">Animals that are not predators on a new chunk of the game's temperate land.</param>
        public AnimalTerritories(VanillaFaunaRanges ranges, long seed, IReadOnlyList<Kind> kinds, double temperate = 0)
        {
            this.ranges = ranges;
            this.seed = seed;
            this.temperate = temperate;
            this.kinds = new Kind[kinds.Count];
            salts = new int[kinds.Count];
            shiftX = new int[kinds.Count];
            shiftZ = new int[kinds.Count];
            for (int i = 0; i < kinds.Count; i++)
            {
                this.kinds[i] = kinds[i].Range != null ? kinds[i] : kinds[i] with { Range = ranges.RangeOf(kinds[i].Key) };
                index.Add(kinds[i].Key, i);
                salts[i] = unchecked((int)WeatherNoise.Fnv1a(Encoding.UTF8.GetBytes(kinds[i].Key)));
                // each kind's squares lie elsewhere, so that no line in the land changes every animal at once
                shiftX[i] = (int)(StableHash.Unit(seed, 0, ShiftX, 0, salts[i]) * TerritoryBlocks);
                shiftZ[i] = (int)(StableHash.Unit(seed, 0, ShiftZ, 0, salts[i]) * TerritoryBlocks);
            }
        }

        public IReadOnlyList<Kind> Kinds => kinds;

        /// <summary>Whether this animal (the game's entity code path, or a kind's key) is one of the kinds shared out here.</summary>
        public bool Covers(string path) => Index(path) >= 0;

        int Index(string path) => index.TryGetValue(path, out int i) || ranges.KeyOf(path) is string key && index.TryGetValue(key, out i) ? i : -1;

        /// <summary>Whether the land and climate here suit the animal at all, whatever grows there.</summary>
        public bool InItsCountry(string path, in AnimalPlace place) => Index(path) is >= 0 and int i && kinds[i].Range.Country(place) > 0;

        /// <summary>Whether the animal lives at this block column: the place suits it, and its territory here is settled.</summary>
        public bool Lives(string path, int x, int z, in AnimalPlace place)
        {
            int i = Index(path);
            if (i < 0) return false;
            // (what the prey feeds is never more, and costs a second look at all the kinds)
            double home = Home(i, x, z);
            return home < Chance(i, place, false) && (!Hunts(i) || home < Chance(i, place, true));
        }

        /// <summary>The share (0..1) of its territories the animal settles in land like this place; 0 where it doesn't suit.</summary>
        public double Chance(string path, in AnimalPlace place)
        {
            int i = Index(path);
            return i >= 0 ? Chance(i, place, Hunts(i)) : 0;
        }

        static double Suits(in Kind kind, in AnimalPlace place) => kind.Range.Offers(place) ? kind.Range.Country(place) : 0;

        /// <summary>Whether its number is held to the prey.</summary>
        bool Hunts(int kind) => kinds[kind] is { Predator: true, Apart: null };

        /// <param name="fed">Held to what the prey feeds, too.</param>
        double Chance(int kind, in AnimalPlace place, bool fed)
        {
            double suits = Suits(kinds[kind], place);
            if (suits <= 0) return 0;
            Span<double> asks = stackalloc double[kinds.Length], comes = stackalloc double[kinds.Length];
            int n = Sharing(kinds[kind], place, asks, comes);
            double part = EqualPart(asks.Slice(0, n), default, Abundance);
            // (the commonest predators make room first, as they do for the rare ones: lions stay where hyenas get fewer)
            if (fed) part = Math.Min(part, EqualPart(asks.Slice(0, n), comes.Slice(0, n), MostPredators(place)));
            return Math.Min(suits, part / kinds[kind].Share);
        }

        /// <summary>The kinds that share this one's budget and that the place suits, the one that asks for least first: what each
        /// asks for, and its animals that come with a chunk for each whole budget it takes. Returns how many they are.</summary>
        int Sharing(in Kind kind, in AnimalPlace place, Span<double> asks, Span<double> comes)
        {
            int n = 0;
            for (int i = 0; i < kinds.Length; i++)
                if (kinds[i].SharesWith(kind) && Suits(kinds[i], place) is > 0 and var suits)
                {
                    asks[n] = kinds[i].Share * suits;
                    comes[n++] = kinds[i].Placed > 0 ? kinds[i].Placed / kinds[i].Share : 0;
                }
            asks.Slice(0, n).Sort(comes.Slice(0, n));
            return n;
        }

        /// <summary>The animals that are not predators and come with a chunk here, before more herds of them do.</summary>
        double Prey(in AnimalPlace place)
        {
            Span<double> asks = stackalloc double[kinds.Length], comes = stackalloc double[kinds.Length];
            int n = Sharing(default, place, asks, comes);
            double part = EqualPart(asks.Slice(0, n), default, Abundance), placed = 0;
            for (int i = 0; i < n; i++) placed += comes[i] * Math.Min(asks[i], part);
            return placed;
        }

        /// <summary>How many herds come for one of the game's, so that a land of few kinds is as full as one of many: 1 where it is,
        /// and where too little grows to feed more.</summary>
        double HerdsHere(double prey, in AnimalPlace place)
            => place.Feeds && prey > 0 ? Math.Clamp(FullLand * Abundance * temperate / prey, 1, MostHerds) : 1;

        /// <summary>The most predators that may come with a chunk, so that there is prey enough for each.</summary>
        double MostPredators(in AnimalPlace place)
        {
            double prey = Prey(place);
            return prey * HerdsHere(prey, place) / PreyPerPredator;
        }

        /// <summary>Whether more herds of this kind come where few kinds live (it is no predator and shares the game's budget).</summary>
        public bool ComesInMore(string path) => Index(path) is >= 0 and int i && kinds[i] is { Predator: false, Apart: null };

        /// <summary>Whether a herd comes to this column with new land, when the game tries <see cref="MostHerds"/> times as often
        /// as it would by itself.</summary>
        public bool HerdComes(string path, int x, int z, in AnimalPlace place)
            => !ComesInMore(path) || StableHash.Unit(seed, x, Comes, z, salts[Index(path)]) * MostHerds < HerdsHere(Prey(place), place);

        /// <summary>The most one kind may take of the budget here, so that all together take no more than it: a kind that asks for
        /// less than an equal part gets all it asks for, and what it leaves goes to the others. So the rare animals (a lion, a
        /// moose) live wherever it suits them, and the game's commonest (hyenas, foxes) make room.</summary>
        /// <param name="asks">What each kind asks for, the least first.</param>
        /// <param name="costs">What each kind's part costs the budget for every 1 it gets; none: 1 each.</param>
        public static double EqualPart(ReadOnlySpan<double> asks, ReadOnlySpan<double> costs, double budget)
        {
            double left = costs.IsEmpty ? asks.Length : 0;
            for (int i = 0; i < costs.Length; i++) left += costs[i];
            for (int i = 0; i < asks.Length; i++)
            {
                if (asks[i] * left > budget) return Math.Max(0, budget / left);
                double cost = costs.IsEmpty ? 1 : costs[i];
                budget -= asks[i] * cost;
                left -= cost;
            }
            return double.PositiveInfinity;
        }

        /// <summary>The kind's territory at this column, as the number (0..1) it has drawn: settled where the kind's chance is higher.
        /// A hash of the square, so a kind that settles more of them in one corner of a square than in another keeps the ones it had.</summary>
        double Home(int kind, int x, int z) => StableHash.Unit(seed, Square(x + shiftX[kind]), Settles, Square(z + shiftZ[kind]), salts[kind]);

        static int Square(int block) => (int)Math.Floor(block / (double)TerritoryBlocks);
    }
}
