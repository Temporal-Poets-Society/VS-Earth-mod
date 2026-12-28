using System;

namespace EarthMap.Core
{
    /// <summary>
    /// Fire rules 3 (EA-0496, decision 0165): natural fire in the closed forests of the tropics. Summer is not their dry season, so
    /// <see cref="OpenLandRules.SummerDryness"/> says nothing there: it gave the central Amazon's rainforest the fires of dry pine woods. They burn
    /// by how much of the year's rain their dry season asks back from the ground (<see cref="DrySeasonDebt"/>), and as the broad
    /// leaves they are. Where trees stand open, grass carries the fire, and savanna and thorn woods keep the summer's rule.
    /// </summary>
    public static class TropicalForestFire
    {
        /// <summary>EarthParams.FireRules from which this holds.</summary>
        public const int FromFireRules = 3;

        /// <summary>What a tropical forest uses in a month (mm), measured in lowlands of about 25 °C (Malhi et al. 2009, PNAS 106:
        /// 20610); less in proportion in cooler months.</summary>
        const double MonthlyUse = 100, FullUseAt = 25;
        /// <summary>The share of the year's rain a dry season may ask back before the forest dries, and the share at which it is as dry as it gets.
        /// Rainforest ends near a debt of 200 mm and 2,000 mm of rain (Malhi; Guan et al. 2015, Nature Geoscience 8: 284: above 2,000 mm the
        /// store carries the leaves through the dry season), forest gives way to savanna past 300 mm and under 1,500 mm: 0.1 and 0.2, where this is half way.</summary>
        const double DriesFrom = 0.1, DryAt = 0.3;
        /// <summary>Forest density at which the crowns begin to shade the grass out, and at which they have: 40 to 45 % of the land under
        /// trees; above 40 % fire hardly spreads in southern Africa (Archibald et al. 2009, Global Change Biology 15: 613).</summary>
        const double ShadesFrom = 0.62, ShadedAt = 0.68;
        /// <summary>Coldest month (°C) from which land is tropical, as in zones.json, and fully so (Köppen's limit). Florida's north (13.4) and
        /// Israel's coast (13.2) keep the summer's rule.</summary>
        const double TropicsFrom = 15, TropicsAt = 18;

        /// <summary>0..1: how far a place is closed tropical forest, by its coldest month (°C) and forest density.</summary>
        public static double Closed(double coldMonth, double forest)
            => Math.Clamp((coldMonth - TropicsFrom) / (TropicsAt - TropicsFrom), 0, 1)
                * Geo.SmoothStep((forest - ShadesFrom) / (ShadedAt - ShadesFrom));

        /// <summary>The most water the ground owes the forest at the end of its dry season, as a share of the year's rain: each month
        /// adds what the forest uses beyond the rain, and wet months pay it back.</summary>
        public static double DrySeasonDebt(ReadOnlySpan<double> temperature, ReadOnlySpan<double> rain)
        {
            double year = 0, debt = 0, most = 0;
            // twice round the year, for a dry season over New Year
            for (int k = 0; k < 2 * rain.Length; k++)
            {
                int m = k % rain.Length;
                if (k < rain.Length) year += rain[m];
                debt = Math.Max(0, debt + MonthlyUse * Math.Clamp(temperature[m] / FullUseAt, 0, 1) - rain[m]);
                most = Math.Max(most, debt);
            }
            return most / Math.Max(1, year);
        }

        /// <summary>0..1: how dry a closed tropical forest gets: rainforest 0, teak and dipterocarp woods 0.5 to 1.</summary>
        public static double Dryness(double drySeasonDebt) => Geo.SmoothStep((drySeasonDebt - DriesFrom) / (DryAt - DriesFrom));
    }
}
