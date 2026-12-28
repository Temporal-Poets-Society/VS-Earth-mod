using System;

namespace EarthMap.Core
{
    /// <summary>
    /// Sunrise and sunset (hours, 24-hour clock of the game day) from the calendar's own sun (EarthClimateHooks hands in
    /// its OnGetSolarSphericalCoords, which AstraTerra replaces with its longitude-aware one): the sun's height sampled every
    /// quarter hour, the crossings of the horizon interpolated, and noon the hour of the highest sampled sun (for a sun that
    /// doesn't set or rise, on AstraTerra's local clock too). A sun that never sets: 0 to 24; one that never rises: 12 to 12.
    /// Kept per thread in a table of <see cref="Entries"/> entries, by a hash of the game day and an area of 2048 x 256
    /// blocks (rows of 1,024 would put tens of minutes of sunrise into one row near 60 degrees at the solstice) and keyed also
    /// by the world's model id, so readings near players far apart don't evict each other and another world's times never
    /// answer (Fable's review F2 and F5, re-review N1). Moved from EarthClimateHooks for EA-0272.
    /// </summary>
    public static class SunTimes
    {
        /// <summary>The sun's height as the calendar has it (above 0 while it is up) at a place, a time of year and of day
        /// (each 0..1).</summary>
        public delegate double Altitude(double x, double z, float yearRel, float dayRel);

        struct Entry { public long Model, Day, Zx, Zz; public double Rise, Set, Noon; }

        [ThreadStatic] static Entry[] table;

        // 256 (about 12 kB a thread): vanilla's catch-up loops read many places and days in turn, and at 32 the table missed
        // 20.8 % of readings with 1 player and 54.5 % with 13; at 256, 1.2 % and 7.6 % (the data session's measurement, 16 November)
        public const int Entries = 256;
        // The cells of 2048 by 256 blocks, a day sampled in quarter hours, hashed by day and cell.
        const int CellBlocksX = 2048, CellBlocksZ = 256, Steps = 96, HashFoldShift = 29;
        const ulong DayHashMultiplier = 0x9E3779B97F4A7C15UL, XHashMultiplier = 0xC2B2AE3D27D4EB4FUL, ZHashMultiplier = 0x165667B19E3779F9UL;

        /// <summary>
        /// The sun's times at (x, z) on the game day of <paramref name="totalDays"/>. <paramref name="callerYearRel"/>: the
        /// caller's time of year, which the times are computed with unless <paramref name="fromDayStart"/>; then (weather rules
        /// 10, EA-0272) with the day's start's, so that an entry, keyed by the whole day, holds the same values whichever reading
        /// of the day came first on the thread.
        /// </summary>
        public static void At(long model, double x, double z, double totalDays, double daysPerYear, float callerYearRel, bool fromDayStart,
            Altitude altitude, out double rise, out double set, out double noon)
        {
            long day = (long)Math.Floor(totalDays), zx = (long)Math.Floor(x / CellBlocksX), zz = (long)Math.Floor(z / CellBlocksZ);
            var t = table ??= new Entry[Entries];
            ulong hash = (ulong)day * DayHashMultiplier ^ (ulong)zx * XHashMultiplier ^ (ulong)zz * ZHashMultiplier;
            ref var e = ref t[(int)((hash ^ (hash >> HashFoldShift)) % Entries)];
            if (e.Model == model && e.Day == day && e.Zx == zx && e.Zz == zz) { rise = e.Rise; set = e.Set; noon = e.Noon; return; }
            float yearRel = fromDayStart ? DayStartYearRel(day, daysPerYear) : callerYearRel;
            double cx = (zx + 0.5) * CellBlocksX, cz = (zz + 0.5) * CellBlocksZ;
            double prev = altitude(cx, cz, yearRel, 0), up = double.NaN, down = double.NaN, highest = prev;
            int above = prev > 0 ? 1 : 0, top = 0;
            for (int k = 1; k <= Steps; k++)
            {
                double a = altitude(cx, cz, yearRel, (float)(k / (double)Steps));
                if (a > 0) above++;
                if (a > highest) { highest = a; top = k; }
                if (prev <= 0 && a > 0 && double.IsNaN(up)) up = (k - 1 + prev / (prev - a)) * 24.0 / Steps;
                if (prev > 0 && a <= 0 && double.IsNaN(down)) down = (k - 1 + prev / (prev - a)) * 24.0 / Steps;
                prev = a;
            }
            if (double.IsNaN(up) || double.IsNaN(down))
            {
                if (above > Steps / 2) { rise = 0; set = 24; }
                else { rise = 12; set = 12; }
            }
            else { rise = up; set = down; }
            noon = top * 24.0 / Steps;
            e = new Entry { Model = model, Day = day, Zx = zx, Zz = zz, Rise = rise, Set = set, Noon = noon };
        }

        /// <summary>The time of year (0..1) at the start of a game day, as the hooks compute a reading's.</summary>
        public static float DayStartYearRel(long day, double daysPerYear)
        {
            double yearRel = day / daysPerYear % 1.0;
            if (yearRel < 0) yearRel += 1;
            return (float)yearRel;
        }
    }
}
