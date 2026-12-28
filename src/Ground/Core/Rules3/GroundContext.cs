namespace EarthMap.Core
{
    /// <summary>The inputs shared by every ground event at one column.</summary>
    public readonly struct GroundContext
    {
        public readonly GroundData Data;
        public readonly long Seed;
        public readonly double Lat, Lon;
        public readonly GroundPlace Place;
        /// <summary>The first available ice-history category, including lake floors and shelves; null when none.</summary>
        public readonly string Glaciation;
        /// <summary>Crest, slope, plain, valley floor or unknown.</summary>
        public readonly string Landform;
        /// <summary>The climate group used by event priors: cold or temperate.</summary>
        public readonly string Climate;

        public GroundContext(GroundData data, long seed, GroundRules3 rules, double lat, double lon, in GroundPlace place)
        {
            Data = data; Seed = seed; Lat = lat; Lon = lon; Place = place;
            Glaciation = IceHistory(data, lat, lon, seed);
            Landform = rules.LandformOf(place);
            Climate = rules.ClimateOf(place);
        }

        /// <summary>Ice fields in priority order: Batchelor, GLACIMONTIS, PaleoMIST 1.0, then Mineral Resources Tasmania.</summary>
        public static readonly string[] IceFields =
            { GroundFields.Glaciation, GroundFields.MountainGlaciation, GroundFields.PatagonianGlaciation, GroundFields.TasmanianGlaciation };

        /// <summary>Returns the first available ice-history category at a position.</summary>
        public static string IceHistory(GroundData data, double lat, double lon, long seed)
        {
            foreach (var f in IceFields)
                if (data.TryCategory(f, lat, lon, seed, out var g, out _)) return g;
            return null;
        }

        /// <summary>The longitude the patches read: rules 4 unbroken across ±180° (<see cref="GroundColumnFacts.AcrossDateLine"/>).</summary>
        internal double NoiseLon => GroundColumnFacts.AcrossDateLine(Place.GroundRules) ? GroundTile.UnbrokenLongitude(Lon) : Lon;

        /// <summary>Under an ice sheet at the last glacial maximum or before, or inside a mountain glacier's maximum extent.</summary>
        public bool Glaciated => Glaciation is "lgm" or "older";
    }
}
