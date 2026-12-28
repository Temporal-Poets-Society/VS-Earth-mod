using System;

namespace EarthMap.Core
{
    /// <summary>A place as the species' ranges read it (<see cref="SpeciesRanges.PlaceAt(EarthData, double, double)"/>): the
    /// natural regions around it and its climate at sea level. One reading serves every species and every height there.</summary>
    public struct LivingPlace
    {
        /// <summary>The grid on which a species' limits give way: one degree.</summary>
        internal const int StepRows = 180, StepCols = 360;

        /// <summary>Coldest and warmest month (°C) at sea level; the logarithms of the year's rain against what the air could
        /// dry up, and of the summer's rain (mm in its three warmest months, plus 10).</summary>
        internal readonly double Cold, Warm, Wet, Summer;
        internal int A, B, C, D;
        internal float Wa, Wb, Wc, Wd;
        internal readonly int StepRow, StepCol;
        internal readonly float StepDown, StepRight;

        /// <summary>The driest the aridity index reads (ClimateSampler.Aridity's lowest above none).</summary>
        const double Driest = .01;

        /// <summary>The four pieces of the map around the place: those with the same see the same parts of the world, shared out
        /// otherwise.</summary>
        internal readonly (int, int, int, int) Pieces => (A, B, C, D);

        /// <summary>0..1: how far the place lies in the tropics: the coldest month at sea level, from <see cref="WinterFrom"/> °C (none of
        /// it) to <see cref="TropicalFrom"/> °C (all).</summary>
        internal readonly double Tropical => Math.Clamp((Cold - WinterFrom) / (TropicalFrom - WinterFrom), 0, 1);
        const double WinterFrom = 8, TropicalFrom = 14;

        /// <summary>Whether the map holds this place; small islands far out it does not, and there a species' list decides.</summary>
        public readonly bool Known => Wa + Wb + Wc + Wd > 0;

        internal LivingPlace(double lat, double lon, in EarthData.ClimateSample climate, double summerRain)
        {
            this = default;
            Cold = climate.TCold; Warm = climate.TWarm;
            Wet = Math.Log(Math.Max(climate.Aridity, Driest));
            Summer = double.IsNaN(summerRain) ? double.NaN : Math.Log(3 * Math.Max(summerRain, 0) + 10);
            double r = Math.Clamp(90 - lat - .5, 0, StepRows - 1), c = lon + 180 - .5;
            StepRow = Math.Min((int)r, StepRows - 2);
            StepDown = (float)(r - StepRow);
            int c0 = (int)Math.Floor(c);
            StepRight = (float)(c - c0);
            StepCol = ((c0 % StepCols) + StepCols) % StepCols;
        }

        internal void Set(int a, double wa, int b, double wb, int c, double wc, int d, double wd)
        {
            double sum = (a >= 0 ? wa : 0) + (b >= 0 ? wb : 0) + (c >= 0 ? wc : 0) + (d >= 0 ? wd : 0);
            if (!(sum > 0)) return;
            // a corner in the sea counts for nothing and goes by one that is on the map (SpeciesRange.Near reads all four)
            int known = Math.Max(Math.Max(a, b), Math.Max(c, d));
            (A, B, C, D) = (a >= 0 ? a : known, b >= 0 ? b : known, c >= 0 ? c : known, d >= 0 ? d : known);
            (Wa, Wb, Wc, Wd) = (a >= 0 ? (float)(wa / sum) : 0, b >= 0 ? (float)(wb / sum) : 0, c >= 0 ? (float)(wc / sum) : 0, d >= 0 ? (float)(wd / sum) : 0);
        }
    }
}