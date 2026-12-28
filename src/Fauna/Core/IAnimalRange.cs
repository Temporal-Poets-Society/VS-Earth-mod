namespace EarthMap.Core
{
    /// <summary>Where one kind of animal lives, the game's or a pack's: what <see cref="AnimalTerritories"/> shares the land by.</summary>
    public interface IAnimalRange
    {
        /// <summary>0..1: how well the part of the world and the ground's climate suit it, whatever grows there.</summary>
        double Country(in AnimalPlace place) => Country(place, Living, out _);
        /// <param name="living"><see cref="Living"/>, or its <see cref="SpeciesRange.Passing"/>.</param>
        /// <param name="limit">What keeps it away or makes it rare.</param>
        double Country(in AnimalPlace place, SpeciesRange living, out RangeLimit limit);
        /// <summary>Its species' range; null: it goes by its own list.</summary>
        SpeciesRange Living { get; }
        /// <summary>Whether it finds the trees, the cover or the open ground it keeps to.</summary>
        bool Offers(in AnimalPlace place);
    }
}