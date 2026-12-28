namespace EarthMap.Core
{
    /// <summary>Where a land animal of a pack lives: its range (decision 0124), among the trees and shrubs the pack wants for it.</summary>
    /// <param name="MinForest">The pack's own limits (densities, 0..1), the widest of the animal's types.</param>
    public sealed record PackAnimalRange(RegionalFaunaCatalog.Rule Rule, float MinForest, float MaxForest, float MinShrubs, float MaxShrubs, float MinEither) : IAnimalRange
    {
        public SpeciesRange Living => Rule.Living;

        public double Country(in AnimalPlace place, SpeciesRange living, out RangeLimit limit)
        {
            limit = RangeLimit.Elsewhere;
            return living == null || place.Living is not { } here ? 0
                : living.Suits(here, place.Lapse, 0, !here.Known && RegionalFaunaCatalog.InRange(Rule, place.Lat, place.Lon, place.Region), out limit);
        }

        public bool Offers(in AnimalPlace place)
            => place.Trees >= MinForest && place.Trees <= MaxForest && place.Shrubs >= MinShrubs && place.Shrubs <= MaxShrubs
                && (place.Trees >= MinEither || place.Shrubs >= MinEither);
    }
}