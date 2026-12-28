namespace EarthMap.Core
{
    /// <summary>What keeps a species away from a place, or makes it rare there: the one that takes the most.</summary>
    public enum RangeLimit : byte
    {
        None,
        /// <summary>Another part of the world is its home.</summary>
        Elsewhere,
        WinterTooCold, WinterTooWarm, SummerTooCool, SummerTooHot,
        /// <summary>The year's rain against what the air could dry up.</summary>
        TooDry, TooWet,
        SummerTooDry, SummerTooWet,
        YearTooCold, YearTooHot,
        /// <summary>The ground's height above the sea, whatever its climate.</summary>
        TooLow, TooHigh,
        /// <summary>A crop, where no land was fit to till.</summary>
        NotArable,
    }

    /// <summary>The limits in words, for a report or a map.</summary>
    public static class RangeLimits
    {
        /// <param name="share">What is left of the species there: at the edge of its part of the world it is rarer, not absent.</param>
        public static string Words(RangeLimit limit, double share) => limit switch
        {
            RangeLimit.None => "nothing limits it",
            RangeLimit.Elsewhere => share > 0 ? "edge of its range" : "not its part of the world",
            RangeLimit.WinterTooCold => "winter too cold",
            RangeLimit.WinterTooWarm => "winter too warm",
            RangeLimit.SummerTooCool => "summer too cool",
            RangeLimit.SummerTooHot => "summer too hot",
            RangeLimit.TooDry => "too dry",
            RangeLimit.TooWet => "too wet",
            RangeLimit.SummerTooDry => "summer too dry",
            RangeLimit.SummerTooWet => "summer too wet",
            RangeLimit.YearTooCold => "too cold over the year",
            RangeLimit.YearTooHot => "too hot over the year",
            RangeLimit.TooLow => "too low",
            RangeLimit.TooHigh => "too high",
            RangeLimit.NotArable => "no land fit to till",
            _ => throw new System.ArgumentOutOfRangeException(nameof(limit)),
        };
    }
}
