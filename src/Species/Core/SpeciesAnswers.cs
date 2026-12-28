using System;
using System.Collections.Generic;
using System.Linq;

namespace EarthMap.Core
{
    /// <summary>What a world places its plants, trees and animals by. A null means that the game's own ways hold there.</summary>
    /// <param name="Ranges">Null where nothing is placed by them.</param>
    /// <param name="Placement">The catalogue of crops, berries, flowers and fruit trees.</param>
    /// <param name="Plants">The plant packs' catalogue.</param>
    /// <param name="Animals">The game's animals.</param>
    /// <param name="PackAnimals">The animal packs' catalogue.</param>
    /// <param name="Spawns">Whether a pack's animal comes at all (an extinct one may not).</param>
    /// <param name="Owners">Which mods bring a species (<see cref="SpeciesOwners"/>).</param>
    /// <param name="Installed">Whether a mod is in this world. (Asked for the catalogue of crops and berries, which has the plants
    /// of every mod; the others are read for the mods of the world.)</param>
    public sealed record SpeciesWorld(TerrainModel Model, SpeciesRanges Ranges, PlacementCatalogue Placement, RegionalPlantCatalog Plants, RegionalTreeCatalog Trees,
        VanillaFaunaRanges Animals, RegionalFaunaCatalog PackAnimals, Func<RegionalFaunaCatalog.Rule, bool> Spawns,
        IReadOnlyDictionary<string, string[]> Owners, Func<string, bool> Installed);

    /// <summary>How much a place suits each species and what limits it there, by the very rules that place the plants, trees and
    /// animals. Immutable; safe on any thread, with no lock and nothing kept from one question to the next.</summary>
    public sealed class SpeciesAnswers
    {
        public SpeciesList List { get; }
        readonly SpeciesWorld world;
        readonly Rule[][] rules;
        readonly bool[] inWorld;
        readonly string[][] mods;

        /// <summary>One rule by which a species is placed, or would be with its mod.</summary>
        abstract class Rule
        {
            public SpeciesRange Living;
            /// <summary>What of a place it reads.</summary>
            public abstract Reads Reads { get; }
            /// <param name="living"><see cref="Living"/>, unpacked for this question.</param>
            protected abstract double Suits(Place place, SpeciesRange living, out RangeLimit limit);
            /// <summary>The place as its species' range reads it.</summary>
            protected abstract LivingPlace? Where(Place place);

            /// <summary>Its share there. In a part of the world that isn't the species' own, that is what keeps it away, whatever the climate.</summary>
            public double Share(Place place, SpeciesRange living, out RangeLimit limit)
            {
                double suits = Suits(place, living, out limit);
                if (suits <= 0 && Where(place) is { Known: true } here && living.Part(here) <= 0) limit = RangeLimit.Elsewhere;
                return suits;
            }
        }

        [Flags]
        enum Reads { Patch = 1, WaterPatch = 2, Crop = 4, Block = 8, Tree = 16, Animal = 32 }

        /// <summary>One place, as far as the species asked about read it.</summary>
        sealed class Place
        {
            public PlantSite Patch, WaterPatch, Crop, Block;
            public TreeSite Tree;
            public AnimalPlace Animal;
            /// <summary>How much colder the ground is than sea level (°C), as the plants have it.</summary>
            public double Lapse;
        }

