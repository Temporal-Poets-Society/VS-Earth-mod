using System;

namespace EarthMap.Core
{
    /// <summary>A place as the plants' catalogues read it; its climate is the sea level's.</summary>
    public struct PlantSite
    {
        /// <summary>What the species' ranges read here; null without them (<see cref="SpeciesRanges"/>).</summary>
        public LivingPlace? Place;
        /// <summary>The botanical country, -1: none.</summary>
        public int Region;
        /// <summary>Yearly mean and coldest month (°C), and the rain (0..255) with a river's green belt.</summary>
        public double Mean, Cold, Rain;
        /// <summary>0..1: how much of a river's or a terminal lake's green belt this is.</summary>
        public double Watered;
        /// <summary>Land a crop's wild and weedy stands find open: arable zones, or a green belt.</summary>
        public bool Arable;
    }

    /// <summary>Where one plant of a catalogue may grow.</summary>
    public sealed class PlantRange
    {
        /// <summary>The botanical countries its source lists.</summary>
        public RegionSet Countries { get; }
        /// <summary>Its natural regions and climate (decision 0124); null: the list and the envelope alone.</summary>
        public SpeciesRange Living { get; }
        /// <summary>Its envelope of yearly climate; null for a pack's plant, which keeps the pack's own without a range.</summary>
        readonly PlacementCatalogue.ClimateLimits envelope;
        /// <summary>What of it was set by hand: that stays beside the range, which replaces the measured rest.</summary>
        readonly PlacementCatalogue.ClimateLimits handSet;
        readonly bool crop;

        public PlantRange(RegionSet countries, SpeciesRange living, PlacementCatalogue.ClimateLimits envelope = null, bool crop = false)
        {
            Countries = countries ?? throw new ArgumentNullException(nameof(countries));
            Living = living;
            this.envelope = envelope;
            handSet = envelope?.HandSet();
            this.crop = crop;
        }

        /// <summary>0..1: how well a place suits the plant, at a ground <paramref name="lapse"/> °C colder than sea level. The
        /// caller lets that share of its tries through.</summary>
        public double Suits(in PlantSite site, double lapse) => Suits(site, lapse, Living, out _);

        /// <param name="living"><see cref="Living"/>, or its <see cref="SpeciesRange.Passing"/>.</param>
        /// <param name="limit">What keeps it away or makes it rare.</param>
        internal double Suits(in PlantSite site, double lapse, SpeciesRange living, out RangeLimit limit)
        {
            limit = RangeLimit.NotArable;
            if (crop && !site.Arable) return 0;
            bool listed = Countries.Contains(site.Region);
            if (living == null || site.Place is not { } place)
            {
                limit = !listed ? RangeLimit.Elsewhere : envelope?.Broken(site.Mean - lapse, site.Cold - lapse, double.NaN, site.Rain) ?? RangeLimit.None;
                return limit == RangeLimit.None ? 1 : 0;
            }
            limit = handSet?.Broken(site.Mean - lapse, site.Cold - lapse, place.Warm - lapse, site.Rain) ?? RangeLimit.None;
            return limit != RangeLimit.None ? 0 : living.Suits(place, lapse, site.Watered, listed, out limit);
        }
    }
}