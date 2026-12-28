using System;

namespace EarthMap.Core
{
    // (EA-0089, review W-19) WeatherModel, cloud cover and the cold seas' low cloud decks (rules 6); moved unchanged
    // from WeatherModel.cs
    public sealed partial class WeatherModel
    {
        // Cloud thickness and the sky patterns' weights by cover (0..1), as weather rules tuned them.
        internal const double CloudThicknessBase = 0.5, CloudThicknessPerCover = 1.2, CloudThicknessFadeFrom = 0.05, CloudThicknessFadeTo = 0.35,
            CloudPatternBase = 0.1, CloudPatternCoverWeight = 1.9, CloudPatternCoverExponent = 1.5, CloudPatternNeutralBase = 0.6,
            CloudPatternNeutralWeight = 0.8;

        /// <summary>0..1: how much of the sky has clouds at a place and game time (WeatherSample.CloudCover, without the wind).</summary>
        public double CloudCover(double x, double z, double hours)
        {
            var s = new WeatherSample();
            Rain(x, z, hours, ref s, true, out _, out _, out _, out _);
            return s.CloudCover;
        }

        // (rules 6, EA-0023) the cold-water low cloud decks: how many degrees below the latitude's open-ocean mean the sea
        // must be before a deck forms, how much of the sky it covers for each degree beyond, and the most it covers
        const double DeckStart = 1.0, DeckPerDegree = 0.28, DeckMost = 0.8;

        /// <summary>
        /// (Weather rules 6, EA-0023) The month's cloud cover with the low stratocumulus decks over cold upwelling seas, which
        /// the NCEP/NCAR reanalysis Earth's cover comes from has far too little of (its low cloud off Peru and Namibia 20-27 %
        /// in July where satellites see about 70 %; its total cover there 50-55 % at the deck's peak, near the coast less). A
        /// deck forms where the sea is colder than the open ocean's mean at its latitude (<see cref="WeatherData.ColdWater"/>,
        /// a stand-in for the stable air over a cold sea that Klein and Hartmann (1993) tie the decks to), between about 10°
        /// and 45° of latitude, and the sky is at least that cloudy: 28 % for each degree beyond the first, at most 80 %.
        /// Checked against the satellites' total cover at the decks' seasonal peak (ISCCP, MODIS; about 80 % off Peru and
        /// Namibia, 75 % off California, 60 % off the Canaries, 55 % off Western Australia), WeatherTests lowcloud.
        /// </summary>
        double LowCloudDeck(double cover, double lat, double lon, double yr, in WeatherData.Normals n)
        {
            if (Settings.CoastalDecks) return Math.Max(cover, DeckMost * CoastalDeck(lat, lon, yr, n));
            double cold = Data.ColdWater(lat, lon, yr, n.Temp, n.Land);
            if (!(cold > DeckStart)) return cover;
            double band = WeatherNoise.Band(Math.Abs(lat), 6, 12, 40, 48);
            double deck = Math.Min(DeckMost, DeckPerDegree * (cold - DeckStart)) * band;
            return Math.Max(cover, deck);
        }

        /// <summary>0..1: how strong the cold-water low cloud deck is at a place and month (<see cref="LowCloudDeck"/>'s
        /// cover over its most, 0 where there is none).</summary>
        double DeckStrength(double lat, double lon, double yr, in WeatherData.Normals n)
        {
            if (Settings.CoastalDecks) return CoastalDeck(lat, lon, yr, n);
            double cold = Data.ColdWater(lat, lon, yr, n.Temp, n.Land);
            if (!(cold > DeckStart)) return 0;
            return Math.Min(DeckMost, DeckPerDegree * (cold - DeckStart)) * WeatherNoise.Band(Math.Abs(lat), 6, 12, 40, 48) / DeckMost;
        }