        public SpeciesAnswers(SpeciesList list, SpeciesWorld world)
        {
            List = list ?? throw new ArgumentNullException(nameof(list));
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            var here = new Dictionary<string, List<Rule>>(StringComparer.Ordinal);
            var present = new HashSet<string>(StringComparer.Ordinal);
            void Add(string range, Rule rule, bool isHere = true)
            {
                if (range == null || world.Ranges?.Find(range) is not { } living) return;
                rule.Living = living;
                if (!here.TryGetValue(range, out var all)) here[range] = all = new List<Rule>();
                all.Add(rule);
                if (isHere) present.Add(range);
            }
            bool Brought(string range) => world.Owners.TryGetValue(range, out var by) && by.Any(m => m == SpeciesOwners.Game || world.Installed(m));
            foreach (var t in world.Placement?.Taxa ?? Array.Empty<PlacementCatalogue.Taxon>())
                Add(PlacementCatalogue.RangeKey + t.Id, new PlantRule(world.Placement.RangeOf(t), t.Kind switch { "fruitTree" => Reads.Block, "crop" => Reads.Crop, _ => Reads.Patch }), Brought(PlacementCatalogue.RangeKey + t.Id));
            foreach (var r in world.Plants?.Rules ?? Array.Empty<RegionalPlantCatalog.Rule>())
                if (world.Plants.RangeOf(r) is { } range) Add(PlacementCatalogue.RangeKey + r.Id, new PlantRule(range, r.Water ? Reads.WaterPatch : Reads.Patch));
            foreach (var r in world.Trees?.Rules ?? Array.Empty<RegionalTreeCatalog.Rule>())
                if (!r.Cultivated) Add(RegionalTreeCatalog.KeyOf(r), new TreeRule(r));
            foreach (string key in world.Animals?.Keys ?? Array.Empty<string>())
                if (world.Animals.RangeOf(key) is { } range) Add(world.Animals.RangeKeyOf(key), new AnimalRule(range));
            foreach (var r in world.PackAnimals?.Rules ?? Array.Empty<RegionalFaunaCatalog.Rule>())
                if (r.Living != null && world.Spawns(r)) Add(r.RangeKey, new AnimalRule(new PackAnimalRange(r, 0, 1, 0, 1, 0)));

            rules = new Rule[list.Count][];
            inWorld = new bool[list.Count];
            mods = new string[list.Count][];
            for (int i = 0; i < rules.Length; i++)
            {
                mods[i] = list.Ranges[i].SelectMany(r => world.Owners.TryGetValue(r, out var m) ? m : Array.Empty<string>()).Distinct().OrderBy(m => m != SpeciesOwners.Game).ThenBy(m => m, StringComparer.Ordinal).ToArray();
                // two mods may each have the species with a range of its own: those count whose animal or plant is here; if none is, all
                inWorld[i] = list.Ranges[i].Any(present.Contains);
                rules[i] = inWorld[i] ? list.Ranges[i].Where(present.Contains).SelectMany(r => here[r]).ToArray()
                    : list.Ranges[i].SelectMany(r => here.TryGetValue(r, out var all) ? all : Absent(r) is { } absent ? new List<Rule> { absent } : new List<Rule>()).ToArray();
            }
        }

        /// <summary>The rule of a species that nothing here brings: its range alone; null where such a species isn't placed by ranges.</summary>
        Rule Absent(string range)
        {
            if (world.Ranges?.Find(range) is not { } living) return null;
            // (the catalogue of crops and berries has all its plants; a pack's plant has its pack in the key)
            bool pack = range.IndexOf('/', PlacementCatalogue.RangeKey.Length) > 0;
            if (range.StartsWith(PlacementCatalogue.RangeKey, StringComparison.Ordinal)) return pack && world.Plants != null ? new PlantRule(new PlantRange(nowhere, living), Reads.Patch) { Living = living } : null;
            if (range.StartsWith(RegionalFaunaCatalog.AnimalKey, StringComparison.Ordinal)) return world.Animals != null || world.PackAnimals != null ? new AnimalRule(new AbsentAnimal(living)) { Living = living } : null;
            return world.Trees != null ? new TreeRule(absentTree) { Living = living } : null;
        }

        static readonly RegionSet nowhere = new(0);

        /// <summary>Whether this world places the species by its range. Where not (its plants, trees or animals are the game's own,
        /// or their mechanic is off), nothing is known of where it lives, and <see cref="Ask"/> gives no number.</summary>
        public bool Used(int species) => rules[species].Length > 0;

        /// <summary>Whether the game or a mod of this world has an animal, a tree or a plant of the species.</summary>
        public bool InWorld(int species) => inWorld[species];

        /// <summary>The mods that bring it, installed or not; "game" comes first.</summary>
        public string[] ModsOf(int species) => (string[])mods[species].Clone();