        /// <summary>
        /// (Rules 10, EA-0114) The deck's strength (0..1) with the coast blended: over the sea and on the coast the sea's own,
        /// faded out from DeckLandFrom to DeckLandTo land; inland the strongest of the nearby sea's (0.25° and 0.5° away in
        /// eight directions) faded over DeckInlandKm; a sea's deck only where it is cold in the local midsummer too (SeaDeck). Before, the deck and its fog ended at the half-land contour (off Peru the
        /// month's cover 0.80 to 0.31 within a block, and Lima, its cell 0.82 land, never had fog).
        /// </summary>
        double CoastalDeck(double lat, double lon, double yr, in WeatherData.Normals n)
        {
            double band = WeatherNoise.Band(Math.Abs(lat), 6, 12, 40, 48);
            if (band <= 0) return 0;
            double best = SeaDeck(lat, lon, yr, n.Temp, n.Land);
            if (n.Land > DeckLandFrom)
            {
                double cos = Math.Max(0.2, PortableMath.Cos(lat * Math.PI / 180));
                for (int ring = 0; ring < DeckRings.Length; ring++)
                {
                    double deg = DeckRings[ring], fade = DeckRingFade[ring];
                    if (fade <= best) continue;
                    for (int k = 0; k < 8; k++)
                    {
                        double pl = lat + deg * DeckSin[k], po = lon + deg * DeckCos[k] / cos;
                        var pn = Data.Sample(pl, po, yr);
                        best = Math.Max(best, fade * SeaDeck(pl, po, yr, pn.Temp, pn.Land));
                    }
                }
            }
            return best * band;
        }

        /// <summary>(Rules 10) The sea's own deck strength at a point (0..1), faded out over the coast's land share.</summary>
        double SeaDeck(double lat, double lon, double yr, double temp, double land)
        {
            if (land >= DeckLandTo) return 0;
            double cold = Data.ColdWater(lat, lon, yr, temp, Math.Min(land, 0.5));
            if (!(cold > DeckStart)) return 0;
            // only where the sea is cold in the local midsummer too: upwelling holds all year, while a winter shelf sea beside a
            // cold continent (New York, the Yellow Sea) reads cold only from the land's winter air
            double summer = lat >= 0 ? MidJuly : MidJanuary;
            var ns = Data.Sample(lat, lon, summer);
            double coldSummer = Data.ColdWater(lat, lon, summer, ns.Temp, Math.Min(ns.Land, 0.5));
            double upwelling = double.IsNaN(coldSummer) ? 0 : WeatherNoise.SmoothStep(DeckSummerFrom, DeckSummerFrom + DeckSummerRamp, coldSummer);
            if (upwelling <= 0) return 0;
            return Math.Min(DeckMost, DeckPerDegree * (cold - DeckStart)) / DeckMost * (1 - WeatherNoise.SmoothStep(DeckLandFrom, DeckLandTo, land)) * upwelling;
        }

        // (rules 10) the middles of July and January in the year (0..1), and the midsummer cold (°C below the open ocean) from
        // which the deck may form and over how many degrees more it comes in full (Benguela's January is only about 1 °C cold)
        const double MidJuly = 6.5 / 12, MidJanuary = 0.5 / 12, DeckSummerFrom = 0, DeckSummerRamp = 1;

        // (rules 10) the coast's land share over which the sea's deck fades out, and how far inland it reaches (km)
        const double DeckLandFrom = 0.3, DeckLandTo = 0.7, DeckInlandKm = 100;
        // the inland probes: two rings (degrees), each ring's fade, and the eight directions' sine and cosine, made once
        static readonly double[] DeckRings = { 0.25, 0.5 };
        static readonly double[] DeckRingFade = Array.ConvertAll(DeckRings, d => 1 - WeatherNoise.SmoothStep(0, DeckInlandKm, d * 111.32));
        static readonly double[] DeckSin = Directions(true), DeckCos = Directions(false);

        static double[] Directions(bool sine)
        {
            var a = new double[8];
            for (int k = 0; k < 8; k++) a[k] = sine ? PortableMath.Sin(k * Math.PI / 4) : PortableMath.Cos(k * Math.PI / 4);
            return a;
        }
    }
}