        /// <summary>How much each place suits each species: the part of the tries in world generation that its range lets through.</summary>
        /// <param name="species">Their places in <see cref="List"/>.</param>
        /// <param name="x">Per place its block column.</param>
        /// <param name="y">Per place the block it would stand in, one above the ground. (Dry land: what lies under water isn't asked here.)</param>
        /// <param name="share">Filled, per species all places: 0..1, NaN where the world doesn't use the species' range.</param>
        /// <param name="limit">Filled the same way with the <see cref="RangeLimit"/> that keeps it away or makes it rare.</param>
        public void Ask(int[] species, double[] x, double[] y, double[] z, double[] share, byte[] limit)
        {
            int n = x.Length;
            if (y.Length != n || z.Length != n || share.Length < species.Length * n || limit.Length < species.Length * n) throw new ArgumentException("each place needs x, y and z, and each species room for all places");
            Reads reads = 0;
            foreach (int s in species) foreach (var r in rules[s]) reads |= r.Reads;
            var places = new Place[n];
            for (int p = 0; p < n; p++) places[p] = PlaceAt(x[p], y[p], z[p], reads);
            using var room = new RangeWorkspace();
            for (int s = 0; s < species.Length; s++)
            {
                Array.Fill(share, double.NaN, s * n, n);
                Array.Fill(limit, (byte)RangeLimit.None, s * n, n);
                foreach (var rule in rules[species[s]])
                {
                    var living = rule.Living.Passing(room);
                    for (int p = 0; p < n; p++)
                    {
                        double suits = rule.Share(places[p], living, out var why);
                        ref double best = ref share[s * n + p];
                        // of several rules the one that gives most; of none, the one that says more than "elsewhere"
                        if (!(suits > best || double.IsNaN(best) || suits == best && limit[s * n + p] == (byte)RangeLimit.Elsewhere)) continue;
                        best = suits;
                        limit[s * n + p] = (byte)why;
                    }
                }
            }
        }

        Place PlaceAt(double x, double y, double z, Reads reads)
        {
            var model = world.Model;
            var place = new Place { Lapse = TerrainModel.Lapse(model.Vertical, y) };
            var countries = world.Placement?.Geography ?? world.Plants?.Geography;
            PlantSite Patch(bool water, bool crop) => PlantSites.OfPatch(model, world.Ranges, countries, x, z, water, crop);
            if (reads.HasFlag(Reads.Patch)) place.Patch = Patch(false, false);
            if (reads.HasFlag(Reads.WaterPatch)) place.WaterPatch = Patch(true, false);
            if (reads.HasFlag(Reads.Crop)) place.Crop = Patch(false, true);
            if (reads.HasFlag(Reads.Block)) place.Block = PlantSites.OfBlock(model, world.Placement, x, z);
            if (reads.HasFlag(Reads.Tree)) place.Tree = TreeSites.At(model, world.Trees, x, y, z);
            if (reads.HasFlag(Reads.Animal))
            {
                var g = model.TerrainGeoAt(x, z);
                if (g.InGutter || g.BeyondPole) return place;   // nothing lives there (AnimalPlace.Living stays null)
                var climate = model.Data.SampleClimate(g.Lat, g.Lon);
                var living = world.Ranges.PlaceAt(model.Data, climate, g.Lat, g.Lon);
                place.Animal = AnimalPlaces.At(model, g, climate, y, living.Known ? -1 : world.Animals?.RegionAt(g.Lat, g.Lon) ?? world.PackAnimals?.Geography.FindLand(g.Lat, g.Lon) ?? -1, living);
            }
            return place;
        }

        sealed class PlantRule(PlantRange range, Reads reads) : Rule
        {
            public override Reads Reads => reads;
            PlantSite Site(Place place) => reads switch { Reads.Crop => place.Crop, Reads.Block => place.Block, Reads.WaterPatch => place.WaterPatch, _ => place.Patch };
            protected override LivingPlace? Where(Place place) => Site(place).Place;
            protected override double Suits(Place place, SpeciesRange living, out RangeLimit limit) => range.Suits(Site(place), place.Lapse, living, out limit);
        }

        sealed class TreeRule(RegionalTreeCatalog.Rule rule) : Rule
        {
            public override Reads Reads => Reads.Tree;
            protected override LivingPlace? Where(Place place) => place.Tree.Place;
            protected override double Suits(Place place, SpeciesRange living, out RangeLimit limit) => RegionalTreeCatalog.Country(rule, place.Tree, living, out limit);
        }

        static readonly RegionalTreeCatalog.Rule absentTree = new() { RegionMask = nowhere };

        sealed class AnimalRule(IAnimalRange range) : Rule
        {
            public override Reads Reads => Reads.Animal;
            protected override LivingPlace? Where(Place place) => place.Animal.Living;
            protected override double Suits(Place place, SpeciesRange living, out RangeLimit limit)
            {
                limit = RangeLimit.Elsewhere;
                return place.Animal.Living == null ? 0 : range.Country(place.Animal, living, out limit);
            }
        }

        sealed class AbsentAnimal(SpeciesRange living) : IAnimalRange
        {
            public SpeciesRange Living => living;
            public bool Offers(in AnimalPlace place) => true;
            public double Country(in AnimalPlace place, SpeciesRange range, out RangeLimit limit) => range.Suits(place.Living.Value, place.Lapse, 0, false, out limit);
        }
    }
}
